using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

/// <summary>
/// CSDL có dữ liệu demo nền (Seed:Enabled) rồi bật Seed:DemoAccounts, giống lúc thêm tài khoản mẫu lên môi trường đang chạy (docs/deploy.md).
/// </summary>
public sealed class DemoAccountsFixture : IAsyncLifetime
{
    private readonly string databaseName = $"CrabShareDemoAccountsTests_{Guid.NewGuid():N}";
    private const string Master = "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True";
    private string ConnectionString => new SqlConnectionStringBuilder(Master) { InitialCatalog = databaseName }.ConnectionString;
    private WebApplicationFactory<Program> factory = null!;

    public AppDbContext OpenDb() => factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();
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

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseSetting("Security:AuthIpPermitLimit", "10000")
            .UseSetting("Seed:Enabled", "true")
            .UseSetting("Seed:DemoAccounts", "true")
            .UseSetting("ConnectionStrings:Default", ConnectionString));
        factory.CreateClient().Dispose();

        // Tài khoản mẫu được thêm ở chế độ nền sau khi API khởi động; mỗi tài khoản ghi xong trong một giao dịch.
        var emails = DemoAccountsSeeder.Accounts.Select(a => a.Email).ToArray();
        for (var i = 0; i < 180; i++)
        {
            await using var db = OpenDb();
            if (await db.AppUsers.CountAsync(u => emails.Contains(u.Email)) == emails.Length) return;
            await Task.Delay(1000);
        }
        throw new TimeoutException("Thêm tài khoản mẫu không xong sau 3 phút");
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
public class DemoAccountsDatabaseTests(DemoAccountsFixture fixture) : IClassFixture<DemoAccountsFixture>
{
    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = fixture.Client();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = DevDataSeeder.DemoPassword });
        login.EnsureSuccessStatusCode();
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    [Fact]
    public async Task Every_account_signs_in_with_the_demo_password_and_has_its_role()
    {
        await using var db = fixture.OpenDb();
        var expected = new Dictionary<string, string[]>
        {
            ["Admin"] = [Roles.PlatformAdmin], ["Reviewer"] = [Roles.EvidenceReviewer], ["Staff"] = [Roles.OperatorMember],
            ["Investor"] = [Roles.Investor, Roles.Customer], ["Customer"] = [Roles.Customer],
        };
        foreach (var account in DemoAccountsSeeder.Accounts)
        {
            await LoginAsync(account.Email);
            var roles = await db.AppUserRoles.Where(r => r.User.Email == account.Email).Select(r => r.RoleCode).ToListAsync();
            Assert.Equal(expected[account.Kind].Order(), roles.Order());
        }
    }

    [Fact]
    public async Task Staff_work_on_the_sample_farm_of_the_demo_owner()
    {
        await using var db = fixture.OpenDb();
        var farmId = await db.OperatorMembers.Where(m => m.MemberRole == "Owner" && m.User.Email == "operator@crabshare.local")
            .Select(m => m.OperatorId).FirstAsync();
        foreach (var staff in DemoAccountsSeeder.Accounts.Where(a => a.Kind == "Staff"))
            Assert.True(await db.OperatorMembers.AnyAsync(m => m.OperatorId == farmId && m.MemberRole == "Staff" && m.User.Email == staff.Email));
    }

    [Fact]
    public async Task Investors_are_ekyc_verified_risk_acknowledged_and_have_a_matched_payout_account()
    {
        await using var db = fixture.OpenDb();
        var disclosureId = await db.RiskDisclosures.Where(r => r.Status == "Active").OrderByDescending(r => r.EffectiveFrom)
            .Select(r => r.ContractRecordId).FirstAsync();
        foreach (var account in DemoAccountsSeeder.Accounts.Where(a => a.Kind == "Investor"))
        {
            var user = await db.AppUsers.Include(u => u.Investor).SingleAsync(u => u.Email == account.Email);
            Assert.Equal("Verified", user.Investor!.VerificationStatus);
            var party = await db.Parties.SingleAsync(p => p.PartyId == user.PartyId);
            Assert.Equal("Verified", party.VerificationStatus);
            Assert.Equal(account.FullName, party.LegalName);
            Assert.True(await db.KycChecks.AnyAsync(c => c.UserId == user.UserId && c.CheckType == "EkycIdFace" && c.Result == "Passed" && c.ConsentAt != null));
            Assert.True(await db.RiskAcknowledgements.AnyAsync(r => r.InvestorId == user.UserId && r.RiskDisclosureId == disclosureId && r.ScrolledToEnd));

            var payout = await db.PayoutAccounts.SingleAsync(a => a.OwnerUserId == user.UserId && a.Status == "Active");
            Assert.Equal("Matched", payout.NameMatchStatus);
            Assert.Equal($"31{account.Phone![^6..]}", payout.AccountNo);
            Assert.NotNull(payout.AccountNoDigest);

            var kyc = await (await LoginAsync(account.Email)).GetFromJsonAsync<KycStatusProbe>("/api/me/kyc");
            Assert.Equal("Verified", kyc!.VerificationStatus);
            Assert.Equal("Passed", kyc.LastCheck?.Result);
        }
    }

    /// <summary>Mọi nhà đầu tư mẫu góp được vào Lô mới: có số CCCD giả riêng, tài khoản tạo trước khi có tính năng này được bổ sung.</summary>
    [Fact]
    public async Task Demo_investors_have_their_own_id_number_and_missing_ones_are_filled_in()
    {
        var emails = DemoAccountsSeeder.Accounts.Where(a => a.Kind == "Investor").Select(a => a.Email)
            .Concat(Enumerable.Range(1, 4).Select(i => $"investor{i}@crabshare.local")).ToArray();
        async Task<Dictionary<string, string?>> DigestsAsync()
        {
            await using var db = fixture.OpenDb();
            return await db.Investors.Where(i => emails.Contains(i.User.Email)).Select(i => new { i.User.Email, i.IdNumberDigest })
                .ToDictionaryAsync(i => i.Email, i => i.IdNumberDigest);
        }
        var original = await DigestsAsync();
        Assert.Equal(6, original.Count);
        Assert.Equal(6, original.Values.OfType<string>().Distinct().Count());

        var own = new string('a', 64);
        await using (var db = fixture.OpenDb())
        {
            await db.Investors.Where(i => i.User.Email == "investor1@crabshare.local" || i.User.Email == "investor7@crabshare.local")
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.IdNumberDigest, (string?)null).SetProperty(i => i.IdNumberLast4, (string?)null));
            await db.Investors.Where(i => i.User.Email == "investor8@crabshare.local")
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.IdNumberDigest, own));
        }
        await DemoAccountsSeeder.SeedAsync(fixture.Services);

        var filled = await DigestsAsync();
        Assert.Equal(original["investor1@crabshare.local"], filled["investor1@crabshare.local"]);
        Assert.Equal(original["investor7@crabshare.local"], filled["investor7@crabshare.local"]);
        Assert.Equal(own, filled["investor8@crabshare.local"]); // đã có số thì không ghi đè
    }

    [Fact]
    public async Task Investors_and_customers_have_a_located_delivery_address()
    {
        await using var db = fixture.OpenDb();
        foreach (var account in DemoAccountsSeeder.Accounts.Where(a => a.Kind is "Investor" or "Customer"))
        {
            var user = await db.AppUsers.SingleAsync(u => u.Email == account.Email);
            var site = await db.PartySites.SingleAsync(s => s.PartyId == user.PartyId && s.SiteType == "DeliveryAddress");
            Assert.True(site.IsDefault);
            Assert.NotNull(site.Latitude);
            Assert.NotNull(site.Longitude);
            Assert.True(await db.CustomerAddresses.AnyAsync(a => a.CustomerId == user.UserId && a.IsDefault));
        }
    }

    [Fact]
    public async Task A_new_investor_can_reserve_in_an_open_lot_straight_away()
    {
        var client = await LoginAsync("investor8@crabshare.local");
        var lot = (await client.GetFromJsonAsync<FundingBatchResponse>("/api/funding/batches/CS-2610-02"))!;
        Assert.True(lot.IsOpen);
        Assert.True(lot.Me.KycVerified);
        Assert.True(lot.Me.RiskAcknowledged);

        var reserve = await client.PostAsJsonAsync("/api/batches/CS-2610-02/contributions", new { amount = lot.MinContribution });
        Assert.Equal(HttpStatusCode.Created, reserve.StatusCode);
        var contribution = (await reserve.Content.ReadFromJsonAsync<ContributionResponse>())!;
        Assert.Equal(lot.MinContribution, contribution.Amount);
        (await client.DeleteAsync($"/api/contributions/{contribution.ContributionId}")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Running_the_seeder_again_adds_nothing()
    {
        int Count(AppDbContext db) => db.AppUsers.Count();
        await using var before = fixture.OpenDb();
        var users = Count(before);
        await DemoAccountsSeeder.SeedAsync(fixture.Services);
        await using var after = fixture.OpenDb();
        Assert.Equal(users, Count(after));
        var emails = DemoAccountsSeeder.Accounts.Select(a => a.Email).ToArray();
        Assert.Equal(emails.Length, await after.AppUsers.CountAsync(u => emails.Contains(u.Email)));
    }

    private sealed record KycStatusProbe(string VerificationStatus, KycCheckProbe? LastCheck);
    private sealed record KycCheckProbe(string Result);
}
