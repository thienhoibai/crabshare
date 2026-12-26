using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Holding;

/// <summary>
/// Quyết định 4A: cua đã duyệt hạng vẫn ở đúng hộp gốc; lượt ở hộp chỉ đóng khi con cua thật sự rời trại hoặc ra khỏi tồn
/// (xuất giao, bán ngoài đã giao, chết, tiêu huỷ, trả nguồn).
/// </summary>
public static class BoxLinks
{
    /// <summary>Lô lưu nuôi bán thật giữ cua trong hộp sau khi duyệt; Lô khác giữ cách cũ.</summary>
    public static bool KeptAfterGrading(Batch batch) => batch is { BatchMode: "P", HasHolding: true };

    /// <summary>Lượt ở hộp còn mở của cua đang nuôi chính thức. Loại cua đã chết, tiêu huỷ, trả nguồn, thất thoát, chờ xác minh, đã phân hạng hoặc giữ đơn (BR-145, BR-233).</summary>
    public static IQueryable<BoxAssignment> Culturing(AppDbContext db, long batchId)
        => db.BoxAssignments.AsNoTracking().Where(a => a.BatchId == batchId && a.LeftAt == null
            && db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && c.BatchId == batchId && c.InventoryStatus == "Holding"));

    /// <summary>Lượt ở hộp còn mở của cua còn tại trại (đang nuôi, đã phân hạng chờ bán, đã có đơn chờ giao). Dùng cho chăm sóc, nhật ký và cảnh báo sau phân hạng (3A).</summary>
    public static IQueryable<BoxAssignment> InFarmBoxes(AppDbContext db, long batchId)
        => db.BoxAssignments.AsNoTracking().Where(a => a.BatchId == batchId && a.LeftAt == null
            && db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && c.BatchId == batchId
                && (c.InventoryStatus == "Holding" || c.InventoryStatus == "Graded" || c.InventoryStatus == "Allocated")));

    /// <summary>Đóng lượt ở hộp còn mở của các con vừa rời trại. Gọi lại không đổi gì; người gọi tự lưu.</summary>
    public static async Task CloseAsync(AppDbContext db, IReadOnlyCollection<long> crabUnitIds, string leaveReason, DateTimeOffset at, CancellationToken ct)
    {
        if (crabUnitIds.Count == 0) return;
        foreach (var link in await db.BoxAssignments.Where(a => crabUnitIds.Contains(a.CrabUnitId) && a.LeftAt == null).ToListAsync(ct))
        {
            link.LeftAt = at < link.AssignedAt ? link.AssignedAt : at;
            link.LeaveReason = leaveReason;
        }
    }
}
