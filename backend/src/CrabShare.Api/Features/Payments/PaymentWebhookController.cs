using System.Text.Json;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// Điểm nhận báo có từ trung gian thanh toán (TH-06, TL-10 §5). Không có đăng nhập: xác thực bằng chữ ký HMAC của thân
/// request (header X-Signature). Đọc thân request dạng chuỗi thô để ký đúng từng byte, rồi mới giải mã JSON.
/// </summary>
[ApiController]
[Route("api")]
public sealed class PaymentWebhookController(PaymentWebhookService webhook, PayoutSendService payouts, IOptions<PaymentOptions> options) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Đọc thân request thô, kiểm chữ ký HMAC trên đúng từng byte rồi mới giải mã JSON; JSON hỏng trả null.</summary>
    private async Task<T?> ReadSignedAsync<T>(CancellationToken ct) where T : class
    {
        string body;
        using (var reader = new StreamReader(Request.Body))
            body = await reader.ReadToEndAsync(ct);
        if (!WebhookSignature.Verify(options.Value.WebhookSecret, body, Request.Headers[WebhookSignature.Header]))
            throw new AppException(StatusCodes.Status401Unauthorized, "webhook.bad_signature", "Chữ ký webhook không hợp lệ.");
        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [HttpPost("webhooks/payout-result")]
    [AllowAnonymous]
    [EndpointSummary("Trung gian thanh toán báo kết quả một lệnh chi đã gửi (Succeeded hoặc Failed); idempotent theo providerTxnId, chữ ký HMAC-SHA256 ở header X-Signature")]
    public async Task<ActionResult<PayoutWebhookResult>> PayoutResult(CancellationToken ct)
    {
        // Chỉ có khi đang nối ngân hàng giả lập bên ngoài. Với cổng mặc định trong API, lệnh chi được xác nhận ngay lúc gửi,
        // không có bên nào báo kết quả về, nên endpoint trả 404 như thể không tồn tại.
        if (!options.Value.UsesMockBank) return NotFound();
        var result = await ReadSignedAsync<PayoutResultNotification>(ct);
        if (result is null || string.IsNullOrWhiteSpace(result.ProviderTxnId) || string.IsNullOrWhiteSpace(result.Reference)
            || string.IsNullOrWhiteSpace(result.AccountNo) || result.Amount <= 0 || result.OccurredAt == default
            || result.Status is not (PayoutResultNotification.Succeeded or PayoutResultNotification.Failed)
            || result.ProviderTxnId.Length > 60 || result.Reference.Length > 40 || result.AccountNo.Length > 40 || (result.Error?.Length ?? 0) > 300)
            throw new AppException(StatusCodes.Status400BadRequest, "webhook.bad_payload",
                "Thân webhook phải có providerTxnId, reference, accountNo, amount (nguyên đồng, > 0), status (Succeeded hoặc Failed), occurredAt; error và attempt tuỳ chọn.");

        // Báo lặp lại vẫn trả 200 (Outcome = Duplicate hoặc Ignored) để trung gian thanh toán không gửi lại mãi
        return Ok(await payouts.ConfirmFromBankAsync(result, ct));
    }

    [HttpPost("webhooks/payment-provider")]
    [AllowAnonymous]
    [EndpointSummary("TH-06 — Trung gian thanh toán báo có một giao dịch vào tài khoản lô; idempotent theo providerTxnId, chữ ký HMAC-SHA256 ở header X-Signature")]
    public async Task<ActionResult<WebhookResult>> Receive(CancellationToken ct)
    {
        var txn = await ReadSignedAsync<ProviderPaymentNotification>(ct);
        if (txn is null || string.IsNullOrWhiteSpace(txn.ProviderTxnId) || string.IsNullOrWhiteSpace(txn.AccountNo)
            || txn.Amount <= 0 || txn.OccurredAt == default
            || txn.ProviderTxnId.Length > 60 || txn.AccountNo.Length > 40 || (txn.Content?.Length ?? 0) > 200)
            throw new AppException(StatusCodes.Status400BadRequest, "webhook.bad_payload",
                "Thân webhook phải có providerTxnId, accountNo, amount (nguyên đồng, > 0), occurredAt; content tuỳ chọn.");

        // Gửi lại cùng giao dịch vẫn trả 200 (Outcome = Duplicate) để trung gian thanh toán không gửi lại mãi
        return Ok(await webhook.ProcessAsync(txn, ct));
    }
}

/// <summary>
/// Giả lập "khách đã chuyển khoản" (nút "Giả lập đã chuyển khoản" trên web): đi đúng luồng webhook, không đi tắt đổi trạng thái.
/// Có ở Development và ở môi trường bật công cụ demo (<see cref="DemoTools"/>); còn lại trả 404 như thể không có endpoint.
/// </summary>
[ApiController]
[Route("api/dev/payments")]
[Authorize]
public sealed class DevPaymentsController(PaymentWebhookService webhook, AppDbContext db, IHostEnvironment env, IConfiguration config, TimeProvider clock,
    Infrastructure.Payments.IPaymentGateway gateway) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpPost("simulate")]
    [EndpointSummary("Công cụ demo — giả lập ngân hàng báo có cho một mã đối chiếu (để trống amount thì chuyển đúng số tiền yêu cầu)")]
    public async Task<ActionResult<WebhookResult>> Simulate(SimulatePaymentRequest req, CancellationToken ct)
    {
        if (!DemoTools.Enabled(env, config)) return NotFound();
        var code = req.ReferenceCode.Trim().ToUpperInvariant();
        var target = await db.PaymentRequests.AsNoTracking()
                         .Where(r => r.ReferenceCode == code)
                         .Select(r => new { r.Amount, r.BatchAccount.ProviderAccountNo })
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("payment.not_found", $"Không có yêu cầu chuyển khoản nào mang mã {code}.");
        // Đang nối ngân hàng giả lập bên ngoài: nhờ chính ngân hàng chuyển khoản rồi báo có qua webhook, để sổ hai bên khớp nhau
        // (tự ghi nhận ở đây thì ngân hàng không biết, lát sau nó tự chuyển lần nữa và thành trả trùng).
        if (gateway is Infrastructure.Payments.IExternalPaymentSimulator bank)
        {
            var answer = await bank.PayNowAsync(target.ProviderAccountNo, code, req.Amount ?? (long)target.Amount, ct);
            return Ok(JsonSerializer.Deserialize<WebhookResult>(answer, JsonOptions)
                      ?? throw new BusinessRuleException("payment.provider_unavailable", "Ngân hàng giả lập trả lời không đọc được."));
        }
        var now = clock.GetUtcNow();
        var providerTxnId = $"SIM-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        var txn = new ProviderPaymentNotification(
            providerTxnId.Length > 40 ? providerTxnId[..40] : providerTxnId,
            target.ProviderAccountNo,
            req.Amount ?? (long)target.Amount,
            $"{code} gia lap chuyen khoan",
            now);
        return Ok(await webhook.ProcessAsync(txn, ct));
    }
}
