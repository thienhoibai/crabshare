using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>WF-04 công nợ nhà cung cấp mua chịu (phương án A): xem nợ, báo trả kèm chứng từ, điều chỉnh, Admin duyệt độc lập.</summary>
[ApiController]
[Authorize]
public sealed class SupplierPayablesController(SupplierPayableService payables) : ControllerBase
{
    [HttpGet("api/batches/{code}/supplier-payables")]
    [EndpointSummary("Tổng hợp và danh sách công nợ nhà cung cấp của một Lô (theo vựa và từng phiếu nhận)")]
    public async Task<ActionResult<BatchSupplierPayablesResponse>> ListByBatch(string code, [FromQuery] SupplierPayablesQuery? query, CancellationToken ct)
        => Ok(await payables.ListByBatchAsync(code, query, ct));

    [HttpGet("api/supplier-payables/{id:long:min(1)}")]
    [EndpointSummary("Chi tiết một khoản công nợ theo phiếu nhận (QC, giá, chứng từ, lịch sử báo trả và điều chỉnh)")]
    public async Task<ActionResult<SupplierPayableDetailResponse>> Get(long id, CancellationToken ct)
        => Ok(await payables.GetAsync(id, ct));

    [HttpPost("api/supplier-payables/{id:long:min(1)}/documents")]
    [Consumes("multipart/form-data")]
    [EndpointSummary("Tải lên biên nhận bàn giao, xác nhận vựa hoặc báo giá gắn với khoản công nợ")]
    public async Task<ActionResult<SupplierDocumentResponse>> UploadDocument(long id, [FromForm] UploadSupplierDocumentRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await payables.UploadDocumentAsync(id, req, ct));

    [HttpPost("api/supplier-payables/{id:long:min(1)}/payments")]
    [Notifies(Notice.SupplierPaymentReported, "id")]
    [Consumes("multipart/form-data")]
    [EndpointSummary("Chủ trại báo đã thanh toán ngoài hệ thống cho nhà cung cấp (kèm chứng từ, Idempotency-Key)")]
    public async Task<ActionResult<SupplierPaymentResponse>> ReportPayment(long id, [FromForm] ReportSupplierPaymentRequest req, CancellationToken ct)
    {
        var key = Request.Headers["Idempotency-Key"].FirstOrDefault();
        var (payment, replay) = await payables.ReportPaymentAsync(id, req, key, ct);
        return replay ? Ok(payment) : StatusCode(StatusCodes.Status201Created, payment);
    }

