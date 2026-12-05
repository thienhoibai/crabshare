using System.Net;
using System.Net.Http.Json;
using CrabShare.Api.Features.Sales;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

[Trait("Category", "Database")]
public sealed class PreorderAddressTests(DeliveryQuoteEmailFixture f) : IClassFixture<DeliveryQuoteEmailFixture>
{
    [Fact]
    public async Task Checkout_requires_a_contact_and_snapshots_the_optional_backup()
    {
        var batch = await Br15Scenario.TBatchAsync(f, holding: false);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        object Draft(string phone, string? backup) => new {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, recipientName = "Nhà hàng demo",
            recipientPhone = phone, backupRecipientPhone = backup,
            lines = new[] { new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = 10 } }
        };
        foreach (var bad in new[] { Draft("", null), Draft("0000000000", null), Draft("0901234567", "abc") })
            Assert.Equal("preorder.recipient_phone", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders",bad)));
        var ok = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders",Draft("0901 234 567", "0901234568")));
        Assert.Equal("0901234567",ok.GetProperty("recipientPhone").GetString());
        Assert.Equal("0901234568",ok.GetProperty("backupRecipientPhone").GetString());
    }

    [Fact]
    public async Task Two_delivery_addresses_create_independent_orders_deposits_and_tranches_with_address_snapshots()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        var buyer = await Br15Scenario.CustomerAsync(f);
        using var client = buyer.Client(f);
        var siteB = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Chi nhánh B", contactPhone = "0909000222", addressLine = "Chi nhánh B, Xã Hòa Bình", province = "Tỉnh Cà Mau", deliveryPinConfirmed = true, latitude = 9.282m, longitude = 105.625m,
        }));
        object Draft(long siteId, long? quoteId = null) => new
        {
            batchCode = batch.Code, deliverySiteId = siteId, deliveryQuoteId = quoteId,
            acceptDeliveryTerms = quoteId.HasValue, acceptFreshnessRisk = quoteId.HasValue,
            lines = new[] { new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = 20 } },
            tranches = new[] {
                new { seq = 1, dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76)), lines = new[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 } } },
                new { seq = 2, dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(83)), lines = new[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 } } },
            },
        };
        var first = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Draft(buyer.SiteId)));
        var farSiteId = siteB.GetProperty("siteId").GetInt64();
        var quote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders/delivery-quotes", Draft(farSiteId)));
        var quoteId = quote.GetProperty("quoteId").GetInt64();
        using var farmer = batch.Farmer.Client(f);
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/operators/me/preorder-delivery-quotes/{quoteId}/decision", new
        {
            accept = true, terms = "Giao trong ngày", fees = new[] { new { seq = 1, deliveryFee = 60_000 }, new { seq = 2, deliveryFee = 40_000 } },
        }));
        var second = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Draft(farSiteId, quoteId)));
        Assert.False(first.GetProperty("outsideRadius").GetBoolean());
        Assert.Equal(100_000L, second.GetProperty("deliveryFeeTotal").GetInt64());
        Assert.Equal("Chi nhánh B, Xã Hòa Bình, Tỉnh Cà Mau", second.GetProperty("deliveryAddress").GetString());
        Assert.NotEqual(first.GetProperty("orderNo").GetString(), second.GetProperty("orderNo").GetString());
        Assert.NotEqual(first.GetProperty("deposit").GetProperty("referenceCode").GetString(), second.GetProperty("deposit").GetProperty("referenceCode").GetString());
        Assert.Equal(810_000L, first.GetProperty("depositAmount").GetInt64());
        Assert.Equal(810_000L, second.GetProperty("depositAmount").GetInt64());
        await using var db = f.OpenDb();
        var orders = await db.SalesOrders.Where(o => o.BatchId == batch.BatchId).ToListAsync();
        Assert.Equal(2, orders.Count);
        Assert.Equal(2, orders.Select(o => o.DeliverySiteId).Distinct().Count());
        Assert.All(orders, o => Assert.Equal(PreorderStatus.PendingDeposit, o.Status));
        foreach (var order in orders)
            Assert.Equal(2, await db.DeliveryTranches.CountAsync(t => t.OrderId == order.OrderId));
        await db.PartySites.Where(s => s.PartyRecordId == buyer.SiteId).ExecuteUpdateAsync(x => x.SetProperty(s => s.AddressLine, "Địa chỉ đã đổi sau đặt"));
        var snapshot = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderNo == first.GetProperty("orderNo").GetString());
        Assert.Equal("Điểm nhận thử, Cà Mau", snapshot.ShippingAddress);
    }

    [Fact]
    public async Task Legacy_estimates_require_a_pin_and_changing_the_site_invalidates_its_confirmation()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var buyer = await Br15Scenario.CustomerAsync(f);
        using var client = buyer.Client(f);
        object Site(string line, bool? confirmed) => new { siteType = "DeliveryAddress", name = "Kho", addressLine = line,
            province = "Tỉnh Cà Mau", latitude = 9.282m, longitude = 105.625m, deliveryPinConfirmed = confirmed };
        var site = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/me/sites", Site("12 Trần Phú", null)));
        var id = site.GetProperty("siteId").GetInt64();
        var areaUrl = $"/api/batches/{batch.Code}/delivery-area?siteId={id}";
        Assert.False((await Br15Fixture.Body(await client.GetAsync(areaUrl))).GetProperty("hasCoordinates").GetBoolean());
        var request = new { batchCode = batch.Code, deliverySiteId = id,
            lines = new[] { new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = 20 } } };
        foreach (var path in new[] { "/api/preorders", "/api/preorders/delivery-quotes" })
            Assert.Equal("preorder.missing_coordinates", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, path, request)));
        var url = $"/api/me/sites/{id}";
        async Task<bool> Update(string line, bool? confirmed)
        {
            var updated = await Br15Fixture.Body(await client.PutAsJsonAsync(url, Site(line, confirmed)));
            return updated.GetProperty("deliveryPinConfirmed").GetBoolean();
        }
        Assert.True(await Update("12 Trần Phú", true));
        Assert.True((await Br15Fixture.Body(await client.GetAsync(areaUrl))).GetProperty("hasCoordinates").GetBoolean());
        Assert.True(await Update("12 Trần Phú", null));
        Assert.False(await Update("14 Trần Phú", null));
    }

    [Fact]
    public async Task A_tranche_cannot_silently_override_the_order_delivery_address()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var buyer = await Br15Scenario.CustomerAsync(f);
        using var client = buyer.Client(f);
        var response = await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = buyer.SiteId,
            lines = new[] { new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = 20 } },
            tranches = new[] {
                new { seq = 1, deliverySiteId = 999999, dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76)), lines = new[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 20 } } },
            },
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = f.OpenDb();
        Assert.False(await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId));
    }
}
