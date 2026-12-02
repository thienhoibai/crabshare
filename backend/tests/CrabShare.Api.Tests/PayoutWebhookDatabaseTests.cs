using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

/// <summary>
/// API ở chế độ nối ngân hàng giả lập (Payments:Provider = MockBank) trên CSDL test của góp vốn, với một ngân hàng đóng thế:
/// nhận lệnh chi và trả lời theo ý test (mặc định Pending), còn kết quả thì test tự gửi về qua webhook.
/// </summary>
public sealed class PayoutWebhookFixture : IAsyncLifetime
{
    public const string Secret = "payout-webhook-test-secret";

    public sealed record SentPayout(string Reference, long Amount, string FromAccountNo, long? Attempt, string? Signature, string Body);

    /// <summary>Ngân hàng đóng thế: ghi lại lệnh chi nhận được; <see cref="NextStatus"/> là câu trả lời cho lệnh kế tiếp.</summary>
    public sealed class StubBank
    {
        public List<SentPayout> Payouts { get; } = [];
        public string NextStatus { get; set; } = "Pending";
    }

    private sealed class StubBankHandler(StubBank bank) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            var answer = "{}";
            if (request.RequestUri!.AbsolutePath == "/api/v1/payouts")
            {
                var json = JsonDocument.Parse(body).RootElement;
                var attempt = json.GetProperty("attempt");
                bank.Payouts.Add(new SentPayout(json.GetProperty("reference").GetString()!, json.GetProperty("amount").GetInt64(),
                    json.GetProperty("fromAccountNo").GetString()!, attempt.ValueKind == JsonValueKind.Number ? attempt.GetInt64() : null,
                    request.Headers.TryGetValues(WebhookSignature.Header, out var values) ? values.Single() : null, body));
                var status = bank.NextStatus;
                bank.NextStatus = "Pending";
                answer = status == "Failed"
                    ? """{"payoutId":"MBL-STUB-1","status":"Failed","providerTxnId":null,"error":"Ngân hàng đóng thế từ chối"}"""
                    : """{"payoutId":"MBL-STUB-1","status":"Pending","providerTxnId":null,"error":null}""";
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }

    public FundingDatabaseFixture Db { get; } = new();
    public StubBank Bank { get; } = new();

    /// <summary>API nối ngân hàng đóng thế.</summary>
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public long OperatorId => Db.OperatorId;
    public AppDbContext OpenDb() => Db.OpenDb();

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        Factory = Db.Factory.WithWebHostBuilder(builder => builder
            .UseSetting("Payments:Provider", PaymentOptions.MockBankProvider)
            .UseSetting("Payments:MockBank:BaseUrl", "http://mockbank.test")
            .UseSetting("Payments:MockBank:SyncAccounts", "false")
            .UseSetting("Payments:WebhookSecret", Secret)
            .ConfigureTestServices(services => services.AddHttpClient(MockBankPaymentGateway.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new StubBankHandler(Bank))));
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Db.DisposeAsync();
    }
}

