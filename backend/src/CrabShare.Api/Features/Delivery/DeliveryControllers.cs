using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Delivery;

/// <summary>Đợt giao, chuyến giao, cân hai lần, nghiệm thu, phần còn lại (BR-160 – BR-169, BR-234).</summary>
[ApiController]
[Authorize]
public sealed class DeliveryController(DeliveryService delivery) : ControllerBase
{
    private const long PhotoLimit = 12 * 1024 * 1024;

    [HttpGet("api/batches/{code}/delivery-tranches")]
    [EndpointSummary("Các đợt giao của Lô kèm số con đã phân bổ theo từng dòng")]
    public async Task<ActionResult<IReadOnlyList<TrancheStatusResponse>>> Tranches(string code, CancellationToken ct) => Ok(await delivery.TranchesAsync(code, ct));

    [HttpGet("api/batches/{code}/allocations")]
    [EndpointSummary("Phân bổ hàng của Lô (BR-160)")]
    public async Task<ActionResult<IReadOnlyList<AllocationResponse>>> Allocations(string code, CancellationToken ct) => Ok(await delivery.AllocationsAsync(code, ct));

    [HttpPost("api/delivery-tranches/{id:long}/shipments")]
    [EndpointSummary("Lập chuyến giao cho đợt; bù cua còn thiếu, cho phép thay cua cùng size hạng cao hơn; phát QR đơn")]
    public async Task<ActionResult<ShipmentResponse>> CreateShipment(long id, CreateShipmentRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await delivery.CreateShipmentAsync(id, req, ct));

    [HttpPost("api/delivery-tranches/{id:long}/schedule")]
    public async Task<IActionResult> ProposeSchedule(long id, ScheduleChangeRequest req, CancellationToken ct)
    { await delivery.ProposeScheduleAsync(id, req, ct); return NoContent(); }

    [HttpPost("api/delivery-tranches/{id:long}/schedule/reply")]
    [Notifies(Notice.ScheduleReplied, "id")]
    public async Task<IActionResult> ReplySchedule(long id, ScheduleReplyRequest req, CancellationToken ct)
    { await delivery.ReplyScheduleAsync(id, req, ct); return NoContent(); }

    [HttpPost("api/delivery-tranches/{id:long}/cancel")]
    [Notifies(Notice.TrancheCancelled, "id")]
    [EndpointSummary("Huỷ đợt chưa xuất vì thiếu cua, hoàn cọc của đợt ngay; còn đủ cua thì chuyển Quản trị viên duyệt (BR-160)")]
    public async Task<ActionResult<OrderDeliveriesResponse>> CancelTranche(long id, CancelTrancheRequest req, CancellationToken ct)
        => Ok(await delivery.CancelTrancheAsync(id, req, ct));

    [EndpointSummary("Xem chuyến giao hàng theo mã")]
    [HttpGet("api/shipments/{shipmentNo}")]
    public async Task<ActionResult<ShipmentResponse>> Shipment(string shipmentNo, CancellationToken ct) => Ok(await delivery.ShipmentAsync(shipmentNo, ct));

    [HttpPost("api/shipments/{shipmentNo}/dispatch")]
    [Notifies(Notice.DispatchShortage, "shipmentNo")]
    [EndpointSummary("Xuất hàng, cân lần một theo từng dòng (BR-164)")]
    public async Task<ActionResult<ShipmentResponse>> Dispatch(string shipmentNo, DispatchRequest req, CancellationToken ct)
        => Ok(await delivery.DispatchAsync(shipmentNo, req, ct));

    [HttpPost("api/shipments/{shipmentNo}/arrive")]
    [Notifies(Notice.ShipmentArrived, "shipmentNo")]
    [EndpointSummary("Người nuôi báo xe đã tới điểm hẹn; sau bước này mới cân lần hai")]
    public async Task<ActionResult<ShipmentResponse>> Arrive(string shipmentNo, CancellationToken ct) => Ok(await delivery.ArriveAsync(shipmentNo, null, ct));

    [HttpPost("api/shipments/{shipmentNo}/arrival-photo"), Consumes("multipart/form-data"), RequestSizeLimit(PhotoLimit)]
    [Notifies(Notice.ShipmentArrived, "shipmentNo")]
    [EndpointSummary("Người nuôi báo đã tới điểm hẹn kèm ảnh; có ảnh thì khách không huỷ đợt vì trễ được nữa")]
    public async Task<ActionResult<ShipmentResponse>> ArriveWithPhoto(string shipmentNo, [FromForm] ShipmentPhotoRequest req, CancellationToken ct)
        => Ok(await delivery.ArriveAsync(shipmentNo, req.Photo, ct));

