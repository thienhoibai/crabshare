using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Features.Quality;

namespace CrabShare.Api.Features.Sourcing;

public sealed class ProcurementOrderRequest
{
    [Range(1, long.MaxValue)] public long SupplierPartyId { get; set; }
    public DateOnly OrderedOn { get; set; }
    [StringLength(300)] public string? AgreedSpec { get; set; }
    [Range(1, 100_000)] public int Quantity { get; set; }
    /// <summary>Đơn giá thỏa thuận thực mua mỗi kg (đồng/kg).</summary>
    [Range(typeof(long), "0", "999999999999")] public long? UnitPrice { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    [Range(1, 365)] public int? CreditDays { get; set; }
    [StringLength(120)] public string? AgreementRef { get; set; }
    [StringLength(120)] public string? PaymentTerms { get; set; }
    [Range(1, 5000)] public int? MinWeightG { get; set; }
    [Range(1, 5000)] public int? MaxWeightG { get; set; }
    [StringLength(500)] public string? PriceVarianceReason { get; set; }
}

public sealed class GoodsReceiptRequest
{
    [StringLength(30)] public string? LotCode { get; set; }
    [StringLength(150)] public string? OriginRegion { get; set; }
    public DateOnly HarvestedOn { get; set; }
    [StringLength(60)] public string? DeclaredSpecies { get; set; } = "Scylla paramamosain";
    [Range(1, 100_000)] public int DeclaredCount { get; set; }
    [Range(typeof(decimal), "0.001", "100000")] public decimal? DeclaredWeightKg { get; set; }
    /// <summary>Địa điểm nhận (trại hoặc trạm kiểm phẩm) của đơn vị thực hiện.</summary>
    public long? SiteId { get; set; }
    /// <summary>Chế độ kiểm đầu vào: OnSite (mặc định) hoặc Remote (từ xa cho phiếu nhỏ lẻ / bổ sung).</summary>
    [RegularExpression("^(OnSite|Remote)$")] public string InspectionMode { get; set; } = "OnSite";
    public DateTimeOffset? ReceivedAt { get; set; }
    [StringLength(120)] public string? HandoverRef { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    [StringLength(80)] public string? IdempotencyKey { get; set; }
    public bool CancelExistingOnSiteSchedule { get; set; }
}

/// <summary>Kiểm đầu vào một con (BR-101). Đạt khi mọi điều kiện đạt; con đạt được gắn mã cua nội bộ (BR-100).</summary>
public sealed class IncomingInspectionRequest
{
    [Required, StringLength(60)] public string Species { get; set; } = "Scylla paramamosain";
    [RegularExpression("^(Male|Female|Unknown)$")] public string? Sex { get; set; }
    [RegularExpression("^(Immature|Mature|Unknown)$")] public string? Maturity { get; set; }
    public bool SpeciesOk { get; set; }
    public bool Alive { get; set; }
    public bool Healthy { get; set; }
    public bool TwoClaws { get; set; }
    public bool FoodSafe { get; set; }
    /// <summary>Khối lượng nhận, cân bằng cân điện tử (gram).</summary>
    [Range(typeof(decimal), "1", "5000")] public decimal? WeightG { get; set; }
    [Range(typeof(decimal), "0", "1000")] public decimal? TareWeightG { get; set; }
    public long? ReplacesInspectionId { get; set; }
    [RegularExpression("^(ReturnedToSupplier|Destroyed|ReplacedInPlace)$")] public string? RejectionDisposition { get; set; }
    [StringLength(2048)] public string? WeightReadingToken { get; set; }
    [Range(1, long.MaxValue)] public long? IntakeEvidenceId { get; set; }
    [StringLength(300)] public string? ExternalScaleReason { get; set; }
    [StringLength(64)] public string? AssessmentSessionNo { get; set; }
    [RegularExpression("^(Approve|Regrade|Reject)$")] public string? AssessmentDecision { get; set; }
    [RegularExpression("^(G1|BELOW)$")] public string? ManualGrade { get; set; }
    [RegularExpression("^(None|Low|High)$")] public string? RoeAssessment { get; set; }
    [StringLength(300)] public string? AssessmentReason { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

public sealed class CompleteReceiptRequest
{
    [Range(1, 100_000)] public int? AdjustedDeliveredCount { get; set; }
    [StringLength(300)] public string? DiscrepancyReason { get; set; }
    [Range(1, 100_000)] public int? ConfirmedDeliveredCount { get; set; }
    [StringLength(300)] public string? ShortDeliveryReason { get; set; }
}

public sealed class SubmitRemoteReceiptRequest
{
    [Range(1, 100_000)] public int? ConfirmedDeliveredCount { get; set; }
    [StringLength(300)] public string? ShortDeliveryReason { get; set; }
    public int? ExpectedSubmissionVersion { get; set; }
}

public sealed class AdminRescheduleInitialDeliveryRequest
{
    public DateOnly NewExpectedDeliveryDate { get; set; }
    [StringLength(20)] public string? ScheduledSlotCode { get; set; }
    [Required, StringLength(300, MinimumLength = 5)] public string Reason { get; set; } = "";
}

public sealed class AdminReopenShortageRequest
{
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
    public DateTimeOffset? LateDeliveryDueAt { get; set; }
}

public sealed record IncomingWeightResponse(decimal WeightG, string? StationCode, DateTimeOffset CapturedAt,
    bool IsDemo, int CrabNumber, string WeightReadingToken);

public sealed record SourcingConfirmPreviewResponse(
    int TermsVersion,
    byte SourcingTermsVersion,
    long? SupplierPartyId,
    string? SupplierName,
    string? SupplierVerificationStatus,
    int FundedQuantity,
    string? InputWeightBracketId,
    int? MinWeightG,
    int? MaxWeightG,
    int? RepresentativeWeightG,
    long PricePerKgVnd,
    decimal EstimatedWeightKg,
    long SeedBudgetVnd,
    int ReplacementWindowHours,
    int CreditDays,
    DateOnly? ExpectedDeliveryDate,
    DateOnly? PriceValidUntil,
    bool CanConfirm,
    string? BlockedReason,
    string? ExistingPoNo,
    long? ReceivingSiteId = null,
    string? ReceivingSiteName = null,
    string? ReceivingSiteAddress = null,
    IReadOnlyList<QcScheduleSlotOptionResponse>? AvailableSlots = null,
    string? RecommendedSlotCode = null,
    bool CanConfirmDeliverySchedule = false,
    bool CanReconfirmPrice = false,
    string? ExistingPoStatus = null,
    int ScheduleVersion = 0,
    string? ScheduleStatus = null,
    string? WaitingReason = null,
    string? WaitingDetail = null,
    DateTimeOffset? ResponseDueAt = null,
    int? AttemptNo = null,
    int? MaxAutoAttempts = null,
    bool RegionFilterEnabled = false,
    string? SiteProvinceCode = null,
    string? SiteProvinceName = null,
    bool IsInitialDeliveryDateExpired = false,
    bool CanRecoverExpiredSchedule = false,
    bool ScheduleRecoveryRequiresAdmin = false,
    DateOnly? OriginalExpectedDeliveryDate = null,
    DateTimeOffset? ScheduleDueAt = null,
    DateTimeOffset? InitialDeliveryDueAt = null,
    bool ScheduleOverdue = false,
    DateTimeOffset? ServerNow = null,
    DateTimeOffset? OriginalInitialDeliveryDueAt = null,
    DateTimeOffset? ExtensionLimitAt = null,
    DateTimeOffset? SchedulingOverdueAt = null,
    DateTimeOffset? ReviewDueAt = null,
    bool ExtensionUsed = false,
    bool SupplierChangeUsed = false,
    string? ProcurementCaseStatus = null,
    string? WaitingFor = null,
    IReadOnlyList<string>? AllowedActions = null,
    IReadOnlyList<string>? BlockedReasons = null,
    int CaseVersion = 0,
    decimal? SeedWeightTolerancePct = null);

public sealed class ConfirmProcurementOrderRequest
{
    [StringLength(300)] public string? DelayReason { get; set; }
    [Range(1, int.MaxValue)] public int TermsVersion { get; set; }
    [StringLength(80)] public string? IdempotencyKey { get; set; }
    [StringLength(20)] public string? ScheduledSlotCode { get; set; }
    public long? SiteId { get; set; }
}

public sealed record ScheduleSlotsResponse(
    DateOnly Date,
    IReadOnlyList<QcScheduleSlotOptionResponse> Slots,
    string? RecommendedSlotCode,
    DateTimeOffset? ReplacementDueAt = null,
    DateOnly? PriceValidUntil = null);

public sealed class ScheduleProcurementOrderRequest
{
    public DateOnly ScheduledDate { get; set; }
    [Required, StringLength(20)] public string ScheduledSlotCode { get; set; } = "";
    public long? SiteId { get; set; }
    public int? ExpectedScheduleVersion { get; set; }
    [RegularExpression("^(SupplierRescheduled|TransportDelayed|FarmNotReady|Other)$")]
    public string? ReasonCode { get; set; }
    [StringLength(300)] public string? Reason { get; set; }
    [StringLength(300)] public string? DelayReason { get; set; }
    [StringLength(80)] public string? IdempotencyKey { get; set; }
}

public sealed record QcScheduleCheckInResponse(
    long AssignmentId,
    string PoNo,
    DateTimeOffset ArrivedAt);

public sealed class ReportScheduleIncidentRequest
{
    [Required, RegularExpression("^(QcNoShow|GoodsArrivedQcAbsent|SupplierNoShow)$")] public string IncidentKind { get; set; } = "";
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
    [Range(1, long.MaxValue)] public long? EvidenceId { get; set; }
}

public sealed class AdminReassignPoQcRequest
{
    [Required, StringLength(300, MinimumLength = 3)] public string Reason { get; set; } = "";
    public DateOnly? ScheduledDate { get; set; }
    [StringLength(20)] public string? ScheduledSlotCode { get; set; }
}

public sealed class RespondQcScheduleRequest
{
    [Required, RegularExpression("^(Accept|Decline)$")] public string Decision { get; set; } = "";
    [Range(1, int.MaxValue)] public int ScheduleVersion { get; set; }
    [StringLength(500)] public string? Reason { get; set; }
}

public sealed record QcScheduleRespondResponse(
    long AssignmentId,
    string PoNo,
    string Decision,
    int ScheduleVersion,
    string ScheduleStatus);

public sealed record ScaleEvidenceUploadResponse(
    long EvidenceId,
    string Sha256,
    DateTimeOffset CapturedAt);

public sealed class ResolveShortageIncidentRequest
{
    [Required, RegularExpression("^(ApproveLateDelivery|EscalateInfeasible)$")] public string Decision { get; set; } = "";
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
    public DateTimeOffset? LateDeliveryDueAt { get; set; }
}

public sealed record ProcurementOrderResponse(string PoNo, string BatchCode, long SupplierPartyId, string SupplierName, DateOnly OrderedOn,
    string AgreedSpec, int Quantity, long UnitPrice, string Status, int ReceivedCount, DateOnly? ExpectedDeliveryDate = null,
    int? CreditDays = null, string? AgreementRef = null, string? PaymentTerms = null, long? PlannedUnitPrice = null,
    string? PriceVarianceReason = null, int? MinWeightG = null, int? MaxWeightG = null, bool IsShortClosed = false,
    int PendingCount = 0, bool PlannedPriceConvertedFromPerCrab = false,
    byte SourcingTermsVersion = 1, int? TermsVersionNo = null, int? ReplacementWindowHours = null,
    DateTimeOffset? ShortageStartedAt = null, DateTimeOffset? ReplacementDueAt = null,
    string? ShortageIncidentStatus = null, string? ShortageIncidentNote = null, int ShortageCount = 0,
    DateOnly? ScheduledDate = null, string? ScheduledSlotCode = null, string? ScheduledSlotLabel = null,
    int ScheduleVersion = 0, string? ScheduleStatus = null, string? SchedulePurpose = null,
    string? ScheduledQcResponseStatus = null, long? ScheduledQcUserId = null,
    string? ScheduleSiteName = null, string? ScheduleSiteAddress = null,
    string? ScheduleIncidentNote = null, DateTimeOffset? ScheduleIncidentAt = null,
    int AvailableToReceiveCount = 0, string? LastOriginRegion = null,
    DateOnly? PendingScheduleDate = null, string? PendingScheduleSlotCode = null, string? PendingScheduleSlotLabel = null,
    string? PendingScheduleStatus = null, DateTimeOffset? PendingScheduleExpiresAt = null, string? PendingScheduleReason = null,
    int OperatorRescheduleCount = 0, DateTimeOffset? ScheduleArrivedAt = null, DateTimeOffset? LateDeliveryDueAt = null,
    string? CreationSource = null, DateTimeOffset? ScheduleConfirmedAt = null, DateTimeOffset? ScheduleResponseDueAt = null,
    int? ScheduleAttemptNo = null, int? ScheduleMaxAutoAttempts = null, string? ScheduleWaitingReason = null,
    string? ScheduleWaitingDetail = null, string? ScheduleRoundKey = null, DateOnly? PriceValidUntil = null,
    bool CanReconfirmPrice = false,
    DateTimeOffset? EffectiveReplacementDueAt = null,
    bool IsReplacementOverdue = false,
    int AcceptedCount = 0,
    int PendingQcCount = 0,
    int RemainingToDeliverCount = 0,
    bool IsInitialDeliveryDateExpired = false,
    DateOnly? OriginalExpectedDeliveryDate = null,
    DateTimeOffset? CheckInAvailableFrom = null,
    DateTimeOffset? ScheduleExpiresAt = null,
    DateTimeOffset? ScheduleDueAt = null,
    DateTimeOffset? InitialDeliveryDueAt = null,
    DateTimeOffset? ExtensionLimitAt = null,
    string? ProcurementCaseStatus = null,
    int CaseVersion = 0,
    DateTimeOffset? ServerNow = null,
    DateTimeOffset? OriginalInitialDeliveryDueAt = null,
    DateTimeOffset? SchedulingOverdueAt = null,
    DateTimeOffset? FirstDeliveryEvidenceAt = null,
    DateTimeOffset? ReviewDueAt = null,
    bool ExtensionUsed = false,
    bool SupplierChangeUsed = false,
    string? WaitingFor = null,
    IReadOnlyList<string>? AllowedActions = null,
    IReadOnlyList<string>? BlockedReasons = null,
    string? ProcurementRequest = null,
    bool FarmRestricted = false);

public sealed record GoodsReceiptResponse(string ReceiptNo, string PoNo, string LotCode, string OriginRegion, DateOnly HarvestedOn,
    int DeclaredCount, decimal? DeclaredWeightKg, DateTimeOffset ReceivedAt, string Status, int AcceptedCount, int RejectedCount,
    long AcceptedWeightG, long? QcUserId, DateTimeOffset? CompletedAt,
    string InspectionMode = "OnSite", DateTimeOffset? RemoteSubmittedAt = null, DateTimeOffset? RemoteReviewDueAt = null,
    string? RemoteReviewNote = null, long SupplierPartyId = 0, string SupplierName = "", bool OriginNeedsReview = false,
    string DeclaredSpecies = "", int ReplacementDeliveredCount = 0, int UninspectedCount = 0, string? CloseReason = null,
    string? HandoverRef = null, decimal AcceptedWeightExactG = 0m, long? PayableId = null, string? PayableNo = null,
    long? PayablePrincipalVnd = null, bool IsReplacementDelivery = false, DateTimeOffset? VerifiedDeliveredAt = null,
    string? DeliveryTimeliness = null,
    string? RemoteFlagReason = null, DateTimeOffset? RemoteFlagAt = null, int RemoteSubmissionVersion = 0,
    DateTimeOffset? RemoteListLockedAt = null, long? RemoteFlagSiteVisitAssignmentId = null,
    int? ShortDeliveryConfirmedCount = null, string? ShortDeliveryReason = null);

public sealed record InspectionResponse(string InspectionNo, string Conclusion, string? RejectReason, string? CrabCode, decimal WeightG,
    long? IntakeEvidenceId = null, bool HasGradeAiWeight = false, string? CrabInventoryStatus = null, string? SlotCode = null,
    long? BoxEvidenceId = null, decimal? IntakeLatitude = null, decimal? IntakeLongitude = null, bool? IntakeCrabDetected = null,
    DateTimeOffset? IntakeCapturedAt = null, bool ReceiptCompleted = false, string? WeightSource = null, decimal? TareWeightG = null,
    long? ReplacesInspectionId = null, string? RejectionDisposition = null, long InspectionId = 0, string? ExternalScaleReason = null);

public sealed record RemoteIntakeQuotaResponse(bool Eligible, string? BlockedReason, int FundedQuantity, int MinOnSiteRequired,
    int OnSiteAccepted, decimal MinOnSitePct, int MaxPerReceipt, int BatchRemoteCap, int RemoteUsed, int RemoteRemaining, int SlaHours);

public sealed class RemoteIntakeCrabRequest
{
    [Required, StringLength(60)] public string Species { get; set; } = "Scylla paramamosain";
    [RegularExpression("^(Male|Female|Unknown)$")] public string? Sex { get; set; }
    [RegularExpression("^(Immature|Mature|Unknown)$")] public string? Maturity { get; set; }
    public bool SpeciesOk { get; set; }
    public bool Alive { get; set; }
    public bool Healthy { get; set; }
    public bool TwoClaws { get; set; }
    public bool FoodSafe { get; set; }
    /// <summary>Khối lượng cân ngoài (gram); bắt buộc kèm IntakeEvidenceId nếu không có WeightReadingToken từ GradeAI.</summary>
    [Range(typeof(decimal), "1", "5000")] public decimal? WeightG { get; set; }
    [Range(typeof(decimal), "0", "1000")] public decimal? TareWeightG { get; set; }
    [StringLength(2048)] public string? WeightReadingToken { get; set; }
    /// <summary>Ảnh chụp trực tiếp trong ứng dụng thấy rõ cua, hai càng, số cân và GPS tại trại.</summary>
    [Range(1, long.MaxValue)] public long? IntakeEvidenceId { get; set; }
    /// <summary>Xếp tạm vào hộp nuôi ngay trong trạng thái PendingVerification để tránh cua chết khi chờ QC duyệt.</summary>
    [StringLength(30)] public string? SlotCode { get; set; }
    [Range(1, long.MaxValue)] public long? BoxEvidenceId { get; set; }
    [Range(1, long.MaxValue)] public long? DeviceImageId { get; set; }
    [StringLength(12)] public string? ReplacesCrabCode { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

public sealed class RemoteReceiptReviewRequest
{
    [Required, RegularExpression("^(Approve|RequestRetake|RequireOnSite|Reject|WithdrawFlag)$")] public string Decision { get; set; } = "";
    [StringLength(500)] public string? Note { get; set; }
    public IReadOnlyList<string>? SlotCodes { get; set; }
}

public sealed class ReceiptCancelRequest
{
    [StringLength(300)] public string? Reason { get; set; }
}

public sealed class AdminReceiptActionRequest
{
    [Required, StringLength(300)] public string Reason { get; set; } = "";
}
