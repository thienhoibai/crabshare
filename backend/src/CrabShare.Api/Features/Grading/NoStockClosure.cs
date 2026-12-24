using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Grading;

public sealed class NoStockClosure(AppDbContext db, QcAssignmentService qc, IAuditLog audit)
{
    public const string Status = "ClosingNoStock";

    // Include a selling batch if QC subsequently rejects its last approved crab.
    public IQueryable<Batch> Candidates() => db.Batches.Where(b =>
        (b.Status == "Harvesting" || (!b.HasHolding && b.Status == "Sourcing") || b.Status == "Selling") &&
        (db.GradeDecisions.Any(d => d.BatchId == b.BatchId && d.IsCurrent && d.Status == "Rejected") ||
         db.CrabUnits.Any(c => c.BatchId == b.BatchId && c.InventoryStatus == "Lost")) &&
        !db.CrabUnits.Any(c => c.BatchId == b.BatchId && c.InventoryStatus != "Destroyed" && c.InventoryStatus != "Dead" &&
            c.InventoryStatus != "Returned" && c.InventoryStatus != "Lost") &&
        !db.GoodsReceipts.Any(r => r.BatchId == b.BatchId && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged")) &&
        !db.ProcurementOrders.Any(p => p.BatchId == b.BatchId && p.Status != "Received" && p.Status != "Cancelled"));

    // Call inside the writer's transaction, after acquiring the audit lock.
    public async Task<bool> TryCloseAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (!await Candidates().AnyAsync(b => b.BatchId == batch.BatchId, ct)) return false;
        var previous = batch.Status;
        batch.Status = Status;
        batch.UpdatedAt = now;
        var holding = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);
        if (holding is not null) holding.Status = "Closed";
        await db.SaveChangesAsync(ct);
        await qc.CompleteAsync(QcAssignmentKinds.GradingSession, "Batch", batch.BatchId, ct);
        await audit.WriteAsync("batch", batch.BatchId, "close_grading_no_stock", new { status = previous }, new { batch.Status }, now, ct);
        return true;
    }
}
