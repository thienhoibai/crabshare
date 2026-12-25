using System.Security.Cryptography;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Geography;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public static class QcAssignmentKinds
{
    public const string IncomingInspection = "IncomingInspection";
    public const string GradingSession = "GradingSession";
    public const string SecondReview = "SecondReview";
    public const string SiteVisit = "SiteVisit";
    public const string Dispatch = "Dispatch";
    public const string Dispute = "Dispute";
}

/// <summary>
/// Phân ngẫu nhiên Nhân viên kiểm phẩm từ pool của nền tảng (BR-017): người nuôi, nhà đầu tư và khách không chọn được người kiểm;
/// người kiểm không kiểm Lô mà mình hoặc đối tác của mình là người nuôi, nhà cung cấp hay nhà đầu tư, kể cả bên liên quan của người nuôi.
/// </summary>
public sealed record OnSiteEligibleResult(
    IReadOnlyList<long> QcUserIds,
    bool MissingSiteProvince,
    string? SiteProvinceCode,
    string? SiteProvinceName,
    bool RegionFilterEnabled);

public sealed class QcAssignmentService(AppDbContext db, PartyDirectory parties, TimeProvider clock, PlatformParameters parameters, QcNotices notices)
{
    /// <summary>
    /// Báo Admin trên web mỗi khi một việc QC vừa được phân hoặc phân lại, không phụ thuộc email. Gọi ngay sau khi lưu việc mới;
    /// lịch thăm trại tự động có thông báo riêng trong <see cref="MidCycleVisitScheduler"/>.
    /// </summary>
    public async Task NotifyAdminsAsync(QcAssignment assignment, bool replaced, CancellationToken ct)
    {
        var batchCode = await db.Batches.AsNoTracking().Where(b => b.BatchId == assignment.BatchId).Select(b => b.BatchCode).SingleAsync(ct);
        var name = await db.AppUsers.AsNoTracking().Where(u => u.UserId == assignment.QcUserId).Select(u => u.FullName).SingleAsync(ct);
        var task = assignment.AssignmentKind switch
        {
            QcAssignmentKinds.IncomingInspection => assignment.TargetType == "ProcurementOrderReschedule" ? "đổi lịch kiểm đầu vào" : "kiểm đầu vào",
            QcAssignmentKinds.GradingSession => "cân phân hạng",
            QcAssignmentKinds.SecondReview => "duyệt lần hai",
            QcAssignmentKinds.SiteVisit => assignment.TargetType == "GoodsReceipt" ? "xác minh thực địa" : "thăm trại",
            QcAssignmentKinds.Dispatch => "kiểm trước khi giao",
            _ => "xử lý khiếu nại",
        };
        var when = assignment.ScheduledDate is { } date ? $"{QcScheduleSlots.Label(assignment.ScheduledSlotCode)} ngày {date:dd/MM/yyyy}" : "chưa có khung giờ";
        await notices.ToAdminsAsync($"qc:{assignment.QcRecordId}:assigned", new QcNoticeContent(QcNoticeKinds.Assigned,
            $"{(replaced ? "Đã đổi" : "Đã phân")} QC {task} · Lô {batchCode}",
            $"{name}, {when}.{(assignment.ResponseStatus == "Pending" ? " Đang chờ QC xác nhận." : "")}",
            $"/admin/qc-schedule?batch={Uri.EscapeDataString(batchCode)}", assignment.BatchId, assignment.QcRecordId), ct);
    }

    /// <summary>Những người trong pool được kiểm Lô này (loại trại, vựa, nhà đầu tư và các bên liên quan).</summary>
    public async Task<IReadOnlyList<long>> EligibleAsync(long batchId, IReadOnlyCollection<long>? exclude, CancellationToken ct)
    {
        var pool = await db.AppUserRoles.AsNoTracking()
            .Where(r => r.RoleCode == Roles.QcInspector && r.User.Status == "Active" && !db.OperatorMembers.Any(m => m.UserId == r.UserId))
            .Select(r => new { r.UserId, r.User.PartyId }).ToListAsync(ct);
        var batch = await db.Batches.AsNoTracking()
            .Where(b => b.BatchId == batchId)
            .Select(b => new { b.ExecutorPartyId, b.SupplierPartyId, b.OperatorId })
            .SingleOrDefaultAsync(ct);
        var opPartyId = batch is null
            ? null
            : await db.Operators.AsNoTracking().Where(o => o.OperatorId == batch.OperatorId).Select(o => o.PartyId).SingleOrDefaultAsync(ct);
        var poSuppliers = await db.ProcurementOrders.AsNoTracking()
            .Where(p => p.BatchId == batchId && p.Status != "Cancelled")
            .Select(p => p.SupplierPartyId)
            .Distinct()
            .ToListAsync(ct);

        var rootParties = new HashSet<long>(poSuppliers);
        if (batch?.ExecutorPartyId is { } ep) rootParties.Add(ep);
        if (opPartyId is { } op) rootParties.Add(op);
        if (batch?.SupplierPartyId is { } sp) rootParties.Add(sp);

        var related = new HashSet<long>();
        if (rootParties.Count > 0)
        {
            var relRows = await db.RelatedParties.AsNoTracking()
                .Where(r => r.LinkedPartyId != null && (rootParties.Contains(r.PartyId) || rootParties.Contains(r.LinkedPartyId.Value)))
                .Select(r => new { r.PartyId, LinkedPartyId = r.LinkedPartyId!.Value })
                .ToListAsync(ct);
            foreach (var r in relRows)
            {
                if (rootParties.Contains(r.PartyId)) related.Add(r.LinkedPartyId);
                if (rootParties.Contains(r.LinkedPartyId)) related.Add(r.PartyId);
            }
        }

        related.UnionWith(await parties.RelatedAmongAsync(rootParties, pool.Where(q => q.PartyId != null).Select(q => q.PartyId!.Value).ToList(), ct));

        var eligible = new List<long>();
        foreach (var qc in pool)
        {
            if (exclude?.Contains(qc.UserId) == true) continue;
            if (qc.PartyId is { } partyId &&
                (rootParties.Contains(partyId) || related.Contains(partyId) || await parties.HasStakeInBatchAsync(batchId, partyId, ct)))
                continue;
            eligible.Add(qc.UserId);
        }
        return eligible;
    }

