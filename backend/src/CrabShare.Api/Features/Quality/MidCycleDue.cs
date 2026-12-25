using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Mốc giữa vụ của một Lô, dùng chung cho điều phối lịch và nộp biên bản để hai nơi không tính lệch nhau (BR-233).
/// </summary>
/// <param name="Milestone">Đợt giải ngân giữa vụ; null khi Lô không có.</param>
/// <param name="HalfCycleAt">Nửa chu kỳ tính từ ngày thả chính thức; null khi chưa đủ dữ liệu.</param>
/// <param name="ReceiptPending">Mốc nhận cua (đợt liền trước) chưa giải ngân.</param>
/// <param name="EligibleAt">E: thời điểm sớm nhất được thăm; null khi mốc trước chưa giải ngân hoặc thiếu ngày hợp lệ.</param>
public sealed record MidCycleDue(DisbursementTranche? Milestone, DateTimeOffset? HalfCycleAt, bool ReceiptPending, DateTimeOffset? EligibleAt)
{
    public static async Task<MidCycleDue> LoadAsync(AppDbContext db, Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        var tranches = await db.DisbursementTranches.AsNoTracking().Where(t => t.BatchId == batch.BatchId).OrderBy(t => t.TrancheNo).ToListAsync(ct);
        var milestone = tranches.FirstOrDefault(t => t.MilestoneKind == "MidCycle");
        var previous = tranches.LastOrDefault(t => milestone is null ? t.MilestoneKind == "Receipt" : t.TrancheNo < milestone.TrancheNo);
        var stockedAt = await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: true, ct);
        var half = HoldingStartPolicy.ComputeMidCycleEligibleAt(stockedAt, batch.CycleDays);
        var pending = previous is not null && previous.Status != "Released";
        var usable = previous is null || (previous.ReleasedAt is { } releasedAt && releasedAt <= now);
        return new MidCycleDue(milestone, half, pending,
            half is null || pending || !usable ? null : MidCycleVisitPolicy.EligibleAt(stockedAt!.Value, batch.CycleDays, previous?.ReleasedAt));
    }
}
