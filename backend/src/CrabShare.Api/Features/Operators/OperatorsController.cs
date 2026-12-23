using CrabShare.Api.Features.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Operators;

[ApiController]
[Authorize]
[Route("api/operators")]
public sealed class OperatorsController(OperatorService operators) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("UC04 — Tạo hồ sơ hộ nuôi nháp")]
    public async Task<ActionResult<OperatorResponse>> Create(OperatorProfileRequest req, CancellationToken ct)
        => CreatedAtAction(nameof(Me), await operators.CreateAsync(req, ct));

    // Xác minh role/membership từ DB trong service: token trước khi đăng ký vẫn dùng được cho UC04.
    [EndpointSummary("Xem hồ sơ hộ nuôi của tôi")]
    [HttpGet("me")]
    public async Task<ActionResult<OperatorResponse>> Me(CancellationToken ct)
        => Ok(await operators.GetMeAsync(ct));

    [EndpointSummary("Cập nhật hồ sơ hộ nuôi")]
    [HttpPut("me")]
    public async Task<ActionResult<OperatorResponse>> Update(OperatorProfileRequest req, CancellationToken ct)
        => Ok(await operators.UpdateAsync(req, ct));

    [HttpPost("me/submit")]
    [Notifies(Notice.OperatorSubmitted)]
    [EndpointSummary("UC04 — Gửi hồ sơ hộ nuôi xét duyệt")]
    public async Task<ActionResult<OperatorResponse>> Submit(CancellationToken ct)
        => Ok(await operators.SubmitAsync(ct));

    [HttpPost("me/farm-photo")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> UploadFarmPhoto(IFormFile file, CancellationToken ct)
    {
        await operators.AddFarmPhotoAsync(file, ct);
        return NoContent();
    }

    [HttpGet("me/farm-photo")]
    public async Task<IActionResult> FarmPhoto(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(await operators.OpenMyFarmPhotoAsync(null, ct), "application/octet-stream");
    }

    [HttpPost("me/farm-photos")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<OperatorFarmPhotoResponse>> AddFarmPhoto(IFormFile file, CancellationToken ct)
        => Ok(await operators.AddFarmPhotoAsync(file, ct));

    [HttpGet("me/farm-photos/{photoId:long}")]
    public async Task<IActionResult> FarmPhotoById(long photoId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(await operators.OpenMyFarmPhotoAsync(photoId, ct), "application/octet-stream");
    }

    [HttpDelete("me/farm-photos/{photoId:long}")]
    public async Task<IActionResult> DeleteFarmPhoto(long photoId, CancellationToken ct)
    {
        await operators.DeleteFarmPhotoAsync(photoId, ct);
        return NoContent();
    }

    [HttpPost("me/appeal")]
    [EndpointSummary("Gửi kháng nghị khi hộ nuôi bị tạm dừng")]
    public async Task<ActionResult<OperatorResponse>> Appeal(OperatorDecisionRequest req, CancellationToken ct)
        => Ok(await operators.AppealAsync(req, ct));

    // BR-007: mỗi hộ nuôi một tài khoản do người đại diện đứng tên, không khai nhân viên. Chỉ còn xem danh sách (dữ liệu cũ).
    [EndpointSummary("Liệt kê thành viên hộ nuôi")]
    [HttpGet("me/members")]
    public async Task<ActionResult<IReadOnlyList<OperatorMemberResponse>>> Members(CancellationToken ct)
        => Ok(await operators.ListMembersAsync(ct));
}
