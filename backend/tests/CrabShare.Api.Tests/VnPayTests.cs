using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Payments.VnPay;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests;

/// <summary>Chữ ký của Cổng thanh toán VNPAY: đối chiếu với kết quả tính độc lập bằng Node (urlencode kiểu PHP + HMAC-SHA512).</summary>
public class VnPaySignatureTests
{
    private const string Secret = "SECRETKEYFORTESTSONLY0123456789AB";

    private static readonly Dictionary<string, string> Parameters = new()
    {
        ["vnp_Version"] = "2.1.0", ["vnp_Command"] = "pay", ["vnp_TmnCode"] = "CRABTEST", ["vnp_Amount"] = "300000000",
        ["vnp_CurrCode"] = "VND", ["vnp_TxnRef"] = "GV0123456789A101530", ["vnp_OrderInfo"] = "Thanh toan GV0123456789A",
        ["vnp_OrderType"] = "other", ["vnp_Locale"] = "vn", ["vnp_ReturnUrl"] = "http://localhost:5173/thanh-toan/vnpay",
        ["vnp_IpAddr"] = "127.0.0.1", ["vnp_CreateDate"] = "20261201101530", ["vnp_ExpireDate"] = "20261201104530",
    };

    private const string ExpectedData =
        "vnp_Amount=300000000&vnp_Command=pay&vnp_CreateDate=20261201101530&vnp_CurrCode=VND&vnp_ExpireDate=20261201104530&vnp_IpAddr=127.0.0.1"
        + "&vnp_Locale=vn&vnp_OrderInfo=Thanh+toan+GV0123456789A&vnp_OrderType=other&vnp_ReturnUrl=http%3A%2F%2Flocalhost%3A5173%2Fthanh-toan%2Fvnpay"
        + "&vnp_TmnCode=CRABTEST&vnp_TxnRef=GV0123456789A101530&vnp_Version=2.1.0";

    private const string ExpectedHash =
        "458466bd77df6ce618b3907651c166ff46272cc87dc566c808265b3672c3e5e61f5f867d88234c0189b4c3169ddf5208e32fc08aa1bce65d889cfea0a0a1e229";

    [Fact]
    public void Data_is_sorted_by_name_and_encoded_like_php_urlencode()
        => Assert.Equal(ExpectedData, VnPaySignature.BuildData(Parameters));

    [Fact]
    public void Hash_is_hmac_sha512_in_lowercase_hex()
        => Assert.Equal(ExpectedHash, VnPaySignature.Sign(Secret, VnPaySignature.BuildData(Parameters)));

    [Fact]
    public void Encoding_keeps_only_letters_digits_dash_underscore_dot()
        => Assert.Equal("Ti%E1%BB%81n+c%E1%BB%8Dc%3A+50%25+%28%C4%91%E1%BB%A3t+1%29+%2A%7E%21", VnPaySignature.Encode("Tiền cọc: 50% (đợt 1) *~!"));

    [Fact]
    public void Verify_accepts_the_right_hash_in_any_case_and_ignores_parameters_that_are_not_vnp()
    {
        var query = Parameters.Append(new("vnp_SecureHash", ExpectedHash.ToUpperInvariant())).Append(new("utm_source", "x")).ToList();
        Assert.True(VnPaySignature.Verify(Secret, query));
    }

    [Theory]
    [InlineData("vnp_Amount", "300000001")]
    [InlineData("vnp_TxnRef", "GV0123456789B101530")]
    [InlineData("vnp_ResponseCode", "00")] // thêm một tham số vnp_ mà chữ ký không phủ
    public void Verify_refuses_any_change_to_a_signed_parameter(string name, string value)
    {
        var changed = new Dictionary<string, string>(Parameters) { [name] = value, ["vnp_SecureHash"] = ExpectedHash };
        Assert.False(VnPaySignature.Verify(Secret, changed));
    }

    [Fact]
    public void Verify_refuses_a_missing_hash_a_wrong_secret_or_an_empty_secret()
    {
        var signed = new Dictionary<string, string>(Parameters) { ["vnp_SecureHash"] = ExpectedHash };
        Assert.False(VnPaySignature.Verify(Secret, Parameters));
        Assert.False(VnPaySignature.Verify("khoa-khac", signed));
        Assert.False(VnPaySignature.Verify("", signed));
    }
}

