using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Evidence;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Storage;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>Buổi QC thu hoạch nhìn từ người dùng: xem lịch, nhận việc, điểm danh, báo và xử lý sự cố.</summary>
public sealed partial class HarvestVisitService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    HarvestPlanner planner, HarvestOutbox outbox, EvidenceImageProcessor images, IFileStorage files, GradingService grading,
    HoldingService holding)
{
    private enum Viewer { Admin, Farmer, Qc }

    private async Task<T> WriteAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        var result = await db.InTransactionAsync(async () =>
        {
            outbox.Clear();
            await audit.LockAsync(ct);
            return await work();
        }, ct);
        await outbox.FlushAsync(ct);
        return result;
    }

    private async Task<Batch> BatchAsync(string code, CancellationToken ct)
        => await db.Batches.SingleOrDefaultAsync(b => b.BatchCode == code, ct) ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");

    private async Task<Viewer> ViewerAsync(Batch batch, CancellationToken ct)
    {
        if (me.IsInRole(Roles.PlatformAdmin)) return Viewer.Admin;
        if (me.IsInRole(Roles.QcInspector) && await db.QcAssignments.AnyAsync(a => a.AssignmentKind == QcAssignmentKinds.GradingSession &&
                a.TargetType == "Batch" && a.TargetId == batch.BatchId && a.QcUserId == me.UserId && (a.Status == "Assigned" || a.Status == "Completed"), ct))
            return Viewer.Qc;
        await access.RequireOperatorAsync(batch, ct);
        return Viewer.Farmer;
    }

    private async Task<QcAssignment> MineAsync(Batch batch, CancellationToken ct)
    {
        var current = await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct);
        if (current is null || !me.IsInRole(Roles.QcInspector) || current.QcUserId != me.UserId)
            throw new ForbiddenException("qc.not_assigned", "Bạn không được phân cân phân hạng Lô này.");
        return current;
    }

    // ---------- Xem ----------

    public async Task<HarvestVisitView> ViewAsync(string batchCode, CancellationToken ct)
    {
        var batch = await BatchAsync(batchCode, ct);
        var viewer = await ViewerAsync(batch, ct);
        var now = clock.GetUtcNow();
        var applies = HarvestQcGate.Applies(batch);
        var visit = await db.HarvestVisits.AsNoTracking().SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
        var assignment = await db.QcAssignments.AsNoTracking().Where(a => a.AssignmentKind == QcAssignmentKinds.GradingSession &&
                a.TargetType == "Batch" && a.TargetId == batch.BatchId && (a.Status == "Assigned" || a.Status == "Completed"))
            .OrderByDescending(a => a.Status == "Assigned").ThenByDescending(a => a.QcRecordId).FirstOrDefaultAsync(ct);
        var active = assignment?.Status == "Assigned" ? assignment : null;
        var qcName = assignment is null ? null : await db.AppUsers.Where(u => u.UserId == assignment.QcUserId).Select(u => u.FullName).SingleAsync(ct);
        var settings = await planner.SettingsAsync(ct);
        var incidents = await IncidentsOfAsync(batch.BatchId, viewer, ct);
        var progress = await ProgressAsync(batch.BatchId, ct);

        var mine = viewer == Viewer.Qc && active?.QcUserId == me.UserId;
        var farmer = viewer == Viewer.Farmer;
        var open = incidents.Where(i => i.Status == "Open").Select(i => i.Kind).ToHashSet();
        var arrivedToday = HarvestQcGate.ArrivedToday(active, now);
        var paused = visit?.PausedAt is not null;
        var running = batch.Status is "Harvesting" or "Liquidating" && visit?.StartedAt is not null;
        var startable = applies && batch.Status is "InProduction" or "Liquidating" && visit?.StartedAt is null;
        var blocker = startable ? await HarvestQcGate.StartBlockerAsync(db, batch.BatchId, visit, active, now, ct) : null;
        var accepted = active?.ResponseStatus == "Accepted";

        DateTimeOffset? starts = null, ends = null, opens = null;
        if (visit?.SlotCode is { } slot)
        {
            starts = HarvestQcRules.SlotStart(visit.ScheduledDate, slot);
            ends = QcScheduleSlots.EndTimeVn(visit.ScheduledDate, slot);
            opens = starts.Value.AddMinutes(-settings.EarlyMinutes);
        }
        var inWindow = visit is not null && (visit.StartedAt is not null ||
            HarvestQcRules.InCheckInWindow(now, visit.ScheduledDate, visit.SlotCode, settings.EarlyMinutes));
        var late = visit is { SlotCode: not null, StartedAt: null } && accepted && !arrivedToday &&
            HarvestQcRules.IsLate(now, starts!.Value, active!.RespondedAt ?? starts.Value);

        return new HarvestVisitView(
            batch.BatchCode, batch.Status, applies,
            visit?.ScheduledDate, visit?.SlotCode, QcScheduleSlots.Label(visit?.SlotCode), starts, ends,
            visit?.SiteName, visit?.ScheduleVersion ?? 0,
            assignment?.QcRecordId, qcName, assignment?.ResponseStatus, active?.ResponseDueAt, assignment?.ArrivedAt, assignment?.ArrivalMethod,
            arrivedToday, open.Contains(HarvestIncidentKinds.LocationCheck), visit?.StartedAt ?? batch.HarvestStartedAt,
            paused, visit?.PauseReason, visit?.PauseNote, visit?.PausedAt, visit?.WaitUntil,
            // Phân công tạo trước bản này chưa có trạng thái trả lời: coi như đang chờ nhận.
            CanRespond: mine && applies && active!.ResponseStatus is "Pending" or null,
            CanCheckIn: mine && applies && accepted && !arrivedToday && inWindow,
            CheckInOpensAt: opens,
            CanStartHarvest: farmer && startable && blocker is null,
            StartBlockedReason: blocker?.Message,
            CanMeasure: mine && running && arrivedToday && !paused,
            CanDecide: mine && running && arrivedToday && !paused,
            CanPause: (mine && running && arrivedToday || viewer == Viewer.Admin && running) && !paused,
            CanResume: mine && running && arrivedToday && paused &&
                !incidents.Any(i => i.Status == "Open" && i.Kind == HarvestIncidentKinds.Handover && i.AssignmentId == active!.QcRecordId),
            CanReportQcMissing: farmer && late && !open.Contains(HarvestIncidentKinds.QcNoShow),
            CanReportInterruption: farmer && running && !paused && !open.Contains(HarvestIncidentKinds.Interruption),
            CanRequestReschedule: farmer && applies && visit?.StartedAt is null && batch.Status == "InProduction" &&
                !open.Contains(HarvestIncidentKinds.RescheduleRequest),
            CanReportMissingCrab: mine && applies && running && arrivedToday && !paused,
            CanReportSiteIssue: mine && applies && arrivedToday,
            progress, incidents);
    }

    public async Task<HarvestProgress> ProgressAsync(long batchId, CancellationToken ct) => (await ProgressAsync([batchId], ct))[batchId];

    /// <summary>Tiến độ của nhiều Lô; số truy vấn không đổi theo số Lô.</summary>
    private async Task<IReadOnlyDictionary<long, HarvestProgress>> ProgressAsync(IReadOnlyList<long> batchIds, CancellationToken ct)
    {
        var allDecisions = (await db.GradeDecisions.AsNoTracking().Where(d => batchIds.Contains(d.BatchId) && d.IsCurrent)
            .Select(d => new { d.BatchId, d.CrabUnitId, d.Status }).ToListAsync(ct)).ToLookup(d => d.BatchId);
        var allCrabs = (await db.CrabUnits.AsNoTracking().Where(c => batchIds.Contains(c.BatchId) &&
                (c.InventoryStatus == "Received" || c.InventoryStatus == "Holding" || c.InventoryStatus == "Lost"))
            .Select(c => new { c.BatchId, c.CrabUnitId, c.InventoryStatus }).ToListAsync(ct)).ToLookup(c => c.BatchId);
        var allVerifying = (await HarvestQcGate.UnderVerification(db).Where(i => batchIds.Contains(i.BatchId))
            .Select(i => new { i.BatchId, CrabUnitId = i.CrabUnitId!.Value }).ToListAsync(ct)).ToLookup(i => i.BatchId, i => i.CrabUnitId);
        var allMeasuring = (await db.MeasurementSessions.AsNoTracking().Where(s => batchIds.Contains(s.BatchId) && s.Status == "Open")
            .Select(s => new { s.BatchId, s.CrabUnitId }).Distinct().ToListAsync(ct)).ToLookup(s => s.BatchId, s => s.CrabUnitId);
        var secondReviews = await db.QcAssignments
            .Where(a => batchIds.Contains(a.BatchId) && a.AssignmentKind == QcAssignmentKinds.SecondReview && a.Status == "Assigned")
            .GroupBy(a => a.BatchId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return batchIds.ToDictionary(id => id, id =>
        {
            var decisions = allDecisions[id].ToList();
            var decided = decisions.Select(d => d.CrabUnitId).ToHashSet();
            var crabs = allCrabs[id].ToList();
            var verifying = allVerifying[id].ToHashSet();
            // Con đang chờ kết luận chỉ tính ở mục đó, kể cả khi đã có đề xuất hay đã duyệt hạng.
            var settled = decisions.Where(d => !verifying.Contains(d.CrabUnitId)).ToList();
            var waiting = crabs.Count(c => c.InventoryStatus != "Lost" && !decided.Contains(c.CrabUnitId) && !verifying.Contains(c.CrabUnitId));
            return new HarvestProgress(decided.Union(crabs.Select(c => c.CrabUnitId)).Count(),
                settled.Count(d => d.Status is "Approved" or "Rejected"), settled.Count(d => d.Status is "Draft" or "Hold"),
                secondReviews.GetValueOrDefault(id), waiting, allMeasuring[id].Count(crab => !decided.Contains(crab)), verifying.Count,
                crabs.Count(c => c.InventoryStatus == "Lost"));
        });
    }

    // ---------- Nhận lịch ----------

    public async Task<HarvestVisitView> RespondAsync(long assignmentId, HarvestRespondRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var code = await WriteAsync(async () =>
        {
            var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.QcRecordId == assignmentId &&
                    a.AssignmentKind == QcAssignmentKinds.GradingSession && a.TargetType == "Batch" && a.QcUserId == me.UserId, ct)
                ?? throw new NotFoundException("harvest.assignment_not_found", "Không tìm thấy lịch kiểm này.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == assignment.TargetId, ct);
            var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
            if (assignment.Status != "Assigned")
                throw new ConflictException("harvest.assignment_changed", "Lịch này đã được giao cho người khác. Tải lại trang.");
            if (visit is null || !HarvestQcGate.Applies(batch))
                throw new BusinessRuleException("harvest.not_applicable", "Lô này không cần nhận lịch thu hoạch.");
            if (req.ScheduleVersion is { } v && v != visit.ScheduleVersion)
                throw new ConflictException("harvest.schedule_changed", "Lịch vừa được đổi. Tải lại trang để xem lịch mới.");
            var now = clock.GetUtcNow();
            var reason = req.Reason?.Trim();

            if (req.Action == "Accept")
            {
                if (assignment.ResponseStatus == "Accepted") return batch.BatchCode;
                assignment.ResponseStatus = "Accepted";
                assignment.RespondedAt = now;
                assignment.RespondedBy = me.UserId;
                await db.SaveChangesAsync(ct);
                await planner.ResolveOpenAsync(batch.BatchId, [HarvestIncidentKinds.NoConfirmedQc], "Accepted", me.UserId, null, null, ct);
                outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Người kiểm đã nhận lịch Lô {batch.BatchCode}",
                    "Người kiểm phẩm sẽ đến trại theo lịch. Bạn chưa cần làm gì thêm.", $"harvest:accepted:{assignment.QcRecordId}", mail: false);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(reason))
                    throw new BusinessRuleException("harvest.reason_required", "Ghi lý do ngắn.");
                if (req.Action == "Return")
                {
                    if (assignment.ResponseStatus != "Accepted")
                        throw new BusinessRuleException("harvest.not_accepted", "Chỉ trả lịch đã nhận; chưa nhận thì bấm Từ chối.");
                    await planner.OpenAsync(batch, visit, HarvestIncidentKinds.QcUnavailable, urgent: true, reason, ct, me.UserId, "Qc");
                }
                else
                {
                    if (assignment.ResponseStatus is not ("Pending" or null))
                        throw new BusinessRuleException("harvest.already_responded", "Lịch đã được trả lời. Muốn trả lịch đã nhận thì dùng Trả lịch.");
                    assignment.ResponseStatus = "Declined";
                    assignment.RespondedAt = now;
                    assignment.RespondedBy = me.UserId;
                    await planner.ReleaseAsync(assignment, "Reassigned", reason, ct);
                    await planner.AutoAssignAsync(batch, visit, ct);
                }
            }
            await audit.WriteAsync("qc_assignment", assignment.QcRecordId, $"harvest_{req.Action.ToLowerInvariant()}", null,
                new { batch.BatchCode, reason }, ct);
            return batch.BatchCode;
        }, ct);
        var assigned = await db.QcAssignments.AsNoTracking().AnyAsync(a => a.QcRecordId == assignmentId && a.Status == "Assigned", ct);
        return assigned ? await ViewAsync(code, ct) : await EmptyViewAsync(code, ct);
    }

    /// <summary>Sau khi từ chối thì người gọi không còn quyền xem buổi này.</summary>
    private async Task<HarvestVisitView> EmptyViewAsync(string code, CancellationToken ct)
    {
        var batch = await BatchAsync(code, ct);
        return new HarvestVisitView(batch.BatchCode, batch.Status, HarvestQcGate.Applies(batch), null, null, null, null, null, null, 0,
            null, null, null, null, null, null, false, false, null, false, null, null, null, null,
            false, false, null, false, null, false, false, false, false, false, false, false, false, false,
            new HarvestProgress(0, 0, 0, 0, 0, 0, 0, 0), []);
    }

    // ---------- Điểm danh ----------

    public async Task<GradingCheckInResult> CheckInAsync(string batchCode, HarvestCheckInRequest? req, CancellationToken ct)
    {
        var outcome = await WriteAsync(async () =>
        {
            var batch = await BatchAsync(batchCode, ct);
            var assignment = await MineAsync(batch, ct);
            var now = clock.GetUtcNow();
            if (!HarvestQcGate.Applies(batch))
            {
                if (assignment.ArrivedAt is { } before) return new CheckInOutcome(new(batch.BatchCode, before, "CheckedIn", null, null), null);
                assignment.RespondedAt ??= now;
                assignment.RespondedBy ??= me.UserId;
                assignment.ResponseStatus = "Accepted";
                Arrive(assignment, now, "Direct", null, null, null);
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "grading_check_in", null, new { batch.BatchCode, arrivedAt = now }, ct);
                return new CheckInOutcome(new(batch.BatchCode, now, "CheckedIn", null, null), null);
            }

            var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct)
                ?? throw new BusinessRuleException("harvest.not_planned", "Lô chưa có lịch thu hoạch. Liên hệ Quản trị viên.");
            if (req?.AssignmentId is { } aid && aid != assignment.QcRecordId)
                throw new ConflictException("harvest.assignment_changed", "Phân công đã đổi. Tải lại trang.");
            if (req?.ScheduleVersion is { } version && version != visit.ScheduleVersion)
                throw new ConflictException("harvest.schedule_changed", "Lịch vừa được đổi. Tải lại trang để xem lịch mới.");
            if (assignment.ResponseStatus != "Accepted")
                throw new BusinessRuleException("harvest.not_accepted", "Nhận lịch trước khi điểm danh.");
            if (HarvestQcGate.ArrivedToday(assignment, now))
                return new CheckInOutcome(new(batch.BatchCode, assignment.ArrivedAt, "CheckedIn", assignment.ArrivalDistanceM, null), null);

            var settings = await planner.SettingsAsync(ct);
            if (visit.StartedAt is null && !HarvestQcRules.InCheckInWindow(now, visit.ScheduledDate, visit.SlotCode, settings.EarlyMinutes))
            {
                var tooEarly = now < HarvestQcRules.SlotStart(visit.ScheduledDate, visit.SlotCode!);
                throw new BusinessRuleException(tooEarly ? "harvest.checkin_too_early" : "harvest.checkin_window_closed",
                    tooEarly ? $"Chưa đến giờ điểm danh. Mở từ {settings.EarlyMinutes} phút trước giờ hẹn."
                        : "Đã quá khung giờ hẹn. Liên hệ Quản trị viên để đổi lịch.");
            }

            var sample = new LocationSample(req?.Latitude, req?.Longitude, req?.AccuracyM, req?.SampledAt);
            var location = HarvestQcRules.EvaluateLocation(visit.SiteLatitude, visit.SiteLongitude, sample, now, settings);
            if (location.Verdict == LocationVerdict.Ok)
            {
                Arrive(assignment, now, "Gps", location.DistanceM, req!.AccuracyM, null);
                visit.WaitUntil = null;
                visit.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await ArrivedAsync(batch, assignment, now, ct);
                await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "grading_check_in", null,
                    new { batch.BatchCode, arrivedAt = now, location.DistanceM, req.AccuracyM }, ct);
                return new CheckInOutcome(new(batch.BatchCode, now, "CheckedIn", location.DistanceM, null), null);
            }

            if (req?.RequestVerification != true)
                return new CheckInOutcome(null, location);
            var incident = await planner.OpenAsync(batch, visit, HarvestIncidentKinds.LocationCheck,
                urgent: visit.SlotCode is null || now >= HarvestQcRules.SlotStart(visit.ScheduledDate, visit.SlotCode),
                req.Note?.Trim(), ct, me.UserId, "Qc", i =>
                {
                    i.AssignmentId = assignment.QcRecordId;
                    i.ScheduleVersion = visit.ScheduleVersion;
                    i.Latitude = sample.Latitude is >= -90 and <= 90 ? decimal.Round(sample.Latitude.Value, 6) : null;
                    i.Longitude = sample.Longitude is >= -180 and <= 180 ? decimal.Round(sample.Longitude.Value, 6) : null;
                    i.AccuracyM = sample.AccuracyM;
                    i.DistanceM = location.DistanceM;
                    i.LocationReason = location.Verdict.ToString();
                    i.OpenedAt = now;
                });
            await audit.WriteAsync("harvest_incident", incident.HarvestIncidentId, "location_check", null,
                new { batch.BatchCode, reason = location.Verdict.ToString() }, ct);
            return new CheckInOutcome(new(batch.BatchCode, null, "PendingVerification", location.DistanceM, incident.HarvestIncidentId), null);
        }, ct);
        return outcome.Result ?? throw LocationError(outcome.Failure!);
    }

    private sealed record CheckInOutcome(GradingCheckInResult? Result, LocationResult? Failure);

    private static BusinessRuleException LocationError(LocationResult result) => result.Verdict switch
    {
        LocationVerdict.NoSiteCoordinates => new("harvest.checkin_no_site", "Điểm hẹn chưa có toạ độ. Gửi yêu cầu để Quản trị viên xác minh."),
        LocationVerdict.Stale => new("harvest.checkin_stale_location", "Vị trí đã cũ. Bấm thử lại để lấy vị trí mới."),
        LocationVerdict.Inaccurate => new("harvest.checkin_inaccurate", "Vị trí chưa đủ chính xác. Ra chỗ thoáng rồi thử lại, hoặc gửi yêu cầu xác minh."),
        LocationVerdict.OutOfRadius => new("harvest.checkin_out_of_radius",
            $"Bạn đang cách điểm hẹn khoảng {result.DistanceM:N0} m. Đến đúng trại rồi thử lại, hoặc gửi yêu cầu xác minh."),
        _ => new("harvest.checkin_no_location", "Không lấy được vị trí. Cho phép truy cập vị trí rồi thử lại, hoặc gửi yêu cầu xác minh."),
    };

    private void Arrive(QcAssignment assignment, DateTimeOffset at, string method, int? distance, int? accuracy, long? confirmedBy)
    {
        assignment.ArrivedAt = at;
        assignment.ArrivalMethod = method;
        assignment.ArrivalDistanceM = distance;
        assignment.ArrivalAccuracyM = accuracy;
        assignment.ArrivalConfirmedBy = confirmedBy;
    }

    /// <summary>Đã có mặt: đóng cảnh báo vắng và yêu cầu xác minh, báo người nuôi.</summary>
    private async Task ArrivedAsync(Batch batch, QcAssignment assignment, DateTimeOffset at, CancellationToken ct)
    {
        var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
        if (visit is { WaitUntil: not null })
        {
            visit.WaitUntil = null;
            await db.SaveChangesAsync(ct);
        }
        await planner.ResolveOpenAsync(batch.BatchId,
            [HarvestIncidentKinds.NoConfirmedQc, HarvestIncidentKinds.LocationCheck, HarvestIncidentKinds.QcUnavailable], "Arrived", null, null, null, ct);
        // Đến sau khi đã báo vắng: ghi là đến muộn do người kiểm.
        await planner.ResolveOpenAsync(batch.BatchId, [HarvestIncidentKinds.QcNoShow], "Arrived", null, null, "Qc", ct);
        outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Người kiểm đã có mặt · Lô {batch.BatchCode}",
            "Bạn có thể bắt đầu thu hoạch khi đủ điều kiện.", $"harvest:arrived:{assignment.QcRecordId}:{HarvestQcRules.VnDay(at):yyyyMMdd}", EmailTone.Success);
    }
}
