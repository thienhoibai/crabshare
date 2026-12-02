using CrabShare.Api.Features.Sales;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

public sealed class DeliveryTariffFixture : Br15Fixture
{
    protected override void Configure(IWebHostBuilder builder) => builder
        .UseSetting("Jobs:Enabled", "false")
        .UseSetting("DeliveryTariff:Enabled", "true")
        .UseSetting("DeliveryTariff:From50Km", "100000")
        .UseSetting("DeliveryTariff:From100Km", "150000")
        .UseSetting("DeliveryTariff:From150Km", "200000");
}

[Trait("Category", "Database")]
public sealed class DeliveryTariffTests(DeliveryTariffFixture f) : IClassFixture<DeliveryTariffFixture>
{
    [Theory]
    [InlineData(49.999, 0L)]
    [InlineData(50, 100000L)]
    [InlineData(85.2, 100000L)]
    [InlineData(99.999, 100000L)]
    [InlineData(100, 150000L)]
    [InlineData(149.999, 150000L)]
    [InlineData(150, 200000L)]
    [InlineData(200, 200000L)]
    [InlineData(200.001, null)]
    public void Rate_uses_unrounded_distance(double km, long? expected)
    {
        var tariff = new DeliveryTariff { Enabled = true, From50Km = 100000, From100Km = 150000, From150Km = 200000 };
        Assert.Equal(expected, tariff.FeeFor((decimal)km));
    }

    [Fact]
    public async Task Automatic_fee_matches_preview_and_is_saved_for_each_tranche_without_changing_the_deposit()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f, 9.526221m, 105.0500m);
        using var client = customer.Client(f);
        var area = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/delivery-area?siteId={customer.SiteId}"));
        Assert.False(area.GetProperty("requiresDeliveryQuote").GetBoolean());
        Assert.True(area.GetProperty("outsideRadius").GetBoolean());
        Assert.Equal(85.2m, area.GetProperty("distanceKm").GetDecimal());
        Assert.Equal(100000L, area.GetProperty("feePerTranche").GetInt64());
        Assert.Equal(4, area.GetProperty("feeBands").GetArrayLength());

        object Draft(long? total, bool risk) => new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, expectedDeliveryFeeTotal = total,
            acceptFreshnessRisk = risk, acceptDeliveryTerms = true,
            lines = new[] { new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = 20 } },
            tranches = new[] { 1, 2 }.Select(seq => new { seq, dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(75 + seq)),
                lines = new[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 } } }),
        };
        foreach (var total in new long?[] { null, 0, 100000 })
            Assert.Equal("preorder.delivery_fee_changed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", Draft(total, true))));
        Assert.Equal("preorder.freshness_risk_not_accepted", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", Draft(200000, false))));
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Draft(200000, true)));
        Assert.Equal(200000L, order.GetProperty("deliveryFeeTotal").GetInt64());
        Assert.Equal(810000L, order.GetProperty("depositAmount").GetInt64());
        Assert.All(order.GetProperty("tranches").EnumerateArray(), t => Assert.Equal(100000L, t.GetProperty("deliveryFee").GetInt64()));
        await using var db = f.OpenDb();
        Assert.False(await db.PreorderDeliveryQuotes.AnyAsync(q => q.BatchId == batch.BatchId));
        Assert.Equal(1, await db.SalesOrders.CountAsync(o => o.BatchId == batch.BatchId));
    }
}
