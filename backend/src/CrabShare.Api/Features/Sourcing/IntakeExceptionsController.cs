using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>Hồ sơ ngoại lệ thiếu ảnh thả khi cua đã nghiệm thu chết trước khi có ảnh thả.</summary>
[ApiController]
[Authorize]
public sealed class IntakeExceptionsController(IntakeExceptionService exceptions) : ControllerBase
{
    [HttpPost("api/crab-units/{crabCode}/intake-exceptions")]
    [EndpointSummary("Chủ trại nộp hồ sơ ngoại lệ thiếu ảnh thả cho đúng một mã cua đã nghiệm thu và chết trước khi có ảnh thả")]
    public async Task<ActionResult<IntakeExceptionResponse>> Submit(string crabCode, CreateIntakeExceptionRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await exceptions.SubmitAsync(crabCode, req, ct));

    [HttpGet("api/batches/{code}/intake-exceptions")]
    [EndpointSummary("Danh sách hồ sơ ngoại lệ thiếu ảnh thả của một Lô")]
    public async Task<ActionResult<IReadOnlyList<IntakeExceptionResponse>>> ListByBatch(string code, CancellationToken ct)
        => Ok(await exceptions.ListByBatchAsync(code, ct));

    [HttpGet("api/admin/intake-exceptions")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Hàng chờ Admin duyệt hồ sơ ngoại lệ thiếu ảnh thả, theo trang; tìm bằng q, status=All để xem mọi trạng thái")]
    public async Task<ActionResult<PagedResult<IntakeExceptionResponse>>> AdminList([FromQuery] ReviewQueueQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await exceptions.ListAdminAsync(filter, paging, ct));

    [HttpPost("api/admin/intake-exceptions/{id:long:min(1)}/review")]
    [Notifies(Notice.IntakeExceptionReviewed, "id")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin độc lập duyệt hoặc từ chối hồ sơ ngoại lệ thiếu ảnh thả")]
    public async Task<ActionResult<IntakeExceptionResponse>> Review(long id, ReviewIntakeExceptionRequest req, CancellationToken ct)
        => Ok(await exceptions.ReviewAsync(id, req, ct));
}