/// <summary>
/// Webhook báo kết quả lệnh chi của trung gian thanh toán (<c>POST /api/webhooks/payout-result</c>): kiểm chữ ký, chống xử lý trùng theo
/// mã giao dịch, tiền nguyên đồng, ghi vết; lệnh gửi sang ngân hàng dừng ở Sent tới khi có kết quả; kết quả từ chối của lần gửi cũ không
/// làm hỏng lần gửi mới; ngân hàng báo đã chi thì ghi nhận kể cả khi lần gửi bị đứt giữa chừng; cổng mặc định thì không có endpoint này.
/// </summary>
[Trait("Category", "Database")]
public class PayoutWebhookDatabaseTests(PayoutWebhookFixture fixture) : IClassFixture<PayoutWebhookFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string WebhookUrl = "/api/webhooks/payout-result";
    private const string Password = "Test-password-123";

    private async Task<HttpClient> UserAsync(string fullName, string? extraRole = null, string? memberRole = null)
    {
        var email = $"payout-webhook-{Guid.NewGuid():N}@test.local";
        var anon = fixture.Factory.CreateClient();
        (await anon.PostAsJsonAsync("/api/auth/register", new { email, password = Password, fullName, phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Customer" })).EnsureSuccessStatusCode();
        await using (var db = fixture.OpenDb())
        {
            var userId = await db.AppUsers.Where(u => u.Email == email).Select(u => u.UserId).SingleAsync();
            var now = DateTimeOffset.UtcNow;
            if (extraRole is not null) db.AppUserRoles.Add(new AppUserRole { UserId = userId, RoleCode = extraRole, GrantedAt = now, CreatedAt = now });
            if (memberRole is not null)
                db.OperatorMembers.Add(new OperatorMember { UserId = userId, OperatorId = fixture.OperatorId, MemberRole = memberRole, JoinedAt = now, CreatedAt = now });
            await db.SaveChangesAsync();
        }
        var client = fixture.Factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<AuthResponse>())!.AccessToken);
        return client;
    }

    private sealed record Sent(long InstructionId, string AccountNo, long Attempt, HttpClient Admin);

    /// <summary>
    /// Lô đã chốt đủ vốn, hợp đồng đủ chữ ký; đợt 1 (3.000.000 đ) được xin và được Admin duyệt. <paramref name="send"/> = true thì Admin gửi
    /// lệnh chi sang ngân hàng (đóng thế trả <paramref name="bankAnswer"/>). Trả về lệnh chi, số tài khoản Lô và dấu lần gửi ngân hàng nhận được.
    /// </summary>
    private async Task<Sent> InstructionAsync(bool send = true, string bankAnswer = "Pending")
    {
        long investorId;
        var code = $"TP-{Guid.NewGuid():N}"[..20];
        await using (var db = fixture.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var investor = new AppUser
            {
                Email = $"inv-payout-{Guid.NewGuid():N}@test.local", FullName = "Nhà đầu tư webhook chi", PasswordHash = "test-only", Status = "Active",
                CreatedAt = now, UpdatedAt = now,
                Investor = new Investor { InvestorKind = "Individual", VerificationStatus = "Verified", VerifiedAt = now, CreatedAt = now },
            };
            db.AppUsers.Add(investor);
            await db.SaveChangesAsync();
            investorId = investor.UserId;
            var template = await db.ContractTemplates.FirstAsync(t => t.Status == "Active");
            var batch = new Batch
            {
                BatchCode = code, OperatorId = fixture.OperatorId, CrabType = "FatteningMudCrab", Title = "Lô test webhook lệnh chi",
                SeedQuantity = 100, ExpectedOutputKg = 40, CycleDays = 90, RestockCutoffDays = 15,
                MinViableCapital = 5_000_000, TargetCapital = 10_000_000, MaxCapital = 10_000_000, MinContribution = 1_000_000,
                OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
                Status = "Funding", FundingOpenAt = now.AddDays(-20), FundingDeadline = now.AddDays(-10),
                CapitalClosedAt = now.AddDays(-10), TotalConfirmedCapital = 6_000_000, CreatedAt = now, UpdatedAt = now,
                BatchAccount = new BatchAccount { ProviderName = "Sandbox", ProviderAccountNo = "SBX" + code[3..], Status = "Open", OpenedAt = now, CreatedAt = now, UpdatedAt = now },
            };
            batch.Contributions.Add(new Contribution
            {
                InvestorId = investorId, Amount = 6_000_000, Status = "Confirmed", ReservedAt = now.AddDays(-15), ExpiresAt = now.AddDays(-15).AddMinutes(30),
                ConfirmedAt = now.AddDays(-15), CreatedAt = now, UpdatedAt = now,
                InvestmentContract = new InvestmentContract
                {
                    ContractNo = "HD-W-" + Guid.NewGuid().ToString("N")[..12], TemplateId = template.ContractRecordId, Status = "FullySigned",
                    SigningMethod = "DigitalSignature", DraftHash = new string('a', 64), FinalHash = new string('b', 64), FullySignedAt = now.AddDays(-9),
                    CreatedAt = now, UpdatedAt = now,
                },
            });
            batch.DisbursementTranches.Add(new DisbursementTranche
            {
                TrancheNo = 1, PlannedAmount = 3_000_000m, PlannedDate = DateOnly.FromDateTime(now.AddDays(-1).UtcDateTime), UnlockCondition = "Điều kiện đợt 1",
                Status = "Planned", CreatedAt = now, UpdatedAt = now,
            });
            db.Batches.Add(batch);
            await db.SaveChangesAsync();
        }

        var owner = await UserAsync("Chủ hộ webhook chi", Roles.OperatorMember, "Owner");
        var saved = await owner.PutAsJsonAsync("/api/me/payout-account?ownerType=Operator", new
        {
            bankCode = "VCB", accountNo = Random.Shared.NextInt64(1000000000, 9999999999).ToString(), accountHolderName = "HTX Test góp vốn",
        });
        saved.EnsureSuccessStatusCode();
        var admin = await UserAsync("Admin webhook chi", Roles.PlatformAdmin);
        var requested = (await (await owner.PostAsync($"/api/batches/{code}/tranches/1/request", null)).Content.ReadFromJsonAsync<TrancheResponse>())!;
        var released = (await (await admin.PostAsync($"/api/admin/tranches/{requested.TrancheId}/release", null)).Content.ReadFromJsonAsync<TrancheResponse>())!;
        var instructionId = released.InstructionId!.Value;
        string accountNo;
        await using (var db = fixture.OpenDb())
            accountNo = await db.PaymentInstructions.Where(i => i.PaymentRecordId == instructionId).Select(i => i.BatchAccount.ProviderAccountNo).SingleAsync();
        if (!send) return new Sent(instructionId, accountNo, 0, admin);

        fixture.Bank.NextStatus = bankAnswer;
        var response = await admin.PostAsync($"/api/admin/payment-instructions/{instructionId}/send", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(bankAnswer == "Failed" ? "Failed" : "Sent", (await response.Content.ReadFromJsonAsync<PaymentInstructionResponse>())!.Status);
        var order = fixture.Bank.Payouts.Last(p => p.Reference == $"CHI{instructionId:D8}");
        return new Sent(instructionId, accountNo, order.Attempt!.Value, admin);
    }

    private static object Result(Sent sent, string status = "Succeeded", long amount = 3_000_000, string? providerTxnId = null,
        long? attempt = null, string? error = null, string? reference = null, string? accountNo = null) => new
    {
        providerTxnId = providerTxnId ?? $"MBO-TEST-{Guid.NewGuid():N}"[..30],
        reference = reference ?? $"CHI{sent.InstructionId:D8}",
        accountNo = accountNo ?? sent.AccountNo, amount, status, error,
        occurredAt = DateTimeOffset.UtcNow,
        attempt,
    };

    private Task<HttpResponseMessage> SendAsync(string body, string? signature = null, WebApplicationFactory<Program>? api = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, WebhookUrl) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (signature != "") request.Headers.Add(WebhookSignature.Header, signature ?? WebhookSignature.Compute(PayoutWebhookFixture.Secret, body));
        return (api ?? fixture.Factory).CreateClient().SendAsync(request);
    }

    private async Task<PayoutWebhookResult> WebhookAsync(object result)
    {
        var response = await SendAsync(JsonSerializer.Serialize(result, Json));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PayoutWebhookResult>())!;
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private async Task<(string Status, int Transactions)> StateAsync(long instructionId)
    {
        await using var db = fixture.OpenDb();
        return (await db.PaymentInstructions.Where(i => i.PaymentRecordId == instructionId).Select(i => i.Status).SingleAsync(),
            await db.ProviderTransactions.CountAsync(t => t.InstructionId == instructionId));
    }

    [Fact]
    public async Task Sending_to_the_bank_is_signed_whole_dong_and_leaves_the_instruction_waiting()
    {
        var sent = await InstructionAsync();

        var order = fixture.Bank.Payouts.Last(p => p.Reference == $"CHI{sent.InstructionId:D8}");
        Assert.Equal(3_000_000, order.Amount);
        Assert.Contains("\"amount\":3000000,", order.Body);
        Assert.Equal(sent.AccountNo, order.FromAccountNo);
        Assert.Equal(WebhookSignature.Compute(PayoutWebhookFixture.Secret, order.Body), order.Signature);
        Assert.Equal(("Sent", 0), await StateAsync(sent.InstructionId)); // chưa có tiền ra khi ngân hàng chưa báo
        await using var db = fixture.OpenDb();
        var instruction = await db.PaymentInstructions.SingleAsync(i => i.PaymentRecordId == sent.InstructionId);
        Assert.Equal(instruction.SentAt!.Value.ToUnixTimeMilliseconds(), order.Attempt); // dấu lần gửi = sent_at
        Assert.Null(instruction.CompletedAt);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "payment_instruction" && a.EntityId == sent.InstructionId && a.ActionType == "send"));
        // Đang chờ ngân hàng thì không gửi lại được
        Assert.Equal(HttpStatusCode.Conflict, (await sent.Admin.PostAsync($"/api/admin/payment-instructions/{sent.InstructionId}/send", null)).StatusCode);
    }

    [Fact]
    public async Task A_wrong_or_missing_signature_is_refused_and_changes_nothing()
    {
        var sent = await InstructionAsync();
        var body = JsonSerializer.Serialize(Result(sent), Json);

        var wrong = await SendAsync(body, signature: WebhookSignature.Compute("khoa-khac", body));
        var missing = await SendAsync(body, signature: "");
        var tampered = await SendAsync(body.Replace("3000000", "9000000"), signature: WebhookSignature.Compute(PayoutWebhookFixture.Secret, body));

        foreach (var response in new[] { wrong, missing, tampered })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("webhook.bad_signature", await ErrorCode(response));
        }
        Assert.Equal(("Sent", 0), await StateAsync(sent.InstructionId));
    }

    [Theory]
    [InlineData("""{"providerTxnId":"T1","reference":"CHI00000001","accountNo":"SBX1","amount":0,"status":"Succeeded","occurredAt":"2026-12-01T03:00:00Z"}""")]
    [InlineData("""{"providerTxnId":"T1","reference":"CHI00000001","accountNo":"SBX1","amount":1000.5,"status":"Succeeded","occurredAt":"2026-12-01T03:00:00Z"}""")]
    [InlineData("""{"providerTxnId":"T1","reference":"CHI00000001","accountNo":"SBX1","amount":1000,"status":"Done","occurredAt":"2026-12-01T03:00:00Z"}""")]
    [InlineData("""{"providerTxnId":"","reference":"CHI00000001","accountNo":"SBX1","amount":1000,"status":"Succeeded","occurredAt":"2026-12-01T03:00:00Z"}""")]
    [InlineData("""{"providerTxnId":"T1","reference":"CHI00000001","accountNo":"SBX1","amount":1000,"status":"Succeeded"}""")]
    [InlineData("khong phai json")]
    public async Task A_malformed_payload_is_a_400(string body)
    {
        var response = await SendAsync(body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("webhook.bad_payload", await ErrorCode(response));
    }

    [Fact]
    public async Task With_the_default_in_process_gateway_the_endpoint_does_not_exist()
    {
        var sent = await InstructionAsync(send: false);
        var body = JsonSerializer.Serialize(Result(sent), Json);
        var defaultApi = fixture.Db.Factory; // cùng CSDL, cổng mặc định (Fake)
        var secret = defaultApi.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PaymentOptions>>().Value.WebhookSecret;

        var response = await SendAsync(body, signature: WebhookSignature.Compute(secret, body), api: defaultApi);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(("Created", 0), await StateAsync(sent.InstructionId));
    }

    [Fact]
    public async Task A_succeeded_result_pays_the_sent_instruction_exactly_once_and_is_audited()
    {
        var sent = await InstructionAsync();
        var result = Result(sent, providerTxnId: $"MBO-ONCE-{Guid.NewGuid():N}"[..30], attempt: sent.Attempt);

        var first = await WebhookAsync(result);
        var again = await WebhookAsync(result);                          // ngân hàng gửi lại đúng lần báo đó
        var other = await WebhookAsync(Result(sent, attempt: sent.Attempt)); // mã giao dịch khác cho lệnh đã chi xong

        Assert.Equal(PayoutWebhookResult.Confirmed, first.Outcome);
        Assert.Equal("Succeeded", first.InstructionStatus);
        Assert.NotNull(first.TransactionId);
        Assert.Equal(PayoutWebhookResult.Duplicate, again.Outcome);
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal(PayoutWebhookResult.Ignored, other.Outcome);
        Assert.Equal(("Succeeded", 1), await StateAsync(sent.InstructionId));

        await using var db = fixture.OpenDb();
        var outgoing = await db.ProviderTransactions.SingleAsync(t => t.InstructionId == sent.InstructionId);
        Assert.Equal("Out", outgoing.Direction);
        Assert.Equal(3_000_000m, outgoing.Amount);
        Assert.Equal("Matched", outgoing.MatchStatus);
        Assert.Equal($"CHI{sent.InstructionId:D8}", outgoing.ReferenceCode);
        var instruction = await db.PaymentInstructions.SingleAsync(i => i.PaymentRecordId == sent.InstructionId);
        Assert.NotNull(instruction.CompletedAt);
        var audit = Assert.Single(await db.AuditLogs
            .Where(a => a.EntityType == "payment_instruction" && a.EntityId == sent.InstructionId && a.ActionType == "provider_confirm").ToListAsync());
        Assert.Equal("Sent", JsonDocument.Parse(audit.OldValue!).RootElement.GetProperty("status").GetString());
        var after = JsonDocument.Parse(audit.NewValue!).RootElement;
        Assert.Equal(3_000_000, after.GetProperty("amount").GetInt64());
        Assert.Equal(outgoing.ProviderTxnId, after.GetProperty("providerTransactionId").GetString());
    }

    [Fact]
    public async Task A_failed_result_applies_only_to_the_current_send_and_the_same_instruction_is_sent_again()
    {
        var sent = await InstructionAsync();

        var stale = await WebhookAsync(Result(sent, "Failed", attempt: sent.Attempt - 5_000, error: "Kết quả của lần gửi cũ"));
        Assert.Equal(PayoutWebhookResult.Ignored, stale.Outcome);
        Assert.Equal(("Sent", 0), await StateAsync(sent.InstructionId));

        var failed = Result(sent, "Failed", providerTxnId: $"MBL-FAIL-{Guid.NewGuid():N}"[..30], attempt: sent.Attempt, error: "Không xác nhận được tài khoản nhận");
        var rejected = await WebhookAsync(failed);
        var repeated = await WebhookAsync(failed);
        Assert.Equal(PayoutWebhookResult.Rejected, rejected.Outcome);
        Assert.Equal("Failed", rejected.InstructionStatus);
        Assert.Equal(PayoutWebhookResult.Ignored, repeated.Outcome); // báo từ chối lặp lại: lệnh không còn chờ, không ghi gì thêm
        Assert.Equal(("Failed", 0), await StateAsync(sent.InstructionId));
        await using (var db = fixture.OpenDb())
        {
            var audit = Assert.Single(await db.AuditLogs
                .Where(a => a.EntityType == "payment_instruction" && a.EntityId == sent.InstructionId && a.ActionType == "provider_reject").ToListAsync());
            Assert.Equal("Không xác nhận được tài khoản nhận", JsonDocument.Parse(audit.NewValue!).RootElement.GetProperty("error").GetString());
        }

        // BR-208: gửi lại đúng lệnh đó với cùng mã tham chiếu, không phát lệnh mới; dấu lần gửi đổi
        var resent = await sent.Admin.PostAsync($"/api/admin/payment-instructions/{sent.InstructionId}/send", null);
        Assert.Equal("Sent", (await resent.Content.ReadFromJsonAsync<PaymentInstructionResponse>())!.Status);
        var orders = fixture.Bank.Payouts.Where(p => p.Reference == $"CHI{sent.InstructionId:D8}").ToList();
        Assert.Equal(2, orders.Count);
        Assert.True(orders[1].Attempt >= orders[0].Attempt);

        // Kết quả từ chối của lần gửi đầu tới trễ: không làm hỏng lần gửi mới (khi hai lần gửi cách nhau)
        if (orders[1].Attempt != orders[0].Attempt)
            Assert.Equal(PayoutWebhookResult.Ignored, (await WebhookAsync(Result(sent, "Failed", attempt: orders[0].Attempt, error: "Tới trễ"))).Outcome);
        var confirmed = await WebhookAsync(Result(sent, attempt: orders[1].Attempt));
        Assert.Equal(PayoutWebhookResult.Confirmed, confirmed.Outcome);
        Assert.Equal(("Succeeded", 1), await StateAsync(sent.InstructionId));
    }

    [Theory]
    [InlineData(true)]   // lần gửi bị ngân hàng trả lỗi, CrabShare ghi Failed, nhưng thật ra ngân hàng đã chi
    [InlineData(false)]  // lệnh mới lập, chưa ghi nhận lần gửi nào
    public async Task The_bank_saying_paid_wins_over_a_send_that_was_cut_off(bool sendFailedFirst)
    {
        var sent = sendFailedFirst ? await InstructionAsync(bankAnswer: "Failed") : await InstructionAsync(send: false);
        Assert.Equal((sendFailedFirst ? "Failed" : "Created", 0), await StateAsync(sent.InstructionId));

        var confirmed = await WebhookAsync(Result(sent));

        Assert.Equal(PayoutWebhookResult.Confirmed, confirmed.Outcome);
        Assert.Equal(("Succeeded", 1), await StateAsync(sent.InstructionId));
    }

    [Fact]
    public async Task An_unknown_reference_or_a_result_that_does_not_match_the_instruction_is_422_and_changes_nothing()
    {
        var sent = await InstructionAsync();

        var unknown = await SendAsync(JsonSerializer.Serialize(Result(sent, reference: "CHI99999999"), Json));
        var notOurs = await SendAsync(JsonSerializer.Serialize(Result(sent, reference: "GV0123456789A"), Json));
        var wrongAmount = await SendAsync(JsonSerializer.Serialize(Result(sent, amount: 3_000_001), Json));
        var wrongAccount = await SendAsync(JsonSerializer.Serialize(Result(sent, accountNo: "SBXKHAC"), Json));

        foreach (var (response, code) in new[] { (unknown, "payout.unknown_reference"), (notOurs, "payout.unknown_reference"), (wrongAmount, "payout.mismatch"), (wrongAccount, "payout.mismatch") })
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal(code, await ErrorCode(response));
        }
        Assert.Equal(("Sent", 0), await StateAsync(sent.InstructionId));
    }

    [Theory]
    [InlineData("CHI00000012", 12L)]
    [InlineData("CHI123456789012", 123456789012L)]
    [InlineData("CHI", null)]
    [InlineData("CHI12A", null)]
    [InlineData("chi00000012", null)]
    [InlineData("GV0123456789A", null)]
    [InlineData(null, null)]
    public void Payout_reference_maps_back_to_the_instruction_number(string? reference, long? expected)
        => Assert.Equal(expected, PayoutSendService.InstructionIdOf(reference));
}
