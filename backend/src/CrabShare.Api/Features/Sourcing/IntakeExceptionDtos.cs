using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Sourcing;

public sealed class CreateIntakeExceptionRequest
{
    public long? EvidenceId { get; set; }
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
}

public sealed class ReviewIntakeExceptionRequest
{
    [Required, RegularExpression("^(Approve|Reject)$")] public string Decision { get; set; } = "";
    [StringLength(500)] public string? Note { get; set; }
    public int? RowVersion { get; set; }
}

/// <summary>
/// Bộ lọc hàng chờ duyệt của phần mua nguồn. Status để trống là chờ duyệt, All là mọi trạng thái. Q tìm theo tên Lô, tên trại, mã Lô và mã hồ sơ;
/// ngoại lệ cua chết tìm thêm theo mã cua, mã phiếu nhận; chứng từ và điều chỉnh công nợ tìm thêm theo tên vựa, số tiền, mã công nợ.
/// From/to là ngày trả tiền với chứng từ trả vựa, ngày gửi với hai loại còn lại.
/// </summary>
public sealed class ReviewQueueQuery : DatedSearchQuery
{
    [AllowedValues(null, "", "All", "PendingReview", "Approved", "Verified", "Rejected")]
    public string? Status { get; set; }

    internal string StatusOrPending => string.IsNullOrWhiteSpace(Status) ? "PendingReview" : Status;
}

public sealed record IntakeExceptionResponse(
    long ExceptionId,
    string ExceptionNo,
    string BatchCode,
    string CrabCode,
    string ReceiptNo,
    DateTimeOffset ReceivedAt,
    DateTimeOffset DiedAt,
    long EvidenceId,
    string Reason,
    string ReviewStatus,
    string? ReviewNote,
    long SubmittedBy,
    string SubmittedByName,
    long? ReviewedBy,
    string? ReviewedByName,
    DateTimeOffset? ReviewedAt,
    int RowVersion,
    DateTimeOffset CreatedAt);
