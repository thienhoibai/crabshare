using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Delivery;

// ---------- Đợt giao, chuyến giao, nghiệm thu (BR-160, BR-162, BR-164 – BR-168, BR-234) ----------

public sealed record TrancheLineStatus(long LineId, string SpecCode, int OrderedCrabs, int AllocatedCrabs, int SubstitutedCrabs, decimal PricePerKg);

public sealed record TrancheStatusResponse(long TrancheId, string OrderNo, string OrderStatus, int Seq, DateOnly DueDate, string Status,
    string RecipientName, string RecipientPhone, string DeliveryAddress, IReadOnlyList<TrancheLineStatus> Lines, string? ShipmentNo, string? ShipmentStatus,
    DateTimeOffset PlacedAt, decimal? DeliveryDistanceKm, decimal? CurrentDeliveryRadiusKm, bool OutsideRadius, string? DeliveryTerms,
    long? DeliveryFee, long? OrderDeliveryFeeTotal, long OrderEstimatedValue, long? OrderDepositAmount, DateTimeOffset? PromisedAt = null, DateTimeOffset? ProposedAt = null, string? ScheduleReason = null, Guid? ScheduleVersion = null, string? BackupRecipientPhone = null, CrabShare.Api.Features.Sales.DeliveryBasis? DeliveryBasis = null,
    // Khung giờ nhận của đơn khách sỉ; đơn khác để null.
    int? ReceiveOpenHour = null, int? ReceiveCloseHour = null, int? ReceiveMinuteStep = null, DateTimeOffset? ShipmentArrivedAt = null,
    /// <summary>Trước mốc này trại chưa được xuất hàng (giờ hẹn trừ số giờ tối đa cho phép).</summary>
    DateTimeOffset? EarliestDispatchAt = null);

public sealed class CreateShipmentRequest
{
    [Required] public DateTimeOffset? ScheduledAt { get; set; }
    [StringLength(300)] public string? TransportCondition { get; set; }
    /// <summary>Thiếu cua đúng quy cách thì cho phép thay cua cùng size, hạng cao hơn, giá theo dòng đơn (BR-160).</summary>
    public bool AllowSubstitution { get; set; } = true;
}

public sealed class DispatchLineRequest
{
    [Range(1, long.MaxValue)] public long LineId { get; set; }
    [Range(0, 100000)] public int DispatchedCrabs { get; set; }
    [Range(typeof(decimal), "0", "100000")] public decimal DispatchedKg { get; set; }
}

public sealed class DispatchRequest
{
    [Required, MinLength(1)] public List<DispatchLineRequest> Lines { get; set; } = [];
    [StringLength(300)] public string? TransportCondition { get; set; }
}

public sealed class ReceiptLineRequest
{
    [Range(typeof(decimal), "0", "100000")] public decimal? GrossKg { get; set; }
    [Range(typeof(decimal), "0", "100000")] public decimal? TareKg { get; set; }
    [Range(1, long.MaxValue)] public long LineId { get; set; }
    [Range(0, 100000)] public int ReceivedCrabs { get; set; }
    [Range(typeof(decimal), "0", "100000")] public decimal ReceivedKg { get; set; }
    [Range(0, 100000)] public int AcceptedCrabs { get; set; }
    [Range(typeof(decimal), "0", "100000")] public decimal AcceptedKg { get; set; }
}

/// <summary>Cân lần hai khi nhận theo từng dòng giao (BR-165); mã các con khách từ chối nếu có.</summary>
public sealed class ReceiptRequest
{
    [Required, MinLength(1)] public List<ReceiptLineRequest> Lines { get; set; } = [];
    public List<string>? RejectedCrabCodes { get; set; }
    public List<string>? MissingCrabCodes { get; set; }
    [StringLength(300)] public string? DiscrepancyReason { get; set; }
}

public sealed class RefuseDeliveryRequest
{
    [Required, StringLength(300, MinimumLength = 3)] public string Reason { get; set; } = "";
}

public sealed class CancelTrancheRequest
{
    [Required, StringLength(300, MinimumLength = 3)] public string Reason { get; set; } = "";
}

