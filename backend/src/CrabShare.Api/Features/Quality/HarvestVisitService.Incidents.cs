using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public sealed record AdminHarvestIncident(HarvestIncidentView Incident, string BatchTitle, string BatchStatus, string? QcName, long? AssignmentId,
    int ScheduleVersion, DateOnly? ScheduledDate, string? SlotCode, HarvestProgress Progress, bool HarvestStarted = false);

/// <summary>Hàng đợi sự cố của Admin. Ngoài <c>lost</c> và <c>all</c>, mọi mục chỉ gồm sự cố đang mở.</summary>
public sealed class HarvestIncidentQuery : SearchQuery
{
    [AllowedValues(null, "open", "today", "unconfirmed", "late", "gps", "handover", "missing", "urgent", "overdue", "lost", "all")]
    public string? Filter { get; set; }

    public string? BatchCode { get; set; }

    public string? Kind { get; set; }
}

/// <summary>Danh sách và xử lý sự cố.</summary>
public sealed partial class HarvestVisitService
{
    private async Task<IReadOnlyList<HarvestIncidentView>> IncidentsOfAsync(long batchId, Viewer viewer, CancellationToken ct)
    {
        var rows = await db.HarvestIncidents.AsNoTracking().Where(i => i.BatchId == batchId)
            .OrderByDescending(i => i.Status == "Open" || i.Status == "AwaitingDeathRecord").ThenByDescending(i => i.HarvestIncidentId)
            .Take(50).ToListAsync(ct);
        return await ViewsAsync(rows, viewer, ct);
    }

