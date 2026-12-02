using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests;

/// <summary>
/// CSDL có dữ liệu demo nền (Seed:Enabled) rồi bật Seed:DemoFarms và khai báo công khai các trại theo mã số thuế,
/// giống lúc thêm trại mẫu lên môi trường đang chạy (docs/deploy.md).
/// </summary>
public sealed class DemoFarmsFixture : IAsyncLifetime
{
    private readonly string databaseName = $"CrabShareDemoFarmsTests_{Guid.NewGuid():N}";
    private const string Master = "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True";
    private string ConnectionString => new SqlConnectionStringBuilder(Master) { InitialCatalog = databaseName }.ConnectionString;
    private WebApplicationFactory<Program> factory = null!;

    public AppDbContext OpenDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);
    public HttpClient Client() => factory.CreateClient();
    public IServiceProvider Services => factory.Services;

    public async Task InitializeAsync()
    {
        await using (var master = new SqlConnection(Master))
        {
            await master.OpenAsync();
            await new SqlCommand($"CREATE DATABASE [{databaseName}]", master).ExecuteNonQueryAsync();
        }
        await using (var connection = new SqlConnection(ConnectionString))
        {
            await connection.OpenAsync();
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Migrations"), "V*.sql").Order())
            foreach (var batch in Regex.Split(await File.ReadAllTextAsync(file), @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                if (!string.IsNullOrWhiteSpace(batch))
                    await new SqlCommand(batch, connection) { CommandTimeout = 60 }.ExecuteNonQueryAsync();
        }

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Security:AuthIpPermitLimit", "10000")
                .UseSetting("Seed:Enabled", "true")
                .UseSetting("Seed:DemoFarms", "true")
                .UseSetting("ConnectionStrings:Default", ConnectionString);
            foreach (var (key, value) in DemoFarmsSeeder.PublicProfileSettings()) b.UseSetting(key, value);
        });
        factory.CreateClient().Dispose();

        // Trại mẫu được thêm ở chế độ nền sau khi API khởi động; mỗi trại ghi xong trong một giao dịch.
        var taxCodes = DemoFarmsSeeder.Farms.Select(f => f.TaxCode).ToArray();
        for (var i = 0; i < 180; i++)
        {
            await using var db = OpenDb();
            if (await db.Operators.CountAsync(o => taxCodes.Contains(o.TaxCode)) == taxCodes.Length) return;
            await Task.Delay(1000);
        }
        throw new TimeoutException("Thêm trại mẫu không xong sau 3 phút");
    }

    public async Task DisposeAsync()
    {
        await factory.DisposeAsync();
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(Master);
        await master.OpenAsync();
        await new SqlCommand($"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]", master).ExecuteNonQueryAsync();
    }
}

[Trait("Category", "Database")]
public class DemoFarmsDatabaseTests(DemoFarmsFixture fixture) : IClassFixture<DemoFarmsFixture>
{
    [Fact]
    public async Task Every_demo_farm_is_approved_verified_and_has_a_located_farm_site()
    {
        await using var db = fixture.OpenDb();

        foreach (var f in DemoFarmsSeeder.Farms)
        {
            var farm = await db.Operators.SingleAsync(o => o.TaxCode == f.TaxCode);
            Assert.Equal("Approved", farm.Status);
            Assert.Equal(f.LegalName, farm.LegalName);
            Assert.Equal(f.Boxes, farm.ApprovedSlotCapacity);

            var party = await db.Parties.SingleAsync(p => p.PartyId == farm.PartyId);
            Assert.Equal("Verified", party.VerificationStatus);
            Assert.Equal(f.LegalName, party.LegalName);
            Assert.Equal(f.PartyType, party.PartyType);
            Assert.True(await db.PartnerRoles.AnyAsync(r => r.PartyId == party.PartyId && r.RoleType == "Farmer" && r.Status == "Active"));

            var site = await db.PartySites.SingleAsync(s => s.PartyId == party.PartyId && s.SiteType == "Farm");
            Assert.Equal(f.Latitude, site.Latitude);
            Assert.Equal(f.Longitude, site.Longitude);

            var slots = await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ToListAsync();
            Assert.Equal(f.Boxes, slots.Count);
            Assert.All(slots, s => Assert.NotNull(s.RackNo));
            Assert.Equal(f.Racks, slots.Select(s => s.RackNo).Distinct().Count());
            Assert.Equal(f.Crabs, slots.Count(s => s.Status == "Occupied"));

            Assert.Equal(1, await db.PayoutAccounts.CountAsync(a => a.OwnerOperatorId == farm.OperatorId && a.Status == "Active"));
            Assert.True(await db.OperatorMembers.AnyAsync(m => m.OperatorId == farm.OperatorId && m.MemberRole == "Owner" && m.User.Email == f.OwnerEmail));
        }
    }

