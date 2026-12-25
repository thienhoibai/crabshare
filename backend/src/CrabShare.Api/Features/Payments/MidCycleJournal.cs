using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>Kỳ nhật ký của mốc giữa vụ: một chỗ tính chung cho hồ sơ giải ngân và quyền ghi bù của hộ nuôi.</summary>
public static class MidCycleJournal
{
    /// <summary>Ngày cuối của kỳ, theo giờ Việt Nam: ngày liền trước mốc nửa chu kỳ, hoặc liền trước <paramref name="asOf"/> nếu gửi sớm hơn mốc.</summary>
    public static DateOnly LastDay(DateTimeOffset stockedAt, short cycleDays, DateTimeOffset asOf)
    {
        var mid = HoldingStartPolicy.ComputeMidCycleEligibleAt(stockedAt, cycleDays);
        return HoldingStartPolicy.ToVnDate(mid is { } m && m < asOf ? m : asOf).AddDays(-1);
    }

    /// <summary>Các ngày từ <paramref name="from"/> tới <paramref name="until"/> chưa có nhật ký.</summary>
    public static List<DateOnly> Missing(DateOnly from, DateOnly until, IReadOnlySet<DateOnly> logged)
    {
        var missing = new List<DateOnly>();
        for (var day = from; day <= until; day = day.AddDays(1))
            if (!logged.Contains(day))
                missing.Add(day);
        return missing;
    }

    /// <summary>
    /// Ngày cuối đã khép theo hồ sơ mốc giữa vụ của từng Lô có lưu nuôi; Lô chưa gửi mốc này thì không có trong kết quả.
    /// Tính theo giờ gửi đầu tiên, nên gửi lại hay duyệt trễ không khép thêm ngày nào.
    /// </summary>
    public static async Task<Dictionary<long, DateOnly>> ClosedThroughAsync(AppDbContext db, IReadOnlyCollection<long> batchIds, CancellationToken ct)
        => (await db.DisbursementTranches.AsNoTracking()
                .Where(t => batchIds.Contains(t.BatchId) && t.MilestoneKind == "MidCycle" && t.RequestedAt != null && t.Batch.HasHolding && t.Batch.StockedAt != null)
                .Select(t => new
                {
                    t.BatchId, StockedAt = t.Batch.StockedAt!.Value, t.Batch.CycleDays,
                    SubmittedAt = db.TrancheDossiers.Where(d => d.PaymentRecordId == t.PaymentRecordId).Min(d => (DateTimeOffset?)d.FirstSubmittedAt) ?? t.RequestedAt!.Value,
                }).ToListAsync(ct))
            .GroupBy(t => t.BatchId)
            .ToDictionary(g => g.Key, g => g.Max(t => LastDay(t.StockedAt, t.CycleDays, t.SubmittedAt)));
}
