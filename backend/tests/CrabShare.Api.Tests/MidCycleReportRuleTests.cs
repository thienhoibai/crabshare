using CrabShare.Api.Features.Quality;

namespace CrabShare.Api.Tests;

/// <summary>Biên bản giữa vụ nào mở được mốc, và khi nào một bất thường còn chặn (BR-233).</summary>
public sealed class MidCycleReportRuleTests
{
    private static DateTimeOffset At(int day) => new(2026, 12, day, 9, 0, 0, TimeSpan.FromHours(7));

    private static MidCycleVisit Visit(int day, string? outcome = "Normal", int seen = 5, int? expected = 5, int? createdDay = null)
        => new($"TT{day:D2}", At(day), At(createdDay ?? day), outcome, seen, expected);

    [Fact]
    public void A_normal_visit_after_the_mark_is_valid()
    {
        var result = MidCycleReportRule.Evaluate([Visit(17)], At(16));

        Assert.Equal(At(17), result.ValidVisitAt);
        Assert.Null(result.BlockingAnomaly);
    }

    [Fact]
    public void Visits_dated_before_the_mark_do_not_count()
    {
        Assert.Null(MidCycleReportRule.Evaluate([Visit(15)], At(16)).ValidVisitAt);
        Assert.Null(MidCycleReportRule.Evaluate([Visit(17, createdDay: 15)], At(16)).ValidVisitAt);
    }

    [Theory]
    [InlineData("Anomaly", 5, 5)]
    [InlineData("Normal", 0, null)]
    [InlineData(null, 4, 5)]
    public void A_newer_anomaly_blocks_an_older_good_visit(string? outcome, int seen, int? expected)
    {
        var result = MidCycleReportRule.Evaluate([Visit(17), Visit(18, outcome, seen, expected)], At(16));

        Assert.Equal("TT18", result.BlockingAnomaly?.ReportNo);
    }

    [Fact]
    public void A_newer_good_visit_clears_the_anomaly()
    {
        var result = MidCycleReportRule.Evaluate([Visit(17, "Anomaly", 4, 5), Visit(18)], At(16));

        Assert.Equal(At(18), result.ValidVisitAt);
        Assert.Null(result.BlockingAnomaly);
    }

    [Fact]
    public void An_anomaly_at_the_same_time_as_the_good_visit_still_blocks()
    {
        var result = MidCycleReportRule.Evaluate([Visit(17), new("TTX", At(17), At(17), "Anomaly", 0, 5)], At(16));

        Assert.Equal("TTX", result.BlockingAnomaly?.ReportNo);
    }

    [Fact]
    public void Old_reports_without_an_outcome_are_read_by_their_counts()
    {
        Assert.Equal(At(17), MidCycleReportRule.Evaluate([Visit(17, outcome: null, expected: null)], At(16)).ValidVisitAt);
        Assert.Null(MidCycleReportRule.Evaluate([Visit(17, outcome: null, seen: 0, expected: null)], At(16)).ValidVisitAt);
    }

    [Fact]
    public void An_anomaly_from_before_the_mark_does_not_block_a_missing_visit()
        => Assert.Null(MidCycleReportRule.Evaluate([Visit(10, "Anomaly", 0, 5)], At(16)).BlockingAnomaly);
}
