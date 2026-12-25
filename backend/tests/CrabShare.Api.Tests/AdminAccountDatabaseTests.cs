using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Accounts;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CrabShare.Api.Tests;

[Trait("Category", "Database"), Collection("KycDatabase")]
public class AdminAccountDatabaseTests(KycDatabaseFixture fixture) : IClassFixture<KycDatabaseFixture>
{
    private const string Password = "TestOnly2026!";
    private async Task<T> Run<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
    private HttpClient Client(long id, string role = Roles.PlatformAdmin)
    {
        var client = fixture.Factory.CreateClient(); client.DefaultRequestHeaders.Add("X-Test-User", id.ToString()); client.DefaultRequestHeaders.Add("X-Test-Role", role); return client;
    }
    private Task<AppUser> CreateUser(string role = Roles.PlatformAdmin, string status = "Active", string? name = null)
        => Run(async db =>
        {
            var user = new AppUser { Email = $"kh04-{Guid.NewGuid():N}@test.local", FullName = name ?? "KH04 Test", Status = status,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, Password);
            user.AppUserRoles.Add(new AppUserRole { RoleCode = role });
            if (role == Roles.Investor) user.Investor = new Investor { InvestorKind = "Individual", VerificationStatus = "Rejected" };
            db.AppUsers.Add(user); await db.SaveChangesAsync(); return user;
        });
    private Task<long> Check(long userId, string type = "EkycIdFace", string result = "Failed", int daysAgo = 0)
        => Run(async db =>
        {
            var now = DateTimeOffset.UtcNow.AddDays(-daysAgo);
            var check = new KycCheck { UserId = userId, CheckType = type, Result = result, ConsentAt = type == "EkycIdFace" ? now : null,
                FailureReason = "Provider failed", ProviderRef = "TEST-ONLY", CheckedAt = now, CreatedAt = now };
            db.KycChecks.Add(check); await db.SaveChangesAsync(); return check.UserRecordId;
        });

