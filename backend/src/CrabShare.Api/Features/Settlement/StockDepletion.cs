using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

/// <summary>
/// Lô không còn con nào sống thì dừng nuôi rồi đối soát, không biểu quyết bán. Không tạo doanh thu và không giả thành thanh lý đã thông
/// qua; Lô chỉ sang chờ quyết toán khi đủ điều kiện như mọi Lô đóng vì không còn cua.
/// </summary>
public sealed class StockDepletion(AppDbContext db, IAuditLog audit, QcAssignmentService qc, OfftakeShortageService shortages,
    VoterEligibility voters, IAlertRaiser? alerts = null)
{
    public const string Reason = "NoLiveStock";
    private const string Note = "Lô không còn cua sống";
    private static readonly string[] Farming = ["Sourcing", "InProduction", "Harvesting"];

    public static bool Applies(Batch batch)
        => batch is { BatchMode: "P", HasHolding: true, StockDepletedAt: null } && Farming.Contains(batch.Status);

    /// <summary>Còn con nào chưa chết, chưa huỷ, chưa trả vựa không (kể cả con thả bù).</summary>
    public static Task<bool> HasLiveCrabAsync(AppDbContext db, long batchId, CancellationToken ct)
        => db.CrabUnits.AnyAsync(c => c.BatchId == batchId &&
            c.InventoryStatus != "Dead" && c.InventoryStatus != "Destroyed" && c.InventoryStatus != "Returned" && c.InventoryStatus != "Lost" &&
            !db.InventoryEvents.Any(e => e.CrabUnitId == c.CrabUnitId && e.EventType == "Died") &&
            !db.GradeDecisions.Any(d => d.CrabUnitId == c.CrabUnitId && d.IsCurrent && d.Status == "Rejected" && d.LiveStatus == "Dead"), ct);

    /// <summary>
    /// Gọi trong giao dịch đã khoá chuỗi audit và dòng Lô, sau khi đã chắc nhận cua xong và không còn con sống. Trả về người cần báo.
    /// </summary>
    public async Task<IReadOnlyCollection<long>> CloseAsync(Batch batch, int dead, DateTimeOffset now, CancellationToken ct)
    {
        var previous = batch.Status;
        batch.Status = NoStockClosure.Status;
        batch.StockDepletedAt = batch.UpdatedAt = now;

        // Phiếu đang mở không còn gì để quyết: huỷ, giữ nguyên các lá phiếu đã bầu.
        var open = await db.CollectiveDecisions.Where(d => d.BatchId == batch.BatchId && d.Status == "Open").ToListAsync(ct);
        foreach (var d in open)
        {
            d.Status = "Cancelled";
            d.CloseReason = Reason;
            d.DecidedAt = now;
            if (d.DecisionKind == "EarlyLiquidation") d.DeadAtClose = dead;
        }

        var stopped = await FarmStop.StopMilestonesAsync(db, batch.BatchId, now, ct);
        var instructions = await FarmStop.CancelUnsentDisbursementsAsync(db, batch.BatchId, Note, now, ct);
        var orders = await FarmStop.CancelUnpaidPreordersAsync(db, batch.BatchId, Note, now, ct);
        var holding = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);
        if (holding is not null) holding.Status = "Closed";

        // Phân bổ còn treo trên con đã chết phải nhả trước khi tính phần thiếu của đơn bao tiêu.
        var held = await db.InventoryAllocations.Where(a => a.BatchId == batch.BatchId && a.ReleasedAt == null && a.Status == "Active")
            .ToListAsync(ct);
        foreach (var a in held) { a.Status = "Released"; a.ReleasedAt = now; a.ReleaseReason = Note; }

        var tasks = await db.QcAssignments.Where(a => a.BatchId == batch.BatchId && a.CompletedAt == null &&
                (a.AssignmentKind == QcAssignmentKinds.IncomingInspection || a.AssignmentKind == QcAssignmentKinds.SecondReview))
            .ToListAsync(ct);
        foreach (var task in tasks) { task.Status = "Cancelled"; task.CompletedAt = now; }
        await db.SaveChangesAsync(ct);
        await qc.CompleteAsync(QcAssignmentKinds.GradingSession, "Batch", batch.BatchId, ct);

        // Đơn bao tiêu: phần chưa giao được huỷ và hoàn đúng phần cọc chưa dùng theo sổ cọc, không tịch thu.
        var shortageLines = await shortages.EvaluateBatchInTxAsync(batch.BatchId, ct);

        if (alerts is not null)
            await alerts.RaiseAsync(batch.BatchId, AlertType.SurvivalVote, AlertSeverity.High,
                $"Lô {batch.BatchCode} không còn cua sống: đã dừng nuôi, dừng đợt chưa chi và lập hoàn cọc phần chưa giao. Cần đối soát nợ vựa và tiền đã giải ngân.",
                TimeSpan.FromHours(24), ct);
        await audit.WriteAsync("batch", batch.BatchId, "close_stock_depleted", new { status = previous },
            new
            {
                batch.Status, batch.BatchCode, dead,
                cancelledDecisions = open.Select(d => d.DecisionNo),
                stoppedMilestones = stopped.Select(t => t.TrancheNo),
                cancelledInstructions = instructions.Select(i => i.PaymentRecordId),
                cancelledPendingDepositOrders = orders.Select(o => o.OrderNo),
                shortageLines,
            }, now, ct);
        return (await voters.SharesAsync(batch, ct)).Keys;
    }
}
