using System.Text.Json;

namespace CrabShare.Api.Features.Payments;

/// <summary>Một ảnh đã được tính cho một hộp lúc gửi. Source: Evidence hoặc DeviceImage.</summary>
public sealed record DossierPhoto(string Source, long Id, DateTimeOffset CapturedAt, string? Sha256);

public sealed record DossierBox(string SlotCode, long SlotId, long AssignmentId, long CrabUnitId, IReadOnlyList<DossierPhoto> Photos);

public sealed record DossierLogDay(DateOnly Date, long LogId);

public sealed record DossierSiteVisit(string ReportNo, DateTimeOffset VisitedAt, string? Outcome, int CrabsSeen, int? ExpectedBoxes);

/// <summary>
/// Bộ bằng chứng của mốc giữa vụ tại lần gửi (quyết định 1A). Chỉ giữ tham chiếu và giá trị cần kiểm lại, không sao chép ảnh.
/// </summary>
public sealed record MidCycleSnapshot(
    DateTimeOffset StockedAt,
    DateTimeOffset? MidAt,
    DateOnly JournalFrom,
    DateOnly JournalTo,
    DateTimeOffset PhotosFrom,
    DateTimeOffset PhotosTo,
    short CycleDays,
    int AliveCrabs,
    int BaseCrabs,
    IReadOnlyList<DossierLogDay> Logs,
    IReadOnlyList<DossierBox> Boxes,
    IReadOnlyList<DossierSiteVisit> SiteVisits,
    string? ExplanationNote = null,
    long? ExplanationEvidenceId = null,
    IReadOnlyList<long>? SupplementEvidenceIds = null,
    DossierConclusion? Conclusion = null)
{
    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    public static MidCycleSnapshot Parse(string json) => JsonSerializer.Deserialize<MidCycleSnapshot>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("Hồ sơ mốc giữa vụ rỗng.");
}

/// <summary>Một chỗ vướng Admin đã xét. Items là ngày nhật ký, mã hộp hoặc mã bằng chứng của đúng những gì đã xét.</summary>
public sealed record AcceptedIssue(string Code, IReadOnlyList<string> Items);

/// <summary>Kết luận "đủ căn cứ" của Admin, lưu cùng hồ sơ. Chỗ vướng phát sinh về sau không nằm trong Accepted nên vẫn chặn duyệt.</summary>
public sealed record DossierConclusion(DateTimeOffset At, long ByUserId, string Reason, IReadOnlyList<AcceptedIssue> Accepted);

public sealed record MidCycleDossierSummary(int Version, DateTimeOffset SubmittedAt, DateOnly JournalFrom, DateOnly JournalTo, int BoxCount, string Source);
