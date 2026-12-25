using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Đọc lịch QC cho Admin và chủ hộ. Lịch lấy thẳng từ các việc đã giao (qc_record), không có bảng lịch thứ hai.
/// Chủ hộ chỉ thấy lịch đã được QC nhận.
/// </summary>
public sealed class QcScheduleService(AppDbContext db, ICurrentUser me, TimeProvider clock, MidCycleVisitScheduler scheduler)
{
    private const int MaxDays = 92;

    public async Task<QcScheduleResponse> ListAsync(QcScheduleQuery query, CancellationToken ct)
    {
        var from = query.From ?? HoldingStartPolicy.ToVnDate(clock.GetUtcNow());
        var to = query.To ?? from;
        if (to < from || to.DayNumber - from.DayNumber >= MaxDays)
            throw new BusinessRuleException("qc.schedule_range", $"Khoảng ngày không hợp lệ; xem tối đa {MaxDays} ngày một lần.");

        // Việc đã thay hoặc đã hủy chỉ hiện khi Admin lọc riêng, còn lại nằm trong lịch sử của từng việc.
        var source = query.State == QcScheduleStates.Ended ? db.QcAssignments.Where(a => a.Status == "Cancelled" || a.Status == "Reassigned") : Current();
        source = query.State == QcScheduleStates.NoSlot
            ? source.Where(a => a.ScheduledDate == null && a.Status == "Assigned")
            : source.Where(a => a.ScheduledDate >= from && a.ScheduledDate <= to);
        if (query.QcUserId is { } qcUserId) source = source.Where(a => a.QcUserId == qcUserId);
        if (!string.IsNullOrWhiteSpace(query.Kind)) source = source.Where(a => a.AssignmentKind == query.Kind);
        if (!string.IsNullOrWhiteSpace(query.Batch))
        {
            var code = query.Batch.Trim();
            source = source.Where(a => db.Batches.Any(b => b.BatchId == a.BatchId && b.BatchCode.Contains(code)));
        }
        var rows = await DescribeAsync(await source.AsNoTracking().ToListAsync(ct), ct);
        if (!string.IsNullOrWhiteSpace(query.Site))
            rows = rows.Where(r => r.SiteName?.Contains(query.Site.Trim(), StringComparison.CurrentCultureIgnoreCase) == true).ToList();
        if (!string.IsNullOrWhiteSpace(query.State)) rows = rows.Where(r => r.State == query.State).ToList();
        rows = [.. rows.OrderBy(r => r.ScheduledDate ?? DateOnly.MaxValue).ThenBy(r => r.StartsAt).ThenBy(r => r.AssignmentId)];

        int Count(string state) => rows.Count(r => r.State == state);
        var totals = new QcScheduleTotals(rows.Count - Count(QcScheduleStates.Proposed), Count(QcScheduleStates.Pending), Count(QcScheduleStates.Accepted),
            Count(QcScheduleStates.InProgress), Count(QcScheduleStates.Overdue), Count(QcScheduleStates.NoSlot), Count(QcScheduleStates.Proposed),
            Count(QcScheduleStates.Completed), Count(QcScheduleStates.Anomaly));
        var items = rows.Skip((int)Math.Min((long)(query.Page - 1) * query.PageSize, int.MaxValue)).Take(query.PageSize).ToList();
        return new QcScheduleResponse(from, to, await scheduler.IsAutoAssignOnAsync(ct), totals, await AttentionAsync(ct), items, query.Page, query.PageSize, rows.Count);
    }

    /// <summary>
    /// Việc đang có hiệu lực. Đơn mua đã lập phiếu nhận thì phiếu nhận là việc đang chạy của cùng chuyến đó,
    /// đề nghị đổi lịch đã được nhận thì lịch mới đã thay chỗ, nên hai loại này không đếm lại.
    /// </summary>
    private IQueryable<QcAssignment> Current()
        => db.QcAssignments.Where(a => (a.Status == "Assigned" || a.Status == "Completed") &&
            !(a.Status == "Completed" && ((a.TargetType == "ProcurementOrder" && a.LinkedReceiptId != null) || a.TargetType == "ProcurementOrderReschedule")));

