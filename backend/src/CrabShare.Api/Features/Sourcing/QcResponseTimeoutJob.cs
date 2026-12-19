using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed record QcTimeoutSweepResult(int TimedOutProcessed, int ReassignedCount, int EscalatedCount, int RemindersSent);

internal sealed record TimeoutItemOutcome(
    bool Handled,
    long? ReplacementQcUserId,
    string BatchCode,
    string PoNo,
    string SlotLabel,
    DateOnly Date,
    int ExpectedCount,
    string Purpose);

/// <summary>
/// Xử lý hết hạn phản hồi lịch kiểm đầu vào (mỗi phút + quét bù khi khởi động):
/// ghi <c>TimedOut</c> tách riêng <c>Declined</c>, giải phóng khung giờ và tự phân lại tối đa 3 lượt hoặc báo Admin.
/// Cũng gửi tối đa 1 email nhắc giữa hạn theo giờ làm việc cho lời mời đang chờ.
/// </summary>
public sealed class QcResponseTimeoutService(
    AppDbContext db,
    IAuditLog audit,
    TimeProvider clock,
    SourcingService sourcing,
    PlatformParameters parameters,
    ILogger<QcResponseTimeoutService> logger,
    IWorkflowEmailNotifier? emailNotifier = null)
{
    private const int BatchSize = 50;

    public async Task<QcTimeoutSweepResult> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var timedOut = 0;
        var reassigned = 0;
        var escalated = 0;
        var reminders = 0;

        var dueIds = await db.QcAssignments.AsNoTracking()
            .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection
                        && a.TargetType == "ProcurementOrder"
                        && a.Status == "Assigned"
                        && a.ResponseStatus == "Pending"
                        && a.ResponseDueAt != null
                        && a.ResponseDueAt <= now)
            .OrderBy(a => a.ResponseDueAt)
            .ThenBy(a => a.QcRecordId)
            .Take(BatchSize)
            .Select(a => a.QcRecordId)
            .ToListAsync(ct);

        foreach (var assignmentId in dueIds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var outcome = await db.InTransactionAsync(async () =>
                {
                    await audit.LockAsync(ct);
                    var assignment = await db.QcAssignments
                        .SingleOrDefaultAsync(a => a.QcRecordId == assignmentId, ct);
                    if (assignment is null
                        || assignment.Status != "Assigned"
                        || assignment.ResponseStatus != "Pending"
                        || assignment.ResponseDueAt is not { } due
                        || now < due)
                    {
                        return new TimeoutItemOutcome(false, null, "", "", "", default, 0, "Initial");
                    }

                    var po = await db.ProcurementOrders
                        .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {assignment.TargetId}")
                        .SingleOrDefaultAsync(ct);
                    if (po is null
                        || po.Status is "Cancelled" or "Received" or "AwaitingSchedule"
                        || po.ShortageIncidentStatus == "InfeasibleEscalated")
                    {
                        assignment.Status = "Cancelled";
                        assignment.ResponseStatus = "TimedOut";
                        assignment.RespondedAt = now;
                        assignment.CompletedAt = now;
                        assignment.ChangeReason = "Đơn mua nguồn đã đóng khi quá hạn phản hồi";
                        await db.SaveChangesAsync(ct);
                        return new TimeoutItemOutcome(true, null, "", po?.PoNo ?? "", "", default, 0, "Initial");
                    }

                    var batch = await db.Batches
                        .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {po.BatchId}")
                        .SingleAsync(ct);
                    var hasOpenGr = await db.GoodsReceipts.AsNoTracking().AnyAsync(r =>
                        r.BatchId == batch.BatchId &&
                        (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
                    if (batch.Status is not ("Sourcing" or "InProduction") || hasOpenGr)
                    {
                        assignment.Status = "Cancelled";
                        assignment.ResponseStatus = "TimedOut";
                        assignment.RespondedAt = now;
                        assignment.CompletedAt = now;
                        assignment.ChangeReason = "Lô không còn ở trạng thái nhận lịch hoặc đang mở phiếu nhận";
                        await db.SaveChangesAsync(ct);
                        return new TimeoutItemOutcome(true, null, batch.BatchCode, po.PoNo, "", default, 0, "Initial");
                    }

                    var timeoutRes = await sourcing.HandleTimedOutPoAssignmentInTxAsync(po, batch, assignment, now, ct);
                    var purpose = assignment.SchedulePurpose ?? po.SchedulePurpose ?? "Initial";
                    return new TimeoutItemOutcome(timeoutRes.Handled, timeoutRes.ReplacementQcUserId, timeoutRes.BatchCode, po.PoNo,
                        timeoutRes.SlotLabel, timeoutRes.Date, timeoutRes.ExpectedCount, purpose);
                }, ct, IsolationLevel.Serializable);

                if (outcome.Handled)
                {
                    timedOut++;
                    if (outcome.ReplacementQcUserId is { } nextQcId)
                    {
                        reassigned++;
                        if (emailNotifier is not null && !string.IsNullOrEmpty(outcome.BatchCode))
                        {
                            var title = outcome.Purpose == "Replacement"
                                ? $"Lịch kiểm giao bù {outcome.PoNo}"
                                : $"Lịch kiểm đầu vào {outcome.PoNo}";
                            await emailNotifier.NotifyQcAssignedAsync(
                                nextQcId,
                                QcAssignmentKinds.IncomingInspection,
                                outcome.BatchCode,
                                title,
                                $"Ngày {outcome.Date:dd/MM/yyyy} · {outcome.SlotLabel} · Dự kiến {outcome.ExpectedCount:N0} con",
                                ct);
                        }
                    }
                    else if (!string.IsNullOrEmpty(outcome.BatchCode))
                    {
                        escalated++;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                logger.LogWarning(ex, "Lỗi xử lý quá hạn phản hồi lịch QC #{AssignmentId}", assignmentId);
            }
        }

        // Nhắc một lần giữa khoảng phản hồi nếu vẫn đang chờ (trong giờ làm việc).
        var slaSettings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        var reminderCandidates = await db.QcAssignments.AsNoTracking()
            .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection
                        && a.TargetType == "ProcurementOrder"
                        && a.Status == "Assigned"
                        && a.ResponseStatus == "Pending"
                        && a.ReminderSentAt == null
                        && a.ResponseDueAt != null
                        && a.ResponseDueAt > now
                        && a.ScheduledDate != null
                        && a.ScheduledSlotCode != null)
            .OrderBy(a => a.ResponseDueAt)
            .Take(BatchSize)
            .Select(a => new
            {
                a.QcRecordId,
                a.TargetId,
                a.QcUserId,
                a.BatchId,
                a.AssignedAt,
                ResponseDueAt = a.ResponseDueAt!.Value,
                ScheduledDate = a.ScheduledDate!.Value,
                ScheduledSlotCode = a.ScheduledSlotCode!,
                a.AssignmentSource,
            })
            .ToListAsync(ct);

        foreach (var cand in reminderCandidates)
        {
            ct.ThrowIfCancellationRequested();
            var isAdmin = cand.AssignmentSource is QcResponsePolicy.SourceAdminManual or QcResponsePolicy.SourceAdminUrgent;
            var businessMinutes = isAdmin
                ? 0
                : QcResponsePolicy.EvaluateAutoResponseWindow(cand.AssignedAt, cand.ScheduledDate, cand.ScheduledSlotCode, slaSettings).BusinessMinutesAllowed;
            var reminderAt = QcResponsePolicy.ComputeReminderAt(
                cand.AssignedAt,
                cand.ResponseDueAt,
                businessMinutes,
                slaSettings.BusinessStartHourVn,
                slaSettings.BusinessEndHourVn);
            if (reminderAt is null || now < reminderAt.Value)
                continue;

            try
            {
                var marked = await db.InTransactionAsync(async () =>
                {
                    await audit.LockAsync(ct);
                    var a = await db.QcAssignments.SingleOrDefaultAsync(x => x.QcRecordId == cand.QcRecordId, ct);
                    if (a is null
                        || a.Status != "Assigned"
                        || a.ResponseStatus != "Pending"
                        || a.ReminderSentAt != null
                        || a.ResponseDueAt is null
                        || now >= a.ResponseDueAt.Value)
                    {
                        return (Sent: false, BatchCode: "", PoNo: "");
                    }
                    a.ReminderSentAt = now;
                    await db.SaveChangesAsync(ct);
                    var poNo = await db.ProcurementOrders.AsNoTracking()
                        .Where(p => p.SupplyRecordId == a.TargetId).Select(p => p.PoNo).FirstOrDefaultAsync(ct) ?? "";
                    var batchCode = await db.Batches.AsNoTracking()
                        .Where(b => b.BatchId == a.BatchId).Select(b => b.BatchCode).FirstOrDefaultAsync(ct) ?? "";
                    return (Sent: true, BatchCode: batchCode, PoNo: poNo);
                }, ct, IsolationLevel.Serializable);

                if (marked.Sent)
                {
                    reminders++;
                    if (emailNotifier is not null && !string.IsNullOrEmpty(marked.BatchCode))
                    {
                        var dueVn = cand.ResponseDueAt.ToOffset(QcResponsePolicy.VietnamOffset);
                        await emailNotifier.NotifyQcAssignedAsync(
                            cand.QcUserId,
                            QcAssignmentKinds.IncomingInspection,
                            marked.BatchCode,
                            $"[Nhắc phản hồi] Lịch kiểm {marked.PoNo}",
                            $"Vui lòng xác nhận trước {dueVn:HH:mm dd/MM/yyyy} để giữ lịch kiểm {cand.ScheduledDate:dd/MM/yyyy} ({QcScheduleSlots.Label(cand.ScheduledSlotCode)}).",
                            ct);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                logger.LogWarning(ex, "Lỗi gửi nhắc phản hồi lịch QC #{AssignmentId}", cand.QcRecordId);
            }
        }

        return new QcTimeoutSweepResult(timedOut, reassigned, escalated, reminders);
    }
}

/// <summary>Tác vụ nền chạy mỗi phút kiểm tra quá hạn phản hồi lịch QC và quét bù ngay khi khởi động.</summary>
public sealed class QcResponseTimeoutJob(
    IServiceScopeFactory scopes,
    IConfiguration config,
    ILogger<QcResponseTimeoutJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Sourcing:QcResponseTimeoutJob:Enabled", true))
            return;

        // Quét bù ngay khi khởi động sau khoảng khởi tạo ngắn để xử lý các lịch bị quá hạn lúc restart.
        await SweepSafelyAsync(stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await SweepSafelyAsync(stoppingToken);
    }

    private async Task SweepSafelyAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var res = await scope.ServiceProvider.GetRequiredService<QcResponseTimeoutService>().RunAsync(ct);
            if (res.TimedOutProcessed > 0 || res.RemindersSent > 0)
            {
                logger.LogInformation(
                    "Quét hạn phản hồi QC: quá hạn={TimedOut}, phân lại={Reassigned}, chuyển Admin={Escalated}, nhắc giữa hạn={Reminders}",
                    res.TimedOutProcessed, res.ReassignedCount, res.EscalatedCount, res.RemindersSent);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Lượt quét quá hạn phản hồi lịch QC gặp lỗi.");
        }
    }
}
