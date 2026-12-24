using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public sealed record AdminHarvestIncident(HarvestIncidentView Incident, string BatchTitle, string BatchStatus, string? QcName, long? AssignmentId,
    int ScheduleVersion, DateOnly? ScheduledDate, string? SlotCode, HarvestProgress Progress);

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

    public async Task<IReadOnlyList<AdminHarvestIncident>> AdminListAsync(string? filter, string? batchCode, string? kind, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var query = db.HarvestIncidents.AsNoTracking().AsQueryable();
        query = (filter ?? "open") switch
        {
            "all" => query,
            "urgent" => query.Where(i => (i.Status == "Open" || i.Status == "AwaitingDeathRecord") && i.Severity == "Urgent"),
            "overdue" => query.Where(i => (i.Status == "Open" || i.Status == "AwaitingDeathRecord") && i.DueAt != null && i.DueAt <= now),
            _ => query.Where(i => i.Status == "Open" || i.Status == "AwaitingDeathRecord"),
        };
        if (!string.IsNullOrWhiteSpace(batchCode))
            query = query.Where(i => db.Batches.Any(b => b.BatchId == i.BatchId && b.BatchCode == batchCode));
        if (!string.IsNullOrWhiteSpace(kind)) query = query.Where(i => i.Kind == kind);
        var rows = await query.OrderByDescending(i => i.Severity == "Urgent").ThenBy(i => i.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(i => i.HarvestIncidentId).Take(200).ToListAsync(ct);
        var views = await ViewsAsync(rows, Viewer.Admin, ct);

        var result = new List<AdminHarvestIncident>(rows.Count);
        var cache = new Dictionary<long, (Batch Batch, QcAssignment? Assignment, string? Name, HarvestVisit? Visit, HarvestProgress Progress)>();
        for (var index = 0; index < rows.Count; index++)
        {
            var id = rows[index].BatchId;
            if (!cache.TryGetValue(id, out var info))
            {
                var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == id, ct);
                var assignment = await HarvestQcGate.CurrentAsync(db, id, ct);
                var name = assignment is null ? null : await db.AppUsers.Where(u => u.UserId == assignment.QcUserId).Select(u => u.FullName).SingleAsync(ct);
                var visit = await db.HarvestVisits.AsNoTracking().SingleOrDefaultAsync(v => v.BatchId == id, ct);
                cache[id] = info = (batch, assignment, name, visit, await ProgressAsync(id, ct));
            }
            result.Add(new AdminHarvestIncident(views[index], info.Batch.Title, info.Batch.Status, info.Name, info.Assignment?.QcRecordId,
                info.Visit?.ScheduleVersion ?? 0, info.Visit?.ScheduledDate, info.Visit?.SlotCode, info.Progress));
        }
        return result;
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
                !await db.CrabUnits.AnyAsync(c => c.BatchId == locked.BatchId && c.InventoryStatus == "Holding", ct) &&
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
            var incident = await db.HarvestIncidents.SingleOrDefaultAsync(i => i.HarvestIncidentId == incidentId, ct)
                ?? throw new NotFoundException("harvest.incident_not_found", "Không tìm thấy sự cố.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == incident.BatchId, ct);
            await ApplyAsync(batch, incident, req, ct);
            await audit.WriteAsync("harvest_incident", incident.HarvestIncidentId, $"resolve_{req.Action.ToLowerInvariant()}", null,
                new { batch.BatchCode, incident.Kind, incident.Status, req.Note, req.Cause }, ct);
            return true;
        }, ct);
        var row = await db.HarvestIncidents.AsNoTracking().SingleAsync(i => i.HarvestIncidentId == incidentId, ct);
        return (await ViewsAsync([row], Viewer.Admin, ct))[0];
    }

    private static string RequireNote(string? note)
        => string.IsNullOrWhiteSpace(note) ? throw new BusinessRuleException("harvest.note_required", "Ghi căn cứ xử lý.") : note.Trim();

    private static void RequireOpen(HarvestIncident incident)
    {
        if (incident.Status != "Open")
            throw new ConflictException("harvest.incident_closed", "Sự cố đã được xử lý. Tải lại danh sách.");
    }

    private async Task ApplyAsync(Batch batch, HarvestIncident incident, HarvestResolveRequest req, CancellationToken ct)
    {
        switch (req.Action)
        {
            case "Approve":
            case "Reject":
                await VerifyLocationAsync(batch, incident, req.Action == "Approve", RequireNote(req.Note), ct);
                break;
            default:
                throw new BusinessRuleException("harvest.action_not_allowed", "Thao tác không áp dụng cho loại sự cố này.");
        }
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
