using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public static class VisitActionNames
{
    public const string Retry = "Retry";
    public const string Arrange = "Arrange";
    public const string Reschedule = "Reschedule";
    public const string Revoke = "Revoke";
    public const string Recheck = "Recheck";
}

public sealed class AdminVisitActionRequest
{
    /// <summary>Retry: tìm lại; Arrange: chọn khung; Reschedule: đổi lịch đang có; Revoke: thu hồi; Recheck: kiểm lại sau bất thường.</summary>
    [Required, RegularExpression("^(Retry|Arrange|Reschedule|Revoke|Recheck)$", ErrorMessage = "Thao tác không hợp lệ.")]
    public string Action { get; set; } = "";
    /// <summary>Phiên bản đang hiển thị; khác phiên bản hiện tại thì thao tác bị từ chối.</summary>
    [Required] public int? Version { get; set; }
    public DateOnly? ScheduledDate { get; set; }
    [StringLength(20)] public string? ScheduledSlotCode { get; set; }
    /// <summary>Mời đích danh QC này; bỏ trống thì hệ thống bốc ngẫu nhiên. Chỉ dùng khi việc đang chờ Admin và phải kèm lý do.</summary>
    public long? QcUserId { get; set; }
    [StringLength(300)] public string? Reason { get; set; }
}

/// <summary>Available: khung còn QC để hệ thống bốc ngẫu nhiên. Qcs: người Admin mời đích danh; trống khi lịch vẫn do hệ thống điều phối.</summary>
public sealed record AdminVisitSlotOption(string SlotCode, string Label, bool Available, string? Reason, bool Urgent, bool NeedsReason, DateTimeOffset? ResponseDueAt,
    IReadOnlyList<AdminVisitQcOption> Qcs);

/// <summary>Một QC cho Admin chọn đích danh ở một khung; Reason nói vì sao không chọn được người đó.</summary>
public sealed record AdminVisitQcOption(long QcUserId, string Name, bool OutsideRegion, bool Available, string? Reason);

/// <summary>
/// Thao tác của Admin. Admin chọn khung và lý do, hệ thống bốc QC ngẫu nhiên trong người đủ điều kiện. Khi việc đã chuyển cho Admin
/// thì mời đích danh được một người, kể cả ngoài địa bàn; không có đường nào bỏ qua xung đột lợi ích, trùng lịch hoặc đặt lùi ngày.
/// </summary>
public sealed partial class MidCycleVisitScheduler
{
    public async Task ActAsync(string batchCode, AdminVisitActionRequest req, CancellationToken ct)
    {
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();
        var (refusal, batchId) = await InLockedTransactionAsync(async () =>
        {
            var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                        ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            var round = await CurrentRoundAsync(batch.BatchId, ct)
                        ?? throw new BusinessRuleException("qc.action_not_allowed", "Lô chưa tới kỳ mời QC thăm trại (48 giờ trước mốc giữa vụ).");
            var changed = new ConflictException("qc.schedule_changed", "Lịch vừa thay đổi. Tải lại để xem tình trạng mới nhất rồi thao tác lại.");
            if (round.Version != req.Version) throw changed;
            // Đưa lịch về đúng hiện trạng trước; nếu vì thế mà đổi thì Admin phải xem lại, và phần cập nhật vẫn được lưu.
            await ReconcileAsync(batch.BatchId, ct);
            if (round.Version != req.Version) return ((AppException?)changed, batch.BatchId);

            var visit = await ActiveVisitAsync(batch.BatchId, ct);
            if (!AllowedActions(round, visit, await IsAutoAssignOnAsync(ct)).Contains(req.Action))
                throw new BusinessRuleException("qc.action_not_allowed", "Tình trạng lịch hiện tại không cho phép thao tác này.");
            if (reason is null && req.Action is VisitActionNames.Reschedule or VisitActionNames.Revoke or VisitActionNames.Recheck)
                throw ReasonRequired();
            await PerformAsync(batch, round, visit, req, reason, ct);
            return (null, batch.BatchId);
        }, ct);
        notices.SendSoon(batchId);
        if (refusal is not null) throw refusal;
    }

