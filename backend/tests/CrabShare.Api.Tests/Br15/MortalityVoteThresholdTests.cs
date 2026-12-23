using CrabShare.Api.Features.Settlement;

namespace CrabShare.Api.Tests.Br15;

public sealed class MortalityVoteThresholdTests
{
    [Theory]
    [InlineData(29, 40, 70, false)]
    [InlineData(28, 40, 70, true)]   // đúng 70%
    [InlineData(23, 32, 70, false)]  // 71,875%
    [InlineData(22, 32, 70, true)]
    [InlineData(17, 32, 50, false)]
    [InlineData(16, 32, 50, true)]   // đúng 50%
    [InlineData(10, 32, 30, false)]
    [InlineData(9, 32, 30, true)]
    [InlineData(12, 40, 30, true)]   // đúng 30%
    [InlineData(4, 40, 30, true)]
    public void Crossed_uses_whole_numbers_and_includes_the_boundary(int alive, int baseCount, int threshold, bool expected)
        => Assert.Equal(expected, SurvivalThresholds.Crossed(alive, baseCount, threshold));
}
