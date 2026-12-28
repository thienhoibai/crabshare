using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Quality;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>WF-05 nguồn hàng và kiểm đầu vào (BR-098…101).</summary>
[ApiController]
[Authorize]
public sealed class SourcingController(SourcingService sourcing) : ControllerBase
{
    [HttpPost("api/admin/procurement-cases/{poNo}/reconcile"), Authorize(Policy = Policies.Admin)]
    public Task<int> ReconcileCase(string poNo, ProcurementDecision req,
        [FromServices] Features.Payments.RefundService refunds, [FromServices] Features.Delivery.AllocationService allocations, CancellationToken ct) =>
        sourcing.CloseProcurementAsync(poNo, req, refunds, allocations, ct, Request.Headers["Idempotency-Key"].FirstOrDefault());

    [HttpGet("api/admin/procurement-cases/{poNo}/reconciliation-preview"), Authorize(Policy = Policies.Admin)]
    public Task<ProcurementReconciliationPreview> ReconciliationPreview(string poNo, CancellationToken ct) =>
        sourcing.ReconciliationPreviewAsync(poNo, ct);

    [HttpGet("api/admin/procurement-cases"), Authorize(Policy = Policies.Admin)]
    public Task<IReadOnlyList<ProcurementCaseSummaryDto>> ProcurementCases(
        string? batchCode, string? status = null, bool overdueOnly = false, long? ownerId = null, CancellationToken ct = default) =>
        sourcing.ProcurementCasesAsync(batchCode, status, overdueOnly, ownerId, ct);

    [HttpGet("api/admin/procurement-cases/{poNo}"), Authorize(Policy = Policies.Admin)]
    public Task<ProcurementCaseDetailDto> ProcurementCaseDetail(string poNo, CancellationToken ct) =>
        sourcing.ProcurementCaseDetailAsync(poNo, ct);

    [HttpPost("api/procurement-orders/{poNo}/replacement-proof"), Authorize(Policy = Policies.Operator)]
    public Task<long> ReplacementProof(string poNo, [FromForm] long supplierId, IFormFile file, CancellationToken ct) =>
        sourcing.UploadReplacementAgreementAsync(poNo, supplierId, file, ct);

    [HttpPost("api/procurement-orders/{poNo}/cases"), Authorize(Policy = Policies.Operator)]
    public Task<int> RequestCase(string poNo, ProcurementCaseRequest req, CancellationToken ct) =>
        sourcing.RequestProcurementCaseAsync(poNo, req, ct, Request.Headers["Idempotency-Key"].FirstOrDefault());

    [HttpPost("api/procurement-orders/{poNo}/cases/supplement"), Authorize(Policy = Policies.Operator)]
    public Task<int> SupplementCase(string poNo, ProcurementSupplementRequest req, CancellationToken ct) =>
        sourcing.SupplementProcurementCaseAsync(poNo, req, ct, Request.Headers["Idempotency-Key"].FirstOrDefault());

    [HttpPost("api/admin/procurement-cases/{poNo}/decisions"), Authorize(Policy = Policies.Admin)]
    public Task<int> DecideCase(string poNo, ProcurementDecision req, CancellationToken ct) =>
        sourcing.DecideProcurementAsync(poNo, req, ct, Request.Headers["Idempotency-Key"].FirstOrDefault());

    [HttpGet("api/operators/me/restrictions"), Authorize(Policy = Policies.Operator)]
    public Task<IReadOnlyList<OperatorRestrictionItem>> MyRestrictions(CancellationToken ct) =>
        sourcing.MyRestrictionsAsync(ct);

    [HttpGet("api/admin/operator-restrictions"), Authorize(Policy = Policies.Admin)]
    public Task<IReadOnlyList<OperatorRestrictionItem>> AdminRestrictions(long? operatorId = null, CancellationToken ct = default) =>
        sourcing.AdminRestrictionsAsync(operatorId, ct);

    [HttpPost("api/admin/operator-restrictions/{id:long}/review"), Authorize(Policy = Policies.Admin)]
    public Task<OperatorRestrictionItem> ReviewRestriction(long id, OperatorRestrictionReviewRequest req, CancellationToken ct) =>
        sourcing.ReviewOperatorRestrictionAsync(id, req, ct);

