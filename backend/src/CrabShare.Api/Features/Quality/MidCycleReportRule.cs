using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>Phần của một biên bản thăm trại cần để xét mốc giữa vụ.</summary>
public sealed record MidCycleVisit(string ReportNo, DateTimeOffset VisitedAt, DateTimeOffset CreatedAt, string? Outcome, int CrabsSeen, int? Expected)
{
    public bool IsAnomaly => Outcome == "Anomaly" || CrabsSeen == 0 || (Expected is { } expected && CrabsSeen < expected);
}

/// <summary>ValidVisitAt: lần thăm đạt mới nhất. BlockingAnomaly: bất thường còn đang chặn mốc.</summary>
public sealed record MidCycleReportResult(DateTimeOffset? ValidVisitAt, MidCycleVisit? BlockingAnomaly)
{
    public bool Satisfied => ValidVisitAt is not null && BlockingAnomaly is null;
}

/// <summary>
/// Luật chọn biên bản giữa vụ, dùng chung cho cổng giải ngân và lịch thăm trại để hai nơi không lệch nhau (BR-233).
/// Biên bản kiểm thực địa đầu vào (RemoteVerify) không được tính.
/// </summary>
public static class MidCycleReportRule
{
    public static async Task<IReadOnlyList<MidCycleVisit>> LoadAsync(AppDbContext db, long batchId, CancellationToken ct)
        => (await db.SiteVisitReports.AsNoTracking()
                .Where(r => r.BatchId == batchId && (r.VisitPurpose == "MidCycle" || (r.VisitPurpose == null && r.SiteVisitReceiptId == null)))
                .Select(r => new { r.ReportNo, r.VisitedAt, r.CreatedAt, r.VisitOutcome, r.CrabsSeen, r.ExpectedOccupiedBoxesCount })
                .ToListAsync(ct))
            .Select(r => new MidCycleVisit(r.ReportNo, r.VisitedAt, r.CreatedAt, r.VisitOutcome, r.CrabsSeen, r.ExpectedOccupiedBoxesCount))
            .ToList();

    public static MidCycleReportResult Evaluate(IReadOnlyList<MidCycleVisit> visits, DateTimeOffset visitedAfter)
    {
        var latestAnomaly = visits.Where(v => v.IsAnomaly).OrderByDescending(v => v.VisitedAt).FirstOrDefault();
        var valid = visits
            .Where(v => (v.Outcome is null or "Normal") && !v.IsAnomaly && v.VisitedAt >= visitedAfter && v.CreatedAt >= visitedAfter)
            .Select(v => (DateTimeOffset?)v.VisitedAt)
            .Max();
        var blocks = latestAnomaly is not null && latestAnomaly.VisitedAt >= (valid ?? visitedAfter);
        return new MidCycleReportResult(valid, blocks ? latestAnomaly : null);
    }
}
