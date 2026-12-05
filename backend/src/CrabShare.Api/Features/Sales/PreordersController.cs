using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Sales;

/// <summary>WF-04 đặt trước sỉ và đặt cọc. Khách hàng và nhà đầu tư (đặt như khách hàng, BR-094) dùng chung.</summary>
[ApiController]
[Route("api/preorders")]
[Authorize(Policy = Policies.Customer)]
public sealed class PreordersController(PreorderService preorders) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("Đặt trước theo quy cách, theo số con hoặc kg; giữ đơn chờ cọc (BR-087…092, BR-234)")]
    public async Task<ActionResult<PreorderResponse>> Create(PreorderRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await preorders.CreateAsync(req, ct));

    [EndpointSummary("Liệt kê đơn đặt trước của tôi")]
    [HttpGet]
    public async Task<ActionResult<PagedResult<PreorderResponse>>> Mine([FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await preorders.MineAsync(paging, ct));

    [EndpointSummary("Xem chi tiết đơn đặt trước")]
    [HttpGet("{orderNo}")]
    [Authorize]
    public async Task<ActionResult<PreorderResponse>> Get(string orderNo, CancellationToken ct) => Ok(await preorders.GetAsync(orderNo, ct));

    [HttpGet("{orderNo}/tranches/{id:long}/replacements")]
    public async Task<ActionResult<IReadOnlyList<ReplacementBatch>>> Replacements(string orderNo, long id, CancellationToken ct)
        => Ok(await preorders.ReplacementsAsync(orderNo, id, ct));

    [HttpPost("{orderNo}/cancel")]
    [EndpointSummary("Huỷ đơn: chưa cọc không mất gì; đã cọc khi Lô còn gọi vốn thì cọc giữ tới khi đóng gọi vốn; Lô đã mở thì mất cọc (BR-096, BR-097)")]
    public async Task<ActionResult<PreorderResponse>> Cancel(string orderNo, CancelPreorderRequest req, CancellationToken ct)
        => Ok(await preorders.CancelAsync(orderNo, req, ct));

    [HttpPut("{orderNo}/tranches")]
    [EndpointSummary("Chia đơn thành các đợt giao trước khi Lô chuyển Selling (BR-234)")]
    public async Task<ActionResult<PreorderResponse>> SplitTranches(string orderNo, SplitTranchesRequest req, CancellationToken ct)
        => Ok(await preorders.SplitTranchesAsync(orderNo, req, ct));

    [HttpGet("delivery-quotes")]
    [EndpointSummary("Danh sách báo phí giao ngoài bán kính của tôi cho một Lô")]
    public async Task<ActionResult<IReadOnlyList<DeliveryQuoteResponse>>> MyDeliveryQuotes([FromQuery] string batchCode, CancellationToken ct)
        => Ok(await preorders.MyDeliveryQuotesAsync(batchCode, ct));

    [HttpPost("delivery-quotes")]
    [EndpointSummary("Gửi yêu cầu người nuôi báo điều kiện và phụ phí giao ngoài bán kính")]
    public async Task<ActionResult<DeliveryQuoteResponse>> RequestDeliveryQuote(PreorderRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await preorders.RequestDeliveryQuoteAsync(req, ct));
}

[ApiController]
public sealed class PreorderQueriesController(PreorderService preorders) : ControllerBase
{
    [HttpGet("api/batches/{code}/availability"), AllowAnonymous]
    [EndpointSummary("Số con còn đặt trước được của Lô, chung và theo quy cách (BR-055, BR-089)")]
    public async Task<ActionResult<AvailabilityResponse>> Availability(string code, CancellationToken ct)
        => Ok(await preorders.AvailabilityAsync(code, ct));

    [HttpGet("api/batches/{code}/delivery-area"), Authorize(Policy = Policies.Customer)]
    [EndpointSummary("Kiểm tra địa chỉ giao có nằm trong hay ngoài bán kính giao của Lô")]
    public async Task<ActionResult<DeliveryAreaResponse>> DeliveryArea(string code, [FromQuery] long? siteId, CancellationToken ct)
        => Ok(await preorders.CheckDeliveryAreaAsync(code, siteId, ct));

    [EndpointSummary("Liệt kê đơn đặt trước của hộ nuôi")]
    [HttpGet("api/operators/me/preorders"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<PagedResult<PreorderResponse>>> ForOperator([FromQuery] string? batchCode, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await preorders.ForOperatorAsync(batchCode, paging, ct));

    [HttpGet("api/operators/me/preorder-delivery-quotes"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Danh sách yêu cầu báo điều kiện và phụ phí giao ngoài bán kính cho hộ nuôi")]
    public async Task<ActionResult<IReadOnlyList<DeliveryQuoteResponse>>> OperatorDeliveryQuotes(CancellationToken ct)
        => Ok(await preorders.OperatorDeliveryQuotesAsync(ct));

    [HttpPost("api/operators/me/preorder-delivery-quotes/{id:long}/decision"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Người nuôi báo điều kiện & phụ phí theo từng đợt hoặc từ chối giao ngoài bán kính")]
    public async Task<ActionResult<DeliveryQuoteResponse>> DecideDeliveryQuote(long id, DeliveryQuoteDecisionRequest req, CancellationToken ct)
        => Ok(await preorders.DecideDeliveryQuoteAsync(id, req, ct));
}
