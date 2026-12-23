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
    public void Limits(long target, long minViable, long min, long max)
        => Assert.Equal((min, max), FundingPolicy.Limits(target, minViable, 1_000_000, 10, 40m));
}