    [HttpPost("api/shipments/{shipmentNo}/return-photo"), Consumes("multipart/form-data"), RequestSizeLimit(PhotoLimit)]
    [EndpointSummary("Ảnh cua chết hoặc mất khi trại đối soát cua khách không nhận")]
    public async Task<ActionResult<ShipmentResponse>> ReturnPhoto(string shipmentNo, [FromForm] ShipmentPhotoRequest req, CancellationToken ct)
        => Ok(await delivery.SaveReturnPhotoAsync(shipmentNo, req.Photo!, ct));

    [HttpGet("api/shipments/{shipmentNo}/photos/{which}")]
    [EndpointSummary("Xem ảnh của chuyến: arrival (tại điểm hẹn) hoặc return (cua chết, mất)")]
    public async Task<IActionResult> ShipmentPhoto(string shipmentNo, string which, CancellationToken ct)
    {
        var (content, type) = await delivery.ShipmentPhotoAsync(shipmentNo, which, ct);
        return File(content, type);
    }

    [HttpPost("api/delivery-tranches/{id:long}/schedule/confirm")]
    [Notifies(Notice.ScheduleConfirmed, "id")]
    [EndpointSummary("Người nuôi chốt lại giờ giao đơn bao tiêu sau phân hạng, giữ đúng giờ đã hẹn")]
    public async Task<IActionResult> ConfirmSchedule(long id, CancellationToken ct)
    { await delivery.ConfirmScheduleAsync(id, ct); return NoContent(); }

    [HttpPost("api/delivery-tranches/{id:long}/late-cancel")]
    [Notifies(Notice.LateTrancheCancelled, "id")]
    [EndpointSummary("Khách huỷ đợt vì trại trễ hẹn và nhận lại đủ cọc của đợt")]
    public async Task<ActionResult<OrderDeliveriesResponse>> LateCancel(long id, CancellationToken ct) => Ok(await delivery.CancelLateTrancheAsync(id, ct));

