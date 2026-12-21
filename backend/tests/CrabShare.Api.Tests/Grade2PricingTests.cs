using CrabShare.Api.Features.Batches;

namespace CrabShare.Api.Tests;

public class Grade2PricingTests
{
    private static readonly (string, decimal)[] Offers = [("M", 380_000m), ("L", 450_000m), ("OUT", 250_000m)];

    [Theory]
    [InlineData("L", "BELOW", 382_500)]
    [InlineData("M", "BELOW", 323_000)]
    [InlineData("XL", "BELOW", 382_500)] // Lô không chào giá XL: lấy khoảng nhỏ hơn gần nhất
    [InlineData("OUT", "G1", 250_000)]   // ngoài quy cách mà Đạt: đúng giá chào
    [InlineData("OUT", "BELOW", 212_500)]
    public void Price_is_the_pass_price_of_the_same_size_minus_the_discount(string size, string grade, long expected)
        => Assert.Equal(expected, Grade2Pricing.PricePerKg(size, grade, Offers, 15m));

    [Fact]
    public void Smaller_than_every_offer_uses_the_smallest_offer_and_no_out_offer_has_no_price()
    {
        Assert.Equal(405_000, Grade2Pricing.PricePerKg("M", "BELOW", [("L", 450_000m)], 10m));
        Assert.Null(Grade2Pricing.PricePerKg("OUT", "G1", [("L", 450_000m)], 10m));
    }
}
