using CrabShare.Api.Features.Contracts;

namespace CrabShare.Api.Tests;

public class VndWordsTests
{
    [Theory]
    [InlineData(0, "Không đồng")]
    [InlineData(5_000_000, "Năm triệu đồng")]
    [InlineData(1_050_000, "Một triệu không trăm năm mươi nghìn đồng")]
    [InlineData(15_000, "Mười lăm nghìn đồng")]
    [InlineData(21_000, "Hai mươi mốt nghìn đồng")]
    [InlineData(24_000, "Hai mươi tư nghìn đồng")]
    [InlineData(105, "Một trăm linh năm đồng")]
    [InlineData(42_500_000, "Bốn mươi hai triệu năm trăm nghìn đồng")]
    [InlineData(1_000_000_005, "Một tỷ không trăm linh năm đồng")]
    public void Doc_so_tien_thanh_chu(long amount, string expected) => Assert.Equal(expected, VndWords.Read(amount));
}