public sealed record ShipmentLineResponse(long LineId, string SpecCode, decimal PricePerKg, int? DispatchedCrabs, decimal? DispatchedKg, int? ReceivedCrabs,
    decimal? ReceivedKg, int? AcceptedCrabs, decimal? AcceptedKg, int? RejectedCrabs, decimal? TransportLossKg, long? GoodsValue, decimal? CommittedKg = null, int? CommittedCrabs = null,
    /// <summary>Chỉ có khi chuyến chưa xuất: tổng cân lúc phân hạng của các con đã phân bổ và khoảng kg xuất hợp lệ.</summary>
    DispatchWeightRange? DispatchWeight = null);

public sealed record AcceptanceResponse(string Status, int AcceptedCrabs, decimal AcceptedKg, int RejectedCrabs, string? DiscrepancyReason,
    DateTimeOffset OperatorRecordedAt, DateTimeOffset? CustomerConfirmedAt, long? GoodsValue, long? DepositApplied, long? BalanceDue,
    DateTimeOffset? BalanceDueAt, DateTimeOffset? BalancePaidAt, long? DeliveryFee = null,
    /// <summary>Biên bản chờ nhà hàng xác nhận: quá mốc này hệ thống tự xác nhận theo biên bản.</summary>
    DateTimeOffset? AutoConfirmAt = null,
    /// <summary>Biên bản đã chốt do nhà hàng quá hạn xác nhận, không phải nhà hàng bấm.</summary>
    bool AutoConfirmed = false,
    /// <summary>Đơn đã mất cọc mà chuyến này còn nợ: true là còn trả được, false là Lô đã công bố quyết toán. Null khi không có nợ.</summary>
    bool? DebtPayable = null, long? DebtOffset = null);

public sealed record BalancePaymentResponse(long PaymentRequestId, string ReferenceCode, long Amount, string QrContent, DateTimeOffset ExpiresAt,
    string AccountNo, string Status);

public sealed record InvoiceResponse(string InvoiceNo, int? TrancheSeq, long Amount, string SellerName, string BuyerName, string Status, DateTimeOffset IssuedAt,
    long? DeliveryFee = null);

public sealed record ShipmentResponse(string ShipmentNo, string OrderNo, int TrancheSeq, string Status, DateTimeOffset ScheduledAt, DateTimeOffset? DispatchedAt,
    DateTimeOffset? DeliveredAt, DateTimeOffset? ReturnWindowEndsAt, string? TransportCondition, IReadOnlyList<ShipmentLineResponse> Lines,
    AcceptanceResponse? Acceptance, BalancePaymentResponse? Balance, string? TraceCode, IReadOnlyList<ShipmentReviewDto>? Reviews = null,
    IReadOnlyList<string>? UnresolvedCrabCodes = null,
    /// <summary>Ngưỡng hao hụt vận chuyển (%): cân lần hai hụt quá mức này thì phải ghi lý do và hệ thống báo Quản trị.</summary>
    decimal TransportLossAlertPct = 5m,
    /// <summary>Giờ xe của trại tới điểm hẹn; null khi còn trên đường.</summary>
    DateTimeOffset? ArrivedAt = null,
    /// <summary>Tiền cọc sẽ trừ vào chuyến này khi chốt số cân; null khi đã chốt hoặc đơn trả trước.</summary>
    long? DepositShare = null);

public sealed record OrderDeliveriesResponse(string OrderNo, string Status, long DepositAmount, long DepositApplied, string? TraceCode,
    IReadOnlyList<ShipmentResponse> Shipments, IReadOnlyList<InvoiceResponse> Invoices, DateTimeOffset? ReturnWindowEndsAt,
    bool OutsideRadius = false, string? DeliveryTerms = null, long? DeliveryFeeTotal = null,
    bool BatchHasNoStock = false, long RefundPending = 0, long RefundPaid = 0, long WrongDepositReceived = 0);

public sealed record AllocationResponse(string CrabCode, string OrderNo, string OrderType, int? TrancheSeq, string? LineSpecCode, string? CrabSpecCode,
    bool IsSubstitution, string Status, DateTimeOffset AllocatedAt, DateTimeOffset? ReleasedAt, string? ReleaseReason,
    decimal? WeightG, string? SlotCode, bool InBox = false);

// ---------- Khiếu nại, đánh giá (BR-172 – BR-176) ----------

