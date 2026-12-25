using System.Security.Cryptography;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Geography;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public static class VisitStates
{
    public const string Waiting = "Waiting";
    public const string Open = "Open";
    public const string NeedsAdmin = "NeedsAdmin";
    public const string Completed = "Completed";
    public const string Stopped = "Stopped";
}

public static class VisitReasons
{
    public const string WaitingReceiptMilestone = "WaitingReceiptMilestone";
    public const string DataError = "DataError";
    public const string SiteMissing = "SiteMissing";
    public const string SiteAmbiguous = "SiteAmbiguous";
    public const string SiteLocationMissing = "SiteLocationMissing";
    public const string SiteProvinceMissing = "SiteProvinceMissing";
    public const string NoEligibleQc = "NoEligibleQc";
    public const string NoFeasibleSlot = "NoFeasibleSlot";
    public const string WindowExpired = "WindowExpired";
    public const string AutoAssignOff = "AutoAssignOff";
    public const string Harvesting = "Harvesting";
    public const string Revoked = "Revoked";
    public const string Unscheduled = "Unscheduled";
    public const string ReportMissing = "ReportMissing";
    public const string Anomaly = "Anomaly";

    public static string? Describe(string? reason) => reason switch
    {
        WaitingReceiptMilestone => "Mốc nhận cua chưa giải ngân nên chưa tính được ngày thăm trại.",
        DataError => "Thiếu ngày thả cua chính thức, chu kỳ nuôi hoặc ngày giải ngân mốc nhận cua hợp lệ.",
        SiteMissing => "Hộ nuôi chưa khai địa điểm trại đang hoạt động.",
        SiteAmbiguous => "Hộ nuôi có nhiều trại và chưa rõ Lô nuôi ở trại nào; cần chọn trại mặc định.",
        SiteLocationMissing => "Địa điểm trại chưa có toạ độ để xác thực vị trí khi QC tới kiểm.",
        SiteProvinceMissing => "Địa điểm trại chưa có tỉnh/thành hợp lệ để lọc QC theo địa bàn.",
        NoEligibleQc => "Không còn QC phù hợp trong các khung giờ còn lại.",
        NoFeasibleSlot => "Không còn khung giờ nào đủ thời gian cho QC trả lời.",
        WindowExpired => "Đã quá 48 giờ kể từ mốc giữa vụ, hệ thống dừng tự tìm.",
        AutoAssignOff => "Tự động phân QC đang tắt, cần Admin bố trí.",
        Harvesting => "Lô đã bắt đầu thu hoạch mà chưa có biên bản giữa vụ.",
        Revoked => "Admin đã thu hồi lịch trước, chờ bố trí lại.",
        Unscheduled => "Việc thăm trại giao thủ công, chưa có khung giờ.",
        ReportMissing => "Đã quá giờ hẹn mà chưa có biên bản.",
        Anomaly => "Biên bản gần nhất ghi nhận bất thường, cần xem xét và yêu cầu kiểm lại.",
        _ => null,
    };
}

public static class VisitAlertKinds
{
    public const string NoConfirmedQc = "NoConfirmedQc";
    public const string ReceiptPending = "ReceiptPending";
    public const string DataError = "DataError";
    public const string Anomaly = "Anomaly";
    public const string ReportMissing = "ReportMissing";
}

