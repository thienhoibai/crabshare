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
public sealed class GoodsReceiptTimeoutService(AppDbContext db, PlatformParameters parameters, IAlertRaiser alerts, TimeProvider clock, IServiceScopeFactory scopes, ILogger<GoodsReceiptTimeoutService> logger)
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

        var ids = openReceipts.Select(r => r.SupplyRecordId).ToList();
        var lastInspected = ids.Count == 0
            ? new Dictionary<long, DateTimeOffset>()
            : await db.QcInspections.AsNoTracking()
                .Where(i => i.GoodsReceiptId != null && ids.Contains(i.GoodsReceiptId.Value))
                .GroupBy(i => i.GoodsReceiptId!.Value)
                .Select(g => new { ReceiptId = g.Key, LastAt = g.Max(x => x.InspectedAt) })
                .ToDictionaryAsync(x => x.ReceiptId, x => x.LastAt, ct);

        var alerted = 0;
        var cursor = 0L;
        while (true)
        {
            var candidates = await (from po in db.ProcurementOrders.AsNoTracking()
                join batch in db.Batches on po.BatchId equals batch.BatchId
                where po.SupplyRecordId > cursor && po.InitialDeliveryDueAt != null &&
                    batch.Status == "Sourcing" && po.Status != "Received" && po.Status != "Cancelled"
                orderby po.SupplyRecordId select po.SupplyRecordId).Take(100).ToListAsync(ct);
            if (candidates.Count == 0) break;
            foreach (var id in candidates)
            {
                cursor = id;
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    if (await scope.ServiceProvider.GetRequiredService<SourcingService>().CheckInitialProcurementAsync(id, ct))
                        alerted++;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "Không thể kiểm tra hạn mua nguồn của PO {Id}", id);
                }
            }
        }
        var expiredProposals = await db.ProcurementOrders
            .Where(p => p.PendingScheduleStatus == "PendingQcResponse" && p.PendingScheduleExpiresAt != null && p.PendingScheduleExpiresAt <= now)
            .ToListAsync(ct);
        if (expiredProposals.Count > 0)
        {
            var expiredPoIds = expiredProposals.Select(p => p.SupplyRecordId).ToList();
            var expiredAssignments = await db.QcAssignments
                .Where(a => a.TargetType == "ProcurementOrderReschedule" && expiredPoIds.Contains(a.TargetId) && a.Status == "Assigned")
                .ToListAsync(ct);
            foreach (var a in expiredAssignments)
            {
                a.ResponseStatus = "TimedOut";
                a.RespondedAt = now;
                a.Status = "Cancelled";
                a.CompletedAt = now;
                a.ChangeReason = "Hết hạn xác nhận đề nghị đổi lịch trước giờ hẹn";
            }
            foreach (var po in expiredProposals)
            {
                po.PendingScheduleStatus = "Expired";
                po.PendingScheduleQcUserId = null;
                po.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
        }

        var overdueOrders = await db.ProcurementOrders
            .Where(p => p.SourcingTermsVersion == 2
                && (p.ShortageIncidentStatus == "WithinWindow" || p.ShortageIncidentStatus == "AdminLateApproved"))
            .ToListAsync(ct);
        overdueOrders = overdueOrders
            .Where(p =>
            {
                var effDue = SourcingService.ResolveEffectiveReplacementDueAt(p);
                return p.ShortageIncidentStatus == "AdminLateApproved"
                    ? effDue is null || effDue < now
                    : effDue is { } due && due < now;
            })
            .ToList();
        if (overdueOrders.Count > 0)
        {
            foreach (var po in overdueOrders)
            {
                var effectiveDue = SourcingService.ResolveEffectiveReplacementDueAt(po);
                var poReceipts = await (
                    from r in db.GoodsReceipts.AsNoTracking()
                    join l in db.SupplyLots.AsNoTracking() on r.SupplyLotId equals l.SupplyRecordId
                    where l.ProcurementOrderId == po.SupplyRecordId && r.Status != "Cancelled"
                    select new { r.Status, r.AcceptedCount, r.IsReplacementDelivery, r.VerifiedDeliveredAt }
                ).ToListAsync(ct);
                var completedAccepted = poReceipts.Where(r => r.Status == "Completed").Sum(r => r.AcceptedCount);
                var remainingShortage = Math.Max(0, po.Quantity - completedAccepted);
                var onTimePendingCovered = poReceipts
                    .Where(r => r.IsReplacementDelivery
                        && (r.Status is "Inspecting" or "PendingVerification" or "Flagged")
                        && effectiveDue is { } due
                        && r.VerifiedDeliveredAt is { } vd && vd <= due)
                    .Sum(r => r.AcceptedCount);
                if (remainingShortage > 0 && onTimePendingCovered >= remainingShortage)
                    continue;

                po.ShortageIncidentStatus = "Overdue";
                po.AdminCaseDueAt ??= now.AddHours(24);
                po.UpdatedAt = now;
                await alerts.RaiseAsync(
                    po.BatchId,
                    AlertType.MilestoneDelay,
                    AlertSeverity.High,
                    $"Đơn mua {po.PoNo} đã quá hạn giao bù {po.ReplacementWindowHours ?? 24} giờ; cần Admin xử lý cho giao muộn có căn cứ hoặc chuyển luồng sự cố.",
                    TimeSpan.FromHours(4),
                    ct);
                alerted++;
            }
            await db.SaveChangesAsync(ct);
        }

        // Nhắc & leo thang sự cố nhập thiếu quá hạn phản hồi Admin 24 giờ (không tự nhận đủ, không tự mở M1).
        var escalatedCases = await db.ProcurementOrders
            .Where(p => p.SourcingTermsVersion == 2
                && p.ShortageIncidentStatus == "Overdue"
                && p.AdminCaseDueAt != null
                && p.AdminCaseDueAt <= now
                && p.AdminCaseEscalatedAt == null)
            .ToListAsync(ct);
        if (escalatedCases.Count > 0)
        {
            foreach (var po in escalatedCases)
            {
                po.AdminCaseEscalatedAt = now;
                po.UpdatedAt = now;
                await alerts.RaiseAsync(
                    po.BatchId,
                    AlertType.MilestoneDelay,
                    AlertSeverity.High,
                    $"Sự cố nhập thiếu của đơn mua {po.PoNo} đã quá hạn Admin phản hồi 24 giờ. Cần xử lý ngay.",
                    TimeSpan.FromHours(4),
                    ct);
                alerted++;
            }
            await db.SaveChangesAsync(ct);
        }

        var todayVn = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var expiredAwaiting = await db.ProcurementOrders.AsNoTracking()
            .Where(p => p.SourcingTermsVersion == 2 && p.InitialDeliveryDueAt == null && p.Status == "AwaitingSchedule" && p.ExpectedDeliveryDate != null && p.ExpectedDeliveryDate < todayVn)
            .ToListAsync(ct);
        foreach (var expPo in expiredAwaiting)
        {
            await alerts.RaiseAsync(
                expPo.BatchId,
                AlertType.MilestoneDelay,
                AlertSeverity.High,
                $"Đơn mua {expPo.PoNo} đã quá ngày giao dự kiến ({expPo.ExpectedDeliveryDate:dd/MM/yyyy}) khi vẫn đang chờ đặt lịch; cần Trại giải trình dời lịch hoặc Admin xử lý.",
                TimeSpan.FromHours(12),
                ct);
            alerted++;
        }

        foreach (var r in openReceipts)
        {
            if (r.InspectionMode == "Remote" && r.Status == "PendingVerification")
            {
                if (r.RemoteReviewDueAt is { } due && now > due)
                {
                    await alerts.RaiseAsync(
                        r.BatchId,
                        AlertType.MilestoneDelay,
                        AlertSeverity.High,
                        $"Phiếu kiểm từ xa {r.ReceiptNo} (đạt {r.AcceptedCount}/{r.DeclaredCount} con, loại {r.RejectedCount}) đã quá hạn SLA duyệt; cần Admin phân công lại QC hoặc xử lý.",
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
                        $"Phiếu nhận {r.ReceiptNo} mở quá {stuckHours} giờ (đạt {r.AcceptedCount}/{r.DeclaredCount} con, loại {r.RejectedCount}); Admin có thể phân công lại QC hoặc đóng phiếu.",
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
