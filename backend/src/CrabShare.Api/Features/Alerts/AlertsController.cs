using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Alerts;

[ApiController, Authorize]
public sealed class AlertsController(AlertService alerts) : ControllerBase
{
    [EndpointSummary("Xem cảnh báo của hộ nuôi đang đăng nhập")]
    [HttpGet("api/operators/me/alerts"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<IReadOnlyList<AlertResponse>>> Mine([FromQuery] AlertFilter filter, CancellationToken ct)
        => Ok(await alerts.ListMineAsync(filter.Status, ct));

    [EndpointSummary("Cảnh báo của hộ nuôi theo trang, tìm bằng q; dùng cho web (ứng dụng mobile đọc danh sách không phân trang)")]
    [HttpGet("api/operators/me/alerts/paged"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<AlertPage>> MinePaged([FromQuery] AlertListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await alerts.PageMineAsync(filter, paging, ct));

    [EndpointSummary("Xem cảnh báo của một lô")]
    [HttpGet("api/batches/{code}/alerts"), Authorize(Policy = Policies.Investor)]
    public async Task<ActionResult<IReadOnlyList<AlertResponse>>> Batch(string code, [FromQuery] AlertFilter filter, CancellationToken ct)
        => Ok(await alerts.ListInvestorAsync(code, filter.Status, ct));

    [EndpointSummary("Xác nhận đã tiếp nhận cảnh báo")]
    [HttpPost("api/alerts/{id:long}/acknowledge"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<AlertResponse>> Acknowledge(long id, AcknowledgeAlertRequest request, CancellationToken ct)
        => Ok(await alerts.AcknowledgeAsync(id, request.ResponseNote, ct));
}