    private async Task<IReadOnlyList<HarvestIncidentView>> ViewsAsync(IReadOnlyList<HarvestIncident> rows, Viewer viewer, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var now = clock.GetUtcNow();
        var batchIds = rows.Select(r => r.BatchId).Distinct().ToList();
        var codes = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId))
            .ToDictionaryAsync(b => b.BatchId, b => b.BatchCode, ct);
        var crabIds = rows.Where(r => r.CrabUnitId != null).Select(r => r.CrabUnitId!.Value).Distinct().ToList();
        var crabs = await db.CrabUnits.AsNoTracking().Where(c => crabIds.Contains(c.CrabUnitId))
            .ToDictionaryAsync(c => c.CrabUnitId, c => c.CrabCode, ct);
        var boxIds = rows.Where(r => r.BoxAssignmentId != null).Select(r => r.BoxAssignmentId!.Value).Distinct().ToList();
        var boxes = await db.BoxAssignments.AsNoTracking().Where(a => boxIds.Contains(a.InventoryRecordId))
            .Join(db.PhysicalSlots, a => a.SlotId, s => s.SlotId, (a, s) => new { a.InventoryRecordId, s.SlotCode })
            .ToDictionaryAsync(x => x.InventoryRecordId, x => x.SlotCode, ct);

        return rows.Select(i =>
        {
            // Toạ độ chỉ để Admin và đúng người kiểm liên quan xử lý; người nuôi chỉ thấy trạng thái.
            var seesLocation = viewer == Viewer.Admin || viewer == Viewer.Qc && i.ReportedBy == me.UserId;
            var due = i.Status is "Open" or "AwaitingDeathRecord" ? i.DueAt : null;
            return new HarvestIncidentView(
                i.HarvestIncidentId, codes[i.BatchId], i.Kind, HarvestIncidentKinds.Label(i.Kind), i.Status, i.Severity,
                i.OpenedAt, i.DueAt, due is { } d && d <= now, i.AcknowledgedAt, i.ReporterRole, i.Note,
                i.CrabUnitId is { } crab ? crabs[crab] : null, i.BoxAssignmentId is { } box && boxes.TryGetValue(box, out var slot) ? slot : null,
                i.PhotoUri != null, i.ExplanationChoice, i.ExplanationNote, i.ExplanationPhotoUri != null, i.ExplainedAt, i.ExplanationDueAt,
                i.Resolution, i.ResolutionNote, i.Cause, i.ResolvedAt, i.RequestedDate, i.RequestedSlotCode, i.AssignmentId, i.ScheduleVersion,
                seesLocation && i.LocationReason != null
                    ? new HarvestLocationInfo(i.Latitude, i.Longitude, i.AccuracyM, i.DistanceM, i.LocationReason) : null);
        }).ToList();
    }

    public async Task<PagedResult<AdminHarvestIncident>> AdminListAsync(HarvestIncidentQuery filter, PageQuery paging, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = HarvestQcRules.VnDay(now);
        var query = db.HarvestIncidents.AsNoTracking().AsQueryable();
        if (filter.Filter is not ("lost" or "all")) query = query.Where(i => i.Status == "Open" || i.Status == "AwaitingDeathRecord");
        query = filter.Filter switch
        {
            "today" => query.Where(i => db.HarvestVisits.Any(v => v.BatchId == i.BatchId && v.ScheduledDate == today)),
            "unconfirmed" => query.Where(i => i.Kind == "NoConfirmedQc" || i.Kind == "QcUnavailable"),
            "late" => query.Where(i => i.Kind == "QcNoShow"),
            "gps" => query.Where(i => i.Kind == "LocationCheck"),
            "handover" => query.Where(i => i.Kind == "Handover" || i.Kind == "Interruption"),
            "missing" => query.Where(i => i.Kind == "MissingCrab"),
            "urgent" => query.Where(i => i.Severity == "Urgent"),
            "overdue" => query.Where(i => i.DueAt != null && i.DueAt <= now),
            "lost" => query.Where(i => i.Kind == "MissingCrab" && (i.Resolution == "Lost" || i.Resolution == "FoundAfterLost")),
            _ => query,
        };
        if (!string.IsNullOrWhiteSpace(filter.BatchCode))
            query = query.Where(i => db.Batches.Any(b => b.BatchId == i.BatchId && b.BatchCode == filter.BatchCode));
        if (!string.IsNullOrWhiteSpace(filter.Kind)) query = query.Where(i => i.Kind == filter.Kind);
        var current = HarvestQcGate.Current(db);
        if (filter.Term() is { } term)
            query = query.Where(i =>
                db.Batches.Any(b => b.BatchId == i.BatchId &&
                    (b.BatchCode.Contains(term) || EF.Functions.Collate(b.Title, PagingExtensions.NoAccent).Contains(term))) ||
                db.CrabUnits.Any(c => c.CrabUnitId == i.CrabUnitId && c.CrabCode.Contains(term)) ||
                current.Any(a => a.TargetId == i.BatchId &&
                    db.AppUsers.Any(u => u.UserId == a.QcUserId && EF.Functions.Collate(u.FullName, PagingExtensions.NoAccent).Contains(term))));
        var page = await query.OrderByDescending(i => i.Severity == "Urgent").ThenBy(i => i.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(i => i.HarvestIncidentId).ToPagedAsync(paging, ct);
        var rows = page.Items;
        var views = await ViewsAsync(rows, Viewer.Admin, ct);

        var result = new List<AdminHarvestIncident>(rows.Count);
        var ids = rows.Select(r => r.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking().Where(b => ids.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, ct);
        var assignments = await HarvestQcGate.Current(db).AsNoTracking().Where(a => ids.Contains(a.TargetId)).ToDictionaryAsync(a => a.TargetId, ct);
        var qcIds = assignments.Values.Select(a => a.QcUserId).Distinct().ToList();
        var names = await db.AppUsers.Where(u => qcIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);
        var plans = await db.HarvestVisits.AsNoTracking().Where(v => ids.Contains(v.BatchId)).ToDictionaryAsync(v => v.BatchId, ct);
        var progress = await ProgressAsync(ids, ct);
        for (var index = 0; index < rows.Count; index++)
        {
            var batch = batches[rows[index].BatchId];
            var assignment = assignments.GetValueOrDefault(batch.BatchId);
            var visit = plans.GetValueOrDefault(batch.BatchId);
            result.Add(new AdminHarvestIncident(views[index], batch.Title, batch.Status, assignment is null ? null : names[assignment.QcUserId],
                assignment?.QcRecordId, visit?.ScheduleVersion ?? 0, visit?.ScheduledDate, visit?.SlotCode, progress[batch.BatchId],
                batch.HarvestStartedAt is not null || visit?.StartedAt is not null));
        }
        return page.With(result);
    }

    /// <summary>Phân người cho Lô thu hoạch khi chưa có ai. Trả false nếu Lô không thuộc lịch thu hoạch.</summary>
    public async Task<bool> AssignIfNoneAsync(string batchCode, CancellationToken ct)
    {
        var batch = await BatchAsync(batchCode, ct);
        if (!HarvestQcGate.Applies(batch)) return false;
        await WriteAsync(async () =>
        {
            var locked = await BatchAsync(batchCode, ct);
            if (await HarvestQcGate.CurrentAsync(db, locked.BatchId, ct) is not null) return true;
            if (locked.Status is not ("InProduction" or "Harvesting" or "Liquidating") ||
                !await HarvestQcGate.HasCrabAsync(db, locked, ct) &&
                !await db.GradeDecisions.AnyAsync(d => d.BatchId == locked.BatchId && d.IsCurrent && (d.Status == "Draft" || d.Status == "Hold"), ct))
                throw new BusinessRuleException("grading.nothing_to_review", "Lô không có con cua nào đang chờ cân hoặc chờ duyệt hạng.");
            var now = clock.GetUtcNow();
            var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == locked.BatchId, ct);
            if (visit is null)
            {
                DateOnly date = HarvestQcRules.VnDay(now);
                string? slot = null;
                if (locked.Status == "InProduction")
                {
                    var expected = await db.HoldingOperations.Where(h => h.BatchId == locked.BatchId).Select(h => (DateOnly?)h.ExpectedEndDate).FirstOrDefaultAsync(ct);
                    (date, var picked) = HarvestPlanner.PickSlot(expected ?? date, now);
                    slot = picked;
                }
                visit = await planner.EnsureVisitAsync(locked, date, slot, now, ct);
            }
            var assigned = await planner.AssignByAdminAsync(locked, visit, null, null, ct);
            await audit.WriteAsync("qc_assignment", assigned.QcRecordId, "assign_grading", null, new { locked.BatchCode, assigned.QcUserId }, ct);
            return true;
        }, ct);
        return true;
    }

    /// <summary>Người nuôi hoặc người kiểm báo một sự cố. Lô, người báo và thời điểm do máy chủ suy ra.</summary>
    public async Task<HarvestIncidentView> ReportAsync(string batchCode, HarvestReportRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var note = req.Note?.Trim();
        var (id, viewer) = await WriteAsync(async () =>
        {
            var batch = await BatchAsync(batchCode, ct);
            var now = clock.GetUtcNow();
            var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
            var current = await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct);
            if (!HarvestQcGate.Applies(batch))
                throw new BusinessRuleException("harvest.not_applicable", "Lô này không có lịch thu hoạch.");
            var running = batch.Status is "Harvesting" or "Liquidating" && visit?.StartedAt is not null;
            var by = me.UserId;

            if (req.Kind is HarvestIncidentKinds.SiteNotReady or HarvestIncidentKinds.FarmerAbsent)
            {
                var mine = await MineAsync(batch, ct);
                if (!HarvestQcGate.ArrivedToday(mine, now))
                    throw new BusinessRuleException("grading.checkin_required", "Điểm danh có mặt tại trại trước khi báo sự cố tại trại.");
                if (string.IsNullOrWhiteSpace(note)) throw new BusinessRuleException("harvest.note_required", "Mô tả ngắn tình trạng tại trại.");
                var atFarm = await planner.OpenAsync(batch, visit, req.Kind, urgent: true, note, ct, by, "Qc");
                await audit.WriteAsync("harvest_incident", atFarm.HarvestIncidentId, "report", null, new { batch.BatchCode, req.Kind }, ct);
                return (atFarm.HarvestIncidentId, Viewer.Qc);
            }

            await access.RequireOperatorAsync(batch, ct);
            HarvestIncident incident;
            switch (req.Kind)
            {
                case HarvestIncidentKinds.QcNoShow:
                    if (visit is not { SlotCode: { } slot, StartedAt: null } || current is not { ResponseStatus: "Accepted" } ||
                        HarvestQcGate.ArrivedToday(current, now) ||
                        !HarvestQcRules.IsLate(now, HarvestQcRules.SlotStart(visit.ScheduledDate, slot),
                            current.RespondedAt ?? HarvestQcRules.SlotStart(visit.ScheduledDate, slot)))
                        throw new BusinessRuleException("harvest.too_early_to_report",
                            "Chỉ báo người kiểm chưa đến khi đã quá giờ hẹn 15 phút mà họ chưa điểm danh.");
                    incident = await planner.OpenAsync(batch, visit, req.Kind, urgent: false, note, ct, by, "Farmer");
                    outbox.ToAdmins($"Người nuôi báo người kiểm chưa đến · Lô {batch.BatchCode}", note ?? "Cần liên hệ người kiểm.",
                        $"harvest:reported:{incident.HarvestIncidentId}");
                    break;
                case HarvestIncidentKinds.Interruption:
                    if (!running) throw new BusinessRuleException("harvest.not_running", "Buổi kiểm chưa diễn ra.");
                    incident = await planner.OpenAsync(batch, visit, req.Kind, urgent: true, note, ct, by, "Farmer");
                    break;
                case HarvestIncidentKinds.RescheduleRequest:
                    if (batch.Status != "InProduction" || visit?.StartedAt is not null)
                        throw new BusinessRuleException("harvest.not_reschedulable", "Chỉ xin đổi lịch trước khi bắt đầu thu hoạch.");
                    if (string.IsNullOrWhiteSpace(note)) throw new BusinessRuleException("harvest.reason_required", "Ghi lý do ngắn.");
                    if (req.RequestedDate is { } wanted && wanted < HarvestQcRules.VnDay(now) ||
                        req.RequestedSlotCode is { } code && !QcScheduleSlots.IsValid(code))
                        throw new BusinessRuleException("harvest.invalid_slot", "Ngày hoặc khung giờ đề nghị không hợp lệ.");
                    incident = await planner.OpenAsync(batch, visit, req.Kind, urgent: false, note, ct, by, "Farmer", i =>
                    {
                        i.RequestedDate = req.RequestedDate;
                        i.RequestedSlotCode = req.RequestedSlotCode;
                    });
                    outbox.ToAdmins($"Người nuôi xin đổi lịch thu hoạch · Lô {batch.BatchCode}", note, $"harvest:reported:{incident.HarvestIncidentId}");
                    break;
                default:
                    throw new BusinessRuleException("harvest.action_not_allowed", "Người nuôi không báo được loại sự cố này.");
            }
            await audit.WriteAsync("harvest_incident", incident.HarvestIncidentId, "report", null, new { batch.BatchCode, req.Kind }, ct);
            return (incident.HarvestIncidentId, Viewer.Farmer);
        }, ct);
        var row = await db.HarvestIncidents.AsNoTracking().SingleAsync(i => i.HarvestIncidentId == id, ct);
        return (await ViewsAsync([row], viewer, ct))[0];
    }

    public async Task<HarvestIncidentView> ResolveAsync(long incidentId, HarvestResolveRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await WriteAsync(async () =>
        {
            startedSelling = null;
            var incident = await db.HarvestIncidents.SingleOrDefaultAsync(i => i.HarvestIncidentId == incidentId, ct)
                ?? throw new NotFoundException("harvest.incident_not_found", "Không tìm thấy sự cố.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == incident.BatchId, ct);
            await ApplyAsync(batch, incident, req, ct);
            await audit.WriteAsync("harvest_incident", incident.HarvestIncidentId, $"resolve_{req.Action.ToLowerInvariant()}", null,
                new { batch.BatchCode, incident.Kind, incident.Status, req.Note, req.Cause }, ct);
            return true;
        }, ct);
        if (startedSelling is { } s) await grading.NotifyStartedSellingAsync(s.OperatorId, s.BatchCode, ct);
        return await ViewOfAsync(incidentId, Viewer.Admin, ct);
    }

    private static string RequireNote(string? note)
        => string.IsNullOrWhiteSpace(note) ? throw new BusinessRuleException("harvest.note_required", "Ghi căn cứ xử lý.") : note.Trim();

    private static void RequireOpen(HarvestIncident incident)
    {
        if (incident.Status != "Open")
            throw new ConflictException("harvest.incident_closed", "Sự cố đã được xử lý. Tải lại danh sách.");
    }

    /// <summary>Loại sự cố mỗi thao tác áp dụng được. Vắng mặt chỉ có chờ thêm, đổi người hoặc đổi lịch.</summary>
    private static readonly Dictionary<string, string[]> ActionKinds = new()
    {
        ["Approve"] = [HarvestIncidentKinds.LocationCheck],
        ["Reject"] = [HarvestIncidentKinds.LocationCheck],
        ["Wait"] = [HarvestIncidentKinds.QcNoShow],
        ["Replace"] =
        [
            HarvestIncidentKinds.NoConfirmedQc, HarvestIncidentKinds.QcNoShow, HarvestIncidentKinds.QcUnavailable, HarvestIncidentKinds.LocationCheck,
            HarvestIncidentKinds.Interruption, HarvestIncidentKinds.Handover,
        ],
        ["Reschedule"] =
        [
            HarvestIncidentKinds.NoConfirmedQc, HarvestIncidentKinds.QcNoShow, HarvestIncidentKinds.QcUnavailable, HarvestIncidentKinds.LocationCheck,
            HarvestIncidentKinds.SiteNotReady, HarvestIncidentKinds.FarmerAbsent, HarvestIncidentKinds.Interruption, HarvestIncidentKinds.VisitMissed,
            HarvestIncidentKinds.RescheduleRequest,
        ],
        ["Found"] = [HarvestIncidentKinds.MissingCrab],
        ["RequestInfo"] = [HarvestIncidentKinds.MissingCrab],
        ["ConfirmLost"] = [HarvestIncidentKinds.MissingCrab],
        ["RecordDeath"] = [HarvestIncidentKinds.MissingCrab],
        ["FoundAfterLost"] = [HarvestIncidentKinds.MissingCrab],
        ["Dismiss"] =
        [
            HarvestIncidentKinds.SiteNotReady, HarvestIncidentKinds.FarmerAbsent, HarvestIncidentKinds.Interruption, HarvestIncidentKinds.Handover,
            HarvestIncidentKinds.RescheduleRequest,
        ],
    };

    private async Task ApplyAsync(Batch batch, HarvestIncident incident, HarvestResolveRequest req, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (req.Action == "Acknowledge")
        {
            if (incident.Status is not ("Open" or "AwaitingDeathRecord"))
                throw new ConflictException("harvest.incident_closed", "Sự cố đã được xử lý. Tải lại danh sách.");
            incident.AcknowledgedAt ??= now;
            incident.AcknowledgedBy ??= me.UserId;
            incident.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return;
        }
        // Gửi lại kết luận thất thoát do mất phản hồi: đã ghi rồi thì trả nguyên kết quả.
        if (req.Action == "ConfirmLost" && incident.Resolution == "Lost") return;
        if (!ActionKinds.TryGetValue(req.Action, out var kinds) || !kinds.Contains(incident.Kind))
            throw new BusinessRuleException("harvest.action_not_allowed", "Thao tác không áp dụng cho loại sự cố này.");
        if (incident.Kind == HarvestIncidentKinds.MissingCrab)
        {
            await ConcludeAsync(batch, incident, req, ct);
            return;
        }
        RequireOpen(incident);
        var note = RequireNote(req.Note);
        switch (req.Action)
        {
            case "Approve":
            case "Reject":
                await VerifyLocationAsync(batch, incident, req.Action == "Approve", note, ct);
                break;
            case "Wait":
                await WaitAsync(batch, incident, req, note, ct);
                break;
            case "Replace":
                if (req.Cause is not null) incident.Cause = req.Cause;
                await ReplaceQcAsync(batch, req.ExpectedAssignmentId, req.QcUserId, note, ct);
                break;
            case "Reschedule":
                if (req.Cause is not null) incident.Cause = req.Cause;
                await MoveVisitAsync(batch, req.Date ?? throw new BusinessRuleException("harvest.invalid_slot", "Chọn ngày mới."),
                    req.SlotCode, note, null, req.SiteId, req.QcUserId, ct);
                break;
            default:
                HarvestPlanner.Close(incident, "Handled", me.UserId, note, req.Cause, now);
                await db.SaveChangesAsync(ct);
                break;
        }
    }

    /// <summary>Chờ người cũ có hạn: vẫn đúng một người được phân, tới hạn mà chưa điểm danh thì tác vụ nền báo lại.</summary>
    private async Task WaitAsync(Batch batch, HarvestIncident incident, HarvestResolveRequest req, string note, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (req.ExpectedArrivalAt is not { } arrival || req.RecheckAt is not { } recheck || arrival <= now || recheck <= now)
            throw new BusinessRuleException("harvest.invalid_time", "Nhập giờ dự kiến đến và giờ kiểm tra lại sau thời điểm hiện tại.");
        var visit = await db.HarvestVisits.SingleAsync(v => v.BatchId == batch.BatchId, ct);
        var at = arrival.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM");
        visit.WaitUntil = recheck;
        visit.UpdatedAt = now;
        incident.DueAt = recheck;
        incident.AcknowledgedAt = now;
        incident.AcknowledgedBy = me.UserId;
        incident.ResolutionNote = $"Chờ, dự kiến đến {at}: {note}" is { Length: > 500 } text ? text[..500] : $"Chờ, dự kiến đến {at}: {note}";
        incident.Cause = req.Cause ?? incident.Cause;
        incident.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Đang chờ người kiểm · Lô {batch.BatchCode}",
            $"Quản trị viên đã liên hệ, người kiểm dự kiến đến lúc {at}.",
            $"harvest:wait:{incident.HarvestIncidentId}:{recheck.ToUnixTimeSeconds()}", mail: false);
    }

    private static void RequireRunnable(Batch batch)
    {
        if (!HarvestQcGate.Applies(batch) || batch.Status is not ("InProduction" or "Harvesting" or "Liquidating"))
            throw new BusinessRuleException("harvest.not_applicable", "Lô không còn buổi kiểm thu hoạch nào để điều phối.");
    }

    /// <summary>Đổi người: thu hồi quyền cũ trước, mời người mới phải nhận lịch và điểm danh lại. Không đổi kết quả đã chốt.</summary>
    private async Task ReplaceQcAsync(Batch batch, long? expectedAssignmentId, long? qcUserId, string reason, CancellationToken ct)
    {
        RequireRunnable(batch);
        var now = clock.GetUtcNow();
        var current = await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct);
        if (current?.QcRecordId != expectedAssignmentId)
            throw new ConflictException("harvest.assignment_changed", "Người kiểm của Lô đã thay đổi. Tải lại rồi quyết định.");
        var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct)
            ?? throw new BusinessRuleException("harvest.no_visit", "Lô chưa có lịch thu hoạch. Dùng Phân công hoặc Dời lịch.");
        if (qcUserId is not null && qcUserId == current?.QcUserId)
            throw new BusinessRuleException("harvest.same_qc", "Chọn một người khác người đang được phân.");
        var today = HarvestQcRules.VnDay(now);
        if (visit.StartedAt is null && visit.SlotCode is { } slot && QcScheduleSlots.EndTimeVn(visit.ScheduledDate, slot) <= now)
            throw new BusinessRuleException("harvest.slot_passed", "Khung hẹn đã qua. Dời lịch để mời người kiểm.");
        if (visit.StartedAt is not null && visit.ScheduledDate < today)
        {
            // Buổi đang dở từ ngày trước: người mới được điều phối khẩn trong hôm nay.
            visit.ScheduledDate = today;
            visit.SlotCode = null;
            visit.ScheduleVersion++;
        }

        if (current is not null) await planner.ReleaseAsync(current, "Reassigned", reason, ct);
        await planner.ResolveOpenAsync(batch.BatchId, [HarvestIncidentKinds.LocationCheck], "Superseded", me.UserId, reason, null, ct, "Cancelled");
        await planner.ResolveOpenAsync(batch.BatchId,
            [
                HarvestIncidentKinds.NoConfirmedQc, HarvestIncidentKinds.QcNoShow, HarvestIncidentKinds.QcUnavailable,
                HarvestIncidentKinds.Interruption, HarvestIncidentKinds.Handover,
            ], "Replaced", me.UserId, reason, null, ct);
        await CancelManualSessionsAsync(batch.BatchId, now, ct);
        var next = await planner.AssignByAdminAsync(batch, visit, qcUserId, current?.QcUserId, ct);
        visit.WaitUntil = null;
        visit.UpdatedAt = now;
        if (visit.StartedAt is not null)
        {
            // Người mới xem phần việc còn lại rồi bấm Tiếp tục; trước đó không ai ghi được.
            visit.PausedAt ??= now;
            visit.PauseReason = "Handover";
            visit.PausedBy = me.UserId;
        }
        await db.SaveChangesAsync(ct);
        if (current is not null)
        {
            outbox.ToQc(current.QcUserId, batch.BatchCode, $"Lô {batch.BatchCode} đã giao cho người khác", reason,
                $"harvest:replaced:{current.QcRecordId}");
            outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Đổi người kiểm · Lô {batch.BatchCode}",
                "Quản trị viên đã phân người kiểm khác. Người mới sẽ nhận lịch và điểm danh tại trại.", $"harvest:replaced:{current.QcRecordId}");
        }
        await audit.WriteAsync("qc_assignment", next.QcRecordId, "harvest_replace", new { current?.QcRecordId, current?.QcUserId },
            new { batch.BatchCode, next.QcUserId, reason }, ct);
    }

    private async Task MoveVisitAsync(Batch batch, DateOnly date, string? slot, string reason, int? version, long? siteId, long? qcUserId,
        CancellationToken ct)
    {
        RequireRunnable(batch);
        var now = clock.GetUtcNow();
        slot = string.IsNullOrWhiteSpace(slot) ? null : slot;
        if (date < HarvestQcRules.VnDay(now) ||
            slot is not null && (!QcScheduleSlots.IsValid(slot) || HarvestQcRules.SlotStart(date, slot) <= now))
            throw new BusinessRuleException("harvest.invalid_slot", "Chọn ngày và khung giờ còn ở phía trước.");
        var existing = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
        // Đang cân thì không đổi lịch: lịch mới sẽ tước quyền người đang làm mà không khoá lượt đo dở.
        if (batch.HarvestStartedAt is not null || existing?.StartedAt is not null)
            throw new BusinessRuleException("harvest.already_started", "Buổi kiểm đã bắt đầu nên không đổi lịch được. Cần thì đổi người kiểm.");
        var visit = existing ?? await planner.EnsureVisitAsync(batch, date, slot, now, ct);
        // Lô chưa có kế hoạch thì màn hình chưa có phiên bản lịch nào để so.
        if (existing is not null && version is { } expected && expected != visit.ScheduleVersion)
            throw new ConflictException("harvest.schedule_changed", "Lịch vừa được đổi. Tải lại rồi quyết định.");
        if (siteId is { } id) HarvestPlanner.Snapshot(visit, await planner.RequireSiteAsync(batch, id, ct));
        else if (visit.SiteLatitude is null) HarvestPlanner.Snapshot(visit, await planner.MeetingSiteAsync(batch, ct));

        var old = await planner.MoveAsync(batch, visit, date, slot, me.UserId, reason, ct);
        if (qcUserId is not null) await planner.AssignByAdminAsync(batch, visit, qcUserId, null, ct);
        else await planner.AutoAssignAsync(batch, visit, ct, old?.QcUserId);
    }

    public async Task<HarvestVisitView> ReplaceAsync(string batchCode, HarvestReplaceQcRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await WriteAsync(async () =>
        {
            await ReplaceQcAsync(await BatchAsync(batchCode, ct), req.ExpectedAssignmentId, req.QcUserId, RequireNote(req.Reason), ct);
            return true;
        }, ct);
        return await ViewAsync(batchCode, ct);
    }

    public async Task<HarvestVisitView> RescheduleAsync(string batchCode, HarvestRescheduleRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await WriteAsync(async () =>
        {
            await MoveVisitAsync(await BatchAsync(batchCode, ct), req.Date, req.SlotCode, RequireNote(req.Reason), req.ScheduleVersion, req.SiteId,
                req.QcUserId, ct);
            return true;
        }, ct);
        return await ViewAsync(batchCode, ct);
    }

    /// <summary>Chỉ có hiệu lực cho đúng người, lịch và phiên bản đã gửi yêu cầu. Không điền toạ độ giả hay sửa giờ.</summary>
    private async Task VerifyLocationAsync(Batch batch, HarvestIncident incident, bool approve, string note, CancellationToken ct)
    {
        if (incident.Kind != HarvestIncidentKinds.LocationCheck)
            throw new BusinessRuleException("harvest.action_not_allowed", "Thao tác không áp dụng cho loại sự cố này.");
        RequireOpen(incident);
        var assignment = await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct);
        var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
        if (assignment is null || assignment.QcRecordId != incident.AssignmentId || visit?.ScheduleVersion != incident.ScheduleVersion)
            throw new ConflictException("harvest.request_expired", "Yêu cầu này không còn hiệu lực vì lịch hoặc người kiểm đã đổi.");
        var now = clock.GetUtcNow();
        if (approve && HarvestQcRules.VnDay(incident.OpenedAt) != HarvestQcRules.VnDay(now))
            throw new ConflictException("harvest.request_expired", "Yêu cầu từ ngày trước không còn hiệu lực. Người kiểm điểm danh lại.");
        HarvestPlanner.Close(incident, approve ? "Approved" : "Rejected", me.UserId, note, null, now);
        if (approve)
        {
            if (!HarvestQcGate.ArrivedToday(assignment, now)) Arrive(assignment, now, "AdminVerified", null, null, me.UserId);
            await db.SaveChangesAsync(ct);
            await ArrivedAsync(batch, assignment, now, ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
            outbox.ToQc(assignment.QcUserId, batch.BatchCode, $"Yêu cầu xác minh vị trí bị từ chối · Lô {batch.BatchCode}", note,
                $"harvest:location-rejected:{incident.HarvestIncidentId}", EmailTone.Warning);
        }
    }
}
