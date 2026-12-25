using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Cua không cắt được nên có người nhận vượt phần theo vốn. Tiền chia ước tính không đủ để trừ thì người đó trả thêm trước khi nhận.
/// Kèm cách nhận cua: tới trại lấy, giao tận nơi trong bán kính, hoặc nhờ người khác lấy thay.
/// </summary>
public sealed partial class EarlyLiquidationAndDirectSaleTests
{
    /// <summary>Lô lỗ hết vốn, hai người góp bằng nhau, còn đúng một con: ai nhận con đó cũng vượt nửa giá trị và không có tiền chia để trừ.</summary>
    private async Task<(Br15Scenario.BatchHandle Batch, string Crab, HttpClient Investor, long InvestorId, HttpClient Farmer, string OrderNo, long Value)> SplitOneCrabBetweenTwoAsync()
    {
        var (batch, codes, _, farmer, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 1, startedDaysAgo: 13, equalCapital: true);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(2, await db.CapitalShares.CountAsync(c => c.BatchId == batch.BatchId));
            var now = DateTimeOffset.UtcNow;
            db.CollectiveDecisions.Add(new CollectiveDecision
            {
                DecisionNo = $"QD{Guid.NewGuid():N}"[..12], BatchId = batch.BatchId, DecisionKind = "SurplusSale", Proposal = "Cua còn lại", ProposedBy = batch.Farmer.UserId,
                OpenedAt = now.AddDays(-2), ClosesAt = now.AddMinutes(-1), DecidedAt = now, Status = "Rejected", EligibleCapital = 2, YesCapital = 0, NoCapital = 2,
            });
            await db.SaveChangesAsync();
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, now.AddDays(-14).AddMinutes(-1)));
        }
        Assert.Equal(1, await SplitDueAsync());
        var order = Assert.Single((await farmer.GetFromJsonAsync<JsonElement>($"/api/batches/{batch.Code}/distributions")).EnumerateArray().ToList());
        var owner = order.GetProperty("investorId").GetInt64();
        return (batch, codes[0], f.Client(owner, Roles.Investor), owner, farmer, order.GetProperty("orderNo").GetString()!, order.GetProperty("value").GetInt64());
    }

    private static async Task<JsonElement> MyDistributionAsync(HttpClient investor, string orderNo)
        => (await investor.GetFromJsonAsync<JsonElement>("/api/me/distributions")).EnumerateArray().Single(o => o.GetProperty("orderNo").GetString() == orderNo);

    private async Task<List<string>> DistributionNoticesAsync(long userId)
    {
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<WorkflowNotices>().SweepAsync(TimeSpan.FromHours(1), default);
        await using var db = f.OpenDb();
        return await db.UserNotifications.Where(n => n.UserId == userId).Select(n => n.Title!).ToListAsync();
    }

    [Fact]
    public async Task Receiver_over_their_share_without_enough_payout_pays_the_difference_before_hand_over()
    {
        var (batch, _, investor, investorId, farmer, no, value) = await SplitOneCrabBetweenTwoAsync();
        var topUp = (await MyDistributionAsync(investor, no)).GetProperty("topUp");
        var due = value - value / 2; // nửa còn lại thuộc về người góp kia
        Assert.InRange(topUp.GetProperty("amount").GetInt64(), due - 1, due);
        Assert.Equal("Pending", topUp.GetProperty("status").GetString());
        Assert.Contains(await DistributionNoticesAsync(investorId), t => t.StartsWith("Trả thêm ") && t.EndsWith(" trước khi nhận cua"));

        // Tiền chưa về: trại chưa giao được, cũng chưa được báo "không ai nhận".
        await ProposeSoonAsync(farmer, no);
        Assert.Equal("distribution.topup_unpaid", await Br15Fixture.ErrorCode(await farmer.PostAsync($"/api/distributions/{no}/hand-over", DistributionPhoto())));
        await MoveHandoverToPastAsync(no);
        Assert.Equal("distribution.topup_unpaid", await Br15Fixture.ErrorCode(await farmer.PostAsync($"/api/distributions/{no}/missed", DistributionPhoto())));

        // Mã còn hạn thì dùng tiếp; hết hạn thì lấy mã mới cùng số tiền. Trại không lấy mã thay nhà đầu tư.
        var url = $"/api/distributions/{no}/top-up";
        Assert.Equal(HttpStatusCode.Forbidden, (await farmer.PostAsync(url, null)).StatusCode);
        var first = topUp.GetProperty("referenceCode").GetString()!;
        Assert.Equal(first, (await Br15Fixture.Body(await investor.PostAsync(url, null))).GetProperty("topUp").GetProperty("referenceCode").GetString());
        await using (var db = f.OpenDb())
            await db.PaymentRequests.Where(r => r.ReferenceCode == first).ExecuteUpdateAsync(u => u.SetProperty(r => r.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        var renewed = (await Br15Fixture.Body(await investor.PostAsync(url, null))).GetProperty("topUp");
        var second = renewed.GetProperty("referenceCode").GetString()!;
        Assert.NotEqual(first, second);
        Assert.Equal(topUp.GetProperty("amount").GetInt64(), renewed.GetProperty("amount").GetInt64());

        await Br15Scenario.PayAsync(f, second);
        Assert.Equal("Paid", (await MyDistributionAsync(investor, no)).GetProperty("topUp").GetProperty("status").GetString());
        Assert.Equal("distribution.no_topup", await Br15Fixture.ErrorCode(await investor.PostAsync(url, null)));
        Assert.Contains($"Nhà đầu tư đã trả thêm cho đơn {no}", await DistributionNoticesAsync(batch.Farmer.UserId));
        Assert.Equal("Delivered", (await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{no}/hand-over", DistributionPhoto()))).GetProperty("status").GetString());

        // Tiền trả thêm bù cho người nhận thiếu, không phải doanh thu của Lô.
        await using (var db = f.OpenDb())
        {
            var paid = await Distribution.TopUpsPaidAsync(db, batch.BatchId, default);
            Assert.Equal(topUp.GetProperty("amount").GetInt64(), Assert.Single(paid).Value);
            var (adjust, uncovered) = Distribution.Adjust(await Distribution.SharesAsync(db, batch.BatchId, default), new Dictionary<long, long>(), paid);
            Assert.Equal(0, uncovered);
            Assert.Equal(0, adjust[investorId]);
            Assert.Equal(paid[investorId], adjust.Single(a => a.Key != investorId).Value);
            Assert.False(await db.Invoices.AnyAsync(i => i.BatchId == batch.BatchId));
        }
    }

    [Fact]
    public async Task An_unpaid_top_up_past_the_deadline_moves_the_crab_to_the_investor_who_got_less()
    {
        var (batch, _, investor, investorId, farmer, no, value) = await SplitOneCrabBetweenTwoAsync();
        async Task<int> MoveAsync()
        {
            using var scope = f.Factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<DirectSaleService>().MoveUnpaidTopUpCrabsAsync(default);
        }
        await ProposeSoonAsync(farmer, no);
        Assert.Equal(0, await MoveAsync()); // còn hạn trả

        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == no);
            order.DeliveryBasisJson = JsonSerializer.Serialize(Distribution.Plan(order)! with { TopUpBy = DateTimeOffset.UtcNow.AddMinutes(-1) });
            await db.SaveChangesAsync();
            await db.PaymentRequests.Where(r => r.OrderId == order.OrderId).ExecuteUpdateAsync(u => u.SetProperty(r => r.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }
        Assert.Equal("distribution.topup_late", await Br15Fixture.ErrorCode(await investor.PostAsync($"/api/distributions/{no}/top-up", null)));
        Assert.Equal(1, await MoveAsync());
        Assert.Equal(0, await MoveAsync());

        await using var check = f.OpenDb();
        var orders = await check.SalesOrders.AsNoTracking().Where(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType).ToListAsync();
        Assert.Equal("Cancelled", orders.Single(o => o.OrderNo == no).Status);
        var other = orders.Single(o => o.OrderNo != no);
        Assert.NotEqual(investorId, other.CustomerId);
        Assert.Equal(("Confirmed", value), (other.Status, (long)other.TotalAmount));
        Assert.Equal(1, await check.InventoryAllocations.CountAsync(a => a.OrderId == other.OrderId && a.ReleasedAt == null));
        Assert.False(await check.PaymentRequests.AnyAsync(r => r.Purpose == PaymentPurposes.DistributionTopUp && r.Order!.BatchId == batch.BatchId && r.Status != "Cancelled"));
        Assert.Contains("Phần cua được chia đã thay đổi", await DistributionNoticesAsync(investorId));
        await ProposeSoonAsync(farmer, other.OrderNo);
        Assert.Equal("Delivered", (await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{other.OrderNo}/hand-over", DistributionPhoto()))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_top_up_is_cancelled_when_the_crabs_die_before_hand_over()
    {
        var (batch, crab, investor, _, farmer, no, _) = await SplitOneCrabBetweenTwoAsync();
        await ProposeSoonAsync(farmer, no);
        await using (var db = f.OpenDb())
            await db.CrabUnits.Where(c => c.CrabCode == crab).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Dead"));
        // Lấy mã mới khi cua đã chết: không còn gì phải trả nên mã cũ bị huỷ, không sinh mã mới.
        Assert.Equal(JsonValueKind.Null, TopUpOf(await Br15Fixture.Body(await investor.PostAsync($"/api/distributions/{no}/top-up", null))));
        Assert.Equal("Completed", (await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{no}/hand-over", NoPhoto()))).GetProperty("status").GetString());
        await using var check = f.OpenDb();
        Assert.Equal("Cancelled", (await check.PaymentRequests.SingleAsync(r => r.Purpose == PaymentPurposes.DistributionTopUp && r.Order!.OrderNo == no)).Status);
        Assert.Equal(0, await ReceivedValueAsync(batch.BatchId));

        static JsonValueKind TopUpOf(JsonElement e) => e.TryGetProperty("topUp", out var t) ? t.ValueKind : JsonValueKind.Null;
    }

    [Fact]
    public async Task Investor_chooses_how_to_receive_and_home_delivery_stays_inside_the_lots_radius()
    {
        var (_, _, investor, farmer, _, no) = await SplitToOneInvestorAsync(1);
        var url = $"/api/distributions/{no}/method";
        long party;
        await using (var db = f.OpenDb())
            party = await db.SalesOrders.Where(o => o.OrderNo == no).Join(db.AppUsers, o => o.CustomerId, u => u.UserId, (_, u) => u.PartyId!.Value).SingleAsync();
        async Task<long> SiteAsync(decimal lat, decimal lng, bool pinned)
        {
            await using var db = f.OpenDb();
            var now = DateTimeOffset.UtcNow;
            var site = new PartySite
            {
                PartyId = party, SiteCode = $"NH-{f.Next()}", SiteType = "DeliveryAddress", Name = "Nhà", AddressLine = "Số 1", Province = "Cà Mau", DeliveryPinConfirmed = pinned,
                Latitude = lat, Longitude = lng, ContactName = "Chị Hai", ContactPhone = "0909123456", Status = "Active", CreatedAt = now, UpdatedAt = now,
            };
            db.PartySites.Add(site);
            await db.SaveChangesAsync();
            return site.PartyRecordId;
        }
        var near = await SiteAsync(9.1769m, 105.1509m, true);
        var far = await SiteAsync(21.0285m, 105.8542m, true); // Hà Nội
        var unpinned = await SiteAsync(9.1769m, 105.1509m, false);

        Assert.Equal("distribution.site_too_far", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(investor, url, new { method = "Delivery", siteId = far })));
        Assert.Equal("distribution.site_unpinned", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(investor, url, new { method = "Delivery", siteId = unpinned })));
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(farmer, url, new { method = "Pickup" })).StatusCode);

        var home = await Br15Fixture.Body(await Br15Fixture.PostJson(investor, url, new { method = "Delivery", siteId = near }));
        Assert.Equal(("Delivery", near, "Chị Hai"), (home.GetProperty("plan").GetProperty("method").GetString(), home.GetProperty("siteId").GetInt64(), home.GetProperty("recipientName").GetString()));

        Assert.Equal("distribution.recipient_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(investor, url, new { method = "Authorized" })));
        var other = await Br15Fixture.Body(await Br15Fixture.PostJson(investor, url, new { method = "Authorized", recipientName = "Anh Ba", recipientPhone = "0911222333" }));
        Assert.Equal(("Anh Ba", "0911222333"), (other.GetProperty("recipientName").GetString(), other.GetProperty("recipientPhone").GetString()));
        Assert.True(!other.TryGetProperty("siteId", out var site) || site.ValueKind == JsonValueKind.Null);

        // Trại đã báo giờ và hết hạn đổi giờ thì cách nhận cũng chốt.
        await ProposeSoonAsync(farmer, no);
        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == no);
            order.DeliveryBasisJson = JsonSerializer.Serialize(Distribution.Plan(order)! with { RescheduleBy = DateTimeOffset.UtcNow.AddMinutes(-1) });
            await db.SaveChangesAsync();
        }
        Assert.Equal("distribution.method_closed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(investor, url, new { method = "Pickup" })));
    }

    [Fact]
    public async Task A_share_defaults_to_the_pinned_profile_address_inside_the_radius()
    {
        // Người góp kèm địa chỉ mặc định đã ghim ở Cà Mau; người góp còn lại không có địa chỉ nên hẹn tới trại lấy.
        var (batch, codes, withAddress, _, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2, equalCapital: true);
        await LiquidateAsync(batch, DateTimeOffset.UtcNow.AddDays(-8), DateTimeOffset.UtcNow.AddDays(-7).AddMinutes(-1));
        Assert.Equal(1, await SplitDueAsync());
        await using var check = f.OpenDb();
        var orders = await check.SalesOrders.Where(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType).ToListAsync();
        Assert.Equal(codes.Count, orders.Count);
        var home = orders.Single(o => o.CustomerId == withAddress);
        Assert.Equal((DistributionMethods.Delivery, "Anh Bếp Trưởng", "0909000111"), (Distribution.Plan(home)!.Method, home.RecipientName, home.RecipientPhone));
        Assert.NotNull(home.DeliverySiteId);
        var pickup = orders.Single(o => o.CustomerId != withAddress);
        Assert.Equal(DistributionMethods.Pickup, Distribution.Plan(pickup)!.Method);
        Assert.Null(pickup.DeliverySiteId);
    }
}