/// <summary>API có cấu hình VNPAY (mã và khoá chỉ dùng cho test) trên CSDL test của góp vốn; VNPAY được đóng thế bằng cách tự ký kết quả trả về.</summary>
public sealed class VnPayFixture : IAsyncLifetime
{
    public const string TmnCode = "CRABTEST";
    public const string Secret = "SECRETKEYFORTESTSONLY0123456789AB";

    public FundingDatabaseFixture Db { get; } = new();
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    /// <summary>Cùng CSDL, nhưng không ghi nhận ở trang trả về (chỉ IPN mới ghi).</summary>
    public WebApplicationFactory<Program> IpnOnly { get; private set; } = null!;

    public long OperatorId => Db.OperatorId;
    public AppDbContext OpenDb() => Db.OpenDb();

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        Factory = Db.Factory.WithWebHostBuilder(b => b
            .UseSetting("Payments:VnPay:TmnCode", TmnCode).UseSetting("Payments:VnPay:HashSecret", Secret));
        IpnOnly = Factory.WithWebHostBuilder(b => b.UseSetting("Payments:VnPay:ConfirmOnReturn", "false"));
    }

    public async Task DisposeAsync()
    {
        await IpnOnly.DisposeAsync();
        await Factory.DisposeAsync();
        await Db.DisposeAsync();
    }
}

/// <summary>
/// Thu tiền vào tài khoản của Lô qua Cổng thanh toán VNPAY: URL thanh toán có chữ ký và số tiền nhân 100; kết quả thành công (IPN hoặc trang
/// trả về) đưa khoản góp sang Confirmed đúng một lần; sai chữ ký, sai số tiền, mã lạ, khách huỷ đều không đổi gì; trả sau hạn thì lập lệnh hoàn.
/// </summary>
[Trait("Category", "Database")]
public class VnPayDatabaseTests(VnPayFixture fixture) : IClassFixture<VnPayFixture>
{
    private const string Origin = "http://localhost:5173"; // có trong Cors:Origins của bản dev

    private async Task<HttpClient> InvestorAsync(WebApplicationFactory<Program>? api = null)
    {
        var client = (api ?? fixture.Factory).CreateClient();
        var register = await client.PostAsJsonAsync("/api/auth/register", new
        { email = $"inv-vnpay-{Guid.NewGuid():N}@test.local", password = "Test-password-123", fullName = "Nhà đầu tư VNPay", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Investor" });
        register.EnsureSuccessStatusCode();
        var auth = (await register.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        await using (var db = fixture.OpenDb())
            await db.Investors.Where(i => i.UserId == auth.User.UserId).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.VerificationStatus, "Verified").SetProperty(i => i.VerifiedAt, DateTimeOffset.UtcNow));
        var rd = (await client.GetFromJsonAsync<RiskDisclosureResponse>("/api/risk-disclosures/active"))!;
        (await client.PostAsJsonAsync("/api/risk-acknowledgements", new { rd.RiskDisclosureId, scrolledToEnd = true })).EnsureSuccessStatusCode();
        return client;
    }

    private async Task<string> FundingBatchAsync()
    {
        await using var db = fixture.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var code = $"TV-{Guid.NewGuid():N}"[..20];
        db.Batches.Add(new Batch
        {
            BatchCode = code, OperatorId = fixture.OperatorId, CrabType = "FatteningMudCrab", Title = "Lô test VNPay",
            SeedQuantity = 100, ExpectedOutputKg = 40, CycleDays = 90, RestockCutoffDays = 15,
            MinViableCapital = 5_000_000, TargetCapital = 10_000_000, MaxCapital = 10_000_000, MinContribution = 1_000_000,
            OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
            Status = "Funding", FundingOpenAt = now.AddDays(-1), FundingDeadline = now.AddDays(10), CreatedAt = now, UpdatedAt = now,
            BatchAccount = new BatchAccount { ProviderName = "Sandbox", ProviderAccountNo = "SBX" + code[3..], Status = "Open", OpenedAt = now, CreatedAt = now, UpdatedAt = now },
        });
        await db.SaveChangesAsync();
        return code;
    }

    private sealed record Pending(HttpClient Client, ContributionResponse Contribution, PaymentRequestResponse Payment);

    /// <summary>Nhà đầu tư giữ chỗ 3.000.000 đ rồi lấy mã thanh toán: yêu cầu đang Pending.</summary>
    private async Task<Pending> PendingAsync(WebApplicationFactory<Program>? api = null, long amount = 3_000_000)
    {
        var code = await FundingBatchAsync();
        var client = await InvestorAsync(api);
        var reserved = await client.PostAsJsonAsync($"/api/batches/{code}/contributions", new { amount });
        Assert.Equal(HttpStatusCode.Created, reserved.StatusCode);
        var contribution = (await reserved.Content.ReadFromJsonAsync<ContributionResponse>())!;
        await using (var db = fixture.OpenDb())
            await SignedContractSeed.AddFullySignedAsync(db, contribution.ContributionId);
        var payment = await client.PostAsync($"/api/contributions/{contribution.ContributionId}/payment-requests", null);
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);
        return new Pending(client, contribution, (await payment.Content.ReadFromJsonAsync<PaymentRequestResponse>())!);
    }