public sealed class CreateClaimRequest
{
    [Required, StringLength(20)] public string ShipmentNo { get; set; } = "";
    [Required, StringLength(30)] public string SpecCode { get; set; } = "";
    [Required, RegularExpression("^(Return|Complaint)$")] public string ClaimType { get; set; } = "";
    [Required, RegularExpression("^(Dead|Weak|WrongSize|WrongWeight|Late|FoodSafety)$")] public string IssueType { get; set; } = "";
    [Range(1, 100000)] public int? AffectedCrabs { get; set; }
    [Range(typeof(decimal), "0.001", "100000")] public decimal? AffectedKg { get; set; }
    [Required, StringLength(1000, MinimumLength = 3)] public string Description { get; set; } = "";
    /// <summary>Ảnh bằng chứng chụp trong app; không có ảnh thì không gửi được (BR-172).</summary>
    [Required] public IFormFile? Photo { get; set; }
}

public sealed class RespondClaimRequest
{
    public bool Accept { get; set; }
    [Required, StringLength(500, MinimumLength = 3)] public string Response { get; set; } = "";
    /// <summary>Kg hoàn khi chấp nhận; bỏ trống thì lấy kg bị ảnh hưởng do khách khai.</summary>
    [Range(typeof(decimal), "0.001", "100000")] public decimal? RefundKg { get; set; }
}

public sealed class CustomerReplyRequest
{
    public bool Agree { get; set; }
}

public sealed class AdminClaimDecisionRequest
{
    public bool Accept { get; set; }
    [Required, StringLength(500, MinimumLength = 3)] public string Decision { get; set; } = "";
    [Range(typeof(decimal), "0.001", "100000")] public decimal? RefundKg { get; set; }
}

public sealed record ClaimResponse(string ClaimNo, string OrderNo, string ShipmentNo, string SpecCode, string ClaimType, string IssueType, int? AffectedCrabs,
    decimal? AffectedKg, string Description, string Status, DateTimeOffset ResponseDueAt, string? OperatorResponse, DateTimeOffset? OperatorRespondedAt,
    bool? CustomerAgreed, string? AdminDecision, DateTimeOffset? DecidedAt, decimal? RefundKg, long? RefundAmount, DateTimeOffset CreatedAt);

/// <summary>
/// Bộ lọc hàng đợi khiếu nại. Group: Waiting = Admin phải quyết định, Running = đang trong hạn phản hồi hoặc chờ khách,
/// Answered = người nuôi đã trả lời, Closed = đã chốt. Q tìm theo tên và số điện thoại người nhận, tên Lô, tên trại, mã khiếu nại, mã đơn, mã chuyến,
/// mã Lô; from/to là ngày gửi.
/// </summary>
public sealed class ClaimListQuery : DatedSearchQuery
{
    [AllowedValues(null, "Dead", "Weak", "WrongSize", "WrongWeight", "Late", "FoodSafety")]
    public string? IssueType { get; set; }

    [AllowedValues(null, "Open", "OperatorAccepted", "OperatorRejected", "Escalated", "Accepted", "Rejected")]
    public string? Status { get; set; }

    [AllowedValues(null, "Waiting", "Running", "Answered", "Closed")]
    public string? Group { get; set; }
}

/// <param name="Waiting">Số khiếu nại chờ Admin quyết định, tính trên cả hàng đợi.</param>
/// <param name="Running">Số khiếu nại đang xử lý trong hạn, tính trên cả hàng đợi.</param>
public sealed record ClaimPage(IReadOnlyList<ClaimResponse> Items, int Page, int PageSize, int Total, int Waiting, int Running, IReadOnlyList<StatusCount> Statuses);

public sealed class RateOrderRequest
{
    [Range(1, 5)] public int Stars { get; set; }
    [StringLength(1000)] public string? Comment { get; set; }
}

public sealed record OrderRatingResponse(string OrderNo, int Stars, string? Comment, DateTimeOffset CreatedAt);

// ---------- Đơn có hoá đơn, đơn hàng cuối (BR-169, BR-177 – BR-182) ----------