/// <summary>
/// Điều phối lịch thăm trại giữa vụ của Lô một nhà cung cấp (BR-017, BR-233): tự mời QC từ 48 giờ trước mốc, thay người khi từ chối
/// hoặc quá hạn, cảnh báo và chuyển Admin. Tác vụ nền, QC trả lời, Admin thao tác và thay đổi của Lô đều đi qua
/// <see cref="ReconcileAsync"/> nên chỉ có một nơi quyết định trạng thái. Có lịch không có nghĩa là đủ điều kiện giải ngân.
/// </summary>
public sealed partial class MidCycleVisitScheduler(
    AppDbContext db, IAuditLog audit, TimeProvider clock, ICurrentUser me, QcAssignmentService qc,
    PlatformParameters parameters, QcNotices notices, ILogger<MidCycleVisitScheduler> log)
{
    /// <summary>Chưa có QC xác nhận trong khoảng này trước mốc thì cảnh báo sớm Admin.</summary>
    public static readonly TimeSpan EarlyWarning = TimeSpan.FromHours(24);

    private const int MaxRetries = 3;
    private static readonly string[] OpenMilestone = ["Planned", "Requested", "NeedsExplanation"];

    /// <summary>Quét mọi Lô cần theo dõi; lỗi một Lô không chặn Lô khác.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var batchId in await DueBatchesAsync(ct))
        {
            try { await SweepBatchAsync(batchId, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { log.LogError(ex, "Điều phối lịch thăm trại Lô #{BatchId} lỗi, sẽ thử lại lượt sau", batchId); }
        }
        await notices.SendPendingAsync(ct);
    }

    /// <summary>Một lượt quét của job cho một Lô: đánh giá lại trong giao dịch riêng rồi gửi email còn chờ.</summary>
    public async Task SweepBatchAsync(long batchId, CancellationToken ct)
    {
        await ReconcileInTransactionAsync(batchId, ct);
        await notices.SendPendingAsync(ct, batchId);
    }

    /// <summary>Đánh giá lại một Lô ngay sau thao tác của người dùng; email gửi ở nền.</summary>
    public async Task ReconcileBatchAsync(long batchId, CancellationToken ct)
    {
        await ReconcileInTransactionAsync(batchId, ct);
        notices.SendSoon(batchId);
    }

    private Task<bool> ReconcileInTransactionAsync(long batchId, CancellationToken ct) => InLockedTransactionAsync(async () =>
    {
        await ReconcileAsync(batchId, ct);
        return true;
    }, ct);

    /// <summary>Khoá chuỗi audit trước mọi lần đọc; đụng khoá duy nhất thì đọc lại và làm lại có giới hạn.</summary>
    private async Task<T> InLockedTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await db.InTransactionAsync(async () =>
                {
                    await audit.LockAsync(ct);
                    return await work();
                }, ct);
            }
            catch (DbUpdateException ex) when (attempt < MaxRetries && ex is not DbUpdateConcurrencyException)
            {
                log.LogInformation(ex, "Lịch thăm trại đụng khoá, làm lại lần {Attempt}", attempt + 1);
            }
        }
    }

    private async Task<List<long>> DueBatchesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var lead = MidCycleVisitPolicy.LeadTime.TotalHours;
        var waiting = db.Batches.AsNoTracking()
            .Where(b => b.BatchMode == "P" && b.HasHolding && b.SourcingPolicy == "CreditA1" && (b.Status == "InProduction" || b.Status == "Harvesting")
                && db.DisbursementTranches.Any(t => t.BatchId == b.BatchId && t.MilestoneKind == "MidCycle" && OpenMilestone.Contains(t.Status))
                && (b.StockedAt == null || b.StockedAt.Value.AddHours(b.CycleDays * 12.0 - lead) <= now))
            .Select(b => b.BatchId);
        // Lịch đã phát và vòng còn dở vẫn phải theo dõi kể cả khi Lô vừa đổi trạng thái.
        var unfinished = db.QcVisitDispatches.AsNoTracking()
            .Where(d => d.State != VisitStates.Completed && d.State != VisitStates.Stopped).Select(d => d.BatchId);
        return await waiting.Union(unfinished).OrderBy(id => id).ToListAsync(ct);
    }

    /// <summary>
    /// Đưa vòng thăm hiện tại của Lô về đúng trạng thái theo dữ liệu mới nhất. Gọi trong giao dịch đã khoá chuỗi audit.
    /// </summary>
    internal async Task ReconcileAsync(long batchId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchId == batchId, ct);
        if (batch is not { BatchMode: "P", HasHolding: true } || !batch.IsCreditA1()) return;
        var round = await CurrentRoundAsync(batchId, ct);
        var visit = await ActiveVisitAsync(batchId, ct);
        var midCycle = await MidCycleDue.LoadAsync(db, batch, now, ct);

        if (await StopReasonAsync(batch, midCycle.Milestone, ct) is { } stop)
        {
            if (round is null) return;
            if (visit is not null && IsScheduled(visit)) await CancelVisitAsync(batch, visit, stop, now, ct);
            await CloseAlertsAsync(round, "NotNeeded", now, ct);
            await MoveAsync(round, VisitStates.Stopped, null, null, now, ct);
            return;
        }

        if (midCycle.HalfCycleAt is not { } half)
        {
            // Mới chỉ có lượt thả tạm và chưa tới kỳ thì chưa phải lỗi dữ liệu.
            var provisional = HoldingStartPolicy.ComputeMidCycleEligibleAt(batch.StockedAt, batch.CycleDays);
            if (round is null && provisional is { } p && now < p - MidCycleVisitPolicy.LeadTime) return;
            await DataErrorAsync(batch, round ?? await OpenRoundAsync(batchId, 1, now, ct), now, ct);
            return;
        }
        if (round is null && visit is null && now < half - MidCycleVisitPolicy.LeadTime) return;
        round ??= await OpenRoundAsync(batchId, 1, now, ct);

        if (midCycle.ReceiptPending)
        {
            await WaitForReceiptAsync(batch, round, half, now, ct);
            return;
        }
        if (midCycle.EligibleAt is not { } due)
        {
            await DataErrorAsync(batch, round, now, ct);
            return;
        }
        await CloseAlertAsync(round, VisitAlertKinds.ReceiptPending, "Resolved", now, ct);
        await CloseAlertAsync(round, VisitAlertKinds.DataError, "Resolved", now, ct);

        // Vòng kiểm lại tính từ lúc Admin yêu cầu, không quay về mốc đã qua của vòng đầu.
        var eligibleAt = round.RoundNo > 1 && round.CreatedAt > due ? round.CreatedAt : due;
        round.EligibleAt = eligibleAt;

        var report = MidCycleReportRule.Evaluate(await MidCycleReportRule.LoadAsync(db, batchId, ct), due);
        if (report.Satisfied)
        {
            if (visit is not null && IsScheduled(visit)) await CancelVisitAsync(batch, visit, "Lô đã có biên bản giữa vụ hợp lệ", now, ct);
            await CloseAlertsAsync(round, "Reported", now, ct);
            await MoveAsync(round, VisitStates.Completed, null, null, now, ct);
            return;
        }
        if (report.BlockingAnomaly is { } anomaly && (round.RoundNo == 1 || anomaly.CreatedAt > round.CreatedAt))
        {
            await CloseAlertAsync(round, VisitAlertKinds.NoConfirmedQc, "Reported", now, ct);
            await CloseAlertAsync(round, VisitAlertKinds.ReportMissing, "Reported", now, ct);
            await MoveAsync(round, VisitStates.NeedsAdmin, VisitReasons.Anomaly, null, now, ct);
            await RaiseAsync(batch, round, VisitAlertKinds.Anomaly, "Normal", VisitReasons.Anomaly, $"Biên bản thăm trại có bất thường · Lô {batch.BatchCode}",
                $"Biên bản {anomaly.ReportNo} ghi nhận {anomaly.CrabsSeen}/{anomaly.Expected ?? anomaly.CrabsSeen} hộp có cua. Mốc giữa vụ đang bị chặn; xem biên bản rồi yêu cầu kiểm lại nếu cần.",
                now, ct);
            return;
        }

        visit = await MaintainVisitAsync(batch, round, visit, eligibleAt, now, ct);
        if (visit is null) visit = await SearchAsync(batch, round, eligibleAt, now, ct);
        await SyncMissingQcAlertAsync(batch, round, visit, eligibleAt, now, ct);
    }

    /// <summary>Lô hoặc mốc giữa vụ không còn cần thăm trại nữa; null khi vẫn cần.</summary>
    private async Task<string?> StopReasonAsync(Batch batch, DisbursementTranche? milestone, CancellationToken ct)
    {
        if (batch.Status is not ("InProduction" or "Harvesting")) return "Lô đã dừng nuôi hoặc đã đóng";
        if (milestone is null) return "Lô không có mốc giải ngân giữa vụ";
        if (milestone.Status == "Released") return "Mốc giữa vụ đã giải ngân";
        if (!OpenMilestone.Contains(milestone.Status)) return "Mốc giữa vụ đã bị dừng";
        var alive = await db.CrabUnits.AnyAsync(c => c.BatchId == batch.BatchId && c.InventoryStatus != "Dead" &&
            c.InventoryStatus != "Destroyed" && c.InventoryStatus != "Returned" && c.InventoryStatus != "Lost", ct);
        return alive || batch.StockedAt is null ? null : "Lô không còn cua sống";
    }

    /// <summary>Giữ, nhắc, kết thúc hoặc thu hồi lịch đang mở. Trả về lịch nếu còn hiệu lực.</summary>
    private async Task<QcAssignment?> MaintainVisitAsync(Batch batch, QcVisitDispatch round, QcAssignment? visit, DateTimeOffset eligibleAt,
        DateTimeOffset now, CancellationToken ct)
    {
        if (visit is null) return null;
        if (!IsScheduled(visit))
        {
            await MoveAsync(round, VisitStates.Open, VisitReasons.Unscheduled, visit, now, ct);
            return visit;
        }

        var start = QcScheduleSlots.StartTimeVn(visit.ScheduledDate!.Value, visit.ScheduledSlotCode)!.Value;
        var end = QcScheduleSlots.EndTimeVn(visit.ScheduledDate.Value, visit.ScheduledSlotCode)!.Value;
        var accepted = visit.ResponseStatus == "Accepted";
        if (!accepted && (now >= visit.ResponseDueAt || now >= start))
        {
            await EndVisitAsync(batch, visit, "TimedOut", null, "Quá hạn trả lời lịch thăm trại", null, now, ct);
            return null;
        }
        if (now < end)
        {
            if (start < eligibleAt)
            {
                await CancelVisitAsync(batch, visit, "Mốc thăm trại đã đổi, khung giờ cũ không còn hợp lệ", now, ct);
                return null;
            }
            if (!await IsStillAllowedAsync(visit, ct))
            {
                await CancelVisitAsync(batch, visit, "QC không còn đủ điều kiện kiểm Lô này", now, ct);
                return null;
            }
        }

        if (accepted && now >= end)
        {
            await MoveAsync(round, VisitStates.NeedsAdmin, VisitReasons.ReportMissing, visit, now, ct);
            await RaiseAsync(batch, round, VisitAlertKinds.ReportMissing, "Normal", VisitReasons.ReportMissing,
                $"Quá giờ, chưa có biên bản · Lô {batch.BatchCode}",
                $"QC {await NameAsync(visit.QcUserId, ct)} đã nhận lịch {Slot(visit)} nhưng chưa nộp biên bản. Liên hệ xác minh trước khi thay người.", now, ct);
            return visit;
        }
        if (!accepted) await RemindAsync(batch, visit, now, ct);
        await MoveAsync(round, VisitStates.Open, null, visit, now, ct);
        return visit;
    }

    /// <summary>Tìm QC cho khung hợp lệ sớm nhất. Hết phương án thì để vòng ở trạng thái chờ Admin kèm lý do.</summary>
    private async Task<QcAssignment?> SearchAsync(Batch batch, QcVisitDispatch round, DateTimeOffset eligibleAt, DateTimeOffset now, CancellationToken ct)
    {
        if (now < eligibleAt - MidCycleVisitPolicy.LeadTime)
        {
            await MoveAsync(round, VisitStates.Waiting, null, null, now, ct);
            return null;
        }
        // Admin vừa thu hồi thì chờ Admin quyết tiếp, không để hệ thống mời lại sau lưng.
        if (round is { State: VisitStates.NeedsAdmin, Reason: VisitReasons.Revoked }) return null;

        var (siteId, siteReason) = await ResolveSiteAsync(batch, ct);
        var history = await db.QcAssignments.AsNoTracking().Where(a => a.BatchId == batch.BatchId && a.ScheduleRoundKey == round.RoundKey)
            .OrderBy(a => a.QcRecordId).ToListAsync(ct);
        var recent = history.Where(a => round.SearchResetAt is not { } reset || a.AssignedAt >= reset).ToList();
        string? reason = siteReason;
        if (reason is null && batch.Status == "Harvesting" && !recent.Any(IsAdminSourced)) reason = VisitReasons.Harvesting;
        if (reason is null && await parameters.GetOrDefaultAsync(ParamKeys.MidCycleVisitAutoAssignEnabled, 0, ct: ct) != 1) reason = VisitReasons.AutoAssignOff;
        if (reason is null)
        {
            var sla = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
            var slots = CandidateSlots(recent, eligibleAt, now, sla);
            foreach (var slot in slots)
            {
                var invited = recent.Where(a => a.ScheduledDate == slot.Date && a.ScheduledSlotCode == slot.Code).ToList();
                if (invited.Count >= sla.AutoAssignMaxAttempts) continue;
                var exclude = invited.Concat(recent.Where(a => a.ResponseStatus == "TimedOut" || a.DeclineScope == "Visit")).Select(a => a.QcUserId).ToHashSet();
                var eligible = await qc.EligibleForSlotAsync(batch.BatchId, slot.Date, slot.Code, exclude, siteId, ct);
                if (eligible.Count == 0) continue;
                var source = history.Count == 0 ? QcResponsePolicy.SourceAutoSchedule : QcResponsePolicy.SourceAutoReassign;
                return await InviteAsync(batch, round, siteId!.Value, slot, Pick(eligible), invited.Count + 1, history.Count + 1, source, null, now, ct);
            }
            reason = now >= eligibleAt + MidCycleVisitPolicy.Grace ? VisitReasons.WindowExpired
                : slots.Count == 0 ? VisitReasons.NoFeasibleSlot
                : VisitReasons.NoEligibleQc;
        }
        await MoveAsync(round, VisitStates.NeedsAdmin, reason, null, now, ct);
        return null;
    }

    /// <summary>Khung Admin vừa chọn (kể cả đặt muộn) được thay QC trước, rồi mới tới các khung trong cửa sổ tự tìm.</summary>
    private static List<VisitSlot> CandidateSlots(List<QcAssignment> recent, DateTimeOffset eligibleAt, DateTimeOffset now, QcSlaSettings sla)
    {
        var slots = MidCycleVisitPolicy.AutoSlots(eligibleAt, now, sla).ToList();
        if (recent.LastOrDefault(IsAdminSourced) is { ScheduledDate: { } date, ScheduledSlotCode: { } code } &&
            MidCycleVisitPolicy.ManualSlot(date, code, eligibleAt, now, sla) is { Urgent: false } chosen)
        {
            slots.RemoveAll(s => s.Date == date && s.Code == code);
            slots.Insert(0, chosen);
        }
        return slots;
    }

    private async Task<QcAssignment> InviteAsync(Batch batch, QcVisitDispatch round, long siteId, VisitSlot slot, long qcUserId, int attemptNo, int version,
        string source, string? reason, DateTimeOffset now, CancellationToken ct)
    {
        var visit = new QcAssignment
        {
            AssignmentKind = QcAssignmentKinds.SiteVisit, BatchId = batch.BatchId, TargetType = "Batch", TargetId = batch.BatchId, QcUserId = qcUserId,
            AssignedAt = now, Status = "Assigned", ScheduledDate = slot.Date, ScheduledSlotCode = slot.Code, ScheduleSiteId = siteId,
            ScheduleVersion = version, SchedulePurpose = "MidCycle", ResponseStatus = "Pending", ResponseDueAt = slot.ResponseDueAt, AttemptNo = attemptNo,
            ScheduleRoundKey = round.RoundKey, AssignmentSource = source, SampleSeed = SiteVisitSample.NewSeed(), ChangeReason = reason,
        };
        db.QcAssignments.Add(visit);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("qc_assignment", visit.QcRecordId, "visit_invite", null, new
        {
            batch.BatchCode, round.RoundKey, visit.QcUserId, visit.ScheduledDate, visit.ScheduledSlotCode, visit.ResponseDueAt, visit.AttemptNo, source, reason,
        }, ct);
        await MoveAsync(round, VisitStates.Open, null, visit, now, ct);

        var place = await PlaceAsync(siteId, ct);
        await notices.ToAdminsAsync($"mcv:{visit.QcRecordId}:invited", new QcNoticeContent(QcNoticeKinds.VisitInvited,
            $"Đã mời QC thăm trại Lô {batch.BatchCode}",
            $"{await NameAsync(qcUserId, ct)}, {Slot(visit)}, {place}. Chờ xác nhận tới {At(slot.ResponseDueAt)}.",
            AdminLink(batch.BatchCode), batch.BatchId, visit.QcRecordId), ct);
        await notices.AddAsync($"mcv:{visit.QcRecordId}:invited", [qcUserId], [QcNotices.Web, QcNotices.Email], new QcNoticeContent(QcNoticeKinds.VisitInvited,
            $"Mời thăm trại Lô {batch.BatchCode}",
            $"Thời gian: {Slot(visit)} (giờ Việt Nam)\nĐịa điểm: {place}\nNhận hoặc từ chối trước {At(slot.ResponseDueAt)}. Quá hạn, hệ thống sẽ mời QC khác.",
            "/qc/site-visits", batch.BatchId, visit.QcRecordId), ct);
        return visit;
    }

    /// <summary>Kết thúc lời mời chưa thành lịch (từ chối, quá hạn) và nhả khung trước khi mời người khác.</summary>
    private async Task EndVisitAsync(Batch batch, QcAssignment visit, string response, string? scope, string reason, long? actorId, DateTimeOffset now, CancellationToken ct)
    {
        visit.Status = "Reassigned";
        visit.ResponseStatus = response;
        visit.RespondedAt = now;
        visit.RespondedBy = actorId;
        visit.CompletedAt = now;
        visit.DeclineScope = scope;
        visit.ChangeReason = reason;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("qc_assignment", visit.QcRecordId, response == "TimedOut" ? "visit_timed_out" : "visit_declined", null,
            new { batch.BatchCode, visit.ScheduleRoundKey, visit.QcUserId, visit.ScheduledDate, visit.ScheduledSlotCode, scope, reason }, ct);
    }

    /// <summary>Thu hồi lịch và báo người đã được báo trước đó. Lịch đã quá giờ vẫn thu hồi được để chặn nộp vào lịch cũ.</summary>
    private async Task CancelVisitAsync(Batch batch, QcAssignment visit, string reason, DateTimeOffset now, CancellationToken ct, bool notifyQc = true)
    {
        var wasAccepted = visit.ResponseStatus == "Accepted";
        visit.Status = "Cancelled";
        visit.CompletedAt = now;
        visit.ChangeReason = reason;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("qc_assignment", visit.QcRecordId, "visit_cancelled", null,
            new { batch.BatchCode, visit.ScheduleRoundKey, visit.QcUserId, visit.ScheduledDate, visit.ScheduledSlotCode, visit.ResponseStatus, reason }, ct);

        var key = $"mcv:{visit.QcRecordId}:cancelled";
        if (notifyQc)
            await notices.AddAsync(key, [visit.QcUserId], [QcNotices.Web, QcNotices.Email], new QcNoticeContent(QcNoticeKinds.VisitCancelled,
                $"Lịch thăm trại Lô {batch.BatchCode} đã thu hồi",
                $"Lịch {Slot(visit)} không còn hiệu lực. Lý do: {reason}.", "/qc/site-visits", batch.BatchId, visit.QcRecordId), ct);
        if (!wasAccepted) return;
        await notices.AddAsync(key, await OwnersAsync(batch, ct), [QcNotices.Web, QcNotices.Email], new QcNoticeContent(QcNoticeKinds.VisitCancelled,
            $"Lịch QC thăm trại Lô {batch.BatchCode} đã hủy",
            $"Buổi thăm {Slot(visit)} không diễn ra như đã hẹn. Khi có lịch mới được xác nhận, CrabShare sẽ báo lại.",
            FarmerLink(batch.BatchCode), batch.BatchId, visit.QcRecordId), ct);
        await notices.ToAdminsAsync(key, new QcNoticeContent(QcNoticeKinds.VisitCancelled, $"Lịch thăm trại đã nhận bị hủy · Lô {batch.BatchCode}",
            $"{await NameAsync(visit.QcUserId, ct)}, {Slot(visit)}. Lý do: {reason}.", AdminLink(batch.BatchCode), batch.BatchId, visit.QcRecordId), ct);
    }

    private async Task RemindAsync(Batch batch, QcAssignment visit, DateTimeOffset now, CancellationToken ct)
    {
        if (visit.ReminderSentAt is not null || visit.ResponseDueAt is not { } due) return;
        var sla = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        var minutes = visit.AssignmentSource == QcResponsePolicy.SourceAdminUrgent ? 0
            : QcResponsePolicy.EvaluateAutoResponseWindow(visit.AssignedAt, visit.ScheduledDate!.Value, visit.ScheduledSlotCode!, sla).BusinessMinutesAllowed;
        if (QcResponsePolicy.ComputeReminderAt(visit.AssignedAt, due, minutes, sla.BusinessStartHourVn, sla.BusinessEndHourVn) is not { } at || now < at) return;
        visit.ReminderSentAt = now;
        await notices.AddAsync($"mcv:{visit.QcRecordId}:reminder", [visit.QcUserId], [QcNotices.Web, QcNotices.Email], new QcNoticeContent(QcNoticeKinds.VisitReminder,
            $"Nhắc trả lời lịch thăm trại Lô {batch.BatchCode}",
            $"Lịch {Slot(visit)} đang chờ bạn nhận hoặc từ chối trước {At(due)}.", "/qc/site-visits", batch.BatchId, visit.QcRecordId), ct);
    }

    private async Task WaitForReceiptAsync(Batch batch, QcVisitDispatch round, DateTimeOffset half, DateTimeOffset now, CancellationToken ct)
    {
        round.EligibleAt = null;
        await CloseAlertAsync(round, VisitAlertKinds.NoConfirmedQc, "EligibleAtChanged", now, ct);
        await MoveAsync(round, VisitStates.Waiting, VisitReasons.WaitingReceiptMilestone, null, now, ct);
        if (now >= half)
            await RaiseAsync(batch, round, VisitAlertKinds.ReceiptPending, "Normal", VisitReasons.WaitingReceiptMilestone,
                $"Đã tới giữa vụ, mốc nhận cua chưa giải ngân · Lô {batch.BatchCode}",
                $"Lô đủ nửa chu kỳ từ {At(half)} nhưng mốc nhận cua chưa giải ngân, nên chưa thể cử QC thăm trại. Xem hồ sơ mốc nhận cua.", now, ct);
    }

    private async Task DataErrorAsync(Batch batch, QcVisitDispatch round, DateTimeOffset now, CancellationToken ct)
    {
        round.EligibleAt = null;
        await CloseAlertAsync(round, VisitAlertKinds.NoConfirmedQc, "EligibleAtChanged", now, ct);
        await MoveAsync(round, VisitStates.NeedsAdmin, VisitReasons.DataError, null, now, ct);
        await RaiseAsync(batch, round, VisitAlertKinds.DataError, "Normal", VisitReasons.DataError, $"Không tính được ngày thăm trại · Lô {batch.BatchCode}",
            VisitReasons.Describe(VisitReasons.DataError)!, now, ct);
    }

    /// <summary>
    /// Trại của Lô: địa điểm đã gắn với Lô nếu đó là trại đang hoạt động của hộ, nếu không thì trại duy nhất hoặc trại mặc định.
    /// Không suy ra kho, trạm kiểm phẩm hay điểm giao.
    /// </summary>
    internal async Task<(long? SiteId, string? Reason)> ResolveSiteAsync(Batch batch, CancellationToken ct)
    {
        var partyId = await db.Operators.AsNoTracking().Where(o => o.OperatorId == batch.OperatorId).Select(o => o.PartyId).SingleOrDefaultAsync(ct);
        var farms = partyId is null ? [] : await db.PartySites.AsNoTracking()
            .Where(s => s.PartyId == partyId && s.SiteType == "Farm" && s.Status == "Active").ToListAsync(ct);
        if (farms.Count == 0) return (null, VisitReasons.SiteMissing);
        var defaults = farms.Where(s => s.IsDefault).ToList();
        var farm = farms.SingleOrDefault(s => s.PartyRecordId == batch.DispatchSiteId)
            ?? (farms.Count == 1 ? farms[0] : defaults.Count == 1 ? defaults[0] : null);
        if (farm is null) return (null, VisitReasons.SiteAmbiguous);
        if (farm.Latitude is null || farm.Longitude is null) return (null, VisitReasons.SiteLocationMissing);
        if (VnProvinceDirectory.TryNormalize(farm.Province) is null &&
            await parameters.GetOrDefaultAsync(ParamKeys.QcOnSiteRegionFilterEnabled, 0, ct: ct) == 1)
            return (null, VisitReasons.SiteProvinceMissing);
        return (farm.PartyRecordId, null);
    }

    private Task<QcVisitDispatch?> CurrentRoundAsync(long batchId, CancellationToken ct)
        => db.QcVisitDispatches.Where(d => d.BatchId == batchId).OrderByDescending(d => d.RoundNo).FirstOrDefaultAsync(ct);

    private Task<QcAssignment?> ActiveVisitAsync(long batchId, CancellationToken ct)
        => db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == QcAssignmentKinds.SiteVisit && a.TargetType == "Batch" &&
            a.TargetId == batchId && a.Status == "Assigned", ct);

    private async Task<QcVisitDispatch> OpenRoundAsync(long batchId, int roundNo, DateTimeOffset now, CancellationToken ct, string? reason = null)
    {
        var round = new QcVisitDispatch
        {
            BatchId = batchId, RoundNo = roundNo, RoundKey = $"MC-{batchId}-{roundNo}", State = VisitStates.Waiting, CreatedAt = now, UpdatedAt = now,
            RequestReason = reason, RequestedBy = reason is null ? null : me.UserId,
        };
        db.QcVisitDispatches.Add(round);
        await db.SaveChangesAsync(ct);
        return round;
    }

    /// <summary>Đổi trạng thái vòng. Phiên bản chỉ tăng khi có thay đổi Admin nhìn thấy, để thao tác trên màn hình cũ bị từ chối.</summary>
    private async Task MoveAsync(QcVisitDispatch round, string state, string? reason, QcAssignment? visit, DateTimeOffset now, CancellationToken ct)
    {
        if (round.State != state || round.Reason != reason || round.CurrentAssignmentId != visit?.QcRecordId)
        {
            var escalated = state == VisitStates.NeedsAdmin && round.State != VisitStates.NeedsAdmin;
            if (escalated) round.EscalatedAt = now;
            (round.State, round.Reason, round.CurrentAssignmentId) = (state, reason, visit?.QcRecordId);
            round.Version++;
            round.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            if (escalated)
                await audit.WriteAsync("qc_visit_dispatch", round.DispatchId, "needs_admin", null, new { round.RoundKey, reason, round.EligibleAt }, ct);
        }
        else await db.SaveChangesAsync(ct);
    }

    /// <summary>Lịch do luồng mới tạo; việc giao thủ công trước đây không có khung và không có bước nhận lịch.</summary>
    internal static bool IsScheduled(QcAssignment visit)
        => visit is { ScheduledDate: not null, ScheduledSlotCode: not null, ResponseStatus: not null };

    /// <summary>
    /// QC đang giữ lịch còn được kiểm Lô này: còn quyền QC và không có quan hệ với Lô. Lịch do Admin bố trí không xét địa bàn,
    /// vì Admin mời được người tỉnh khác khi địa bàn hết QC.
    /// </summary>
    internal async Task<bool> IsStillAllowedAsync(QcAssignment visit, CancellationToken ct)
    {
        var allowed = IsAdminSourced(visit) ? await qc.EligibleAsync(visit.BatchId, null, ct)
            : (await qc.EligibleForOnSiteIncomingAsync(visit.BatchId, visit.ScheduleSiteId, null, ct)).QcUserIds;
        return allowed.Contains(visit.QcUserId);
    }

    private static bool IsAdminSourced(QcAssignment a) => a.AssignmentSource is QcResponsePolicy.SourceAdminManual or QcResponsePolicy.SourceAdminUrgent;

    private static long Pick(IReadOnlyList<long> ids) => ids[RandomNumberGenerator.GetInt32(ids.Count)];

    private async Task<IReadOnlyCollection<long>> OwnersAsync(Batch batch, CancellationToken ct)
        => await db.OperatorMembers.AsNoTracking()
            .Where(m => m.OperatorId == batch.OperatorId && m.MemberRole == "Owner" && m.User.Status == "Active")
            .OrderBy(m => m.UserId).Select(m => m.UserId).Take(1).ToListAsync(ct);

    private async Task<string> NameAsync(long userId, CancellationToken ct)
        => await db.AppUsers.AsNoTracking().Where(u => u.UserId == userId).Select(u => u.FullName).SingleAsync(ct);

    private async Task<string> PlaceAsync(long siteId, CancellationToken ct)
    {
        var site = await db.PartySites.AsNoTracking().SingleAsync(s => s.PartyRecordId == siteId, ct);
        return $"{site.Name}, {site.FullAddress}";
    }

    private static string AdminLink(string batchCode) => $"/admin/qc-schedule?batch={Uri.EscapeDataString(batchCode)}";
    private static string FarmerLink(string batchCode) => $"/operator/batches/{Uri.EscapeDataString(batchCode)}";
    private static string At(DateTimeOffset value) => $"{value.ToOffset(HoldingStartPolicy.VietnamOffset):HH:mm dd/MM/yyyy}";
    private static string Slot(QcAssignment visit) => visit.ScheduledDate is { } date
        ? $"{QcScheduleSlots.Label(visit.ScheduledSlotCode)} ngày {date:dd/MM/yyyy}" : "chưa có khung giờ";
}