    [Fact]
    public async Task User_list_filters_roles_status_search_and_paginates_without_private_credentials()
    {
        var admin = await CreateUser(); var tag = Guid.NewGuid().ToString("N");
        await CreateUser(Roles.Investor, "Active", tag); await CreateUser(Roles.Investor, "Locked", tag); await CreateUser(Roles.Customer, "Active", tag);
        using var client = Client(admin.UserId);
        var list = (await client.GetFromJsonAsync<PagedResult<AdminUserResponse>>($"/api/admin/users?role=Investor&q={tag}&pageSize=1"))!;
        Assert.Equal(2, list.Total); Assert.Single(list.Items); Assert.Contains(Roles.Investor, list.Items[0].Roles);
        var next = (await client.GetFromJsonAsync<PagedResult<AdminUserResponse>>($"/api/admin/users?role=Investor&q={tag}&pageSize=1&page=2"))!;
        Assert.NotEqual(list.Items[0].UserId, next.Items[0].UserId);
        var active = (await client.GetFromJsonAsync<PagedResult<AdminUserResponse>>($"/api/admin/users?role=Investor&status=Active&q={tag}"))!;
        Assert.Single(active.Items); Assert.Equal("Active", active.Items[0].Status);
        Assert.Empty((await client.GetFromJsonAsync<PagedResult<AdminUserResponse>>("/api/admin/users?page=2147483647&pageSize=100"))!.Items);
        var json = await client.GetStringAsync($"/api/admin/users/{active.Items[0].UserId}");
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("image", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Lock_blocks_login_and_existing_jwt_unlock_restores_access_with_audit()
    {
        var admin = await CreateUser(); var user = await CreateUser(Roles.Customer);
        using var manager = Client(admin.UserId);
        using var jwtFactory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.PostConfigure<AuthenticationOptions>(o =>
        { o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme; o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme; o.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme; })));
        using var jwtClient = jwtFactory.CreateClient();
        var login = await jwtClient.PostAsJsonAsync("/api/auth/login", new { user.Email, Password }); login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<AuthResponse>())!.AccessToken;
        jwtClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await jwtClient.GetAsync("/api/auth/me")).StatusCode);
        (await manager.PostAsJsonAsync($"/api/admin/users/{user.UserId}/lock", new { reason = "Test lock" })).EnsureSuccessStatusCode();
        var denied = await jwtClient.PostAsJsonAsync("/api/auth/login", new { user.Email, Password });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("auth.locked", (await denied.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await jwtClient.GetAsync("/api/auth/me")).StatusCode);
        (await manager.PostAsJsonAsync($"/api/admin/users/{user.UserId}/unlock", new { reason = "Test unlock" })).EnsureSuccessStatusCode();
        (await jwtClient.PostAsJsonAsync("/api/auth/login", new { user.Email, Password })).EnsureSuccessStatusCode();
        await Run(async db => { var audits = await db.AuditLogs.Where(a => a.EntityType == "AppUser" && a.EntityId == user.UserId).OrderBy(a => a.AuditId).ToListAsync();
            Assert.Equal(new[] { "LockUser", "UnlockUser" }, audits.Select(a => a.ActionType)); Assert.All(audits, a => Assert.Equal(admin.UserId, a.ActorUserId)); return true; });
    }

    [Fact]
    public async Task Pending_status_is_restored_and_self_lock_and_stale_admin_rights_are_denied()
    {
        var admin = await CreateUser(); var pending = await CreateUser(Roles.Customer, "PendingVerification"); using var client = Client(admin.UserId);
        (await client.PostAsJsonAsync($"/api/admin/users/{pending.UserId}/lock", new { reason = "Test" })).EnsureSuccessStatusCode();
        var response = await client.PostAsJsonAsync($"/api/admin/users/{pending.UserId}/unlock", new { reason = "Test" }); response.EnsureSuccessStatusCode();
        Assert.Equal("PendingVerification", (await response.Content.ReadFromJsonAsync<AdminUserResponse>())!.Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/admin/users/{admin.UserId}/lock", new { reason = "Test" })).StatusCode);
        await Run(async db => { db.AppUserRoles.Remove(await db.AppUserRoles.SingleAsync(r => r.UserId == admin.UserId)); await db.SaveChangesAsync(); return true; });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task Exception_verifies_investor_records_reviewer_and_preserves_provider_result_metadata()
    {
        var admin = await CreateUser(); var investor = await CreateUser(Roles.Investor); var id = await Check(investor.UserId); using var client = Client(admin.UserId);
        var queue = (await client.GetFromJsonAsync<PagedResult<AdminKycResponse>>("/api/admin/kyc-checks?result=Failed"))!;
        Assert.True(queue.Items.Single(c => c.Id == id).CanApproveException);
        var response = await client.PostAsJsonAsync($"/api/admin/kyc-checks/{id}/approve-exception", new { idNumber = NewIdNumber(), reason = "Reviewed metadata" }); response.EnsureSuccessStatusCode();
        var check = (await response.Content.ReadFromJsonAsync<AdminKycResponse>())!;
        Assert.Equal("ExceptionApproved", check.Result); Assert.Equal(admin.UserId, check.ReviewedBy); Assert.Equal("Provider failed", check.FailureReason); Assert.False(check.CanApproveException);
        var detail = (await client.GetFromJsonAsync<AdminUserDetailResponse>($"/api/admin/users/{investor.UserId}"))!;
        Assert.Equal("Verified", detail.User.VerificationStatus); Assert.NotNull(detail.VerifiedAt);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync($"/api/admin/kyc-checks/{id}/approve-exception", new { idNumber = NewIdNumber(), reason = "Again" })).StatusCode);
        await Run(async db => { var audit = await db.AuditLogs.SingleAsync(a => a.EntityType == "KycCheck" && a.EntityId == id);
            Assert.Equal(admin.UserId, audit.ActorUserId); Assert.Contains("Reviewed metadata", audit.NewValue);
            var content = JsonSerializer.Serialize(new { entityType = audit.EntityType, entityId = audit.EntityId, actionType = audit.ActionType, oldValue = audit.OldValue, newValue = audit.NewValue, actorUserId = audit.ActorUserId, occurredAt = audit.OccurredAt });
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((audit.PrevHash ?? "") + content))), audit.RowHash); return true; });
    }

    /// <summary>Người đã xác minh từ trước khi hệ thống lưu số CCCD phải xác minh lại một lần để góp Lô mới. Lần đó thất bại thì Admin duyệt
    /// ngoại lệ được, kèm số CCCD như mọi trường hợp; đã có số rồi thì không còn gì để duyệt.</summary>
    [Fact]
    public async Task Exception_is_offered_to_a_verified_investor_without_a_stored_number()
    {
        var admin = await CreateUser(); var investor = await CreateUser(Roles.Investor); var id = await Check(investor.UserId); var idNumber = NewIdNumber();
        await Run(async db => { var row = await db.Investors.SingleAsync(i => i.UserId == investor.UserId);
            row.VerificationStatus = "Verified"; row.VerifiedAt = DateTimeOffset.UtcNow.AddMonths(-3); await db.SaveChangesAsync(); return true; });
        using var client = Client(admin.UserId);
        async Task<bool[]> OfferedAsync() => [
            (await client.GetFromJsonAsync<PagedResult<AdminKycResponse>>($"/api/admin/kyc-checks?q={investor.UserId}"))!.Items.Single(c => c.Id == id).CanApproveException,
            (await client.GetFromJsonAsync<AdminUserDetailResponse>($"/api/admin/users/{investor.UserId}"))!.KycChecks.Single(c => c.Id == id).CanApproveException];
        Assert.Equal(new[] { true, true }, await OfferedAsync());

        (await Approve(client, id, idNumber)).EnsureSuccessStatusCode();

        var saved = await InvestorAsync(investor.UserId);
        Assert.Equal(("Verified", idNumber[^4..]), (saved.VerificationStatus, saved.IdNumberLast4));
        Assert.Equal(await Run(db => Task.FromResult(PartyDirectory.RelatedIdDigest(db, idNumber))), saved.IdNumberDigest);

        // Đã xác minh và đã có số: lần thất bại sau đó không còn được duyệt ngoại lệ.
        id = await Check(investor.UserId);
        Assert.Equal(new[] { false, false }, await OfferedAsync());
        Assert.Equal("kyc.exception_not_allowed", (await ErrorAsync(await Approve(client, id, NewIdNumber()))).Code);
    }

    [Fact]
    public async Task Bank_checks_old_attempts_passed_checks_and_locked_investors_cannot_be_approved()
    {
        var admin = await CreateUser(); var investor = await CreateUser(Roles.Investor); using var client = Client(admin.UserId);
        var bank = await Check(investor.UserId, "BankNameMatch"); var old = await Check(investor.UserId, daysAgo: 2); var latest = await Check(investor.UserId, result: "Passed");
        foreach (var id in new[] { bank, old, latest })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync($"/api/admin/kyc-checks/{id}/approve-exception", new { idNumber = NewIdNumber(), reason = "Test" })).StatusCode);
        var locked = await CreateUser(Roles.Investor, "Locked"); var lockedId = await Check(locked.UserId);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync($"/api/admin/kyc-checks/{lockedId}/approve-exception", new { idNumber = NewIdNumber(), reason = "Test" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/admin/users/9223372036854775807")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/admin/kyc-checks/9223372036854775807/approve-exception", new { idNumber = NewIdNumber(), reason = "Test" })).StatusCode);
    }

    [Fact]
    public async Task Concurrent_approvals_have_one_success_and_one_audit()
    {
        var admin = await CreateUser(); var investor = await CreateUser(Roles.Investor); var id = await Check(investor.UserId); var idNumber = NewIdNumber();
        using var a = Client(admin.UserId); using var b = Client(admin.UserId);
        var responses = await Task.WhenAll(a.PostAsJsonAsync($"/api/admin/kyc-checks/{id}/approve-exception", new { idNumber, reason = "First" }), b.PostAsJsonAsync($"/api/admin/kyc-checks/{id}/approve-exception", new { idNumber, reason = "Second" }));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK); Assert.Single(responses, r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        Assert.Equal(1, await Run(db => db.AuditLogs.CountAsync(a => a.EntityType == "KycCheck" && a.EntityId == id)));
    }

    [Fact]
    public async Task Self_approval_is_forbidden_and_failure_before_commit_rolls_back_kyc_investor_and_audit()
    {
        var admin = await CreateUser(); var investor = await CreateUser(Roles.Investor); var id = await Check(investor.UserId);
        await Run(async db => { db.Investors.Add(new Investor { UserId = admin.UserId, InvestorKind = "Individual", VerificationStatus = "Rejected" }); await db.SaveChangesAsync(); return true; });
        var ownId = await Check(admin.UserId);
        using var manager = Client(admin.UserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/admin/kyc-checks/{ownId}/approve-exception", new { idNumber = NewIdNumber(), reason = "Self" })).StatusCode);
        using var failing = fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddDbContext<AppDbContext>(o => o.AddInterceptors(new FailAfterApprovalSave()))));
        using var client = failing.CreateClient(); client.DefaultRequestHeaders.Add("X-Test-User", admin.UserId.ToString()); client.DefaultRequestHeaders.Add("X-Test-Role", Roles.PlatformAdmin);
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsJsonAsync($"/api/admin/kyc-checks/{id}/approve-exception", new { idNumber = NewIdNumber(), reason = "Fail transaction" })).StatusCode);
        await Run(async db => {
            var check = await db.KycChecks.SingleAsync(c => c.UserRecordId == id);
            Assert.Equal("Failed", check.Result); Assert.Null(check.ReviewedBy);
            Assert.Equal("Rejected", (await db.Investors.SingleAsync(i => i.UserId == investor.UserId)).VerificationStatus);
            Assert.Null((await db.Investors.SingleAsync(i => i.UserId == investor.UserId)).IdNumberDigest);
            Assert.False(await db.AuditLogs.AnyAsync(a => a.EntityType == "KycCheck" && a.EntityId == id)); return true;
        });
    }

    [Fact]
    public async Task Unlock_reads_legacy_PascalCase_snapshot_and_appends_without_rewriting_old_hash()
    {
        var admin = await CreateUser(); var user = await CreateUser(Roles.Customer, "Locked");
        var original = await Run(async db =>
        {
            var previous = await db.AuditLogs.OrderByDescending(a => a.AuditId).Select(a => a.RowHash).FirstOrDefaultAsync();
            var row = new AuditLog { EntityType = "AppUser", EntityId = user.UserId, ActionType = "LockUser", ActorUserId = admin.UserId,
                OldValue = "{\"Status\":\"PendingVerification\"}", NewValue = "{\"Status\":\"Locked\"}", PrevHash = previous,
                OccurredAt = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) };
            var content = JsonSerializer.Serialize(new { row.EntityType, row.EntityId, row.ActionType, row.OldValue, row.NewValue, row.ActorUserId, row.OccurredAt });
            row.RowHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((previous ?? "") + content)));
            db.AuditLogs.Add(row); await db.SaveChangesAsync(); return (row.AuditId, row.RowHash);
        });
        using var client = Client(admin.UserId);
        var response = await client.PostAsJsonAsync($"/api/admin/users/{user.UserId}/unlock", new { reason = "Legacy test" }); response.EnsureSuccessStatusCode();
        Assert.Equal("PendingVerification", (await response.Content.ReadFromJsonAsync<AdminUserResponse>())!.Status);
        await Run(async db => {
            var old = await db.AuditLogs.SingleAsync(a => a.AuditId == original.AuditId);
            var current = await db.AuditLogs.SingleAsync(a => a.EntityType == "AppUser" && a.EntityId == user.UserId && a.ActionType == "UnlockUser");
            Assert.Equal(original.RowHash, old.RowHash); Assert.Equal(old.RowHash, current.PrevHash);
            Assert.True(CrabShare.Api.Common.Auditing.AuditChain.VerifyHash(old)); Assert.True(CrabShare.Api.Common.Auditing.AuditChain.VerifyHash(current));
            Assert.Equal("PendingVerification", JsonDocument.Parse(current.NewValue!).RootElement.GetProperty("status").GetString()); return true;
        });
    }

    private static string NewIdNumber() => $"079{Random.Shared.NextInt64(1_000_000_000):D9}";
    private Task<Investor> InvestorAsync(long userId) => Run(db => db.Investors.AsNoTracking().SingleAsync(i => i.UserId == userId));
    private static Task<HttpResponseMessage> Approve(HttpClient client, long checkId, string? idNumber, string reason = "Đã xem giấy tờ gốc")
        => client.PostAsJsonAsync($"/api/admin/kyc-checks/{checkId}/approve-exception", new { idNumber, reason });
    private static Task<HttpResponseMessage> Find(HttpClient client, string? idNumber)
        => client.PostAsJsonAsync("/api/admin/investors/find-by-id-number", new { idNumber });
    private static Task<HttpResponseMessage> Release(HttpClient client, long userId, string reason = "Chủ thẻ xuất trình giấy tờ gốc")
        => client.PostAsJsonAsync($"/api/admin/investors/{userId}/release-id-number", new { reason });
    private static async Task<(string? Code, string Body)> ErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return (JsonDocument.Parse(body).RootElement.GetProperty("code").GetString(), body);
    }

    [Fact]
    public async Task Exception_needs_the_id_number_and_keeps_only_its_digest_and_last_four()
    {
        var admin = await CreateUser(); var investor = await CreateUser(Roles.Investor); var id = await Check(investor.UserId); var idNumber = NewIdNumber();
        using var client = Client(admin.UserId);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/admin/kyc-checks/{id}/approve-exception", new { reason = "No number" })).StatusCode);
        Assert.Equal("Rejected", (await InvestorAsync(investor.UserId)).VerificationStatus);

        var response = await Approve(client, id, $" {idNumber} "); response.EnsureSuccessStatusCode();

        Assert.DoesNotContain(idNumber, await response.Content.ReadAsStringAsync());
        var saved = await InvestorAsync(investor.UserId);
        Assert.Equal("Verified", saved.VerificationStatus);
        Assert.Equal(await Run(db => Task.FromResult(PartyDirectory.RelatedIdDigest(db, idNumber))), saved.IdNumberDigest);
        Assert.Equal(idNumber[^4..], saved.IdNumberLast4);
        var audit = await Run(db => db.AuditLogs.SingleAsync(a => a.EntityType == "KycCheck" && a.EntityId == id));
        Assert.Contains("\"hasIdNumber\":false", audit.OldValue);
        Assert.Contains("\"hasIdNumber\":true", audit.NewValue);
        Assert.DoesNotContain(idNumber, audit.OldValue + audit.NewValue);
        Assert.DoesNotContain(saved.IdNumberDigest!, audit.OldValue + audit.NewValue);
    }

    [Fact]
    public async Task Exception_refuses_a_reason_that_carries_the_id_number_and_changes_nothing()
    {
        var admin = await CreateUser(); var userId = await fixture.CreateInvestorAsync("Rejected"); var id = await Check(userId); var n = NewIdNumber();
        using var client = Client(admin.UserId);
        foreach (var written in new[] { n, $"{n[..3]} {n[3..6]} {n[6..9]} {n[9..]}", $"{n[..3]}.{n[3..6]}-{n[6..9]}–{n[9..]}", "Mã 99" + n + "7" })
        {
            using var response = await Approve(client, id, n, $"Đã xem CCCD {written} tại văn phòng");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var error = await ErrorAsync(response);
            Assert.Equal("kyc.reason_contains_id_number", error.Code);
            Assert.Contains("Lý do không được chứa số CCCD.", JsonDocument.Parse(error.Body).RootElement.GetProperty("detail").GetString());
            Assert.DoesNotContain(written, error.Body);
        }
        var investor = await InvestorAsync(userId);
        Assert.Equal(("Rejected", (string?)null), (investor.VerificationStatus, investor.IdNumberDigest));
        Assert.Equal("Failed", (await Run(db => db.KycChecks.SingleAsync(c => c.UserRecordId == id))).Result);
        Assert.False(await Run(db => db.AuditLogs.AnyAsync(a => a.EntityType == "KycCheck" && a.EntityId == id)));

        // Số tham chiếu 12 chữ số khác không bị chặn.
        (await Approve(client, id, n, $"Đối chiếu biên bản {NewIdNumber()}")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Release_refuses_a_reason_that_carries_the_held_number_and_changes_nothing()
    {
        var admin = await CreateUser(); var n = NewIdNumber(); var userId = await fixture.CreateInvestorAsync("Verified", n);
        var digest = (await InvestorAsync(userId)).IdNumberDigest;
        using var client = Client(admin.UserId);
        foreach (var written in new[] { n, $"{n[..4]} {n[4..8]}.{n[8..]}", $"{n[..6]}-{n[6..]}", "4" + n + "21" })
        {
            using var response = await Release(client, userId, $"Gỡ số {written} theo đơn");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var error = await ErrorAsync(response);
            Assert.Equal("kyc.reason_contains_id_number", error.Code);
            Assert.DoesNotContain(written, error.Body);
        }
        var investor = await InvestorAsync(userId);
        Assert.Equal(("Verified", digest), (investor.VerificationStatus, investor.IdNumberDigest));
        Assert.False(await Run(db => db.AuditLogs.AnyAsync(a => a.EntityType == "Investor" && a.EntityId == userId)));

        (await Release(client, userId, $"Theo đơn số {NewIdNumber()}")).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("used", HttpStatusCode.Conflict, "kyc.id_already_used")]
    [InlineData("operator", HttpStatusCode.UnprocessableEntity, "kyc.id_belongs_to_operator")]
    [InlineData("changed", HttpStatusCode.UnprocessableEntity, "kyc.id_number_changed")]
    public async Task Exception_with_a_conflicting_number_is_refused_and_changes_nothing(string conflict, HttpStatusCode status, string code)
    {
        var admin = await CreateUser(); var idNumber = NewIdNumber();
        var userId = conflict == "changed" ? await fixture.CreateInvestorAsync("Rejected", NewIdNumber()) : await fixture.CreateInvestorAsync("Rejected");
        if (conflict == "used") await fixture.CreateInvestorAsync("Verified", idNumber);
        if (conflict == "operator")
            await Run(async db =>
            {
                var now = DateTimeOffset.UtcNow;
                db.Operators.Add(new Infrastructure.Persistence.Entities.Operator { LegalName = "KH04 Farm", TaxCode = idNumber, BusinessRegNo = "KH04", FarmAddress = "Test", Status = "Approved", CreatedAt = now, UpdatedAt = now });
                await db.SaveChangesAsync(); return true;
            });
        var id = await Check(userId); var before = await InvestorAsync(userId);
        using var client = Client(admin.UserId);

        using var response = await Approve(client, id, idNumber);

        Assert.Equal(status, response.StatusCode);
        var error = await ErrorAsync(response);
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain(idNumber, error.Body);
        var after = await InvestorAsync(userId);
        Assert.Equal((before.VerificationStatus, before.VerifiedAt, before.IdNumberDigest, before.IdNumberLast4),
            (after.VerificationStatus, after.VerifiedAt, after.IdNumberDigest, after.IdNumberLast4));
        Assert.Equal("Failed", (await Run(db => db.KycChecks.SingleAsync(c => c.UserRecordId == id))).Result);
        Assert.False(await Run(db => db.AuditLogs.AnyAsync(a => a.EntityType == "KycCheck" && a.EntityId == id)));
    }

    [Fact]
    public async Task Exception_reports_a_number_taken_between_the_check_and_the_save_as_already_used()
    {
        var admin = await CreateUser(); var rivalId = await fixture.CreateInvestorAsync(); var userId = await fixture.CreateInvestorAsync("Rejected");
        var id = await Check(userId);
        using var factory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddDbContext<AppDbContext>(o => o.AddInterceptors(new KycDatabaseTests.RivalTakesNumber(rivalId)))));
        using var client = factory.CreateClient(); client.DefaultRequestHeaders.Add("X-Test-User", admin.UserId.ToString()); client.DefaultRequestHeaders.Add("X-Test-Role", Roles.PlatformAdmin);

        using var response = await Approve(client, id, NewIdNumber());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("kyc.id_already_used", (await ErrorAsync(response)).Code);
        Assert.Null((await InvestorAsync(userId)).IdNumberDigest);
        Assert.Equal("Failed", (await Run(db => db.KycChecks.SingleAsync(c => c.UserRecordId == id))).Result);
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Locked")]
    public async Task Find_returns_the_account_holding_the_number_even_when_locked(string status)
    {
        var admin = await CreateUser(); var idNumber = NewIdNumber();
        var userId = await fixture.CreateInvestorAsync("Verified", idNumber, "Người Giữ Số");
        await Run(async db => { (await db.AppUsers.SingleAsync(u => u.UserId == userId)).Status = status; await db.SaveChangesAsync(); return true; });
        using var client = Client(admin.UserId);

        using var response = await Find(client, idNumber);

        response.EnsureSuccessStatusCode();
        Assert.DoesNotContain(idNumber, await response.Content.ReadAsStringAsync());
        var user = (await response.Content.ReadFromJsonAsync<AdminUserResponse>())!;
        Assert.Equal((userId, "Người Giữ Số", status, "Verified"), (user.UserId, user.FullName, user.Status, user.VerificationStatus!));
        Assert.Equal(idNumber[^4..], user.IdNumberLast4);

        // Trang tài khoản và danh sách chỉ nhận 4 số cuối, không bao giờ nhận mã băm.
        var digest = (await InvestorAsync(userId)).IdNumberDigest!;
        foreach (var path in new[] { $"/api/admin/users/{userId}", "/api/admin/users?q=" + user.Email })
        {
            var json = await client.GetStringAsync(path);
            Assert.Contains($"\"idNumberLast4\":\"{idNumber[^4..]}\"", json);
            Assert.DoesNotContain(digest, json);
            Assert.DoesNotContain(idNumber, json);
        }
    }

    [Fact]
    public async Task Find_of_a_number_nobody_holds_is_404_without_repeating_it()
    {
        var admin = await CreateUser(); var idNumber = NewIdNumber(); using var client = Client(admin.UserId);
        using var response = await Find(client, idNumber);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await ErrorAsync(response);
        Assert.Equal("kyc.id_number_not_found", error.Code);
        Assert.DoesNotContain(idNumber, error.Body);
    }

    [Fact]
    public async Task Release_clears_the_number_resets_verification_keeps_contributions_and_frees_the_number()
    {
        var admin = await CreateUser(); var idNumber = NewIdNumber();
        var holderId = await fixture.CreateInvestorAsync("Verified", idNumber);
        var (partyId, contributionId) = await Run(async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var holder = await db.Investors.Include(i => i.User).SingleAsync(i => i.UserId == holderId);
            var party = new Party { LegalName = holder.User.FullName, PartyType = "Individual", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now };
            db.Parties.Add(party); await db.SaveChangesAsync(); holder.User.PartyId = party.PartyId;
            var batch = new Batch { BatchCode = "ID-" + Guid.NewGuid().ToString("N")[..12], Operator = new Infrastructure.Persistence.Entities.Operator { LegalName = "Release Farm", TaxCode = Guid.NewGuid().ToString("N")[..14], BusinessRegNo = "TEST", FarmAddress = "Test", Status = "Approved" },
                CrabType = "FatteningMudCrab", Title = "Release Test", Status = "Funding", SeedQuantity = 100, ExpectedOutputKg = 50, CycleDays = 90, RestockCutoffDays = 10, MinViableCapital = 10000000, TargetCapital = 100000000, MaxCapital = 150000000, MinContribution = 1000000,
                OperatorSharePct = 5, FrozenStockCapMonths = 1, OfftakePreorderCapPct = 0, OfftakeDepositPct = 10, FundingOpenAt = now.AddDays(-5), FundingDeadline = now.AddDays(2), CreatedAt = now, UpdatedAt = now };
            var contribution = new Contribution { Batch = batch, Investor = holder, Amount = 20000001, Status = "Confirmed", ReservedAt = now.AddDays(-4), ExpiresAt = now.AddDays(-4).AddMinutes(30), ConfirmedAt = now.AddDays(-4).AddMinutes(1), CreatedAt = now, UpdatedAt = now };
            db.Contributions.Add(contribution); await db.SaveChangesAsync();
            return (party.PartyId, contribution.ContributionId);
        });
        var digest = (await InvestorAsync(holderId)).IdNumberDigest!;
        using var client = Client(admin.UserId);

        using var response = await Release(client, holderId, "  Chủ thẻ xuất trình giấy tờ gốc  ");

        response.EnsureSuccessStatusCode();
        Assert.Equal("Unverified", (await response.Content.ReadFromJsonAsync<AdminUserResponse>())!.VerificationStatus);
        var released = await InvestorAsync(holderId);
        Assert.Equal(("Unverified", (DateTimeOffset?)null, (string?)null, (string?)null), (released.VerificationStatus, released.VerifiedAt, released.IdNumberDigest, released.IdNumberLast4));
        var partyAfter = await Run(db => db.Parties.AsNoTracking().SingleAsync(p => p.PartyId == partyId));
        Assert.Equal(("Pending", (DateTimeOffset?)null, (long?)null), (partyAfter.VerificationStatus, partyAfter.VerifiedAt, partyAfter.VerifiedBy));
        var contributionAfter = await Run(db => db.Contributions.AsNoTracking().SingleAsync(c => c.ContributionId == contributionId));
        Assert.Equal(("Confirmed", 20000001m, holderId), (contributionAfter.Status, (decimal)contributionAfter.Amount, contributionAfter.InvestorId));
        var audit = await Run(db => db.AuditLogs.SingleAsync(a => a.EntityType == "Investor" && a.EntityId == holderId));
        Assert.Equal(("ReleaseIdNumber", admin.UserId), (audit.ActionType, audit.ActorUserId!.Value));
        Assert.Contains("\"hasIdNumber\":true", audit.OldValue);
        Assert.Contains("\"hasIdNumber\":false", audit.NewValue);
        Assert.Equal("Chủ thẻ xuất trình giấy tờ gốc", JsonDocument.Parse(audit.NewValue!).RootElement.GetProperty("reason").GetString());
        foreach (var secret in new[] { idNumber, digest })
            Assert.DoesNotContain(secret, audit.OldValue + audit.NewValue);
        Assert.True(CrabShare.Api.Common.Auditing.AuditChain.VerifyHash(audit));

        // Số đã được trả lại: tài khoản khác duyệt ngoại lệ được bằng chính số đó.
        var ownerId = await fixture.CreateInvestorAsync("Rejected");
        (await Approve(client, await Check(ownerId), idNumber)).EnsureSuccessStatusCode();
        Assert.Equal(digest, (await InvestorAsync(ownerId)).IdNumberDigest);
    }

    [Fact]
    public async Task Release_is_refused_without_a_number_for_an_unknown_investor_or_a_revoked_admin()
    {
        var admin = await CreateUser(); using var client = Client(admin.UserId);
        var userId = await fixture.CreateInvestorAsync("Verified");
        using (var response = await Release(client, userId))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal("kyc.id_number_missing", (await ErrorAsync(response)).Code);
        }
        Assert.Equal("Verified", (await InvestorAsync(userId)).VerificationStatus);
        Assert.False(await Run(db => db.AuditLogs.AnyAsync(a => a.EntityType == "Investor" && a.EntityId == userId)));
        Assert.Equal(HttpStatusCode.NotFound, (await Release(client, long.MaxValue)).StatusCode);

        var idNumber = NewIdNumber();
        var holderId = await fixture.CreateInvestorAsync("Verified", idNumber);
        await Run(async db => { db.AppUserRoles.Remove(await db.AppUserRoles.SingleAsync(r => r.UserId == admin.UserId)); await db.SaveChangesAsync(); return true; });
        Assert.Equal(HttpStatusCode.Forbidden, (await Release(client, holderId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Find(client, idNumber)).StatusCode);
        Assert.NotNull((await InvestorAsync(holderId)).IdNumberDigest);
    }

    [Fact]
    public async Task Id_number_never_reaches_the_log()
    {
        var admin = await CreateUser(); var idNumber = NewIdNumber();
        var id = await Check(await fixture.CreateInvestorAsync("Rejected"));
        var log = new KycDatabaseTests.CapturedLog();
        using var factory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddLogging(l => l.ClearProviders().AddProvider(log));
            s.PostConfigure<LoggerFilterOptions>(o => { o.Rules.Clear(); o.MinLevel = LogLevel.Trace; });
        }));
        using var client = factory.CreateClient(); client.DefaultRequestHeaders.Add("X-Test-User", admin.UserId.ToString()); client.DefaultRequestHeaders.Add("X-Test-Role", Roles.PlatformAdmin);

        (await Approve(client, id, idNumber)).EnsureSuccessStatusCode();
        (await Find(client, idNumber)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await Find(client, idNumber + "9")).StatusCode);

        Assert.Contains(log.Lines, line => line.Contains("id_number_digest")); // câu SQL có vào log, nên phép kiểm dưới có ý nghĩa
        Assert.DoesNotContain(log.Lines, line => line.Contains(idNumber));
    }

    private sealed class FailAfterApprovalSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<AuditLog>().Any(a => a.Entity.ActionType == "ApproveKycException"))
                throw new InvalidOperationException("Test: fail before transaction commit.");
            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }
    }
}