public sealed class InvoicedSaleRequest
{
    [Required, RegularExpression("^(LowGrade|ForfeitResale|Surplus)$")] public string SaleReason { get; set; } = "";
    [Required, StringLength(200, MinimumLength = 2)] public string BuyerName { get; set; } = "";
    [StringLength(15)] public string? BuyerPhone { get; set; }
    public long? BuyerPartyId { get; set; }
    [Required, MinLength(1)] public List<string> CrabCodes { get; set; } = [];
    /// <summary>Số kg do máy chủ lấy từ lần cân phân hạng, người nuôi không nhập.</summary>
    /// <summary>Bỏ trống với cua dưới chuẩn: máy tính sẵn giá theo tỷ lệ giảm của Lô, trừ khi nhà đầu tư đã biểu quyết hoặc Lô thanh lý sớm.</summary>
    [Range(1, 100_000_000)] public long? PricePerKg { get; set; }
    /// <summary>Đơn mất cọc mà cua được bán lại (ForfeitResale).</summary>
    [StringLength(20)] public string? SourceOrderNo { get; set; }
    /// <summary>Số kg cân bàn giao thực tế (tuỳ chọn; nếu bỏ trống lấy tổng cân QC).</summary>
    [Range(0.01, 100_000)] public decimal? ActualKg { get; set; }
    public long? WeighingEvidenceId { get; set; }
    public long? DeliveryEvidenceId { get; set; }
    [StringLength(300)] public string? PriceVarianceNote { get; set; }
}

public sealed class RecordDeliveryEvidenceRequest
{
    [Required] public long DeliveryEvidenceId { get; set; }
    public long? WeighingEvidenceId { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

public sealed class AdminReconcileDirectSaleRequest
{
    [Required, RegularExpression("^(ApproveReconciled|ReturnToPending)$")] public string Action { get; set; } = "";
    [Required, StringLength(300, MinimumLength = 3)] public string Note { get; set; } = "";
}

public sealed class FinalOrderRequest
{
    /// <summary>Số kg do máy chủ lấy từ lần cân phân hạng, người nuôi không nhập.</summary>
    [Range(1, 100_000_000)] public long PricePerKg { get; set; }
}

public sealed class CancelDirectSaleRequest
{
    [Required, StringLength(300, MinimumLength = 3)] public string Reason { get; set; } = "";
}

public sealed record DirectSaleResponse(string OrderNo, string OrderType, string? SaleReason, string Status, string BuyerName, int Crabs, decimal Kg,
    long PricePerKg, long TotalAmount, string? InvoiceNo, BalancePaymentResponse? Payment, DateTimeOffset PlacedAt, DateTimeOffset? CompletedAt,
    long? DecisionId = null, string? ReconciliationStatus = null, long? DeliveryEvidenceId = null, long? WeighingEvidenceId = null,
    string? PriceVarianceNote = null, DateTimeOffset? DeliveredRecordedAt = null);

/// <summary>FixedPricePerKg: giá máy tính sẵn của cua dưới chuẩn; null khi người nuôi tự đặt giá.</summary>
public sealed record SellableCrab(string CrabCode, string? SpecCode, string FinalSize, string FinalGrade, bool IsSubstandard, decimal? WeightG, string InventoryStatus, long? FixedPricePerKg = null);

// ---------- QR đơn (BR-162, BR-163) ----------

public sealed record TraceSourceLot(string? OriginRegion, DateOnly? HarvestedOn, string Species, bool OriginNeedsReview = false);

public sealed record TraceLine(string SpecCode, string SpecName, int Crabs);

public sealed record OrderTraceResponse(string TraceCode, string BatchCode, string BatchTitle, string CrabType, string FarmName,
    IReadOnlyList<TraceSourceLot> SourceLots, IReadOnlyList<TraceLine> Lines, IReadOnlyList<DateTimeOffset> Deliveries, string StandardNote);

/// <summary>Đối soát một con cua bị trả hoặc thiếu sau nghiệm thu: Returned = về lại trại còn sống, Lost = chết hoặc mất khi vận chuyển.</summary>
public sealed class ExcludedCrabOutcome
{
    [Required, StringLength(30)] public string CrabCode { get; set; } = "";
    [Required, RegularExpression("^(Returned|Lost)$")] public string Outcome { get; set; } = "";
    [StringLength(300)] public string? Note { get; set; }
}

public sealed class ResolveExcludedCrabsRequest
{
    [Required, MinLength(1)] public List<ExcludedCrabOutcome> Crabs { get; set; } = [];
}
