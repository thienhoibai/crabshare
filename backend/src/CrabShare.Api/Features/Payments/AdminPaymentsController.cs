using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Payments;

/// <summary>Đối soát chi trả cho admin (UC40): lệnh chi theo loại và trạng thái, gửi lệnh, giao dịch chưa khớp.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminPaymentsController(PaymentInstructionQueryService instructions, PayoutSendService payouts, IncomingReconciliationService reconciliation) : ControllerBase
{
    [HttpGet("payment-instructions")]
    [EndpointSummary("UC40 — Lệnh chi (giải ngân, chi trả, hoàn tiền) theo trang, lọc theo type, status, batchCode, tìm bằng q; mới nhất trước")]
    public async Task<ActionResult<PaymentInstructionPage>> Instructions([FromQuery] PaymentInstructionQuery query, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await instructions.ListAsync(query, paging, ct));

    [HttpPost("payment-instructions/{id:long}/send")]
    [EndpointSummary("UC40 — Gửi lệnh chi qua cổng thanh toán (sandbox xác nhận ngay → Succeeded; bị từ chối → Failed, gửi lại được)")]
    public async Task<ActionResult<PaymentInstructionResponse>> Send(long id, CancellationToken ct) => Ok(await payouts.SendAsync(id, ct));

    [HttpGet("payments/unmatched")]
    [EndpointSummary("UC40 — Giao dịch tiền vào chưa khớp khoản thu hoặc đến trễ, chờ đối soát tay; q tìm theo nội dung, số tiền, tên Lô, tên trại, mã giao dịch")]
    public async Task<ActionResult<PagedResult<UnmatchedTransactionResponse>>> Unmatched([FromQuery] UnmatchedTransactionQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await payouts.ListUnmatchedAsync(filter, paging, ct));

    [HttpGet("payments/unmatched/{id:long}/orders")]
    public async Task<ActionResult<IReadOnlyList<MatchOrderOption>>> MatchOptions(long id, CancellationToken ct)
        => Ok(await reconciliation.OptionsAsync(id, ct));

    [HttpPost("payments/unmatched/{id:long}/match")]
    public async Task<ActionResult<MatchedOrderResponse>> Match(long id, MatchOrderRequest request, CancellationToken ct)
        => Ok(await reconciliation.MatchAsync(id, request, ct));

    [HttpGet("payments/unmatched/{id:long}/contributions")]
    [EndpointSummary("UC40 — Các khoản góp ghép được với giao dịch: cùng Lô, còn giữ chỗ, đang chờ đúng số tiền này; sắp hết hạn trước")]
    public async Task<ActionResult<IReadOnlyList<MatchContributionOption>>> MatchContributionOptions(long id, CancellationToken ct)
        => Ok(await reconciliation.ContributionOptionsAsync(id, ct));

    [HttpPost("payments/unmatched/{id:long}/match-contribution")]
    [EndpointSummary("UC40 — Ghép giao dịch chuyển sai nội dung vào khoản góp đang chờ tiền, kèm căn cứ; xử lý tiếp như khi khớp mã")]
    public async Task<ActionResult<MatchedContributionResponse>> MatchContribution(long id, MatchContributionRequest request, CancellationToken ct)
        => Ok(await reconciliation.MatchContributionAsync(id, request, ct));

    [HttpPost("payments/unmatched/{id:long}/refund")]
    [EndpointSummary("UC40 — Lập lệnh hoàn giao dịch chưa khớp về tài khoản đã chuyển, kèm lý do; gửi lệnh ở danh sách lệnh chi")]
    public async Task<ActionResult<RefundedTransactionResponse>> Refund(long id, RefundTransactionRequest request, CancellationToken ct)
        => Ok(await reconciliation.RefundAsync(id, request, ct));
}
