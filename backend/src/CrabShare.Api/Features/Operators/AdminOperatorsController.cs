using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Operators;

[ApiController]
[Authorize(Policy = Policies.Admin)]
[Route("api/admin/operators")]
public sealed class AdminOperatorsController(OperatorReviewService operators, OperatorService profiles) : ControllerBase
{
    [EndpointSummary("Liệt kê hồ sơ hộ nuôi")]
    [HttpGet]
    public async Task<ActionResult<PagedResult<AdminOperatorResponse>>> List(
        [FromQuery] OperatorListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await operators.ListAsync(filter, paging, ct));

    [EndpointSummary("Chi tiết hồ sơ hộ nuôi để xét duyệt")]
    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminOperatorResponse>> Get(long id, CancellationToken ct)
        => Ok(await operators.GetAsync(id, ct));

    [EndpointSummary("Đối chiếu mã số thuế của hộ nuôi với dữ liệu Thuế")]
    [HttpGet("{id:long}/tax-check")]
    public async Task<ActionResult<TaxCheckResponse>> TaxCheck(long id, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await operators.CheckTaxAsync(id, ct));
    }

    [HttpGet("{id:long}/farm-photo")]
    public async Task<IActionResult> FarmPhoto(long id, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(await profiles.OpenFarmPhotoAsync(await operators.GetFarmPhotoUriAsync(id, null, ct), ct), "application/octet-stream");
    }

    [HttpGet("{id:long}/farm-photos/{photoId:long}")]
    public async Task<IActionResult> FarmPhotoById(long id, long photoId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(await profiles.OpenFarmPhotoAsync(await operators.GetFarmPhotoUriAsync(id, photoId, ct), ct), "application/octet-stream");
    }

    [EndpointSummary("Phê duyệt hồ sơ hộ nuôi")]
    [HttpPost("{id:long}/approve")]
    public async Task<ActionResult<AdminOperatorResponse>> Approve(long id, ApproveOperatorRequest req, CancellationToken ct)
        => Ok(await operators.DecideAsync(id, "approve", req.ApprovedSlotCapacity, null, ct));

    [EndpointSummary("Từ chối hồ sơ hộ nuôi")]
    [HttpPost("{id:long}/reject")]
    public async Task<ActionResult<AdminOperatorResponse>> Reject(long id, OperatorDecisionRequest req, CancellationToken ct)
        => Ok(await operators.DecideAsync(id, "reject", null, req.Reason, ct, req.TaxIdentifierMismatch, req.Sections));

    [EndpointSummary("Đình chỉ hộ nuôi")]
    [HttpPost("{id:long}/suspend")]
    public async Task<ActionResult<AdminOperatorResponse>> Suspend(long id, OperatorDecisionRequest req, CancellationToken ct)
        => Ok(await operators.DecideAsync(id, "suspend", null, req.Reason, ct));

    [EndpointSummary("Khôi phục hộ nuôi đang tạm dừng")]
    [HttpPost("{id:long}/reinstate")]
    public async Task<ActionResult<AdminOperatorResponse>> Reinstate(long id, OperatorDecisionRequest req, CancellationToken ct)
        => Ok(await operators.DecideAsync(id, "reinstate", null, req.Reason, ct));
}
