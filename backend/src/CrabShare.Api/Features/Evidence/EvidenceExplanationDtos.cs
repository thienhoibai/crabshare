using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Evidence;

/// <summary>Q tìm theo số bằng chứng, số hộp, tên Lô, mã Lô; from/to là ngày nhận ảnh.</summary>
public sealed class OperatorEvidenceQuery : DatedSearchQuery
{
    [RegularExpression("^(Accepted|Watch|Flagged|Rejected)$")] public string? Status { get; set; } = "Flagged";
}
public sealed class EvidenceExplanationRequest
{
    [Required, StringLength(1000), RegularExpression(@"[\s\S]*\S[\s\S]*")]
    public string Text { get; set; } = "";
}
/// <summary>Ảnh hộp chụp lại để thay một ảnh bị gắn cờ hoặc bị bác. Ảnh gốc giữ nguyên trạng thái tới khi Kiểm định viên kết luận.</summary>
/// <param name="CrabDetected">Kết quả nhận diện gần nhất; false thì ảnh chưa được tính cho mốc giải ngân.</param>
public sealed record EvidenceReplacement(long Id, string ReviewStatus, decimal? RiskScore, DateTimeOffset? CapturedAt, DateTimeOffset ReceivedAt, bool? CrabDetected);
public sealed record OperatorEvidenceReview(string Verdict, string? Note, DateTimeOffset ReviewedAt);
public sealed record OperatorEvidenceItem(long Id, string BatchCode, string? SlotCode, string MediaType,
    string ReviewStatus, decimal? RiskScore, DateTimeOffset? CapturedAt, DateTimeOffset ReceivedAt,
    decimal? Latitude, decimal? Longitude, string? Explanation, DateTimeOffset? ExplainedAt,
    OperatorEvidenceReview? LatestReview, bool CanExplain, bool CanReplace, long? ReplacesEvidenceId,
    IReadOnlyList<EvidenceReplacement> Replacements);
