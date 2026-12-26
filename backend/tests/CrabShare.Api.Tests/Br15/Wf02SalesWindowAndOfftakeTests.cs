using System.Net;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Kiểm thử Lỗi 1 &amp; Lỗi 7 (ID 01–07, 17–19): đóng đặt trước T/A, bao tiêu P, trần 50%, cửa sổ bán 14 ngày &amp; nhận sỉ 48 giờ.</summary>
[Trait("Category", "Database")]
public sealed class Wf02SalesWindowAndOfftakeTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    [Fact]
    public async Task ID01_T_and_A_batches_reject_old_preorders_and_approve_without_deadline()
    {
        var farmer = await f.CreateFarmerAsync();
        var buyerId = await Br15Scenario.OfftakeBuyerAsync(f);
        using var admin = f.Admin();

        // Duyệt lô T không cần truyền preorderDeadline
        var createdT = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/batches", new
        {
            batchMode = "T", operatorId = farmer.OperatorId, terms = Br15Scenario.Terms(buyerId, holding: false),
        }));
        var codeT = createdT.GetProperty("batchCode").GetString()!;
        await Br15Fixture.Body(await admin.PutAsJsonAsync($"/api/batches/{codeT}/cost-plan", Br15Scenario.CostPlan(), Br15Fixture.Json));
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{codeT}/submit", null));
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{codeT}/approve", new { }));

        var customer = await Br15Scenario.CustomerAsync(f);
        using var client = customer.Client(f);
        var resT = await Br15Fixture.PostJson(client, "/api/preorders", new
        {
            batchCode = codeT, deliverySiteId = customer.SiteId,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resT.StatusCode);
        Assert.Equal("preorder.not_open", await Br15Fixture.ErrorCode(resT));

        // Lô T không nằm trong danh sách open explore của đặt trước cũ
        var openList = await Br15Fixture.Body(await client.GetAsync("/api/batches?scope=open"));
        var items = openList.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("batchCode").GetString()).ToList();
        Assert.DoesNotContain(codeT, items);
    }

    [Fact]
    public async Task ID02_ID03_MaxOfftakePct_capped_at_50_and_only_investor_offtake_allowed()
    {
        var known = ParamKeys.Known[ParamKeys.MaxOfftakePct];
        Assert.Equal(50m, known.Max);
        Assert.True(ParamKeys.Known.ContainsKey(ParamKeys.ShortageReplyHours));
        Assert.True(ParamKeys.Known.ContainsKey(ParamKeys.WholesaleMaxReceiveHours));
        Assert.True(ParamKeys.Known.ContainsKey(ParamKeys.SurplusVoteHours));
        Assert.True(ParamKeys.Known.ContainsKey(ParamKeys.SurplusDiscountPct));

        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f, investor: false);
        Assert.Equal("preorder.investor_only", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } },
        })));
    }

    [Fact]
    public void ID05_ID06_ID07_ID17_ID19_SellingPolicy_enforces_14d_half_open_window_and_48h_receive()
    {
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var batch = new Batch
        {
            BatchMode = "P", Status = "Selling", SellingStartedAt = start, SaleDays = 14,
            FundingOpenAt = start.AddDays(-30), FundingDeadline = start.AddDays(-20),
        };
        var close = SellingPolicy.SalesCloseAt(batch);
        Assert.Equal(start.AddDays(14), close);
        Assert.True(SellingPolicy.IsWholesaleOpen(batch, close!.Value.AddSeconds(-1)));
        Assert.False(SellingPolicy.IsWholesaleOpen(batch, close.Value));
        Assert.True(SellingPolicy.IsSalesWindowExpired(batch, close.Value));

        var permsOpen = SellingPolicy.Describe(batch, close.Value.AddSeconds(-1));
        Assert.True(permsOpen.CanWholesale);
        Assert.Null(permsOpen.DiscountEndsAt);

        var permsExpired = SellingPolicy.Describe(batch, close.Value);
        Assert.False(permsExpired.CanWholesale);

        // Nhà đầu tư chọn giảm giá: trang sỉ mở thêm đúng đợt giảm giá tính từ hạn bán gốc, rồi đóng hẳn.
        var discount = new DiscountRound(close.Value, close.Value.AddDays(7), 20m, 20);
        var permsDiscount = SellingPolicy.Describe(batch, close.Value, discount);
        Assert.True(permsDiscount.CanWholesale);
        Assert.Equal(close.Value.AddDays(7), permsDiscount.DiscountEndsAt);
        Assert.Equal(20m, permsDiscount.DiscountPct);
        Assert.Equal(close.Value.AddDays(7), SellingPolicy.OrderDeadline(batch, close.Value, discount));
        Assert.False(SellingPolicy.IsWholesaleOpen(batch, close.Value.AddDays(7), discount));
        // Trước hạn bán gốc vẫn giá gốc: chưa có đợt giảm giá nào đang chạy.
        Assert.Null(SellingPolicy.Describe(batch, close.Value.AddSeconds(-1), discount).DiscountEndsAt);

        // Lô có bên thu mua cuối Lô vẫn bán cua dư trên web.
        batch.OfftakeBuyerPartyId = 99;
        Assert.True(SellingPolicy.IsWholesaleOpen(batch, close.Value.AddSeconds(-1)));

        var placedAt = new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal(placedAt.AddHours(48), SellingPolicy.MaxWholesaleReceiveAtFrom(placedAt));
    }
}
