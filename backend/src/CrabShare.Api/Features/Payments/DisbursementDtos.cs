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
    MidCycleDossierSummary? Dossier = null, bool PaysSupplierDirectly = false, long OperatorAmount = 0,
    TrancheConclusionCase? Conclusion = null, IReadOnlyList<TrancheHistoryStep>? History = null);

/// <summary>Mốc giữa vụ bị vướng và chờ Admin kết luận.</summary>
/// <param name="Issues">Các chỗ vướng của hồ sơ. Trống khi hồ sơ sạch mà mốc chỉ bị dừng chi hoặc quá hạn giải trình.</param>
/// <param name="CannotAccept">Điều kiện khác chưa đạt nên chưa kết luận "đủ căn cứ" được; vẫn kết luận dừng hẳn được.</param>
/// <param name="EvidenceRequired">Kết luận "đủ căn cứ" phải kèm tệp chứng cứ.</param>
public sealed record TrancheConclusionCase(IReadOnlyList<string> Issues, string? CannotAccept, bool EvidenceRequired);

/// <param name="Action">request, need_explanation, resubmit_explanation, explanation_expired, block, conclude, release.</param>
/// <param name="Accepted">Chỉ có ở bước conclude: true là đủ căn cứ, false là dừng hẳn.</param>
/// <param name="ByName">Chỉ Admin thấy.</param>
/// <param name="FileUrl">Tệp chứng cứ của kết luận; chỉ Admin thấy.</param>
public sealed record TrancheHistoryStep(string Action, DateTimeOffset At, string? Reason, bool? Accepted, string? ByName, string? FileUrl);

/// <summary>Bộ lọc hàng đợi giải ngân. Status để trống là các đợt đang chờ xử lý, gồm mốc giữa vụ chờ kết luận. Q tìm theo mã Lô, tên Lô, tên trại.</summary>
public sealed class TrancheListQuery : SearchQuery
{
    [AllowedValues(null, "Planned", "Requested", "NeedsExplanation", "Released", "Blocked", "Stopped")]
    public string? Status { get; set; }
}

/// <summary>Việc còn lại của cả hàng đợi, không theo bộ lọc đang chọn.</summary>
/// <param name="ConcludeCount">Mốc giữa vụ chờ kết luận, không kể đợt đang chờ duyệt hoặc chờ giải trình.</param>
public sealed record TrancheSummary(int RequestedCount, long RequestedAmount, int ExplanationCount, int ConcludeCount);
public sealed record TranchePage(IReadOnlyList<TrancheResponse> Items, int Page, int PageSize, int Total, TrancheSummary Summary);

/// <summary>Lý do khi admin yêu cầu giải trình hoặc dừng chi.</summary>
public sealed class TrancheDecisionRequest
{
    [Required, StringLength(300, MinimumLength = 5, ErrorMessage = "Lý do cần từ 5 đến 300 ký tự.")]
    public string Reason { get; set; } = "";
}

/// <summary>Kết luận của Admin cho mốc giữa vụ bị vướng (multipart/form-data).</summary>
public sealed class ConcludeTrancheRequest
{
    /// <summary>true: đủ căn cứ, trở về hàng chờ duyệt. false: dừng hẳn.</summary>
    [Required] public bool? Accepted { get; set; }
    [Required, StringLength(300, MinimumLength = 5, ErrorMessage = "Lý do cần từ 5 đến 300 ký tự.")]
    public string Reason { get; set; } = "";
    /// <summary>Ảnh hoặc PDF đối soát, tối đa 5 MB. Bắt buộc khi kết luận đủ căn cứ cho hồ sơ còn chỗ vướng.</summary>
    public IFormFile? File { get; set; }
}

/// <summary>Giao dịch tiền vào chưa khớp hoặc đến trễ, chờ admin đối soát (UC40, TL-10 §5).</summary>
public sealed record UnmatchedTransactionResponse(
    long TransactionId, string ProviderTxnId, string BatchCode, long Amount, string? Content, string MatchStatus,
    DateTimeOffset OccurredAt, DateTimeOffset ReceivedAt, string? PaymentRequestReference, string? PaymentRequestStatus, long? PaymentRequestAmount);