    [Fact]
    public async Task Each_demo_farm_runs_one_funded_lot_with_every_crab_in_its_own_box()
    {
        await using var db = fixture.OpenDb();

        foreach (var f in DemoFarmsSeeder.Farms)
        {
            var farm = await db.Operators.SingleAsync(o => o.TaxCode == f.TaxCode);
            var batch = await db.Batches.Include(b => b.BatchAccount).SingleAsync(b => b.OperatorId == farm.OperatorId);
            Assert.Equal(f.BatchCode, batch.BatchCode);
            Assert.Equal("P", batch.BatchMode);
            Assert.Equal("InProduction", batch.Status);
            Assert.NotNull(batch.ApprovedAt);
            Assert.Equal(f.Crabs, batch.SeedQuantity);
            Assert.Equal(f.Capital, batch.TargetCapital);
            Assert.Equal(f.Capital, batch.TotalConfirmedCapital);

            // Tiền là số nguyên đồng; vốn góp, phần vốn chốt và tiền vào tài khoản lô khớp nhau.
            var contributions = await db.Contributions.Where(c => c.BatchId == batch.BatchId).ToListAsync();
            Assert.Equal(2, contributions.Count);
            Assert.All(contributions, c => { Assert.Equal("Confirmed", c.Status); Assert.Equal(decimal.Truncate(c.Amount), c.Amount); });
            Assert.Equal(f.Capital, contributions.Sum(c => c.Amount));
            Assert.Equal(f.Capital, await db.CapitalShares.Where(s => s.BatchId == batch.BatchId).SumAsync(s => s.ConfirmedAmount));
            Assert.Equal(f.Capital, await db.ProviderTransactions
                .Where(t => t.BatchAccountId == batch.BatchAccount!.BatchRecordId && t.Direction == "In" && t.MatchStatus == "Matched").SumAsync(t => t.Amount));

            var costs = await db.StandardCostVersions.Include(v => v.StandardCostItems).SingleAsync(v => v.BatchId == batch.BatchId);
            Assert.Equal("Locked", costs.Status);
            Assert.Equal(f.Capital, costs.StandardCostItems.Sum(i => i.Quantity * i.UnitPrice));
            Assert.Equal(f.Capital, await db.DisbursementTranches.Where(t => t.BatchId == batch.BatchId).SumAsync(t => t.PlannedAmount));

            Assert.Equal(f.Crabs, await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId && c.InventoryStatus == "Holding"));
            var boxes = await db.BoxAssignments.Where(a => a.BatchId == batch.BatchId && a.LeftAt == null).Select(a => a.SlotId).ToListAsync();
            Assert.Equal(f.Crabs, boxes.Count);
            Assert.Equal(f.Crabs, boxes.Distinct().Count());
            Assert.Equal(f.DaysStocked, await db.ProductionLogs.CountAsync(l => l.BatchId == batch.BatchId));
        }
    }

    [Fact]
    public async Task Public_lot_list_carries_the_declared_farms_with_their_map_position_and_live_numbers()
    {
        var client = fixture.Client();
        using var page = JsonDocument.Parse(await client.GetStringAsync("/api/batches?scope=all&batchMode=P&page=1&pageSize=100"));
        var lots = page.RootElement.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("batchCode").GetString()!);

        foreach (var f in DemoFarmsSeeder.Farms)
        {
            var farm = lots[f.BatchCode].GetProperty("publicFarm");
            Assert.Equal(f.PublicName, farm.GetProperty("name").GetString());
            Assert.Equal(f.Commune, farm.GetProperty("commune").GetString());
            Assert.Equal(f.Province, farm.GetProperty("province").GetString());
            Assert.Equal(f.Latitude, farm.GetProperty("latitude").GetDecimal());
            Assert.Equal(f.Longitude, farm.GetProperty("longitude").GetDecimal());
            Assert.Equal(f.Boxes, farm.GetProperty("boxCount").GetInt32());
            Assert.Equal(f.Racks, farm.GetProperty("rackCount").GetInt32());
            Assert.Equal(f.Crabs, farm.GetProperty("liveCrabCount").GetInt32());
            Assert.Equal(f.LegalName, lots[f.BatchCode].GetProperty("executorName").GetString());

            using var progress = JsonDocument.Parse(await client.GetStringAsync($"/api/batches/{f.BatchCode}/progress"));
            Assert.Equal(f.Crabs, progress.RootElement.GetProperty("crabsAlive").GetInt32());
        }

        // Trại mẫu có sẵn cũng được khai báo theo mã số thuế; sáu trại là sáu ghim khác nhau trên bản đồ.
        Assert.Equal("Trại cua hộp Năm Căn", lots["CS-2611-P1"].GetProperty("publicFarm").GetProperty("name").GetString());
        var pins = lots.Values.Select(l => l.GetProperty("publicFarm")).Where(p => p.ValueKind == JsonValueKind.Object)
            .Select(p => p.GetProperty("id").GetString()).Distinct().ToList();
        Assert.Equal(DemoFarmsSeeder.Farms.Count + 1, pins.Count);
    }

    [Fact]
    public async Task Running_the_seeder_again_adds_nothing()
    {
        int operators, batches, crabs, users;
        await using (var db = fixture.OpenDb())
        {
            operators = await db.Operators.CountAsync();
            batches = await db.Batches.CountAsync();
            crabs = await db.CrabUnits.CountAsync();
            users = await db.AppUsers.CountAsync();
        }

        await DemoFarmsSeeder.SeedAsync(fixture.Services);

        await using var after = fixture.OpenDb();
        Assert.Equal(operators, await after.Operators.CountAsync());
        Assert.Equal(batches, await after.Batches.CountAsync());
        Assert.Equal(crabs, await after.CrabUnits.CountAsync());
        Assert.Equal(users, await after.AppUsers.CountAsync());
    }
}

