using CrabShare.Api.Features.Quality;
using Xunit;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T05, T11, T12: mốc giờ và xác minh vị trí của buổi QC thu hoạch (không cần CSDL).</summary>
public sealed class HarvestQcRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 1, 0, 0, TimeSpan.Zero); // 08:00 giờ VN
    private static readonly DateOnly Today = new(2026, 12, 20);
    private static readonly HarvestQcSettings Settings = new(RadiusM: 200, EarlyMinutes: 30, MaxAgeSeconds: 120, MaxAccuracyM: 100);

    private static DateTimeOffset Vn(int hour, int minute, int second = 0)
        => new(2026, 12, 20, hour, minute, second, TimeSpan.FromHours(7));

    [Theory]
    [InlineData(8, 14, 59, false)]
    [InlineData(8, 15, 0, true)]
    public void Farmer_can_report_a_missing_inspector_from_fifteen_minutes(int h, int m, int s, bool due)
        => Assert.Equal(due, HarvestQcRules.IsLate(Vn(h, m, s), HarvestQcRules.SlotStart(Today, "S08_10"), Vn(7, 0)));

    [Theory]
    [InlineData(8, 29, 59, false)]
    [InlineData(8, 30, 0, true)]
    public void No_show_is_due_from_thirty_minutes(int h, int m, int s, bool due)
        => Assert.Equal(due, HarvestQcRules.IsNoShow(Vn(h, m, s), HarvestQcRules.SlotStart(Today, "S08_10"), Vn(7, 0)));

    [Fact]
    public void Lateness_counts_from_the_acceptance_when_the_inspector_accepted_after_the_slot_started()
    {
        var start = HarvestQcRules.SlotStart(Today, "S08_10");
        Assert.False(HarvestQcRules.IsNoShow(Vn(9, 29), start, acceptedAt: Vn(9, 0)));
        Assert.True(HarvestQcRules.IsNoShow(Vn(9, 30), start, acceptedAt: Vn(9, 0)));
    }

    [Theory]
    [InlineData(7, 29, false)]
    [InlineData(7, 30, true)]
    [InlineData(10, 0, true)]
    [InlineData(10, 1, false)]
    public void Check_in_window_runs_from_the_early_margin_to_the_end_of_the_slot(int h, int m, bool open)
        => Assert.Equal(open, HarvestQcRules.InCheckInWindow(Vn(h, m), Today, "S08_10", Settings.EarlyMinutes));

    [Fact]
    public void Check_in_window_never_opens_the_day_before()
    {
        var yesterday = Vn(23, 59).AddDays(-1);
        Assert.False(HarvestQcRules.InCheckInWindow(yesterday, Today, "S08_10", 24 * 60));
    }

    [Fact]
    public void A_visit_without_a_slot_has_no_window()
        => Assert.True(HarvestQcRules.InCheckInWindow(Vn(23, 0), Today, null, 30));

    private static LocationResult Evaluate(decimal lat, int accuracy = 10, int ageSeconds = 5, HarvestQcSettings? settings = null)
        => HarvestQcRules.EvaluateLocation(8.760000m, 105.050000m,
            new LocationSample(lat, 105.050000m, accuracy, Now.AddSeconds(-ageSeconds)), Now, settings ?? Settings);

    [Fact]
    public void Inside_the_radius_is_accepted_and_the_distance_comes_from_the_server()
    {
        var result = Evaluate(8.761000m); // ~111 m
        Assert.Equal(LocationVerdict.Ok, result.Verdict);
        Assert.InRange(result.DistanceM!.Value, 105, 118);
    }

    [Fact]
    public void The_radius_boundary_is_compared_before_rounding_and_follows_the_setting()
    {
        const decimal lat = 8.761799m; // ~200,04 m: làm tròn là 200 nhưng vẫn ngoài 200 m
        var outside = Evaluate(lat);
        Assert.Equal(LocationVerdict.OutOfRadius, outside.Verdict);
        Assert.Equal(200, outside.DistanceM);
        Assert.Equal(LocationVerdict.Ok, Evaluate(8.761798m).Verdict); // ~199,93 m
        Assert.Equal(LocationVerdict.Ok, Evaluate(lat, settings: Settings with { RadiusM = 201 }).Verdict);
        Assert.Equal(LocationVerdict.OutOfRadius, Evaluate(8.761000m, settings: Settings with { RadiusM = 100 }).Verdict);
    }

    [Theory]
    [InlineData(100, 120, LocationVerdict.Ok)]
    [InlineData(101, 5, LocationVerdict.Inaccurate)]
    [InlineData(10, 121, LocationVerdict.Stale)]
    [InlineData(10, -121, LocationVerdict.Stale)]
    public void Old_or_imprecise_samples_are_not_trusted(int accuracy, int ageSeconds, LocationVerdict expected)
        => Assert.Equal(expected, Evaluate(8.760100m, accuracy, ageSeconds).Verdict);

    [Fact]
    public void Missing_or_impossible_coordinates_are_never_accepted()
    {
        Assert.Equal(LocationVerdict.NoLocation,
            HarvestQcRules.EvaluateLocation(8.76m, 105.05m, new LocationSample(null, null, null, null), Now, Settings).Verdict);
        Assert.Equal(LocationVerdict.NoLocation,
            HarvestQcRules.EvaluateLocation(8.76m, 105.05m, new LocationSample(95m, 105.05m, 10, Now), Now, Settings).Verdict);
        Assert.Equal(LocationVerdict.NoSiteCoordinates,
            HarvestQcRules.EvaluateLocation(null, null, new LocationSample(8.76m, 105.05m, 10, Now), Now, Settings).Verdict);
    }
}
