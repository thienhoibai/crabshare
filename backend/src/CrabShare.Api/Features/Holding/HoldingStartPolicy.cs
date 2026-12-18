using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Holding;

/// <summary>
/// Chính sách thống nhất về thời điểm bắt đầu lưu nuôi T0 (lần thả con đầu tiên có Reason = 'Stock')
/// và mốc thời gian giữa vụ MidCycleEligibleAt = T0 + CycleDays × 12 giờ.
/// </summary>
public static class HoldingStartPolicy
{
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static DateOnly ToVnDate(DateTimeOffset value)
        => DateOnly.FromDateTime(value.ToOffset(VietnamOffset).DateTime);

    public static DateTimeOffset? ComputeMidCycleEligibleAt(DateTimeOffset? stockedAt, short cycleDays)
        => stockedAt is { } t0 && cycleDays > 0
            ? t0 + TimeSpan.FromHours(cycleDays * 12.0)
            : null;

    /// <summary>
    /// Tính T0 thực tế từ các lượt xếp hộp ban đầu (Reason = 'Stock') không thuộc con đã trả vựa.
    /// Khi officialOnly = true, chỉ tính các con đã nghiệm thu hợp lệ (loại PendingVerification).
    /// </summary>
    public static Task<DateTimeOffset?> GetAuthoritativeStockedAtAsync(
        AppDbContext db, long batchId, bool officialOnly, CancellationToken ct)
    {
        return (
            from a in db.BoxAssignments.AsNoTracking()
            join c in db.CrabUnits.AsNoTracking() on a.CrabUnitId equals c.CrabUnitId
            where a.BatchId == batchId
                && a.Reason == "Stock"
                && a.LeaveReason != "Returned"
                && c.InventoryStatus != "Returned"
                && (!officialOnly || c.InventoryStatus != "PendingVerification")
            select (DateTimeOffset?)a.AssignedAt
        ).MinAsync(ct);
    }

    /// <summary>
    /// Khởi tạo hoặc đồng bộ đợt lưu nuôi khi xếp con cua đầu tiên vào hộp (Reason = 'Stock').
    /// Giữ nguyên T0 ban đầu khi chuyển hộp, thả bù hoặc con đầu chết sau nghiệm thu.
    /// Phải gọi trong transaction đã khoá dòng dbo.batch để hai thao tác đồng thời chỉ tạo một đợt nuôi.
    /// </summary>
    public static async Task<(bool StartedHolding, DateTimeOffset? BeforeStockedAt, string BeforeStatus)> EnsureStartedOnStockBoxAsync(
        AppDbContext db, Batch batch, DateTimeOffset assignedAt, long actorId, CancellationToken ct)
    {
        var beforeStockedAt = batch.StockedAt;
        var beforeStatus = batch.Status;
        var op = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);

        if (op is null)
        {
            db.HoldingOperations.Add(new HoldingOperation
            {
                HoldingCode = Codes.New("HO", 10),
                BatchId = batch.BatchId,
                Method = "Nuôi từng con trong hộp RAS",
                StockedAt = assignedAt,
                ExpectedEndDate = ToVnDate(assignedAt).AddDays(batch.CycleDays),
                ResponsibleUserId = actorId,
                Status = "Active",
                CreatedAt = assignedAt,
            });
            batch.Status = "InProduction";
            batch.StockedAt = assignedAt;
            batch.UpdatedAt = assignedAt;
            return (true, beforeStockedAt, beforeStatus);
        }

        if (batch.StockedAt is null || assignedAt < batch.StockedAt)
        {
            var effectiveT0 = await GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: false, ct);
            var resolvedT0 = effectiveT0 is { } min && min < assignedAt ? min : assignedAt;
            op.StockedAt = resolvedT0;
            op.ExpectedEndDate = ToVnDate(resolvedT0).AddDays(batch.CycleDays);
            op.Status = "Active";
            var wasSourcing = batch.Status == "Sourcing";
            batch.StockedAt = resolvedT0;
            if (wasSourcing) batch.Status = "InProduction";
            batch.UpdatedAt = assignedAt;
            return (wasSourcing, beforeStockedAt, beforeStatus);
        }

        return (false, beforeStockedAt, beforeStatus);
    }

    /// <summary>
    /// Sau khi QC từ chối (trả vựa) các con xếp tạm PendingVerification, cập nhật lại T0 theo các con
    /// không bị trả còn lại; nếu không còn con hợp lệ nào thì gỡ T0 tạm và trả Lô về Sourcing.
    /// Lưu thay đổi BoxAssignment/CrabUnit trước khi gọi hàm này để truy vấn DB thấy trạng thái Returned mới nhất.
    /// </summary>
    public static async Task ReconcileAfterProvisionalRejectAsync(
        AppDbContext db, Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (!batch.HasHolding) return;
        var remainingT0 = await GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: false, ct);
        var op = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);

        if (remainingT0 is { } nextT0)
        {
            batch.StockedAt = nextT0;
            batch.UpdatedAt = now;
            if (op is not null)
            {
                op.StockedAt = nextT0;
                op.ExpectedEndDate = ToVnDate(nextT0).AddDays(batch.CycleDays);
            }
            return;
        }

        batch.StockedAt = null;
        if (batch.Status == "InProduction")
            batch.Status = "Sourcing";
        batch.UpdatedAt = now;

        if (op is not null
            && !await db.Devices.AnyAsync(d => d.ScopeHoldingId == op.BatchRecordId, ct)
            && !await db.HoldingScheduleChanges.AnyAsync(s => s.BatchId == batch.BatchId, ct))
        {
            db.HoldingOperations.Remove(op);
        }
    }
}
