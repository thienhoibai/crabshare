using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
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

    [HttpPost("api/qc/batches/{batchCode}/grading/pause"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("Người kiểm tạm dừng buổi kiểm hoặc xin bàn giao")]
    public async Task<ActionResult<HarvestVisitView>> Pause(string batchCode, HarvestPauseRequest request, CancellationToken ct)
        => Ok(await visits.PauseAsync(batchCode, request, byAdmin: false, ct));

    [HttpPost("api/qc/batches/{batchCode}/grading/resume"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("Người kiểm đang được phân tiếp tục buổi kiểm đang tạm dừng")]
    public async Task<ActionResult<HarvestVisitView>> Resume(string batchCode, CancellationToken ct)
        => Ok(await visits.ResumeAsync(batchCode, ct));

    [HttpPost("api/admin/batches/{batchCode}/grading/pause"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin tạm khoá buổi kiểm sau khi xác minh có gián đoạn")]
    public async Task<ActionResult<HarvestVisitView>> AdminPause(string batchCode, HarvestPauseRequest request, CancellationToken ct)
        => Ok(await visits.PauseAsync(batchCode, request, byAdmin: true, ct));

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

    [HttpPost("api/qc/batches/{batchCode}/harvest-incidents/missing-crab"), Authorize(Policy = Policies.Qc), Consumes("multipart/form-data")]
    [EndpointSummary("Người kiểm báo không tìm thấy cua trong hộp, kèm ảnh")]
    public async Task<ActionResult<HarvestIncidentView>> Missing(string batchCode, [FromForm] MissingCrabRequest request, CancellationToken ct)
        => Ok(await visits.ReportMissingAsync(batchCode, request, ct));

    [HttpPost("api/qc/harvest-incidents/{id:long}/death"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("Người kiểm xác nhận hoặc bác báo cáo cua chết của người nuôi trong buổi thu hoạch")]
    public async Task<ActionResult<HarvestIncidentView>> JudgeDeath(long id, DeathVerdictRequest request, CancellationToken ct)
        => Ok(await visits.JudgeDeathAsync(id, request, ct));

    [HttpPost("api/harvest-incidents/{id:long}/explanation"), Authorize, Consumes("multipart/form-data")]
    [EndpointSummary("Người nuôi giải trình sự cố hộp trống")]
    public async Task<ActionResult<HarvestIncidentView>> Explain(long id, [FromForm] HarvestExplanationRequest request, CancellationToken ct)
        => Ok(await visits.ExplainAsync(id, request, ct));

    [HttpGet("api/harvest-incidents/{id:long}/photo"), Authorize]
    [EndpointSummary("Ảnh hộp trống (which=report) hoặc ảnh giải trình (which=explanation)")]
    public async Task<IActionResult> Photo(long id, [FromQuery] string? which, CancellationToken ct)
    {
        var (content, type) = await visits.PhotoAsync(id, which, ct);
        return File(content, type);
    }

    [HttpGet("api/admin/harvest-incidents"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Sự cố buổi thu hoạch theo trang: filter là việc cần làm (mặc định đang mở), batchCode để chỉ lấy một Lô, tìm bằng q")]
    public async Task<ActionResult<PagedResult<AdminHarvestIncident>>> Incidents([FromQuery] HarvestIncidentQuery query, [FromQuery] PageQuery paging,
        CancellationToken ct) => Ok(await visits.AdminListAsync(query, paging, ct));

    [HttpPost("api/admin/harvest-incidents/{id:long}/resolve"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin xử lý một sự cố buổi thu hoạch")]
    public async Task<ActionResult<HarvestIncidentView>> Resolve(long id, HarvestResolveRequest request, CancellationToken ct)
        => Ok(await visits.ResolveAsync(id, request, ct));
}