    [HttpGet("api/batches/{code}/sourcing-preview")]
    [EndpointSummary("WF-04 V2 — Xem thẻ tóm tắt điều khoản nguồn đã chốt để xác nhận mua")]
    public async Task<ActionResult<SourcingConfirmPreviewResponse>> SourcingPreview(string code, CancellationToken ct)
        => Ok(await sourcing.GetSourcingPreviewAsync(code, ct));

    [HttpPost("api/batches/{code}/procurement-orders/confirm")]
    [EndpointSummary("WF-04 V2 — Xác nhận tạo đơn mua duy nhất từ điều khoản đã khoá khi tạo Lô")]
    public async Task<ActionResult<ProcurementOrderResponse>> ConfirmOrder(
        string code,
        ConfirmProcurementOrderRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sourcing.ConfirmOrderAsync(code, req, idempotencyKey, ct));

    [HttpPost("api/batches/{code}/procurement-orders")]
    [EndpointSummary("Đơn mua nguồn: lô P chỉ mua sau khi Lô mở, trong số con được cấp vốn (BR-098)")]
    public async Task<ActionResult<ProcurementOrderResponse>> CreateOrder(string code, ProcurementOrderRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sourcing.CreateOrderAsync(code, req, ct));

    [EndpointSummary("Liệt kê đơn mua nguồn của lô")]
    [HttpGet("api/batches/{code}/procurement-orders")]
    public async Task<ActionResult<IReadOnlyList<ProcurementOrderResponse>>> Orders(string code, CancellationToken ct) => Ok(await sourcing.OrdersAsync(code, ct));

    [HttpPost("api/procurement-orders/{poNo}/close")]
    [EndpointSummary("Huỷ đơn mua chưa nhận con nào hoặc chốt thiếu đơn đã nhận một phần để trả lại hạn mức đặt mua")]
    public async Task<ActionResult<ProcurementOrderResponse>> CloseOrder(string poNo, ReceiptCancelRequest? req, CancellationToken ct)
        => Ok(await sourcing.CloseOrderAsync(poNo, req, ct));

    [HttpPost("api/procurement-orders/{poNo}/receipts")]
    [EndpointSummary("Nhận một lô nguồn bằng phiếu nhận hàng; V2 dùng QC đã giữ lịch trước khi giao (BR-017, BR-099)")]
    public async Task<ActionResult<GoodsReceiptResponse>> CreateReceipt(
        string poNo,
        GoodsReceiptRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sourcing.CreateReceiptAsync(poNo, req, idempotencyKey, ct));

    [HttpGet("api/procurement-orders/{poNo}/schedule-slots")]
    [EndpointSummary("WF-04 V2 — Khung giờ kiểm đầu vào còn QC khả dụng theo ngày")]
    public async Task<ActionResult<ScheduleSlotsResponse>> ScheduleSlots(string poNo, [FromQuery] DateOnly? date, CancellationToken ct)
        => Ok(await sourcing.GetPoScheduleSlotsAsync(poNo, date, ct));

