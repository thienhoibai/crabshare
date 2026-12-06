using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Serialization;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Payments.VnPay;

/// <summary>Mục "Payments:VnPay": thông tin kết nối Cổng thanh toán VNPAY (môi trường sandbox hoặc thật).</summary>
public sealed class VnPayOptions
{
    public const string Section = "Payments:VnPay";

    /// <summary>Mã website (vnp_TmnCode) VNPAY cấp khi đăng ký.</summary>
    public string TmnCode { get; set; } = "";

    /// <summary>Secret Key (vnp_HashSecret). Chỉ đặt qua user-secrets hoặc biến môi trường, không ghi vào repo.</summary>
    public string HashSecret { get; set; } = "";

    public string PayUrl { get; set; } = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";

    /// <summary>Địa chỉ web nhận kết quả, dùng khi không suy ra được từ nơi gọi. Để trống thì lấy Email:WebBaseUrl + /thanh-toan/vnpay.</summary>
    public string ReturnUrl { get; set; } = "";

    /// <summary>
    /// Ghi nhận thanh toán ngay khi khách được chuyển về web (dữ liệu trả về đã có chữ ký của VNPAY), không chờ IPN.
    /// Cần cho máy dev vì VNPAY không gọi được IPN vào localhost; ghi nhận hai lần cũng không trùng vì chống trùng theo mã giao dịch.
    /// </summary>
    public bool ConfirmOnReturn { get; set; } = true;

    public bool Enabled => !string.IsNullOrWhiteSpace(TmnCode) && !string.IsNullOrWhiteSpace(HashSecret);
}

/// <summary>Các cách trả tiền mà máy chủ này đang bật, để web biết hiện nút nào.</summary>
public sealed record PaymentMethodsResponse(bool VnPay);

public sealed class VnPayUrlRequest
{
    /// <summary>Mã đối chiếu của yêu cầu thanh toán đang chờ.</summary>
    [Required, MaxLength(13)]
    public string ReferenceCode { get; set; } = "";
}

/// <param name="PaymentUrl">Địa chỉ trên cổng VNPAY để chuyển người trả tiền sang.</param>
public sealed record VnPayUrlResponse(string PaymentUrl, string TxnRef, DateTimeOffset ExpiresAt);

/// <summary>Trả lời IPN theo đúng định dạng VNPAY yêu cầu: RspCode 00 hoặc 02 là đã ghi nhận; 01, 04, 97, 99 thì VNPAY gọi lại.</summary>
public sealed record VnPayIpnResponse(
    [property: JsonPropertyName("RspCode")] string RspCode,
    [property: JsonPropertyName("Message")] string Message);

/// <summary>Kết quả cho trang web mà khách được chuyển về sau khi rời cổng VNPAY.</summary>
/// <param name="Paid">Tiền đã được ghi nhận vào tài khoản của Lô.</param>
/// <param name="Outcome">Matched, Duplicate, LatePayment, Unmatched (xem WebhookResult) khi giao dịch thành công ở VNPAY.</param>
public sealed record VnPayReturnResponse(bool SignatureValid, bool Paid, string? Outcome, string? ReferenceCode, long? PaymentRequestId,
    string? Purpose, long? Amount, string Message);

