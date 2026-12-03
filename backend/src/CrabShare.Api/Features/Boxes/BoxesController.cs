using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Boxes;

[ApiController, Authorize, Route("api/boxes")]
public sealed class BoxesController(BoxService boxes) : ControllerBase
{
    [EndpointSummary("Liệt kê hộp nuôi")]
    [HttpGet, Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> List([FromQuery] BoxListQuery query, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await boxes.ListAsync(query, paging, ct));

    [EndpointSummary("Lấy toàn bộ sơ đồ kệ và trạng thái hộp của hộ nuôi")]
    [HttpGet("layout"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<BoxLayoutResponse>> Layout([FromQuery] string? batchCode, CancellationToken ct)
        => Ok(await boxes.LayoutAsync(batchCode, ct));

    [EndpointSummary("Dựng sơ đồ kệ hàng loạt bằng wizard")]
    [HttpPost("wizard")]
    public async Task<ActionResult<WizardBoxesResponse>> Wizard(WizardBoxesRequest request, CancellationToken ct)
        => StatusCode(201, await boxes.WizardAsync(request, ct));

    [EndpointSummary("Đăng ký một dãy hộp nuôi")]
    [HttpPost("range")]
    public async Task<IActionResult> Range(BoxRangeRequest request, CancellationToken ct)
        => StatusCode(201, await boxes.CreateRangeAsync(request, ct));

    [EndpointSummary("Đăng ký một hộp nuôi")]
    [HttpPost]
    public async Task<IActionResult> Create(CreateBoxRequest request, CancellationToken ct)
        => StatusCode(201, await boxes.CreateAsync(request, ct));

    [EndpointSummary("Đánh số và đổi trạng thái hàng loạt trong một transaction")]
    [HttpPatch("bulk")]
    public async Task<ActionResult<BulkUpdateBoxesResponse>> BulkUpdate(BulkUpdateBoxesRequest request, CancellationToken ct)
        => Ok(await boxes.BulkUpdateAsync(request, ct));

    [EndpointSummary("Xoá các ô kệ trống chưa có lịch sử")]
    [HttpPost("remove")]
    public async Task<ActionResult<RemoveBoxesResponse>> Remove(RemoveBoxesRequest request, CancellationToken ct)
        => Ok(await boxes.RemoveAsync(request, ct));

    [EndpointSummary("Đổi tên hiển thị của một kệ")]
    [HttpPatch("racks/rename")]
    public async Task<ActionResult<BulkUpdateBoxesResponse>> RenameRack(RenameRackRequest request, CancellationToken ct)
        => Ok(await boxes.RenameRackAsync(request, ct));

    [EndpointSummary("Sửa kích thước một kệ trống chưa có cua")]
    [HttpPost("racks/resize")]
    public async Task<ActionResult<WizardBoxesResponse>> ResizeRack(ResizeRackRequest request, CancellationToken ct)
        => Ok(await boxes.ResizeRackAsync(request, ct));

    [EndpointSummary("Gán vị trí kệ (dãy/kệ/tầng/cột) cho một hộp nuôi")]
    [HttpPatch("{slotId:long}/position")]
    public async Task<ActionResult<BulkUpdateBoxesResponse>> AssignPosition(long slotId, AssignBoxPositionRequest request, CancellationToken ct)
        => Ok(await boxes.AssignPositionAsync(slotId, request, ct));

    [EndpointSummary("Cập nhật hộp nuôi theo mã")]
    [HttpPatch("{slotCode}")]
    public async Task<IActionResult> Update(string slotCode, UpdateBoxRequest request, CancellationToken ct)
        => Ok(await boxes.UpdateAsync(slotCode, request, ct));
}
