using System.Net;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Batches;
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
            new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = lCount },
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
    public async Task Historical_receipt_does_not_allow_a_past_delivery_date()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        await using var db = f.OpenDb();
        await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(x =>
            x.SetProperty(b => b.ExpectedReceiptDate, today.AddDays(-90)));
        var past = new[] { new { seq = 1, dueDate = today.AddDays(-1), lines = new object[] {
            new { specCode = "FAT-L-SPECIAL", qtyCrabs = 20 }, new { specCode = "FAT-M-G1", qtyKg = 7m } } } };
        var rejected = await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, tranches: past));
        Assert.Equal("preorder.tranche_date", await Br15Fixture.ErrorCode(rejected));

        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId)));
        Assert.Equal(today.ToString("yyyy-MM-dd"), order.GetProperty("tranches")[0].GetProperty("dueDate").GetString());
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
        Assert.Equal(40, order.GetProperty("convertedCrabs").GetInt32());
        Assert.Equal(6_710_000, order.GetProperty("estimatedValue").GetInt64());
        Assert.Equal(1_342_000, order.GetProperty("depositAmount").GetInt64());
        Assert.Equal(1_342_000, order.GetProperty("deposit").GetProperty("amount").GetInt64());
        Assert.True(order.GetProperty("deliveryDistanceKm").GetDecimal() > 0);
        Assert.Single(order.GetProperty("tranches").EnumerateArray());

        var availability = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(100, availability.GetProperty("sellableCrabs").GetInt32());
        Assert.Equal(60, availability.GetProperty("remainingCrabs").GetInt32());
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
        Assert.Equal(100, availability.GetProperty("remainingCrabs").GetInt32());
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
        var batch = await BatchWith100CrabsAsync(zeroRatio: false); // tỷ lệ tối thiểu 30%
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId)));
        var orderNo = order.GetProperty("orderNo").GetString()!;
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        var deposited = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"));
        Assert.Equal("Deposited", deposited.GetProperty("status").GetString());

        var explore = await Br15Fixture.Body(await f.Factory.CreateClient().GetAsync($"/api/batches/{batch.Code}"));
        Assert.Equal(40, explore.GetProperty("depositedPreorderCrabs").GetInt32());
        Assert.Equal(40m, explore.GetProperty("preorderRatioPct").GetDecimal()); // 40 / 100 con

        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        var confirmed = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"));
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        await using var db = f.OpenDb();
        Assert.True(await db.BatchParticipants.AnyAsync(p => p.BatchId == batch.BatchId && p.PartyId == customer.PartyId && p.ParticipantRole == "Customer"));
        Assert.True(await db.PaymentApplications.AnyAsync(a => a.TargetType == "OrderDeposit"));
    }

    [Fact]
    public async Task Cancel_after_deposit_waits_for_close_then_forfeits_when_batch_opens()
    {
        var batch = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId)));
        var orderNo = order.GetProperty("orderNo").GetString()!;
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        var cancelled = await Br15Fixture.Body(await client.PostAsJsonAsync($"/api/preorders/{orderNo}/cancel", new { reason = "Đổi kế hoạch" }));
        Assert.Equal("CancelRequested", cancelled.GetProperty("status").GetString());
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        var after = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{orderNo}"));
        Assert.Equal("Forfeited", after.GetProperty("status").GetString());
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
            batchCode = batch.Code, deliverySiteId = customer.SiteId, lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 15 } },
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
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, lCount: 50, mKg: 3.5m)));
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == order.GetProperty("orderNo").GetString())
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.HoldExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<PreorderHoldExpiryService>().ExpireAsync(CancellationToken.None));
        var availability = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/availability"));
        Assert.Equal(100, availability.GetProperty("remainingCrabs").GetInt32());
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
            new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 }, new { specCode = "FAT-M-G1", qtyKg = 7m } } },
            new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 5 } } },
        }));
        Assert.Equal("preorder.tranche_total", await Br15Fixture.ErrorCode(bad));
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId, tranches: new object[]
        {
            new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 }, new { specCode = "FAT-M-G1", qtyKg = 3.5m } } },
            new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 }, new { specCode = "FAT-M-G1", qtyKg = 3.5m } } },
        })));
        Assert.Equal(2, order.GetProperty("tranches").GetArrayLength());
        var resplit = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/preorders/{order.GetProperty("orderNo").GetString()}/tranches", new
        {
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 20 }, new { specCode = "FAT-M-G1", qtyKg = 7m } } },
            },
        }, Br15Fixture.Json));
        Assert.Single(resplit.GetProperty("tranches").EnumerateArray());
    }

    [Fact]
    public async Task ByKg_split_across_tranches_counts_ceiled_crabs_per_tranche_and_rechecks_quota_on_resplit()
    {
        var due1 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76));
        var due2 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(83));

        // 1) Tạo mới sát hạn mức: 80 con FAT-L-SPECIAL + 7,0 kg FAT-M-G1 (350 g/con) chia 3,6 kg (11 con) + 3,4 kg (10 con) = 101 > 100.
        var batchFull = await BatchWith100CrabsAsync();
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var splitOverOnCreate = await Br15Fixture.PostJson(client, "/api/preorders", Order(batchFull.Code, customer.SiteId, lCount: 80, mKg: 7m, tranches: new object[]
        {
            new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.6m } } },
            new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.4m } } },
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
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.6m } } },
                new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 40 }, new { specCode = "FAT-M-G1", qtyKg = 3.4m } } },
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
        Assert.Equal(79, availSplit.GetProperty("remainingCrabs").GetInt32());

        var merged = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/preorders/{splitOrder.GetProperty("orderNo").GetString()}/tranches", new
        {
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-M-G1", qtyKg = 7m } } },
            },
        }, Br15Fixture.Json));
        Assert.Equal(20, merged.GetProperty("convertedCrabs").GetInt32());
        var availMerged = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batchRoom.Code}/availability"));
        Assert.Equal(80, availMerged.GetProperty("remainingCrabs").GetInt32());
    }

    [Fact]
    public async Task T_batch_deposit_confirms_order_immediately()
    {
        var batch = await Br15Scenario.TBatchAsync(f);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", Order(batch.Code, customer.SiteId)));
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        var after = await Br15Fixture.Body(await client.GetAsync($"/api/preorders/{order.GetProperty("orderNo").GetString()}"));
        Assert.Equal("Confirmed", after.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Concurrent_preorders_never_exceed_funded_crabs()
    {
        var batch = await BatchWith100CrabsAsync();
        var customers = new List<Br15Scenario.Customer>();
        for (var i = 0; i < 20; i++) customers.Add(await Br15Scenario.CustomerAsync(f));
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
        Assert.Equal(8, results.Count(r => r == HttpStatusCode.Created)); // 8 × 12 = 96 ≤ 100 < 9 × 12
        await using var db = f.OpenDb();
        var committed = await db.SalesOrderLines.Where(l => l.BatchId == batch.BatchId &&
            db.SalesOrders.Any(o => o.OrderId == l.OrderId && o.Status == "PendingDeposit")).SumAsync(l => l.ConvertedCrabs);
        Assert.True(committed <= 100);
    }

    [Theory]
    [InlineData(49.999, false)]
    [InlineData(50, true)]
    [InlineData(85.2, true)]
    [InlineData(200, true)]
    [InlineData(200.001, false)]
    public void Shipping_quote_uses_inclusive_distance_thresholds(double km, bool needsQuote)
        => Assert.Equal(needsQuote, DeliveryRange.RequiresQuote((decimal)km));

    [Theory]
    [InlineData("9.209480", 50, false, false)]
    [InlineData("9.209840", 50, true, false)]
    [InlineData("9.526221", 85.2, true, false)]
    [InlineData("10.55862", 200, true, false)]
    [InlineData("10.55866", 200, false, true)]
    public async Task Preorder_and_quote_use_unrounded_distance_even_for_legacy_batches(string latitude, double displayedKm, bool needsQuote, bool blocked)
    {
        var batch = await BatchWith100CrabsAsync();
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.DeliveryRadiusKm, 400m));
        var customer = await Br15Scenario.CustomerAsync(f, decimal.Parse(latitude, System.Globalization.CultureInfo.InvariantCulture), 105.0500m);
        using var buyer = customer.Client(f);
        var area = await Br15Fixture.Body(await buyer.GetAsync($"/api/batches/{batch.Code}/delivery-area?siteId={customer.SiteId}"));
        Assert.Equal(200m, area.GetProperty("deliveryRadiusKm").GetDecimal());
        Assert.Equal((decimal)displayedKm, area.GetProperty("distanceKm").GetDecimal());
        Assert.Equal(needsQuote, area.GetProperty("requiresDeliveryQuote").GetBoolean());
        Assert.Equal(blocked, area.GetProperty("exceedsDeliveryLimit").GetBoolean());

        var origin = await Br15Fixture.Body(await buyer.GetAsync($"/api/batches/{batch.Code}/delivery-area"));
        Assert.False(origin.GetProperty("hasCoordinates").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(origin.GetProperty("dispatchAddress").GetString()));
        Assert.Equal(origin.GetProperty("dispatchAddress").GetString(), area.GetProperty("dispatchAddress").GetString());
        Assert.Equal(8.7600m, origin.GetProperty("dispatchLatitude").GetDecimal());
        Assert.Equal(105.0500m, origin.GetProperty("dispatchLongitude").GetDecimal());
        var request = Order(batch.Code, customer.SiteId);
        var quote = await Br15Fixture.PostJson(buyer, "/api/preorders/delivery-quotes", request);
        if (needsQuote)
            Assert.True(quote.IsSuccessStatusCode);
        else
            Assert.Equal(blocked ? "preorder.delivery_limit" : "preorder.quote_not_needed", await Br15Fixture.ErrorCode(quote));
        var order = await Br15Fixture.PostJson(buyer, "/api/preorders", request);
        if (blocked || needsQuote)
            Assert.Equal(blocked ? "preorder.delivery_limit" : "preorder.out_of_radius", await Br15Fixture.ErrorCode(order));
        else
            Assert.Equal(HttpStatusCode.Created, order.StatusCode);
    }

    [Fact]
    public async Task Moving_farm_after_manual_offer_rechecks_route_before_creating_a_deposit()
    {
        var batch = await Br15Scenario.TBatchAsync(f,holding:false);
        var customer = await Br15Scenario.CustomerAsync(f,9.526221m,105.0500m);
        using var buyer=customer.Client(f);
        using var farm=batch.Farmer.Client(f);
        var lines = new[]{new { specCode="FAT-L-SPECIAL",mode="ByCount",qtyCrabs=10 }};
        var draft=new { batchCode=batch.Code,deliverySiteId=customer.SiteId,lines };
        var quote=await Br15Fixture.Body(await Br15Fixture.PostJson(buyer,"/api/preorders/delivery-quotes",draft));
        var id=quote.GetProperty("quoteId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(farm,$"/api/operators/me/preorder-delivery-quotes/{id}/decision",
            new { accept=true,terms="Giao theo lịch đã hẹn",fees=new[]{new {seq=1,deliveryFee=100000}} }));
        object Purchase(long fee)=>new { draft.batchCode,draft.deliverySiteId,lines,deliveryQuoteId=id,expectedDeliveryFeeTotal=fee,acceptDeliveryTerms=true,acceptFreshnessRisk=true };
        await using var db=f.OpenDb();
        var site=await db.Batches.Where(b=>b.BatchId==batch.BatchId).Select(b=>b.DispatchSiteId).SingleAsync();
        async Task Move(decimal lat) => await db.PartySites.Where(s=>s.PartyRecordId==site).ExecuteUpdateAsync(u=>u.SetProperty(s=>s.Latitude,lat));
        await Move(8.45m);
        Assert.Equal("preorder.quote_origin_changed",await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer,"/api/preorders",Purchase(100000))));
        await Move(7.50m);
        Assert.Equal("preorder.delivery_limit",await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer,"/api/preorders",Purchase(100000))));
        await Move(9.10m);
        Assert.Equal("preorder.delivery_fee_changed",await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer,"/api/preorders",Purchase(100000))));
        var order=await Br15Fixture.Body(await Br15Fixture.PostJson(buyer,"/api/preorders",Purchase(0)));
        Assert.False(order.GetProperty("outsideRadius").GetBoolean());
        Assert.True(order.GetProperty("deliveryBasis").GetProperty("distanceKm").GetDecimal()<50);
    }

    [Fact]
    public async Task Outside_radius_requires_operator_quote_and_terms_and_locks_tranche_resplit()
    {
        var batch = await BatchWith100CrabsAsync();
        await using (var dbSetup = f.OpenDb())
            await dbSetup.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.DeliveryRadiusKm, 30m));
        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        using var farmer = batch.Farmer.Client(f);

        // Tạo địa chỉ trong vùng báo phí 50–200 km của một lô có cấu hình cũ.
        var farSite = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/me/sites", new
        {
            siteType = "DeliveryAddress",
            name = "Vựa Hòa Bình", contactPhone = "0909000222",
            addressLine = "Chợ Hòa Bình", province = "Cà Mau", deliveryPinConfirmed = true,
            latitude = 9.282m,
            longitude = 105.625m,
        }));
        var farSiteId = farSite.GetProperty("siteId").GetInt64();

        var area = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/delivery-area?siteId={farSiteId}"));
        Assert.True(area.GetProperty("outsideRadius").GetBoolean());

        var baseLines = new[] { new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = 20 } };
        var due1 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76));
        var due2 = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(83));
        var tranches = new object[]
        {
            new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 } } },
            new { seq = 2, dueDate = due2, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 10 } } },
        };

        // 1) Đặt thẳng ngoài bán kính -> 422
        var directBad = await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = farSiteId, lines = baseLines, tranches,
        });
        Assert.Equal("preorder.out_of_radius", await Br15Fixture.ErrorCode(directBad));

        // 2) Xin báo phí giao xa -> người nuôi báo điều kiện & phụ phí từng đợt
        var quote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders/delivery-quotes", new
        {
            batchCode = batch.Code, deliverySiteId = farSiteId, lines = baseLines, tranches,
        }));
        Assert.Equal("Chợ Hòa Bình, Cà Mau", quote.GetProperty("deliveryAddress").GetString());
        var quoteId = quote.GetProperty("quoteId").GetInt64();
        Assert.Equal("Requested", quote.GetProperty("status").GetString());

        var decisionUrl = $"/api/operators/me/preorder-delivery-quotes/{quoteId}/decision";
        var noFee = await Br15Fixture.PostJson(farmer, decisionUrl, new
        {
            accept = true, terms = "Giao trong ngày",
            fees = new[] { new { seq = 1, deliveryFee = 0L }, new { seq = 2, deliveryFee = 0L } },
        });
        Assert.Equal("preorder.quote_fees", await Br15Fixture.ErrorCode(noFee));
        var decision = new
        {
            accept = true,
            terms = "Giao xe tải lạnh, nhận tại chợ Hòa Bình",
            fees = new[] { new { seq = 1, deliveryFee = 150_000L }, new { seq = 2, deliveryFee = 100_000L } },
        };
        await using (var db = f.OpenDb())
        {
            var saved = db.PreorderDeliveryQuotes.Where(q => q.SalesRecordId == quoteId);
            await saved.ExecuteUpdateAsync(u => u.SetProperty(q => q.DistanceKm, 220m));
            Assert.Equal("preorder.delivery_limit", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, decisionUrl, decision)));
            await saved.ExecuteUpdateAsync(u => u.SetProperty(q => q.DistanceKm, area.GetProperty("distanceKm").GetDecimal()));
        }
        var offered = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, decisionUrl, decision));
        Assert.Equal("Offered", offered.GetProperty("status").GetString());
        Assert.Equal(250_000L, offered.GetProperty("totalDeliveryFee").GetInt64());

        // Đổi riêng tỉnh/thành cũng làm báo phí cũ hết khớp, dù cổng nhận có cùng tọa độ.
        await using (var db = f.OpenDb())
        {
            var site = db.PartySites.Where(s => s.PartyRecordId == farSiteId);
            await site.ExecuteUpdateAsync(x => x.SetProperty(s => s.Province, "Vĩnh Long"));
            var changed = await Br15Fixture.PostJson(client, "/api/preorders", new
            {
                batchCode = batch.Code, deliverySiteId = farSiteId, lines = baseLines, tranches,
                deliveryQuoteId = quoteId, acceptDeliveryTerms = true, acceptFreshnessRisk = true,
            });
            Assert.Equal("preorder.quote_changed", await Br15Fixture.ErrorCode(changed));
            await site.ExecuteUpdateAsync(x => x.SetProperty(s => s.Province, "Cà Mau"));
        }
        // 3) Chưa đồng ý điều kiện và phụ phí -> 422
        var missingTerms = await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = farSiteId, lines = baseLines, tranches,
            deliveryQuoteId = quoteId, acceptDeliveryTerms = false,
        });
        Assert.Equal("preorder.terms_not_accepted", await Br15Fixture.ErrorCode(missingTerms));
        var missingRisk = await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = farSiteId, lines = baseLines, tranches,
            deliveryQuoteId = quoteId, acceptDeliveryTerms = true,
        });
        Assert.Equal("preorder.freshness_risk_not_accepted", await Br15Fixture.ErrorCode(missingRisk));


        // 4) Đồng ý báo phí -> tạo đơn thành công, cọc chỉ tính trên tiền cua, khóa chia lại đợt
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = farSiteId, lines = baseLines, tranches,
            deliveryQuoteId = quoteId, acceptDeliveryTerms = true, acceptFreshnessRisk = true,
        }));
        Assert.True(created.GetProperty("outsideRadius").GetBoolean());
        Assert.Equal(250_000L, created.GetProperty("deliveryFeeTotal").GetInt64());
        // Tiền cua ước tính: 20 * 0.45 kg * 450,000 = 4,050,000; cọc 20% = 810,000 (không tính trên 250,000 phụ phí)
        Assert.Equal("Chợ Hòa Bình, Cà Mau", created.GetProperty("deliveryAddress").GetString());
        Assert.Equal(4_050_000L, created.GetProperty("estimatedValue").GetInt64());
        Assert.Equal(810_000L, created.GetProperty("depositAmount").GetInt64());

        var orderNo = created.GetProperty("orderNo").GetString()!;
        var resplit = await client.PutAsJsonAsync($"/api/preorders/{orderNo}/tranches", new
        {
            tranches = new object[]
            {
                new { seq = 1, dueDate = due1, lines = new object[] { new { specCode = "FAT-L-SPECIAL", qtyCrabs = 20 } } },
            },
        }, Br15Fixture.Json);
        Assert.Equal("preorder.tranche_locked_outside_radius", await Br15Fixture.ErrorCode(resplit));
    }
}