    public async Task<(PartySite? Site, VnProvinceInfo? Province)> ResolveOnSiteProvinceAsync(
        long batchId, long? siteId, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking()
            .Where(b => b.BatchId == batchId)
            .Select(b => new { b.BatchId, b.OperatorId, b.ExecutorPartyId, b.DispatchSiteId })
            .SingleOrDefaultAsync(ct);
        if (batch is null) return (null, null);

        PartySite? site = null;
        if (siteId is { } sid)
            site = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == sid, ct);
        if (site is null && batch.DispatchSiteId is { } dsid)
            site = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == dsid, ct);
        if (site is null)
        {
            var opPartyId = await db.Operators.AsNoTracking()
                .Where(o => o.OperatorId == batch.OperatorId)
                .Select(o => o.PartyId)
                .SingleOrDefaultAsync(ct);
            site = await db.PartySites.AsNoTracking()
                .Where(s => (s.PartyId == opPartyId || s.PartyId == batch.ExecutorPartyId)
                    && s.Status == "Active"
                    && (s.SiteType == "Farm" || s.SiteType == "QcStation" || s.SiteType == "Warehouse"))
                .OrderByDescending(s => s.SiteType == "Farm")
                .ThenByDescending(s => s.IsDefault)
                .ThenBy(s => s.PartyRecordId)
                .FirstOrDefaultAsync(ct);
        }

        return (site, VnProvinceDirectory.TryNormalize(site?.Province));
    }

    public async Task<OnSiteEligibleResult> EligibleForOnSiteIncomingAsync(
        long batchId, long? siteId, IReadOnlyCollection<long>? exclude, CancellationToken ct)
    {
        var baseEligible = await EligibleAsync(batchId, exclude, ct);
        var regionFilterEnabled = await parameters.GetOrDefaultAsync(ParamKeys.QcOnSiteRegionFilterEnabled, 0m, ct: ct) == 1m;
        var (_, prov) = await ResolveOnSiteProvinceAsync(batchId, siteId, ct);

        if (!regionFilterEnabled)
            return new OnSiteEligibleResult(baseEligible, false, prov?.Code, prov?.Name, false);

        if (prov is null)
            return new OnSiteEligibleResult([], true, null, null, true);

        if (baseEligible.Count == 0)
            return new OnSiteEligibleResult([], false, prov.Code, prov.Name, true);

        var regionMatchedIds = await db.QcInspectorRegions.AsNoTracking()
            .Where(r => r.ApprovalStatus == "Approved"
                && r.ProvinceCode == prov.Code
                && baseEligible.Contains(r.QcUserId))
            .Select(r => r.QcUserId)
            .Distinct()
            .ToListAsync(ct);
        var matchedSet = regionMatchedIds.ToHashSet();

        return new OnSiteEligibleResult(
            baseEligible.Where(id => matchedSet.Contains(id)).ToList(),
            false,
            prov.Code,
            prov.Name,
            true);
    }

    /// <summary>Những QC đủ điều kiện kiểm Lô này và chưa có lịch hẹn trùng khung giờ ở bất kỳ Lô nào.</summary>
    public Task<IReadOnlyList<long>> EligibleForSlotAsync(
        long batchId, DateOnly date, string slotCode, IReadOnlyCollection<long>? exclude, CancellationToken ct)
        => EligibleForSlotAsync(batchId, date, slotCode, exclude, null, ct);

    public async Task<IReadOnlyList<long>> EligibleForSlotAsync(
        long batchId, DateOnly date, string slotCode, IReadOnlyCollection<long>? exclude, long? siteId, CancellationToken ct)
    {
        var onSite = await EligibleForOnSiteIncomingAsync(batchId, siteId, exclude, ct);
        if (onSite.QcUserIds.Count == 0) return [];
        var busy = await db.QcAssignments.AsNoTracking()
            .Where(a => a.Status == "Assigned" && a.ScheduledDate == date && a.ScheduledSlotCode == slotCode)
            .Select(a => a.QcUserId)
            .Distinct()
            .ToListAsync(ct);
        var busySet = busy.ToHashSet();
        return onSite.QcUserIds.Where(id => !busySet.Contains(id)).ToList();
    }

    public Task<(IReadOnlyList<QcScheduleSlotOptionResponse> Slots, string? RecommendedSlotCode)> GetSlotAvailabilityAsync(
        long batchId, DateOnly date, CancellationToken ct)
        => GetSlotAvailabilityAsync(batchId, date, null, null, null, null, ct);

    public Task<(IReadOnlyList<QcScheduleSlotOptionResponse> Slots, string? RecommendedSlotCode)> GetSlotAvailabilityAsync(
        long batchId, DateOnly date, DateOnly? maxValidDate, DateTimeOffset? exactDeadline, long? preferredQcUserId, CancellationToken ct)
        => GetSlotAvailabilityAsync(batchId, date, maxValidDate, exactDeadline, preferredQcUserId, null, ct);

    public async Task<(IReadOnlyList<QcScheduleSlotOptionResponse> Slots, string? RecommendedSlotCode)> GetSlotAvailabilityAsync(
        long batchId, DateOnly date, DateOnly? maxValidDate, DateTimeOffset? exactDeadline, long? preferredQcUserId, long? siteId, CancellationToken ct)
    {
        var onSite = await EligibleForOnSiteIncomingAsync(batchId, siteId, null, ct);
        var eligible = onSite.QcUserIds;
        var busyRows = await db.QcAssignments.AsNoTracking()
            .Where(a => a.Status == "Assigned" && a.ScheduledDate == date && a.ScheduledSlotCode != null)
            .Select(a => new { Slot = a.ScheduledSlotCode!, a.QcUserId })
            .ToListAsync(ct);
        var busyBySlot = busyRows.GroupBy(x => x.Slot).ToDictionary(g => g.Key, g => g.Select(x => x.QcUserId).ToHashSet());
        var now = clock.GetUtcNow();

        var options = new List<QcScheduleSlotOptionResponse>(QcScheduleSlots.All.Count);
        foreach (var def in QcScheduleSlots.All)
        {
            var busySet = busyBySlot.GetValueOrDefault(def.Code);
            string? reason = null;
            if (QcScheduleSlots.HasSlotStarted(date, def.Code, now))
                reason = "Khung giờ đã bắt đầu";
            else if (maxValidDate is { } mv && date > mv)
                reason = "Vượt hạn giữ giá nhà cung cấp";
            else if (exactDeadline is { } due && QcScheduleSlots.ExceedsDeadline(date, def.Code, due))
                reason = "Vượt quá hạn giao bù";
            else if (onSite.MissingSiteProvince)
                reason = "Địa điểm nhận cua chưa cấu hình tỉnh/thành hợp lệ để lọc QC";
            else if (!eligible.Any(id => busySet is null || !busySet.Contains(id)))
                reason = onSite.RegionFilterEnabled ? "Hết QC trống lịch tại địa bàn này" : "Hết QC trống lịch";

            options.Add(new QcScheduleSlotOptionResponse(def.Code, def.Label, reason is null, reason));
        }

        var recommended = (preferredQcUserId is { } pref
                ? options.FirstOrDefault(o => o.Available && (busyBySlot.GetValueOrDefault(o.SlotCode)?.Contains(pref) != true) && eligible.Contains(pref))?.SlotCode
                : null)
            ?? options.FirstOrDefault(o => o.SlotCode == QcScheduleSlots.DefaultSlotCode && o.Available)?.SlotCode
            ?? options.FirstOrDefault(o => o.Available)?.SlotCode;
        return (options, recommended);
    }

    /// <summary>Phân ngẫu nhiên một QC còn trống lịch tại bước xác nhận PO (trước khi có phiếu nhận).</summary>
    public Task<(QcAssignment? Assignment, bool Created)> AssignScheduledForPoAsync(
        long batchId, long poId, DateOnly date, string slotCode, long? siteId, int scheduleVersion, string purpose,
        IReadOnlyCollection<long>? exclude, CancellationToken ct)
        => AssignScheduledForPoAsync(batchId, poId, date, slotCode, siteId, scheduleVersion, purpose, exclude, null, null, null, null, null, ct);

    public Task<(QcAssignment? Assignment, bool Created)> AssignScheduledForPoAsync(
        long batchId, long poId, DateOnly date, string slotCode, long? siteId, int scheduleVersion, string purpose,
        IReadOnlyCollection<long>? exclude, long? preferredQcUserId, CancellationToken ct)
        => AssignScheduledForPoAsync(batchId, poId, date, slotCode, siteId, scheduleVersion, purpose, exclude, preferredQcUserId, null, null, null, null, ct);

    public async Task<(QcAssignment? Assignment, bool Created)> AssignScheduledForPoAsync(
        long batchId, long poId, DateOnly date, string slotCode, long? siteId, int scheduleVersion, string purpose,
        IReadOnlyCollection<long>? exclude, long? preferredQcUserId,
        DateTimeOffset? responseDueAt, int? attemptNo, string? scheduleRoundKey, string? assignmentSource, CancellationToken ct)
    {
        var existing = await db.QcAssignments.SingleOrDefaultAsync(a =>
            a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
            a.TargetType == "ProcurementOrder" &&
            a.TargetId == poId &&
            a.Status == "Assigned", ct);
        if (existing is not null) return (existing, false);

        var eligible = await EligibleForSlotAsync(batchId, date, slotCode, exclude, siteId, ct);
        if (eligible.Count == 0) return (null, false);

        var pickedQcId = preferredQcUserId is { } pref && eligible.Contains(pref)
            ? pref
            : eligible[RandomNumberGenerator.GetInt32(eligible.Count)];

        var assignment = new QcAssignment
        {
            AssignmentKind = QcAssignmentKinds.IncomingInspection,
            BatchId = batchId,
            TargetType = "ProcurementOrder",
            TargetId = poId,
            QcUserId = pickedQcId,
            AssignedAt = clock.GetUtcNow(),
            Status = "Assigned",
            ScheduledDate = date,
            ScheduledSlotCode = slotCode,
            ScheduleSiteId = siteId,
            ScheduleVersion = scheduleVersion,
            SchedulePurpose = purpose,
            ResponseStatus = "Pending",
            ResponseDueAt = responseDueAt,
            AttemptNo = attemptNo,
            ScheduleRoundKey = scheduleRoundKey,
            AssignmentSource = assignmentSource ?? QcResponsePolicy.SourceAutoSchedule,
            LinkedPoId = poId,
        };
        db.QcAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        await NotifyAdminsAsync(assignment, assignment.AssignmentSource != QcResponsePolicy.SourceAutoSchedule, ct);
        return (assignment, true);
    }

    /// <summary>Phân công nhiệm vụ xác nhận đề nghị đổi lịch (giữ nguyên nhiệm vụ lịch cũ cho tới khi QC nhận lịch mới).</summary>
    public async Task<QcAssignment?> AssignRescheduleProposalAsync(
        long batchId, long poId, DateOnly date, string slotCode, long? siteId, int scheduleVersion, string purpose,
        IReadOnlyCollection<long>? exclude, long? preferredQcUserId, CancellationToken ct, string? scheduleRoundKey = null)
    {
        var eligible = await EligibleForSlotAsync(batchId, date, slotCode, exclude, siteId, ct);
        if (eligible.Count == 0) return null;

        var pickedQcId = preferredQcUserId is { } pref && eligible.Contains(pref)
            ? pref
            : eligible[RandomNumberGenerator.GetInt32(eligible.Count)];

        var assignment = new QcAssignment
        {
            AssignmentKind = QcAssignmentKinds.IncomingInspection,
            BatchId = batchId,
            TargetType = "ProcurementOrderReschedule",
            TargetId = poId,
            QcUserId = pickedQcId,
            AssignedAt = clock.GetUtcNow(),
            Status = "Assigned",
            ScheduledDate = date,
            ScheduledSlotCode = slotCode,
            ScheduleSiteId = siteId,
            ScheduleVersion = scheduleVersion,
            SchedulePurpose = purpose,
            ResponseStatus = "Pending",
            ScheduleRoundKey = scheduleRoundKey,
            AssignmentSource = QcResponsePolicy.SourceRescheduleProposal,
            LinkedPoId = poId,
        };
        db.QcAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        await NotifyAdminsAsync(assignment, false, ct);
        return assignment;
    }

    public async Task<IReadOnlyList<long>> ReleasePoAssignmentsAsync(long poId, string reason, CancellationToken ct)
    {
        var active = await db.QcAssignments
            .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection
                        && (a.TargetType == "ProcurementOrder" || a.TargetType == "ProcurementOrderReschedule")
                        && a.TargetId == poId
                        && a.Status == "Assigned")
            .ToListAsync(ct);
        if (active.Count == 0) return [];
        var now = clock.GetUtcNow();
        foreach (var a in active)
        {
            a.Status = "Cancelled";
            a.CompletedAt = now;
            a.ChangeReason = reason;
        }
        await db.SaveChangesAsync(ct);
        return active.Select(a => a.QcUserId).Distinct().ToList();
    }

    /// <summary>
    /// Chuyển nhiệm vụ kiểm từ PO sang GR khi trại lập phiếu nhận trực tiếp lần đầu hoặc giao bù trực tiếp:
    /// không bốc thăm lại, giữ đúng QC đã nhận lịch và ghi liên kết lịch sử.
    /// </summary>
    public async Task<(long SourceScheduleAssignmentId, QcAssignment ReceiptAssignment)> TransitionPoScheduleToReceiptAsync(
        long poId, long receiptId, long? siteId, CancellationToken ct)
    {
        var poAssignment = await db.QcAssignments.SingleOrDefaultAsync(a =>
            a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
            a.TargetType == "ProcurementOrder" &&
            a.TargetId == poId &&
            a.Status == "Assigned", ct);
        if (poAssignment is null)
            throw new BusinessRuleException("sourcing.qc_schedule_not_confirmed",
                "Đơn mua chưa có lịch QC hợp lệ được xác nhận; không thể lập phiếu kiểm trực tiếp.");
        if (poAssignment.ResponseStatus != "Accepted")
            throw new BusinessRuleException("sourcing.qc_schedule_not_confirmed",
                "QC được phân lịch chưa xác nhận nhận lịch hẹn kiểm đầu vào; hãy chờ QC nhận lịch hoặc liên hệ Admin bố trí lại.");

        var onSiteEligible = await EligibleForOnSiteIncomingAsync(poAssignment.BatchId, siteId ?? poAssignment.ScheduleSiteId, null, ct);
        if (onSiteEligible.MissingSiteProvince)
            throw new BusinessRuleException("sourcing.qc_site_province_missing",
                "Địa điểm nhận cua chưa cấu hình tỉnh/thành hợp lệ để xác thực QC thực địa; vui lòng cập nhật địa điểm hoặc liên hệ Admin.");
        if (!onSiteEligible.QcUserIds.Contains(poAssignment.QcUserId))
            throw new BusinessRuleException("sourcing.qc_schedule_invalid",
                "QC giữ lịch hiện không còn đủ điều kiện hoặc không thuộc địa bàn kiểm Lô này; vui lòng liên hệ Admin phân công lại QC.");

        var now = clock.GetUtcNow();
        poAssignment.Status = "Completed";
        poAssignment.CompletedAt = now;
        poAssignment.LinkedReceiptId = receiptId;
        await db.SaveChangesAsync(ct);

        var grAssignment = new QcAssignment
        {
            AssignmentKind = QcAssignmentKinds.IncomingInspection,
            BatchId = poAssignment.BatchId,
            TargetType = "GoodsReceipt",
            TargetId = receiptId,
            QcUserId = poAssignment.QcUserId,
            AssignedAt = now,
            Status = "Assigned",
            ScheduledDate = poAssignment.ScheduledDate,
            ScheduledSlotCode = poAssignment.ScheduledSlotCode,
            ScheduleSiteId = siteId ?? poAssignment.ScheduleSiteId,
            ScheduleVersion = poAssignment.ScheduleVersion,
            SchedulePurpose = poAssignment.SchedulePurpose,
            AssignmentSource = poAssignment.AssignmentSource,
            ResponseStatus = "Accepted",
            RespondedAt = poAssignment.RespondedAt,
            RespondedBy = poAssignment.RespondedBy,
            LinkedPoId = poId,
            LinkedReceiptId = receiptId,
        };
        db.QcAssignments.Add(grAssignment);
        await db.SaveChangesAsync(ct);
        return (poAssignment.QcRecordId, grAssignment);
    }

    /// <summary>Khôi phục lịch trên PO khi huỷ một GR rỗng chưa kiểm con nào.</summary>
    public async Task<string> RestorePoScheduleAfterCancelAsync(
        long batchId, long poId, long? qcUserId, DateOnly? date, string? slotCode, long? siteId, int scheduleVersion, string? purpose, CancellationToken ct)
    {
        if (qcUserId is null || date is null || string.IsNullOrWhiteSpace(slotCode))
            return "WaitingForQc";
        var now = clock.GetUtcNow();
        if (QcScheduleSlots.HasSlotEnded(date.Value, slotCode, now))
            return "WaitingForQc";

        var alreadyOpenPo = await db.QcAssignments.AnyAsync(a =>
            a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
            a.TargetType == "ProcurementOrder" &&
            a.TargetId == poId &&
            a.Status == "Assigned", ct);
        if (alreadyOpenPo) return "Confirmed";

        var eligibleForSlot = await EligibleForSlotAsync(batchId, date.Value, slotCode, null, siteId, ct);
        if (!eligibleForSlot.Contains(qcUserId.Value))
            return "WaitingForQc";

        db.QcAssignments.Add(new QcAssignment
        {
            AssignmentKind = QcAssignmentKinds.IncomingInspection,
            BatchId = batchId,
            TargetType = "ProcurementOrder",
            TargetId = poId,
            QcUserId = qcUserId.Value,
            AssignedAt = now,
            Status = "Assigned",
            ScheduledDate = date,
            ScheduledSlotCode = slotCode,
            ScheduleSiteId = siteId,
            ScheduleVersion = scheduleVersion,
            SchedulePurpose = purpose ?? "Initial",
            ResponseStatus = "Accepted",
            RespondedAt = now,
            RespondedBy = qcUserId.Value,
            AssignmentSource = QcResponsePolicy.SourceRestoreAfterCancel,
            LinkedPoId = poId,
            ChangeReason = "Khôi phục lịch sau khi huỷ phiếu nhận rỗng",
        });
        await db.SaveChangesAsync(ct);
        return "Confirmed";
    }

    /// <summary>Phân một người kiểm cho một việc (buổi kiểm đầu vào, buổi đo, xác nhận lần hai, thăm trại). Gọi trong transaction của bên gọi.</summary>
    public async Task<QcAssignment> AssignAsync(string kind, long batchId, string targetType, long targetId, IReadOnlyCollection<long>? exclude,
        CancellationToken ct)
        => (await AssignWithStatusAsync(kind, batchId, targetType, targetId, exclude, ct)).Assignment;

    /// <summary>Phân công và trả thêm cờ Created để bên gọi biết phân công vừa tạo mới (tránh bắn trùng email).</summary>
    public async Task<(QcAssignment Assignment, bool Created)> AssignWithStatusAsync(string kind, long batchId, string targetType, long targetId,
        IReadOnlyCollection<long>? exclude, CancellationToken ct)
    {
        var existing = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        if (existing is not null) return (existing, false);
        var eligible = await EligibleAsync(batchId, exclude, ct);
        if (eligible.Count == 0)
            throw new BusinessRuleException("qc.pool_empty", "Không còn Nhân viên kiểm phẩm nào không có quan hệ với Lô này; Admin cần bổ sung pool (BR-017).");
        var assignment = new QcAssignment
        {
            AssignmentKind = kind, BatchId = batchId, TargetType = targetType, TargetId = targetId,
            QcUserId = eligible[RandomNumberGenerator.GetInt32(eligible.Count)], AssignedAt = clock.GetUtcNow(), Status = "Assigned",
            SampleSeed = kind == QcAssignmentKinds.SiteVisit ? SiteVisitSample.NewSeed() : null,
        };
        db.QcAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        await NotifyAdminsAsync(assignment, false, ct);
        return (assignment, true);
    }

    /// <summary>
    /// Phân Nhân viên kiểm phẩm cân phân hạng cho Lô; trả phân công vừa tạo, hoặc null khi đã có người hay pool trống
    /// (Lô vẫn chạy tiếp, Admin bổ sung pool rồi phân công sau). Gọi trong transaction của bên gọi.
    /// </summary>
    public async Task<QcAssignment?> TryAssignGradingAsync(long batchId, CancellationToken ct)
    {
        try
        {
            var (assignment, created) = await AssignWithStatusAsync(QcAssignmentKinds.GradingSession, batchId, "Batch", batchId, null, ct);
            return created ? assignment : null;
        }
        catch (BusinessRuleException e) when (e.Code == "qc.pool_empty")
        {
            return null;
        }
    }

    /// <summary>Chỉ người được phân mới làm việc đó.</summary>
    public async Task<QcAssignment> RequireAssignedAsync(long userId, string kind, string targetType, long targetId, CancellationToken ct)
        => await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType && a.TargetId == targetId &&
               a.Status == "Assigned" && a.QcUserId == userId, ct)
           ?? throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công kiểm việc này (BR-017).");

    public async Task CompleteAsync(string kind, string targetType, long targetId, CancellationToken ct)
    {
        var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        if (assignment is null) return;
        assignment.Status = "Completed";
        assignment.CompletedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    public async Task CancelAsync(string kind, string targetType, long targetId, CancellationToken ct)
    {
        var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        if (assignment is null) return;
        assignment.Status = "Cancelled";
        assignment.CompletedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Phân công lại ngẫu nhiên cho QC khác khi QC hiện tại gặp sự cố (loại trừ QC hiện tại khỏi vòng bốc thăm).</summary>
    public async Task<(long? PreviousQcUserId, QcAssignment Assignment)> ReassignAsync(
        string kind, long batchId, string targetType, long targetId, CancellationToken ct)
    {
        var current = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        var exclude = current is null ? null : new[] { current.QcUserId };
        var eligible = current is { ScheduledDate: { } sDate, ScheduledSlotCode: { } sSlot }
            ? await EligibleForSlotAsync(batchId, sDate, sSlot, exclude, current.ScheduleSiteId, ct)
            : await EligibleAsync(batchId, exclude, ct);
        if (eligible.Count == 0)
            throw new BusinessRuleException("qc.no_replacement", "Không còn Nhân viên kiểm phẩm nào khác trong pool phù hợp để phân công lại (BR-017).");

        var now = clock.GetUtcNow();
        long? previousQcId = current?.QcUserId;
        var sDateCopy = current?.ScheduledDate;
        var sSlotCopy = current?.ScheduledSlotCode;
        var sSiteCopy = current?.ScheduleSiteId;
        var sVerCopy = current?.ScheduleVersion;
        var sPurposeCopy = current?.SchedulePurpose;
        var sRespStatus = current?.ResponseStatus;
        var sRespAt = current?.RespondedAt;
        var sRespBy = current?.RespondedBy;
        var sLinkedPo = current?.LinkedPoId;
        var sLinkedGr = current?.LinkedReceiptId;
        if (current is not null)
        {
            current.Status = "Reassigned";
            current.CompletedAt = now;
            // Lưu trước khi thêm phân công mới để giải phóng chỉ mục duy nhất ux_qc_assignment_active / ux_qc_assignment_slot_lock.
            await db.SaveChangesAsync(ct);
        }

        var next = new QcAssignment
        {
            AssignmentKind = kind,
            BatchId = batchId,
            TargetType = targetType,
            TargetId = targetId,
            QcUserId = eligible[RandomNumberGenerator.GetInt32(eligible.Count)],
            AssignedAt = now,
            Status = "Assigned",
            ScheduledDate = sDateCopy,
            ScheduledSlotCode = sSlotCopy,
            ScheduleSiteId = sSiteCopy,
            ScheduleVersion = sVerCopy,
            SchedulePurpose = sPurposeCopy,
            ResponseStatus = sRespStatus,
            RespondedAt = sRespAt,
            RespondedBy = sRespBy,
            LinkedPoId = sLinkedPo,
            LinkedReceiptId = sLinkedGr,
            SampleSeed = kind == QcAssignmentKinds.SiteVisit ? SiteVisitSample.NewSeed() : null,
        };
        db.QcAssignments.Add(next);
        await db.SaveChangesAsync(ct);
        await NotifyAdminsAsync(next, true, ct);
        return (previousQcId, next);
    }

    /// <summary>Việc đang chờ của một Nhân viên kiểm phẩm.</summary>
    public async Task<IReadOnlyList<QcTaskResponse>> MyTasksAsync(long userId, CancellationToken ct)
    {
        var rows = await db.QcAssignments.AsNoTracking()
            .Where(a => a.QcUserId == userId && a.Status == "Assigned")
            .OrderBy(a => a.ScheduledDate == null ? 1 : 0)
            .ThenBy(a => a.ScheduledDate)
            .ThenBy(a => a.ScheduledSlotCode)
            .ThenBy(a => a.AssignedAt)
            .Select(a => new
            {
                a.QcRecordId,
                a.AssignmentKind,
                a.BatchId,
                BatchCode = db.Batches.Where(b => b.BatchId == a.BatchId).Select(b => b.BatchCode).First(),
                a.TargetType,
                a.TargetId,
                a.AssignedAt,
                a.ScheduledDate,
                a.ScheduledSlotCode,
                a.ScheduleVersion,
                a.SchedulePurpose,
                a.AssignmentSource,
                a.ResponseStatus,
                a.ResponseDueAt,
                a.AttemptNo,
                a.ArrivedAt,
                a.LinkedReceiptId,
                a.SampleSeed,
                a.ScheduleSiteId,
            })
            .ToListAsync(ct);

        var now = clock.GetUtcNow();
        var slaSettings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        var visitDates = rows
            .Where(r => r is { AssignmentKind: QcAssignmentKinds.SiteVisit, TargetType: "Batch", ScheduledDate: not null })
            .Select(r => r.ScheduledDate!.Value)
            .Distinct()
            .ToList();
        var autoBatchCounts = visitDates.Count == 0
            ? new Dictionary<DateOnly, int>()
            : await CountAutoDirectBatchesByDateAsync(db, userId, visitDates, now, ct);

        var poIds = rows.Where(r => r.TargetType is "ProcurementOrder" or "ProcurementOrderReschedule").Select(r => r.TargetId).Distinct().ToList();
        var grIds = rows.Where(r => r.TargetType == "GoodsReceipt").Select(r => r.TargetId).Distinct().ToList();

        var poInfo = poIds.Count == 0
            ? new()
            : (await (
                from p in db.ProcurementOrders.AsNoTracking()
                join s in db.Parties.AsNoTracking() on p.SupplierPartyId equals s.PartyId
                where poIds.Contains(p.SupplyRecordId)
                select new
                {
                    p.SupplyRecordId,
                    p.PoNo,
                    SupplierName = s.LegalName,
                    p.Quantity,
                    p.ScheduledDate,
                    p.ScheduledSlotCode,
                    p.ScheduleArrivedAt,
                    p.PendingScheduleReason,
                    p.PendingScheduleExpiresAt,
                    p.PendingScheduleStatus,
                    AcceptedCompleted = db.GoodsReceipts
                        .Where(r => r.Status == "Completed" &&
                            db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == p.SupplyRecordId))
                        .Sum(r => (int?)r.AcceptedCount) ?? 0,
                }).ToListAsync(ct))
                .ToDictionary(x => x.SupplyRecordId, x => new
                {
                    x.PoNo,
                    x.SupplierName,
                    ExpectedCount = Math.Max(0, x.Quantity - x.AcceptedCompleted),
                    x.ScheduledDate,
                    x.ScheduledSlotCode,
                    x.ScheduleArrivedAt,
                    x.PendingScheduleReason,
                    x.PendingScheduleExpiresAt,
                    x.PendingScheduleStatus,
                });

        var grInfo = grIds.Count == 0
            ? new Dictionary<long, (string ReceiptNo, string PoNo, string SupplierName, int DeclaredCount, string InspectionMode)>()
            : (await (
                from r in db.GoodsReceipts.AsNoTracking()
                join l in db.SupplyLots.AsNoTracking() on r.SupplyLotId equals l.SupplyRecordId
                join p in db.ProcurementOrders.AsNoTracking() on l.ProcurementOrderId equals p.SupplyRecordId
                join s in db.Parties.AsNoTracking() on p.SupplierPartyId equals s.PartyId
                where grIds.Contains(r.SupplyRecordId)
                select new
                {
                    r.SupplyRecordId,
                    r.ReceiptNo,
                    p.PoNo,
                    SupplierName = s.LegalName,
                    l.DeclaredCount,
                    r.InspectionMode,
                }).ToListAsync(ct))
                .ToDictionary(x => x.SupplyRecordId, x => (x.ReceiptNo, x.PoNo, x.SupplierName, x.DeclaredCount, x.InspectionMode));

        var result = new List<QcTaskResponse>(rows.Count);
        foreach (var r in rows)
        {
            if (r.TargetType == "ProcurementOrderReschedule"
                && poInfo.TryGetValue(r.TargetId, out var resPo)
                && (resPo.PendingScheduleStatus != "PendingQcResponse" || (resPo.PendingScheduleExpiresAt is { } exp && now >= exp)))
            {
                continue;
            }

            var location = await ResolveLocationAsync(db, r.BatchId, r.AssignmentKind, r.TargetType, r.TargetId, ct,
                r.AssignmentKind == QcAssignmentKinds.SiteVisit ? r.ScheduleSiteId : null);
            string? poNo = null;
            string? receiptNo = null;
            string? supplierName = null;
            int? expectedCount = null;
            string? inspectionMode = null;
            DateTimeOffset? arrivedAt = r.AssignmentKind == QcAssignmentKinds.GradingSession ? r.ArrivedAt : null;
            DateOnly? prevDate = null;
            string? prevSlotLabel = null;
            string? rescheduleReason = null;
            DateTimeOffset? expiresAt = null;
            DateTimeOffset? responseDueAt = r.AssignmentKind == QcAssignmentKinds.GradingSession ? r.ResponseDueAt : null;
            int? attemptNo = null;
            int? maxAutoAttempts = null;

            if (r.TargetType == "ProcurementOrder" && poInfo.TryGetValue(r.TargetId, out var pFound))
            {
                poNo = pFound.PoNo;
                supplierName = pFound.SupplierName;
                expectedCount = pFound.ExpectedCount;
                inspectionMode = "OnSite";
                arrivedAt = pFound.ScheduleArrivedAt;
                responseDueAt = r.ResponseDueAt;
                attemptNo = r.AttemptNo;
                maxAutoAttempts = slaSettings.AutoAssignMaxAttempts;
            }
            else if (r.TargetType == "ProcurementOrderReschedule" && poInfo.TryGetValue(r.TargetId, out var rFound))
            {
                poNo = rFound.PoNo;
                supplierName = rFound.SupplierName;
                expectedCount = rFound.ExpectedCount;
                inspectionMode = "OnSite";
                prevDate = rFound.ScheduledDate;
                prevSlotLabel = QcScheduleSlots.Label(rFound.ScheduledSlotCode);
                rescheduleReason = rFound.PendingScheduleReason;
                expiresAt = rFound.PendingScheduleExpiresAt;
                responseDueAt = rFound.PendingScheduleExpiresAt;
            }
            else if (r.TargetType == "GoodsReceipt" && grInfo.TryGetValue(r.TargetId, out var gFound))
            {
                receiptNo = gFound.ReceiptNo;
                poNo = gFound.PoNo;
                supplierName = gFound.SupplierName;
                expectedCount = gFound.DeclaredCount;
                inspectionMode = gFound.InspectionMode;
            }

            DateTimeOffset? checkInAvailableFrom = null;
            DateTimeOffset? scheduleExpiresAt = null;
            if (r.ScheduledDate is { } sd && r.ScheduledSlotCode is { } sc &&
                QcScheduleSlots.StartTimeVn(sd, sc) is { } sStart &&
                QcScheduleSlots.EndTimeVn(sd, sc) is { } sEnd)
            {
                checkInAvailableFrom = sStart.AddMinutes(-30);
                scheduleExpiresAt = sEnd;
            }

            var visit = r is { AssignmentKind: QcAssignmentKinds.SiteVisit, TargetType: "Batch", ResponseStatus: { } visitResponse, ScheduledDate: { } visitDate } &&
                        QcScheduleSlots.StartTimeVn(visitDate, r.ScheduledSlotCode) is { } visitStart
                ? VisitActions.Of(visitResponse, r.ResponseDueAt, visitStart, scheduleExpiresAt!.Value, now,
                    IsAutoSourced(r.AssignmentSource) && autoBatchCounts.GetValueOrDefault(visitDate) >= 2)
                : null;
            if (visit is not null)
            {
                responseDueAt = r.ResponseDueAt;
                attemptNo = r.AttemptNo;
            }
            // Hộp phải kiểm chỉ hiện sau khi QC đã nhận lịch, để lời mời chưa nhận không làm lộ mẫu.
            var visitBoxes = r.AssignmentKind == QcAssignmentKinds.SiteVisit && visit is null or { Accepted: true }
                ? await SiteVisitSample.ForAssignmentAsync(db, r.QcRecordId, r.BatchId, r.TargetType, r.SchedulePurpose, r.LinkedReceiptId, r.SampleSeed, ct)
                : null;

            result.Add(new QcTaskResponse(
                r.QcRecordId,
                r.AssignmentKind,
                r.BatchCode,
                r.TargetType,
                r.TargetId,
                r.AssignedAt,
                location,
                poNo,
                receiptNo,
                r.ScheduledDate,
                r.ScheduledSlotCode,
                QcScheduleSlots.Label(r.ScheduledSlotCode),
                r.ScheduleVersion,
                r.SchedulePurpose,
                r.ResponseStatus,
                expectedCount,
                supplierName,
                inspectionMode,
                arrivedAt,
                prevDate,
                prevSlotLabel,
                rescheduleReason,
                expiresAt,
                responseDueAt,
                attemptNo,
                maxAutoAttempts,
                checkInAvailableFrom,
                scheduleExpiresAt,
                visitBoxes?.Required,
                visitBoxes?.Recheck,
                visit?.Start,
                visit?.End,
                visit?.CanRespond,
                visit?.CanWithdraw,
                visit?.CanSubmit,
                visit?.LateReasonRequired,
                visit?.BlockedReason,
                visit?.CanDecline,
                visitBoxes?.EligibleLiveBoxCount));
        }
        return result;
    }

    internal static bool IsAutoSourced(string? source)
        => source is QcResponsePolicy.SourceAutoSchedule or QcResponsePolicy.SourceAutoReassign;

    /// <summary>Đếm số Lô khác nhau mà QC đang có lịch tự phân trực tiếp còn hiệu lực theo từng ngày VN.</summary>
    internal static async Task<Dictionary<DateOnly, int>> CountAutoDirectBatchesByDateAsync(
        AppDbContext db, long qcUserId, IReadOnlyCollection<DateOnly> dates, DateTimeOffset now, CancellationToken ct)
    {
        if (dates.Count == 0) return [];
        var candidates = await db.QcAssignments.AsNoTracking()
            .Where(a => a.QcUserId == qcUserId
                && a.Status == "Assigned"
                && a.ScheduledDate != null
                && dates.Contains(a.ScheduledDate.Value)
                && a.ScheduledSlotCode != null
                && (a.AssignmentSource == QcResponsePolicy.SourceAutoSchedule || a.AssignmentSource == QcResponsePolicy.SourceAutoReassign)
                && (
                    (a.AssignmentKind == QcAssignmentKinds.SiteVisit && a.TargetType == "Batch" && a.SchedulePurpose != "RemoteVerify")
                    || (a.AssignmentKind == QcAssignmentKinds.GradingSession && a.TargetType == "Batch")
                    || (a.AssignmentKind == QcAssignmentKinds.IncomingInspection
                        && (a.TargetType == "ProcurementOrder"
                            || (a.TargetType == "GoodsReceipt" && db.GoodsReceipts.Any(r => r.SupplyRecordId == a.TargetId && r.InspectionMode == "OnSite"))))))
            .Select(a => new
            {
                Date = a.ScheduledDate!.Value,
                SlotCode = a.ScheduledSlotCode!,
                a.BatchId,
                a.ResponseStatus,
                a.ResponseDueAt,
            })
            .ToListAsync(ct);

        var byDate = new Dictionary<DateOnly, HashSet<long>>();
        foreach (var c in candidates)
        {
            if (QcScheduleSlots.StartTimeVn(c.Date, c.SlotCode) is not { } start
                || QcScheduleSlots.EndTimeVn(c.Date, c.SlotCode) is not { } end)
                continue;
            var valid = (c.ResponseStatus == "Accepted" && now < end)
                || (c.ResponseStatus == "Pending" && (c.ResponseDueAt is null || now < c.ResponseDueAt.Value) && now < start);
            if (!valid) continue;
            if (!byDate.TryGetValue(c.Date, out var set)) byDate[c.Date] = set = [];
            set.Add(c.BatchId);
        }
        return byDate.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
    }

    /// <summary>
    /// Tra địa điểm trại/trạm kiểm phẩm và người liên hệ cho đúng nhiệm vụ đang phân công (BR-017, BR-233).
    /// Dùng chung cho GET /api/qc/tasks và email phân công QC; không phơi bày lên các endpoint công khai.
    /// </summary>
    public static async Task<QcTaskLocationResponse?> ResolveLocationAsync(
        AppDbContext db, long batchId, string assignmentKind, string targetType, long targetId, CancellationToken ct, long? siteId = null)
    {
        var batch = await db.Batches.AsNoTracking()
            .Where(b => b.BatchId == batchId)
            .Select(b => new { b.BatchId, b.OperatorId, b.ExecutorPartyId, b.DispatchSiteId })
            .SingleOrDefaultAsync(ct);
        if (batch is null) return null;

        var op = await db.Operators.AsNoTracking()
            .Where(o => o.OperatorId == batch.OperatorId)
            .Select(o => new { o.LegalName, o.FarmAddress, o.PartyId })
            .SingleOrDefaultAsync(ct);

        var partyId = op?.PartyId ?? batch.ExecutorPartyId;
        var party = partyId is { } pid
            ? await db.Parties.AsNoTracking().Where(p => p.PartyId == pid)
                .Select(p => new { p.LegalName, p.Representative, p.Phone }).SingleOrDefaultAsync(ct)
            : null;

        var sites = partyId is { } spid
            ? await db.PartySites.AsNoTracking().Where(s => s.PartyId == spid && s.Status == "Active")
                .OrderByDescending(s => s.IsDefault).ThenBy(s => s.PartyRecordId).ToListAsync(ct)
            : [];

        async Task<PartySite?> FindSiteAsync(long? id) => id is not { } sid ? null
            : sites.FirstOrDefault(s => s.PartyRecordId == sid)
              ?? await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == sid, ct);

        var site = await FindSiteAsync(siteId);
        if (assignmentKind == QcAssignmentKinds.IncomingInspection && targetType == "GoodsReceipt")
        {
            var receiptSiteId = await db.GoodsReceipts.AsNoTracking()
                .Where(r => r.SupplyRecordId == targetId).Select(r => r.SiteId).SingleOrDefaultAsync(ct);
            site = await FindSiteAsync(receiptSiteId);
        }
        else if (assignmentKind == QcAssignmentKinds.IncomingInspection && targetType is "ProcurementOrder" or "ProcurementOrderReschedule")
        {
            var poSite = await db.ProcurementOrders.AsNoTracking()
                .Where(p => p.SupplyRecordId == targetId)
                .Select(p => targetType == "ProcurementOrderReschedule" ? (p.PendingScheduleSiteId ?? p.ScheduleSiteId) : p.ScheduleSiteId)
                .SingleOrDefaultAsync(ct);
            site = await FindSiteAsync(poSite);
        }

        else if (assignmentKind is QcAssignmentKinds.GradingSession or QcAssignmentKinds.SecondReview)
        {
            // Lô thu hoạch dùng điểm hẹn đã chốt khi lập lịch.
            site = await FindSiteAsync(await db.HarvestVisits.AsNoTracking().Where(v => v.BatchId == batchId).Select(v => v.SiteId).FirstOrDefaultAsync(ct));
        }

        if (site is null)
        {
            site = assignmentKind switch
            {
                QcAssignmentKinds.SiteVisit => sites.FirstOrDefault(s => s.SiteType == "Farm" && s.Latitude != null && s.Longitude != null)
                    ?? sites.FirstOrDefault(s => s.SiteType == "Farm")
                    ?? await FindSiteAsync(batch.DispatchSiteId)
                    ?? sites.FirstOrDefault(),
                QcAssignmentKinds.GradingSession or QcAssignmentKinds.SecondReview => sites.FirstOrDefault(s => s.SiteType == "QcStation")
                    ?? await FindSiteAsync(batch.DispatchSiteId)
                    ?? sites.FirstOrDefault(s => s.SiteType == "Farm")
                    ?? sites.FirstOrDefault(),
                _ => await FindSiteAsync(batch.DispatchSiteId)
                    ?? sites.FirstOrDefault(s => s.SiteType == "Farm")
                    ?? sites.FirstOrDefault(s => s.SiteType == "QcStation")
                    ?? sites.FirstOrDefault(),
            };
        }

        var siteName = FirstNonEmpty(site?.Name, party?.LegalName, op?.LegalName);
        var address = FirstNonEmpty(site is not null && !string.IsNullOrWhiteSpace(site.AddressLine) ? site.FullAddress : null, op?.FarmAddress);
        var contactName = FirstNonEmpty(site?.ContactName, party?.Representative, party?.LegalName, op?.LegalName);
        var contactPhone = FirstNonEmpty(site?.ContactPhone, party?.Phone);

        if (siteName is null && address is null && site?.Latitude is null && contactName is null && contactPhone is null)
            return null;

        return new QcTaskLocationResponse(siteName, site?.SiteType, address, site?.Latitude, site?.Longitude, contactName, contactPhone);
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        return null;
    }
}

