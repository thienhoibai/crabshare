using System.ComponentModel.DataAnnotations;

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