/// <summary>
/// Thu tiền vào tài khoản của Lô qua Cổng thanh toán VNPAY (góp vốn, cọc, tiền hàng): tạo URL thanh toán có chữ ký cho một yêu cầu
/// thanh toán đang chờ, rồi nhận kết quả VNPAY báo về (IPN máy chủ gọi máy chủ, và trang trả về của khách). Kết quả thành công được đưa
/// vào đúng luồng báo có sẵn có (<see cref="PaymentWebhookService"/>): khớp mã đối chiếu, đổi yêu cầu sang Paid, chống ghi trùng theo
/// mã giao dịch của VNPAY, trả trễ thì lập lệnh hoàn. Tiền là số nguyên đồng (VNPAY gửi số tiền nhân 100).
/// </summary>
public sealed class VnPayService(AppDbContext db, PaymentRequestService payments, PaymentWebhookService webhook, IPaymentGateway gateway,
    IOptions<VnPayOptions> options, IConfiguration config, TimeProvider clock, ILogger<VnPayService> log)
{
    public const string ReturnPath = "/thanh-toan/vnpay";
    private const string DateFormat = "yyyyMMddHHmmss";
    private const int AttemptSuffixLength = 6;
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);

    /// <summary>URL thanh toán cho yêu cầu đang chờ của chính người gọi. Mỗi lần tạo là một mã vnp_TxnRef mới (VNPAY không cho trùng trong ngày).</summary>
    public async Task<VnPayUrlResponse> CreateUrlAsync(string referenceCode, string? clientIp, string? origin, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.Enabled)
            throw new BusinessRuleException("payment.vnpay_unavailable", "Cổng VNPay chưa được cấu hình trên máy chủ này.");
        var code = referenceCode.Trim().ToUpperInvariant();
        var id = await db.PaymentRequests.AsNoTracking().Where(r => r.ReferenceCode == code)
                     .Select(r => (long?)r.PaymentRecordId).SingleOrDefaultAsync(ct)
                 ?? throw new NotFoundException("payment.not_found", $"Không có yêu cầu thanh toán nào mang mã {code}.");
        var mine = await payments.GetMineAsync(id, ct); // người khác gọi thì 403 payment.not_owner
        if (mine.Status != "Pending")
            throw new BusinessRuleException("payment.not_pending", "Yêu cầu thanh toán không còn chờ trả (đã trả, đã huỷ hoặc hết hạn).");

        var now = clock.GetUtcNow().ToOffset(Vietnam);
        var expires = mine.ExpiresAt.ToOffset(Vietnam);
        if (expires > now.AddDays(1)) expires = now.AddDays(1);
        var txnRef = FirstAttemptToday(code, DateOnly.FromDateTime(now.DateTime))
            ? code
            : code + now.ToString("HHmmss", CultureInfo.InvariantCulture);
        var parameters = new Dictionary<string, string>
        {
            ["vnp_Version"] = "2.1.0",
            ["vnp_Command"] = "pay",
            ["vnp_TmnCode"] = o.TmnCode.Trim(),
            ["vnp_Amount"] = (mine.Amount * 100).ToString(CultureInfo.InvariantCulture),
            ["vnp_CurrCode"] = "VND",
            ["vnp_TxnRef"] = txnRef,
            ["vnp_OrderInfo"] = $"Thanh toan {code}",
            ["vnp_OrderType"] = "other",
            ["vnp_Locale"] = "vn",
            ["vnp_ReturnUrl"] = ReturnUrl(origin),
            ["vnp_IpAddr"] = clientIp is { Length: >= 7 and <= 45 } ? clientIp : "127.0.0.1",
            ["vnp_CreateDate"] = now.ToString(DateFormat, CultureInfo.InvariantCulture),
            ["vnp_ExpireDate"] = expires.ToString(DateFormat, CultureInfo.InvariantCulture),
        };
        var data = VnPaySignature.BuildData(parameters);
        var url = $"{o.PayUrl}?{data}&{VnPaySignature.HashParam}={VnPaySignature.Sign(o.HashSecret, data)}";
        return new VnPayUrlResponse(url, txnRef, expires);
    }

    /// <summary>
    /// Mã thanh toán đã có URL VNPAY trong ngày nào (giờ Việt Nam). Lần đầu trong ngày vnp_TxnRef đúng bằng mã thanh toán, để "Mã đơn hàng"
    /// trên trang VNPAY trùng mã trên CrabShare; lần sau (huỷ rồi trả lại) thêm giờ phút giây vì VNPAY không nhận mã trùng trong ngày.
    /// Giữ trong bộ nhớ vì API chạy một bản; khởi động lại giữa ngày thì lần trả lại đầu tiên có thể bị VNPAY báo trùng, bấm lại là được.
    /// </summary>
    private static readonly ConcurrentDictionary<string, DateOnly> UrlDays = new();

    private static bool FirstAttemptToday(string code, DateOnly today)
    {
        if (UrlDays.Count > 50_000)
            foreach (var old in UrlDays.Where(p => p.Value < today).Select(p => p.Key).ToList()) UrlDays.TryRemove(old, out _);
        var first = false;
        UrlDays.AddOrUpdate(code, _ => { first = true; return today; }, (_, day) => { first = day != today; return today; });
        return first;
    }

    /// <summary>Web đang gọi nằm trong danh sách được phép (CORS) thì khách được chuyển về đúng web đó; không thì về địa chỉ cấu hình.</summary>
    private string ReturnUrl(string? origin)
    {
        var trimmed = origin?.Trim().TrimEnd('/');
        if (!string.IsNullOrEmpty(trimmed))
        {
            var allowed = CorsOrigins.Matcher(
                config.GetSection("Cors:Origins").Get<string[]>() ?? [], config.GetSection("Cors:OriginPatterns").Get<string[]>() ?? []);
            if (allowed(trimmed)) return trimmed + ReturnPath;
        }
        if (!string.IsNullOrWhiteSpace(options.Value.ReturnUrl)) return options.Value.ReturnUrl.Trim();
        return (config["Email:WebBaseUrl"] ?? "https://crabshare.vercel.app").TrimEnd('/') + ReturnPath;
    }

    /// <summary>IPN: máy chủ VNPAY gọi máy chủ CrabShare. Luôn ghi nhận khi chữ ký đúng và giao dịch thành công.</summary>
    public async Task<VnPayIpnResponse> HandleIpnAsync(IReadOnlyList<KeyValuePair<string, string>> query, CancellationToken ct)
    {
        try
        {
            var result = await HandleAsync(query, confirm: true, ct);
            return new VnPayIpnResponse(result.RspCode, result.RspMessage);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Xử lý IPN của VNPAY lỗi (vnp_TxnRef {TxnRef})", Value(query, "vnp_TxnRef"));
            return new VnPayIpnResponse("99", "Unknown error");
        }
    }

    /// <summary>Trang trả về: kiểm chữ ký, và ghi nhận luôn khi bật ConfirmOnReturn (không thì chỉ báo lại trạng thái hiện có).</summary>
    public async Task<VnPayReturnResponse> HandleReturnAsync(IReadOnlyList<KeyValuePair<string, string>> query, CancellationToken ct)
    {
        var result = await HandleAsync(query, confirm: options.Value.ConfirmOnReturn, ct);
        return new VnPayReturnResponse(result.RspCode != "97", result.Paid, result.Outcome, result.ReferenceCode, result.PaymentRequestId,
            result.Purpose, result.Amount, result.UserMessage);
    }

    private sealed record Handled(string RspCode, string RspMessage, bool Paid, string? Outcome, string? ReferenceCode, long? PaymentRequestId,
        string? Purpose, long? Amount, string UserMessage);

    private async Task<Handled> HandleAsync(IReadOnlyList<KeyValuePair<string, string>> query, bool confirm, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.Enabled || !VnPaySignature.Verify(o.HashSecret, query))
            return new Handled("97", "Invalid signature", false, null, null, null, null, null, "Không xác thực được kết quả từ VNPay.");

        // vnp_TxnRef là đúng mã thanh toán (lần đầu trong ngày) hoặc mã thanh toán + 6 chữ số giờ phút giây (lần trả lại)
        var txnRef = Value(query, "vnp_TxnRef") ?? "";
        var withoutSuffix = txnRef.Length > AttemptSuffixLength ? txnRef[..^AttemptSuffixLength] : "";
        var request = txnRef.Length == 0 || Value(query, "vnp_TmnCode") != o.TmnCode.Trim() ? null
            : await db.PaymentRequests.AsNoTracking().Where(r => r.ReferenceCode == txnRef || r.ReferenceCode == withoutSuffix)
                .OrderByDescending(r => r.ReferenceCode.Length)
                .Select(r => new { r.PaymentRecordId, r.ReferenceCode, r.Amount, r.Purpose, r.Status, AccountNo = r.BatchAccount.ProviderAccountNo })
                .FirstOrDefaultAsync(ct);
        if (request is null)
            return new Handled("01", "Order not found", false, null, withoutSuffix.Length > 0 ? withoutSuffix : txnRef, null, null, null,
                "Không tìm thấy yêu cầu thanh toán của giao dịch này.");
        var code = request.ReferenceCode;

        // VNPAY gửi số tiền nhân 100; phải chia hết và bằng đúng số tiền yêu cầu
        if (!long.TryParse(Value(query, "vnp_Amount"), NumberStyles.None, CultureInfo.InvariantCulture, out var raw) || raw % 100 != 0
            || raw / 100 != (long)request.Amount)
            return new Handled("04", "Invalid amount", false, null, code, request.PaymentRecordId, request.Purpose, (long)request.Amount,
                "Số tiền VNPay báo về không khớp yêu cầu thanh toán.");
        var amount = raw / 100;

        var responseCode = Value(query, "vnp_ResponseCode") ?? "";
        var succeeded = responseCode == "00" && (Value(query, "vnp_TransactionStatus") ?? "00") == "00";
        if (!succeeded)
            return new Handled("00", "Confirm Success", false, null, code, request.PaymentRecordId, request.Purpose, amount, FailureMessage(responseCode));

        var transactionNo = Value(query, "vnp_TransactionNo");
        if (string.IsNullOrWhiteSpace(transactionNo) || transactionNo.Length > 30)
            return new Handled("99", "Missing transaction number", false, null, code, request.PaymentRecordId, request.Purpose, amount,
                "VNPay không gửi kèm mã giao dịch.");
        if (!confirm)
        {
            var paid = request.Status == "Paid";
            return new Handled("00", "Confirm Success", paid, null, code, request.PaymentRecordId, request.Purpose, amount,
                paid ? "Thanh toán thành công." : "VNPay báo thành công. Hệ thống đang chờ VNPay xác nhận, vui lòng đợi ít phút.");
        }

        var providerTxnId = $"VNP{transactionNo}";
        var content = $"{code} VNPAY {Value(query, "vnp_BankCode")} {Value(query, "vnp_BankTranNo")}".Trim();
        var occurredAt = DateTimeOffset.TryParseExact(Value(query, "vnp_PayDate"), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local.DateTime, Vietnam)
            : clock.GetUtcNow();
        var outcome = await webhook.ProcessAsync(new ProviderPaymentNotification(providerTxnId, request.AccountNo, amount,
            content.Length > 200 ? content[..200] : content, occurredAt), ct);

        // Đang nối ngân hàng bên ngoài: báo cho ngân hàng biết tiền thu qua VNPAY đã về tài khoản của Lô, để sổ ngân hàng đủ tiền cho các lệnh chi sau này.
        if (gateway is IIncomingCreditSink bank)
        {
            try
            {
                await bank.RecordCreditAsync(request.AccountNo, amount, providerTxnId, content, occurredAt, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning("Chưa báo được cho ngân hàng khoản thu {ProviderTxnId} qua VNPay: {Error}", providerTxnId, e.Message);
            }
        }

        var message = outcome.Outcome switch
        {
            WebhookResult.Matched or WebhookResult.Duplicate => "Thanh toán thành công.",
            WebhookResult.LatePayment => "Tiền đã về nhưng yêu cầu thanh toán đã hết hạn hoặc đã được trả. Khoản này sẽ được hoàn lại.",
            _ => "Tiền đã về nhưng chưa khớp được yêu cầu thanh toán. Quản trị viên sẽ đối soát.",
        };
        return new Handled(outcome.Outcome == WebhookResult.Duplicate ? "02" : "00",
            outcome.Outcome == WebhookResult.Duplicate ? "Order already confirmed" : "Confirm Success",
            outcome.Outcome is WebhookResult.Matched or WebhookResult.Duplicate, outcome.Outcome, code, request.PaymentRecordId, request.Purpose, amount, message);
    }

    private static string? Value(IEnumerable<KeyValuePair<string, string>> query, string name)
        => query.FirstOrDefault(p => p.Key == name).Value;

    private static string FailureMessage(string responseCode) => responseCode switch
    {
        "24" => "Bạn đã huỷ giao dịch trên VNPay. Chưa có khoản tiền nào bị trừ.",
        "11" => "Đã hết thời gian chờ thanh toán trên VNPay. Bạn thử lại nhé.",
        "51" => "Tài khoản không đủ số dư để thanh toán.",
        "12" => "Thẻ hoặc tài khoản đang bị khoá.",
        "13" => "Sai mã xác thực (OTP). Bạn thử lại nhé.",
        "75" => "Ngân hàng thanh toán đang bảo trì.",
        _ => $"Giao dịch không thành công trên VNPay (mã {responseCode}).",
    };
}
