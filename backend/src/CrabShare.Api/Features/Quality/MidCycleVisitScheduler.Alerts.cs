using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Cảnh báo lịch QC cho Admin. Mỗi vòng thăm chỉ có một sự việc "thiếu QC xác nhận": mở khi hết phương án hoặc từ E − 24 giờ,
/// nâng khẩn từ E, đóng khi có QC nhận. Đổi người mời không mở sự việc mới; Admin đọc thông báo cũng không đóng sự việc.
/// </summary>
public sealed partial class MidCycleVisitScheduler
{
    private async Task SyncMissingQcAlertAsync(Batch batch, QcVisitDispatch round, QcAssignment? visit, DateTimeOffset eligibleAt, DateTimeOffset now, CancellationToken ct)
    {
        // Việc giao thủ công trước đây đã có người phụ trách nhưng không có bước xác nhận, nên không coi là thiếu QC.
        if (visit is not null && (visit.ResponseStatus == "Accepted" || !IsScheduled(visit)))
        {
            await CloseAlertAsync(round, VisitAlertKinds.NoConfirmedQc, "Confirmed", now, ct);
            return;
        }

        // Vòng kiểm lại do Admin vừa yêu cầu, nên chỉ nâng khẩn khi đã qua 24 giờ mà chưa ai nhận.
        var level = round.RoundNo > 1
            ? now >= eligibleAt + EarlyWarning ? "Urgent" : "Normal"
            : now >= eligibleAt ? "Urgent" : now >= eligibleAt - EarlyWarning ? "Early" : "Normal";
        var handedOver = round.State == VisitStates.NeedsAdmin ? round.Reason : null;
        if (level == "Normal" && handedOver is null or VisitReasons.AutoAssignOff)
        {
            await CloseAlertAsync(round, VisitAlertKinds.NoConfirmedQc, "EligibleAtChanged", now, ct);
            return;
        }

        var progress = handedOver is not null ? VisitReasons.Describe(handedOver)!
            : visit is null ? "Hệ thống đang tìm QC."
            : $"Đang chờ {await NameAsync(visit.QcUserId, ct)} trả lời lịch {Slot(visit)} tới {At(visit.ResponseDueAt!.Value)}; "
              + (await IsAutoAssignOnAsync(ct) ? "hệ thống vẫn tự tìm người thay." : "quá hạn mà chưa trả lời thì Admin bố trí lại.");
        var title = level switch
        {
            "Urgent" => "Khẩn · Đã đến mốc giữa vụ, chưa có QC xác nhận",
            "Early" when handedOver is null => "Sắp đến mốc giữa vụ, chưa có QC xác nhận",
            _ => "Cần Admin bố trí QC thăm trại",
        };
        await RaiseAsync(batch, round, VisitAlertKinds.NoConfirmedQc, level, handedOver, $"{title} · Lô {batch.BatchCode}",
            $"Mốc thăm trại: {At(eligibleAt)}. {progress}", now, ct);
    }

    /// <summary>
    /// Mở sự việc hoặc cập nhật sự việc đang mở. Chỉ thông báo khi vừa mở, vừa lên mức khẩn, hoặc vừa chuyển sang chờ Admin.
    /// </summary>
    private async Task RaiseAsync(Batch batch, QcVisitDispatch round, string kind, string level, string? reason, string title, string message,
        DateTimeOffset now, CancellationToken ct)
    {
        var alert = await db.QcVisitAlerts.SingleOrDefaultAsync(a => a.DispatchId == round.DispatchId && a.Kind == kind && a.ClosedAt == null, ct);
        var opened = alert is null;
        var urgent = level == "Urgent" && alert?.Level != "Urgent";
        var handedOver = reason is not null && alert?.Reason is null;
        if (alert is null)
        {
            alert = new QcVisitAlert { DispatchId = round.DispatchId, BatchId = batch.BatchId, Kind = kind, OpenedAt = now };
            db.QcVisitAlerts.Add(alert);
        }
        alert.Level = level;
        alert.Reason = reason;
        alert.Message = message;
        alert.EligibleAt = round.EligibleAt;
        if (urgent) alert.UrgentAt = now;
        await db.SaveChangesAsync(ct);
        if (!opened && !urgent && !handedOver) return;

        // Đang ở mức khẩn mà vừa hết phương án: điều Admin cần biết là phải tự bố trí.
        if (!opened && !urgent && kind == VisitAlertKinds.NoConfirmedQc) title = $"Cần Admin bố trí QC thăm trại · Lô {batch.BatchCode}";
        var occasion = opened ? "open" : urgent ? $"urgent:{round.EligibleAt?.ToUnixTimeSeconds()}" : $"handover:{round.EscalatedAt?.ToUnixTimeMilliseconds()}";
        await notices.ToAdminsAsync($"mcv:alert:{alert.AlertId}:{occasion}",
            new QcNoticeContent(QcNoticeKinds.VisitIncident, title, message, AdminLink(batch.BatchCode), batch.BatchId, round.CurrentAssignmentId, High: true), ct);
    }

    private async Task CloseAlertAsync(QcVisitDispatch round, string kind, string reason, DateTimeOffset now, CancellationToken ct)
        => await CloseAsync(await db.QcVisitAlerts.Where(a => a.DispatchId == round.DispatchId && a.Kind == kind && a.ClosedAt == null).ToListAsync(ct), reason, now, ct);

    private async Task CloseAlertsAsync(QcVisitDispatch round, string reason, DateTimeOffset now, CancellationToken ct)
        => await CloseAsync(await db.QcVisitAlerts.Where(a => a.BatchId == round.BatchId && a.ClosedAt == null).ToListAsync(ct), reason, now, ct);

    private async Task CloseAsync(List<QcVisitAlert> alerts, string reason, DateTimeOffset now, CancellationToken ct)
    {
        if (alerts.Count == 0) return;
        foreach (var alert in alerts) (alert.ClosedAt, alert.CloseReason) = (now, reason);
        await db.SaveChangesAsync(ct);
    }
}
