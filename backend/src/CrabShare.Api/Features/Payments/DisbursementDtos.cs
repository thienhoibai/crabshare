using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Payments;

// Tiền là số nguyên đồng (long).

public sealed record SupplierPayableTotalByVendor(long SupplierPartyId, string SupplierName, long PrincipalVnd, long RemainingVnd);

public sealed record ReceiptMilestoneSummary(
    int FundedQuantity,
    int AcceptedCount,
    int StockPhotoCount,
    int ApprovedExceptionCount,
    int PendingExceptionCount,
    int MissingEvidenceCount,
    int OpenReceiptCount,
    long SupplierPayablesTotalVnd,
    long OpsPartVnd,
    IReadOnlyList<SupplierPayableTotalByVendor> SupplierPayables,
    long SeedBudgetVnd = 0,
    long NetPayableVnd = 0,
    long OperatorOverageVnd = 0,
    long UnderBudgetVnd = 0,
    long PlannedRemainingAfterSeedVnd = 0,
    bool IsProvisional = false);

/// <summary>Yêu cầu xin giải ngân (tuỳ chọn gửi kèm phản hồi giải trình mới khi đợt đang NeedsExplanation).</summary>
public sealed class TrancheRequestPayload
{
    [StringLength(1000)]
    public string? ExplanationNote { get; set; }
    public long? ExplanationEvidenceId { get; set; }
}

/// <param name="Status">Planned, Requested, NeedsExplanation, Released, Blocked, Stopped.</param>
/// <param name="BlockedReason">Vì sao chưa xin được (điều kiện mốc TL-03 chưa đạt); null khi xin được.</param>
/// <param name="CanRequest">Người nuôi bấm "Xin giải ngân" được ngay bây giờ.</param>
/// <param name="InstructionStatus">Trạng thái lệnh chi giải ngân (sau khi admin duyệt).</param>
/// <param name="PaysSupplierDirectly">Tiền cua đi thẳng tới nhà cung cấp, không nằm trong tiền chuyển cho hộ nuôi.</param>
/// <param name="OperatorAmount">Số tiền hộ nuôi nhận ở đợt này; nhỏ hơn PlannedAmount khi đợt có phần tiền cua trả thẳng.</param>
public sealed record TrancheResponse(
    long TrancheId, string BatchCode, string BatchTitle, string OperatorName, byte TrancheNo, long PlannedAmount, DateOnly? PlannedDate,
    string UnlockCondition, string Status, DateTimeOffset? RequestedAt, DateTimeOffset? ExplanationDeadline, DateTimeOffset? ReleasedAt,
    bool CanRequest, string? BlockedReason, long? InstructionId, string? InstructionStatus, ReceiptMilestoneSummary? ReceiptSummary = null,
    string? MilestoneKind = null, string? MilestoneName = null, DateTimeOffset? StockedAt = null, DateTimeOffset? MidCycleEligibleAt = null,
    string? BlockerCode = null, string? BlockerOwner = null, long? OverduePayableVnd = null, int? OverduePayableCount = null,
    bool? HasPendingPayableProof = null, DateTimeOffset? ExplanationRequestedAt = null, DateTimeOffset? ExplanationSubmittedAt = null,
    string? ExplanationNote = null, long? ExplanationEvidenceId = null, bool? ExplanationExpired = null, string? M1InstructionStatus = null,
    MidCycleDossierSummary? Dossier = null, bool PaysSupplierDirectly = false, long OperatorAmount = 0);

/// <summary>Bộ lọc hàng đợi giải ngân. Status để trống là các đợt đang chờ xử lý. Q tìm theo mã Lô, tên Lô, tên trại.</summary>
public sealed class TrancheListQuery : SearchQuery
{
    [AllowedValues(null, "Planned", "Requested", "NeedsExplanation", "Released", "Blocked", "Stopped")]
    public string? Status { get; set; }
}

/// <summary>Việc còn lại của cả hàng đợi, không theo bộ lọc đang chọn.</summary>
public sealed record TrancheSummary(int RequestedCount, long RequestedAmount, int ExplanationCount);
public sealed record TranchePage(IReadOnlyList<TrancheResponse> Items, int Page, int PageSize, int Total, TrancheSummary Summary);

/// <summary>Lý do khi admin yêu cầu giải trình hoặc dừng chi.</summary>
public sealed class TrancheDecisionRequest
{
    [Required, StringLength(300, MinimumLength = 5, ErrorMessage = "Lý do cần từ 5 đến 300 ký tự.")]
    public string Reason { get; set; } = "";
}

/// <summary>Giao dịch tiền vào chưa khớp hoặc đến trễ, chờ admin đối soát (UC40, TL-10 §5).</summary>
public sealed record UnmatchedTransactionResponse(
    long TransactionId, string ProviderTxnId, string BatchCode, long Amount, string? Content, string MatchStatus,
    DateTimeOffset OccurredAt, DateTimeOffset ReceivedAt, string? PaymentRequestReference, string? PaymentRequestStatus, long? PaymentRequestAmount);
