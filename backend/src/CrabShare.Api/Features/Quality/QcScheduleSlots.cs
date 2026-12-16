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

    public static DateTimeOffset? EndTimeVn(DateOnly date, string? code)
    {
        var def = All.FirstOrDefault(s => s.Code == code);
        if (def is null) return null;
        return new DateTimeOffset(date.ToDateTime(new TimeOnly(def.EndHour, 0)), VnOffset);
    }

    public static bool IsSlotInPast(DateOnly date, string code, DateTimeOffset now)
    {
        var vnNow = now.ToOffset(VnOffset);
        var todayVn = DateOnly.FromDateTime(vnNow.DateTime);
        if (date < todayVn) return true;
        if (date > todayVn) return false;
        var end = EndTimeVn(date, code);
        return end is null || vnNow >= end.Value;
    }
}

public sealed record QcScheduleSlotOptionResponse(string SlotCode, string Label, bool Available);
