using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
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
        await RemindAsync(ct);
        await FollowUpAsync(ct);
    }

    /// <summary>Quá hạn giải trình hoặc quá hạn xử lý hộp trống: đánh dấu và báo một lần, không tự kết luận mất, không trừ tiền.</summary>
    private async Task FollowUpAsync(CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            outbox.Clear();
            await audit.LockAsync(ct);
            var now = clock.GetUtcNow();
            var late = await db.HarvestIncidents.Where(i => i.Kind == HarvestIncidentKinds.MissingCrab &&
                (i.Status == "Open" || i.Status == "AwaitingDeathRecord") &&
                (i.ExplainedAt == null && i.ExplanationOverdueAt == null && i.ExplanationDueAt <= now || i.OverdueAt == null && i.DueAt <= now))
                .ToListAsync(ct);
            foreach (var incident in late)
            {
                var code = await db.Batches.Where(b => b.BatchId == incident.BatchId).Select(b => b.BatchCode).SingleAsync(ct);
                if (incident.ExplainedAt is null && incident.ExplanationOverdueAt is null && incident.ExplanationDueAt <= now)
                {
                    incident.ExplanationOverdueAt = now;
                    outbox.ToAdmins($"Chưa có giải trình hộp trống · Lô {code}", "Đã quá hạn người nuôi trả lời. Xử lý với chứng cứ hiện có.",
                        $"harvest:unexplained:{incident.HarvestIncidentId}", Infrastructure.Email.EmailTone.Warning);
                }
                if (incident.OverdueAt is null && incident.DueAt <= now)
                {
                    incident.OverdueAt = now;
                    outbox.ToAdmins($"Quá hạn xử lý hộp trống · Lô {code}", "Sự cố đã quá hạn kết luận, Lô chưa thể hoàn tất.",
                        $"harvest:overdue:{incident.HarvestIncidentId}", Infrastructure.Email.EmailTone.Danger);
                }
                incident.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        await outbox.FlushAsync(ct);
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
                // Lô đang thu hoạch hoặc thanh lý chưa có kế hoạch (dữ liệu trước bản này): lập buổi điều phối khẩn, không bắt đầu lại.
                if (!await HasCrabAsync(batchId, ct)) return;
                visit = await planner.EnsureVisitAsync(batch, HarvestQcRules.VnDay(now), null, now, ct);
            }
            // Buổi đang cân mà chưa có người: để Admin chọn, không tự đưa người lạ vào giữa chừng.
            if (batch.Status == "Harvesting" && await HarvestQcGate.CurrentAsync(db, batchId, ct) is null)
                await planner.OpenAsync(batch, visit, HarvestIncidentKinds.NoConfirmedQc, urgent: true,
                    "Lô đang thu hoạch nhưng chưa có người kiểm.", ct);
            else
                await planner.AutoAssignAsync(batch, visit, ct);
        }

        // Thanh lý sớm không chờ lịch đặt từ lúc còn nuôi: dời về hôm nay, điều phối khẩn. Admin đặt lại sau đó thì giữ.
        if (batch.Status == "Liquidating" && batch.HarvestStartedAt is null && visit.StartedAt is null && visit.SlotCode is not null &&
            visit.ScheduledDate != HarvestQcRules.VnDay(now) && batch.LiquidationStartedAt is { } since && visit.UpdatedAt < since)
        {
            var old = await planner.MoveAsync(batch, visit, HarvestQcRules.VnDay(now), null, null, "Lô chuyển sang thanh lý sớm", ct);
            await planner.AutoAssignAsync(batch, visit, ct, old?.QcUserId);
        }

        var current = await HarvestQcGate.CurrentAsync(db, batchId, ct);
        if (current is { ResponseStatus: "Pending", ResponseDueAt: { } due } && due < now) current = await ExpireAsync(batch, visit, current, ct);
        // Lịch đã dời ra xa thì tới mốc 48 giờ mới mời lại.
        var soon = visit.SlotCode is not { } next || HarvestQcRules.SlotStart(visit.ScheduledDate, next) - now <= HarvestQcRules.PlanLead;
        if (current is null && soon && await HasCrabAsync(batchId, ct) &&
            !await db.HarvestIncidents.AnyAsync(i => i.BatchId == batchId && i.Kind == HarvestIncidentKinds.NoConfirmedQc && i.Status == "Open", ct))
            current = await planner.AutoAssignAsync(batch, visit, ct);

        if (visit.StartedAt is null && batch.Status is "InProduction" or "Liquidating") await MilestonesAsync(batch, visit, current, now, ct);
    }

    private Task<bool> HasCrabAsync(long batchId, CancellationToken ct)
        => db.CrabUnits.AnyAsync(c => c.BatchId == batchId && c.InventoryStatus == "Holding", ct);

    /// <summary>Hết hạn trả lời: mời người khác nếu lượt do hệ thống mời; lời mời của Admin thì trả về cho Admin.</summary>
    private async Task<QcAssignment?> ExpireAsync(Batch batch, HarvestVisit visit, QcAssignment current, CancellationToken ct)
    {
        current.ResponseStatus = "TimedOut";
        await planner.ReleaseAsync(current, "Reassigned", "Hết hạn trả lời lịch", ct);
        outbox.ToQc(current.QcUserId, batch.BatchCode, $"Lời mời kiểm Lô {batch.BatchCode} đã hết hạn",
            "Lịch đã được chuyển cho người khác hoặc Quản trị viên.", $"harvest:timeout:{current.QcRecordId}", mail: false);
        if (current.AssignmentSource is QcResponsePolicy.SourceAutoSchedule or QcResponsePolicy.SourceAutoReassign)
            return await planner.AutoAssignAsync(batch, visit, ct);
        await planner.OpenAsync(batch, visit, HarvestIncidentKinds.NoConfirmedQc, urgent: true, "Người được mời khẩn không trả lời.", ct);
        return null;
    }

    private async Task MilestonesAsync(Batch batch, HarvestVisit visit, QcAssignment? current, DateTimeOffset now, CancellationToken ct)
    {
        var accepted = current?.ResponseStatus == "Accepted";
        var arrived = accepted && HarvestQcGate.ArrivedToday(current, now);
        DateTimeOffset? start = visit.SlotCode is { } slot ? HarvestQcRules.SlotStart(visit.ScheduledDate, slot) : null;
        DateTimeOffset? end = visit.SlotCode is { } code ? QcScheduleSlots.EndTimeVn(visit.ScheduledDate, code) : null;

        // Lịch tạo muộn thì chờ hết hạn trả lời của lời mời đầu tiên, trừ khi đã sát giờ hẹn; đã phải mời lại thì báo ngay.
        if (!accepted && start is { } s && now >= s - HarvestQcRules.UnconfirmedLead &&
            (current is null || current.AssignedAt < s - HarvestQcRules.UnconfirmedLead || now >= s - TimeSpan.FromHours(2) ||
                current.AssignmentSource == QcResponsePolicy.SourceAutoReassign))
            await planner.OpenAsync(batch, visit, HarvestIncidentKinds.NoConfirmedQc, now >= s - TimeSpan.FromHours(2),
                $"Chưa có người kiểm nhận lịch {QcScheduleSlots.Label(visit.SlotCode)} ngày {visit.ScheduledDate:dd/MM/yyyy}.", ct);

        if (accepted && start is { } t && now >= t - HarvestQcRules.ReminderLead && now < t && visit.NotifiedT60At is null)
        {
            visit.NotifiedT60At = now;
            var name = await db.AppUsers.Where(u => u.UserId == current!.QcUserId).Select(u => u.FullName).SingleAsync(ct);
            var where = visit.SiteName is null ? "" : $" tại {visit.SiteName}";
            var key = $"harvest:t60:{visit.HarvestVisitId}:{visit.ScheduleVersion}";
            outbox.ToQc(current!.QcUserId, batch.BatchCode, $"Sắp đến giờ kiểm Lô {batch.BatchCode}",
                $"Hẹn {QcScheduleSlots.Label(visit.SlotCode)} hôm nay{where}. Điểm danh trên web khi tới trại.", key);
            outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Sắp đến giờ thu hoạch Lô {batch.BatchCode}",
                $"Người kiểm {name} hẹn {QcScheduleSlots.Label(visit.SlotCode)} hôm nay{where}.", key);
            await db.SaveChangesAsync(ct);
        }

        if (accepted && !arrived)
        {
            var from = start ?? current!.RespondedAt ?? now;
            var acceptedAt = current!.RespondedAt ?? from;
            var pending = await db.HarvestIncidents.AnyAsync(i => i.BatchId == batch.BatchId && i.Kind == HarvestIncidentKinds.LocationCheck && i.Status == "Open", ct);
            if (HarvestQcRules.IsLate(now, from, acceptedAt) && visit.NotifiedT15At is null && (end is null || now <= end))
            {
                visit.NotifiedT15At = now;
                var key = $"harvest:t15:{visit.HarvestVisitId}:{visit.ScheduleVersion}";
                outbox.ToQc(current.QcUserId, batch.BatchCode, $"Bạn chưa điểm danh Lô {batch.BatchCode}",
                    "Đã quá giờ hẹn 15 phút. Điểm danh khi tới trại hoặc báo Quản trị viên.", key, Infrastructure.Email.EmailTone.Warning);
                outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Người kiểm chưa đến · Lô {batch.BatchCode}",
                    "Người kiểm chưa điểm danh. Hệ thống đang theo dõi; bạn có thể báo Quản trị viên trên trang Lô.", key,
                    Infrastructure.Email.EmailTone.Warning);
                await db.SaveChangesAsync(ct);
            }
            if (HarvestQcRules.IsNoShow(now, from, acceptedAt))
            {
                if (pending)
                    await planner.OpenAsync(batch, visit, HarvestIncidentKinds.LocationCheck, urgent: true, null, ct);
                else if (visit.WaitUntil is not { } wait || now >= wait)
                {
                    var incident = await planner.OpenAsync(batch, visit, HarvestIncidentKinds.QcNoShow, urgent: true,
                        "Người kiểm đã nhận lịch nhưng chưa điểm danh sau 30 phút.", ct);
                    if (visit.WaitUntil is not null) await RealertAsync(batch, visit, incident, now, ct);
                }
            }
        }

        if (end is { } last && now > last)
            await planner.OpenAsync(batch, visit, HarvestIncidentKinds.VisitMissed, urgent: true,
                "Đã qua khung hẹn mà chưa bắt đầu thu hoạch. Đổi lịch hoặc điều phối lại.", ct);
    }

    /// <summary>Hết hạn chờ Admin đã đặt mà người kiểm vẫn vắng: báo lại và đưa vào danh sách quá hạn.</summary>
    private async Task RealertAsync(Batch batch, HarvestVisit visit, HarvestIncident incident, DateTimeOffset now, CancellationToken ct)
    {
        var until = visit.WaitUntil!.Value;
        visit.WaitUntil = null;
        incident.AcknowledgedAt = null;
        incident.AcknowledgedBy = null;
        incident.ReminderCount = 0;
        incident.LastRemindedAt = now;
        incident.DueAt = until;
        incident.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        outbox.ToAdmins($"Quá hạn chờ người kiểm · Lô {batch.BatchCode}", "Đã tới giờ kiểm tra lại mà người kiểm chưa điểm danh.",
            $"harvest:wait-over:{incident.HarvestIncidentId}:{until.ToUnixTimeSeconds()}", Infrastructure.Email.EmailTone.Danger);
    }

    /// <summary>Sự cố khẩn chưa ai nhận: nhắc lại có giới hạn, không lặp vô tận.</summary>
    private async Task RemindAsync(CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            outbox.Clear();
            await audit.LockAsync(ct);
            var now = clock.GetUtcNow();
            var before = now - HarvestQcRules.AckRemindAfter;
            var waiting = await db.HarvestIncidents.Where(i => i.Status == "Open" && i.Severity == "Urgent" && i.AcknowledgedAt == null &&
                i.ReminderCount < HarvestQcRules.MaxAckReminders && (i.LastRemindedAt ?? i.OpenedAt) <= before).ToListAsync(ct);
            foreach (var incident in waiting)
            {
                var code = await db.Batches.Where(b => b.BatchId == incident.BatchId).Select(b => b.BatchCode).SingleAsync(ct);
                incident.ReminderCount++;
                incident.LastRemindedAt = now;
                incident.UpdatedAt = now;
                outbox.ToAdmins($"Nhắc: {HarvestIncidentKinds.Label(incident.Kind)} · Lô {code}", "Sự cố khẩn chưa có người nhận xử lý.",
                    $"harvest:remind:{incident.HarvestIncidentId}:{incident.ReminderCount}", Infrastructure.Email.EmailTone.Danger);
            }
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        await outbox.FlushAsync(ct);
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
