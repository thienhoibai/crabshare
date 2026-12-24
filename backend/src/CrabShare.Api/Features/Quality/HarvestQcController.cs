using CrabShare.Api.Common.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Quality;

[ApiController]
public sealed class HarvestQcController(HarvestVisitService visits) : ControllerBase
{
    [HttpGet("api/batches/{batchCode}/harvest-visit"), Authorize]
    [EndpointSummary("Lịch QC thu hoạch của Lô, quyền thao tác của người xem và sự cố đang mở")]
    public async Task<ActionResult<HarvestVisitView>> View(string batchCode, CancellationToken ct) => Ok(await visits.ViewAsync(batchCode, ct));

    [HttpPost("api/qc/harvest-assignments/{id:long}/respond"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("Nhân viên kiểm phẩm nhận, từ chối hoặc trả lại lịch kiểm thu hoạch")]
    public async Task<ActionResult<HarvestVisitView>> Respond(long id, HarvestRespondRequest request, CancellationToken ct)
        => Ok(await visits.RespondAsync(id, request, ct));

    [HttpPost("api/batches/{batchCode}/harvest-incidents"), Authorize]
    [EndpointSummary("Báo sự cố buổi thu hoạch: người kiểm chưa đến, gián đoạn, xin đổi lịch, trại chưa sẵn sàng")]
    public async Task<ActionResult<HarvestIncidentView>> Report(string batchCode, HarvestReportRequest request, CancellationToken ct)
        => Ok(await visits.ReportAsync(batchCode, request, ct));

    [HttpPost("api/admin/batches/{batchCode}/grading-qc/replace"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Đổi người kiểm của buổi thu hoạch, bắt buộc có lý do và phân công đang thấy")]
    public async Task<ActionResult<HarvestVisitView>> Replace(string batchCode, HarvestReplaceQcRequest request, CancellationToken ct)
        => Ok(await visits.ReplaceAsync(batchCode, request, ct));

    [HttpPost("api/admin/batches/{batchCode}/harvest-visit/reschedule"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Dời lịch buổi thu hoạch và mời lại người kiểm")]
    public async Task<ActionResult<HarvestVisitView>> Reschedule(string batchCode, HarvestRescheduleRequest request, CancellationToken ct)
        => Ok(await visits.RescheduleAsync(batchCode, request, ct));

    [HttpGet("api/admin/harvest-incidents"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Sự cố buổi thu hoạch: lọc đang mở, khẩn, quá hạn, theo Lô và loại")]
    public async Task<ActionResult<IReadOnlyList<AdminHarvestIncident>>> Incidents([FromQuery] string? filter, [FromQuery] string? batchCode,
        [FromQuery] string? kind, CancellationToken ct) => Ok(await visits.AdminListAsync(filter, batchCode, kind, ct));

    [HttpPost("api/admin/harvest-incidents/{id:long}/resolve"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin xử lý một sự cố buổi thu hoạch")]
    public async Task<ActionResult<HarvestIncidentView>> Resolve(long id, HarvestResolveRequest request, CancellationToken ct)
        => Ok(await visits.ResolveAsync(id, request, ct));
}
