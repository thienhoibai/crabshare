using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Sourcing;

public sealed record ProcurementEvaluation(
    DateTimeOffset ServerNow,
    DateTimeOffset? ScheduleDueAt,
    DateTimeOffset? SchedulingOverdueAt,
    DateTimeOffset? OriginalInitialDeliveryDueAt,
    DateTimeOffset? EffectiveDeliveryDueAt,
    DateTimeOffset? ExtensionLimitAt,
    DateTimeOffset? ReviewDueAt,
    DateTimeOffset? EscalateAt,
    DateTimeOffset? FallbackAt,
    bool ScheduleOverdue,
    bool DeliveryOverdue,
    bool ExtensionUsed,
    bool SupplierChangeUsed,
    string? CaseStatus,
    string WaitingFor,
    IReadOnlyList<string> AllowedActions,
    IReadOnlyList<string> BlockedReasons,
    int Version);

public static class InitialProcurement
{
    public static DateTimeOffset TruncateToMs(DateTimeOffset value)
        => new(value.UtcTicks - (value.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

    public static DateTimeOffset? ScheduleDeadline(
        DateTimeOffset start, int hours, DateOnly? delivery, DateTimeOffset due, QcSlaSettings settings)
    {
        if (delivery is not { } date) return null;
        var slot = QcScheduleSlots.All.LastOrDefault(s => !QcScheduleSlots.ExceedsDeadline(date, s.Code, due));
        if (slot is null) return null;
        var latest = TruncateToMs(start.AddHours(hours));
        var startMs = TruncateToMs(start);
        if (latest < startMs) return null;
        for (var t = latest; t >= startMs; t = t.AddMinutes(-1))
        {
            if (QcResponsePolicy.EvaluateAutoResponseWindow(t, date, slot.Code, settings).CanAutoAssign)
                return t;
        }
        return null;
    }

    /// <summary>Tính tối đa 2 mốc nhắc: S + 24 giờ và H - 6 giờ; bỏ mốc đã qua / trùng nhau.</summary>
    public static IReadOnlyList<DateTimeOffset> ComputeReminders(DateTimeOffset start, DateTimeOffset? scheduleDueAt)
    {
        if (scheduleDueAt is not { } h) return [];
        var list = new List<DateTimeOffset>(2);
        var r1 = start.AddHours(24);
        var r2 = h.AddHours(-6);
        if (r1 > start && r1 < h) list.Add(r1);
        if (r2 > start && r2 < h && list.All(x => Math.Abs((x - r2).TotalMinutes) >= 60)) list.Add(r2);
        list.Sort();
        return list;
    }

    public static void RequireOpen(ProcurementOrder po, DateTimeOffset now)
    {
        if (po.InitialDeliveryDueAt is { } due &&
            (now > due || po.ProcurementCaseStatus is "Reconciliation" or "ManualReview" or "Closed"))
        {
            throw new BusinessRuleException("sourcing.initial_delivery_deadline_passed",
                "Đã dừng nhận cua lần đầu. Vui lòng xem hồ sơ mua nguồn.");
        }
    }

    public static bool HasRealDelivery(ProcurementOrder po)
        => po.FirstDeliveryEvidenceAt != null || po.ShortageStartedAt != null;

    public static ProcurementEvaluation Evaluate(
        Batch batch,
        ProcurementOrder po,
        DateTimeOffset now,
        bool hasOpenReceipt,
        bool hasPendingArrivalEvidence,
        bool hasActiveRestriction)
    {
        var remindHours = batch.ProcAdminRemindHours ?? 12;
        var reviewHours = batch.ProcAdminReviewHours ?? 24;
        var fallbackHours = batch.ProcAdminFallbackHours ?? 48;
        var realDelivery = HasRealDelivery(po);
        var due = po.InitialDeliveryDueAt;
        var origDue = po.OriginalInitialDeliveryDueAt ?? due;
        var extLimit = po.ExtensionLimitAt;
        var extUsed = po.ExtensionApprovedAt != null;
        var supChanged = po.SupplierChangedAt != null;
        var schedDue = po.ScheduleDueAt;
        var schedOverdue = !realDelivery && po.ScheduleConfirmedAt is null && schedDue is { } h && now > h;
        var deliveryOverdue = !realDelivery && due is { } d && now > d;
        var caseAt = po.ProcurementCaseAt;
        var reviewDue = po.ProcurementReviewDueAt ?? (caseAt?.AddHours(remindHours));
        var escalateAt = po.ProcurementEscalatedAt ?? (caseAt?.AddHours(reviewHours));
        var fallbackAt = due?.AddHours(fallbackHours);

        var waitingFor = ResolveWaitingFor(batch, po, realDelivery, hasOpenReceipt, hasPendingArrivalEvidence, schedOverdue, deliveryOverdue);
        var allowed = new List<string>();
        var blocked = new List<string>();

        if (batch.Status == "Sourcing" && po.Status is not ("Cancelled" or "Received"))
        {
            if (po.ProcurementCaseStatus is "Reconciliation" or "ManualReview")
            {
                allowed.Add("AdminReconcile");
                blocked.Add("Lô đang chờ đối soát chấm dứt; đã khoá nhận cua và thay đổi lịch mới.");
            }
            else if (realDelivery || hasOpenReceipt)
            {
                allowed.Add(hasOpenReceipt ? "CompleteReceipt" : "TrackReplacement");
            }
            else
            {
                if (!deliveryOverdue && po.Status == "AwaitingSchedule")
                    allowed.Add("ConfirmSchedule");
                if (!deliveryOverdue && po.Status == "Ordered" && po.ScheduleStatus == "WaitingForQc")
                    allowed.Add("RetryAssignQc");
                if (po.ProcurementRequest == null)
                {
                    if (!extUsed && extLimit is { } el && now < el)
                        allowed.Add("RequestExtend");
                    else if (extUsed)
                        blocked.Add("Đã dùng hết lượt gia hạn một lần.");

                    if (!supChanged && !hasPendingArrivalEvidence && !deliveryOverdue)
                        allowed.Add("RequestReplaceSupplier");
                    else if (supChanged)
                        blocked.Add("Đã dùng hết lượt thay nhà cung cấp một lần.");

                    allowed.Add("RequestUnableToSource");
                }
                else
                {
                    allowed.Add("SupplementOrWithdrawCase");
                }
                if (hasPendingArrivalEvidence)
                    allowed.Add("AdminVerifyArrival");
                if (deliveryOverdue && !hasPendingArrivalEvidence)
                    blocked.Add("Đã quá hạn giao cua lần đầu; cần Admin xét gia hạn hoặc chuyển đối soát.");
            }
        }
        if (hasActiveRestriction)
            blocked.Add("Trại đang bị tạm khoá tạo lô mới cho đến khi Admin xem xét.");

        return new ProcurementEvaluation(
            ServerNow: now,
            ScheduleDueAt: schedDue,
            SchedulingOverdueAt: po.SchedulingOverdueAt,
            OriginalInitialDeliveryDueAt: origDue,
            EffectiveDeliveryDueAt: due,
            ExtensionLimitAt: extLimit,
            ReviewDueAt: reviewDue,
            EscalateAt: escalateAt,
            FallbackAt: fallbackAt,
            ScheduleOverdue: schedOverdue,
            DeliveryOverdue: deliveryOverdue,
            ExtensionUsed: extUsed,
            SupplierChangeUsed: supChanged,
            CaseStatus: po.ProcurementCaseStatus,
            WaitingFor: waitingFor,
            AllowedActions: allowed,
            BlockedReasons: blocked,
            Version: po.CaseVersion);
    }

    private static string ResolveWaitingFor(
        Batch batch,
        ProcurementOrder po,
        bool realDelivery,
        bool hasOpenReceipt,
        bool hasPendingArrivalEvidence,
        bool schedOverdue,
        bool deliveryOverdue)
    {
        if (batch.Status == "Cancelled" || po.ProcurementCaseStatus == "Closed") return "Completed";
        if (po.ProcurementCaseStatus is "Reconciliation" or "ManualReview") return "AdminReconciliation";
        if (hasPendingArrivalEvidence || po.ProcurementCaseStatus == "VerifyArrival") return "AdminVerifyArrival";
        if (po.ProcurementRequest != null || po.ProcurementCaseStatus == "ScheduleAssistance") return "AdminReview";
        if (hasOpenReceipt) return "QcInspection";
        if (realDelivery) return "ReplacementDelivery";
        if (deliveryOverdue) return "AdminOverdue";
        if (po.Status == "AwaitingSchedule") return schedOverdue ? "OperatorOverdue" : "OperatorSchedule";
        if (po.ScheduleStatus is "PendingQcResponse" or "WaitingForQc") return "QcSchedule";
        if (po.ScheduleStatus == "IncidentReported") return "AdminSupport";
        return "SupplierDelivery";
    }
}
