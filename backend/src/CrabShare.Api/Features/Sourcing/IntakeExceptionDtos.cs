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

/// <summary>Bộ lọc hàng chờ duyệt. Status để trống là chờ duyệt, All là mọi trạng thái. Q tìm theo mã hồ sơ, mã cua, mã phiếu nhận, mã Lô.</summary>
public sealed class ReviewQueueQuery : SearchQuery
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
