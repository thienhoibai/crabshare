using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Luật chốt 25/12/2026: khách đã trả trước 100% (đợt giảm giá, gói mua lại cua mất cọc) rồi đổi ý thì mất như đơn cọc thường:
/// tỷ lệ cọc của Lô (mặc định 20%) trên phần chưa nhận, hoàn phần còn lại. Đơn cọc thường vẫn mất cả cọc.
/// </summary>
public sealed partial class EarlyLiquidationAndDirectSaleTests
{
    private async Task<SalesOrder> PlaceOrderAsync(long batchId, long customerId, bool resale, decimal ratePct, long total, long paid, long? siteId = null)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var order = new SalesOrder
        {
            OrderNo = Features.Sales.OrderNumber.New(), CustomerId = customerId, BatchId = batchId, OrderType = resale ? "InvoicedSale" : "PreOrder",
            SaleReason = resale ? "ForfeitResale" : null, Status = "Confirmed", TotalAmount = total, EstimatedValue = total,
            DepositAmount = resale ? 0 : paid, DepositRatePct = ratePct, PaidAt = resale ? now : null, DepositedAt = resale ? null : now,
            DeliverySiteId = resale ? siteId : null, HoldExpiresAt = resale ? now : null,
            RecipientName = "Khách thử", RecipientPhone = "0900000000", ShippingAddress = "", PlacedAt = now, ConfirmedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync();
        if (resale)
        {
            // Gói mua lại đã ghi doanh thu lúc khách trả đủ.
            db.RevenueLines.Add(new RevenueLine { BatchId = batchId, OrderId = order.OrderId, SourceType = "InvoicedSale", Amount = total, RecognizedAt = now });
            await db.SaveChangesAsync();
        }
        return order;
    }

    private async Task ForfeitAsync(long orderId)
    {
        using var scope = f.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.AppDbContext>();
        await db.InTransactionAsync(async () =>
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderId == orderId);
            await scope.ServiceProvider.GetRequiredService<SalesLedger>().ForfeitAsync(order, "Khách đổi ý", DateTimeOffset.UtcNow, default);
        }, default);
    }

    [Fact]
    public async Task A_fully_prepaid_buyer_who_changes_their_mind_loses_the_lots_deposit_share_and_gets_the_rest_back()
    {
        var (batch, _, _, _, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 1);
        var buyer = await Br15Scenario.CustomerAsync(f);
        decimal rate;
        using (var scope = f.Factory.Services.CreateScope())
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == batch.BatchId);
            rate = await scope.ServiceProvider.GetRequiredService<PlatformParameters>().GetAsync(ParamKeys.DepositRatePct, b.FundingOpenAt ?? b.ApprovedAt ?? DateTimeOffset.UtcNow, default);
        }
        var discount = await PlaceOrderAsync(batch.BatchId, buyer.UserId, resale: false, ratePct: 100, total: 1_000_000, paid: 1_000_000);
        var resale = await PlaceOrderAsync(batch.BatchId, buyer.UserId, resale: true, ratePct: 0, total: 500_000, paid: 500_000, siteId: buyer.SiteId);
        var normal = await PlaceOrderAsync(batch.BatchId, buyer.UserId, resale: false, ratePct: 20, total: 1_000_000, paid: 200_000);
        foreach (var o in new[] { discount, resale, normal }) await ForfeitAsync(o.OrderId);

        await using (var db = f.OpenDb())
        {
            async Task<decimal> Kept(long id) => await db.RevenueLines.Where(r => r.OrderId == id && r.SourceType == "ForfeitedDeposit").SumAsync(r => (decimal?)r.Amount) ?? 0;
            async Task<List<PaymentInstruction>> Refunds(long id) => await db.PaymentInstructions.Where(i => i.OrderId == id && i.InstructionType == "Refund").ToListAsync();

            // Đợt giảm giá trả trước 1.000.000 đ: mất 20 %, hoàn 80 %.
            Assert.Equal(SalesLedger.Money(1_000_000 * rate / 100m), await Kept(discount.OrderId));
            var back = Assert.Single(await Refunds(discount.OrderId));
            Assert.Equal(1_000_000 - SalesLedger.Money(1_000_000 * rate / 100m), back.Amount);
            Assert.False(back.RefundsResaleGoods);

            // Gói mua lại đã là doanh thu: không ghi thêm tiền mất cọc, lệnh hoàn trừ lại doanh thu đó.
            Assert.Equal(0, await Kept(resale.OrderId));
            var resaleBack = Assert.Single(await Refunds(resale.OrderId));
            Assert.Equal(500_000 - SalesLedger.Money(500_000 * rate / 100m), resaleBack.Amount);
            Assert.True(resaleBack.RefundsResaleGoods);

            // Đơn cọc thường: mất cả cọc, không hoàn.
            Assert.Equal(200_000, await Kept(normal.OrderId));
            Assert.Empty(await Refunds(normal.OrderId));
            Assert.All(await db.SalesOrders.Where(o => o.BatchId == batch.BatchId && o.CustomerId == buyer.UserId).ToListAsync(), o => Assert.Equal("Forfeited", o.Status));
        }
    }
}