public class PublicFarmPublicationTests
{
    private static PublicFarmProfileOptions Options(params PublicFarmPublication[] profiles) => new() { Profiles = [.. profiles] };

    [Fact]
    public void A_publication_without_operator_id_matches_the_farm_by_tax_code()
    {
        var options = Options(new PublicFarmPublication { TaxCode = " 2001240101 ", PublicName = "Trại cua hộp Đất Mũi" });

        Assert.Equal("Trại cua hộp Đất Mũi", PublicFarmProfileService.PublicationFor(options, 57, "2001240101")?.PublicName);
        Assert.Null(PublicFarmProfileService.PublicationFor(options, 57, "2001240102"));
        Assert.Null(PublicFarmProfileService.PublicationFor(options, 57));
    }

    [Fact]
    public void A_publication_with_operator_id_ignores_the_tax_code()
    {
        var options = Options(new PublicFarmPublication { OperatorId = 3, TaxCode = "2001240101", PublicName = "Trại A" });

        Assert.Equal("Trại A", PublicFarmProfileService.PublicationFor(options, 3, "9999999999")?.PublicName);
        Assert.Null(PublicFarmProfileService.PublicationFor(options, 4, "2001240101"));
    }

    [Fact]
    public void Two_publications_for_one_farm_or_a_blank_public_name_publish_nothing()
    {
        var twice = Options(
            new PublicFarmPublication { OperatorId = 3, PublicName = "Trại A" },
            new PublicFarmPublication { TaxCode = "2001240101", PublicName = "Trại A (mã số thuế)" });
        Assert.Null(PublicFarmProfileService.PublicationFor(twice, 3, "2001240101"));

        var blank = Options(new PublicFarmPublication { TaxCode = "2001240101", PublicName = "  " });
        Assert.Null(PublicFarmProfileService.PublicationFor(blank, 3, "2001240101"));
        Assert.Null(PublicFarmProfileService.PublicationFor(Options(), 3, "2001240101"));
        Assert.Null(PublicFarmProfileService.PublicationFor(twice, 0, "2001240101"));
    }
}
