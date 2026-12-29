using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence;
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

    /// <summary>Khách sỉ đặt hết 2 con của Lô và đang chờ chuyển cọc.</summary>
    private async Task<(Br15Scenario.BatchHandle Batch, string OrderNo)> PendingWholesaleOrderAsync(bool liquidating)
    {
        var (batch, codes, _, _, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2);
        if (liquidating) await LiquidateAsync(batch, DateTimeOffset.UtcNow.AddHours(-3), DateTimeOffset.UtcNow.AddHours(-1));
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f, investor: false);
        var receiveAt = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(1).AddHours(10), TimeSpan.FromHours(7));
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/wholesale/orders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, receiveAt, lines = new[] { new { specCode = "FAT-L-G1", crabs = codes.Count } },
        }));
        Assert.Equal("PendingDeposit", order.GetProperty("status").GetString());
        return (batch, order.GetProperty("orderNo").GetString()!);
    }

    /// <summary>Chuyển đúng số tiền của đơn rồi trả về trạng thái đơn, số lệnh hoàn, số con còn giữ và số đợt giao còn mở.</summary>
    private async Task<(string Status, int Refunds, int Held, int OpenTranches)> PayDepositAsync(string orderNo)
    {
        await using var db = f.OpenDb();
        var orderId = await db.SalesOrders.Where(o => o.OrderNo == orderNo).Select(o => o.OrderId).SingleAsync();
        Assert.Equal("Matched", await Br15Scenario.PayAsync(f, await db.PaymentRequests.Where(r => r.OrderId == orderId).Select(r => r.ReferenceCode).SingleAsync()));
        return (await db.SalesOrders.Where(o => o.OrderId == orderId).Select(o => o.Status).SingleAsync(),
            await db.PaymentInstructions.CountAsync(i => i.OrderId == orderId && i.InstructionType == "Refund"),
            await db.InventoryAllocations.CountAsync(a => a.OrderId == orderId && a.ReleasedAt == null),
            await db.DeliveryTranches.CountAsync(t => t.OrderId == orderId && (t.Status == "Planned" || t.Status == "Allocated")));
    }

    /// <summary>Cua đang giữ cho đơn chết hoặc mất, đi qua đúng bước gỡ cua khỏi đơn.</summary>
    private async Task LoseCrabsAsync(long batchId, int count)
    {
        using var scope = f.Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        await db.InTransactionAsync(async () =>
        {
            await sp.GetRequiredService<IAuditLog>().LockAsync(default);
            var crabs = await db.CrabUnits.Where(c => c.BatchId == batchId).OrderBy(c => c.CrabUnitId).Take(count).ToListAsync();
            for (var i = 0; i < crabs.Count; i++) crabs[i].InventoryStatus = i == 0 ? "Lost" : "Dead";
            await db.SaveChangesAsync();
            foreach (var crab in crabs) await sp.GetRequiredService<AllocationService>().OnDiedAsync(crab.CrabUnitId, default);
        }, default);
    }

    [Fact]
    public async Task A_wholesale_deposit_paid_in_time_confirms_the_order_of_a_liquidating_lot()
    {
        var (_, orderNo) = await PendingWholesaleOrderAsync(liquidating: true);
        Assert.Equal(("Confirmed", 0, 2, 1), await PayDepositAsync(orderNo));
    }

    [Fact]
    public async Task Another_kind_of_order_is_still_cancelled_and_refunded_when_the_lot_is_liquidating()
    {
        var (_, orderNo) = await PendingWholesaleOrderAsync(liquidating: true);
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == orderNo).ExecuteUpdateAsync(u => u.SetProperty(o => o.SaleReason, (string?)null));
        Assert.Equal(("Cancelled", 1, 0, 0), await PayDepositAsync(orderNo));
    }

    [Fact]
    public async Task A_wholesale_deposit_after_the_hold_is_still_refunded_when_the_lot_is_liquidating()
    {
        var (_, orderNo) = await PendingWholesaleOrderAsync(liquidating: true);
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == orderNo).ExecuteUpdateAsync(u => u.SetProperty(o => o.HoldExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(("Cancelled", 1, 0, 0), await PayDepositAsync(orderNo));
    }

    /// <summary>Cua của đơn mất hết trong lúc chờ cọc thì hoàn tiền: Lô thanh lý vẫn là Liquidating, Lô đang bán chuyển ClosingNoStock khi job chạy.</summary>
    [Theory]
    [InlineData(true, false, "Liquidating")]
    [InlineData(true, true, "Liquidating")]
    [InlineData(false, false, "Selling")]
    [InlineData(false, true, "ClosingNoStock")]
    public async Task A_wholesale_deposit_is_refunded_when_no_crab_is_left_for_the_order(bool liquidating, bool runJob, string batchStatus)
    {
        var (batch, orderNo) = await PendingWholesaleOrderAsync(liquidating);
        await LoseCrabsAsync(batch.BatchId, 2);
        if (runJob)
        {
            using var scope = f.Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<SettlementReadinessService>().AdvanceAsync(default);
        }
        await using (var db = f.OpenDb())
            Assert.Equal(batchStatus, await db.Batches.Where(b => b.BatchId == batch.BatchId).Select(b => b.Status).SingleAsync());
        Assert.Equal(("Cancelled", 1, 0, 0), await PayDepositAsync(orderNo));
    }

    [Fact]
    public async Task A_wholesale_order_that_still_holds_some_crabs_is_confirmed()
    {
        var (batch, orderNo) = await PendingWholesaleOrderAsync(liquidating: true);
        await LoseCrabsAsync(batch.BatchId, 1);
        Assert.Equal(("Confirmed", 0, 1, 1), await PayDepositAsync(orderNo));
    }
}