    private static async Task<(HttpStatusCode Status, VnPayUrlResponse? Url, string? Code)> UrlAsync(HttpClient client, string referenceCode, string? origin = Origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/vnpay/url") { Content = JsonContent.Create(new { referenceCode }) };
        if (origin is not null) request.Headers.Add("Origin", origin);
        var response = await client.SendAsync(request);
        if (response.IsSuccessStatusCode) return (response.StatusCode, await response.Content.ReadFromJsonAsync<VnPayUrlResponse>(), null);
        return (response.StatusCode, null, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private static Dictionary<string, string> ParseQuery(string url)
        => new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]));

    /// <summary>Kết quả mà VNPAY gửi về sau khi khách trả tiền, ký bằng khoá của merchant (mặc định là giao dịch thành công, đúng số tiền).</summary>
    private static string Callback(string txnRef, long amount, string responseCode = "00", string transactionStatus = "00", string? transactionNo = null,
        string secret = VnPayFixture.Secret, string tmnCode = VnPayFixture.TmnCode, long? rawAmount = null, DateTimeOffset? payDate = null)
    {
        var no = transactionNo ?? Random.Shared.NextInt64(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        var parameters = new Dictionary<string, string>
        {
            ["vnp_Amount"] = (rawAmount ?? amount * 100).ToString(CultureInfo.InvariantCulture),
            ["vnp_BankCode"] = "NCB", ["vnp_BankTranNo"] = $"VNP{no}", ["vnp_CardType"] = "ATM",
            ["vnp_OrderInfo"] = "Thanh toan " + txnRef[..^6],
            ["vnp_PayDate"] = (payDate ?? DateTimeOffset.UtcNow).ToOffset(TimeSpan.FromHours(7)).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["vnp_ResponseCode"] = responseCode, ["vnp_TmnCode"] = tmnCode, ["vnp_TransactionNo"] = no,
            ["vnp_TransactionStatus"] = transactionStatus, ["vnp_TxnRef"] = txnRef,
        };
        var data = VnPaySignature.BuildData(parameters);
        return $"{data}&vnp_SecureHash={VnPaySignature.Sign(secret, data)}";
    }

    private async Task<VnPayIpnResponse> IpnAsync(string query, WebApplicationFactory<Program>? api = null)
    {
        var response = await (api ?? fixture.Factory).CreateClient().GetAsync($"/api/webhooks/vnpay-ipn?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"RspCode\"", body); // đúng tên trường VNPAY yêu cầu, không đổi sang camelCase
        return JsonSerializer.Deserialize<VnPayIpnResponse>(body)!;
    }

    private async Task<VnPayReturnResponse> ReturnAsync(string query, WebApplicationFactory<Program>? api = null)
        => (await (api ?? fixture.Factory).CreateClient().GetFromJsonAsync<VnPayReturnResponse>($"/api/payments/vnpay/return?{query}"))!;

    private async Task<(string Request, string Contribution, int Transactions)> StateAsync(Pending pending)
    {
        await using var db = fixture.OpenDb();
        return (await db.PaymentRequests.Where(r => r.PaymentRecordId == pending.Payment.PaymentRequestId).Select(r => r.Status).SingleAsync(),
            await db.Contributions.Where(c => c.ContributionId == pending.Contribution.ContributionId).Select(c => c.Status).SingleAsync(),
            await db.ProviderTransactions.CountAsync(t => t.PaymentRequestId == pending.Payment.PaymentRequestId));
    }

    [Fact]
    public async Task Payment_methods_show_vnpay_only_where_it_is_configured()
    {
        var on = await fixture.Factory.CreateClient().GetFromJsonAsync<PaymentMethodsResponse>("/api/payments/methods");
        var off = await fixture.Db.Factory.CreateClient().GetFromJsonAsync<PaymentMethodsResponse>("/api/payments/methods");
        Assert.True(on!.VnPay);
        Assert.False(off!.VnPay);
    }

    [Fact]
    public async Task Payment_url_goes_to_the_vnpay_sandbox_signed_with_the_amount_times_100()
    {
        var pending = await PendingAsync();

        var (status, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode.ToLowerInvariant());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.StartsWith("https://sandbox.vnpayment.vn/paymentv2/vpcpay.html?", url!.PaymentUrl);
        var query = ParseQuery(url.PaymentUrl);
        Assert.True(VnPaySignature.Verify(VnPayFixture.Secret, query));
        Assert.Equal("2.1.0", query["vnp_Version"]);
        Assert.Equal("pay", query["vnp_Command"]);
        Assert.Equal(VnPayFixture.TmnCode, query["vnp_TmnCode"]);
        Assert.Equal("300000000", query["vnp_Amount"]); // 3.000.000 đ nhân 100, không có phần thập phân
        Assert.Equal("VND", query["vnp_CurrCode"]);
        Assert.Equal($"Thanh toan {pending.Payment.ReferenceCode}", query["vnp_OrderInfo"]);
        Assert.Equal($"{Origin}/thanh-toan/vnpay", query["vnp_ReturnUrl"]);
        Assert.Equal(url.TxnRef, query["vnp_TxnRef"]);
        // Lần đầu trong ngày: "Mã đơn hàng" trên VNPAY đúng bằng mã thanh toán trên CrabShare
        Assert.Equal(pending.Payment.ReferenceCode, url.TxnRef);
        Assert.Matches("^[A-Z0-9]+$", url.TxnRef);
        Assert.True(string.CompareOrdinal(query["vnp_ExpireDate"], query["vnp_CreateDate"]) > 0);
        Assert.InRange(query["vnp_IpAddr"].Length, 7, 45);
        Assert.DoesNotContain(VnPayFixture.Secret, url.PaymentUrl);
    }

    [Fact]
    public async Task A_second_url_the_same_day_adds_the_time_and_both_forms_reach_the_same_request()
    {
        var pending = await PendingAsync();
        var code = pending.Payment.ReferenceCode;

        var (_, first, _) = await UrlAsync(pending.Client, code);
        var (_, second, _) = await UrlAsync(pending.Client, code); // huỷ trên VNPAY rồi bấm trả lại

        Assert.Equal(code, first!.TxnRef);
        Assert.StartsWith(code, second!.TxnRef);
        Assert.Matches("^[0-9]{6}$", second.TxnRef[code.Length..]);
        // Lần đầu bị huỷ: vẫn tìm đúng yêu cầu theo mã không có đuôi giờ
        Assert.Equal(code, (await ReturnAsync(Callback(first.TxnRef, pending.Payment.Amount, responseCode: "24"))).ReferenceCode);
        // Lần sau thành công theo mã có đuôi giờ
        var paid = await ReturnAsync(Callback(second.TxnRef, pending.Payment.Amount));
        Assert.True(paid.Paid);
        Assert.Equal(code, paid.ReferenceCode);
    }

    [Fact]
    public async Task Return_address_falls_back_to_the_configured_web_when_the_caller_is_not_an_allowed_origin()
    {
        var pending = await PendingAsync();

        var (_, fromStranger, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode, origin: "https://trang-la.example");
        var (_, noOrigin, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode, origin: null);

        Assert.Equal("https://crabshare.vercel.app/thanh-toan/vnpay", ParseQuery(fromStranger!.PaymentUrl)["vnp_ReturnUrl"]);
        Assert.Equal("https://crabshare.vercel.app/thanh-toan/vnpay", ParseQuery(noOrigin!.PaymentUrl)["vnp_ReturnUrl"]);
    }

    [Fact]
    public async Task Only_the_owner_of_a_pending_request_gets_a_url_and_only_where_vnpay_is_configured()
    {
        var pending = await PendingAsync();
        var stranger = await InvestorAsync();
        var anonymous = fixture.Factory.CreateClient();

        Assert.Equal((HttpStatusCode.Forbidden, "payment.not_owner"), await CodeAsync(stranger, pending.Payment.ReferenceCode));
        Assert.Equal((HttpStatusCode.NotFound, "payment.not_found"), await CodeAsync(pending.Client, "GVKHONGTONTAI"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/payments/vnpay/url", new { referenceCode = pending.Payment.ReferenceCode })).StatusCode);

        // Cùng CSDL, máy chủ không cấu hình VNPAY
        var plain = fixture.Db.Factory.CreateClient();
        plain.DefaultRequestHeaders.Authorization = pending.Client.DefaultRequestHeaders.Authorization;
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "payment.vnpay_unavailable"), await CodeAsync(plain, pending.Payment.ReferenceCode));

        // Đã trả rồi thì không tạo URL nữa
        var (_, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);
        Assert.Equal("00", (await IpnAsync(Callback(url!.TxnRef, pending.Payment.Amount))).RspCode);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "payment.not_pending"), await CodeAsync(pending.Client, pending.Payment.ReferenceCode));

        static async Task<(HttpStatusCode, string?)> CodeAsync(HttpClient client, string reference)
        {
            var (status, _, code) = await UrlAsync(client, reference);
            return (status, code);
        }
    }

    [Fact]
    public async Task A_successful_ipn_confirms_the_contribution_exactly_once_and_is_audited()
    {
        var pending = await PendingAsync();
        var (_, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);
        var callback = Callback(url!.TxnRef, pending.Payment.Amount, transactionNo: "14226112" + Random.Shared.Next(100, 999));

        var first = await IpnAsync(callback);
        var again = await IpnAsync(callback);       // VNPAY gọi lại IPN
        var shown = await ReturnAsync(callback);    // khách được chuyển về web sau đó

        Assert.Equal(("00", "Confirm Success"), (first.RspCode, first.Message));
        Assert.Equal("02", again.RspCode);
        Assert.True(shown.SignatureValid);
        Assert.True(shown.Paid);
        Assert.Equal(WebhookResult.Duplicate, shown.Outcome);
        Assert.Equal(pending.Payment.PaymentRequestId, shown.PaymentRequestId);
        Assert.Equal(pending.Payment.ReferenceCode, shown.ReferenceCode);
        Assert.Equal(("Paid", "Confirmed", 1), await StateAsync(pending));

        await using var db = fixture.OpenDb();
        var transaction = await db.ProviderTransactions.SingleAsync(t => t.PaymentRequestId == pending.Payment.PaymentRequestId);
        Assert.StartsWith("VNP14226112", transaction.ProviderTxnId);
        Assert.Equal("In", transaction.Direction);
        Assert.Equal("Matched", transaction.MatchStatus);
        Assert.Equal(3_000_000m, transaction.Amount);
        Assert.Contains(pending.Payment.ReferenceCode, transaction.ReferenceCode);
        Assert.Contains("VNPAY", transaction.ReferenceCode);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "provider_transaction" && a.EntityId == transaction.PaymentRecordId && a.ActionType == "receive"));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "payment_request" && a.EntityId == pending.Payment.PaymentRequestId && a.ActionType == "paid"));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "contribution" && a.EntityId == pending.Contribution.ContributionId && a.ActionType == "confirm"));
    }

    [Fact]
    public async Task The_return_page_alone_confirms_the_payment_when_the_ipn_cannot_reach_the_server()
    {
        var pending = await PendingAsync();
        var (_, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);
        var callback = Callback(url!.TxnRef, pending.Payment.Amount);

        var shown = await ReturnAsync(callback);
        var later = await IpnAsync(callback); // IPN tới sau: đã ghi rồi

        Assert.True(shown.Paid);
        Assert.Equal(WebhookResult.Matched, shown.Outcome);
        Assert.Equal(3_000_000, shown.Amount);
        Assert.Equal("02", later.RspCode);
        Assert.Equal(("Paid", "Confirmed", 1), await StateAsync(pending));
    }

    [Fact]
    public async Task With_confirm_on_return_off_only_the_ipn_records_the_payment()
    {
        var pending = await PendingAsync(fixture.IpnOnly);
        var (_, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);
        var callback = Callback(url!.TxnRef, pending.Payment.Amount);

        var shown = await ReturnAsync(callback, fixture.IpnOnly);
        Assert.True(shown.SignatureValid);
        Assert.False(shown.Paid);
        Assert.Equal(("Pending", "Reserved", 0), await StateAsync(pending));

        Assert.Equal("00", (await IpnAsync(callback, fixture.IpnOnly)).RspCode);
        Assert.True((await ReturnAsync(callback, fixture.IpnOnly)).Paid);
        Assert.Equal(("Paid", "Confirmed", 1), await StateAsync(pending));
    }

    [Fact]
    public async Task A_forged_or_mismatched_result_is_answered_with_the_vnpay_error_code_and_changes_nothing()
    {
        var pending = await PendingAsync();
        var (_, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);
        var good = Callback(url!.TxnRef, pending.Payment.Amount);

        var wrongSecret = await IpnAsync(Callback(url.TxnRef, pending.Payment.Amount, secret: "khoa-cua-ke-gia-mao"));
        var tampered = await IpnAsync(good.Replace("vnp_Amount=300000000", "vnp_Amount=100000000"));
        var unsigned = await IpnAsync(good[..good.IndexOf("&vnp_SecureHash", StringComparison.Ordinal)]);
        var wrongAmount = await IpnAsync(Callback(url.TxnRef, 2_000_000));
        var fractional = await IpnAsync(Callback(url.TxnRef, pending.Payment.Amount, rawAmount: 300_000_050));
        var unknown = await IpnAsync(Callback("GVKHONGTONTAI101530", pending.Payment.Amount));
        var otherMerchant = await IpnAsync(Callback(url.TxnRef, pending.Payment.Amount, tmnCode: "NGUOIKHAC"));
        var forgedReturn = await ReturnAsync(Callback(url.TxnRef, pending.Payment.Amount, secret: "khoa-cua-ke-gia-mao"));

        Assert.Equal(["97", "97", "97"], new[] { wrongSecret.RspCode, tampered.RspCode, unsigned.RspCode });
        Assert.Equal(["04", "04"], new[] { wrongAmount.RspCode, fractional.RspCode });
        Assert.Equal(["01", "01"], new[] { unknown.RspCode, otherMerchant.RspCode });
        Assert.False(forgedReturn.SignatureValid);
        Assert.False(forgedReturn.Paid);
        Assert.Equal(("Pending", "Reserved", 0), await StateAsync(pending));
    }

    [Fact]
    public async Task A_cancelled_payment_is_acknowledged_but_nothing_is_recorded_and_the_customer_can_pay_again()
    {
        var pending = await PendingAsync();
        var (_, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);

        var cancelledIpn = await IpnAsync(Callback(url!.TxnRef, pending.Payment.Amount, responseCode: "24", transactionStatus: "02"));
        var cancelledReturn = await ReturnAsync(Callback(url.TxnRef, pending.Payment.Amount, responseCode: "24", transactionStatus: "02"));

        Assert.Equal("00", cancelledIpn.RspCode);
        Assert.True(cancelledReturn.SignatureValid);
        Assert.False(cancelledReturn.Paid);
        Assert.Contains("huỷ", cancelledReturn.Message);
        Assert.Equal(("Pending", "Reserved", 0), await StateAsync(pending));

        // Trả lại: URL mới, kết quả thành công được ghi
        var (status, second, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("00", (await IpnAsync(Callback(second!.TxnRef, pending.Payment.Amount))).RspCode);
        Assert.Equal(("Paid", "Confirmed", 1), await StateAsync(pending));
    }

    [Fact]
    public async Task Money_arriving_after_the_request_expired_is_recorded_as_late_and_a_refund_is_issued()
    {
        var pending = await PendingAsync();
        var (_, url, _) = await UrlAsync(pending.Client, pending.Payment.ReferenceCode);
        await using (var db = fixture.OpenDb())
            await db.PaymentRequests.Where(r => r.PaymentRecordId == pending.Payment.PaymentRequestId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));

        var shown = await ReturnAsync(Callback(url!.TxnRef, pending.Payment.Amount));

        Assert.False(shown.Paid);
        Assert.Equal(WebhookResult.LatePayment, shown.Outcome);
        Assert.Contains("hoàn", shown.Message);
        await using var verify = fixture.OpenDb();
        var transaction = await verify.ProviderTransactions.SingleAsync(t => t.PaymentRequestId == pending.Payment.PaymentRequestId);
        Assert.Equal("LatePayment", transaction.MatchStatus);
        var refund = await verify.PaymentInstructions.SingleAsync(i => i.ContributionId == pending.Contribution.ContributionId && i.InstructionType == "Refund");
        Assert.Equal(3_000_000m, refund.Amount);
        Assert.Equal("Created", refund.Status);
    }
}
