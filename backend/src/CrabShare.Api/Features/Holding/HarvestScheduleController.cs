using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Holding;

[ApiController, Authorize]
public sealed class HarvestScheduleController(HarvestScheduleService schedule) : ControllerBase
{
    [EndpointSummary("Cửa sổ thu hoạch của Lô lưu nuôi: ngày đến hạn, sớm nhất, tối đa và đề nghị gia hạn")]
    [HttpGet("api/batches/{code}/harvest-window")]
    public async Task<ActionResult<HarvestWindowResponse>> Window(string code, CancellationToken ct) => Ok(await schedule.WindowAsync(code, ct));

    [EndpointSummary("Thay đổi lịch thu hoạch đáng báo cho khách đặt trước và nhà đầu tư (sớm, gia hạn, quá hạn)")]
    [HttpGet("api/batches/{code}/harvest-notice")]
    public async Task<ActionResult<HarvestNoticeResponse>> Notice(string code, CancellationToken ct) => Ok(await schedule.NoticeAsync(code, ct));

    [EndpointSummary("Người nuôi xin gia hạn lưu nuôi (mỗi Lô được duyệt một lần, không vượt số ngày nuôi tối đa)")]
    [HttpPost("api/batches/{code}/holding/extension")]
    public async Task<ActionResult<HoldingExtensionResponse>> RequestExtension(string code, HoldingExtensionRequest req, CancellationToken ct)
        => Ok(await schedule.RequestExtensionAsync(code, req, ct));

    [EndpointSummary("Admin xem các đề nghị gia hạn lưu nuôi theo trang; q tìm theo mã Lô, tên Lô, tên trại")]
    [HttpGet("api/admin/holding-extensions"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<PagedResult<HoldingExtensionResponse>>> List([FromQuery] HoldingExtensionQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await schedule.ListExtensionsAsync(filter, paging, ct));

    [EndpointSummary("Admin duyệt hoặc từ chối đề nghị gia hạn lưu nuôi")]
    [HttpPost("api/admin/holding-extensions/{id:long}/decision"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<HoldingExtensionResponse>> Decide(long id, HoldingExtensionDecisionRequest req, CancellationToken ct)
        => Ok(await schedule.DecideExtensionAsync(id, req, ct));
}
