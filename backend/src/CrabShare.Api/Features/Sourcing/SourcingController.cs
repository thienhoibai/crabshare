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
    [EndpointSummary("Nhận một lô nguồn bằng phiếu nhận hàng; hệ thống phân ngẫu nhiên Nhân viên kiểm phẩm (BR-017, BR-099)")]
    public async Task<ActionResult<GoodsReceiptResponse>> CreateReceipt(string poNo, GoodsReceiptRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sourcing.CreateReceiptAsync(poNo, req, ct));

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
    [EndpointSummary("Người nuôi gửi phiếu kiểm đầu vào từ xa lên QC / Kiểm định viên duyệt theo SLA")]
    public async Task<ActionResult<GoodsReceiptResponse>> SubmitRemote(string receiptNo, CancellationToken ct)
        => Ok(await sourcing.SubmitRemoteReceiptAsync(receiptNo, ct));

    [HttpPost("api/goods-receipts/{receiptNo}/remote-review")]
    [EndpointSummary("QC hoặc Kiểm định viên duyệt, yêu cầu chụp lại, yêu cầu kiểm thực địa hoặc từ chối phiếu kiểm từ xa")]
    public async Task<ActionResult<GoodsReceiptResponse>> ReviewRemote(string receiptNo, RemoteReceiptReviewRequest req, CancellationToken ct)
        => Ok(await sourcing.ReviewRemoteReceiptAsync(receiptNo, req, ct));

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
}

[ApiController]
[Authorize(Policy = Policies.Qc)]
public sealed class QcTasksController(QcAssignmentService qc, ICurrentUser me) : ControllerBase
{
    [HttpGet("api/qc/tasks")]
    [EndpointSummary("Việc được phân ngẫu nhiên cho Nhân viên kiểm phẩm (BR-017)")]
    public async Task<ActionResult<IReadOnlyList<QcTaskResponse>>> Tasks(CancellationToken ct) => Ok(await qc.MyTasksAsync(me.UserId, ct));
}
