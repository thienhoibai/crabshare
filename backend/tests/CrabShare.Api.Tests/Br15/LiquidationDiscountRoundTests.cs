using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Luật chốt 25/12/2026: Lô thanh lý sớm bán giảm 20 % trong 7 ngày trên trang sỉ (trả trước 100 %, tối thiểu 20 con),
/// bắt đầu khi QC thanh lý xong; hết đợt còn cua thì chia cho nhà đầu tư, không biểu quyết thêm lần nữa.
/// </summary>
public sealed partial class EarlyLiquidationAndDirectSaleTests
{
    /// <summary>Đưa Lô đang bán sang thanh lý; <paramref name="qcDoneAt"/> null = QC thanh lý chưa xong.</summary>
    private async Task LiquidateAsync(Br15Scenario.BatchHandle batch, DateTimeOffset decidedAt, DateTimeOffset? qcDoneAt)
    {
        await using var db = f.OpenDb();
        var decision = new CollectiveDecision
        {
            DecisionNo = $"QD{Guid.NewGuid():N}"[..12], BatchId = batch.BatchId, DecisionKind = "EarlyLiquidation", Proposal = "Thanh lý sớm",
            ProposedBy = batch.Farmer.UserId, OpenedAt = decidedAt.AddHours(-24), ClosesAt = decidedAt, DecidedAt = decidedAt, Status = "Passed", EligibleCapital = 1, YesCapital = 1, NoCapital = 0,
            ScopeLockedAt = qcDoneAt,
        };
        db.CollectiveDecisions.Add(decision);
        await db.SaveChangesAsync();
        await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, "Liquidating")
            .SetProperty(b => b.LiquidationPreviousStatus, "Selling").SetProperty(b => b.LiquidationDecisionId, decision.BatchRecordId)
            .SetProperty(b => b.LiquidationStartedAt, decidedAt));
    }

    private async Task<int> SplitDueAsync()
    {
        using var scope = f.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DirectSaleService>().SplitDueDistributionsAsync(default);
    }

    /// <summary>Lô thương mại và Lô nhà cung cấp không có nhà đầu tư: quá hạn bán vẫn bán giá gốc, không biểu quyết, không giảm giá, không chia cua.</summary>
    [Theory]
    [InlineData("T")]
    [InlineData("A")]
    public async Task Lots_without_investors_keep_selling_at_the_original_price_after_the_sale_days(string mode)
    {
        var (batch, _, _, _, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2);
        using var buyer = (await Br15Scenario.CustomerAsync(f)).Client(f, investor: false);
        var original = Assert.NotNull(await WholesaleLotAsync(buyer, batch.Code)).GetProperty("items")[0].GetProperty("pricePerKg").GetInt64();
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.BatchMode, mode)
                .SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddDays(-30)));
        await AutoOpenAsync();
        Assert.Equal(0, await SplitDueAsync());
        Assert.Empty(await SurplusVotesAsync(batch.BatchId));
        var lot = Assert.NotNull(await WholesaleLotAsync(buyer, batch.Code));
        Assert.Equal(original, lot.GetProperty("items")[0].GetProperty("pricePerKg").GetInt64());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, lot.GetProperty("discountPct").ValueKind);
    }

    [Fact]
    public async Task A_liquidating_lot_sells_once_at_a_discount_on_the_wholesale_page_then_splits_what_is_left()
    {
        var (batch, codes, investorId, _, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f, investor: false);
        var original = Assert.NotNull(await WholesaleLotAsync(buyer, batch.Code)).GetProperty("items")[0].GetProperty("pricePerKg").GetInt64();

        // Thanh lý đã có hiệu lực nhưng QC thanh lý chưa xong: chưa rao, chưa chia.
        var now = DateTimeOffset.UtcNow;
        await LiquidateAsync(batch, now.AddHours(-3), qcDoneAt: null);
        Assert.Null(await WholesaleLotAsync(buyer, batch.Code));
        Assert.Equal(0, await SplitDueAsync());

        // QC xong: rao giảm 20 % trong 7 ngày tính từ lúc QC xong, trả trước 100 %.
        var qcDone = now.AddHours(-1);
        await using (var db = f.OpenDb())
            await db.CollectiveDecisions.Where(d => d.BatchId == batch.BatchId && d.DecisionKind == "EarlyLiquidation")
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.ScopeLockedAt, qcDone));
        var lot = Assert.NotNull(await WholesaleLotAsync(buyer, batch.Code));
        Assert.Equal(20m, lot.GetProperty("discountPct").GetDecimal());
        Assert.Equal(100m, lot.GetProperty("depositRatePct").GetDecimal());
        Assert.Equal(SurplusRound.DiscountedPrice(original, 20m), lot.GetProperty("items")[0].GetProperty("pricePerKg").GetInt64());
        Assert.True(Math.Abs((lot.GetProperty("discountEndsAt").GetDateTimeOffset() - qcDone.AddDays(7)).TotalMinutes) < 1);
        Assert.Equal(0, await SplitDueAsync());

        // Nhà đầu tư của Lô không mua trong đợt giảm giá của Lô mình.
        using var investor = f.Client(investorId, Roles.Customer);
        Assert.Equal("wholesale.discount_investor", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(investor, "/api/wholesale/orders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, receiveAt = DateTimeOffset.UtcNow.AddDays(1),
            lines = new[] { new { specCode = "FAT-L-G1", crabs = 2 } },
        })));

        // Hết đợt còn cua: chia cho nhà đầu tư theo giá đã giảm, không mở biểu quyết cua còn lại.
        await using (var db = f.OpenDb())
            await db.CollectiveDecisions.Where(d => d.BatchId == batch.BatchId && d.DecisionKind == "EarlyLiquidation")
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.ScopeLockedAt, DateTimeOffset.UtcNow.AddDays(-7).AddMinutes(-1))
                    .SetProperty(d => d.DecidedAt, DateTimeOffset.UtcNow.AddDays(-8)));
        Assert.Null(await WholesaleLotAsync(buyer, batch.Code));
        Assert.Equal(1, await SplitDueAsync());
        await using (var db = f.OpenDb())
        {
            var orders = await db.SalesOrders.Where(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType).ToListAsync();
            Assert.Equal(codes.Count, await db.InventoryAllocations.CountAsync(a => orders.Select(o => o.OrderId).Contains(a.OrderId) && a.ReleasedAt == null));
            var value = (long)SalesLedger.Money(0.4m * SurplusRound.DiscountedPrice(original, 20m));
            Assert.Equal(codes.Count * value, orders.Sum(o => (long)o.TotalAmount));
            Assert.False(await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == SurplusRound.DecisionKind));
            Assert.Equal("Liquidating", await db.Batches.Where(b => b.BatchId == batch.BatchId).Select(b => b.Status).SingleAsync());
        }
        Assert.Equal(0, await SplitDueAsync());
    }
}
