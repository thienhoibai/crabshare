using CrabShare.Api.Common.Parameters;

namespace CrabShare.Api.Features.Quality;

public sealed record QcSlaSettings(
    int Over24hMinutes,
    int From6To24hMinutes,
    int From2To6hMinutes,
    int AdminUrgentMinutes,
    int AutoAssignMaxAttempts,
    int BusinessStartHourVn,
    int BusinessEndHourVn,
    bool RegionFilterEnabled);

public sealed record QcAutoWindowEvaluation(
    bool CanAutoAssign,
    string? WaitingReason,
    DateTimeOffset? ResponseDueAt,
    int BusinessMinutesAllowed,
    DateTimeOffset? SlotStartAt);

public static class QcResponsePolicy
{
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public const string WaitingReasonNoEligibleQc = "NoEligibleQc";
    public const string WaitingReasonMaxAttemptsReached = "MaxAttemptsReached";
    public const string WaitingReasonUrgentWindow = "UrgentWindow";
    public const string WaitingReasonInsufficientBusinessTime = "InsufficientBusinessTime";
    public const string WaitingReasonMissingSiteProvince = "MissingSiteProvince";

    public const string SourceAutoSchedule = "AutoSchedule";
    public const string SourceAutoReassign = "AutoReassign";
    public const string SourceAdminManual = "AdminManual";
    public const string SourceAdminUrgent = "AdminUrgent";
    public const string SourceRescheduleProposal = "RescheduleProposal";
    public const string SourceRestoreAfterCancel = "RestoreAfterCancel";

    public static async Task<QcSlaSettings> ReadSettingsAsync(PlatformParameters parameters, CancellationToken ct)
    {
        var snap = await parameters.SnapshotAsync(ct: ct);

        int ReadInt(string key) => (int)decimal.Truncate(
            snap.TryGetValue(key, out var val) ? val : ParamKeys.SourcingDefaults[key]);

        var startHour = Math.Clamp(ReadInt(ParamKeys.QcScheduleBusinessStartHourVn), 0, 23);
        var endHour = Math.Clamp(ReadInt(ParamKeys.QcScheduleBusinessEndHourVn), startHour + 1, 24);

        return new QcSlaSettings(
            Over24hMinutes: Math.Max(1, ReadInt(ParamKeys.QcScheduleResponseOver24hMinutes)),
            From6To24hMinutes: Math.Max(1, ReadInt(ParamKeys.QcScheduleResponse6To24hMinutes)),
            From2To6hMinutes: Math.Max(1, ReadInt(ParamKeys.QcScheduleResponse2To6hMinutes)),
            AdminUrgentMinutes: Math.Max(1, ReadInt(ParamKeys.QcScheduleAdminUrgentResponseMinutes)),
            AutoAssignMaxAttempts: Math.Max(1, ReadInt(ParamKeys.QcScheduleAutoAssignMaxAttempts)),
            BusinessStartHourVn: startHour,
            BusinessEndHourVn: endHour,
            RegionFilterEnabled: ReadInt(ParamKeys.QcOnSiteRegionFilterEnabled) == 1);
    }

    public static QcAutoWindowEvaluation EvaluateAutoResponseWindow(
        DateTimeOffset assignedAt,
        DateOnly scheduledDate,
        string slotCode,
        QcSlaSettings settings)
    {
        var slotStart = QcScheduleSlots.StartTimeVn(scheduledDate, slotCode);
        if (slotStart is null)
            return new QcAutoWindowEvaluation(false, WaitingReasonUrgentWindow, null, 0, null);

        var delta = slotStart.Value - assignedAt;
        if (delta <= TimeSpan.Zero || delta < TimeSpan.FromHours(2))
            return new QcAutoWindowEvaluation(false, WaitingReasonUrgentWindow, null, 0, slotStart);

        var allowedMinutes = delta > TimeSpan.FromHours(24)
            ? settings.Over24hMinutes
            : delta >= TimeSpan.FromHours(6)
                ? settings.From6To24hMinutes
                : settings.From2To6hMinutes;

        var dueAt = AddBusinessMinutes(assignedAt, allowedMinutes, settings.BusinessStartHourVn, settings.BusinessEndHourVn);
        if (dueAt > slotStart.Value)
            return new QcAutoWindowEvaluation(false, WaitingReasonInsufficientBusinessTime, null, allowedMinutes, slotStart);

        return new QcAutoWindowEvaluation(true, null, dueAt, allowedMinutes, slotStart);
    }