    public async Task<QcScheduleDetail> DetailAsync(long assignmentId, CancellationToken ct)
    {
        var assignment = await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(a => a.QcRecordId == assignmentId, ct)
                         ?? throw new NotFoundException("qc.assignment_not_found", "Không tìm thấy việc QC.");
        var related = await db.QcAssignments.AsNoTracking()
            .Where(a => a.AssignmentKind == assignment.AssignmentKind && a.BatchId == assignment.BatchId &&
                ((a.TargetType == assignment.TargetType && a.TargetId == assignment.TargetId) ||
                 (assignment.LinkedPoId != null && a.LinkedPoId == assignment.LinkedPoId)))
            .OrderBy(a => a.QcRecordId).ToListAsync(ct);
        var rows = await DescribeAsync(related, ct);
        var visit = assignment is { AssignmentKind: QcAssignmentKinds.SiteVisit, TargetType: "Batch" } ? await VisitAsync(assignment.BatchId, ct) : null;
        return new QcScheduleDetail(rows.Single(r => r.AssignmentId == assignmentId), rows, visit);
    }

    public async Task<AdminVisitResponse> VisitAsync(string batchCode, CancellationToken ct)
        => await VisitAsync(await db.Batches.AsNoTracking().Where(b => b.BatchCode == batchCode).Select(b => (long?)b.BatchId).SingleOrDefaultAsync(ct)
                            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô."), ct);

    private async Task<AdminVisitResponse> VisitAsync(long batchId, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == batchId, ct);
        var round = await db.QcVisitDispatches.AsNoTracking().Where(d => d.BatchId == batchId).OrderByDescending(d => d.RoundNo).FirstOrDefaultAsync(ct);
        var assignments = await db.QcAssignments.AsNoTracking()
            .Where(a => a.BatchId == batchId && a.AssignmentKind == QcAssignmentKinds.SiteVisit && a.TargetType == "Batch").OrderBy(a => a.QcRecordId).ToListAsync(ct);
        var rows = await DescribeAsync(assignments, ct);
        var active = assignments.SingleOrDefault(a => a.Status == "Assigned");
        var alerts = await db.QcVisitAlerts.AsNoTracking().Where(a => a.BatchId == batchId).OrderByDescending(a => a.AlertId)
            .Select(a => new VisitAlertResponse(a.Kind, a.Level, a.Message, a.OpenedAt, a.UrgentAt, a.ClosedAt, a.CloseReason)).ToListAsync(ct);
        var due = await MidCycleDue.LoadAsync(db, batch, clock.GetUtcNow(), ct);
        var (siteId, _) = await scheduler.ResolveSiteAsync(batch, ct);
        var site = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == (active != null ? active.ScheduleSiteId ?? siteId : siteId), ct);
        var handler = round?.HandledBy is { } handledBy ? await db.AppUsers.Where(u => u.UserId == handledBy).Select(u => u.FullName).SingleAsync(ct) : null;
        var autoOn = await scheduler.IsAutoAssignOnAsync(ct);
        var eligibleAt = round?.EligibleAt ?? due.EligibleAt;
        return new AdminVisitResponse(batch.BatchCode, round?.State ?? "NotDue", round?.Reason, VisitReasons.Describe(round?.Reason), round?.Version ?? 0,
            round?.RoundKey, round?.RoundNo, autoOn, due.HalfCycleAt, eligibleAt, eligibleAt + MidCycleVisitPolicy.Grace, site?.Name, site?.FullAddress,
            round?.RequestReason, handler, round?.HandledAt, active is null ? null : rows.Single(r => r.AssignmentId == active.QcRecordId), rows, alerts,
            round is null ? [] : MidCycleVisitScheduler.AllowedActions(round, active, autoOn));
    }

    // ---------- Cần xử lý ----------

    private async Task<IReadOnlyList<QcScheduleAttention>> AttentionAsync(CancellationToken ct)
    {
        var autoOn = await scheduler.IsAutoAssignOnAsync(ct);
        var open = await db.QcVisitAlerts.AsNoTracking().Where(a => a.ClosedAt == null).ToListAsync(ct);
        var alerted = open.Select(a => a.DispatchId).ToList();
        var rounds = (await db.QcVisitDispatches.AsNoTracking()
            .Where(d => d.State == VisitStates.NeedsAdmin || alerted.Contains(d.DispatchId)).ToListAsync(ct)).ToDictionary(d => d.DispatchId);
        // Vòng chờ Admin mà chưa tới mức cảnh báo (ví dụ tự phân đang tắt) vẫn là việc cần làm.
        var incidents = open.Select(a => (Round: rounds[a.DispatchId], a.Kind, a.Level, a.Message, OpenedAt: (DateTimeOffset?)a.OpenedAt))
            .Concat(rounds.Values.Where(d => d.State == VisitStates.NeedsAdmin && !alerted.Contains(d.DispatchId)).Select(d =>
                (Round: d, Kind: VisitAlertKinds.NoConfirmedQc, Level: "Normal", Message: VisitReasons.Describe(d.Reason) ?? "Cần Admin bố trí QC.", OpenedAt: d.EscalatedAt)))
            .ToList();

        var visitBatches = incidents.Select(i => i.Round.BatchId).ToHashSet();
        var assigned = await db.QcAssignments.AsNoTracking().Where(a => a.Status == "Assigned").ToListAsync(ct);
        var active = assigned.Where(a => a is { AssignmentKind: QcAssignmentKinds.SiteVisit, TargetType: "Batch" }).ToDictionary(a => a.BatchId);
        var live = await DescribeAsync(assigned, ct);
        var rowOf = live.ToDictionary(r => r.AssignmentId);
        var batches = await db.Batches.AsNoTracking().Where(b => visitBatches.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, ct);

        var result = new List<QcScheduleAttention>();
        foreach (var (round, kind, level, message, openedAt) in incidents)
        {
            var batch = batches[round.BatchId];
            var assignment = active.GetValueOrDefault(round.BatchId);
            var visit = assignment is null ? null : rowOf[assignment.QcRecordId];
            var (siteId, _) = await scheduler.ResolveSiteAsync(batch, ct);
            var siteName = visit?.SiteName ?? await db.PartySites.AsNoTracking().Where(s => s.PartyRecordId == siteId).Select(s => s.Name).SingleOrDefaultAsync(ct);
            result.Add(new QcScheduleAttention(kind, level, batch.BatchCode, message, round.EligibleAt, openedAt, siteName, visit?.AssignmentId,
                QcAssignmentKinds.SiteVisit, visit?.QcName, visit?.ResponseStatus == "Pending" ? visit.ResponseDueAt : null, round.RoundKey, null,
                MidCycleVisitScheduler.AllowedActions(round, assignment, autoOn)));
        }

        var covered = result.Select(a => a.BatchCode).ToHashSet();
        QcScheduleAttention Task(QcScheduleItem r, string kind, string message) => new(kind, "Normal", r.BatchCode, message, null, r.AssignedAt, r.SiteName,
            r.AssignmentId, r.Kind, r.QcName, null, r.RoundKey, r.TargetCode, []);
        result.AddRange(live.Where(r => r.State == QcScheduleStates.Overdue && !(r.Kind == QcAssignmentKinds.SiteVisit && covered.Contains(r.BatchCode)))
            .Select(r => Task(r, "Overdue", $"Đã quá khung {r.SlotLabel} ngày {r.ScheduledDate:dd/MM/yyyy} mà chưa có kết quả.")));
        result.AddRange(await IncomingWithoutQcAsync(ct));
        result.AddRange(live.Where(r => r.State == QcScheduleStates.NoSlot && r.TargetType != "GoodsReceipt")
            .Select(r => Task(r, "NoSlot", "Đã giao QC nhưng chưa có khung giờ, nên hệ thống chưa thể tránh trùng lịch cho việc này.")));

        static int Rank(QcScheduleAttention a) => a.Kind == "NoSlot" ? 3 : a.Level switch { "Urgent" => 0, "Early" => 1, _ => 2 };
        return [.. result.OrderBy(Rank).ThenBy(a => a.EligibleAt ?? a.OpenedAt)];
    }

    /// <summary>Đơn mua chưa có QC hoặc QC báo sự cố: thao tác vẫn ở trang Lô, ở đây chỉ để không bị bỏ sót.</summary>
    private async Task<IReadOnlyList<QcScheduleAttention>> IncomingWithoutQcAsync(CancellationToken ct)
        => (await db.ProcurementOrders.AsNoTracking()
                .Where(p => p.Status != "Cancelled" && (p.ScheduleStatus == "WaitingForQc" || p.ScheduleStatus == "IncidentReported"))
                .Join(db.Batches, p => p.BatchId, b => b.BatchId, (p, b) => new { p.PoNo, p.ScheduleStatus, p.ScheduleWaitingDetail, p.ScheduleIncidentNote, p.UpdatedAt, b.BatchCode, b.Status })
                .Where(x => x.Status != "Closed" && x.Status != "Cancelled" && x.Status != "Liquidating" && x.Status != "Settling")
                .ToListAsync(ct))
            .Select(x => new QcScheduleAttention("IncomingNeedsQc", "Normal", x.BatchCode,
                x.ScheduleStatus == "IncidentReported" ? $"QC báo sự cố ở đơn {x.PoNo}: {x.ScheduleIncidentNote}" : $"Đơn {x.PoNo} chưa có QC. {x.ScheduleWaitingDetail}".Trim(),
                null, x.UpdatedAt, null, null, QcAssignmentKinds.IncomingInspection, null, null, null, x.PoNo, []))
            .ToList();

    // ---------- Mô tả việc ----------

    private async Task<List<QcScheduleItem>> DescribeAsync(List<QcAssignment> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var now = clock.GetUtcNow();
        var batchIds = rows.Select(r => r.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)).Select(b => new { b.BatchId, b.BatchCode, b.OperatorId, b.DispatchSiteId })
            .ToDictionaryAsync(b => b.BatchId, ct);
        var qcIds = rows.Select(r => r.QcUserId).Distinct().ToList();
        var names = await db.AppUsers.AsNoTracking().Where(u => qcIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);

        var orderIds = rows.Where(r => r.TargetType is "ProcurementOrder" or "ProcurementOrderReschedule").Select(r => r.TargetId).Distinct().ToList();
        var orders = await db.ProcurementOrders.AsNoTracking().Where(p => orderIds.Contains(p.SupplyRecordId))
            .Select(p => new { p.SupplyRecordId, p.PoNo, p.ScheduleArrivedAt }).ToDictionaryAsync(p => p.SupplyRecordId, ct);
        var receiptIds = rows.Where(r => r.TargetType == "GoodsReceipt").Select(r => r.TargetId).Distinct().ToList();
        var receipts = await db.GoodsReceipts.AsNoTracking().Where(r => receiptIds.Contains(r.SupplyRecordId))
            .Select(r => new { r.SupplyRecordId, r.ReceiptNo, r.SiteId, Started = db.QcInspections.Any(i => i.GoodsReceiptId == r.SupplyRecordId) })
            .ToDictionaryAsync(r => r.SupplyRecordId, ct);

        // Việc chưa ghi địa điểm thì lấy trại của hộ, và chỉ để hiển thị.
        var operatorIds = batches.Values.Select(b => b.OperatorId).Distinct().ToList();
        var farms = (await (from o in db.Operators.AsNoTracking()
                join s in db.PartySites.AsNoTracking() on o.PartyId equals s.PartyId
                where operatorIds.Contains(o.OperatorId) && s.SiteType == "Farm" && s.Status == "Active"
                orderby s.IsDefault descending, s.PartyRecordId
                select new { o.OperatorId, Site = s }).ToListAsync(ct))
            .GroupBy(x => x.OperatorId).ToDictionary(g => g.Key, g => g.First().Site);
        var siteIds = rows.Select(r => r.ScheduleSiteId).Concat(receipts.Values.Select(r => r.SiteId)).OfType<long>().Distinct().ToList();
        var sites = await db.PartySites.AsNoTracking().Where(s => siteIds.Contains(s.PartyRecordId)).ToDictionaryAsync(s => s.PartyRecordId, ct);

        var ids = rows.Where(r => r.AssignmentKind == QcAssignmentKinds.SiteVisit).Select(r => r.QcRecordId).ToList();
        var reports = await db.SiteVisitReports.AsNoTracking().Where(r => ids.Contains(r.QcAssignmentId))
            .Select(r => new { r.QcAssignmentId, r.ReportNo, r.VisitOutcome, r.CrabsSeen, r.ExpectedOccupiedBoxesCount }).ToDictionaryAsync(r => r.QcAssignmentId, ct);

        return rows.Select(r =>
        {
            var batch = batches[r.BatchId];
            var order = orders.GetValueOrDefault(r.TargetId);
            var receipt = r.TargetType == "GoodsReceipt" ? receipts.GetValueOrDefault(r.TargetId) : null;
            if (r.TargetType is not ("ProcurementOrder" or "ProcurementOrderReschedule")) order = null;
            var report = reports.GetValueOrDefault(r.QcRecordId);
            var site = (r.ScheduleSiteId ?? receipt?.SiteId) is { } siteId ? sites.GetValueOrDefault(siteId) : farms.GetValueOrDefault(batch.OperatorId);
            DateTimeOffset? start = r.ScheduledDate is { } d ? QcScheduleSlots.StartTimeVn(d, r.ScheduledSlotCode) : null;
            DateTimeOffset? end = r.ScheduledDate is { } e ? QcScheduleSlots.EndTimeVn(e, r.ScheduledSlotCode) : null;
            // Phân hạng dùng thời điểm phản hồi để điểm danh tại trại, không phải để nhận lịch.
            var started = order?.ScheduleArrivedAt is not null || receipt?.Started == true || (r.AssignmentKind == QcAssignmentKinds.GradingSession && r.RespondedAt is not null);
            var anomaly = report is not null && (report.VisitOutcome == "Anomaly" || report.CrabsSeen == 0 || report.CrabsSeen < report.ExpectedOccupiedBoxesCount);
            return new QcScheduleItem(r.QcRecordId, batch.BatchCode, r.AssignmentKind, r.SchedulePurpose, r.TargetType, order?.PoNo ?? receipt?.ReceiptNo,
                StateOf(r, start, end, started, anomaly, now), r.ScheduledDate, r.ScheduledSlotCode, QcScheduleSlots.Label(r.ScheduledSlotCode), start, end,
                site?.Name, site?.FullAddress, r.QcUserId, names.GetValueOrDefault(r.QcUserId, ""), r.Status, r.ResponseStatus, r.ResponseDueAt,
                r.RespondedAt, r.AttemptNo, r.AssignmentSource, r.AssignedAt, r.CompletedAt, r.ChangeReason, r.ScheduleRoundKey, report?.ReportNo);
        }).ToList();
    }

    private static string StateOf(QcAssignment r, DateTimeOffset? start, DateTimeOffset? end, bool started, bool anomaly, DateTimeOffset now)
    {
        if (r.Status is "Cancelled" or "Reassigned") return QcScheduleStates.Ended;
        if (r.Status == "Completed") return anomaly ? QcScheduleStates.Anomaly : QcScheduleStates.Completed;
        if (r.TargetType == "ProcurementOrderReschedule") return QcScheduleStates.Proposed;
        if (started) return QcScheduleStates.InProgress;
        if (start is null) return QcScheduleStates.NoSlot;
        if (r.ResponseStatus == "Pending") return QcScheduleStates.Pending;
        return now >= end ? QcScheduleStates.Overdue : QcScheduleStates.Accepted;
    }

    // ---------- Chủ hộ ----------

    public async Task<FarmVisitResponse> FarmVisitAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        if (!me.IsInRole(Roles.PlatformAdmin) && !await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId, ct))
            throw new ForbiddenException("batch.not_operator", "Bạn không vận hành Lô này.");

        // Chỉ lịch đã được QC nhận: lời mời đang chờ, bị từ chối hay hết hạn không trả ra đây.
        var visit = await db.QcAssignments.AsNoTracking()
            .Where(a => a.BatchId == batch.BatchId && a.AssignmentKind == QcAssignmentKinds.SiteVisit && a.TargetType == "Batch" &&
                a.ScheduledDate != null && a.ResponseStatus == "Accepted")
            .OrderByDescending(a => a.QcRecordId).FirstOrDefaultAsync(ct);
        if (visit is null) return new FarmVisitResponse("None", null, null, null, null, null, null, null);

        var site = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == visit.ScheduleSiteId, ct);
        var name = await db.AppUsers.AsNoTracking().Where(u => u.UserId == visit.QcUserId).Select(u => u.FullName).SingleAsync(ct);
        var state = visit.Status switch { "Assigned" => "Scheduled", "Completed" => "Completed", _ => "Cancelled" };
        return new FarmVisitResponse(state, visit.ScheduledDate, QcScheduleSlots.Label(visit.ScheduledSlotCode),
            QcScheduleSlots.StartTimeVn(visit.ScheduledDate!.Value, visit.ScheduledSlotCode), QcScheduleSlots.EndTimeVn(visit.ScheduledDate.Value, visit.ScheduledSlotCode),
            site?.Name, site?.FullAddress, name);
    }
}
