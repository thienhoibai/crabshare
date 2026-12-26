using CrabShare.Api.Features.Quality;

namespace CrabShare.Api.Tests;

/// <summary>Quy tắc chọn hộp QC phải kiểm khi thăm trại giữa vụ: 20% số hộp đang nuôi, tối thiểu 5 hộp.</summary>
public sealed class SiteVisitSampleTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    [InlineData(10, 5)]
    [InlineData(25, 5)]
    [InlineData(26, 6)]
    [InlineData(29, 6)]
    [InlineData(32, 7)]
    [InlineData(100, 20)]
    [InlineData(101, 21)]
    public void Size_is_twenty_percent_rounded_up_with_a_floor_of_five(int occupied, int expected)
        => Assert.Equal(expected, SiteVisitSample.Size(occupied));

    [Fact]
    public void Same_seed_draws_the_same_boxes_whatever_the_input_order()
    {
        long[] occupied = [.. Enumerable.Range(1, 40).Select(i => (long)i)];

        var first = SiteVisitSample.Pick("seed-a", occupied, []);
        var again = SiteVisitSample.Pick("seed-a", [.. occupied.Reverse()], []);

        Assert.Equal(8, first.Distinct().Count());
        Assert.Equal(first.Order(), again.Order());
        Assert.Subset(occupied.ToHashSet(), first.ToHashSet());
    }

    [Fact]
    public void Different_seeds_do_not_keep_drawing_the_same_boxes()
    {
        long[] occupied = [.. Enumerable.Range(1, 40).Select(i => (long)i)];

        var drawn = Enumerable.Range(0, 200).SelectMany(i => SiteVisitSample.Pick($"seed-{i}", occupied, [])).ToHashSet();

        Assert.Equal(40, drawn.Count);
    }

    [Fact]
    public void Emptied_box_is_replaced_and_the_others_stay()
    {
        long[] occupied = [.. Enumerable.Range(1, 30).Select(i => (long)i)];
        var before = SiteVisitSample.Pick("seed-a", occupied, []);
        var emptied = before[0];

        var after = SiteVisitSample.Pick("seed-a", [.. occupied.Where(x => x != emptied)], []);

        Assert.Equal(before.Count, after.Count);
        Assert.DoesNotContain(emptied, after);
        Assert.Empty(before.Skip(1).Except(after));
    }

    [Fact]
    public void Recheck_boxes_are_always_in_the_sample_and_the_rest_is_filled_up()
    {
        long[] occupied = [.. Enumerable.Range(1, 30).Select(i => (long)i)];

        var sample = SiteVisitSample.Pick("seed-a", occupied, [7, 23]);

        Assert.Equal(6, sample.Distinct().Count());
        Assert.Contains(7, sample);
        Assert.Contains(23, sample);
    }

    [Fact]
    public void Sample_grows_when_more_boxes_need_a_recheck_than_the_normal_size()
    {
        long[] occupied = [.. Enumerable.Range(1, 10).Select(i => (long)i)];

        var sample = SiteVisitSample.Pick("seed-a", occupied, [1, 2, 3, 4, 5, 6, 7]);

        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6, 7 }, sample.Order());
    }

    [Fact]
    public void Recheck_box_that_is_no_longer_occupied_is_dropped()
        => Assert.DoesNotContain(99, SiteVisitSample.Pick("seed-a", [1, 2, 3], [99]));
}
