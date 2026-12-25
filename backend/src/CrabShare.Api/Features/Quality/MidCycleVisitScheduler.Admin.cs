using System.ComponentModel.DataAnnotations;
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
    [StringLength(300)] public string? Reason { get; set; }
}

public sealed record AdminVisitSlotOption(string SlotCode, string Label, bool Available, string? Reason, bool Urgent, bool NeedsReason, DateTimeOffset? ResponseDueAt);

/// <summary>
/// Thao tác của Admin. Admin chọn khung và lý do, hệ thống vẫn bốc QC ngẫu nhiên trong người đủ điều kiện;
/// không có đường nào bỏ qua xung đột lợi ích, trùng lịch hoặc đặt lùi ngày.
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
            if (reason is null && slot.End > round.EligibleAt!.Value + MidCycleVisitPolicy.Grace) throw ReasonRequired();
            // QC đã nhận mà quá giờ chưa nộp biên bản thì không giao lại cho chính người đó.
            var missed = visit is not null && round.Reason == VisitReasons.ReportMissing;
            var eligible = await qc.EligibleForSlotAsync(batch.BatchId, slot.Date, slot.Code, missed ? [visit!.QcUserId] : null, siteId, ct);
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
                slot.Urgent ? QcResponsePolicy.SourceAdminUrgent : QcResponsePolicy.SourceAdminManual, reason, now, ct);
        }
        Handled(round, now);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("qc_visit_dispatch", round.DispatchId, $"admin_{req.Action.ToLowerInvariant()}", before,
            new { batch.BatchCode, round.RoundKey, req.ScheduledDate, req.ScheduledSlotCode, reason }, ct);
        await ReconcileAsync(batch.BatchId, ct);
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
        var eligibleAt = (await CurrentRoundAsync(batch.BatchId, ct))?.EligibleAt;
        var (siteId, siteReason) = await ResolveSiteAsync(batch, ct);
        var sla = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        var now = clock.GetUtcNow();
        var free = (await qc.GetSlotAvailabilityAsync(batch.BatchId, date, null, null, null, siteId, ct)).Slots.ToDictionary(s => s.SlotCode);
        return QcScheduleSlots.All.Select(def =>
        {
            var slot = eligibleAt is { } e ? MidCycleVisitPolicy.ManualSlot(date, def.Code, e, now, sla) : null;
            var reason = siteId is null ? VisitReasons.Describe(siteReason)
                : slot is null ? QcScheduleSlots.HasSlotStarted(date, def.Code, now) ? "Khung giờ đã bắt đầu" : "Trước mốc giữa vụ"
                : free[def.Code].UnavailableReason;
            return new AdminVisitSlotOption(def.Code, def.Label, reason is null, reason, slot?.Urgent ?? false,
                slot is not null && slot.End > eligibleAt + MidCycleVisitPolicy.Grace, slot?.ResponseDueAt);
        }).ToList();
    }
}
