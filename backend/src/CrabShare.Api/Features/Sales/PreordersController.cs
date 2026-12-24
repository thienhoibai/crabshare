using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Sales;

/// <summary>WF-04 bao tiêu có cọc: nhà đầu tư đặt mua trước cua của Lô mình đã góp vốn. Khách hàng vẫn xem được đơn cũ và đơn mua trực tiếp.</summary>
[ApiController]
[Route("api/preorders")]
[Authorize(Policy = Policies.Customer)]
public sealed class PreordersController(PreorderService preorders) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("Đặt trước theo quy cách, theo số con hoặc kg; giữ đơn chờ cọc (BR-087…092, BR-234)")]
    public async Task<ActionResult<PreorderResponse>> Create(PreorderRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await preorders.CreateAsync(req, ct));

    [EndpointSummary("Đơn của tôi theo trang; kind = Offtake (bao tiêu) hoặc Direct (mua trực tiếp), state = Open hoặc Closed, tìm bằng q")]
    [HttpGet]
    public async Task<ActionResult<CustomerOrderPage>> Mine([FromQuery] CustomerOrderQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await preorders.MineAsync(filter, paging, ct));

    [EndpointSummary("Xem chi tiết đơn đặt trước")]
    [HttpGet("{orderNo}")]
    [Authorize]
    public async Task<ActionResult<PreorderResponse>> Get(string orderNo, CancellationToken ct) => Ok(await preorders.GetAsync(orderNo, ct));

    [HttpGet("{orderNo}/tranches/{id:long}/replacements")]
    public async Task<ActionResult<IReadOnlyList<ReplacementBatch>>> Replacements(string orderNo, long id, CancellationToken ct)
        => Ok(await preorders.ReplacementsAsync(orderNo, id, ct));

    [HttpPost("{orderNo}/cancel")]
    [Notifies(Notice.OrderCancelled, "orderNo")]
    [EndpointSummary("Huỷ đơn: chưa cọc không mất gì; đã cọc mà Lô chưa mở thì hoàn đủ cọc; Lô đã mở thì mất cọc (BR-096, BR-097)")]
    public async Task<ActionResult<PreorderResponse>> Cancel(string orderNo, CancelPreorderRequest req, CancellationToken ct)
        => Ok(await preorders.CancelAsync(orderNo, req, ct));

    [HttpPut("{orderNo}/tranches")]
    [EndpointSummary("Chia đơn thành các đợt giao trước khi Lô chuyển Selling (BR-234)")]
    public async Task<ActionResult<PreorderResponse>> SplitTranches(string orderNo, SplitTranchesRequest req, CancellationToken ct)
        => Ok(await preorders.SplitTranchesAsync(orderNo, req, ct));
}

[ApiController]
public sealed class PreorderQueriesController(PreorderService preorders) : ControllerBase
{
    [HttpGet("api/batches/{code}/availability"), AllowAnonymous]
    [EndpointSummary("Số con còn đặt trước được của Lô, chung và theo quy cách (BR-055, BR-089)")]
    public async Task<ActionResult<AvailabilityResponse>> Availability(string code, CancellationToken ct)
        => Ok(await preorders.AvailabilityAsync(code, ct));

    [HttpGet("api/batches/{code}/delivery-area"), Authorize(Policy = Policies.Customer)]
    [EndpointSummary("Kiểm tra địa chỉ giao có nằm trong bán kính giao của Lô và có cần cam kết giao xa không")]
    public async Task<ActionResult<DeliveryAreaResponse>> DeliveryArea(string code, [FromQuery] long? siteId, CancellationToken ct)
        => Ok(await preorders.CheckDeliveryAreaAsync(code, siteId, ct));

    [EndpointSummary("Đơn đặt trước của hộ nuôi theo trang, lọc theo Lô, trạng thái, tìm bằng q; kèm số đơn đang giữ hàng")]
    [HttpGet("api/operators/me/preorders"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<OperatorOrderPage>> ForOperator([FromQuery] OperatorOrderQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await preorders.ForOperatorAsync(filter, paging, ct));
}
