using System.Security.Cryptography;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Kế hoạch buổi thu hoạch, phân người kiểm và mở/đóng sự cố. Dùng chung cho thao tác của người dùng và tác vụ nền nên không phụ thuộc
/// người đăng nhập. Mọi hàm gọi trong giao dịch của bên gọi; thông báo chỉ xếp vào <see cref="HarvestOutbox"/>.
/// </summary>
public sealed class HarvestPlanner(AppDbContext db, TimeProvider clock, IAuditLog audit, QcAssignmentService qc, PlatformParameters parameters,
    PartyDirectory parties, HarvestOutbox outbox)
{
    public async Task<HarvestQcSettings> SettingsAsync(CancellationToken ct)
    {
        var snapshot = await parameters.SnapshotAsync(ct: ct);
        int Read(string key, int fallback) => snapshot.TryGetValue(key, out var value) ? (int)decimal.Truncate(value) : fallback;
        return new HarvestQcSettings(
            Read(ParamKeys.HarvestCheckInRadiusM, 200), Read(ParamKeys.HarvestCheckInEarlyMinutes, 30),
            Read(ParamKeys.HarvestLocationMaxAgeSeconds, 120), Read(ParamKeys.HarvestLocationMaxAccuracyM, 100));
    }

    /// <summary>
    /// Khung mặc định 08:00 của ngày dự kiến; ngày đã qua hoặc khung đã bắt đầu thì lấy khung gần nhất còn lại, không đặt hạn trong quá khứ.
    /// </summary>
    public static (DateOnly Date, string Slot) PickSlot(DateOnly preferred, DateTimeOffset now)
    {
        var today = HarvestQcRules.VnDay(now);
        var date = preferred < today ? today : preferred;
        if (HarvestQcRules.SlotStart(date, QcScheduleSlots.DefaultSlotCode) > now) return (date, QcScheduleSlots.DefaultSlotCode);
        var later = QcScheduleSlots.All.FirstOrDefault(s => HarvestQcRules.SlotStart(date, s.Code) > now);
        return later is null ? (date.AddDays(1), QcScheduleSlots.DefaultSlotCode) : (date, later.Code);
    }

    /// <summary>
    /// Điểm hẹn là trại gắn với Lô: địa điểm xuất hàng của Lô nếu có toạ độ, nếu không thì trại duy nhất của hộ. Hộ có nhiều trại mà
    /// Lô chưa chỉ rõ thì để trống để Admin chọn.
    /// </summary>
    public async Task<PartySite?> MeetingSiteAsync(Batch batch, CancellationToken ct)
    {
        if (batch.DispatchSiteId is { } dispatchId)
        {
            var dispatch = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == dispatchId, ct);
            if (dispatch is { Latitude: not null, Longitude: not null }) return dispatch;
        }
        var partyId = await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
        var farms = await db.PartySites.AsNoTracking()
            .Where(s => s.PartyId == partyId && s.SiteType == "Farm" && s.Status == "Active" && s.Latitude != null && s.Longitude != null)
            .Take(2).ToListAsync(ct);
        return farms.Count == 1 ? farms[0] : null;
    }

    public static void Snapshot(HarvestVisit visit, PartySite? site)
    {
        visit.SiteId = site?.PartyRecordId;
        visit.SiteName = site?.Name;
        visit.SiteLatitude = site?.Latitude;
        visit.SiteLongitude = site?.Longitude;
    }

    public async Task<HarvestVisit> EnsureVisitAsync(Batch batch, DateOnly date, string? slot, DateTimeOffset now, CancellationToken ct)
    {
        var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
        if (visit is not null) return visit;
        visit = new HarvestVisit
        {
            BatchId = batch.BatchId, ScheduledDate = date, SlotCode = slot, ScheduleVersion = 1,
            // Lô đã bắt đầu thu hoạch (kể cả đã sang thanh lý) thì không bắt đầu lại.
            StartedAt = batch.HarvestStartedAt ?? (batch.Status is "Harvesting" ? now : null), CreatedAt = now, UpdatedAt = now,
        };
        Snapshot(visit, await MeetingSiteAsync(batch, ct));
        db.HarvestVisits.Add(visit);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("harvest_visit", visit.HarvestVisitId, "plan", null, new { batch.BatchCode, date, slot, visit.SiteId }, ct);
        if (visit.SiteLatitude is null)
            outbox.ToAdmins($"Lô {batch.BatchCode} chưa có điểm hẹn thu hoạch",
                "Chưa xác định được toạ độ trại của Lô. Chọn địa điểm cho buổi thu hoạch để người kiểm điểm danh được.",
                $"harvest:site:{visit.HarvestVisitId}");
        return visit;
    }

    private static string Round(HarvestVisit visit) => $"H{visit.HarvestVisitId}:{visit.ScheduleVersion}";

    private static string When(HarvestVisit visit)
        => visit.SlotCode is null ? "điều phối khẩn, đến trại sớm nhất có thể"
            : $"{QcScheduleSlots.Label(visit.SlotCode)} ngày {visit.ScheduledDate:dd/MM/yyyy}";

    private async Task<IReadOnlyList<long>> EligibleAsync(Batch batch, HarvestVisit visit, IReadOnlyCollection<long>? exclude, CancellationToken ct)
    {
        var eligible = visit.SlotCode is { } slot
            ? await qc.EligibleForSlotAsync(batch.BatchId, visit.ScheduledDate, slot, exclude, visit.SiteId, ct)
            : await qc.EligibleAsync(batch.BatchId, exclude, ct);
        // Người đang kiểm lần hai các con bị giữ của Lô không được nhận luôn buổi cân.
        var second = await db.QcAssignments.Where(a => a.BatchId == batch.BatchId && a.AssignmentKind == QcAssignmentKinds.SecondReview && a.Status == "Assigned")
            .Select(a => a.QcUserId).ToListAsync(ct);
        return eligible.Except(second).ToList();
    }

    /// <summary>Mời người kiểm theo chính sách phản hồi. Hết người, hết lượt hoặc quá gấp thì mở sự cố cho Admin.</summary>
    public async Task<QcAssignment?> AutoAssignAsync(Batch batch, HarvestVisit visit, CancellationToken ct, long? prefer = null)
    {
        if (await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct) is not null) return null;
        var now = clock.GetUtcNow();
        var settings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        DateTimeOffset due;
        if (visit.SlotCode is { } slot)
        {
            var window = QcResponsePolicy.EvaluateAutoResponseWindow(now, visit.ScheduledDate, slot, settings);
            if (!window.CanAutoAssign)
                return await NoQcAsync(batch, visit, QcResponsePolicy.DescribeWaitingReason(window.WaitingReason, visit.SiteName), ct);
            due = window.ResponseDueAt!.Value;
        }
        else due = now.AddMinutes(settings.AdminUrgentMinutes);

        var round = Round(visit);
        var tried = await db.QcAssignments.Where(a => a.AssignmentKind == QcAssignmentKinds.GradingSession && a.TargetType == "Batch" &&
                a.TargetId == batch.BatchId && a.ScheduleRoundKey == round)
            .Select(a => new { a.QcUserId, a.AssignmentSource }).ToListAsync(ct);
        var automatic = tried.Count(a => a.AssignmentSource is QcResponsePolicy.SourceAutoSchedule or QcResponsePolicy.SourceAutoReassign);
        if (automatic >= settings.AutoAssignMaxAttempts)
            return await NoQcAsync(batch, visit, "Đã hết lượt mời tự động.", ct);
        var eligible = await EligibleAsync(batch, visit, tried.Select(a => a.QcUserId).ToList(), ct);
        if (eligible.Count == 0)
            return await NoQcAsync(batch, visit, "Không còn người kiểm phù hợp ở khung giờ và địa bàn này.", ct);
        var chosen = prefer is { } wanted && eligible.Contains(wanted) ? wanted : eligible[RandomNumberGenerator.GetInt32(eligible.Count)];
        return await CreateAsync(batch, visit, chosen,
            tried.Count == 0 ? QcResponsePolicy.SourceAutoSchedule : QcResponsePolicy.SourceAutoReassign, due, tried.Count + 1, ct);
    }

    /// <summary>Admin chọn người (hoặc để hệ thống chọn trong nhóm đủ điều kiện). Lời mời khẩn, phải nhận và điểm danh lại.</summary>
    public async Task<QcAssignment> AssignByAdminAsync(Batch batch, HarvestVisit visit, long? qcUserId, long? excludeQcUserId, CancellationToken ct)
    {
        var exclude = excludeQcUserId is { } old ? new[] { old } : null;
        var eligible = await EligibleAsync(batch, visit, exclude, ct);
        if (qcUserId is { } chosen && !eligible.Contains(chosen))
            throw new BusinessRuleException("harvest.qc_not_eligible",
                "Người này không nhận được buổi kiểm: trùng lịch, khác địa bàn, có quan hệ với Lô hoặc đang kiểm lần hai.");
        if (eligible.Count == 0)
            throw new BusinessRuleException("harvest.no_replacement", "Không còn người kiểm phẩm nào đủ điều kiện cho buổi này.");
        var settings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        var now = clock.GetUtcNow();
        var due = visit.SlotCode is { } slot
            ? QcResponsePolicy.ComputeAdminUrgentDueAt(now, visit.ScheduledDate, slot, settings.AdminUrgentMinutes)
            : now.AddMinutes(settings.AdminUrgentMinutes);
        if (due <= now) due = now.AddMinutes(settings.AdminUrgentMinutes);
        return await CreateAsync(batch, visit, qcUserId ?? eligible[RandomNumberGenerator.GetInt32(eligible.Count)],
            QcResponsePolicy.SourceAdminUrgent, due, null, ct);
    }

    private async Task<QcAssignment> CreateAsync(Batch batch, HarvestVisit visit, long qcUserId, string source, DateTimeOffset due, int? attempt,
        CancellationToken ct)
    {
        var assignment = new QcAssignment
        {
            AssignmentKind = QcAssignmentKinds.GradingSession, BatchId = batch.BatchId, TargetType = "Batch", TargetId = batch.BatchId,
            QcUserId = qcUserId, AssignedAt = clock.GetUtcNow(), Status = "Assigned", SchedulePurpose = "Harvest",
            ScheduledDate = visit.SlotCode is null ? null : visit.ScheduledDate, ScheduledSlotCode = visit.SlotCode,
            ScheduleSiteId = visit.SiteId, ScheduleVersion = visit.ScheduleVersion, ResponseStatus = "Pending", ResponseDueAt = due,
            AttemptNo = attempt, ScheduleRoundKey = Round(visit), AssignmentSource = source,
        };
        db.QcAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "harvest_assign", null,
            new { batch.BatchCode, qcUserId, source, visit.ScheduleVersion }, ct);
        outbox.ToQc(qcUserId, batch.BatchCode, $"Lịch kiểm thu hoạch Lô {batch.BatchCode}",
            $"Bạn được mời kiểm thu hoạch: {When(visit)}{(visit.SiteName is null ? "" : $" tại {visit.SiteName}")}. Nhận hoặc từ chối lịch trên web.",
            $"harvest:assign:{assignment.QcRecordId}");
        return assignment;
    }

    /// <summary>Kết thúc phân công cũ để người đó mất quyền ngay.</summary>
    public async Task ReleaseAsync(QcAssignment assignment, string status, string reason, CancellationToken ct)
    {
        assignment.Status = status;
        assignment.CompletedAt = clock.GetUtcNow();
        assignment.ChangeReason = reason.Length > 500 ? reason[..500] : reason;
        await db.SaveChangesAsync(ct);
    }

    private async Task<QcAssignment?> NoQcAsync(Batch batch, HarvestVisit visit, string? reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var urgent = visit.SlotCode is not { } slot || HarvestQcRules.SlotStart(visit.ScheduledDate, slot) - now <= TimeSpan.FromHours(2);
        await OpenAsync(batch, visit, HarvestIncidentKinds.NoConfirmedQc, urgent, $"{reason} Buổi: {When(visit)}.", ct);
        return null;
    }

    /// <summary>
    /// Mỗi Lô chỉ một sự cố mở cho một loại: gọi lại thì giữ sự cố cũ và chỉ nâng mức khẩn. Sự cố khẩn mới hoặc vừa nâng mức thì báo Admin.
    /// </summary>
    public async Task<HarvestIncident> OpenAsync(Batch batch, HarvestVisit? visit, string kind, bool urgent, string? note, CancellationToken ct,
        long? reportedBy = null, string reporterRole = "System", Action<HarvestIncident>? fill = null)
    {
        var now = clock.GetUtcNow();
        var assignment = await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct);
        var incident = await db.HarvestIncidents.SingleOrDefaultAsync(i => i.BatchId == batch.BatchId && i.Kind == kind &&
            i.Status == "Open" && i.CrabUnitId == null, ct);
        var escalated = false;
        if (incident is null)
        {
            incident = new HarvestIncident
            {
                BatchId = batch.BatchId, Kind = kind, Status = "Open", Severity = urgent ? "Urgent" : "Normal", OpenedAt = now,
                ReportedBy = reportedBy, ReporterRole = reporterRole, AssignmentId = assignment?.QcRecordId,
                ScheduleVersion = visit?.ScheduleVersion ?? 0, Note = note is { Length: > 500 } ? note[..500] : note, UpdatedAt = now,
                DueAt = urgent ? now + HarvestQcRules.AckRemindAfter : null,
            };
            fill?.Invoke(incident);
            db.HarvestIncidents.Add(incident);
            escalated = urgent;
        }
        else
        {
            if (urgent && incident.Severity != "Urgent")
            {
                incident.Severity = "Urgent";
                incident.DueAt = now + HarvestQcRules.AckRemindAfter;
                incident.AcknowledgedAt = null;
                incident.AcknowledgedBy = null;
                escalated = true;
            }
            fill?.Invoke(incident);
            incident.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        if (escalated)
        {
            incident.LastRemindedAt = now;
            await db.SaveChangesAsync(ct);
            outbox.ToAdmins($"Khẩn: {HarvestIncidentKinds.Label(kind)} · Lô {batch.BatchCode}", incident.Note ?? "Cần xử lý sự cố buổi thu hoạch.",
                $"harvest:urgent:{incident.HarvestIncidentId}", EmailTone.Danger);
        }
        return incident;
    }

    /// <summary>Điểm hẹn Admin chọn phải là trại đang hoạt động, có toạ độ của đúng hộ nuôi.</summary>
    public async Task<PartySite> RequireSiteAsync(Batch batch, long siteId, CancellationToken ct)
    {
        var partyId = await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
        return await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == siteId && s.PartyId == partyId &&
                   s.SiteType == "Farm" && s.Status == "Active" && s.Latitude != null && s.Longitude != null, ct)
               ?? throw new BusinessRuleException("harvest.invalid_site", "Chọn một trại đang hoạt động, có toạ độ của hộ nuôi Lô này.");
    }

    /// <summary>
    /// Đổi ngày hoặc khung: tăng phiên bản, thu hồi lời mời cũ và đóng cảnh báo của lịch cũ. Trả phân công vừa thu hồi; bên gọi quyết
    /// định có mời lại ngay không.
    /// </summary>
    public async Task<QcAssignment?> MoveAsync(Batch batch, HarvestVisit visit, DateOnly date, string? slot, long? resolvedBy, string reason,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var current = await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct);
        if (current is not null) await ReleaseAsync(current, "Reassigned", reason, ct);
        await ResolveOpenAsync(batch.BatchId, [HarvestIncidentKinds.LocationCheck], "Superseded", resolvedBy, reason, null, ct, "Cancelled");
        await ResolveOpenAsync(batch.BatchId,
            [
                HarvestIncidentKinds.NoConfirmedQc, HarvestIncidentKinds.QcNoShow, HarvestIncidentKinds.QcUnavailable, HarvestIncidentKinds.SiteNotReady,
                HarvestIncidentKinds.FarmerAbsent, HarvestIncidentKinds.Interruption, HarvestIncidentKinds.VisitMissed, HarvestIncidentKinds.RescheduleRequest,
            ], "Rescheduled", resolvedBy, reason, null, ct);
        visit.ScheduledDate = date;
        visit.SlotCode = slot;
        visit.ScheduleVersion++;
        visit.NotifiedT60At = null;
        visit.NotifiedT15At = null;
        visit.WaitUntil = null;
        visit.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("harvest_visit", visit.HarvestVisitId, "reschedule", null,
            new { batch.BatchCode, date, slot, visit.ScheduleVersion, reason }, ct);
        outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Đổi lịch thu hoạch Lô {batch.BatchCode}", $"Lịch mới: {When(visit)}. Lý do: {reason}",
            $"harvest:moved:{visit.HarvestVisitId}:{visit.ScheduleVersion}");
        if (current is not null)
            outbox.ToQc(current.QcUserId, batch.BatchCode, $"Lịch kiểm Lô {batch.BatchCode} đã đổi",
                $"Lịch cũ không còn hiệu lực. Lịch mới: {When(visit)}.", $"harvest:moved:{visit.HarvestVisitId}:{visit.ScheduleVersion}");
        return current;
    }

    /// <summary>Gia hạn lưu nuôi được duyệt: dời buổi chưa bắt đầu theo ngày mới, tác vụ nền mời người kiểm khi còn 48 giờ.</summary>
    public async Task MoveForExtensionAsync(Batch batch, DateOnly newEnd, long decidedBy, CancellationToken ct)
    {
        var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
        if (visit is null || visit.StartedAt is not null) return;
        var (date, slot) = PickSlot(newEnd, clock.GetUtcNow());
        if (date == visit.ScheduledDate) return;
        await MoveAsync(batch, visit, date, slot, decidedBy, "Gia hạn lưu nuôi", ct);
    }

    public async Task ResolveOpenAsync(long batchId, string[] kinds, string resolution, long? resolvedBy, string? note, string? cause, CancellationToken ct,
        string status = "Resolved")
    {
        var now = clock.GetUtcNow();
        var open = await db.HarvestIncidents.Where(i => i.BatchId == batchId && i.Status == "Open" && i.CrabUnitId == null && kinds.Contains(i.Kind))
            .ToListAsync(ct);
        foreach (var incident in open) Close(incident, resolution, resolvedBy, note, cause, now, status);
        if (open.Count > 0) await db.SaveChangesAsync(ct);
    }

    public static void Close(HarvestIncident incident, string resolution, long? resolvedBy, string? note, string? cause, DateTimeOffset now,
        string status = "Resolved")
    {
        incident.Status = status;
        incident.Resolution = resolution;
        incident.ResolvedBy = resolvedBy;
        incident.ResolvedAt = now;
        incident.ResolutionNote = note is { Length: > 500 } ? note[..500] : note;
        incident.Cause = cause ?? incident.Cause;
        incident.UpdatedAt = now;
    }
}
