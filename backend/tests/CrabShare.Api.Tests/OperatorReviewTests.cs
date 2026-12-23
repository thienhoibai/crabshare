using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

[Trait("Category", "Database")]
public class OperatorReviewTests(OperatorDatabaseFixture fixture) : IClassFixture<OperatorDatabaseFixture>
{
    private async Task<(HttpClient Client, AuthResponse Auth)> UserAsync(string? role = null)
    {
        var client = fixture.Factory.CreateClient();
        const string password = "Test-password-123";
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        { email = $"{Guid.NewGuid():N}@test.local", password, fullName = "VI02 test", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Customer" });
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        if (role is not null)
        {
            await using var db = fixture.OpenDb();
            db.AppUserRoles.Add(new AppUserRole { UserId = auth.User.UserId, RoleCode = role,
                GrantedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            auth = (await (await client.PostAsJsonAsync("/api/auth/login", new { email = auth.User.Email, password }))
                .Content.ReadFromJsonAsync<AuthResponse>())!;
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    private async Task<long> OperatorAsync(HttpClient owner, bool submit = true)
    {
        var response = await owner.PostAsJsonAsync("/api/operators", new
        {
            partyType = "Household",
            legalName = "Hộ nuôi VI02",
            taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            businessRegNo = $"61A8{Random.Shared.Next(100000, 999999)}",
            farmAddress = "Cà Mau",
            farmLatitude = 8.758123m,
            farmLongitude = 104.996456m,
        });
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("operatorId").GetInt64();
        if (submit)
        {
            using var bitmap = new SkiaSharp.SKBitmap(12, 12);
            using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var form = new MultipartFormDataContent();
            var doc = new ByteArrayContent(png.ToArray());
            doc.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(new StringContent("BusinessRegistration"), "DocType");
            form.Add(doc, "File", "gpkd.png");
            (await owner.PostAsync("/api/me/party/documents", form)).EnsureSuccessStatusCode();

            await using var db = fixture.OpenDb();
            await db.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.FarmPhotoUri, "test-image.jpg"));
            (await owner.PostAsync("/api/operators/me/submit", null)).EnsureSuccessStatusCode();
        }
        return id;
    }

    [Fact]
    public async Task Admin_list_filters_and_paginates_and_enforces_permissions()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        var page = await admin.GetFromJsonAsync<JsonElement>("/api/admin/operators?status=Submitted&page=1&pageSize=100");
        Assert.Contains(page.GetProperty("items").EnumerateArray(), x => x.GetProperty("operatorId").GetInt64() == id);
        Assert.All(page.GetProperty("items").EnumerateArray(), x => Assert.Equal("Submitted", x.GetProperty("status").GetString()));
        var single = await admin.GetFromJsonAsync<JsonElement>("/api/admin/operators?status=Submitted&pageSize=1");
        Assert.Single(single.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/operators?status=Unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/operators?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/admin/operators")).StatusCode);
        var (reviewer, _) = await UserAsync(Roles.EvidenceReviewer);
        Assert.Equal(HttpStatusCode.Forbidden, (await reviewer.GetAsync("/api/admin/operators")).StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(155)]
    [InlineData(int.MaxValue)]
    public async Task Approve_persists_capacity_actor_and_audit(int capacity)
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (admin, auth) = await UserAsync(Roles.PlatformAdmin);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = capacity })).StatusCode);
        await using var db = fixture.OpenDb();
        var op = await db.Operators.SingleAsync(o => o.OperatorId == id);
        Assert.Equal("Approved", op.Status);
        Assert.Equal(capacity, op.ApprovedSlotCapacity);
        Assert.Equal(auth.User.UserId, op.ApprovedBy);
        Assert.NotNull(op.ApprovedAt);
        var audit = await db.AuditLogs.SingleAsync(a => a.EntityType == "operator" && a.EntityId == id && a.ActionType == "approve");
        var verification = await db.AuditLogs.SingleAsync(a => a.EntityType == "operator" && a.EntityId == id && a.ActionType == "verify_tax_identifier");
        Assert.Equal(auth.User.UserId, verification.ActorUserId);
        Assert.Equal("matched", JsonDocument.Parse(verification.NewValue!).RootElement.GetProperty("outcome").GetString());
        Assert.Equal("approve", audit.ActionType);
        Assert.Equal(auth.User.UserId, audit.ActorUserId);
        Assert.Equal("Submitted", JsonDocument.Parse(audit.OldValue!).RootElement.GetProperty("status").GetString());
        Assert.Equal(capacity, JsonDocument.Parse(audit.NewValue!).RootElement.GetProperty("approvedSlotCapacity").GetInt32());
        Assert.Equal(op.ApprovedAt, audit.OccurredAt);
        Assert.Matches("^[0-9a-f]{64}$", audit.RowHash);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 999 })).StatusCode);
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.EntityId == id && a.EntityType == "operator"));
    }

    [Theory]
    [InlineData("reject", "Submitted", "Rejected")]
    [InlineData("suspend", "Approved", "Suspended")]
    public async Task Decision_requires_reason_and_records_it(string action, string source, string target)
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        if (source == "Approved") (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 20 })).EnsureSuccessStatusCode();
        foreach (var body in new object[] { new { }, new { reason = "   " } })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/{action}", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/{action}", new { reason = "  Cần bổ sung hồ sơ  " })).StatusCode);
        await using var db = fixture.OpenDb();
        Assert.Equal(target, (await db.Operators.FindAsync(id))!.Status);
        var audit = await db.AuditLogs.SingleAsync(a => a.EntityId == id && a.EntityType == "operator" && a.ActionType == action);
        var value = JsonDocument.Parse(audit.NewValue!).RootElement;
        Assert.Equal(target, value.GetProperty("status").GetString());
        Assert.Equal("Cần bổ sung hồ sơ", value.GetProperty("reason").GetString());
        Assert.Equal(source, JsonDocument.Parse(audit.OldValue!).RootElement.GetProperty("status").GetString());
        if (action == "reject")
        {
            var meRejected = await owner.GetFromJsonAsync<JsonElement>("/api/operators/me");
            Assert.Equal("Cần bổ sung hồ sơ", meRejected.GetProperty("rejectionReason").GetString());
            var adminRejected = await admin.GetFromJsonAsync<JsonElement>("/api/admin/operators?status=Rejected&page=1&pageSize=100");
            var rejectedRow = adminRejected.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("operatorId").GetInt64() == id);
            Assert.Equal("Cần bổ sung hồ sơ", rejectedRow.GetProperty("rejectionReason").GetString());
        }
    }

    [Fact]
    public async Task Tax_check_is_admin_only_and_compares_the_registered_name()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        await using (var db = fixture.OpenDb())
            await db.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.TaxCode, $"{id:D9}997"));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/admin/operators/{id}/tax-check")).StatusCode);

        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        var check = await admin.GetFromJsonAsync<JsonElement>($"/api/admin/operators/{id}/tax-check");
        Assert.Equal("Found", check.GetProperty("status").GetString());
        Assert.True(check.GetProperty("simulated").GetBoolean());
        Assert.False(check.GetProperty("nameMatches").GetBoolean());
        Assert.True(check.GetProperty("active").GetBoolean());
    }

    /// <summary>Tài khoản ngân hàng khai trong hồ sơ: chờ duyệt thì chưa nhận tiền; duyệt xong mới mở, trừ khi tên pháp lý đã đổi sau lúc khai.</summary>
    [Theory]
    [InlineData(false, "Matched", "Active")]
    [InlineData(true, "Mismatched", "Locked")]
    public async Task Payout_account_declared_in_the_dossier_opens_only_when_the_farm_is_approved(bool renamed, string match, string status)
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        await using (var db = fixture.OpenDb())
            await db.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, "Draft"));
        var refreshed = (await (await owner.PostAsync("/api/auth/refresh", null)).Content.ReadFromJsonAsync<AuthResponse>())!;
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);

        const string path = "/api/me/payout-account?ownerType=Operator";
        var saved = await owner.PutAsJsonAsync(path, new { bankCode = "VCB", accountNo = Random.Shared.NextInt64(1000000000, 9999999999).ToString(), accountHolderName = "HO NUOI VI02" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        async Task<(string?, string?)> Account()
        {
            var account = (await owner.GetFromJsonAsync<JsonElement>(path)).GetProperty("account");
            return (account.GetProperty("nameMatchStatus").GetString(), account.GetProperty("status").GetString());
        }
        Assert.Equal(("Matched", "Pending"), await Account());

        await using (var db = fixture.OpenDb())
            await db.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Status, "Submitted").SetProperty(o => o.LegalName, renamed ? "Hộ nuôi tên khác" : "Hộ nuôi VI02"));
        // Đang chờ duyệt thì hồ sơ khoá, tài khoản cũng không đổi được.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await owner.PutAsJsonAsync(path, new { bankCode = "VCB", accountNo = "1234567890", accountHolderName = "HO NUOI VI02" })).StatusCode);

        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 10 })).EnsureSuccessStatusCode();
        Assert.Equal((match, status), await Account());
    }

    /// <summary>Admin chỉ ra phần địa chỉ sai: chủ trại sửa được phần đó, phần khác khoá, rồi gửi lại được.</summary>
    [Fact]
    public async Task Rejected_profile_only_opens_the_sections_admin_marked_and_can_be_resubmitted()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        var unknown = await admin.PostAsJsonAsync($"/api/admin/operators/{id}/reject", new { reason = "Sai", sections = new[] { "Khac" } });
        Assert.Equal("operator.invalid_section", (await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/reject", new { reason = "Sai vị trí trại", sections = new[] { "Location" } })).EnsureSuccessStatusCode();
        // Số giấy dạng cũ nằm trong phần đang khoá: chủ trại không sửa được nên không bị chặn.
        await using (var seed = fixture.OpenDb())
            await seed.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.BusinessRegNo, "HKD-cũ-01"));

        var me = await owner.GetFromJsonAsync<JsonElement>("/api/operators/me");
        Assert.Equal("Location", Assert.Single(me.GetProperty("rejectedSections").EnumerateArray()).GetString());
        object Body(string name, string address) => new
        {
            partyType = "Household", legalName = name, taxCode = me.GetProperty("taxCode").GetString(),
            businessRegNo = me.GetProperty("businessRegNo").GetString(), farmAddress = address, farmLatitude = 8.758123m, farmLongitude = 104.996456m,
        };
        async Task Locked(HttpResponseMessage r)
            => Assert.Equal("operator.section_locked", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var legalName = me.GetProperty("legalName").GetString()!;
        await Locked(await owner.PutAsJsonAsync("/api/operators/me", Body("Tên khác", "Cà Mau")));
        using var bitmap = new SkiaSharp.SKBitmap(12, 12);
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        MultipartFormDataContent Form(bool certificate)
        {
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(png.ToArray());
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            if (certificate) form.Add(new StringContent("BusinessRegistration"), "DocType");
            form.Add(file, "File", "anh.png");
            return form;
        }
        await Locked(await owner.PostAsync("/api/operators/me/farm-photos", Form(false)));
        await Locked(await owner.PostAsync("/api/me/party/documents", Form(true)));

        (await owner.PutAsJsonAsync("/api/operators/me", Body(legalName, "Năm Căn, Cà Mau"))).EnsureSuccessStatusCode();
        var resent = await owner.PostAsync("/api/operators/me/submit", null);
        Assert.Equal(HttpStatusCode.OK, resent.StatusCode);
        await using var db = fixture.OpenDb();
        var op = await db.Operators.SingleAsync(o => o.OperatorId == id);
        Assert.Equal(("Submitted", "Năm Căn, Cà Mau"), (op.Status, op.FarmAddress));
    }

    [Theory]
    [InlineData("approve", "Draft")]
    [InlineData("approve", "Rejected")]
    [InlineData("reject", "Approved")]
    [InlineData("reject", "Suspended")]
    [InlineData("suspend", "Submitted")]
    [InlineData("suspend", "Suspended")]
    [InlineData("reinstate", "Submitted")]
    [InlineData("reinstate", "Approved")]
    public async Task Invalid_transitions_do_not_write_audit(string action, string status)
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner, false);
        await using var db = fixture.OpenDb();
        await db.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, status));
        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/{action}", new { approvedSlotCapacity = 10, reason = "test" })).StatusCode);
        Assert.False(await db.AuditLogs.AnyAsync(a => a.EntityId == id && a.EntityType == "operator"));
        Assert.Equal(status, (await db.Operators.FindAsync(id))!.Status);
    }

    [Fact]
    public async Task Invalid_capacity_and_missing_operator_and_revoked_admin_are_rejected()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (admin, auth) = await UserAsync(Roles.PlatformAdmin);
        foreach (var body in new object[] { new { }, new { approvedSlotCapacity = -1 }, new { approvedSlotCapacity = 1.5 }, new { approvedSlotCapacity = 2147483648L } })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/admin/operators/9223372036854775807/approve", new { approvedSlotCapacity = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 10 })).StatusCode);
        await using var db = fixture.OpenDb();
        await db.AppUserRoles.Where(r => r.UserId == auth.User.UserId && r.RoleCode == Roles.PlatformAdmin).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/admin/operators")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 10 })).StatusCode);
    }

    [Fact]
    public async Task Concurrent_decisions_have_one_winner_and_audit_chain_does_not_fork()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        var results = await Task.WhenAll(
            admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 10 }),
            admin.PostAsJsonAsync($"/api/admin/operators/{id}/reject", new { reason = "test" }));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        var (other, _) = await UserAsync();
        var otherId = await OperatorAsync(other);
        var (third, _) = await UserAsync();
        var thirdId = await OperatorAsync(third);
        var concurrent = await Task.WhenAll(
            admin.PostAsJsonAsync($"/api/admin/operators/{otherId}/approve", new { approvedSlotCapacity = 1 }),
            admin.PostAsJsonAsync($"/api/admin/operators/{thirdId}/approve", new { approvedSlotCapacity = 2 }));
        Assert.All(concurrent, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        await using var db = fixture.OpenDb();
        Assert.Single(await db.AuditLogs.Where(a => a.EntityId == id && a.EntityType == "operator" &&
            (a.ActionType == "approve" || a.ActionType == "reject")).ToListAsync());
        var rows = await db.AuditLogs.OrderBy(a => a.AuditId).ToListAsync();
        string? previous = null;
        foreach (var row in rows)
        {
            Assert.Equal(previous, row.PrevHash);
            var content = JsonSerializer.Serialize(new { entityType = row.EntityType, entityId = row.EntityId,
                actionType = row.ActionType, oldValue = row.OldValue, newValue = row.NewValue,
                actorUserId = row.ActorUserId, occurredAt = row.OccurredAt });
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((previous ?? "") + content))), row.RowHash);
            previous = row.RowHash;
        }
    }

    [Fact]
    public async Task Audit_failure_rolls_back_operator_and_audit_together()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (_, adminAuth) = await UserAsync(Roles.PlatformAdmin);
        await using var failing = fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddDbContext<AppDbContext>(options => options.AddInterceptors(new FailAfterSave()))));
        using var client = failing.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);
        Assert.Equal(HttpStatusCode.InternalServerError,
            (await client.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 100 })).StatusCode);
        await using var db = fixture.OpenDb();
        var op = (await db.Operators.FindAsync(id))!;
        Assert.Equal("Submitted", op.Status);
        Assert.Equal(0, op.ApprovedSlotCapacity);
        Assert.Null(op.ApprovedAt);
        Assert.Null(op.ApprovedBy);
        Assert.False(await db.AuditLogs.AnyAsync(a => a.EntityType == "operator" && a.EntityId == id));
    }

    private sealed class FailAfterSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("VI02 test: fail before transaction commit");
        }
    }

    [Fact]
    public async Task Shared_audit_writer_failure_rolls_back_operator_and_audit_together()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (_, adminAuth) = await UserAsync(Roles.PlatformAdmin);
        await using var failing = fixture.Factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
            services.AddScoped<IAuditLog, FailAfterAuditWrite>()));
        using var client = failing.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        Assert.Equal(HttpStatusCode.InternalServerError,
            (await client.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 100 })).StatusCode);

        await using var db = fixture.OpenDb();
        var op = (await db.Operators.FindAsync(id))!;
        Assert.Equal("Submitted", op.Status);
        Assert.Equal(0, op.ApprovedSlotCapacity);
        Assert.Null(op.ApprovedAt);
        Assert.Null(op.ApprovedBy);
        Assert.False(await db.AuditLogs.AnyAsync(a => a.EntityType == "operator" && a.EntityId == id));
    }

    private sealed class FailAfterAuditWrite(AppDbContext db, ICurrentUser me, TimeProvider clock) : IAuditLog
    {
        private readonly AuditLogService inner = new(db, me, clock);

        public Task LockAsync(CancellationToken ct) => inner.LockAsync(ct);

        public Task WriteAsync(string entityType, long entityId, string action, object? oldValue, object? newValue, CancellationToken ct)
            => WriteAsync(entityType, entityId, action, oldValue, newValue, clock.GetUtcNow(), ct);

        public async Task WriteAsync(string entityType, long entityId, string action, object? oldValue, object? newValue,
            DateTimeOffset occurredAt, CancellationToken ct)
        {
            await inner.WriteAsync(entityType, entityId, action, oldValue, newValue, occurredAt, ct);
            throw new InvalidOperationException("VI02 test: shared audit writer failed after saving");
        }

        public Task<AuditChainResult> VerifyChainAsync(long? fromAuditId, long? toAuditId, CancellationToken ct)
            => inner.VerifyChainAsync(fromAuditId, toAuditId, ct);
    }

    [Fact]
    public async Task Suspended_operator_can_appeal_and_admin_can_reinstate()
    {
        var (owner, _) = await UserAsync();
        var id = await OperatorAsync(owner);
        var (admin, _) = await UserAsync(Roles.PlatformAdmin);
        (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/approve", new { approvedSlotCapacity = 1000 })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/admin/operators/{id}/suspend", new { reason = "Thiếu nhật ký 3 ngày" })).EnsureSuccessStatusCode();

        var meSuspended = await owner.GetFromJsonAsync<JsonElement>("/api/operators/me");
        Assert.Equal("Suspended", meSuspended.GetProperty("status").GetString());
        Assert.Equal("Thiếu nhật ký 3 ngày", meSuspended.GetProperty("suspensionReason").GetString());
        Assert.Equal(JsonValueKind.Null, meSuspended.GetProperty("appealReason").ValueKind);

        var appealRes = await owner.PostAsJsonAsync("/api/operators/me/appeal", new { reason = "Đã khắc phục cảm biến và ghi bù" });
        Assert.Equal(HttpStatusCode.OK, appealRes.StatusCode);
        var appealBody = await appealRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Đã khắc phục cảm biến và ghi bù", appealBody.GetProperty("appealReason").GetString());
        Assert.Equal("Thiếu nhật ký 3 ngày", appealBody.GetProperty("suspensionReason").GetString());

        var adminPage = await admin.GetFromJsonAsync<JsonElement>("/api/admin/operators?status=Suspended&page=1&pageSize=100");
        var row = adminPage.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("operatorId").GetInt64() == id);
        Assert.Equal("Thiếu nhật ký 3 ngày", row.GetProperty("suspensionReason").GetString());
        Assert.Equal("Đã khắc phục cảm biến và ghi bù", row.GetProperty("appealReason").GetString());

        var reinstateRes = await admin.PostAsJsonAsync($"/api/admin/operators/{id}/reinstate", new { reason = "Đã kiểm tra khắc phục" });
        Assert.Equal(HttpStatusCode.OK, reinstateRes.StatusCode);
        Assert.Equal("Approved", (await reinstateRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await owner.PostAsJsonAsync("/api/operators/me/appeal", new { reason = "Kháng nghị lại" })).StatusCode);

        await using var db = fixture.OpenDb();
        var op = await db.Operators.SingleAsync(o => o.OperatorId == id);
        Assert.Equal("Approved", op.Status);
        var farmerRole = await db.PartnerRoles.SingleAsync(r => r.PartyId == op.PartyId && r.RoleType == "Farmer" && r.ValidTo == null);
        Assert.Equal("Active", farmerRole.Status);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var auditResult = await scope.ServiceProvider.GetRequiredService<IAuditLog>().VerifyChainAsync(null, null, CancellationToken.None);
        Assert.True(auditResult.IsValid);
    }

}