    private async Task PerformAsync(Batch batch, QcVisitDispatch round, QcAssignment? visit, AdminVisitActionRequest req, string? reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var before = new { round.RoundKey, round.State, round.Reason, assignmentId = visit?.QcRecordId, visit?.QcUserId, visit?.ScheduledDate, visit?.ScheduledSlotCode };
        AdminVisitQcOption? named = null;
        if (req.Action == VisitActionNames.Recheck)
        {
            await CloseAlertAsync(round, VisitAlertKinds.Anomaly, "Recheck", now, ct);
            await MoveAsync(round, VisitStates.Completed, VisitReasons.Anomaly, null, now, ct);
            Handled(round, now);
            round = await OpenRoundAsync(batch.BatchId, round.RoundNo + 1, now, ct, reason);
        }
        else if (req.Action == VisitActionNames.Revoke)
        {
            await CancelVisitAsync(batch, visit!, reason!, now, ct);
            await CloseAlertAsync(round, VisitAlertKinds.ReportMissing, "Reassigned", now, ct);
            await MoveAsync(round, VisitStates.NeedsAdmin, VisitReasons.Revoked, null, now, ct);
        }
        else if (req.Action == VisitActionNames.Retry)
        {
            round.SearchResetAt = now;
            await MoveAsync(round, VisitStates.Waiting, null, null, now, ct);
        }
        else
        {
            // Chọn được khung và người mới rồi mới thu hồi lịch cũ: thất bại ở đây thì lịch cũ còn nguyên.
            var (siteId, siteReason) = await ResolveSiteAsync(batch, ct);
            if (siteId is null) throw new BusinessRuleException("sitevisit.site_unavailable", VisitReasons.Describe(siteReason)!);
            var sla = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
            var slot = req is { ScheduledDate: { } date, ScheduledSlotCode: { } code } && round.EligibleAt is { } eligibleAt
                ? MidCycleVisitPolicy.ManualSlot(date, code, eligibleAt, now, sla) : null;
            if (slot is null)
                throw new BusinessRuleException("sitevisit.slot_unavailable", "Chọn khung giờ chưa bắt đầu và không sớm hơn mốc giữa vụ.");
            if (reason is null && (req.QcUserId is not null || slot.End > round.EligibleAt!.Value + MidCycleVisitPolicy.Grace)) throw ReasonRequired();
            var missedQcId = MissedQcId(round, visit);
            if (req.QcUserId is { } chosen) named = await RequireNamedQcAsync(round, slot, siteId.Value, missedQcId, chosen, ct);
            IReadOnlyList<long> eligible = named is not null ? [named.QcUserId]
                : await qc.EligibleForSlotAsync(batch.BatchId, slot.Date, slot.Code, missedQcId is { } missed ? [missed] : null, siteId, ct);
            if (eligible.Count == 0)
                throw new BusinessRuleException("sitevisit.no_qc_for_slot", "Không còn QC phù hợp trống lịch ở khung này. Chọn khung khác.");
            if (visit is not null)
            {
                await CancelVisitAsync(batch, visit, reason ?? "Admin chuyển sang lịch có khung giờ", now, ct);
                await CloseAlertAsync(round, VisitAlertKinds.ReportMissing, "Reassigned", now, ct);
            }
            round.SearchResetAt = now;
            var version = await db.QcAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.ScheduleRoundKey == round.RoundKey, ct) + 1;
            await InviteAsync(batch, round, siteId.Value, slot, Pick(eligible), 1, version,
                slot.Urgent ? QcResponsePolicy.SourceAdminUrgent : QcResponsePolicy.SourceAdminManual, named is null ? reason : $"Chọn đích danh: {reason}", now, ct);
        }
        Handled(round, now);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("qc_visit_dispatch", round.DispatchId, $"admin_{req.Action.ToLowerInvariant()}", before,
            new { batch.BatchCode, round.RoundKey, req.ScheduledDate, req.ScheduledSlotCode, reason, namedQcUserId = named?.QcUserId, named?.OutsideRegion }, ct);
        await ReconcileAsync(batch.BatchId, ct);
    }

    /// <summary>Hệ thống còn tự điều phối thì QC phải được bốc ngẫu nhiên; chỉ việc đã chuyển cho Admin mới được chọn đích danh.</summary>
    private static bool CanNameQc(QcVisitDispatch round) => round.State == VisitStates.NeedsAdmin;

    /// <summary>QC đã nhận mà quá giờ chưa nộp biên bản thì không giao lại cho chính người đó.</summary>
    private static long? MissedQcId(QcVisitDispatch round, QcAssignment? visit) => round.Reason == VisitReasons.ReportMissing ? visit?.QcUserId : null;

    private async Task<AdminVisitQcOption> RequireNamedQcAsync(QcVisitDispatch round, VisitSlot slot, long siteId, long? missedQcId, long qcUserId, CancellationToken ct)
    {
        if (!CanNameQc(round))
            throw new BusinessRuleException("sitevisit.qc_choice_not_allowed", "Lịch này vẫn do hệ thống điều phối nên QC được bốc ngẫu nhiên. Chỉ chọn đích danh khi việc đã chuyển cho Admin.");
        var option = (await NamedQcsAsync(round.BatchId, siteId, slot.Date, missedQcId, ct))[slot.Code].SingleOrDefault(q => q.QcUserId == qcUserId);
        return option is { Available: true } ? option
            : throw new BusinessRuleException("sitevisit.qc_not_available", option is null
                ? "Người được chọn không phải QC đang hoạt động. Chọn người khác."
                : $"{option.Reason}: {option.Name}. Chọn người khác hoặc khung khác.");
    }

    /// <summary>
    /// Mọi QC đang hoạt động theo từng khung của một ngày, kèm lý do nếu không mời được. Địa bàn chỉ để Admin biết;
    /// quan hệ với Lô và trùng lịch thì chặn hẳn.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyList<AdminVisitQcOption>>> NamedQcsAsync(long batchId, long siteId, DateOnly date, long? missedQcId, CancellationToken ct)
    {
        var people = await db.AppUserRoles.AsNoTracking().Where(r => r.RoleCode == Roles.QcInspector && r.User.Status == "Active")
            .OrderBy(r => r.User.FullName).ThenBy(r => r.UserId).Select(r => new { r.UserId, r.User.FullName }).ToListAsync(ct);
        var independent = (await qc.EligibleAsync(batchId, null, ct)).ToHashSet();
        var local = (await qc.EligibleForOnSiteIncomingAsync(batchId, siteId, null, ct)).QcUserIds.ToHashSet();
        var busy = (await db.QcAssignments.AsNoTracking().Where(a => a.Status == "Assigned" && a.ScheduledDate == date && a.ScheduledSlotCode != null)
            .Select(a => new { a.QcUserId, a.ScheduledSlotCode }).ToListAsync(ct)).Select(a => (a.QcUserId, a.ScheduledSlotCode)).ToHashSet();
        return QcScheduleSlots.All.ToDictionary(def => def.Code, def => (IReadOnlyList<AdminVisitQcOption>)people.Select(p =>
        {
            var refusal = !independent.Contains(p.UserId) ? "Là người nuôi hoặc có quan hệ với Lô"
                : p.UserId == missedQcId ? "Đã nhận lịch mà chưa nộp biên bản"
                : busy.Contains((p.UserId, def.Code)) ? "Đã có lịch khung này" : null;
            return new AdminVisitQcOption(p.UserId, p.FullName, independent.Contains(p.UserId) && !local.Contains(p.UserId), refusal is null, refusal);
        }).ToList());
    }

    private void Handled(QcVisitDispatch round, DateTimeOffset now) => (round.HandledBy, round.HandledAt) = (me.UserId, now);

    private static BusinessRuleException ReasonRequired() => new("sitevisit.reason_required", "Cần nêu lý do để lưu lịch sử và báo cho người liên quan.");

    /// <summary>Thao tác hợp lệ với tình trạng hiện tại; giao diện chỉ hiện các nút trong danh sách này.</summary>
    internal static IReadOnlyList<string> AllowedActions(QcVisitDispatch round, QcAssignment? visit, bool autoAssignOn)
    {
        if (visit is not null) return IsScheduled(visit) ? [VisitActionNames.Reschedule, VisitActionNames.Revoke] : [VisitActionNames.Arrange];
        if (round.State != VisitStates.NeedsAdmin) return [];
        return round.Reason switch
        {
            VisitReasons.Anomaly => [VisitActionNames.Recheck],
            VisitReasons.DataError => [],
            VisitReasons.SiteMissing or VisitReasons.SiteAmbiguous or VisitReasons.SiteLocationMissing or VisitReasons.SiteProvinceMissing => [VisitActionNames.Retry],
            VisitReasons.WindowExpired or VisitReasons.Harvesting or VisitReasons.AutoAssignOff => [VisitActionNames.Arrange],
            _ => autoAssignOn ? [VisitActionNames.Arrange, VisitActionNames.Retry] : [VisitActionNames.Arrange],
        };
    }

    public async Task<IReadOnlyList<AdminVisitSlotOption>> SlotOptionsAsync(string batchCode, DateOnly date, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        var round = await CurrentRoundAsync(batch.BatchId, ct);
        var eligibleAt = round?.EligibleAt;
        var (siteId, siteReason) = await ResolveSiteAsync(batch, ct);
        var sla = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        var now = clock.GetUtcNow();
        var free = (await qc.GetSlotAvailabilityAsync(batch.BatchId, date, null, null, null, siteId, ct)).Slots.ToDictionary(s => s.SlotCode);
        var named = siteId is { } site && round is not null && CanNameQc(round)
            ? await NamedQcsAsync(batch.BatchId, site, date, MissedQcId(round, await ActiveVisitAsync(batch.BatchId, ct)), ct) : null;
        return QcScheduleSlots.All.Select(def =>
        {
            var slot = eligibleAt is { } e ? MidCycleVisitPolicy.ManualSlot(date, def.Code, e, now, sla) : null;
            var reason = siteId is null ? VisitReasons.Describe(siteReason)
                : slot is null ? QcScheduleSlots.HasSlotStarted(date, def.Code, now) ? "Khung giờ đã bắt đầu" : "Trước mốc giữa vụ"
                : free[def.Code].UnavailableReason;
            return new AdminVisitSlotOption(def.Code, def.Label, reason is null, reason, slot?.Urgent ?? false,
                slot is not null && slot.End > eligibleAt + MidCycleVisitPolicy.Grace, slot?.ResponseDueAt, slot is null || named is null ? [] : named[def.Code]);
        }).ToList();
    }
}
