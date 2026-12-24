using CrabShare.Api.Features.Batches;

namespace CrabShare.Api.Features.Quality;

public sealed record HarvestQcSettings(int RadiusM, int EarlyMinutes, int MaxAgeSeconds, int MaxAccuracyM);

public sealed record LocationSample(decimal? Latitude, decimal? Longitude, int? AccuracyM, DateTimeOffset? SampledAt);

public enum LocationVerdict { Ok, NoLocation, NoSiteCoordinates, Stale, Inaccurate, OutOfRadius }

public sealed record LocationResult(LocationVerdict Verdict, int? DistanceM);

/// <summary>Mốc giờ và xác minh vị trí của buổi QC thu hoạch. Hàm thuần, mọi giờ so theo đồng hồ máy chủ.</summary>
public static class HarvestQcRules
{
    public static readonly TimeSpan PlanLead = TimeSpan.FromHours(48);
    public static readonly TimeSpan UnconfirmedLead = TimeSpan.FromHours(24);
    public static readonly TimeSpan ReminderLead = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan NoShowAfter = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan AckRemindAfter = TimeSpan.FromMinutes(15);
    public const int MaxAckReminders = 3;
    public static readonly TimeSpan ExplanationWindow = TimeSpan.FromHours(24);
    public static readonly TimeSpan AdminDecisionWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan VnOffset = TimeSpan.FromHours(7);

    public static DateOnly VnDay(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(VnOffset).DateTime);

    public static DateTimeOffset SlotStart(DateOnly date, string slotCode)
        => QcScheduleSlots.StartTimeVn(date, slotCode) ?? throw new ArgumentException($"Khung giờ không hợp lệ: {slotCode}", nameof(slotCode));

    // Nhân viên nhận lịch sau giờ hẹn thì chỉ tính trễ từ lúc nhận, không coi là vắng từ trước khi có nhiệm vụ.
    public static bool IsLate(DateTimeOffset now, DateTimeOffset slotStart, DateTimeOffset acceptedAt)
        => now >= Later(slotStart, acceptedAt) + LateAfter;

    public static bool IsNoShow(DateTimeOffset now, DateTimeOffset slotStart, DateTimeOffset acceptedAt)
        => now >= Later(slotStart, acceptedAt) + NoShowAfter;

    /// <summary>Từ giờ hẹn trừ khoảng đến sớm tới hết khung, chỉ trong đúng ngày hẹn. Buổi không có khung thì luôn mở.</summary>
    public static bool InCheckInWindow(DateTimeOffset now, DateOnly date, string? slotCode, int earlyMinutes)
    {
        if (slotCode is null) return true;
        var start = SlotStart(date, slotCode);
        var end = QcScheduleSlots.EndTimeVn(date, slotCode)!.Value;
        return VnDay(now) == date && now >= start.AddMinutes(-earlyMinutes) && now <= end;
    }

    public static LocationResult EvaluateLocation(decimal? siteLatitude, decimal? siteLongitude, LocationSample sample, DateTimeOffset now, HarvestQcSettings settings)
    {
        if (sample is not { Latitude: { } lat, Longitude: { } lng, AccuracyM: { } accuracy, SampledAt: { } sampledAt }
            || lat is < -90 or > 90 || lng is < -180 or > 180 || accuracy < 0)
            return new LocationResult(LocationVerdict.NoLocation, null);
        if (siteLatitude is not { } siteLat || siteLongitude is not { } siteLng)
            return new LocationResult(LocationVerdict.NoSiteCoordinates, null);
        var metres = BatchExploreService.DistanceKm(siteLat, siteLng, lat, lng) * 1000m;
        var distance = (int)Math.Min(int.MaxValue, Math.Round(metres));
        if ((now - sampledAt).Duration() > TimeSpan.FromSeconds(settings.MaxAgeSeconds)) return new LocationResult(LocationVerdict.Stale, distance);
        if (accuracy > settings.MaxAccuracyM) return new LocationResult(LocationVerdict.Inaccurate, distance);
        return new LocationResult(metres <= settings.RadiusM ? LocationVerdict.Ok : LocationVerdict.OutOfRadius, distance);
    }

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;
}
