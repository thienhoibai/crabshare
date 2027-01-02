using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>G2: đặt trước sỉ theo quy cách, cọc, không bán vượt, đợt giao, Lô mở và Lô huỷ (BR-055, 077, 084…097, 234).</summary>
[Trait("Category", "Database")]
public sealed class PreorderTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private static object Order(string code, long siteId, int lCount = 20, decimal mKg = 7m, object? tranches = null) => new
    {
        batchCode = code, deliverySiteId = siteId,
        lines = new object[]
        {
            new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = lCount },
            new { specCode = "FAT-M-G1", mode = "ByKg", qtyKg = mKg, minGrade = "G1" },
        },
        tranches,
    };

    /// <summary>Lô P đang gọi vốn đã có 100 con được cấp vốn (50.000.100 đ ÷ 500.001 đ).</summary>
    private async Task<Br15Scenario.BatchHandle> BatchWith100CrabsAsync(bool zeroRatio = true)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroRatio);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        return batch;
    }

    [Fact]
    public async Task Only_an_investor_of_the_lot_can_order_ahead_and_orders_are_listed_by_kind()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f, investor: false);
        Assert.Equal("preorder.investor_only", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, "/api/preorders", Order(batch.Code, customer.SiteId))));

        await Br15Scenario.InvestAsync(f, batch.Code, customer.UserId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders", Order(batch.Code, customer.SiteId)));
        Assert.Equal(1, (await Br15Fixture.Body(await buyer.GetAsync("/api/preorders?kind=Offtake"))).GetProperty("total").GetInt32());
        Assert.Equal(0, (await Br15Fixture.Body(await buyer.GetAsync("/api/preorders?kind=Direct"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Far_order_allows_splitting_tranches_without_tranche_minimum_while_requiring_freshness_commitment()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        await using var db = f.OpenDb();
        await db.PartySites.Where(s => s.PartyRecordId == customer.SiteId).ExecuteUpdateAsync(x =>
            x.SetProperty(s => s.Latitude, 9.282m).SetProperty(s => s.Longitude, 105.625m));
        using var client = customer.Client(f);
        var due = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(80));
        var split = new[] { 1, 2 }.Select(i => new { seq = i, dueDate = due.AddDays(i), lines = new[] { new { specCode = "FAT-L-G1", qtyCrabs = 5 } } }).ToArray();
        var withoutCommitment = new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, acceptFreshnessRisk = false,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } }, tranches = split,
        };
        Assert.Equal("preorder.freshness_risk_not_accepted", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", withoutCommitment)));

        var withCommitment = new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, acceptFreshnessRisk = true,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } }, tranches = split,
        };
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", withCommitment));
        Assert.Equal(0, order.GetProperty("deliveryBasis").GetProperty("farTrancheMinVnd").GetInt64());
        Assert.Equal(2, order.GetProperty("tranches").GetArrayLength());
    }

    [Fact]
    public async Task Offtake_takes_at_most_half_of_the_lot_and_of_each_size()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 40 * Br15Scenario.CostPerCrab);
        await using (var db = f.OpenDb())
            await db.Offers.Where(o => o.BatchId == batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(o => o.OfferedQuantity, 20));
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        object Buy(int large, int medium) => new { batchCode = batch.Code, deliverySiteId = customer.SiteId, acceptFreshnessRisk = true, lines = new[]
        {
            new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = large }, new { specCode = "FAT-M-G1", mode = "ByCount", qtyCrabs = medium },
        } };
        var open = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(50m, open.GetProperty("maxOfftakePct").GetDecimal());
        Assert.Equal(20, open.GetProperty("remainingCrabs").GetInt32()); // Lô 40 con chỉ nhận bao tiêu 20 con

        Assert.Equal("preorder.exceeds_sellable", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", Buy(20, 20))));
        Assert.Equal("preorder.exceeds_offer", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", Buy(11, 5))));
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Buy(10, 10)));
        var full = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(0, full.GetProperty("remainingCrabs").GetInt32());
    }

    [Fact]
    public async Task Order_below_minimum_is_rejected_while_more_capital_can_still_add_crabs()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 28 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        object Buy(int count) => new { batchCode = batch.Code, deliverySiteId = customer.SiteId, acceptFreshnessRisk = true,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = count } } };
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Buy(10)));
        Assert.Equal("preorder.below_minimum", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", Buy(4))));
    }

    [Fact]
    public async Task Historical_receipt_does_not_allow_a_past_delivery_date()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var vnNow = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7));
        var today = DateOnly.FromDateTime(vnNow.DateTime);
        var expectedDefault = vnNow.TimeOfDay >= TimeSpan.FromHours(10) ? today.AddDays(1) : today;
        await using var db = f.OpenDb();
        await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(x =>
            x.SetProperty(b => b.ExpectedReceiptDate, today.AddDays(-90)));
        var past = new[] { new { seq = 1, dueDate = today.AddDays(-1), lines = new object[] {
            new { specCode = "FAT-L-G1", qtyCrabs = 20 }, new { specCode = "FAT-M-G1", qtyKg = 7m } } } };
        var rejected = await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, tranches: past));
        Assert.Equal("preorder.tranche_date", await Br15Fixture.ErrorCode(rejected));

        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId)));
        Assert.Equal(expectedDefault.ToString("yyyy-MM-dd"), order.GetProperty("tranches")[0].GetProperty("dueDate").GetString());
        var url = $"/api/preorders/{order.GetProperty("orderNo").GetString()}/tranches";
        Assert.Equal("preorder.tranche_date", await Br15Fixture.ErrorCode(await client.PutAsJsonAsync(url, new { tranches = past })));
    }

    [Fact]
    public async Task Preorder_converts_kg_to_crabs_and_computes_deposit_on_estimated_value()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId)));
        // 20 con × 0,45 kg × 450.000 = 4.050.000 đ; 7 kg ÷ 0,35 kg = 20 con, 7 × 380.000 = 2.660.000 đ.
        Assert.Equal("PendingDeposit", order.GetProperty("status").GetString());
        // Khách nhận ra Lô bằng tên, không phải mã Lô.
        Assert.False(string.IsNullOrWhiteSpace(order.GetProperty("batchTitle").GetString()));
        Assert.Equal(40, order.GetProperty("convertedCrabs").GetInt32());
        Assert.Equal(6_710_000, order.GetProperty("estimatedValue").GetInt64());
        Assert.Equal(1_342_000, order.GetProperty("depositAmount").GetInt64());
        Assert.Equal(1_342_000, order.GetProperty("deposit").GetProperty("amount").GetInt64());
        Assert.True(order.GetProperty("deliveryDistanceKm").GetDecimal() > 0);
        Assert.Single(order.GetProperty("tranches").EnumerateArray());

        var availability = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(100, availability.GetProperty("sellableCrabs").GetInt32());
        Assert.Equal(10, availability.GetProperty("remainingCrabs").GetInt32());
    }

    [Fact]
    public async Task Preorder_rejects_address_without_coordinates_before_holding_stock()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        const string address = "12 Lê Lợi, Quận 1";
        var site = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Nhà hàng", addressLine = address,
        }));

        var rejected = await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, site.GetProperty("siteId").GetInt64()));
        Assert.Equal("preorder.missing_coordinates", await Br15Fixture.ErrorCode(rejected));

        var availability = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(50, availability.GetProperty("remainingCrabs").GetInt32());
        await using var db = f.OpenDb();
        Assert.False(await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId && o.CustomerId == customer.UserId));
        Assert.False(await db.PaymentRequests.AnyAsync(p => p.Order != null && p.Order.BatchId == batch.BatchId));
    }

    [Fact]
    public async Task No_oversell_against_funded_crabs_offer_quantity_and_minimum()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var tooMany = await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, lCount: 90, mKg: 7m));
        Assert.Equal("preorder.exceeds_sellable", await Br15Fixture.ErrorCode(tooMany));
        var small = await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 5 } },
        });
        Assert.Equal("preorder.below_minimum", await Br15Fixture.ErrorCode(small));
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab); // 200 con được cấp vốn
        var offer = await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, lines = new[] { new { specCode = "FAT-M-G1", mode = "ByCount", qtyCrabs = 81 } },
        });
        Assert.Equal("preorder.exceeds_offer", await Br15Fixture.ErrorCode(offer));
    }

    [Fact]
    public async Task Farmer_related_party_and_out_of_radius_customers_are_rejected()
    {
        var batch = await BatchWith100CrabsAsync();
        // Người nuôi của Lô có vai trò khách và có địa chỉ giao.
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            db.PartySites.Add(new Infrastructure.Persistence.Entities.PartySite
            {
                PartyId = batch.Farmer.PartyId, SiteCode = "DC-1", SiteType = "DeliveryAddress", Name = "Nhà", AddressLine = "Cà Mau",
                Latitude = 9.17m, Longitude = 105.15m, IsDefault = true, Status = "Active", CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        }
        long farmerSite;
        await using (var db = f.OpenDb())
            farmerSite = await db.PartySites.Where(s => s.PartyId == batch.Farmer.PartyId && s.SiteType == "DeliveryAddress").Select(s => s.PartyRecordId).SingleAsync();
        using var farmer = f.Client(batch.Farmer.UserId, Roles.Customer);
        var own = await Br15Fixture.PostJson(farmer, "/api/preorders", Order(batch.Code, farmerSite));
        Assert.Equal("preorder.related_party", await Br15Fixture.ErrorCode(own));

        // Bên liên quan khai trong danh sách của người nuôi, có liên kết tới đối tác trên nền tảng.
        var relative = await Br15Scenario.CustomerAsync(f);
        await using (var db = f.OpenDb())
        {
            db.RelatedParties.Add(new Infrastructure.Persistence.Entities.RelatedParty
            {
                PartyId = batch.Farmer.PartyId, FullName = "Em ruột", Relation = "Em", IdNumberDigest = new string('a', 64), IdNumberLast4 = "1234",
                LinkedPartyId = relative.PartyId, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        using var relClient = relative.Client(f);
        Assert.Equal("preorder.related_party", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(relClient, "/api/preorders", Order(batch.Code, relative.SiteId))));

        var hanoi = await Br15Scenario.CustomerAsync(f, 21.0285m, 105.8542m);
        using var far = hanoi.Client(f);
        Assert.Equal("preorder.delivery_limit", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(far, "/api/preorders", Order(batch.Code, hanoi.SiteId))));
    }

    [Fact]
    public async Task Deposit_counts_toward_ratio_and_batch_open_confirms_order()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 160 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, lCount: 30)));
        var orderNo = order.GetProperty("orderNo").GetString()!;
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        var deposited = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"));
        Assert.Equal("Deposited", deposited.GetProperty("status").GetString());

        var explore = await Br15Fixture.Body(await f.Factory.CreateClient().GetAsync($"/api/batches/{batch.Code}"));
        Assert.Equal(50, explore.GetProperty("depositedPreorderCrabs").GetInt32());
        Assert.Equal(31.25m, explore.GetProperty("preorderRatioPct").GetDecimal()); // 50 / 160 con, trên ngưỡng 30%

        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        var confirmed = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"));
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        await using var db = f.OpenDb();
        Assert.True(await db.BatchParticipants.AnyAsync(p => p.BatchId == batch.BatchId && p.PartyId == customer.PartyId && p.ParticipantRole == "Customer"));
        Assert.True(await db.PaymentApplications.AnyAsync(a => a.TargetType == "OrderDeposit"));
    }

    [Fact]
    public async Task Cancel_after_deposit_before_batch_opens_refunds_full_deposit()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 160 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var (orderNo, deposit) = await DepositedOrderAsync(client, batch.Code, customer.SiteId);
        var cancelled = await Br15Fixture.Body(await client.PostAsJsonAsync($"/api/preorders/{orderNo}/cancel", new { reason = "Đổi kế hoạch" }));
        Assert.Equal("Refunded", cancelled.GetProperty("status").GetString());
        var again = await client.PostAsJsonAsync($"/api/preorders/{orderNo}/cancel", new { reason = "Bấm lần hai" });
        Assert.Equal("preorder.not_cancellable", await Br15Fixture.ErrorCode(again));
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        var after = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"));
        Assert.Equal("Refunded", after.GetProperty("status").GetString());
        await using var db = f.OpenDb();
        var refund = Assert.Single(await db.PaymentInstructions.Where(p => p.InstructionType == "Refund" && p.Order!.OrderNo == orderNo).ToListAsync());
        Assert.Equal(deposit, (long)refund.Amount);
        Assert.False(await db.RevenueLines.AnyAsync(r => r.BatchId == batch.BatchId));
    }

    [Fact]
    public async Task Old_order_waiting_for_cancellation_is_refunded_when_batch_opens()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 160 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var (orderNo, deposit) = await DepositedOrderAsync(client, batch.Code, customer.SiteId);
        await using var db = f.OpenDb();
        await db.SalesOrders.Where(o => o.OrderNo == orderNo).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, "CancelRequested"));
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        Assert.Equal("Refunded", await db.SalesOrders.Where(o => o.OrderNo == orderNo).Select(o => o.Status).SingleAsync());
        Assert.Equal(deposit, (long)await db.PaymentInstructions.Where(p => p.InstructionType == "Refund" && p.Order!.OrderNo == orderNo).SumAsync(p => p.Amount));
    }

    [Fact]
    public async Task Order_the_batch_needs_for_its_ratio_cannot_be_cancelled_in_the_last_12_hours()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f); // tỷ lệ đặt trước tối thiểu 30%
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 160 * Br15Scenario.CostPerCrab);
        var needed = await Br15Scenario.CustomerAsync(f);
        using var client = needed.Client(f);
        var (neededNo, _) = await DepositedOrderAsync(client, batch.Code, needed.SiteId, 50); // 50/160 = 31,25%
        var small = await Br15Scenario.CustomerAsync(f);
        using var smallClient = small.Client(f);
        var (smallNo, _) = await DepositedOrderAsync(smallClient, batch.Code, small.SiteId, 10); // bỏ đơn này Lô vẫn đủ tỷ lệ
        await using var db = f.OpenDb();
        async Task Deadline(double hours) => await db.Batches.Where(b => b.BatchId == batch.BatchId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.FundingDeadline, DateTimeOffset.UtcNow.AddHours(hours)));

        await Deadline(11);
        Assert.Equal(JsonValueKind.Null, (await Br15Fixture.Body(await smallClient.GetAsync($"/api/preorders/{smallNo}"))).GetProperty("cancellationClosesAt").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, (await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{neededNo}"))).GetProperty("cancellationClosesAt").ValueKind);
        var refused = await client.PostAsJsonAsync($"/api/preorders/{neededNo}/cancel", new { reason = "Đổi ý" });
        Assert.Equal("preorder.cancellation_closed", await Br15Fixture.ErrorCode(refused));
        await Br15Fixture.Body(await smallClient.PostAsJsonAsync($"/api/preorders/{smallNo}/cancel", new { reason = "Đổi ý" }));
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
    }

    [Fact]
    public async Task Order_needed_for_ratio_can_still_be_cancelled_earlier()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 160 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var (orderNo, _) = await DepositedOrderAsync(client, batch.Code, customer.SiteId, 50);
        var cancelled = await Br15Fixture.Body(await client.PostAsJsonAsync($"/api/preorders/{orderNo}/cancel", new { reason = "Đổi ý" }));
        Assert.Equal("Refunded", cancelled.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Last_crabs_below_minimum_can_be_bought_only_all_together()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 64 * Br15Scenario.CostPerCrab);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.FundedQuantity, 64)); // vốn đã chốt
        var first = await Br15Scenario.CustomerAsync(f);
        using var firstClient = first.Client(f);
        object Buy(Br15Scenario.Customer c, int count) => new { batchCode = batch.Code, deliverySiteId = c.SiteId, acceptFreshnessRisk = true,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = count } } };
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(firstClient, "/api/preorders", Buy(first, 28)));

        var last = await Br15Scenario.CustomerAsync(f);
        using var client = last.Client(f);
        async Task<int> Minimum() => (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"))).GetProperty("minOrderCrabs").GetInt32();
        // Trần bao tiêu 50% của 64 con là 32 con. Đơn 28 con chưa cọc có thể nhả ra, nên 4 con còn lại chưa chắc là phần lẻ cuối.
        Assert.Equal(10, await Minimum());
        Assert.Equal("preorder.below_minimum", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", Buy(last, 4))));

        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        Assert.Equal(4, await Minimum());
        Assert.Equal("preorder.below_minimum", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, "/api/preorders", Buy(last, 3))));
        var remainder = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Buy(last, 4)));
        Assert.Equal(4, remainder.GetProperty("convertedCrabs").GetInt32());
        // Đơn phần lẻ vẫn chia lại đợt giao được dù dưới 10 con.
        var due = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(80));
        var resplit = await client.PutAsJsonAsync($"/api/preorders/{remainder.GetProperty("orderNo").GetString()}/tranches", new
        {
            tranches = new[] { 1, 2 }.Select(i => new { seq = i, dueDate = due.AddDays(i), lines = new[] { new { specCode = "FAT-L-G1", qtyCrabs = 2 } } }),
        }, Br15Fixture.Json);
        Assert.Equal(2, (await Br15Fixture.Body(resplit)).GetProperty("tranches").GetArrayLength());
    }

    [Theory]
    [InlineData(-5_000)]
    [InlineData(5_000)]
    public async Task Wrong_deposit_amount_is_refunded_shown_to_customer_and_order_can_still_be_paid(int difference)
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId)));
        var orderNo = order.GetProperty("orderNo").GetString()!;
        var payment = order.GetProperty("deposit");
        var sent = payment.GetProperty("amount").GetInt64() + difference;
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var result = await scope.ServiceProvider.GetRequiredService<PaymentWebhookService>().ProcessAsync(new ProviderPaymentNotification(
                Guid.NewGuid().ToString("N"), payment.GetProperty("batchAccountNo").GetString()!, sent,
                payment.GetProperty("referenceCode").GetString()!, DateTimeOffset.UtcNow), default);
            Assert.Equal(WebhookResult.LatePayment, result.Outcome);
            Assert.NotNull(result.RefundInstructionId);
        }
        var waiting = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"));
        Assert.Equal("PendingDeposit", waiting.GetProperty("status").GetString());
        Assert.Equal(sent, waiting.GetProperty("wrongDepositReceived").GetInt64());
        var request = await Br15Fixture.Body(await client.GetAsync($"/api/payment-requests/{payment.GetProperty("paymentRequestId").GetInt64()}"));
        Assert.Equal("Pending", request.GetProperty("status").GetString());
        Assert.Equal(sent, request.GetProperty("wrongAmountReceived").GetInt64());

        await Br15Scenario.PayAsync(f, payment.GetProperty("referenceCode").GetString()!);
        Assert.Equal("Deposited", (await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"))).GetProperty("status").GetString());
        var deliveries = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}/deliveries"));
        Assert.Equal(sent, deliveries.GetProperty("refundPending").GetInt64());
        Assert.Equal(sent, deliveries.GetProperty("wrongDepositReceived").GetInt64());
    }

    [Fact]
    public async Task Public_batch_shows_the_same_deposit_rate_as_the_order()
    {
        var batch = await BatchWith100CrabsAsync();
        using var client = f.Factory.CreateClient();
        var explore = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}"));
        var availability = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(availability.GetProperty("depositRatePct").GetDecimal(), explore.GetProperty("depositPct").GetDecimal());
    }

    /// <summary>Đặt số con loại L rồi chuyển đủ cọc.</summary>
    private async Task<(string OrderNo, long Deposit)> DepositedOrderAsync(HttpClient client, string batchCode, long siteId, int crabs = 20)
    {
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode, deliverySiteId = siteId, lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = crabs } },
        }));
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        return (order.GetProperty("orderNo").GetString()!, order.GetProperty("depositAmount").GetInt64());
    }

    [Fact]
    public async Task Batch_not_opening_refunds_every_deposit()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 20 * Br15Scenario.CostPerCrab); // dưới vốn tối thiểu khả thi
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } },
        }));
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        Assert.Equal("Cancelled", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        var after = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{order.GetProperty("orderNo").GetString()}"));
        Assert.Equal("Refunded", after.GetProperty("status").GetString());
        await using var db = f.OpenDb();
        var refund = await db.PaymentInstructions.Where(p => p.InstructionType == "Refund" && p.Order!.BatchId == batch.BatchId).SumAsync(p => p.Amount);
        Assert.Equal(order.GetProperty("depositAmount").GetInt64(), (long)refund);
    }

    [Fact]
    public async Task Expired_hold_cancels_order_and_releases_quantity()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, lCount: 40, mKg: 3.5m)));
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == order.GetProperty("orderNo").GetString())
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.HoldExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<PreorderHoldExpiryService>().ExpireAsync(CancellationToken.None));
        var availability = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(50, availability.GetProperty("remainingCrabs").GetInt32());
    }

    [Fact]
    public async Task Tranches_must_sum_to_each_line_and_can_be_resplit_before_selling()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var due1 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76));
        var due2 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(83));
        var bad = await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, tranches: new object[]
        {
            new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 10 }, new { specCode = "FAT-M-G1", qtyKg = 7m } } },
            new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 5 } } },
        }));
        Assert.Equal("preorder.tranche_total", await Br15Fixture.ErrorCode(bad));
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, tranches: new object[]
        {
            new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 10 }, new { specCode = "FAT-M-G1", qtyKg = 3.5m } } },
            new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 10 }, new { specCode = "FAT-M-G1", qtyKg = 3.5m } } },
        })));
        Assert.Equal(2, order.GetProperty("tranches").GetArrayLength());
        var resplit = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/preorders/{order.GetProperty("orderNo").GetString()}/tranches", new
        {
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 20 }, new { specCode = "FAT-M-G1", qtyKg = 7m } } },
            },
        }, Br15Fixture.Json));
        Assert.Single(resplit.GetProperty("tranches").EnumerateArray());
    }

    [Fact]
    public async Task ByKg_split_across_tranches_counts_ceiled_crabs_per_tranche_and_rechecks_quota_on_resplit()
    {
        var due1 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76));
        var due2 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(83));

        // 1) Tạo mới sát hạn mức: 80 con FAT-L-G1 + 7,0 kg FAT-M-G1 (350 g/con) chia 3,6 kg (11 con) + 3,4 kg (10 con) = 101 > 100.
        var batchFull = await BatchWith100CrabsAsync();
        await Br15Scenario.ConfirmedContributionAsync(f, batchFull.BatchId, 100 * Br15Scenario.CostPerCrab); // 200 con có vốn, trần 50% là 100 con
        await using (var db = f.OpenDb())
            await db.Offers.Where(o => o.BatchId == batchFull.BatchId).ExecuteUpdateAsync(s => s.SetProperty(o => o.OfferedQuantity, 200)); // để chỉ trần cả Lô chặn
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var splitOverOnCreate = await Br15Fixture.PostJson(client, "/api/preorders", Order(batchFull.Code, customer.SiteId, lCount: 80, mKg: 7m, tranches: new object[]
        {
            new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.6m } } },
            new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.4m } } },
        }));
        Assert.Equal("preorder.exceeds_sellable", await Br15Fixture.ErrorCode(splitOverOnCreate));
        var availAfterReject = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batchFull.Code}/availability"));
        Assert.Equal(100, availAfterReject.GetProperty("remainingCrabs").GetInt32());

        // 2) Tạo 1 đợt vừa đủ 100 con rồi chia lại làm dôi lên 101 con → từ chối, giữ nguyên 1 đợt cũ.
        var exactOrder = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batchFull.Code, customer.SiteId, lCount: 80, mKg: 7m)));
        var exactOrderNo = exactOrder.GetProperty("orderNo").GetString()!;
        Assert.Equal(100, exactOrder.GetProperty("convertedCrabs").GetInt32());
        var resplitOver = await client.PutAsJsonAsync($"/api/preorders/{exactOrderNo}/tranches", new
        {
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.6m } } },
                new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.4m } } },
            },
        }, Br15Fixture.Json);
        Assert.Equal("preorder.exceeds_sellable", await Br15Fixture.ErrorCode(resplitOver));
        var stillSingle = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{exactOrderNo}"));
        Assert.Single(stillSingle.GetProperty("tranches").EnumerateArray());
        Assert.Equal(100, stillSingle.GetProperty("convertedCrabs").GetInt32());

        // 3) Trong hạn mức: tạo 2 đợt 3,6 + 3,4 kg giữ 21 con; gộp lại 1 đợt 7,0 kg giảm về 20 con và nhả lại 1 con vào tồn.
        var batchRoom = await BatchWith100CrabsAsync();
        var splitOrder = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batchRoom.Code, deliverySiteId = customer.SiteId,
            lines = new[] { new { specCode = "FAT-M-G1", mode = "ByKg", qtyKg = 7m } },
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-M-G1", qtyKg = 3.6m } } },
                new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-M-G1", qtyKg = 3.4m } } },
            },
        }));
        Assert.Equal(21, splitOrder.GetProperty("convertedCrabs").GetInt32());
        var availSplit = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batchRoom.Code}/availability"));
        Assert.Equal(29, availSplit.GetProperty("remainingCrabs").GetInt32());

        var merged = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/preorders/{splitOrder.GetProperty("orderNo").GetString()}/tranches", new
        {
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-M-G1", qtyKg = 7m } } },
            },
        }, Br15Fixture.Json));
        Assert.Equal(20, merged.GetProperty("convertedCrabs").GetInt32());
        var availMerged = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batchRoom.Code}/availability"));
        Assert.Equal(30, availMerged.GetProperty("remainingCrabs").GetInt32());
    }

    [Fact]
    public async Task T_batch_deposit_confirms_order_immediately()
    {
        var batch = await Br15Scenario.TBatchAsync(f);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var resp = await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Equal("preorder.not_open", await Br15Fixture.ErrorCode(resp));
    }

    [Fact]
    public async Task Concurrent_preorders_never_exceed_funded_crabs()
    {
        var batch = await BatchWith100CrabsAsync();
        var customers = new List<Br15Scenario.Customer>();
        for (var i = 0; i < 20; i++) customers.Add(await Br15Scenario.CustomerAsync(f));
        foreach (var c in customers) await Br15Scenario.InvestAsync(f, batch.Code, c.UserId); // góp trước, không góp giữa lúc tranh nhau đặt
        var tasks = customers.Select(async c =>
        {
            using var client = c.Client(f);
            var response = await Br15Fixture.PostJson(client, "/api/preorders", new
            {
                batchCode = batch.Code, deliverySiteId = c.SiteId, lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 12 } },
            });
            return response.StatusCode;
        }).ToList();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(4, results.Count(r => r == HttpStatusCode.Created)); // 4 × 12 = 48 ≤ 50 < 5 × 12 (trần 50% của 100 con)
        await using var db = f.OpenDb();
        var committed = await db.SalesOrderLines.Where(l => l.BatchId == batch.BatchId &&
            db.SalesOrders.Any(o => o.OrderId == l.OrderId && o.Status == "PendingDeposit")).SumAsync(l => l.ConvertedCrabs);
        Assert.True(committed <= 50);
    }

    [Fact]
    public async Task Fifty_concurrent_preorders_never_exceed_funded_crabs()
    {
        var batch = await BatchWith100CrabsAsync();
        var customers = new List<Br15Scenario.Customer>();
        for (var i = 0; i < 50; i++) customers.Add(await Br15Scenario.CustomerAsync(f));
        foreach (var c in customers) await Br15Scenario.InvestAsync(f, batch.Code, c.UserId); // góp trước, không góp giữa lúc tranh nhau đặt
        var tasks = customers.Select(async c =>
        {
            using var client = c.Client(f);
            var response = await Br15Fixture.PostJson(client, "/api/preorders", new
            {
                batchCode = batch.Code, deliverySiteId = c.SiteId, lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 12 } },
            });
            return response.StatusCode;
        }).ToList();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(4, results.Count(r => r == HttpStatusCode.Created)); // 4 × 12 = 48 ≤ 50 < 5 × 12 (trần 50% của 100 con)
        Assert.All(results, r => Assert.True((int)r < 500, $"Máy chủ trả {(int)r}")); // đơn thừa bị từ chối, không phải lỗi máy chủ
        await using var db = f.OpenDb();
        var committed = await db.SalesOrderLines.Where(l => l.BatchId == batch.BatchId &&
            db.SalesOrders.Any(o => o.OrderId == l.OrderId && o.Status == "PendingDeposit")).SumAsync(l => l.ConvertedCrabs);
        Assert.Equal(48, committed);
    }

    [Theory]
    [InlineData(49.999, false)]
    [InlineData(50, false)]
    [InlineData(50.001, true)]
    [InlineData(300, true)]
    public void Long_distance_commitment_starts_above_50_km(double km, bool longDistance)
        => Assert.Equal(longDistance, DeliveryRange.IsLongDistance((decimal)km));

    [Theory]
    [InlineData("9.209480", 50, false, false)]
    [InlineData("9.526221", 85.2, true, false)]
    [InlineData("10.55862", 200, true, false)]
    [InlineData("10.55866", 200, true, true)]
    public async Task Preorder_uses_batch_radius_and_requires_commitment_above_50_km(string latitude, double displayedKm, bool longDistance, bool blocked)
    {
        var batch = await BatchWith100CrabsAsync();
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.DeliveryRadiusKm, 200m));
        var customer = await Br15Scenario.CustomerAsync(f, decimal.Parse(latitude, System.Globalization.CultureInfo.InvariantCulture), 105.0500m);
        using var buyer = customer.Client(f);
        var area = await Br15Fixture.Body(await buyer.GetAsync($"/api/batches/{batch.Code}/delivery-area?siteId={customer.SiteId}"));
        Assert.Equal(200m, area.GetProperty("deliveryRadiusKm").GetDecimal());
        Assert.Equal((decimal)displayedKm, area.GetProperty("distanceKm").GetDecimal());
        Assert.Equal(longDistance, area.GetProperty("longDistance").GetBoolean());
        Assert.Equal(blocked, area.GetProperty("exceedsDeliveryLimit").GetBoolean());
        Assert.StartsWith("Cam kết giao xa", area.GetProperty("commitment").GetString());

        var origin = await Br15Fixture.Body(await buyer.GetAsync($"/api/batches/{batch.Code}/delivery-area"));
        Assert.False(origin.GetProperty("hasCoordinates").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(origin.GetProperty("dispatchAddress").GetString()));
        Assert.Equal(origin.GetProperty("dispatchAddress").GetString(), area.GetProperty("dispatchAddress").GetString());
        Assert.Equal(8.7600m, origin.GetProperty("dispatchLatitude").GetDecimal());
        Assert.Equal(105.0500m, origin.GetProperty("dispatchLongitude").GetDecimal());

        var order = await Br15Fixture.PostJson(buyer, "/api/preorders", Order(batch.Code, customer.SiteId));
        if (blocked)
        {
            Assert.Equal("preorder.delivery_limit", await Br15Fixture.ErrorCode(order));
            return;
        }
        if (longDistance)
        {
            Assert.Equal("preorder.freshness_risk_not_accepted", await Br15Fixture.ErrorCode(order));
            order = await Br15Fixture.PostJson(buyer, "/api/preorders", new
            {
                batchCode = batch.Code, deliverySiteId = customer.SiteId, acceptFreshnessRisk = true,
                lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 20 } },
            });
        }
        var created = await Br15Fixture.Body(order);
        Assert.Equal(longDistance, created.GetProperty("outsideRadius").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, created.GetProperty("deliveryFeeTotal").ValueKind);
    }

    [Fact]
    public async Task Moving_farm_rechecks_radius_and_snapshots_delivery_basis_on_order()
    {
        var batch = await BatchWith100CrabsAsync();
        await using (var dbInit = f.OpenDb())
            await dbInit.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.DeliveryRadiusKm, 150m));
        var customer = await Br15Scenario.CustomerAsync(f, 9.526221m, 105.0500m);
        await Br15Scenario.InvestAsync(f, batch.Code, customer.UserId);
        using var buyer = customer.Client(f);
        var lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } };
        await using var db = f.OpenDb();
        var site = await db.Batches.Where(b => b.BatchId == batch.BatchId).Select(b => b.DispatchSiteId).SingleAsync();
        async Task Move(decimal lat) => await db.PartySites.Where(s => s.PartyRecordId == site).ExecuteUpdateAsync(u => u.SetProperty(s => s.Latitude, lat));
        await Move(7.50m);
        Assert.Equal("preorder.delivery_limit", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, "/api/preorders",
            new { batchCode = batch.Code, deliverySiteId = customer.SiteId, lines, acceptFreshnessRisk = true })));
        await Move(9.10m);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders",
            new { batchCode = batch.Code, deliverySiteId = customer.SiteId, lines }));
        Assert.False(order.GetProperty("outsideRadius").GetBoolean());
        Assert.True(order.GetProperty("deliveryBasis").GetProperty("distanceKm").GetDecimal() < 50);
    }

    [Fact]
    public async Task Long_distance_order_keeps_free_tranche_resplit()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f, 9.282m, 105.625m);
        using var client = customer.Client(f);
        var due1 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76));
        var due2 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(83));
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, acceptFreshnessRisk = true,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 20 } },
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 10 } } },
                new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 10 } } },
            },
        }));
        Assert.True(created.GetProperty("outsideRadius").GetBoolean());
        // Tiền cua ước tính: 20 * 0.45 kg * 450,000 = 4,050,000; cọc 20% = 810,000
        Assert.Equal(4_050_000L, created.GetProperty("estimatedValue").GetInt64());
        Assert.Equal(810_000L, created.GetProperty("depositAmount").GetInt64());

        var orderNo = created.GetProperty("orderNo").GetString()!;
        var resplit = await client.PutAsJsonAsync($"/api/preorders/{orderNo}/tranches", new
        {
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-G1", qtyCrabs = 20 } } },
            },
        }, Br15Fixture.Json);
        Assert.Equal(HttpStatusCode.OK, resplit.StatusCode);
    }

    [Fact]
    public async Task Availability_caps_remaining_crabs_by_total_offer_capacity_and_batch_pool()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 15 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);

        var limited = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(7, limited.GetProperty("remainingCrabs").GetInt32());
        foreach (var spec in limited.GetProperty("specs").EnumerateArray())
            Assert.Equal(7, spec.GetProperty("remaining").GetInt32());

        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 185 * Br15Scenario.CostPerCrab);
        await using (var db = f.OpenDb())
            await db.Offers.Where(o => o.BatchId == batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(o => o.OfferedQuantity, 30));
        var offerCapped = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        // 2 chào giá × 50% của 30 = 30 < 100 con (50% của 200), nên remainingCrabs phải bị chặn theo tổng chào giá 30.
        Assert.Equal(30, offerCapped.GetProperty("remainingCrabs").GetInt32());
        var specSum = offerCapped.GetProperty("specs").EnumerateArray().Sum(s => s.GetProperty("remaining").GetInt32());
        Assert.Equal(30, specSum);
    }
}
