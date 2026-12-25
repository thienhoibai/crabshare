using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Funding;

/// <summary>AdminFinance — vốn vào theo lô và chạy chốt vốn ngay (TH-07).</summary>
[ApiController]
[Route("api/admin/funding")]
[Authorize(Policy = Policies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FundingAdminController(FundingAdminService funding, FundingCloseService close,
    CrabShare.Api.Features.Payments.CancelledBatchRefundService refunds) : ControllerBase
{
    [HttpGet("batches")]
    [EndpointSummary("Vốn vào theo lô, phân trang: đã giữ chỗ / đã xác nhận / mục tiêu, trạng thái chốt vốn, số lệnh hoàn; tìm bằng q, lọc bằng stage")]
    public async Task<ActionResult<AdminFundingPage>> Batches([FromQuery] AdminFundingQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await funding.ListAsync(filter, paging, ct));

    [HttpPost("close-due")]
    [EndpointSummary("Chạy ngay việc của job chốt vốn (job tự chạy mỗi phút): hết hạn giữ chỗ, chốt hoặc huỷ các lô tới hạn, tự gửi lệnh hoàn của lô không mở")]
    public async Task<ActionResult<FundingCloseResult>> CloseDue(CancellationToken ct)
    {
        var result = await close.RunAsync(ct);
        await refunds.RunAsync(ct);
        return Ok(result);
    }
}
