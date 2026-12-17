namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Khung giờ hẹn cố định theo giờ Việt Nam (UTC+7) cho lịch kiểm đầu vào WF-04 V2.
/// </summary>
public static class QcScheduleSlots
{
    public sealed record SlotDef(string Code, string Label, int StartHour, int EndHour);

    public static readonly IReadOnlyList<SlotDef> All =
    [
        new("S06_08", "06:00–08:00", 6, 8),
        new("S08_10", "08:00–10:00", 8, 10),
        new("S10_12", "10:00–12:00", 10, 12),
        new("S14_16", "14:00–16:00", 14, 16),
        new("S16_18", "16:00–18:00", 16, 18),
    ];

    public const string DefaultSlotCode = "S08_10";
    private static readonly TimeSpan VnOffset = TimeSpan.FromHours(7);

    public static bool IsValid(string? code)
        => !string.IsNullOrWhiteSpace(code) && All.Any(s => s.Code == code);

    public static string? Label(string? code)
        => code is null ? null : All.FirstOrDefault(s => s.Code == code)?.Label;

    public static DateTimeOffset? StartTimeVn(DateOnly date, string? code)
    {
        var def = All.FirstOrDefault(s => s.Code == code);
        if (def is null) return null;
        return new DateTimeOffset(date.ToDateTime(new TimeOnly(def.StartHour, 0)), VnOffset);
    }

    public static DateTimeOffset? EndTimeVn(DateOnly date, string? code)
    {
        var def = All.FirstOrDefault(s => s.Code == code);
        if (def is null) return null;
        return new DateTimeOffset(date.ToDateTime(new TimeOnly(def.EndHour, 0)), VnOffset);
    }

    /// <summary>Khung giờ đã bắt đầu (hoặc không hợp lệ): không cho đặt mới hay tự đổi lịch sang/ra khỏi khung giờ này.</summary>
    public static bool HasSlotStarted(DateOnly date, string code, DateTimeOffset now)
    {
        var start = StartTimeVn(date, code);
        return start is null || now.ToOffset(VnOffset) >= start.Value;
    }

    /// <summary>Khung giờ đã kết thúc (hoặc không hợp lệ).</summary>
    public static bool HasSlotEnded(DateOnly date, string code, DateTimeOffset now)
    {
        var end = EndTimeVn(date, code);
        return end is null || now.ToOffset(VnOffset) >= end.Value;
    }

    public static bool IsSlotOngoing(DateOnly date, string code, DateTimeOffset now)
    {
        var start = StartTimeVn(date, code);
        var end = EndTimeVn(date, code);
        if (start is null || end is null) return false;
        var vnNow = now.ToOffset(VnOffset);
        return vnNow >= start.Value && vnNow < end.Value;
    }

    public static bool ExceedsDeadline(DateOnly date, string code, DateTimeOffset deadline)
    {
        var end = EndTimeVn(date, code);
        return end is null || end.Value > deadline.ToOffset(VnOffset);
    }

    public static bool IsSlotInPast(DateOnly date, string code, DateTimeOffset now)
        => HasSlotStarted(date, code, now);
}

public sealed record QcScheduleSlotOptionResponse(string SlotCode, string Label, bool Available, string? UnavailableReason = null);
