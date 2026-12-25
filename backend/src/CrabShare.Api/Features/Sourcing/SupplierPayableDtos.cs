using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace CrabShare.Api.Features.Sourcing;

public sealed record SupplierDocumentResponse(
    long DocumentId,
    string DocKind,
    string ContentType,
    long FileSizeBytes,
    string? Note,
    DateTimeOffset UploadedAt,
    string UploadedByName,
    string FileUrl);

public sealed record SupplierPaymentResponse(
    long PaymentId,
    string PaymentNo,
    long AmountVnd,
    DateTimeOffset PaidAt,
    string PaymentMethod,
    string? PaymentReference,
    string ProofKind,
    string ProofLabel,
    bool IsOperatorAdvance,
    string ReviewStatus,
    string? ReviewNote,
    long SubmittedBy,
    string SubmittedByName,
    long? ReviewedBy,
    string? ReviewedByName,
    DateTimeOffset? ReviewedAt,
    int RowVersion,
    DateTimeOffset CreatedAt,
    long? DocumentId,
    string? DocumentUrl,
    string? Note,
    long? PaymentReportId = null);

public sealed record PaymentAllocationItem(
    long PaymentId,
    long PayableId,
    string PayableNo,
    string ReceiptNo,
    long AmountVnd);

public sealed record SupplierPaymentReportResponse(
    long ReportId,
    string PaymentNo,
    string BatchCode,
    long SupplierPartyId,
    string SupplierName,
    long AmountVnd,
    DateTimeOffset PaidAt,
    string PaymentMethod,
    string? PaymentReference,
    string ProofKind,
    string ProofLabel,
    bool IsOperatorAdvance,
    string ReviewStatus,
    string? ReviewNote,
    long SubmittedBy,
    string SubmittedByName,
    long? ReviewedBy,
    string? ReviewedByName,
    DateTimeOffset? ReviewedAt,
    int RowVersion,
    DateTimeOffset CreatedAt,
    long? DocumentId,
    string? DocumentUrl,
    string? Note,
    IReadOnlyList<PaymentAllocationItem> Allocations);

public sealed record PayableAdjustmentResponse(
    long AdjustmentId,
    string AdjustmentNo,
    string AdjustmentKind,
    long? AmountVnd,
    DateOnly? BeforeDueDate,
    DateOnly? AfterDueDate,
    string Reason,
    string ReviewStatus,
    string? ReviewNote,
    long SubmittedBy,
    string SubmittedByName,
    long? ReviewedBy,
    string? ReviewedByName,
    DateTimeOffset? ReviewedAt,
    int RowVersion,
    DateTimeOffset CreatedAt,
    long? DocumentId,
    string? DocumentUrl);

public sealed record PayableInspectionUnitResponse(
    string InspectionNo,
    string Conclusion,
    string? RejectReason,
    string? CrabCode,
    decimal WeightG,
    decimal? TareWeightG,
    string? WeightSource,
    long? ReplacesInspectionId,
    DateTimeOffset InspectedAt);

public sealed record SupplierPayableSummaryResponse(
    long PayableId,
    string PayableNo,
    string BatchCode,
    string PoNo,
    string ReceiptNo,
    string LotCode,
    long SupplierPartyId,
    string SupplierName,
    string OriginRegion,
    bool OriginNeedsReview,
    int AcceptedCount,
    decimal AcceptedWeightExactG,
    long UnitPrice,
    long? PlannedUnitPrice,
    long PrincipalAmountVnd,
    long ApprovedReductionVnd,
    long VerifiedPaidVnd,
    long PendingPaidVnd,
    long RemainingVnd,
    long ReportableRemainingVnd,
    int CreditDays,
    DateTimeOffset CompletedAt,
    DateOnly? OriginalDueDate,
    DateOnly? EffectiveDueDate,
    string Status,
    bool IsOverdue,
    bool IsDueSoon,
    bool HasHandoverDocs,
    string PartnerReconciliationLabel,
    bool SupplierVerifiedHandover,
    string ReconciliationFlag,
    long? CostActualId,
    int RowVersion,
    string? AgreementRef,
    string? PaymentTerms,
    string? HandoverRef,
    long NetPayableVnd = 0,
    long OverpaidVnd = 0,
    bool IsSettledByCreditNote = false,
    string? DueDateStatus = null,
    bool HasInternalQcMinutes = false,
    string? QcMinutesRef = null,
    bool HasSufficientIntakeEvidence = false);

