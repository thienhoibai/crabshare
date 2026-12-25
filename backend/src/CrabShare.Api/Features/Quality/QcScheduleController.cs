using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Quality;

[ApiController]
[Authorize(Policy = Policies.Admin)]
public sealed class QcScheduleController(QcScheduleService schedule, MidCycleVisitScheduler scheduler) : ControllerBase
{
    [HttpGet("api/admin/qc-schedule")]
    [EndpointSummary("Lịch QC tổng hợp theo ngày, QC, Lô, trại, loại việc và tình trạng, kèm việc cần xử lý (BR-017)")]
    public async Task<ActionResult<QcScheduleResponse>> List([FromQuery] QcScheduleQuery query, CancellationToken ct) => Ok(await schedule.ListAsync(query, ct));

    [HttpGet("api/admin/qc-schedule/{assignmentId:long}")]
    [EndpointSummary("Chi tiết một việc QC và lịch sử đổi người, đổi lịch")]
    public async Task<ActionResult<QcScheduleDetail>> Detail(long assignmentId, CancellationToken ct) => Ok(await schedule.DetailAsync(assignmentId, ct));

    [HttpGet("api/admin/batches/{code}/mid-cycle-visit")]
    [EndpointSummary("Lịch thăm trại giữa vụ của Lô, có cả khi chưa có QC nào (BR-233)")]
    public async Task<ActionResult<AdminVisitResponse>> Visit(string code, CancellationToken ct) => Ok(await schedule.VisitAsync(code, ct));

    [HttpGet("api/admin/batches/{code}/mid-cycle-visit/slots")]
    [EndpointSummary("Khung giờ Admin chọn được trong một ngày và lý do khung bị khoá")]
    public async Task<ActionResult<IReadOnlyList<AdminVisitSlotOption>>> Slots(string code, [FromQuery, Required] DateOnly? date, CancellationToken ct)
        => Ok(await scheduler.SlotOptionsAsync(code, date!.Value, ct));

    [HttpPost("api/admin/batches/{code}/mid-cycle-visit/actions")]
    [EndpointSummary("Thử lại, bố trí, đổi, thu hồi hoặc yêu cầu kiểm lại; hệ thống bốc QC ngẫu nhiên, Admin chỉ chọn đích danh khi việc đã chuyển cho mình (BR-017, BR-233)")]
    public async Task<ActionResult<AdminVisitResponse>> Act(string code, AdminVisitActionRequest req, CancellationToken ct)
    {
        await scheduler.ActAsync(code, req, ct);
        return Ok(await schedule.VisitAsync(code, ct));
    }
}

[ApiController]
[Authorize]
public sealed class FarmVisitController(QcScheduleService schedule) : ControllerBase
{
    [HttpGet("api/batches/{code}/mid-cycle-visit")]
    [EndpointSummary("Lịch QC thăm trại đã được xác nhận, dành cho hộ nuôi của Lô (BR-233)")]
    public async Task<ActionResult<FarmVisitResponse>> Visit(string code, CancellationToken ct) => Ok(await schedule.FarmVisitAsync(code, ct));
}
