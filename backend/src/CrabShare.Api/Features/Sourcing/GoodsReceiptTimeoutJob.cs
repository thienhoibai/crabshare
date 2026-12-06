using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>
/// Theo dõi các phiếu nhận hàng mở quá lâu chưa đóng hoặc quá hạn duyệt từ xa, phát cảnh báo để Admin / QC xử lý kịp thời.
/// </summary>
public sealed class GoodsReceiptTimeoutService(AppDbContext db, PlatformParameters parameters, IAlertRaiser alerts, TimeProvider clock)
{
    private const int DefaultStuckHours = 4;

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        int stuckHours;
        try { stuckHours = await parameters.GetIntAsync(ParamKeys.ReceiptStuckAlertHours, now, ct); }
        catch { stuckHours = DefaultStuckHours; }

        var stuckThreshold = TimeSpan.FromHours(stuckHours);
        var openReceipts = await (
            from r in db.GoodsReceipts.AsNoTracking()
            join l in db.SupplyLots.AsNoTracking() on r.SupplyLotId equals l.SupplyRecordId
            where r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"
            select new
            {
                r.SupplyRecordId,
                r.ReceiptNo,
                r.BatchId,
                r.Status,
                r.InspectionMode,
                r.ReceivedAt,
                r.RemoteReviewDueAt,
                r.AcceptedCount,
                r.RejectedCount,
                l.DeclaredCount,
            }
        ).ToListAsync(ct);

        if (openReceipts.Count == 0) return 0;

        var ids = openReceipts.Select(r => r.SupplyRecordId).ToList();
        var lastInspected = await db.QcInspections.AsNoTracking()
            .Where(i => i.GoodsReceiptId != null && ids.Contains(i.GoodsReceiptId.Value))
            .GroupBy(i => i.GoodsReceiptId!.Value)
            .Select(g => new { ReceiptId = g.Key, LastAt = g.Max(x => x.InspectedAt) })
            .ToDictionaryAsync(x => x.ReceiptId, x => x.LastAt, ct);

        var alerted = 0;
        foreach (var r in openReceipts)
        {
            var checkedCount = r.AcceptedCount + r.RejectedCount;
            if (r.InspectionMode == "Remote" && r.Status == "PendingVerification")
            {
                if (r.RemoteReviewDueAt is { } due && now > due)
                {
                    await alerts.RaiseAsync(
                        r.BatchId,
                        AlertType.MilestoneDelay,
                        AlertSeverity.High,
                        $"Phiếu kiểm từ xa {r.ReceiptNo} ({checkedCount}/{r.DeclaredCount} con) đã quá hạn SLA duyệt; cần Admin phân công lại QC hoặc xử lý.",
                        TimeSpan.FromHours(4),
                        ct);
                    alerted++;
                }
                continue;
            }

            if (r.Status is "Inspecting" or "Flagged")
            {
                var lastActivity = lastInspected.TryGetValue(r.SupplyRecordId, out var ts) && ts > r.ReceivedAt ? ts : r.ReceivedAt;
                if (now - lastActivity >= stuckThreshold)
                {
                    await alerts.RaiseAsync(
                        r.BatchId,
                        AlertType.MilestoneDelay,
                        AlertSeverity.High,
                        $"Phiếu nhận {r.ReceiptNo} mở quá {stuckHours} giờ ({checkedCount}/{r.DeclaredCount} con); Admin có thể phân công lại QC hoặc đóng phiếu.",
                        TimeSpan.FromHours(4),
                        ct);
                    alerted++;
                }
            }
        }

        return alerted;
    }
}

public sealed class GoodsReceiptTimeoutJob(IServiceScopeFactory scopes, ILogger<GoodsReceiptTimeoutJob> logger, IConfiguration config)
    : RecurringJob(scopes, logger, config)
{
    public const string EnabledKey = "Sourcing:ReceiptTimeoutJob:Enabled";
    private readonly bool enabled = config.GetValue(EnabledKey, true);
    protected override TimeSpan Interval => TimeSpan.FromMinutes(15);
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => enabled ? base.ExecuteAsync(stoppingToken) : Task.CompletedTask;
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<GoodsReceiptTimeoutService>().RunAsync(ct);
}
