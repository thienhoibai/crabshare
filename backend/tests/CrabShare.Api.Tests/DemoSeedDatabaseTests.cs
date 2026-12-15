using System.Text.RegularExpressions;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests;

/// <summary>CSDL trống tạo từ migration rồi bật Seed:Enabled — giống "DbMigrator --reset rồi chạy API" trên máy dev.</summary>
public sealed class DemoSeedFixture : IAsyncLifetime
{
    private readonly string databaseName = $"CrabShareSeedTests_{Guid.NewGuid():N}";
    private const string Master = "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True";
    private string ConnectionString => new SqlConnectionStringBuilder(Master) { InitialCatalog = databaseName }.ConnectionString;
    private WebApplicationFactory<Program> factory = null!;

    public AppDbContext OpenDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);

    public HttpClient Client() => factory.CreateClient();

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
        // Khởi động API ở Development với Seed bật → DevDataSeeder chạy trên CSDL trống
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseSetting("Security:AuthIpPermitLimit", "10000")
            .UseSetting("Seed:Enabled", "true")
            .UseSetting("ConnectionStrings:Default", ConnectionString));
        factory.CreateClient().Dispose();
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
public class DemoSeedDatabaseTests(DemoSeedFixture fixture) : IClassFixture<DemoSeedFixture>
{
    [Fact]
    public async Task Every_demo_batch_retains_its_standard_cost_and_items()
    {
        await using var db = fixture.OpenDb();
        Assert.Equal(8, await db.StandardCostVersions.CountAsync());
        Assert.False(await db.StandardCostVersions.AnyAsync(v => !v.StandardCostItems.Any(i => i.Category == "Seed")));
        Assert.False(await db.StandardCostVersions.AnyAsync(v => !v.StandardCostItems.Any(i => i.Category == "Feed" || i.Category == "Utilities" || i.Category == "Labour")));
        var p1BatchId = await db.Batches.Where(b => b.BatchCode == "CS-2611-P1").Select(b => b.BatchId).SingleAsync();
        var p1Items = await db.StandardCostItems
            .Where(i => i.CostVersion.BatchId == p1BatchId && i.CostVersion.Status == "Locked")
            .Select(i => new { i.Category, i.Quantity, i.UnitPrice })
            .ToListAsync();
        Assert.DoesNotContain(p1Items, i => i.Category == "MortalityReserve");
        Assert.Equal(17_000_000m, p1Items.Sum(i => i.Quantity * i.UnitPrice));
    }

    [Fact]
    public async Task Co_du_8_lo_o_cac_giai_doan()
    {
        await using var db = fixture.OpenDb();

        var statuses = await db.Batches.OrderBy(b => b.BatchCode).Select(b => b.BatchCode + "=" + b.Status).ToListAsync();

        Assert.Equal(new[] { "CS-2605-01=Settlement", "CS-2609-04=Harvesting", "CS-2610-01=InProduction", "CS-2610-02=Funding", "CS-2610-03=Funding",
            "CS-2611-01=PendingApproval", "CS-2611-P1=InProduction", "CS-2611-T1=Sourcing" }, statuses);
    }