    [HttpPost("api/procurement-orders/{poNo}/schedule"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("WF-04 V2 — Đặt hoặc đề nghị đổi lịch hẹn QC trực tiếp trên đơn mua (trước khi có phiếu nhận)")]
    public async Task<ActionResult<ProcurementOrderResponse>> ScheduleOrder(
        string poNo,
        ScheduleProcurementOrderRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
        => Ok(await sourcing.SchedulePoAsync(poNo, req, idempotencyKey, ct));

    [HttpPost("api/procurement-orders/{poNo}/schedule/retry-assign"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("WF-04 V2 — Thử phân công lại QC ngẫu nhiên khi đơn đang chờ QC cho khung giờ đã chọn")]
    public async Task<ActionResult<ProcurementOrderResponse>> RetryAssignScheduleQc(string poNo, CancellationToken ct)
        => Ok(await sourcing.RetryAssignPoQcAsync(poNo, ct));

    [HttpPost("api/procurement-orders/{poNo}/schedule/cancel-pending"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("WF-04 V2 — Huỷ đề nghị đổi lịch đang chờ QC xác nhận và giữ nguyên lịch đã chốt")]
    public async Task<ActionResult<ProcurementOrderResponse>> CancelPendingReschedule(string poNo, CancellationToken ct)
        => Ok(await sourcing.CancelPendingRescheduleAsync(poNo, ct));

    [HttpPost("api/procurement-orders/{poNo}/schedule-incident"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("WF-04 V2 — Trại báo sự cố QC không tới, hàng đã đến hoặc vựa không giao")]
    public async Task<ActionResult<ProcurementOrderResponse>> ReportScheduleIncident(string poNo, ReportScheduleIncidentRequest req, CancellationToken ct)
        => Ok(await sourcing.ReportPoScheduleIncidentAsync(poNo, req, ct));

    [HttpPost("api/admin/procurement-orders/{poNo}/reassign-qc"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("WF-04 V2 — Admin bố trí hoặc phân công lại QC trên lịch đơn mua")]
    public async Task<ActionResult<ProcurementOrderResponse>> ReassignPoQc(string poNo, AdminReassignPoQcRequest req, CancellationToken ct)
        => Ok(await sourcing.AdminReassignPoQcAsync(poNo, req, ct));

    [HttpPost("api/admin/procurement-orders/{poNo}/reschedule-initial-delivery"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("WF-04 V2 — Admin đặt lại ngày giao đầu tiên cho đơn chờ lịch đã qua hạn dự kiến")]
    public async Task<ActionResult<ProcurementOrderResponse>> RescheduleInitialDelivery(
        string poNo, AdminRescheduleInitialDeliveryRequest req, CancellationToken ct)
        => Ok(await sourcing.AdminRescheduleInitialDeliveryAsync(poNo, req, ct));

    [EndpointSummary("Liệt kê phiếu nhận hàng của lô")]
    [HttpGet("api/batches/{code}/goods-receipts")]
    public async Task<ActionResult<IReadOnlyList<GoodsReceiptResponse>>> Receipts(string code, CancellationToken ct) => Ok(await sourcing.ReceiptsAsync(code, ct));

    [EndpointSummary("Xem chi tiết phiếu nhận hàng")]
    [HttpGet("api/goods-receipts/{receiptNo}")]
    public async Task<ActionResult<GoodsReceiptResponse>> Receipt(string receiptNo, CancellationToken ct) => Ok(await sourcing.ReceiptAsync(receiptNo, ct));

    [EndpointSummary("Liệt kê từng con cua đã kiểm đầu vào của phiếu nhận hàng")]
    [HttpGet("api/goods-receipts/{receiptNo}/inspections")]
    public async Task<ActionResult<IReadOnlyList<InspectionResponse>>> Inspections(string receiptNo, CancellationToken ct)
        => Ok(await sourcing.InspectionsAsync(receiptNo, ct));

    [HttpGet("api/goods-receipts/{receiptNo}/final-weight"), Authorize(Policy = Policies.Qc)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> FinalWeight(string receiptNo, CancellationToken ct)
    {
        try { return Ok(new { reading = await sourcing.CaptureWeightAsync(receiptNo, ct) }); }
        catch (CrabShare.Api.Common.Errors.AppException ex) when (ex.Code is "sourcing.weight_unstable" or "sourcing.weight_previous_crab")
        {
            return Ok(new { reading = (IncomingWeightResponse?)null });
        }
    }

    [HttpPost("api/goods-receipts/{receiptNo}/capture-weight"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("Lấy số cân ổn định của con cua đang kiểm đầu vào")]
    public async Task<ActionResult<IncomingWeightResponse>> CaptureWeight(string receiptNo, CancellationToken ct)
        => Ok(await sourcing.CaptureWeightAsync(receiptNo, ct));

    [HttpPost("api/goods-receipts/{receiptNo}/scale-evidence"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("WF-04 V2 — QC tải ảnh chụp cân ngoài khi trạm GradeAI gặp sự cố")]
    public async Task<ActionResult<ScaleEvidenceUploadResponse>> UploadScaleEvidence(
        string receiptNo,
        IFormFile file,
        CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sourcing.UploadScaleEvidenceAsync(receiptNo, file, ct));

    [HttpPost("api/goods-receipts/{receiptNo}/inspections"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("Nhân viên kiểm phẩm kiểm từng con; con đạt được gắn mã cua nội bộ (BR-100, BR-101)")]
    public async Task<ActionResult<InspectionResponse>> Inspect(string receiptNo, IncomingInspectionRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sourcing.InspectAsync(receiptNo, req, ct));

    [EndpointSummary("Hoàn tất kiểm phẩm đầu vào cho phiếu nhận hàng")]
    [HttpPost("api/goods-receipts/{receiptNo}/complete"), Authorize(Policy = Policies.Qc)]
    public async Task<ActionResult<GoodsReceiptResponse>> Complete(string receiptNo, CompleteReceiptRequest? req = null, CancellationToken ct = default)
        => Ok(await sourcing.CompleteReceiptAsync(receiptNo, req, ct));

    [EndpointSummary("Huỷ phiếu nhận hàng khi chưa kiểm con nào để trả lại hạn mức đơn mua và Lô")]
    [HttpPost("api/goods-receipts/{receiptNo}/cancel")]
    public async Task<ActionResult<GoodsReceiptResponse>> Cancel(string receiptNo, ReceiptCancelRequest? req, CancellationToken ct)
        => Ok(await sourcing.CancelReceiptAsync(receiptNo, req, ct));

    [EndpointSummary("Admin phân công lại ngẫu nhiên QC khác cho phiếu nhận hàng đang mở (BR-017)")]
    [HttpPost("api/admin/goods-receipts/{receiptNo}/reassign-qc"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<GoodsReceiptResponse>> ReassignQc(string receiptNo, AdminReceiptActionRequest req, CancellationToken ct)
        => Ok(await sourcing.ReassignReceiptQcAsync(receiptNo, req, ct));

    [EndpointSummary("Admin đóng hoặc huỷ phiếu nhận hàng bị treo do sự cố (chốt số đã kiểm hoặc huỷ phiếu rỗng)")]
    [HttpPost("api/admin/goods-receipts/{receiptNo}/admin-close"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<GoodsReceiptResponse>> AdminClose(string receiptNo, AdminReceiptActionRequest req, CancellationToken ct)
        => Ok(await sourcing.AdminCloseReceiptAsync(receiptNo, req, ct));

    [EndpointSummary("WF-04 V2 — Admin xử lý sự cố quá hạn giao bù của đơn mua nguồn")]
    [HttpPost("api/admin/procurement-orders/{poNo}/shortage-resolution"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ProcurementOrderResponse>> ResolveShortageIncident(
        string poNo,
        ResolveShortageIncidentRequest req,
        CancellationToken ct)
        => Ok(await sourcing.ResolveShortageIncidentAsync(poNo, req, ct));

    [EndpointSummary("WF-04 V2 — Admin mở lại có kiểm soát đơn mua nguồn đang InfeasibleEscalated")]
    [HttpPost("api/admin/procurement-orders/{poNo}/reopen-shortage"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ProcurementOrderResponse>> ReopenShortageIncident(
        string poNo,
        AdminReopenShortageRequest req,
        CancellationToken ct)
        => Ok(await sourcing.AdminReopenShortageIncidentAsync(poNo, req, ct));

    [EndpointSummary("Hạn mức và điều kiện mở kiểm đầu vào từ xa của Lô")]
    [HttpGet("api/batches/{code}/remote-intake-quota")]
    public async Task<ActionResult<RemoteIntakeQuotaResponse>> RemoteQuota(string code, CancellationToken ct)
        => Ok(await sourcing.GetRemoteIntakeQuotaAsync(code, ct));

    [EndpointSummary("Hàng đợi phiếu kiểm đầu vào từ xa chờ duyệt")]
    [HttpGet("api/goods-receipts/remote-pending")]
    public async Task<ActionResult<IReadOnlyList<GoodsReceiptResponse>>> RemotePending(CancellationToken ct)
        => Ok(await sourcing.PendingRemoteReceiptsAsync(ct));

    [HttpGet("api/goods-receipts/{receiptNo}/operator-final-weight"), Authorize(Policy = Policies.Operator)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> OperatorFinalWeight(string receiptNo, CancellationToken ct)
    {
        try { return Ok(new { reading = await sourcing.CaptureOperatorWeightAsync(receiptNo, ct) }); }
        catch (CrabShare.Api.Common.Errors.AppException ex) when (ex.Code is "sourcing.weight_unstable" or "sourcing.weight_previous_crab")
        {
            return Ok(new { reading = (IncomingWeightResponse?)null });
        }
    }

    [HttpPost("api/goods-receipts/{receiptNo}/operator-capture-weight"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Người nuôi lấy số cân GradeAI ổn định cho phiếu kiểm từ xa")]
    public async Task<ActionResult<IncomingWeightResponse>> OperatorCaptureWeight(string receiptNo, CancellationToken ct)
        => Ok(await sourcing.CaptureOperatorWeightAsync(receiptNo, ct));

    [HttpPost("api/goods-receipts/{receiptNo}/remote-intake"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Người nuôi ghi nhận từng con cua kiểm đầu vào từ xa (kèm ảnh cân/app và xếp hộp tạm PendingVerification)")]
    public async Task<ActionResult<InspectionResponse>> RecordRemoteIntake(string receiptNo, RemoteIntakeCrabRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sourcing.RecordRemoteIntakeAsync(receiptNo, req, ct));

    [HttpPost("api/goods-receipts/{receiptNo}/submit-remote"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Người nuôi gửi phiếu kiểm đầu vào từ xa cho nhân viên kiểm phẩm duyệt theo SLA")]
    public async Task<ActionResult<GoodsReceiptResponse>> SubmitRemote(
        string receiptNo, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] SubmitRemoteReceiptRequest? req = null, CancellationToken ct = default)
        => Ok(await sourcing.SubmitRemoteReceiptAsync(receiptNo, req, ct));

    [HttpPost("api/goods-receipts/{receiptNo}/remote-review")]
    [EndpointSummary("Nhân viên kiểm phẩm được giao duyệt, yêu cầu chụp lại, yêu cầu kiểm thực địa, rút yêu cầu hoặc từ chối phiếu kiểm từ xa")]
    public async Task<ActionResult<GoodsReceiptResponse>> ReviewRemote(string receiptNo, RemoteReceiptReviewRequest req, CancellationToken ct)
        => Ok(await sourcing.ReviewRemoteReceiptAsync(receiptNo, req, ct));

    [HttpPost("api/goods-receipts/{receiptNo}/withdraw-flag")]
    [EndpointSummary("Nhân viên kiểm phẩm được giao rút yêu cầu chụp lại / kiểm thực địa kèm lý do khi bấm nhầm")]
    public async Task<ActionResult<GoodsReceiptResponse>> WithdrawFlag(string receiptNo, AdminReceiptActionRequest req, CancellationToken ct)
        => Ok(await sourcing.ReviewRemoteReceiptAsync(receiptNo, new RemoteReceiptReviewRequest { Decision = "WithdrawFlag", Note = req.Reason }, ct));

    [HttpGet("api/goods-receipts/{receiptNo}/evidence/{evidenceId:long:min(1)}/image")]
    [EndpointSummary("Tải ảnh kiểm đầu vào từ xa của một phiếu nhận hàng")]
    public async Task<IActionResult> ReceiptEvidenceImage(string receiptNo, long evidenceId, CancellationToken ct)
    {
        var content = await sourcing.OpenReceiptEvidenceAsync(receiptNo, evidenceId, ct);
        return File(content.Stream, content.ContentType);
    }
}

/// <summary>WF-05 lưu nuôi (BR-104…111, 120–128).</summary>
[ApiController]
[Authorize]
public sealed class HoldingController(HoldingService holding) : ControllerBase
{
    [HttpPost("api/batches/{code}/box-assignments")]
    [EndpointSummary("Xếp con cua vào hộp trống kèm ảnh hộp; thả bù thay con đã chết (BR-106…108, BR-120)")]
    public async Task<ActionResult<CrabUnitResponse>> Box(string code, BoxRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await holding.BoxAsync(code, req, ct));

    [EndpointSummary("Liệt kê hộp nuôi phục vụ tiếp nhận cua")]
    [HttpGet("api/batches/{code}/boxes")]
    public async Task<ActionResult<IReadOnlyList<BoxStateResponse>>> Boxes(string code, CancellationToken ct) => Ok(await holding.BoxesAsync(code, ct));

    [EndpointSummary("Xem tình trạng lưu giữ cua của lô")]
    [HttpGet("api/batches/{code}/holding")]
    public async Task<ActionResult<HoldingResponse>> Holding(string code, CancellationToken ct) => Ok(await holding.HoldingAsync(code, ct));

    [EndpointSummary("Liệt kê cua trong lô")]
    [HttpGet("api/batches/{code}/crab-units")]
    public async Task<ActionResult<IReadOnlyList<CrabUnitResponse>>> Crabs(string code, [FromQuery] string? status, CancellationToken ct)
        => Ok(await holding.CrabsAsync(code, status, ct));

    [HttpGet("api/crab-units/{crabCode}")]
    [EndpointSummary("Chi tiết một con cua: lô nguồn, các hộp đã ở, sự kiện tồn (BR-102, BR-142)")]
    public async Task<ActionResult<CrabUnitResponse>> Crab(string crabCode, CancellationToken ct) => Ok(await holding.CrabAsync(crabCode, ct));

    [EndpointSummary("Chuyển cua sang vị trí lưu giữ khác")]
    [HttpPost("api/crab-units/{crabCode}/move")]
    public async Task<ActionResult<CrabUnitResponse>> Move(string crabCode, MoveRequest req, CancellationToken ct) => Ok(await holding.MoveAsync(crabCode, req, ct));

    [HttpPost("api/crab-units/{crabCode}/events")]
    [EndpointSummary("Ghi sự kiện của một con: chết (kèm ảnh), lột xác, ăn khác thường, kiểm tra")]
    public async Task<ActionResult<CrabUnitResponse>> Record(string crabCode, CrabEventRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await holding.RecordAsync(crabCode, req, ct));

    [HttpPost("api/crab-units/{crabCode}/stocking-photo"), Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Xác nhận ảnh thả hộp cho con cua đã xếp hộp chưa có ảnh (ví dụ ảnh camera chưa nhận diện được AI)")]
    public async Task<ActionResult<CrabUnitResponse>> ConfirmStockingPhoto(string crabCode, ConfirmStockingPhotoRequest req, CancellationToken ct)
        => Ok(await holding.ConfirmStockingPhotoAsync(crabCode, req, ct));
}

[ApiController]
[Authorize(Policy = Policies.Qc)]
public sealed class QcTasksController(QcAssignmentService qc, SourcingService sourcing, ICurrentUser me) : ControllerBase
{
    [HttpGet("api/qc/tasks")]
    [EndpointSummary("Việc được phân ngẫu nhiên cho Nhân viên kiểm phẩm (BR-017)")]
    public async Task<ActionResult<IReadOnlyList<QcTaskResponse>>> Tasks(CancellationToken ct) => Ok(await qc.MyTasksAsync(me.UserId, ct));

    [HttpPost("api/qc/assignments/{assignmentId:long}/respond")]
    [EndpointSummary("WF-04 V2 — QC nhận lịch hoặc từ chối lịch kiểm đầu vào trước ngày giao")]
    public async Task<ActionResult<QcScheduleRespondResponse>> RespondSchedule(
        long assignmentId,
        RespondQcScheduleRequest req,
        CancellationToken ct)
        => Ok(await sourcing.RespondQcScheduleAsync(assignmentId, req, ct));

    [HttpPost("api/qc/assignments/{assignmentId:long}/check-in")]
    [EndpointSummary("WF-04 V2 — QC xác nhận đã có mặt tại trại để bắt đầu kiểm đầu vào")]
    public async Task<ActionResult<QcScheduleCheckInResponse>> CheckInSchedule(long assignmentId, CancellationToken ct)
        => Ok(await sourcing.CheckInPoScheduleAsync(assignmentId, ct));
}