    [HttpGet("api/admin/tranche-cancellations"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Trại xin huỷ đợt giao khi còn đủ cua, chờ quản trị viên duyệt")]
    public async Task<ActionResult<IReadOnlyList<TrancheCancellationResponse>>> TrancheCancellations(CancellationToken ct) => Ok(await delivery.TrancheCancellationsAsync(ct));

    [HttpPost("api/admin/delivery-tranches/{id:long}/cancel-decision"), Authorize(Policy = Policies.Admin)]
    [Notifies(Notice.TrancheCancelDecided, "id")]
    [EndpointSummary("Quản trị viên duyệt huỷ đợt (hoàn cọc ngay) hoặc yêu cầu trại giao")]
    public async Task<ActionResult<OrderDeliveriesResponse>> DecideTrancheCancel(long id, ReturnDecisionRequest req, CancellationToken ct)
        => Ok(await delivery.DecideTrancheCancelAsync(id, req, ct));

    [HttpGet("api/admin/crab-returns"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Chuyến có cua khách không nhận mà trại quá hạn xác nhận đã về")]
    public async Task<ActionResult<IReadOnlyList<OverdueCrabReturnResponse>>> CrabReturns(CancellationToken ct) => Ok(await delivery.OverdueCrabReturnsAsync(ct));

    [HttpPost("api/shipments/{shipmentNo}/receipt")]
    [EndpointSummary("Ghi cân lần hai khi nhận và lập biên bản nghiệm thu chờ khách xác nhận (BR-165)")]
    public async Task<ActionResult<ShipmentResponse>> Receipt(string shipmentNo, ReceiptRequest req, CancellationToken ct)
        => Ok(await delivery.RecordReceiptAsync(shipmentNo, req, ct));

    [HttpPost("api/shipments/{shipmentNo}/acceptance/confirm")]
    [Notifies(Notice.AcceptanceConfirmed, "shipmentNo")]
    [EndpointSummary("Khách xác nhận nghiệm thu: tiền hàng, trừ cọc, phần còn lại qua VietQR; trả đủ mới giao cua và xuất hoá đơn (BR-166 – BR-171)")]
    public async Task<ActionResult<ShipmentResponse>> Confirm(string shipmentNo, CancellationToken ct) => Ok(await delivery.ConfirmAcceptanceAsync(shipmentNo, ct));

    [HttpPost("api/shipments/{shipmentNo}/excluded-crabs/resolve")]
    [EndpointSummary("Người nuôi đối soát cua bị trả hoặc thiếu sau khi chốt chuyến: về lại trại (Returned) hoặc chết/mất khi vận chuyển (Lost)")]
    public async Task<ActionResult<ShipmentResponse>> ResolveExcludedCrabs(string shipmentNo, ResolveExcludedCrabsRequest req, CancellationToken ct)
        => Ok(await delivery.ResolveExcludedCrabsAsync(shipmentNo, req, ct));

    [HttpPost("api/shipments/{shipmentNo}/acceptance/refuse")]
    [Notifies(Notice.AcceptanceRefused, "shipmentNo")]
    [EndpointSummary("Khách từ chối nhận: mất cọc, cua trên chuyến quay về để bán lại (BR-169)")]
    public async Task<ActionResult<ShipmentResponse>> Refuse(string shipmentNo, RefuseDeliveryRequest req, CancellationToken ct)
        => Ok(await delivery.RefuseAsync(shipmentNo, req, ct));

    [HttpPost("api/shipments/{shipmentNo}/handover/wait")]
    [Notifies(Notice.HandoverExtended, "shipmentNo")]
    [EndpointSummary("Khách chưa trả tiền tại điểm hẹn: người nuôi chờ thêm một lượt")]
    public async Task<ActionResult<ShipmentResponse>> WaitForPayment(string shipmentNo, CancellationToken ct) => Ok(await delivery.WaitForPaymentAsync(shipmentNo, ct));

    [HttpPost("api/shipments/{shipmentNo}/handover/take-back")]
    [EndpointSummary("Quá hạn trả tiền tại điểm hẹn: người nuôi mang cua về, khách mất cọc")]
    public async Task<ActionResult<ShipmentResponse>> TakeBackUnpaid(string shipmentNo, CancellationToken ct) => Ok(await delivery.TakeBackUnpaidAsync(shipmentNo, ct));

    [HttpPost("api/shipments/{shipmentNo}/debt-payment")]
    [EndpointSummary("Người mua lấy mã chuyển khoản mới để trả khoản còn nợ của chuyến đã nhận, khi đơn đã mất cọc và Lô chưa công bố quyết toán")]
    public async Task<ActionResult<ShipmentResponse>> DebtPayment(string shipmentNo, CancellationToken ct) => Ok(await delivery.RequestDebtPaymentAsync(shipmentNo, ct));

    [HttpPost("api/shipments/{shipmentNo}/shortage/reply")]
    [Notifies(Notice.ShortageReplied, "shipmentNo")]
    public async Task<ActionResult<ShipmentResponse>> ReplyShortage(string shipmentNo, ShipmentReplyRequest req, CancellationToken ct)
        => Ok(await delivery.ReplyShortageAsync(shipmentNo, req, ct));

    [HttpPost("api/shipments/{shipmentNo}/buyer-receipt")]
    [Notifies(Notice.BuyerReceipt, "shipmentNo")]
    public async Task<ActionResult<ShipmentResponse>> BuyerReceipt(string shipmentNo, BuyerReceiptRequest req, CancellationToken ct)
        => Ok(await delivery.SubmitBuyerReceiptAsync(shipmentNo, req, ct));

    [HttpPost("api/shipments/{shipmentNo}/buyer-receipt/reply")]
    [Notifies(Notice.BuyerReceiptReplied, "shipmentNo")]
    public async Task<ActionResult<ShipmentResponse>> ReplyReceipt(string shipmentNo, ShipmentReplyRequest req, CancellationToken ct)
        => Ok(await delivery.ReplyReceiptAsync(shipmentNo, req, ct));

    [HttpGet("api/admin/shipment-returns"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Yêu cầu trả cả chuyến mà trại quá hạn trả lời, chờ quản trị viên quyết")]
    public async Task<ActionResult<IReadOnlyList<EscalatedReturnResponse>>> EscalatedReturns(CancellationToken ct) => Ok(await delivery.EscalatedReturnsAsync(ct));

    [HttpPost("api/admin/shipments/{shipmentNo}/return-decision"), Authorize(Policy = Policies.Admin)]
    [Notifies(Notice.ReturnDecided, "shipmentNo")]
    [EndpointSummary("Quản trị viên quyết yêu cầu trả cả chuyến: lỗi của trại thì hoàn cọc, không thì khách nhận hàng")]
    public async Task<ActionResult<ShipmentResponse>> DecideReturn(string shipmentNo, ReturnDecisionRequest req, CancellationToken ct)
        => Ok(await delivery.DecideReturnAsync(shipmentNo, req, ct));

    [HttpGet("api/shipments/{shipmentNo}/weight-report")]
    [EndpointSummary("Phiếu đối chiếu cân của từng cá thể và từng quy cách trong chuyến")]
    public async Task<ActionResult<ShipmentWeightReport>> WeightReport(string shipmentNo, CancellationToken ct)
        => Ok(await delivery.WeightReportAsync(shipmentNo, ct));

    [HttpPost("api/shipments/{shipmentNo}/reweigh")]
    public async Task<IActionResult> Reweigh(string shipmentNo, ReweighRequest req, CancellationToken ct)
    {
        await delivery.ReweighAsync(shipmentNo, req, ct);
        return NoContent();
    }

    [HttpGet("api/shipments/{shipmentNo}/weight-report/excel")]
    [EndpointSummary("Tải phiếu đối chiếu cân của chuyến dưới dạng Excel")]
    public async Task<IActionResult> ExportWeightReport(string shipmentNo, CancellationToken ct)
    {
        var report = await delivery.WeightReportAsync(shipmentNo, ct);
        return File(report.Export(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Phieu-can-{report.ShipmentNo}.xlsx");
    }

    [HttpGet("api/preorders/{orderNo}/deliveries")]
    [EndpointSummary("Chuyến giao, nghiệm thu, hoá đơn và phần còn lại của một đơn")]
    public async Task<ActionResult<OrderDeliveriesResponse>> OrderDeliveries(string orderNo, CancellationToken ct)
        => Ok(await delivery.OrderDeliveriesAsync(orderNo, ct));
}

/// <summary>Đổi trả, khiếu nại và đánh giá đơn (BR-172 – BR-176).</summary>
[ApiController]
[Authorize]
public sealed class ClaimsController(ClaimService claims) : ControllerBase
{
    private const long PhotoLimit = 12 * 1024 * 1024;

    [HttpPost("api/preorders/{orderNo}/claims"), Consumes("multipart/form-data"), RequestSizeLimit(PhotoLimit)]
    [Notifies(Notice.ClaimCreated, "orderNo")]
    [EndpointSummary("Khách gửi khiếu nại hoặc trả hàng trong hạn đổi trả, kèm ảnh chụp trong app (BR-172)")]
    public async Task<ActionResult<ClaimResponse>> Create(string orderNo, [FromForm] CreateClaimRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await claims.CreateAsync(orderNo, req, ct));

    [EndpointSummary("Xem chi tiết khiếu nại")]
    [HttpGet("api/claims/{claimNo}")]
    public async Task<ActionResult<ClaimResponse>> Get(string claimNo, CancellationToken ct) => Ok(await claims.GetAsync(claimNo, ct));

    [EndpointSummary("Xem ảnh đính kèm khiếu nại")]
    [HttpGet("api/claims/{claimNo}/photo")]
    public async Task<IActionResult> Photo(string claimNo, CancellationToken ct)
    {
        var (content, type) = await claims.PhotoAsync(claimNo, ct);
        return File(content, type);
    }

    [EndpointSummary("Liệt kê khiếu nại của hộ nuôi")]
    [HttpGet("api/operators/me/claims"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<IReadOnlyList<ClaimResponse>>> Mine([FromQuery] string? status, CancellationToken ct) => Ok(await claims.ListForOperatorAsync(status, ct));

    [EndpointSummary("Khiếu nại của hộ nuôi theo trang, tìm bằng q; dùng cho web (ứng dụng mobile đọc danh sách không phân trang)")]
    [HttpGet("api/operators/me/claims/paged"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<ClaimPage>> MinePaged([FromQuery] ClaimListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await claims.PageAsync(filter, paging, true, ct));

    [HttpPost("api/claims/{claimNo}/respond"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Người nuôi chấp nhận hoặc từ chối trong hạn phản hồi")]
    public async Task<ActionResult<ClaimResponse>> Respond(string claimNo, RespondClaimRequest req, CancellationToken ct)
        => Ok(await claims.RespondAsync(claimNo, req, ct));

    [HttpPost("api/claims/{claimNo}/customer-reply")]
    [Notifies(Notice.ClaimCustomerReplied, "claimNo")]
    [EndpointSummary("Khách đồng ý thì chốt; không đồng ý thì chuyển Admin")]
    public async Task<ActionResult<ClaimResponse>> Reply(string claimNo, CustomerReplyRequest req, CancellationToken ct)
        => Ok(await claims.CustomerReplyAsync(claimNo, req, ct));

    [EndpointSummary("Khiếu nại dành cho quản trị viên: phân trang, tìm bằng q, lọc theo nhóm việc hoặc trạng thái")]
    [HttpGet("api/admin/claims"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ClaimPage>> All([FromQuery] ClaimListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await claims.PageAsync(filter, paging, false, ct));

    [HttpPost("api/admin/claims/{claimNo}/decide"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin quyết định cuối (BR-174)")]
    public async Task<ActionResult<ClaimResponse>> Decide(string claimNo, AdminClaimDecisionRequest req, CancellationToken ct)
        => Ok(await claims.AdminDecideAsync(claimNo, req, ct));

    [HttpPost("api/preorders/{orderNo}/rating")]
    [EndpointSummary("Khách đánh giá đơn đã giao, mỗi đơn một lần (BR-176)")]
    public async Task<ActionResult<OrderRatingResponse>> Rate(string orderNo, RateOrderRequest req, CancellationToken ct) => Ok(await claims.RateAsync(orderNo, req, ct));
}

/// <summary>Cua còn bán được, quyền bán của Lô và đơn bán trực tiếp cũ (chỉ xem, Admin đối soát).</summary>
[ApiController]
[Authorize]
public sealed class DirectSalesController(DirectSaleService sales) : ControllerBase
{
    [HttpGet("api/batches/{code}/sellable-crabs")]
    [EndpointSummary("Cua đã duyệt hạng còn trong tồn, chưa phân bổ")]
    public async Task<ActionResult<IReadOnlyList<SellableCrab>>> Sellable(string code, CancellationToken ct) => Ok(await sales.SellableAsync(code, ct));

    [HttpGet("api/batches/{code}/selling-permissions")]
    [EndpointSummary("Quyền mở bán hiện tại của Lô (bao tiêu / sỉ)")]
    public async Task<ActionResult<SellingPermissionSummary>> SellingPermissions(string code, CancellationToken ct)
        => Ok(await sales.SellingPermissionsAsync(code, ct));

    [EndpointSummary("Xem các đơn bán trực tiếp của lô")]
    [HttpGet("api/batches/{code}/direct-sales")]
    public async Task<ActionResult<IReadOnlyList<DirectSaleResponse>>> List(string code, CancellationToken ct) => Ok(await sales.ListAsync(code, ct));

    [EndpointSummary("Xem chi tiết đơn bán trực tiếp")]
    [HttpGet("api/direct-sales/{orderNo}")]
    public async Task<ActionResult<DirectSaleResponse>> Get(string orderNo, CancellationToken ct) => Ok(await sales.GetAsync(orderNo, ct));

    [HttpPost("api/admin/direct-sales/{orderNo}/cancel"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin đóng đơn bán trực tiếp cũ còn chưa thu tiền")]
    public async Task<ActionResult<DirectSaleResponse>> AdminCancel(string orderNo, CancelDirectSaleRequest req, CancellationToken ct)
        => Ok(await sales.CancelAsync(orderNo, req, ct));

    [HttpPost("api/admin/direct-sales/{orderNo}/reconcile"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin đối soát hoá đơn bán ngoài bị lệch tiền hoặc chờ kiểm chứng")]
    public async Task<ActionResult<DirectSaleResponse>> AdminReconcile(string orderNo, AdminReconcileDirectSaleRequest req, CancellationToken ct)
        => Ok(await sales.AdminReconcileAsync(orderNo, req, ct));
}

/// <summary>Trang truy xuất của mã QR đơn, công khai (BR-162, BR-163).</summary>
[ApiController]
public sealed class OrderTraceController(OrderTraceService trace) : ControllerBase
{
    [HttpGet("api/trace/orders/{traceCode}"), AllowAnonymous]
    [EndpointSummary("Quét QR đơn: Lô, trại, vùng xuất xứ, ngày thu của lô nguồn, quy cách đã duyệt; không có thông tin cá nhân")]
    public async Task<ActionResult<OrderTraceResponse>> Trace(string traceCode, CancellationToken ct) => Ok(await trace.TraceAsync(traceCode, ct));
}
