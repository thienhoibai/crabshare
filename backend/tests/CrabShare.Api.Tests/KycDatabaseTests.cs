using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Accounts;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Ekyc;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CrabShare.Api.Tests;

[Trait("Category", "Database")]
[Collection("KycDatabase")]
public class KycDatabaseTests(KycDatabaseFixture fixture) : IClassFixture<KycDatabaseFixture>
{
    private static HttpClient Client(WebApplicationFactory<Program> factory, long userId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", userId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Role", Roles.Investor);
        return client;
    }

    private WebApplicationFactory<Program> WithProvider(IEkycProvider provider)
        => fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.Replace(ServiceDescriptor.Singleton(provider))));

    [Fact]
    public async Task New_investor_has_no_previous_check()
    {
        var userId = await fixture.CreateInvestorAsync();
        using var client = Client(fixture.Factory, userId);
        var result = await client.GetFromJsonAsync<KycStatusResponse>("/api/me/kyc");
        Assert.Equal("Unverified", result!.VerificationStatus);
        Assert.Null(result.VerifiedAt);
        Assert.Null(result.LastCheck);
    }

    [Theory]
    [InlineData("Someone Else")]
    [InlineData(null)]
    public async Task Passing_provider_result_requires_a_matching_name(string? cardName)
    {
        var userId = await fixture.CreateInvestorAsync();
        using var factory = WithProvider(new RecordingProvider(new(true, "NAME-CHECK", cardName, null, NewIdNumber())));
        using var client = Client(factory, userId);
        using var images = KycControllerTests.Images();
        var response = await client.PostAsync("/api/kyc/ekyc", images);
        var result = (await response.Content.ReadFromJsonAsync<KycStatusResponse>())!;
        Assert.Equal("Rejected", result.VerificationStatus);
        Assert.Equal("Failed", result.LastCheck!.Result);
        Assert.NotNull(result.LastCheck.FailureReason);
    }

    [Fact]
    public async Task Passing_ekyc_persists_only_result_and_verifies_the_current_investor()
    {
        var userId = await fixture.CreateInvestorAsync();
        var otherUserId = await fixture.CreateInvestorAsync();
        var idNumber = NewIdNumber();
        var provider = new RecordingProvider(new(true, "TEST-PASS", "KYC Test", null, idNumber),
            () => Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.UploadTempRoot)));
        using var factory = WithProvider(provider);
        using var client = Client(factory, userId);
        // Vượt ngưỡng temp-file 64 KB mặc định của ASP.NET; nội dung chỉ gửi tới provider.
        var bytes = new byte[96 * 1024];
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jC9sAAAAASUVORK5CYII=").CopyTo(bytes, 0);
        using var form = KycControllerTests.Images(bytes: bytes);
        form.Add(new StringContent(otherUserId.ToString()), "userId"); // Không cho client chọn chủ hồ sơ.
        using var response = await client.PostAsync("/api/kyc/ekyc", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<KycStatusResponse>())!;
        Assert.Equal("Verified", result.VerificationStatus);
        Assert.NotNull(result.VerifiedAt);
        Assert.Equal("Passed", result.LastCheck!.Result);
        Assert.NotNull(result.LastCheck.ConsentAt);
        Assert.Equal("TEST-PASS", result.LastCheck.ProviderReference);
        Assert.Null(result.LastCheck.FailureReason);
        Assert.Equal(1, provider.Calls);
        Assert.All(provider.Received, received => Assert.Equal(bytes, received));
        Assert.All(provider.Streams, stream => Assert.Throws<ObjectDisposedException>(() => stream.ReadByte()));
        Assert.False(Directory.Exists(fixture.StorageRoot));

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var investor = (await db.Investors.FindAsync(userId))!;
        Assert.Equal("Verified", investor.VerificationStatus);
        Assert.Equal(PartyDirectory.RelatedIdDigest(db, idNumber), investor.IdNumberDigest);
        Assert.NotEqual(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(idNumber))), investor.IdNumberDigest);
        Assert.Equal(idNumber[^4..], investor.IdNumberLast4);
        Assert.False(result.NeedsIdNumber);
        await AssertNumberIsNowhereElseAsync(idNumber);
        Assert.Equal("Unverified", (await db.Investors.FindAsync(otherUserId))!.VerificationStatus);
        var check = Assert.Single(await db.KycChecks.Where(c => c.UserId == userId).ToListAsync());
        Assert.Equal("EkycIdFace", check.CheckType);
        Assert.Equal("Passed", check.Result);
        var audit = Assert.Single(await db.AuditLogs.Where(a => a.ActorUserId == userId).ToListAsync());
        Assert.DoesNotContain("KYC Test", audit.NewValue!);
        Assert.Contains("\"hasIdNumber\":false", audit.OldValue);
        Assert.Contains("\"hasIdNumber\":true", audit.NewValue);
        AssertAuditHash(audit);
        var read = await client.GetFromJsonAsync<KycStatusResponse>("/api/me/kyc");
        Assert.Equal(check.UserRecordId, read!.LastCheck!.Id);
    }

    [Fact]
    public async Task Failed_verification_can_be_retried_and_latest_ekyc_ignores_bank_checks()
    {
        var userId = await fixture.CreateInvestorAsync();
        using var failedFactory = WithProvider(new RecordingProvider(new(false, "TEST-FAIL", null, "Face mismatch")));
        using var failedClient = Client(failedFactory, userId);
        using (var form = KycControllerTests.Images())
        using (var response = await failedClient.PostAsync("/api/kyc/ekyc", form))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<KycStatusResponse>())!;
            Assert.Equal("Rejected", result.VerificationStatus);
            Assert.Null(result.VerifiedAt);
            Assert.Equal("Failed", result.LastCheck!.Result);
            Assert.Equal("Face mismatch", result.LastCheck.FailureReason);
        }
        using var client = Client(fixture.Factory, userId); // FakeEkycProvider mặc định trả đạt.
        using (var form = KycControllerTests.Images())
        using (var response = await client.PostAsync("/api/kyc/ekyc", form))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.KycChecks.Add(new KycCheck
        {
            UserId = userId, CheckType = "BankNameMatch", Result = "Failed",
            CheckedAt = DateTimeOffset.UtcNow.AddDays(1), CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var latest = await client.GetFromJsonAsync<KycStatusResponse>("/api/me/kyc");
        Assert.Equal("Verified", latest!.VerificationStatus);
        Assert.Equal("EkycIdFace", latest.LastCheck!.CheckType);
        Assert.Equal("Passed", latest.LastCheck.Result);
        var audit = await db.AuditLogs.OrderBy(a => a.AuditId).ToListAsync();
        for (var i = 0; i < audit.Count; i++)
        {
            Assert.Equal(i == 0 ? null : audit[i - 1].RowHash, audit[i].PrevHash);
            AssertAuditHash(audit[i]);
        }
    }

    [Theory]
    [InlineData("Verified", HttpStatusCode.Conflict, "kyc.already_verified")]
    [InlineData("Locked", HttpStatusCode.Forbidden, "auth.locked")]
    public async Task Verified_or_locked_users_cannot_submit_again(string status, HttpStatusCode expected, string code)
    {
        var userId = status == "Verified"
            ? await fixture.CreateInvestorAsync(status, NewIdNumber()) : await fixture.CreateInvestorAsync();
        if (status == "Locked")
        {
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.AppUsers.FindAsync(userId))!.Status = "Locked";
            await db.SaveChangesAsync();
        }
        var provider = new RecordingProvider(new(true, "SHOULD-NOT-BE-CALLED", null, null));
        using var factory = WithProvider(provider);
        using var client = Client(factory, userId);
        using var form = KycControllerTests.Images();
        using var response = await client.PostAsync("/api/kyc/ekyc", form);
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Forged_image_headers_do_not_reach_provider_or_change_kyc()
    {
        var userId = await fixture.CreateInvestorAsync();
        var provider = new RecordingProvider(new(true, "SHOULD-NOT-BE-CALLED", null, null));
        using var factory = WithProvider(provider);
        using var client = Client(factory, userId);
        using var form = KycControllerTests.Images(bytes: Encoding.UTF8.GetBytes("This is not a PNG image."));
        using var response = await client.PostAsync("/api/kyc/ekyc", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, provider.Calls);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.KycChecks.AnyAsync(c => c.UserId == userId));
        Assert.Equal("Unverified", (await db.Investors.FindAsync(userId))!.VerificationStatus);
    }

    private static void AssertAuditHash(AuditLog audit)
    {
        var content = JsonSerializer.Serialize(new
        {
            entityType = audit.EntityType, entityId = audit.EntityId, actionType = audit.ActionType,
            oldValue = audit.OldValue, newValue = audit.NewValue, actorUserId = audit.ActorUserId, occurredAt = audit.OccurredAt,
        });
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((audit.PrevHash ?? "") + content))), audit.RowHash);
        Assert.Matches("^[0-9a-f]{64}$", audit.RowHash);
    }

    [Fact]
    public async Task Missing_consent_returns_400_without_calling_provider_or_saving_results()
    {
        var userId = await fixture.CreateInvestorAsync();
        var provider = new RecordingProvider(new(true, "SHOULD-NOT-BE-CALLED", null, null));
        using var factory = WithProvider(provider);
        using var client = Client(factory, userId);
        using var form = KycControllerTests.Images(consent: false);
        using var response = await client.PostAsync("/api/kyc/ekyc", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, provider.Calls);
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.KycChecks.AnyAsync(c => c.UserId == userId));
        Assert.False(await db.AuditLogs.AnyAsync(a => a.ActorUserId == userId));
        Assert.Equal("Unverified", (await db.Investors.FindAsync(userId))!.VerificationStatus);
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.UploadTempRoot));
        Assert.False(Directory.Exists(fixture.StorageRoot));
    }

    [Fact]
    public async Task Concurrent_submissions_for_one_investor_record_only_one_success()
    {
        var userId = await fixture.CreateInvestorAsync();
        using var first = Client(fixture.Factory, userId);
        using var second = Client(fixture.Factory, userId);
        using var firstForm = KycControllerTests.Images();
        using var secondForm = KycControllerTests.Images();
        var responses = await Task.WhenAll(first.PostAsync("/api/kyc/ekyc", firstForm), second.PostAsync("/api/kyc/ekyc", secondForm));
        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        }
        finally { foreach (var response in responses) response.Dispose(); }
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.KycChecks.CountAsync(c => c.UserId == userId));
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.ActorUserId == userId));
    }

    [Fact]
    public async Task Concurrent_investors_keep_the_audit_chain_connected()
    {
        var firstId = await fixture.CreateInvestorAsync();
        var secondId = await fixture.CreateInvestorAsync();
        using var first = Client(fixture.Factory, firstId);
        using var second = Client(fixture.Factory, secondId);
        using var firstForm = KycControllerTests.Images();
        using var secondForm = KycControllerTests.Images();
        var responses = await Task.WhenAll(first.PostAsync("/api/kyc/ekyc", firstForm), second.PostAsync("/api/kyc/ekyc", secondForm));
        try { Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode)); }
        finally { foreach (var response in responses) response.Dispose(); }
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = await db.AuditLogs.OrderBy(a => a.AuditId).ToListAsync();
        for (var i = 0; i < audit.Count; i++)
        {
            Assert.Equal(i == 0 ? null : audit[i - 1].RowHash, audit[i].PrevHash);
            AssertAuditHash(audit[i]);
        }
    }

    // ---------- Một CCCD một tài khoản nhà đầu tư ----------

    private const string AlreadyUsedMessage =
        "Giấy tờ này đã được dùng cho một tài khoản nhà đầu tư. Hãy đăng nhập tài khoản đó hoặc liên hệ hỗ trợ.";

    private static string NewIdNumber() => $"001{Random.Shared.Next(1_000_000_000):D9}";

    private static async Task<HttpResponseMessage> SubmitAsync(HttpClient client)
    {
        using var form = KycControllerTests.Images();
        return await client.PostAsync("/api/kyc/ekyc", form);
    }

    private static async Task<(string? Code, string Detail)> ErrorAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (problem.GetProperty("code").GetString(), problem.GetProperty("detail").GetString()!);
    }

    private async Task<T> Db<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<Investor> InvestorAsync(long userId)
        => Db(db => db.Investors.AsNoTracking().Include(i => i.User).SingleAsync(i => i.UserId == userId));

    private Task<List<KycCheck>> ChecksAsync(long userId)
        => Db(db => db.KycChecks.AsNoTracking().Where(c => c.UserId == userId).ToListAsync());

    /// <summary>Số CCCD không nằm trong nhật ký kiểm toán hay lần xác minh nào.</summary>
    private Task AssertNumberIsNowhereElseAsync(string idNumber) => Db(async db =>
    {
        Assert.False(await db.AuditLogs.AnyAsync(a => a.OldValue!.Contains(idNumber) || a.NewValue!.Contains(idNumber)));
        Assert.False(await db.KycChecks.AnyAsync(c => c.ProviderRef!.Contains(idNumber) || c.FailureReason!.Contains(idNumber)));
        return true;
    });

    /// <summary>Lần kiểm không đạt: trạng thái như mong đợi, không ghi số CCCD, có đúng một lần kiểm Failed kèm lý do.</summary>
    private async Task AssertRefusedAsync(long userId, string status, string reason)
    {
        var investor = await InvestorAsync(userId);
        Assert.Equal(status, investor.VerificationStatus);
        Assert.Equal(status == "Verified", investor.VerifiedAt is not null);
        Assert.Null(investor.IdNumberDigest);
        Assert.Null(investor.IdNumberLast4);
        var check = Assert.Single(await ChecksAsync(userId));
        Assert.Equal("Failed", check.Result);
        Assert.Equal(reason, check.FailureReason);
        var audit = await Db(db => db.AuditLogs.SingleAsync(a => a.EntityType == "Investor" && a.EntityId == userId && a.ActionType == "VerifyIdentity"));
        Assert.Contains("\"hasIdNumber\":false", audit.NewValue);
    }

    [Theory]
    [InlineData("Unverified", "Rejected", false)]
    [InlineData("Verified", "Verified", false)]
    [InlineData("Unverified", "Rejected", true)]   // tài khoản cũ bị khoá vẫn giữ số CCCD
    public async Task Second_account_with_the_same_id_number_is_refused_without_revealing_the_first(string before, string after, bool firstLocked)
    {
        var idNumber = NewIdNumber();
        var log = new CapturedLog();
        using var factory = WithProvider(new CardProvider(idNumber)).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddLogging(l => l.ClearProviders().AddProvider(log));
            s.PostConfigure<LoggerFilterOptions>(o => { o.Rules.Clear(); o.MinLevel = LogLevel.Trace; });
        }));
        var firstId = await fixture.CreateInvestorAsync(fullName: "Người Giữ Số Trước");
        using (var first = Client(factory, firstId))
        using (var passed = await SubmitAsync(first))
            Assert.Equal(HttpStatusCode.OK, passed.StatusCode);
        var owner = await InvestorAsync(firstId);
        if (firstLocked) await Db(db => db.AppUsers.Where(u => u.UserId == firstId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, "Locked")));

        var secondId = await fixture.CreateInvestorAsync(before);
        using var second = Client(factory, secondId);
        using var refused = await SubmitAsync(second);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(("kyc.id_already_used", AlreadyUsedMessage), await ErrorAsync(refused));
        await AssertRefusedAsync(secondId, after, AlreadyUsedMessage);
        foreach (var body in new[] { await refused.Content.ReadAsStringAsync(), await second.GetStringAsync("/api/me/kyc") })
            foreach (var secret in new[] { owner.User.Email, owner.User.FullName, idNumber, owner.IdNumberDigest! })
                Assert.DoesNotContain(secret, body);
        Assert.Equal(owner.IdNumberDigest, (await InvestorAsync(firstId)).IdNumberDigest);
        await AssertNumberIsNowhereElseAsync(idNumber);
        Assert.Contains(log.Lines, line => line.Contains("id_number_digest")); // câu SQL có vào log, nên phép kiểm dưới có ý nghĩa
        Assert.DoesNotContain(log.Lines, line => line.Contains(idNumber));
    }

    [Fact]
    public async Task Two_accounts_submitting_the_same_id_number_at_once_leave_exactly_one_verified()
    {
        var idNumber = NewIdNumber();
        using var factory = WithProvider(new CardProvider(idNumber));
        var ids = new[] { await fixture.CreateInvestorAsync(), await fixture.CreateInvestorAsync() };
        using var a = Client(factory, ids[0]);
        using var b = Client(factory, ids[1]);

        var responses = await Task.WhenAll(SubmitAsync(a), SubmitAsync(b));

        var loser = Assert.Single(responses, r => r.StatusCode != HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, loser.StatusCode);
        Assert.Equal("kyc.id_already_used", (await ErrorAsync(loser)).Code);
        var investors = new[] { await InvestorAsync(ids[0]), await InvestorAsync(ids[1]) };
        Assert.Equal(["Rejected", "Verified"], investors.Select(i => i.VerificationStatus).Order());
        Assert.NotNull(investors.Single(i => i.VerificationStatus == "Verified").IdNumberDigest);
        await AssertRefusedAsync(investors.Single(i => i.VerificationStatus == "Rejected").UserId, "Rejected", AlreadyUsedMessage);
    }

    [Fact]
    public async Task Id_number_taken_between_the_check_and_the_save_is_still_reported_as_already_used()
    {
        var idNumber = NewIdNumber();
        var rivalId = await fixture.CreateInvestorAsync();
        var userId = await fixture.CreateInvestorAsync();
        using var factory = WithProvider(new CardProvider(idNumber)).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddDbContext<AppDbContext>(o => o.AddInterceptors(new RivalTakesNumber(rivalId)))));
        using var client = Client(factory, userId);

        using var response = await SubmitAsync(client);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(("kyc.id_already_used", AlreadyUsedMessage), await ErrorAsync(response));
        await AssertRefusedAsync(userId, "Rejected", AlreadyUsedMessage);
    }

    [Theory]
    [InlineData("Unverified", "Rejected")]
    [InlineData("Verified", "Verified")]
    public async Task Id_number_of_an_approved_operator_is_refused(string before, string after)
    {
        var idNumber = NewIdNumber();
        var farm = await CreateOperatorAsync(idNumber, "Approved");
        var userId = await fixture.CreateInvestorAsync(before);
        using var factory = WithProvider(new CardProvider(idNumber));
        using var client = Client(factory, userId);

        using var response = await SubmitAsync(client);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var (code, detail) = await ErrorAsync(response);
        Assert.Equal("kyc.id_belongs_to_operator", code);
        Assert.DoesNotContain(farm, await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain(idNumber, detail);
        await AssertRefusedAsync(userId, after, detail);
        await AssertNumberIsNowhereElseAsync(idNumber);
    }

    [Fact]
    public async Task Tax_code_of_an_operator_that_is_not_approved_does_not_block_the_investor()
    {
        var idNumber = NewIdNumber();
        await CreateOperatorAsync(idNumber, "Submitted");
        using var factory = WithProvider(new CardProvider(idNumber));
        using var client = Client(factory, await fixture.CreateInvestorAsync());
        using var response = await SubmitAsync(client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<string> CreateOperatorAsync(string taxCode, string status) => Db(async db =>
    {
        var now = DateTimeOffset.UtcNow;
        var farm = new Infrastructure.Persistence.Entities.Operator
        {
            LegalName = $"Hộ nuôi {Guid.NewGuid():N}", TaxCode = taxCode, BusinessRegNo = "KYC", FarmAddress = "Test", Status = status,
            CreatedAt = now, UpdatedAt = now,
        };
        db.Operators.Add(farm);
        await db.SaveChangesAsync();
        return farm.LegalName;
    });

    [Theory]
    [InlineData(null)]
    [InlineData("025123456")]        // CMND 9 số
    [InlineData("00109900123x")]
    [InlineData("0010990012345")]
    public async Task Passing_card_without_a_12_digit_number_is_a_failed_check(string? idNumber)
    {
        var userId = await fixture.CreateInvestorAsync();
        using var factory = WithProvider(new CardProvider(idNumber));
        using var client = Client(factory, userId);

        using var response = await SubmitAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Rejected", (await response.Content.ReadFromJsonAsync<KycStatusResponse>())!.VerificationStatus);
        await AssertRefusedAsync(userId, "Rejected", "Không đọc được số CCCD 12 chữ số trên giấy tờ.");
    }

    public static TheoryData<string, bool, string?> FailedCards => new()
    {
        { "Unverified", false, null }, { "Unverified", true, "Tên Người Khác" },
        { "Verified", false, null }, { "Verified", true, "Tên Người Khác" },
    };

    /// <summary>Lần xác minh trượt không giữ số CCCD (nếu giữ thì người lạ khoá được số của người khác) và không hạ người đã xác minh từ trước.</summary>
    [Theory]
    [MemberData(nameof(FailedCards))]
    public async Task Failed_check_never_keeps_the_id_number_and_never_downgrades_a_verified_investor(string before, bool passed, string? cardName)
    {
        var idNumber = NewIdNumber();
        var userId = await fixture.CreateInvestorAsync(before);
        var partyId = await Db(async db =>
        {
            var investor = await db.Investors.Include(i => i.User).SingleAsync(i => i.UserId == userId);
            var party = new Party
            {
                LegalName = investor.User.FullName, PartyType = "Individual", VerificationStatus = before, VerifiedAt = investor.VerifiedAt,
                RegisteredAt = investor.CreatedAt, CreatedAt = investor.CreatedAt, UpdatedAt = investor.CreatedAt,
            };
            db.Parties.Add(party);
            await db.SaveChangesAsync();
            investor.User.PartyId = party.PartyId;
            await db.SaveChangesAsync();
            return party.PartyId;
        });
        var original = await InvestorAsync(userId);
        using (var factory = WithProvider(new CardProvider(idNumber, passed, cardName)))
        using (var client = Client(factory, userId))
        using (var response = await SubmitAsync(client))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<KycStatusResponse>())!;
            Assert.Equal("Failed", result.LastCheck!.Result);
            Assert.Equal(before == "Verified", result.NeedsIdNumber);
        }

        var expected = before == "Verified" ? "Verified" : "Rejected";
        await AssertRefusedAsync(userId, expected, passed ? "Họ tên trên giấy tờ không khớp tên pháp lý trong hồ sơ." : "Ảnh mờ");
        Assert.Equal(original.VerifiedAt, (await InvestorAsync(userId)).VerifiedAt);
        var after = await Db(db => db.Parties.AsNoTracking().SingleAsync(p => p.PartyId == partyId));
        Assert.Equal(expected, after.VerificationStatus);
        Assert.Equal(original.VerifiedAt, after.VerifiedAt);
        Assert.Equal(before == "Verified", after.RejectReason is null);

        using var ownerFactory = WithProvider(new CardProvider(idNumber));
        using var owner = Client(ownerFactory, await fixture.CreateInvestorAsync());
        using var accepted = await SubmitAsync(owner);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task Investor_verified_before_id_numbers_were_kept_verifies_once_more()
    {
        var idNumber = NewIdNumber();
        var userId = await fixture.CreateInvestorAsync("Verified");
        using var factory = WithProvider(new CardProvider(idNumber));
        using var client = Client(factory, userId);
        Assert.True((await client.GetFromJsonAsync<KycStatusResponse>("/api/me/kyc"))!.NeedsIdNumber);

        using (var response = await SubmitAsync(client))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = (await response.Content.ReadFromJsonAsync<KycStatusResponse>())!;
            Assert.Equal("Verified", result.VerificationStatus);
            Assert.False(result.NeedsIdNumber);
        }

        Assert.Equal(idNumber[^4..], (await InvestorAsync(userId)).IdNumberLast4);
        Assert.False((await client.GetFromJsonAsync<KycStatusResponse>("/api/me/kyc"))!.NeedsIdNumber);
        using var again = await SubmitAsync(client);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("kyc.already_verified", (await ErrorAsync(again)).Code);
    }

    [Fact]
    public async Task Only_a_verified_investor_without_a_number_is_asked_for_it()
    {
        foreach (var status in new[] { "Unverified", "Rejected" })
        {
            using var client = Client(fixture.Factory, await fixture.CreateInvestorAsync(status));
            Assert.False((await client.GetFromJsonAsync<KycStatusResponse>("/api/me/kyc"))!.NeedsIdNumber);
        }
    }

    /// <summary>Đổi tên pháp lý đưa người đã có số CCCD về chưa xác minh: số đó vẫn là của họ, kể cả khi lần xác minh sau bị trượt.</summary>
    [Fact]
    public async Task Investor_keeps_the_own_number_across_a_failed_check_and_verifies_with_it_again()
    {
        var idNumber = NewIdNumber();
        var userId = await fixture.CreateInvestorAsync("Unverified", idNumber);
        var digest = (await InvestorAsync(userId)).IdNumberDigest;
        using (var factory = WithProvider(new CardProvider(idNumber, passed: false)))
        using (var client = Client(factory, userId))
            (await SubmitAsync(client)).Dispose();
        var failed = await InvestorAsync(userId);
        Assert.Equal("Rejected", failed.VerificationStatus);
        Assert.Equal(digest, failed.IdNumberDigest);

        using var passing = WithProvider(new CardProvider(idNumber));
        using var retry = Client(passing, userId);
        using var response = await SubmitAsync(retry);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var verified = await InvestorAsync(userId);
        Assert.Equal("Verified", verified.VerificationStatus);
        Assert.Equal(digest, verified.IdNumberDigest);
    }

    /// <summary>
    /// Người đã có số CCCD xác minh bằng thẻ mang số khác: giữ số cũ, chờ Admin gỡ sau khi xem giấy tờ.
    /// Câu trả lời như nhau dù số mới đã có tài khoản khác dùng hay chưa, để không dò được số của người khác.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Card_with_a_different_number_is_refused_and_the_verified_number_is_kept(bool usedByAnotherAccount)
    {
        const string message = "Số CCCD này khác số đã xác minh trước đó của tài khoản. Hãy liên hệ hỗ trợ để đổi giấy tờ.";
        string idNumber = NewIdNumber(), otherNumber = NewIdNumber();
        if (usedByAnotherAccount) await fixture.CreateInvestorAsync("Verified", otherNumber);
        var userId = await fixture.CreateInvestorAsync("Unverified", idNumber);
        var before = await InvestorAsync(userId);

        using (var factory = WithProvider(new CardProvider(otherNumber)))
        using (var client = Client(factory, userId))
        using (var response = await SubmitAsync(client))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal(("kyc.id_number_changed", message), await ErrorAsync(response));
        }

        var refused = await InvestorAsync(userId);
        Assert.Equal("Rejected", refused.VerificationStatus);
        Assert.Null(refused.VerifiedAt);
        Assert.Equal(before.IdNumberDigest, refused.IdNumberDigest);
        Assert.Equal(before.IdNumberLast4, refused.IdNumberLast4);
        var check = Assert.Single(await ChecksAsync(userId));
        Assert.Equal("Failed", check.Result);
        Assert.Equal(message, check.FailureReason);
        await AssertNumberIsNowhereElseAsync(idNumber);
        await AssertNumberIsNowhereElseAsync(otherNumber);
    }

    [Fact]
    public async Task Card_with_the_same_number_verifies_the_investor_again()
    {
        var idNumber = NewIdNumber();
        var userId = await fixture.CreateInvestorAsync("Unverified", idNumber);
        var before = await InvestorAsync(userId);
        using var factory = WithProvider(new CardProvider(idNumber));
        using var client = Client(factory, userId);

        using var response = await SubmitAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var verified = await InvestorAsync(userId);
        Assert.Equal("Verified", verified.VerificationStatus);
        Assert.NotNull(verified.VerifiedAt);
        Assert.Equal(before.IdNumberDigest, verified.IdNumberDigest);
        Assert.Equal(before.IdNumberLast4, verified.IdNumberLast4);
        Assert.Equal("Passed", Assert.Single(await ChecksAsync(userId)).Result);
    }

    /// <summary>Nhà cung cấp eKYC trả số CCCD cho trước; bỏ trống tên thì tên trên thẻ khớp hồ sơ.</summary>
    private sealed class CardProvider(string? idNumber, bool passed = true, string? cardName = null) : IEkycProvider
    {
        public Task<EkycResult> VerifyAsync(Stream front, Stream back, Stream selfie, string expectedName, CancellationToken ct)
            => Task.FromResult(new EkycResult(passed, "CARD-TEST", cardName ?? expectedName, passed ? null : "Ảnh mờ", idNumber));
    }

    /// <summary>Ngay trước khi lưu số CCCD, một tài khoản khác đã nhận đúng số đó, nên CSDL báo trùng ở chỉ mục duy nhất.</summary>
    internal sealed class RivalTakesNumber(long rivalId) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            var taken = eventData.Context!.ChangeTracker.Entries<Investor>()
                .Where(e => e.Property(i => i.IdNumberDigest).IsModified).Select(e => e.Entity.IdNumberDigest).SingleOrDefault();
            if (taken is not null)
                await eventData.Context.Database.ExecuteSqlAsync(
                    $"UPDATE dbo.investor SET id_number_digest = {taken}, id_number_last4 = '0000' WHERE user_id = {rivalId}", ct);
            return result;
        }
    }

    /// <summary>Giữ mọi dòng log ở mọi mức để kiểm số CCCD không lọt ra.</summary>
    internal sealed class CapturedLog : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Enqueue($"{formatter(state, exception)} {exception}");
        public void Dispose() { }
    }

    private sealed class RecordingProvider(EkycResult result, Action? onVerify = null) : IEkycProvider
    {
        public int Calls { get; private set; }
        public List<byte[]> Received { get; } = [];
        public List<Stream> Streams { get; } = [];

        public async Task<EkycResult> VerifyAsync(Stream front, Stream back, Stream selfie, string expectedName, CancellationToken ct)
        {
            Calls++;
            onVerify?.Invoke();
            foreach (var stream in new[] { front, back, selfie })
            {
                Streams.Add(stream);
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                Received.Add(buffer.ToArray());
            }
            return result;
        }
    }
}