    [HttpGet("api/admin/supplier-payments")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Hàng chờ Admin kiểm tra chứng từ báo đã trả nhà cung cấp, theo trang; q tìm theo tên vựa, tên Lô, tên trại, số tiền, mã báo trả, mã giao dịch")]
    public async Task<ActionResult<AdminSupplierPaymentPage>> AdminPayments([FromQuery] ReviewQueueQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await payables.ListAdminPaymentsAsync(filter, paging, ct));

    [HttpPost("api/admin/supplier-payments/{id:long:min(1)}/review")]
    [Notifies(Notice.SupplierPaymentReviewed, "id")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin độc lập xác minh (Verify) hoặc từ chối (Reject) chứng từ trả nhà cung cấp")]
    public async Task<ActionResult<SupplierPaymentResponse>> ReviewPayment(long id, ReviewSupplierPaymentRequest req, CancellationToken ct)
        => Ok(await payables.ReviewPaymentAsync(id, req, ct));

    [HttpPost("api/supplier-payables/{id:long:min(1)}/adjustments")]
    [Notifies(Notice.SupplierPayableRequested, "id")]
    [Consumes("multipart/form-data")]
    [EndpointSummary("Gửi đề nghị gia hạn, giảm trừ, đảo ghi nhận hoặc đánh dấu tranh chấp công nợ")]
    public async Task<ActionResult<PayableAdjustmentResponse>> CreateAdjustment(long id, [FromForm] CreatePayableAdjustmentRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await payables.CreateAdjustmentAsync(id, req, ct));

    [HttpGet("api/admin/supplier-adjustments")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Hàng chờ Admin duyệt đề nghị gia hạn hoặc điều chỉnh công nợ nhà cung cấp, theo trang; q tìm theo tên vựa, tên Lô, tên trại, số tiền, mã đề nghị, mã công nợ")]
    public async Task<ActionResult<AdminPayableAdjustmentPage>> AdminAdjustments([FromQuery] ReviewQueueQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await payables.ListAdminAdjustmentsAsync(filter, paging, ct));

    [HttpPost("api/admin/supplier-adjustments/{id:long:min(1)}/review")]
    [Notifies(Notice.SupplierAdjustmentReviewed, "id")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin độc lập duyệt hoặc từ chối đề nghị gia hạn / điều chỉnh công nợ")]
    public async Task<ActionResult<PayableAdjustmentResponse>> ReviewAdjustment(long id, ReviewPayableAdjustmentRequest req, CancellationToken ct)
        => Ok(await payables.ReviewAdjustmentAsync(id, req, ct));

    [HttpGet("api/supplier-documents/{id:long:min(1)}/file")]
    [EndpointSummary("Tải tệp chứng từ công nợ theo quyền sở hữu Lô (chỉ chủ trại liên quan và Admin)")]
    public async Task<IActionResult> DownloadDocument(long id, CancellationToken ct)
    {
        var (stream, contentType) = await payables.OpenDocumentFileAsync(id, ct);
        return File(stream, contentType);
    }

    [HttpPost("api/batches/{code}/supplier-payment-reports")]
    [Notifies(Notice.SupplierPaymentReported, "code")]
    [Consumes("multipart/form-data")]
    [EndpointSummary("Chủ hộ báo đã trả vựa một lần cho toàn nhóm công nợ V2 (một tệp chứng từ, tự động phân bổ theo GR)")]
    public async Task<ActionResult<SupplierPaymentReportResponse>> ReportGroupPayment(string code, [FromForm] ReportGroupSupplierPaymentRequest req, CancellationToken ct)
    {
        var key = Request.Headers["Idempotency-Key"].FirstOrDefault();
        var (report, replay) = await payables.ReportGroupPaymentAsync(code, req, key, ct);
        return replay ? Ok(report) : StatusCode(StatusCodes.Status201Created, report);
    }

    [HttpPost("api/admin/supplier-payment-reports/{id:long:min(1)}/review")]
    [Notifies(Notice.SupplierReportReviewed, "id")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin độc lập duyệt hoặc từ chối toàn bộ một báo trả tổng (một lần cho nhiều GR)")]
    public async Task<ActionResult<SupplierPaymentReportResponse>> ReviewPaymentReport(long id, ReviewSupplierPaymentRequest req, CancellationToken ct)
        => Ok(await payables.ReviewPaymentReportAsync(id, req, ct));

    [HttpPost("api/batches/{code}/supplier-payable-requests")]
    [Notifies(Notice.SupplierPayableRequested, "code")]
    [Consumes("multipart/form-data")]
    [EndpointSummary("Chủ hộ gửi yêu cầu xin gia hạn nhóm hoặc báo cáo vấn đề công nợ V2")]
    public async Task<ActionResult<PayableAdjustmentResponse>> CreateGroupRequest(string code, [FromForm] GroupPayableRequestDto req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await payables.CreateGroupRequestAsync(code, req, ct));

    [HttpPost("api/admin/procurement-orders/{poNo}/short-close")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin chốt kết thúc nhận thiếu có căn cứ và bắt đầu kỳ hạn chung (không sửa số cấp vốn)")]
    public async Task<IActionResult> ShortClosePo(string poNo, AdminShortClosePoRequest req, CancellationToken ct)
        => Ok(await payables.AdminShortClosePoAsync(poNo, req, ct));
}
