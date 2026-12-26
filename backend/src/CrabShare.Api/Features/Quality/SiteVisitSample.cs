using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>Các hộp QC phải kiểm trong một lần thăm trại; Recheck là phần phải kiểm lại vì lần trước không thấy cua.</summary>
public sealed record SiteVisitBoxes(IReadOnlyList<string> Required, IReadOnlyList<string> Recheck, int EligibleLiveBoxCount);

/// <summary>
/// Chọn hộp cho QC thăm trại giữa vụ: 20% số hộp đang nuôi, tối thiểu 5 hộp, lô ít hơn thì kiểm hết. Hộp do hệ thống bốc theo
/// chuỗi ngẫu nhiên của lần phân công, nên trại và QC không tự chọn được hộp đẹp. Con cua lần trước không thấy luôn phải kiểm lại,
/// kể cả khi trại đã ghi chuyển nó sang hộp khác.
/// </summary>
public static class SiteVisitSample
{
    public const int MinBoxes = 5;
    public const int Percent = 20;

    public static string NewSeed() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static int Size(int occupied) => Math.Min(occupied, Math.Max(MinBoxes, (occupied * Percent + 99) / 100));

    /// <summary>
    /// Xếp hạng hộp theo SHA-256 của chuỗi ngẫu nhiên và mã hộp rồi lấy từ trên xuống: cùng chuỗi thì luôn ra cùng hộp,
    /// và khi một hộp vừa trống thì chỉ hộp đó bị thay.
    /// </summary>
    public static IReadOnlyList<long> Pick(string seed, IReadOnlyCollection<long> occupiedSlotIds, IReadOnlyCollection<long> recheckSlotIds)
    {
        var recheck = occupiedSlotIds.Intersect(recheckSlotIds).ToList();
        var fill = Math.Max(0, Size(occupiedSlotIds.Count) - recheck.Count);
        return [.. recheck, .. occupiedSlotIds.Except(recheck).OrderBy(id => Rank(seed, id), StringComparer.Ordinal).Take(fill)];
    }

    /// <summary>Thăm trại để xác minh phiếu nhập từ xa, không phải buổi kiểm giữa vụ.</summary>
    public static bool IsRemoteVerify(string targetType, string? schedulePurpose, long? linkedReceiptId)
        => targetType == "GoodsReceipt" || schedulePurpose == "RemoteVerify" || linkedReceiptId is not null;

    /// <summary>Hộp phải kiểm của một việc thăm trại đang mở; null khi việc đó không cần chọn hộp.</summary>
    public static async Task<SiteVisitBoxes?> ForAssignmentAsync(AppDbContext db, long assignmentId, long batchId, string targetType, string? schedulePurpose,
        long? linkedReceiptId, string? seed, CancellationToken ct)
    {
        if (IsRemoteVerify(targetType, schedulePurpose, linkedReceiptId) || !await db.Batches.AnyAsync(b => b.BatchId == batchId && b.HasHolding, ct))
            return null;
        // Việc đã giao trước khi có quy tắc này chưa có chuỗi ngẫu nhiên: bốc theo mã việc để danh sách vẫn cố định.
        return await ForBatchAsync(db, batchId, seed ?? assignmentId.ToString(CultureInfo.InvariantCulture), ct);
    }

    private static async Task<SiteVisitBoxes> ForBatchAsync(AppDbContext db, long batchId, string seed, CancellationToken ct)
    {
        var occupied = await (
            from a in BoxLinks.Culturing(db, batchId)
            join s in db.PhysicalSlots.AsNoTracking() on a.SlotId equals s.SlotId
            select new { a.SlotId, a.CrabUnitId, s.SlotCode }).ToListAsync(ct);
        var missingCrabs = await MissingCrabsOfLastVisitAsync(db, batchId, ct);
        var occupiedSlotIds = occupied.Select(x => x.SlotId).ToHashSet();
        var recheck = occupied.Where(x => missingCrabs.Contains(x.CrabUnitId)).Select(x => x.SlotId).ToHashSet();
        var required = Pick(seed, occupiedSlotIds, recheck).ToHashSet();

        string[] CodesOf(HashSet<long> slotIds) =>
            [.. occupied.Where(x => slotIds.Contains(x.SlotId)).Select(x => x.SlotCode).Distinct().Order(StringComparer.Ordinal)];
        return new SiteVisitBoxes(CodesOf(required), CodesOf(recheck), occupiedSlotIds.Count);
    }

    /// <summary>Cua nằm trong các hộp lần thăm gần nhất không thấy cua. Biên bản không ghi rõ hộp nào thì tính mọi hộp của biên bản đó.</summary>
    private static async Task<HashSet<long>> MissingCrabsOfLastVisitAsync(AppDbContext db, long batchId, CancellationToken ct)
    {
        var last = await db.SiteVisitReports.AsNoTracking()
            .Where(r => r.BatchId == batchId && (r.VisitPurpose == "MidCycle" || (r.VisitPurpose == null && r.SiteVisitReceiptId == null)))
            .OrderByDescending(r => r.VisitedAt).ThenByDescending(r => r.QcRecordId)
            .Select(r => new { r.VisitedAt, r.VisitOutcome, r.CrabsSeen, r.ExpectedOccupiedBoxesCount, r.BoxCodes, r.MissingBoxCodes })
            .FirstOrDefaultAsync(ct);
        if (last is null || !(last.VisitOutcome == "Anomaly" || last.CrabsSeen == 0 || last.CrabsSeen < last.ExpectedOccupiedBoxesCount))
            return [];
        var codes = (last.MissingBoxCodes ?? last.BoxCodes).Split(',');
        return (await (
            from a in db.BoxAssignments.AsNoTracking()
            join s in db.PhysicalSlots.AsNoTracking() on a.SlotId equals s.SlotId
            where a.BatchId == batchId && codes.Contains(s.SlotCode) && a.AssignedAt <= last.VisitedAt && (a.LeftAt == null || a.LeftAt > last.VisitedAt)
            select a.CrabUnitId).ToListAsync(ct)).ToHashSet();
    }

    private static string Rank(string seed, long slotId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{seed}:{slotId}")));
}