    public static DateTimeOffset AddBusinessMinutes(
        DateTimeOffset start,
        int businessMinutes,
        int startHourVn,
        int endHourVn)
    {
        if (businessMinutes <= 0) return start;
        var safeStart = Math.Clamp(startHourVn, 0, 23);
        var safeEnd = Math.Clamp(endHourVn, safeStart + 1, 24);

        var vn = start.ToOffset(VietnamOffset);
        var remaining = TimeSpan.FromMinutes(businessMinutes);

        for (var guard = 0; guard < 365 && remaining > TimeSpan.Zero; guard++)
        {
            var date = DateOnly.FromDateTime(vn.DateTime);
            var windowStart = new DateTimeOffset(date.ToDateTime(new TimeOnly(safeStart, 0)), VietnamOffset);
            var windowEnd = safeEnd == 24
                ? new DateTimeOffset(date.AddDays(1).ToDateTime(TimeOnly.MinValue), VietnamOffset)
                : new DateTimeOffset(date.ToDateTime(new TimeOnly(safeEnd, 0)), VietnamOffset);

            var cursor = vn > windowStart ? vn : windowStart;
            if (cursor < windowEnd)
            {
                var available = windowEnd - cursor;
                if (available >= remaining)
                    return cursor + remaining;
                remaining -= available;
            }

            vn = new DateTimeOffset(date.AddDays(1).ToDateTime(new TimeOnly(safeStart, 0)), VietnamOffset);
        }

        return vn;
    }

    public static DateTimeOffset ComputeAdminUrgentDueAt(
        DateTimeOffset assignedAt,
        DateOnly scheduledDate,
        string slotCode,
        int urgentMinutes)
    {
        var rawDue = assignedAt.AddMinutes(Math.Max(1, urgentMinutes));
        var start = QcScheduleSlots.StartTimeVn(scheduledDate, slotCode);
        if (start is { } s && assignedAt < s)
            return rawDue <= s ? rawDue : s;

        var end = QcScheduleSlots.EndTimeVn(scheduledDate, slotCode);
        if (end is { } e && assignedAt < e)
            return rawDue <= e ? rawDue : e;

        return rawDue;
    }

    public static DateTimeOffset? ComputeReminderAt(
        DateTimeOffset assignedAt,
        DateTimeOffset responseDueAt,
        int businessMinutes,
        int startHourVn,
        int endHourVn)
    {
        if (responseDueAt <= assignedAt) return null;
        var reminder = businessMinutes > 0
            ? AddBusinessMinutes(assignedAt, Math.Max(1, businessMinutes / 2), startHourVn, endHourVn)
            : assignedAt + TimeSpan.FromTicks((responseDueAt - assignedAt).Ticks / 2);

        return reminder > assignedAt && reminder < responseDueAt ? reminder : null;
    }

    public static string? DescribeWaitingReason(string? reason, string? siteName = null)
        => reason switch
        {
            WaitingReasonMaxAttemptsReached =>
                "Đã hết 3 lượt phân công QC tự động cho khung giờ này. Hệ thống đã báo Admin bố trí QC.",
            WaitingReasonUrgentWindow =>
                "Cận giờ hẹn kiểm (còn dưới 2 giờ). Hệ thống đã chuyển Admin bố trí QC khẩn.",
            WaitingReasonInsufficientBusinessTime =>
                "Không đủ thời gian làm việc để QC phản hồi trước giờ hẹn. Hệ thống đã chuyển Admin bố trí khẩn.",
            WaitingReasonMissingSiteProvince =>
                string.IsNullOrWhiteSpace(siteName)
                    ? "Địa điểm nhận cua chưa có tỉnh/thành hợp lệ để lọc QC đúng địa bàn; hãy cập nhật địa điểm trại hoặc báo Admin."
                    : $"Địa điểm nhận cua ({siteName}) chưa có tỉnh/thành hợp lệ để lọc QC đúng địa bàn; hãy cập nhật hồ sơ địa điểm hoặc báo Admin.",
            WaitingReasonNoEligibleQc =>
                "Chưa có QC phù hợp còn trống lịch ở khung giờ này. Admin đang bố trí QC thay thế.",
            _ => null,
        };
}