public sealed record SupplierPayableGroupResponse(
    long SupplierPartyId,
    string SupplierName,
    int ReceiptCount,
    long TotalPrincipalVnd,
    long TotalVerifiedPaidVnd,
    long TotalPendingPaidVnd,
    long TotalRemainingVnd,
    int OverdueCount,
    int DueSoonCount,
    IReadOnlyList<SupplierPayableSummaryResponse> Payables,
    long TotalApprovedReductionVnd = 0,
    long TotalNetPayableVnd = 0,
    long TotalOverpaidVnd = 0);

public sealed record BatchSupplierPayablesResponse(
    string BatchCode,
    string SettlementBasis,
    string SourcingPolicy,
    int ReminderDays,
    long TotalPrincipalVnd,
    long TotalVerifiedPaidVnd,
    long TotalPendingPaidVnd,
    long TotalRemainingVnd,
    int OverdueCount,
    int DueSoonCount,
    int MissingHandoverDocCount,
    IReadOnlyList<SupplierPayableGroupResponse> Suppliers,
    byte SourcingTermsVersion = 1,
    long SeedBudgetVnd = 0,
    long NetPayableVnd = 0,
    long ApprovedReductionVnd = 0,
    long OperatorOverageVnd = 0,
    long UnderBudgetVnd = 0,
    bool IsProvisional = false,
    byte PayablePolicyVersion = 1,
    string? GroupKey = null,
    string? DueDateStatus = null,
    DateTimeOffset? IntakeFinalizedAt = null,
    DateOnly? CommonOriginalDueDate = null,
    DateOnly? CommonEffectiveDueDate = null,
    long TotalReportableRemainingVnd = 0,
    long TotalOverpaidVnd = 0,
    bool CanReportPayment = false,
    bool CanRequestExtension = false,
    string? BlockedReason = null,
    IReadOnlyList<SupplierPaymentReportResponse>? PaymentReports = null,
    bool PaysSupplierDirectly = false,
    long PlatformPayVnd = 0);

public sealed record SupplierPayableDetailResponse(
    SupplierPayableSummaryResponse Summary,
    string? PriceVarianceReason,
    string? VerificationDisclaimer,
    IReadOnlyList<PayableInspectionUnitResponse> Units,
    IReadOnlyList<SupplierPaymentResponse> Payments,
    IReadOnlyList<PayableAdjustmentResponse> Adjustments,
    IReadOnlyList<SupplierDocumentResponse> Documents,
    string? QcMinutesSnapshot = null);

public sealed record AdminSupplierPaymentQueueItem(
    long PaymentId,
    string PaymentNo,
    long PayableId,
    string PayableNo,
    string BatchCode,
    string ReceiptNo,
    string PoNo,
    long SupplierPartyId,
    string SupplierName,
    long PayablePrincipalVnd,
    long PayableRemainingVnd,
    long AmountVnd,
    DateTimeOffset PaidAt,
    string PaymentMethod,
    string? PaymentReference,
    string ProofKind,
    string ProofLabel,
    bool IsOperatorAdvance,
    string ReviewStatus,
    string? ReviewNote,
    string SubmittedByName,
    int RowVersion,
    DateTimeOffset CreatedAt,
    long? DocumentId,
    string? DocumentUrl,
    string? Note,
    string ItemKind = "LegacyPayment",
    IReadOnlyList<PaymentAllocationItem>? Allocations = null);

/// <param name="PendingCount">Số chứng từ chờ kiểm tra của cả hàng đợi, không theo bộ lọc.</param>
/// <param name="PendingAmount">Tổng tiền của các chứng từ đó.</param>
public sealed record AdminSupplierPaymentPage(IReadOnlyList<AdminSupplierPaymentQueueItem> Items, int Page, int PageSize, int Total, int PendingCount, long PendingAmount);

/// <param name="PendingCount">Số đề nghị chờ duyệt của cả hàng đợi, không theo bộ lọc.</param>
public sealed record AdminPayableAdjustmentPage(IReadOnlyList<AdminPayableAdjustmentQueueItem> Items, int Page, int PageSize, int Total, int PendingCount);

