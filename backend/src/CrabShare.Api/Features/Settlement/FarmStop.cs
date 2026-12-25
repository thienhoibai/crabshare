using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

/// <summary>
/// Những việc phải làm khi Lô ngừng nuôi, dùng chung cho thanh lý sớm được thông qua và Lô không còn cua sống. Người gọi giữ giao dịch
/// và tự ghi xuống CSDL.
/// </summary>
internal static class FarmStop
{
    public static async Task<List<DisbursementTranche>> StopMilestonesAsync(AppDbContext db, long batchId, DateTimeOffset now, CancellationToken ct)
    {
        var stopped = await db.DisbursementTranches.Where(t => t.BatchId == batchId &&
                (t.Status == "Planned" || t.Status == "Requested" || t.Status == "NeedsExplanation"))
            .ToListAsync(ct);
        foreach (var t in stopped) { t.Status = "Stopped"; t.UpdatedAt = now; }
        return stopped;
    }

    /// <summary>
    /// Chỉ huỷ lệnh chi chưa gửi ngân hàng; lệnh đã gửi vẫn tính là đã chi. Tiền cua của nhà cung cấp không huỷ: QC đã nhận hàng thì phải trả,
    /// Lô dừng nuôi sau đó không phải lỗi của họ.
    /// </summary>
    public static async Task<List<PaymentInstruction>> CancelUnsentDisbursementsAsync(
        AppDbContext db, long batchId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var unsent = await db.PaymentInstructions
            .Where(i => i.BatchAccount.BatchId == batchId && i.InstructionType == "Disbursement" && i.Status == "Created" && i.ProcurementOrderId == null)
            .ToListAsync(ct);
        foreach (var i in unsent)
        {
            i.Status = "Cancelled";
            i.CancelledAt = now;
            i.CancelReason = reason;
            i.UpdatedAt = now;
        }
        return unsent;
    }

    /// <summary>Huỷ các đơn đặt trước chưa đặt cọc và nhả cua đang giữ; đơn đã cọc hoặc đã xác nhận giữ nguyên.</summary>
    public static async Task<List<SalesOrder>> CancelUnpaidPreordersAsync(
        AppDbContext db, long batchId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var unpaid = await db.SalesOrders
            .Where(o => o.BatchId == batchId && o.Status == PreorderStatus.PendingDeposit)
            .ToListAsync(ct);
        foreach (var order in unpaid)
        {
            order.Status = PreorderStatus.Cancelled;
            order.CancelledAt = order.UpdatedAt = now;
            order.CancelReason = reason;
            var held = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.ReleasedAt == null).ToListAsync(ct);
            foreach (var alloc in held)
            {
                alloc.Status = "Released";
                alloc.ReleasedAt = now;
                alloc.ReleaseReason = reason;
                var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == alloc.CrabUnitId, ct);
                if (crab.InventoryStatus == "Allocated") { crab.InventoryStatus = "Graded"; crab.UpdatedAt = now; }
            }
            await db.PaymentRequests.Where(r => r.OrderId == order.OrderId && r.Status == "Pending")
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "Cancelled").SetProperty(r => r.UpdatedAt, now), ct);
        }
        return unpaid;
    }
}
