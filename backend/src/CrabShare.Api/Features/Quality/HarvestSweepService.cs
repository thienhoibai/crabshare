using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Việc định kỳ của buổi thu hoạch: lập lịch trước 48 giờ và nhắc theo mốc. Mỗi Lô một giao dịch dưới khoá kiểm toán nên hai tiến
/// trình cùng quét vẫn chỉ tạo một lịch, một phân công và một thông báo mỗi mốc.
/// </summary>
public sealed class HarvestSweepService(AppDbContext db, TimeProvider clock, IAuditLog audit, HarvestPlanner planner, HarvestOutbox outbox,
    ILogger<HarvestSweepService> log)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var due = HarvestQcRules.VnDay(clock.GetUtcNow() + HarvestQcRules.PlanLead).AddDays(1);
        var batchIds = await db.Batches.AsNoTracking()
            .Where(b => b.HasHolding && (b.Status == "Harvesting" || b.Status == "Liquidating" ||
                b.Status == "InProduction" && (db.HarvestVisits.Any(v => v.BatchId == b.BatchId) ||
                    db.HoldingOperations.Any(h => h.BatchId == b.BatchId && h.ExpectedEndDate <= due))))
            .Select(b => b.BatchId).ToListAsync(ct);
        foreach (var batchId in batchIds)
        {
            try
            {
                await db.InTransactionAsync(async () =>
                {
                    outbox.Clear();
                    await audit.LockAsync(ct);
                    await PlanAsync(batchId, ct);
                    return true;
                }, ct);
                await outbox.FlushAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Quét buổi thu hoạch Lô {BatchId} lỗi.", batchId);
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task PlanAsync(long batchId, CancellationToken ct)
    {
        var batch = await db.Batches.SingleAsync(b => b.BatchId == batchId, ct);
        var now = clock.GetUtcNow();
        var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batchId, ct);
        if (visit is null)
        {
            var expected = await db.HoldingOperations.Where(h => h.BatchId == batchId).Select(h => (DateOnly?)h.ExpectedEndDate).FirstOrDefaultAsync(ct);
            if (batch.Status == "InProduction")
            {
                if (expected is not { } day) return;
                var (date, slot) = HarvestPlanner.PickSlot(day, now);
                if (HarvestQcRules.SlotStart(date, slot) - now > HarvestQcRules.PlanLead) return;
                visit = await planner.EnsureVisitAsync(batch, date, slot, now, ct);
            }
            else
            {
                if (!await db.CrabUnits.AnyAsync(c => c.BatchId == batchId && c.InventoryStatus == "Holding", ct)) return;
                visit = await planner.EnsureVisitAsync(batch, HarvestQcRules.VnDay(now), null, now, ct);
            }
            await planner.AutoAssignAsync(batch, visit, ct);
            return;
        }
        if (await HarvestQcGate.CurrentAsync(db, batchId, ct) is null &&
            !await db.HarvestIncidents.AnyAsync(i => i.BatchId == batchId && i.Kind == HarvestIncidentKinds.NoConfirmedQc && i.Status == "Open", ct) &&
            await db.CrabUnits.AnyAsync(c => c.BatchId == batchId && c.InventoryStatus == "Holding", ct))
            await planner.AutoAssignAsync(batch, visit, ct);
    }
}

public sealed class HarvestQcJob(IServiceScopeFactory scopes, ILogger<HarvestQcJob> logger, IConfiguration config) : RecurringJob(scopes, logger, config)
{
    public const string EnabledKey = "Quality:HarvestQcJob:Enabled";
    private readonly bool enabled = config.GetValue(EnabledKey, true);
    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => enabled ? base.ExecuteAsync(stoppingToken) : Task.CompletedTask;

    protected override Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<HarvestSweepService>().RunAsync(ct);
}
