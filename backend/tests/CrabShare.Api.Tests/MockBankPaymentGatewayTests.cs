using System.Net;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Payments;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Tests;

/// <summary>
/// Cổng nối ngân hàng giả lập bên ngoài (Payments:Provider = MockBank): mọi lệnh gửi sang đều có chữ ký HMAC, tiền là số nguyên đồng,
/// trả lời của ngân hàng được hiểu đúng, và ngân hàng chưa chạy thì không làm hỏng màn hình thanh toán.
/// </summary>
public class MockBankPaymentGatewayTests
{
    private const string Secret = "gateway-test-secret";

    private sealed class StubBank : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Path, string Body, string? Signature)> Requests { get; } = [];
        public bool Down { get; set; }
        public Func<string, (HttpStatusCode Status, string Body)> Answer { get; set; } = _ => (HttpStatusCode.OK, "{}");

        public HttpClient CreateClient(string name)
        {
            Assert.Equal(MockBankPaymentGateway.HttpClientName, name);
            return new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("http://bank.test") };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            Requests.Add((request.RequestUri!.AbsolutePath, body,
                request.Headers.TryGetValues(WebhookSignature.Header, out var values) ? values.Single() : null));
            if (Down) throw new HttpRequestException("Connection refused");
            var (status, text) = Answer(request.RequestUri.AbsolutePath);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static MockBankPaymentGateway Gateway(StubBank bank, TimeProvider? clock = null, bool registerIntents = false)
        => new(bank, Options.Create(new PaymentOptions
            {
                WebhookSecret = Secret, Provider = PaymentOptions.MockBankProvider,
                MockBank = new MockBankOptions { RegisterPaymentIntents = registerIntents },
            }),
            clock ?? TimeProvider.System, NullLogger<MockBankPaymentGateway>.Instance);

    private static JsonElement Json(string body) => JsonDocument.Parse(body).RootElement;

    private static readonly DateTimeOffset Expiry = new(2026, 12, 1, 4, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Opening_a_lot_account_sends_a_signed_request_and_returns_the_bank_account()
    {
        var bank = new StubBank { Answer = _ => (HttpStatusCode.OK, """{"providerName":"Ngân hàng giả lập (bên thứ ba)","accountNo":"MBCS2612P1"}""") };

        var (provider, accountNo) = await Gateway(bank).OpenBatchAccountAsync("CS-2612-P1", CancellationToken.None);

        Assert.Equal("MBCS2612P1", accountNo);
        Assert.Equal("Ngân hàng giả lập (bên thứ ba)", provider);
        var request = Assert.Single(bank.Requests);
        Assert.Equal("/api/v1/accounts", request.Path);
        Assert.Equal("CS-2612-P1", Json(request.Body).GetProperty("batchCode").GetString());
        Assert.Equal(WebhookSignature.Compute(Secret, request.Body), request.Signature);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(false, HttpStatusCode.InternalServerError)]
    public async Task Opening_a_lot_account_fails_clearly_when_the_bank_is_down_or_refuses(bool down, HttpStatusCode status)
    {
        var bank = new StubBank { Down = down, Answer = _ => (status, """{"code":"bank.bad_signature"}""") };

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Gateway(bank).OpenBatchAccountAsync("CS-2612-P1", CancellationToken.None));

        Assert.Equal("payment.provider_unavailable", error.Code);
    }

    [Fact]
    public async Task By_default_money_in_is_not_the_bank_s_job_so_no_intent_is_registered()
    {
        var bank = new StubBank();
        var request = new VietQrRequest("MBCS2612P1", 3_000_000m, "GV0123456789A", Expiry);

        var qr = await Gateway(bank).CreateVietQrAsync(request, CancellationToken.None);

        Assert.Equal((await new FakePaymentGateway().CreateVietQrAsync(request, CancellationToken.None)).QrContent, qr.QrContent);
        Assert.Empty(bank.Requests);
    }

    [Fact]
    public async Task A_credit_collected_by_vnpay_is_reported_to_the_bank_signed_and_in_whole_dong()
    {
        var bank = new StubBank { Answer = _ => (HttpStatusCode.OK, """{"txnId":"MBI-AAAA-000009","accountNo":"MBCS2612P1","amount":3000000}""") };
        var paidAt = new DateTimeOffset(2026, 12, 1, 10, 15, 30, TimeSpan.FromHours(7));

        await Gateway(bank).RecordCreditAsync("MBCS2612P1", 3_000_000, "VNP14226112", "GV0123456789A VNPAY NCB", paidAt, CancellationToken.None);

        var sent = Assert.Single(bank.Requests);
        Assert.Equal("/api/v1/credits", sent.Path);
        Assert.Equal(WebhookSignature.Compute(Secret, sent.Body), sent.Signature);
        var body = Json(sent.Body);
        Assert.Equal(3_000_000, body.GetProperty("amount").GetInt64());
        Assert.Equal("VNP14226112", body.GetProperty("providerTxnId").GetString());
        Assert.Equal("MBCS2612P1", body.GetProperty("accountNo").GetString());
        Assert.Equal(paidAt, body.GetProperty("occurredAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Qr_content_matches_the_in_process_sandbox_and_the_intent_is_registered_once()
    {
        var bank = new StubBank { Answer = _ => (HttpStatusCode.OK, """{"referenceCode":"GV0123456789A","status":"Pending"}""") };
        var gateway = Gateway(bank, registerIntents: true);
        var request = new VietQrRequest("MBCS2612P1", 3_000_000m, "GV0123456789A", Expiry);

        var first = await gateway.CreateVietQrAsync(request, CancellationToken.None);
        var polled = await gateway.CreateVietQrAsync(request, CancellationToken.None);
        var sandbox = await new FakePaymentGateway().CreateVietQrAsync(request, CancellationToken.None);

        Assert.Equal(sandbox.QrContent, first.QrContent);
        Assert.Equal(first.QrContent, polled.QrContent);
        var registered = Assert.Single(bank.Requests);
        Assert.Equal("/api/v1/payment-intents", registered.Path);
        Assert.Equal(WebhookSignature.Compute(Secret, registered.Body), registered.Signature);
        var body = Json(registered.Body);
        Assert.Equal(3_000_000, body.GetProperty("amount").GetInt64());
        Assert.Contains("\"amount\":3000000,", registered.Body);
        Assert.Equal("GV0123456789A", body.GetProperty("referenceCode").GetString());
        Assert.Equal(Expiry, body.GetProperty("expiresAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Qr_still_works_when_the_bank_is_down_and_registration_is_retried_after_a_pause()
    {
        var bank = new StubBank { Down = true };
        var clock = new ManualClock();
        var gateway = Gateway(bank, clock, registerIntents: true);
        var request = new VietQrRequest("MBCS2612P1", 3_000_000m, "GV0123456789A", Expiry);

        var qr = await gateway.CreateVietQrAsync(request, CancellationToken.None);
        await gateway.CreateVietQrAsync(request, CancellationToken.None); // 3 giây sau màn hình hỏi lại: không gọi ngân hàng dồn dập
        Assert.Equal("VIETQR|SANDBOX|MBCS2612P1|3000000|GV0123456789A", qr.QrContent);
        Assert.Single(bank.Requests);

        bank.Down = false;
        clock.Now = clock.Now.AddSeconds(11);
        await gateway.CreateVietQrAsync(request, CancellationToken.None);
        await gateway.CreateVietQrAsync(request, CancellationToken.None);

        Assert.Equal(2, bank.Requests.Count);
    }

    [Theory]
    [InlineData("""{"payoutId":"MBL-AAAA-000001","status":"Pending","providerTxnId":null,"error":null}""", true, true, "MBL-AAAA-000001")]
    [InlineData("""{"payoutId":"MBL-AAAA-000001","status":"Succeeded","providerTxnId":"MBO-AAAA-000002","error":null}""", true, false, "MBO-AAAA-000002")]
    [InlineData("""{"payoutId":"MBL-AAAA-000001","status":"Failed","providerTxnId":null,"error":"Sai tài khoản nhận"}""", false, false, "")]
    public async Task Payout_answers_are_mapped_to_pending_paid_or_rejected(string answer, bool accepted, bool pending, string providerId)
    {
        var bank = new StubBank { Answer = _ => (HttpStatusCode.OK, answer) };
        var requestedAt = new DateTimeOffset(2026, 12, 1, 3, 0, 0, 123, TimeSpan.Zero);

        var result = await Gateway(bank).SendPayoutAsync(
            new PayoutRequest("MBCS2612P1", "VCB", "0123456789", "Trại Năm Căn", 2_000_000m, "CHI00000012", requestedAt), CancellationToken.None);

        Assert.Equal(accepted, result.Accepted);
        Assert.Equal(pending, result.Pending);
        Assert.Equal(providerId, result.ProviderTransactionId);
        if (!accepted) Assert.Equal("Sai tài khoản nhận", result.Error);
        var sent = Assert.Single(bank.Requests);
        Assert.Equal("/api/v1/payouts", sent.Path);
        Assert.Equal(WebhookSignature.Compute(Secret, sent.Body), sent.Signature);
        var body = Json(sent.Body);
        Assert.Equal("CHI00000012", body.GetProperty("reference").GetString());
        Assert.Equal(2_000_000, body.GetProperty("amount").GetInt64());
        Assert.Equal(requestedAt.ToUnixTimeMilliseconds(), body.GetProperty("attempt").GetInt64());
        Assert.Equal("MBCS2612P1", body.GetProperty("fromAccountNo").GetString());
    }

    [Fact]
    public async Task A_payout_the_bank_cannot_receive_is_reported_as_rejected_so_it_can_be_resent()
    {
        var result = await Gateway(new StubBank { Down = true }).SendPayoutAsync(
            new PayoutRequest("MBCS2612P1", "VCB", "0123456789", "Trại Năm Căn", 2_000_000m, "CHI00000012"), CancellationToken.None);

        Assert.False(result.Accepted);
        Assert.False(result.Pending);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public async Task Money_sent_to_the_bank_must_be_whole_dong()
    {
        var bank = new StubBank();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Gateway(bank).SendPayoutAsync(
            new PayoutRequest("MBCS2612P1", "VCB", "0123456789", "Trại Năm Căn", 2_000_000.5m, "CHI00000012"), CancellationToken.None));
        Assert.Empty(bank.Requests);
    }

    [Fact]
    public async Task Pay_now_returns_the_webhook_answer_and_fails_when_the_bank_could_not_report()
    {
        var bank = new StubBank
        {
            Answer = _ => (HttpStatusCode.OK, """{"txnId":"MBI-AAAA-000003","delivered":true,"statusCode":200,"response":"{\"outcome\":\"Matched\"}"}"""),
        };
        var answer = await Gateway(bank).PayNowAsync("MBCS2612P1", "GV0123456789A", 3_000_000, CancellationToken.None);
        Assert.Equal("Matched", Json(answer).GetProperty("outcome").GetString());
        Assert.Equal("/api/v1/payment-intents/pay", bank.Requests[0].Path);
        Assert.Equal(WebhookSignature.Compute(Secret, bank.Requests[0].Body), bank.Requests[0].Signature);

        bank.Answer = _ => (HttpStatusCode.OK, """{"txnId":"MBI-AAAA-000004","delivered":false,"statusCode":null,"response":null}""");
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Gateway(bank).PayNowAsync("MBCS2612P1", "GV0123456789A", 3_000_000, CancellationToken.None));
        Assert.Equal("payment.provider_unavailable", error.Code);
    }

    [Fact]
    public async Task Syncing_accounts_sends_whole_dong_balances_signed()
    {
        var bank = new StubBank { Answer = _ => (HttpStatusCode.OK, """{"created":1,"updated":0}""") };

        await Gateway(bank).SyncAccountsAsync([new MockBankAccountBalance("SBXCS2609P1", "CS-2609-P1", 315_000_000)], CancellationToken.None);

        var sent = Assert.Single(bank.Requests);
        Assert.Equal("/api/v1/accounts/sync", sent.Path);
        Assert.Equal(WebhookSignature.Compute(Secret, sent.Body), sent.Signature);
        Assert.Equal(315_000_000, Json(sent.Body).GetProperty("accounts")[0].GetProperty("balance").GetInt64());
    }
}

/// <summary>Chọn cổng thanh toán theo cấu hình: mặc định vẫn là bản giả lập trong API; MockBank phải khai đủ địa chỉ mới khởi động.</summary>
public class PaymentProviderSelectionTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public void Default_provider_is_the_in_process_sandbox()
    {
        using var app = factory.WithWebHostBuilder(b => b.UseSetting("Seed:Enabled", "false").UseSetting("Jobs:Enabled", "false"));
        Assert.IsType<FakePaymentGateway>(app.Services.GetRequiredService<IPaymentGateway>());
        Assert.False(app.Services.GetRequiredService<IOptions<PaymentOptions>>().Value.UsesMockBank);
    }

    [Fact]
    public void Mock_bank_provider_is_used_when_switched_on()
    {
        using var app = factory.WithWebHostBuilder(b => b.UseSetting("Seed:Enabled", "false").UseSetting("Jobs:Enabled", "false")
            .UseSetting("Payments:Provider", "MockBank").UseSetting("Payments:MockBank:BaseUrl", "http://localhost:5290"));
        var gateway = app.Services.GetRequiredService<IPaymentGateway>();
        Assert.IsType<MockBankPaymentGateway>(gateway);
        Assert.IsAssignableFrom<IBatchAccountProvisioner>(gateway);
        Assert.IsAssignableFrom<IExternalPaymentSimulator>(gateway);
        Assert.True(app.Services.GetRequiredService<IOptions<PaymentOptions>>().Value.UsesMockBank);
    }

    [Theory]
    [InlineData("MockBank", "")]
    [InlineData("MockBank", "khong-phai-dia-chi")]
    [InlineData("Stripe", "http://localhost:5290")]
    public void A_wrong_provider_setting_stops_the_api_at_startup(string provider, string baseUrl)
    {
        using var app = factory.WithWebHostBuilder(b => b.UseSetting("Seed:Enabled", "false").UseSetting("Jobs:Enabled", "false")
            .UseSetting("Payments:Provider", provider).UseSetting("Payments:MockBank:BaseUrl", baseUrl));
        Assert.Throws<InvalidOperationException>(() => app.Services.GetRequiredService<IPaymentGateway>());
    }
}
