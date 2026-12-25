using CrabShare.Api.Features.Holding;

namespace CrabShare.Api.Features.Quality;

/// <summary>Một khung thăm trại cụ thể kèm hạn QC phải trả lời. Urgent: chỉ Admin mới được đặt.</summary>
public sealed record VisitSlot(DateOnly Date, string Code, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset ResponseDueAt, bool Urgent);

/// <summary>
/// Thời điểm và khung giờ của lịch thăm trại giữa vụ (BR-233). E = thời điểm muộn hơn giữa nửa chu kỳ
/// và lúc giải ngân mốc nhận cua; hệ thống tự tìm khung bắt đầu từ E và kết thúc không quá E + 48 giờ.
/// </summary>
public static class MidCycleVisitPolicy
{
    /// <summary>Hệ thống bắt đầu mời QC sớm bấy nhiêu trước E.</summary>
    public static readonly TimeSpan LeadTime = TimeSpan.FromHours(48);

    /// <summary>Khung tự phân phải kết thúc trong khoảng này sau E.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromHours(48);

    public static DateTimeOffset EligibleAt(DateTimeOffset stockedAt, short cycleDays, DateTimeOffset? previousReleasedAt)
    {
        var half = HoldingStartPolicy.ComputeMidCycleEligibleAt(stockedAt, cycleDays)
                   ?? throw new ArgumentOutOfRangeException(nameof(cycleDays), "Chu kỳ nuôi phải lớn hơn 0.");
        return previousReleasedAt is { } released && released > half ? released : half;
    }

    /// <summary>Các khung hệ thống được tự mời tại thời điểm <paramref name="now"/>, sớm nhất trước.</summary>
    public static IReadOnlyList<VisitSlot> AutoSlots(DateTimeOffset eligibleAt, DateTimeOffset now, QcSlaSettings sla)
    {
        var deadline = eligibleAt + Grace;
        var slots = new List<VisitSlot>();
        var date = HoldingStartPolicy.ToVnDate(eligibleAt);
        for (var last = HoldingStartPolicy.ToVnDate(deadline); date <= last; date = date.AddDays(1))
        foreach (var def in QcScheduleSlots.All)
        {
            var start = QcScheduleSlots.StartTimeVn(date, def.Code)!.Value;
            var end = QcScheduleSlots.EndTimeVn(date, def.Code)!.Value;
            if (start < eligibleAt || end > deadline) continue;
            var window = QcResponsePolicy.EvaluateAutoResponseWindow(now, date, def.Code, sla);
            if (window.CanAutoAssign)
                slots.Add(new VisitSlot(date, def.Code, start, end, window.ResponseDueAt!.Value, false));
        }
        return slots;
    }

    /// <summary>Khung Admin tự chọn; null khi trước E, đã bắt đầu hoặc mã khung sai.</summary>
    public static VisitSlot? ManualSlot(DateOnly date, string code, DateTimeOffset eligibleAt, DateTimeOffset now, QcSlaSettings sla)
    {
        if (QcScheduleSlots.StartTimeVn(date, code) is not { } start || start < eligibleAt || start <= now) return null;
        var end = QcScheduleSlots.EndTimeVn(date, code)!.Value;
        var window = QcResponsePolicy.EvaluateAutoResponseWindow(now, date, code, sla);
        return window.CanAutoAssign
            ? new VisitSlot(date, code, start, end, window.ResponseDueAt!.Value, false)
            : new VisitSlot(date, code, start, end, QcResponsePolicy.ComputeAdminUrgentDueAt(now, date, code, sla.AdminUrgentMinutes), true);
    }
}