public sealed record QcTaskLocationResponse(
    string? SiteName,
    string? SiteType,
    string? Address,
    decimal? Latitude,
    decimal? Longitude,
    string? ContactName,
    string? ContactPhone);

public sealed record QcTaskResponse(
    long AssignmentId,
    string Kind,
    string BatchCode,
    string TargetType,
    long TargetId,
    DateTimeOffset AssignedAt,
    QcTaskLocationResponse? Location = null,
    string? PoNo = null,
    string? ReceiptNo = null,
    DateOnly? ScheduledDate = null,
    string? ScheduledSlotCode = null,
    string? ScheduledSlotLabel = null,
    int? ScheduleVersion = null,
    string? SchedulePurpose = null,
    string? ResponseStatus = null,
    int? ExpectedCount = null,
    string? SupplierName = null,
    string? InspectionMode = null,
    DateTimeOffset? ArrivedAt = null,
    DateOnly? PreviousScheduledDate = null,
    string? PreviousScheduledSlotLabel = null,
    string? RescheduleReason = null,
    DateTimeOffset? ExpiresAt = null,
    DateTimeOffset? ResponseDueAt = null,
    int? AttemptNo = null,
    int? MaxAutoAttempts = null,
    DateTimeOffset? CheckInAvailableFrom = null,
    DateTimeOffset? ScheduleExpiresAt = null,
    /// <summary>Hộp phải kiểm khi thăm trại giữa vụ; null với việc không cần chọn hộp.</summary>
    IReadOnlyList<string>? RequiredBoxCodes = null,
    /// <summary>Phần của RequiredBoxCodes phải kiểm lại vì lần trước không thấy cua.</summary>
    IReadOnlyList<string>? RecheckBoxCodes = null,
    /// <summary>Các trường dưới đây chỉ có với lịch thăm trại giữa vụ có khung giờ; việc giao thủ công trước đây để trống.</summary>
    DateTimeOffset? SlotStartsAt = null,
    DateTimeOffset? SlotEndsAt = null,
    bool? CanRespond = null,
    bool? CanWithdraw = null,
    bool? CanSubmit = null,
    bool? LateReasonRequired = null,
    string? BlockedReason = null,
    bool? CanDecline = null,
    /// <summary>Số hộp đang nuôi cua sống hợp lệ (N) dùng để tính mẫu 20%; null trước khi QC nhận lịch hoặc với việc không chọn hộp.</summary>
    int? EligibleLiveBoxCount = null);

/// <summary>Việc QC được làm với một lịch thăm trại tại thời điểm đang xét. Máy chủ vẫn kiểm tra lại khi nhận thao tác.</summary>
internal sealed record VisitActions(DateTimeOffset Start, DateTimeOffset End, bool Accepted, bool CanRespond, bool CanWithdraw, bool CanSubmit,
    bool LateReasonRequired, string? BlockedReason, bool CanDecline)
{
    public static VisitActions Of(string responseStatus, DateTimeOffset? responseDueAt, DateTimeOffset start, DateTimeOffset end, DateTimeOffset now, bool canDecline = false)
    {
        var accepted = responseStatus == "Accepted";
        var canRespond = !accepted && now < responseDueAt && now < start;
        var blocked = accepted
            ? now < start ? $"Lập được biên bản từ {start.ToOffset(TimeSpan.FromHours(7)):HH:mm 'ngày' dd/MM/yyyy}." : null
            : canRespond ? "Nhận lịch trước khi lập biên bản." : "Đã hết hạn trả lời, hệ thống đang mời QC khác.";
        return new VisitActions(start, end, accepted, canRespond, false, accepted && now >= start, accepted && now >= end, blocked, canRespond && canDecline);
    }
}
