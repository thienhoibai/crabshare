using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Funding;

/// <summary>Luồng góp vốn màn 1–2 và 4: xác nhận rủi ro (UC11) → số tiền và giữ chỗ (UC10) → mã VietQR (UC12).</summary>
[ApiController]
[Route("api")]
[Authorize(Policy = Policies.Investor)]
public sealed class FundingController(FundingService funding, FundingCloseService close) : ControllerBase
{
    [HttpGet("risk-disclosures/active")]
    [EndpointSummary("UC11 — Bản công bố rủi ro đang hiệu lực (kèm thời điểm tôi đã xác nhận, nếu có)")]
    public async Task<ActionResult<RiskDisclosureResponse>> ActiveDisclosure(CancellationToken ct)
        => Ok(await funding.GetActiveDisclosureAsync(ct));

    [HttpPost("risk-acknowledgements")]
    [EndpointSummary("UC11 — Xác nhận đã đọc hết bản công bố rủi ro (scrolledToEnd phải là true)")]
    public async Task<ActionResult<RiskAcknowledgementResponse>> Acknowledge(AcknowledgeRiskRequest req, CancellationToken ct)
        => Ok(await funding.AcknowledgeAsync(req, ct));

    [HttpGet("funding/batches")]
    [EndpointSummary("Các lô đang mở gọi vốn")]
    public async Task<ActionResult<IReadOnlyList<FundingBatchSummary>>> OpenBatches(CancellationToken ct)
        => Ok(await funding.ListOpenAsync(ct));

    [HttpGet("funding/batches/{code}")]
    [EndpointSummary("Số liệu gọi vốn của một lô + điều kiện của tôi + khoản tôi đang giữ chỗ")]
    public async Task<ActionResult<FundingBatchResponse>> Batch(string code, CancellationToken ct)
        => Ok(await funding.GetBatchAsync(code, ct));

    [HttpPost("batches/{code}/contributions")]
    [EndpointSummary("UC10 — Giữ chỗ góp vốn: cần đã eKYC + đã xác nhận rủi ro; không vượt max_capital")]
    public async Task<ActionResult<ContributionResponse>> Reserve(string code, ReserveContributionRequest req, CancellationToken ct)
    {
        var contribution = await funding.ReserveAsync(code, req, ct);
        return Created($"/api/me/contributions#{contribution.ContributionId}", contribution);
    }

    [HttpPost("contributions/{id:long}/payment-requests")]
    [EndpointSummary("UC12 — Mã VietQR cho khoản đang giữ chỗ; gọi lại khi mã còn hạn thì trả đúng mã đó (200), không sinh mã mới")]
    public async Task<ActionResult<PaymentRequestResponse>> RequestPayment(long id, CancellationToken ct)
    {
        var (payment, created) = await funding.RequestPaymentAsync(id, ct);
        return created ? Created($"/api/payment-requests/{payment.PaymentRequestId}", payment) : Ok(payment);
    }

    [HttpDelete("contributions/{id:long}")]
    [EndpointSummary("Huỷ khoản đang giữ chỗ (chưa thanh toán)")]
    public async Task<IActionResult> Cancel(long id, CancellationToken ct)
    {
        await funding.CancelAsync(id, ct);
        return NoContent();
    }

    [HttpPost("contributions/{id:long}/withdraw")]
    [EndpointSummary("Rút lại khoản đã chuyển tiền mà người nuôi chưa ký sau 24 giờ; lập lệnh hoàn đủ 100%")]
    public async Task<IActionResult> Withdraw(long id, CancellationToken ct)
    {
        await close.WithdrawPaidAsync(id, ct);
        return NoContent();
    }

    [HttpGet("me/contributions")]
    [EndpointSummary("Các khoản góp của tôi")]
    public async Task<ActionResult<IReadOnlyList<ContributionResponse>>> Mine(CancellationToken ct)
        => Ok(await funding.MineAsync(ct));
}
