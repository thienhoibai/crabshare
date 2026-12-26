using CrabShare.Api.Features.Funding;

namespace CrabShare.Api.Tests;

/// <summary>Mức góp thấp nhất, cao nhất của mỗi nhà đầu tư trong một Lô gọi vốn.</summary>
public sealed class FundingPolicyTests
{
    [Theory]
    [InlineData(20_000_000, 16_000_000, 2_000_000, 8_000_000)]   // ngưỡng 80%
    [InlineData(20_000_000, 14_000_000, 2_000_000, 7_000_000)]   // ngưỡng 70%: nửa vốn tối thiểu
    [InlineData(5_000_000, 4_000_000, 1_000_000, 2_000_000)]     // sàn 1 triệu
    [InlineData(20_000_005, 16_000_004, 2_000_001, 8_000_002)]   // tối thiểu làm tròn lên, tối đa làm tròn thường
    [InlineData(20_000_004, 16_000_004, 2_000_001, 8_000_002)]   // tối đa làm tròn lên khi phần lẻ quá nửa đồng
    [InlineData(20_000_000, 14_000_001, 2_000_000, 7_000_000)]   // nửa vốn tối thiểu bỏ phần lẻ
    public void Limits(long target, long minViable, long min, long max)
        => Assert.Equal((min, max), FundingPolicy.Limits(target, minViable, 1_000_000, 10, 40m));

    // Lô 20 triệu, mỗi người 2 đến 8 triệu.
    [Theory]
    [InlineData(0, 0, 0, 2_000_000, 8_000_000, null)]
    [InlineData(0, 0, 5_000_000, 2_000_000, 3_000_000, null)]
    [InlineData(0, 0, 7_000_000, 0, 0, "InvestorLimit")]
    [InlineData(18_500_000, 0, 0, 1_500_000, 1_500_000, null)]                  // phần lẻ cuối: góp đúng phần còn lại
    [InlineData(18_500_000, 0, 7_000_000, 0, 0, "InvestorLimit")]
    [InlineData(10_000_000, 9_000_000, 0, 0, 0, "WaitingForHolds")]
    [InlineData(18_500_000, 1_500_000, 0, 0, 0, "WaitingForHolds")]
    [InlineData(20_000_000, 0, 0, 0, 0, "Full")]
    [InlineData(10_000_000, 7_000_000, 0, 2_000_000, 3_000_000, null)]          // phần đang giữ chỗ thu hẹp mức cao nhất
    public void Room(long confirmed, long reserved, long mine, long min, long max, string? block)
        => Assert.Equal(new FundingRoom(min, max, block),
            FundingPolicy.Room(20_000_000, 2_000_000, 8_000_000, confirmed, reserved, mine));

    [Theory]
    [InlineData(null, 24)]
    [InlineData(25, 24)]
    [InlineData(24, 24)]
    [InlineData(23, 23)]   // hạn gọi vốn tới trước
    public void OperatorSignDueAt(int? deadlineInHours, int dueInHours)
    {
        var paidAt = new DateTimeOffset(2026, 12, 23, 9, 30, 0, TimeSpan.FromHours(7));
        var deadline = deadlineInHours is { } hours ? paidAt.AddHours(hours) : (DateTimeOffset?)null;
        Assert.Equal(paidAt.AddHours(dueInHours), FundingPolicy.OperatorSignDueAt(paidAt, deadline));
    }
}