public sealed record AdminPayableAdjustmentQueueItem(
    long AdjustmentId,
    string AdjustmentNo,
    long PayableId,
    string PayableNo,
    string BatchCode,
    string ReceiptNo,
    long SupplierPartyId,
    string SupplierName,
    string AdjustmentKind,
    long? AmountVnd,
    DateOnly? BeforeDueDate,
    DateOnly? AfterDueDate,
    string Reason,
    string ReviewStatus,
    string? ReviewNote,
    string SubmittedByName,
    int RowVersion,
    DateTimeOffset CreatedAt,
    long? DocumentId,
    string? DocumentUrl);

public sealed class ReportSupplierPaymentRequest
{
    [Range(1, 999_999_999_999)] public long AmountVnd { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    [Required, RegularExpression("^(BankTransfer|Cash|Other)$")] public string PaymentMethod { get; set; } = "BankTransfer";
    [StringLength(120)] public string? PaymentReference { get; set; }
    [RegularExpression("^(OperatorBankSlip|OperatorCashReceipt|SupplierSignedConfirmation)$")]
    public string? ProofKind { get; set; }
    public bool IsOperatorAdvance { get; set; }
    [StringLength(80)] public string? IdempotencyKey { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    [Required] public IFormFile? Proof { get; set; }
}

public sealed class ReviewSupplierPaymentRequest
{
    [Required, RegularExpression("^(Verify|Approve|Reject)$")] public string Decision { get; set; } = "";
    [StringLength(500)] public string? Note { get; set; }
    public int? RowVersion { get; set; }
}

public sealed class UploadSupplierDocumentRequest
{
    [Required, RegularExpression("^(HandoverReceipt|AdjustmentProof|SupplierConfirmation|PriceQuote)$")]
    public string DocKind { get; set; } = "HandoverReceipt";
    [StringLength(300)] public string? Note { get; set; }
    [Required] public IFormFile? File { get; set; }
}

public sealed class CreatePayableAdjustmentRequest
{
    [Required, RegularExpression("^(DueDateExtension|CreditNoteReduction|PaymentReversal|Dispute)$")]
    public string AdjustmentKind { get; set; } = "";
    [Range(1, 999_999_999_999)] public long? AmountVnd { get; set; }
    public DateOnly? AfterDueDate { get; set; }
    public long? RelatedPaymentId { get; set; }
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
    public IFormFile? Proof { get; set; }
}

public sealed class ReviewPayableAdjustmentRequest
{
    [Required, RegularExpression("^(Approve|Reject)$")] public string Decision { get; set; } = "";
    [StringLength(500)] public string? Note { get; set; }
    public int? RowVersion { get; set; }
}

public sealed class SupplierPayablesQuery
{
    [RegularExpression("^(Unpaid|Partial|Paid|NeedsReconciliation)$")] public string? Status { get; set; }
    public bool? OverdueOnly { get; set; }
    public bool? DueSoonOnly { get; set; }
    public bool? MissingDocsOnly { get; set; }
    public long? SupplierPartyId { get; set; }
}

public sealed class ReportGroupSupplierPaymentRequest
{
    [Range(1, 999_999_999_999)] public long AmountVnd { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    [Required, RegularExpression("^(BankTransfer|Cash|Other)$")] public string PaymentMethod { get; set; } = "BankTransfer";
    [StringLength(120)] public string? PaymentReference { get; set; }
    [RegularExpression("^(OperatorBankSlip|OperatorCashReceipt|SupplierSignedConfirmation)$")]
    public string? ProofKind { get; set; }
    public bool IsOperatorAdvance { get; set; }
    [StringLength(80)] public string? IdempotencyKey { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    [Required] public IFormFile? Proof { get; set; }
}

public sealed class GroupPayableRequestDto
{
    [Required, RegularExpression("^(GroupDueDateExtension|ReportIssue)$")]
    public string RequestKind { get; set; } = "";
    public DateOnly? AfterDueDate { get; set; }
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
    public IFormFile? Proof { get; set; }
}

public sealed class AdminShortClosePoRequest
{
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
}
