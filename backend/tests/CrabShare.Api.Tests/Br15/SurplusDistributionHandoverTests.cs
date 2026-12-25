using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Settlement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Giao cua được chia (luật chốt 25/12/2026): trại chụp ảnh lúc giao, nhà đầu tư bấm Đã nhận, quá 24 giờ không bấm thì tính là đã nhận;
/// báo chưa nhận trong hạn thì không tự chuyển. Không ai nhận: hẹn lại một lần, lần hai thì mất phần cua, vẫn tính là đã nhận khi bù tiền.
/// </summary>
public sealed partial class EarlyLiquidationAndDirectSaleTests
{
    /// <summary>Form không kèm ảnh (trình duyệt vẫn gửi ít nhất một trường).</summary>
    private static MultipartFormDataContent NoPhoto() => new() { { new StringContent(""), "Note" } };

    private static MultipartFormDataContent DistributionPhoto(string seed = "giao")
    {
        var photo = new ByteArrayContent(Br15Scenario.Jpeg(seed));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        return new MultipartFormDataContent { { photo, "Photo", "photo.jpg" } };
    }

    /// <summary>Lô P một nhà đầu tư, chọn dừng bán và chia cua; trả về đơn chia cua của người đó.</summary>
    private async Task<(Br15Scenario.BatchHandle Batch, List<string> Codes, HttpClient Investor, HttpClient Farmer, HttpClient Admin, string OrderNo)> SplitToOneInvestorAsync(int crabs)
    {
        var (batch, codes, investorId, farmer, admin) = await SeedSellingPBatchAsync(expired14d: false, crabCount: crabs, startedDaysAgo: 13);
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().AutoOpenSurplusVotesAsync(default);
        string decisionNo;
        await using (var db = f.OpenDb())
            decisionNo = (await db.CollectiveDecisions.SingleAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale" && d.Status == "Open")).DecisionNo;
        var investor = f.Client(investorId, Roles.Investor);
        await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/decisions/{decisionNo}/votes", new { choice = "No" }));
        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddDays(-14).AddMinutes(-1)));
            await db.CollectiveDecisions.Where(d => d.DecisionNo == decisionNo)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.OpenedAt, DateTimeOffset.UtcNow.AddHours(-48)).SetProperty(d => d.ClosesAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }
        using (var scope = f.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().CloseExpiredAsync(default);
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DirectSaleService>().SplitDueDistributionsAsync(default));
        }
        // Lô mẫu có hai nhà đầu tư; lấy đơn của người nhận được cua, ưu tiên nhà đầu tư vừa bỏ phiếu.
        var orders = (await farmer.GetFromJsonAsync<JsonElement>($"/api/batches/{batch.Code}/distributions")).EnumerateArray().ToList();
        var order = orders.FirstOrDefault(o => o.GetProperty("investorId").GetInt64() == investorId);
        if (order.ValueKind == JsonValueKind.Undefined) order = orders.First();
        var owner = order.GetProperty("investorId").GetInt64() == investorId ? investor : f.Client(order.GetProperty("investorId").GetInt64(), Roles.Investor);
        var mine = order.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("crabCode").GetString()!).ToList();
        return (batch, mine, owner, farmer, admin, order.GetProperty("orderNo").GetString()!);
    }

    private async Task<JsonElement> ProposeSoonAsync(HttpClient farmer, string orderNo)
        => await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/distributions/{orderNo}/propose", new { handoverAt = DateTimeOffset.UtcNow.AddHours(2) }));

    /// <summary>Cho giờ hẹn đã tới (thay vì chờ thật).</summary>
    private async Task MoveHandoverToPastAsync(string orderNo, int minutesAgo = 31)
    {
        await using var db = f.OpenDb();
        var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == orderNo);
        var plan = Distribution.Plan(order)!;
        order.DeliveryBasisJson = JsonSerializer.Serialize(plan with { HandoverAt = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo) });
        await db.SaveChangesAsync();
    }

    private async Task<long> ReceivedValueAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return (await Distribution.SharesAsync(db, batchId, default)).Sum(s => s.Received);
    }

    [Fact]
    public async Task Farm_must_give_a_time_within_the_window_after_the_split()
    {
        var (_, _, _, farmer, _, no) = await SplitToOneInvestorAsync(1);
        var late = await Br15Fixture.PostJson(farmer, $"/api/distributions/{no}/propose", new { handoverAt = DateTimeOffset.UtcNow.AddDays(3) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, late.StatusCode);
        Assert.Contains("distribution.time_late", await late.Content.ReadAsStringAsync());
        Assert.True((await ProposeSoonAsync(farmer, no)).GetProperty("plan").TryGetProperty("rescheduleBy", out _));
    }

    [Fact]
    public async Task A_farm_that_missed_the_window_can_still_give_a_time_so_the_order_is_never_stuck()
    {
        var (_, _, _, farmer, _, no) = await SplitToOneInvestorAsync(1);
        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == no);
            order.DeliveryBasisJson = JsonSerializer.Serialize(Distribution.Plan(order)! with { ProposeBy = DateTimeOffset.UtcNow.AddHours(-1) });
            await db.SaveChangesAsync();
        }
        Assert.Equal("distribution.time_late", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, $"/api/distributions/{no}/propose", new { handoverAt = DateTimeOffset.UtcNow.AddDays(3) })));
        Assert.True((await ProposeSoonAsync(farmer, no)).GetProperty("canHandOver").GetBoolean());
    }

    [Fact]
    public async Task Every_crab_of_a_share_dies_before_hand_over_the_order_still_closes_with_nothing_counted()
    {
        var (batch, codes, _, farmer, _, no) = await SplitToOneInvestorAsync(2);
        await ProposeSoonAsync(farmer, no);
        await using (var db = f.OpenDb())
            await db.CrabUnits.Where(c => codes.Contains(c.CrabCode)).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Dead"));

        // Không còn con nào để giao nên không cần ảnh; đơn đóng luôn, không chờ nhà đầu tư bấm.
        var done = await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{no}/hand-over", NoPhoto()));
        Assert.Equal("Completed", done.GetProperty("status").GetString());
        Assert.Equal(0, done.GetProperty("crabs").GetInt32());
        Assert.Equal(0, done.GetProperty("value").GetInt64());
        Assert.Equal(0, await ReceivedValueAsync(batch.BatchId));
        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == no);
            Assert.Equal(0, order.TotalAmount);
            Assert.All(await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId).ToListAsync(), a => Assert.Equal("Returned", a.Status));
            // Đơn chia cua không còn chặn quyết toán.
            Assert.False(await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType && o.Status != "Completed"));
        }
    }

    [Fact]
    public async Task Hand_over_needs_a_photo_and_the_investor_confirms_receipt()
    {
        var (batch, _, investor, farmer, _, no) = await SplitToOneInvestorAsync(2);
        await ProposeSoonAsync(farmer, no);
        var noPhoto = await farmer.PostAsync($"/api/distributions/{no}/hand-over", NoPhoto());
        Assert.Contains("distribution.photo_required", await noPhoto.Content.ReadAsStringAsync());

        var handed = await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{no}/hand-over", DistributionPhoto()));
        Assert.Equal("Delivered", handed.GetProperty("status").GetString());
        Assert.Equal((await farmer.GetAsync($"/api/distributions/{no}/photos/handover")).StatusCode, HttpStatusCode.OK);
        var mine = (await investor.GetFromJsonAsync<JsonElement>("/api/me/distributions")).EnumerateArray().Single(o => o.GetProperty("orderNo").GetString() == no);
        Assert.True(mine.GetProperty("canConfirmReceived").GetBoolean());
        Assert.True(mine.GetProperty("canReportNotReceived").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await investor.GetAsync($"/api/distributions/{no}/photos/handover")).StatusCode);

        // Chưa bấm Đã nhận thì Lô chưa quyết toán được.
        await using (var db = f.OpenDb())
            Assert.True(await db.SalesOrders.AnyAsync(o => o.OrderNo == no && o.Status == "Delivered"));
        var done = await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/distributions/{no}/received", new { }));
        Assert.Equal("Completed", done.GetProperty("status").GetString());
        Assert.False(done.GetProperty("plan").GetProperty("autoReceived").GetBoolean());
        Assert.True(await ReceivedValueAsync(batch.BatchId) > 0);
    }

    [Fact]
    public async Task Silence_past_the_deadline_counts_as_received_but_a_not_received_report_waits_for_Admin()
    {
        var (_, _, investor, farmer, admin, no) = await SplitToOneInvestorAsync(1);
        var (_, _, investor2, farmer2, _, no2) = await SplitToOneInvestorAsync(1);
        foreach (var (fm, n) in new[] { (farmer, no), (farmer2, no2) })
        {
            await ProposeSoonAsync(fm, n);
            await Br15Fixture.Body(await fm.PostAsync($"/api/distributions/{n}/hand-over", DistributionPhoto()));
        }
        // Người thứ hai báo chưa nhận trong hạn.
        var report = await Br15Fixture.Body(await Br15Fixture.PostJson(investor2, $"/api/distributions/{no2}/not-received", new { note = "Tới giờ hẹn không thấy ai giao" }));
        Assert.NotNull(report.GetProperty("plan").GetProperty("notReceivedAt").GetString());
        Assert.False(report.GetProperty("canConfirmReceived").GetBoolean());

        await using (var db = f.OpenDb())
            foreach (var n in new[] { no, no2 })
            {
                var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == n);
                order.DeliveryBasisJson = JsonSerializer.Serialize(Distribution.Plan(order)! with { ReceiveBy = DateTimeOffset.UtcNow.AddMinutes(-1) });
                await db.SaveChangesAsync();
            }
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<DirectSaleService>().AutoReceiveDistributionsAsync(default);
        await using (var db = f.OpenDb())
        {
            var silent = await db.SalesOrders.SingleAsync(o => o.OrderNo == no);
            Assert.Equal("Completed", silent.Status);
            Assert.True(Distribution.Plan(silent)!.AutoReceived);
            Assert.Equal("Delivered", await db.SalesOrders.Where(o => o.OrderNo == no2).Select(o => o.Status).SingleAsync());
        }
        // Quá hạn thì không báo chưa nhận được nữa.
        var tooLate = await Br15Fixture.PostJson(investor, $"/api/distributions/{no}/not-received", new { note = "Báo muộn" });
        Assert.NotEqual(HttpStatusCode.OK, tooLate.StatusCode);

        // Admin xem ảnh lúc giao rồi xác nhận đã nhận.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/distributions/{no2}/photos/handover")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(investor2, $"/api/admin/distributions/{no2}/confirm-received", new { })).StatusCode);
        var confirmed = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/distributions/{no2}/confirm-received", new { }));
        Assert.Equal("Completed", confirmed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Nobody_receives_twice_the_investor_loses_the_crabs_and_they_still_count_as_received()
    {
        var (batch, codes, _, farmer, _, no) = await SplitToOneInvestorAsync(2);
        await ProposeSoonAsync(farmer, no);
        var early = await farmer.PostAsync($"/api/distributions/{no}/missed", DistributionPhoto("som"));
        Assert.Contains("distribution.not_yet", await early.Content.ReadAsStringAsync());
        // Mới tới giờ hẹn: còn phải chờ đủ 30 phút.
        await MoveHandoverToPastAsync(no, minutesAgo: 5);
        var tooSoon = await farmer.PostAsync($"/api/distributions/{no}/missed", DistributionPhoto("som2"));
        Assert.Contains("distribution.not_yet", await tooSoon.Content.ReadAsStringAsync());
        await MoveHandoverToPastAsync(no);
        Assert.Contains("distribution.photo_required", await (await farmer.PostAsync($"/api/distributions/{no}/missed", NoPhoto())).Content.ReadAsStringAsync());

        // Lần đầu: trại hẹn lại giờ khác.
        var first = await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{no}/missed", DistributionPhoto("lan1")));
        Assert.Equal("Confirmed", first.GetProperty("status").GetString());
        Assert.True(first.GetProperty("canPropose").GetBoolean());
        Assert.Equal(1, first.GetProperty("plan").GetProperty("misses").GetArrayLength());
        var valueBefore = first.GetProperty("value").GetInt64();
        await ProposeSoonAsync(farmer, no);
        await MoveHandoverToPastAsync(no);

        // Lần hai: mất phần cua, cua huỷ, giá trị vẫn tính là đã nhận.
        var second = await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{no}/missed", DistributionPhoto("lan2")));
        Assert.Equal("Forfeited", second.GetProperty("status").GetString());
        Assert.Equal(valueBefore, second.GetProperty("value").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await farmer.GetAsync($"/api/distributions/{no}/photos/missed-2")).StatusCode);
        await using (var db = f.OpenDb())
        {
            Assert.All(await db.CrabUnits.Where(c => codes.Contains(c.CrabCode)).Select(c => c.InventoryStatus).ToListAsync(), s => Assert.Equal("Destroyed", s));
            Assert.False(await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType && o.Status == "Confirmed"));
        }
        Assert.Equal(valueBefore, await ReceivedValueAsync(batch.BatchId));
        Assert.NotEqual(HttpStatusCode.OK, (await farmer.PostAsync($"/api/distributions/{no}/hand-over", DistributionPhoto())).StatusCode);
    }
}