    /// <summary>BR v1.5: lô P đang nuôi 40 con trên dàn R02 với ba thiết bị IoT có khoá demo cố định; mọi tài khoản có đối tác; có hai Nhân viên kiểm phẩm.</summary>
    [Fact]
    public async Task Br15_demo_has_parties_qc_pool_and_devices_that_accept_their_demo_keys()
    {
        await using (var db = fixture.OpenDb())
        {
            Assert.False(await db.AppUsers.AnyAsync(u => u.PartyId == null));
            Assert.Equal(2, await db.AppUserRoles.CountAsync(r => r.RoleCode == "QcInspector"));
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == "CS-2611-P1");
            Assert.Equal(40, await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId && c.InventoryStatus == "Holding"));
            Assert.Equal(40, await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.LeftAt == null));
            Assert.Equal(new[] { "RailCamera", "Station", "WaterSensor" }, await db.Devices.OrderBy(d => d.DeviceType).Select(d => d.DeviceType).ToListAsync());
            Assert.True(await db.Offers.CountAsync(o => o.BatchId == batch.BatchId) >= 4);
            // Trại mẫu đã duyệt phải nhận được tiền giải ngân: đối tác đã xác minh, tên pháp lý khớp hồ sơ hộ nuôi (BR-012, BR-013).
            var farm = await db.Operators.SingleAsync(o => o.TaxCode == "2001234567");
            var draftHousehold = await db.Operators.SingleAsync(o => o.TaxCode == "099000000001");
            Assert.Equal("HKD-099-0001", draftHousehold.BusinessRegNo);
            Assert.True(await db.Parties.AnyAsync(p => p.PartyId == draftHousehold.PartyId && p.PartyType == "Household"));
            Assert.Equal(farm.TaxCode, farm.BusinessRegNo);
            Assert.False(await db.Parties.AnyAsync(p => p.PartyType == "Individual" && db.Operators.Any(o => o.PartyId == p.PartyId)));
            var farmParty = await db.Parties.SingleAsync(x => x.PartyId == farm.PartyId);
            Assert.Equal("Approved", farm.Status);
            Assert.Equal("Company", farmParty.PartyType);
            Assert.Equal("Verified", farmParty.VerificationStatus);
            Assert.Equal(farm.LegalName, farmParty.LegalName);
            Assert.True(await db.PartnerRoles.AnyAsync(r => r.PartyId == farm.PartyId && r.RoleType == "Farmer" && r.Status == "Active" && r.ValidTo == null));
        }
        using var client = fixture.Client();
        foreach (var (code, key) in new[] { ("ST-NC-01", "dk_demo_station_namcan_2026"), ("RC-NC-R02", "dk_demo_railcam_namcan_r02_2026"), ("WS-NC-01", "dk_demo_water_namcan_2026") })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/devices/heartbeat") { Content = System.Net.Http.Json.JsonContent.Create(new { deviceCode = code, firmwareVersion = "demo" }) };
            request.Headers.Add("X-Device-Key", key);
            Assert.Equal(System.Net.HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task Lo_dang_nuoi_co_1180_con_trong_hop_0001_den_1200()
    {
        await using var db = fixture.OpenDb();

        var growing = await db.CrabItems.Where(c => c.Batch.BatchCode == "CS-2610-01" && c.Status == "Growing")
            .Select(c => c.SlotAllocation.Slot.SlotCode).ToListAsync();

        Assert.Equal(1180, growing.Count);
        Assert.All(growing, code => Assert.InRange(int.Parse(code), 1, 1200));
        Assert.Equal(30, await db.ProductionLogs.CountAsync(l => l.Batch.BatchCode == "CS-2610-01"));
    }

    [Fact]
    public async Task Tien_va_ton_kho_khop_nhau()
    {
        await using var db = fixture.OpenDb();

        // Mỗi khoản góp đã xác nhận có yêu cầu thanh toán đã trả và giao dịch ngân hàng khớp
        Assert.False(await db.Contributions.AnyAsync(c => c.Status == "Confirmed"
            && !c.PaymentRequests.Any(r => r.Status == "Paid" && r.ProviderTransactions.Any(t => t.MatchStatus == "Matched"))));
        // Vốn đã chốt = tổng capital_share
        Assert.False(await db.Batches.AnyAsync(b => b.TotalConfirmedCapital != null && b.TotalConfirmedCapital != b.CapitalShares.Sum(s => s.ConfirmedAmount)));
        // Mọi tem đang hiệu lực đều có ảnh kích hoạt
        Assert.False(await db.CrabTags.AnyAsync(t => t.Status == "Active" && t.ActivationEvidenceId == null));
    }

    [Fact]
    public async Task Lo_gop_von_dang_mo_va_con_cho_de_giu_cho()
    {
        await using var db = fixture.OpenDb();

        var batch = await db.Batches.SingleAsync(b => b.BatchCode == "CS-2610-03");
        var confirmed = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed").SumAsync(c => c.Amount);

        Assert.Equal(50_000_000, confirmed);
        Assert.True(batch.FundingDeadline > DateTimeOffset.UtcNow);
        Assert.NotNull(await db.BatchAccounts.SingleOrDefaultAsync(a => a.BatchId == batch.BatchId && a.Status == "Open"));
    }

    /// <summary>V072 (chạy lại sau seed): Lô cua gạch đang gọi vốn có đủ điều khoản BR v1.5 để hợp đồng CT-2026-03 không in số 0.</summary>
    [Fact]
    public async Task Lo_dang_goi_von_co_du_dieu_khoan_br15_cho_hop_dong()
    {
        await using var db = fixture.OpenDb();
        var batch = await db.Batches.SingleAsync(b => b.BatchCode == "CS-2610-02");

        Assert.Equal(170_000m, batch.StandardCostPerCrab);
        Assert.Equal(42_500_000m, batch.TargetCapital);
        Assert.Equal(batch.TargetCapital, batch.MaxCapital);
        Assert.Equal((short)14, batch.SaleDays);
        Assert.Equal(400_000m, batch.FloorPricePerKg);
        Assert.NotNull(batch.OfftakeBuyerPartyId);
        Assert.Equal(2, await db.RemunerationTiers.CountAsync(t => t.BatchId == batch.BatchId));
        Assert.Equal(3, await db.Offers.CountAsync(o => o.BatchId == batch.BatchId));
        // Đợt giải ngân chỉ tạo khi đóng gọi vốn, nên không còn đợt Planned tạo sẵn chặn chỉ mục ux_tranche_no
        Assert.False(await db.DisbursementTranches.AnyAsync(d => d.BatchId == batch.BatchId));
        var pct = await db.StandardCostTranchePlans
            .Where(p => p.CostVersion.BatchId == batch.BatchId && p.CostVersion.Status == "Locked")
            .Select(p => p.Pct ?? 0).ToListAsync();
        Assert.Equal(3, pct.Count);
        Assert.Equal(100m, pct.Sum());
    }
}
