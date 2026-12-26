using CrabShare.Api.Features.Delivery;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Chia cua còn lại cho nhà đầu tư theo vốn: không cắt cua, phần lệch bù bằng tiền khi quyết toán, tổng tiền bù luôn bằng 0.
/// </summary>
public sealed class SurplusDistributionMathTests
{
    private static long Sum(Dictionary<long, List<int>> assigned, IReadOnlyList<long> values, long investor) => assigned[investor].Sum(i => values[i]);

    [Fact]
    public void Uneven_capital_gets_crabs_in_proportion_and_every_crab_goes_to_one_investor()
    {
        // Vốn 2:1, cua trị giá 1.500.000 đ: phần theo vốn 1.000.000 và 500.000; chia khít được nên không lệch.
        long[] values = [500_000, 400_000, 300_000, 200_000, 100_000];
        var shares = new List<(long, long)> { (1, 2_000_000), (2, 1_000_000) };
        var assigned = Distribution.Assign(values, shares);
        Assert.Equal(Enumerable.Range(0, values.Length), assigned.Values.SelectMany(v => v).Order());
        Assert.Equal(1_000_000, Sum(assigned, values, 1));
        Assert.Equal(500_000, Sum(assigned, values, 2));
    }

    [Fact]
    public void Crabs_cannot_be_cut_so_the_gap_is_settled_in_money_and_offsets_sum_to_zero()
    {
        // Hai người góp bằng nhau, chỉ còn 2 con 600.000 và 300.000: phần mỗi người 450.000, người nhận con lớn trả bù 150.000.
        long[] values = [600_000, 300_000];
        var shares = new List<(long, long)> { (1, 1_000_000), (2, 1_000_000) };
        var assigned = Distribution.Assign(values, shares);
        var received = new[] { new DistributionShare(1, 1_000_000, Sum(assigned, values, 1), 450_000, 0), new DistributionShare(2, 1_000_000, Sum(assigned, values, 2), 450_000, 0) };
        var (adjust, uncovered) = Distribution.Adjust(received, new Dictionary<long, long> { [1] = 2_000_000, [2] = 2_000_000 });
        Assert.Equal(-150_000, adjust[1]);
        Assert.Equal(150_000, adjust[2]);
        Assert.Equal(0, adjust.Values.Sum());
        Assert.Equal(0, uncovered);
    }

    [Fact]
    public void Loss_making_lot_never_takes_more_than_the_investor_is_paid_and_records_the_rest()
    {
        // Lô lỗ: người nhận dư cua chỉ còn 100.000 được chia nên chỉ trừ 100.000; 50.000 không trừ được được báo riêng, tổng bù vẫn bằng 0.
        var received = new[] { new DistributionShare(1, 1_000_000, 600_000, 450_000, 0), new DistributionShare(2, 1_000_000, 300_000, 450_000, 0) };
        var (adjust, uncovered) = Distribution.Adjust(received, new Dictionary<long, long> { [1] = 100_000, [2] = 0 });
        Assert.Equal(-100_000, adjust[1]);
        Assert.Equal(100_000, adjust[2]);
        Assert.Equal(0, adjust.Values.Sum());
        Assert.Equal(50_000, uncovered);
    }

    [Fact]
    public void Zero_value_crabs_are_spread_evenly_instead_of_piling_on_one_investor()
    {
        // Cua loại Lô không chào giá có giá trị 0: không đổi phần thiếu, nên chia đều số con.
        long[] values = [300_000, 0, 0, 0, 0];
        var shares = new List<(long, long)> { (1, 1_000_000), (2, 1_000_000) };
        var assigned = Distribution.Assign(values, shares);
        Assert.Equal(2, assigned[1].Count(i => values[i] == 0));
        Assert.Equal(2, assigned[2].Count(i => values[i] == 0));
    }

    [Fact]
    public void Follow_up_split_counts_what_each_investor_already_received()
    {
        // Lần trước người 1 đã nhận 600.000, người 2 chưa nhận gì; cua khách trả về 300.000 phải vào người 2.
        long[] values = [300_000];
        var shares = new List<(long, long)> { (1, 1_000_000), (2, 1_000_000) };
        var assigned = Distribution.Assign(values, shares, new Dictionary<long, long> { [1] = 600_000 });
        Assert.Equal([0], assigned[2]);
        Assert.Empty(assigned[1]);
    }
}
