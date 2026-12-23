using System.Net;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Kiểm thử Việc 3A (ID 08–12): thiếu size 0 con tự huỷ &amp; hoàn cọc, thiếu một phần 24h, nhận phần có, huỷ/hết hạn, không trừ cọc 2 lần.</summary>
[Trait("Category", "Database")]
public sealed class OfftakeShortageTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private sealed record FixtureOrder(Br15Scenario.BatchHandle Batch, Br15Scenario.Customer Customer, string OrderNo, long OrderId, long TrancheId, long LineId, HttpClient Buyer, HttpClient Farmer);

    private async Task<FixtureOrder> CreateConfirmedOfftakeAsync(int orderedCrabs, int allocatedCrabs)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        await Br15Scenario.InvestAsync(f, batch.Code, customer.UserId);
        var buyer = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = orderedCrabs } },
        }));
        var orderNo = order.GetProperty("orderNo").GetString()!;
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);

        long orderId, trancheId, lineId;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.Status, "Selling").SetProperty(b => b.SellingStartedAt, now).SetProperty(b => b.CapitalClosedAt, now));
            var so = await db.SalesOrders.SingleAsync(o => o.OrderNo == orderNo);
            so.Status = "Confirmed"; so.ConfirmedAt = now; so.UpdatedAt = now;
            await db.SaveChangesAsync();
            orderId = so.OrderId;
            trancheId = await db.DeliveryTranches.Where(t => t.OrderId == orderId).Select(t => t.DeliveryRecordId).SingleAsync();
            lineId = await db.SalesOrderLines.Where(l => l.OrderId == orderId).Select(l => l.SalesRecordId).SingleAsync();

            if (allocatedCrabs > 0)
            {
                var crabCodes = await Br15Scenario.ReceiveAsync(db, batch.BatchId, batch.Farmer.UserId, allocatedCrabs, "Graded");
                var specId = await db.ProductSpecifications.Where(s => s.SpecCode == "FAT-L-G1").Select(s => s.OfferRecordId).SingleAsync();
                var ruleSetId = await db.GradeRuleSets.Select(r => r.GradingRuleId).FirstAsync();
                foreach (var code in crabCodes)
                {
                    var crab = await db.CrabUnits.SingleAsync(c => c.CrabCode == code);
                    var ms = new MeasurementSession
                    {
                        SessionNo = $"MS{Guid.NewGuid():N}"[..12].ToUpperInvariant(), BatchId = batch.BatchId, CrabUnitId = crab.CrabUnitId,
                        Procedure = "Manual", OpenedBy = batch.Farmer.UserId, OpenedAt = now, Status = "Measured", WeightG = 450, CreatedAt = now, UpdatedAt = now,
                    };
                    db.MeasurementSessions.Add(ms);
                    await db.SaveChangesAsync();
                    var gd = new GradeDecision
                    {
                        DecisionNo = $"GD{Guid.NewGuid():N}"[..12].ToUpperInvariant(), CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId,
                        MeasurementSessionId = ms.MeasurementRecordId, RuleSetId = ruleSetId, VersionNo = 1, IsCurrent = true, Status = "Approved", LiveStatus = "Alive", FoodSafety = "Pass",
                        FinalSize = "L", FinalGrade = "G1", SpecId = specId, WeightG = 450, DecidedBy = batch.Farmer.UserId, DecidedAt = now, CreatedAt = now, UpdatedAt = now,
                    };
                    db.GradeDecisions.Add(gd);
                    await db.SaveChangesAsync();
                    crab.InventoryStatus = "Allocated";
                    db.InventoryAllocations.Add(new InventoryAllocation
                    {
                        CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, OrderId = orderId, LineId = lineId, TrancheId = trancheId,
                        GradeDecisionId = gd.GradeDecisionId, CrabSpecId = specId, Status = "Active", AllocatedAt = now, CreatedAt = now,
                    });
                }
                await db.SaveChangesAsync();
            }
        }
        return new FixtureOrder(batch, customer, orderNo, orderId, trancheId, lineId, buyer, batch.Farmer.Client(f));
    }

    [Fact]
    public async Task ID08_Zero_matching_crabs_auto_cancels_line_and_refunds_deposit()
    {
        var fx = await CreateConfirmedOfftakeAsync(orderedCrabs: 10, allocatedCrabs: 0);
        using (var scope = f.Factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<OfftakeShortageService>();
            Assert.Equal(1, await svc.EvaluateBatchAsync(fx.Batch.BatchId, default));
        }

        var list = await Br15Fixture.Body(await fx.Buyer.GetAsync($"/api/preorders/{fx.OrderNo}/shortages"));
        Assert.Single(list.EnumerateArray());
        var row = list[0];
        Assert.Equal("AutoCancelledZero", row.GetProperty("status").GetString());
        Assert.True(row.GetProperty("refundAmount").GetInt64() > 0);
    }

    [Fact]
    public async Task ID09_ID10_Partial_shortage_accepts_partial_idempotently_and_blocks_manual_cancel()
    {
        var fx = await CreateConfirmedOfftakeAsync(orderedCrabs: 10, allocatedCrabs: 6);
        using (var scope = f.Factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<OfftakeShortageService>().EvaluateBatchAsync(fx.Batch.BatchId, default));

        var list = await Br15Fixture.Body(await fx.Buyer.GetAsync($"/api/preorders/{fx.OrderNo}/shortages"));
        var s = list[0];
        Assert.Equal("Pending", s.GetProperty("status").GetString());
        var shortageId = s.GetProperty("shortageId").GetInt64();
        var version = s.GetProperty("version").GetInt32();

        // Chặn huỷ tay đợt đang chờ 3A
        var manualCancel = await Br15Fixture.PostJson(fx.Farmer, $"/api/delivery-tranches/{fx.TrancheId}/cancel", new { reason = "Huỷ tay" });
        Assert.Equal(HttpStatusCode.Conflict, manualCancel.StatusCode);
        Assert.Equal("delivery.shortage_response_pending", await Br15Fixture.ErrorCode(manualCancel));

        // Đồng ý nhận phần có (6/10) — idempotent
        var payload = new { action = "AcceptPartial", version, idempotencyKey = "idem-accept-6" };
        var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(fx.Buyer, $"/api/preorders/{fx.OrderNo}/shortages/{shortageId}/respond", payload));
        Assert.Equal("AcceptedPartial", accepted.GetProperty("status").GetString());
        Assert.Equal(6, accepted.GetProperty("allocatedCrabs").GetInt32());
        Assert.True(accepted.GetProperty("refundAmount").GetInt64() > 0);

        // Retry cùng idempotencyKey trả kết quả cũ không hoàn tiền lần 2
        var retry = await Br15Fixture.Body(await Br15Fixture.PostJson(fx.Buyer, $"/api/preorders/{fx.OrderNo}/shortages/{shortageId}/respond", payload));
        Assert.Equal("AcceptedPartial", retry.GetProperty("status").GetString());
        Assert.Equal(accepted.GetProperty("refundAmount").GetInt64(), retry.GetProperty("refundAmount").GetInt64());
    }

    [Fact]
    public async Task Shortage_in_one_of_two_deliveries_refunds_only_the_missing_share()
    {
        var fx = await CreateConfirmedOfftakeAsync(orderedCrabs: 10, allocatedCrabs: 8);
        long deposit;
        await using (var db = f.OpenDb())
        {
            // Chia 5 và 5 con: đợt 1 chỉ có 3 con, đợt 2 đủ 5 con.
            var first = await db.DeliveryTranches.Include(t => t.Lines).SingleAsync(t => t.DeliveryRecordId == fx.TrancheId);
            first.Lines.Single().ConvertedCrabs = 5;
            first.Lines.Single().QtyCrabs = 5;
            var second = new DeliveryTranche { OrderId = fx.OrderId, Seq = 2, DueDate = first.DueDate.AddDays(1), Status = "Allocated", CreatedAt = first.CreatedAt, UpdatedAt = first.UpdatedAt };
            second.Lines.Add(new DeliveryTrancheLine { LineId = fx.LineId, QtyCrabs = 5, ConvertedCrabs = 5 });
            db.DeliveryTranches.Add(second);
            await db.SaveChangesAsync();
            foreach (var a in await db.InventoryAllocations.Where(a => a.OrderId == fx.OrderId).Take(5).ToListAsync()) a.TrancheId = second.DeliveryRecordId;
            await db.SaveChangesAsync();
            deposit = (long)(await db.SalesOrders.SingleAsync(o => o.OrderId == fx.OrderId)).DepositAmount!.Value;
        }
        using (var scope = f.Factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<OfftakeShortageService>().EvaluateBatchAsync(fx.Batch.BatchId, default));
        var s = (await Br15Fixture.Body(await fx.Buyer.GetAsync($"/api/preorders/{fx.OrderNo}/shortages")))[0];
        var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(fx.Buyer, $"/api/preorders/{fx.OrderNo}/shortages/{s.GetProperty("shortageId").GetInt64()}/respond",
            new { action = "AcceptPartial", version = s.GetProperty("version").GetInt32(), idempotencyKey = "idem-split-3" }));
        Assert.Equal(SalesLedger.Money(deposit * 2 / 10m), accepted.GetProperty("refundAmount").GetInt64()); // thiếu 2 trên 10 con của cả đơn
    }

    [Fact]
    public async Task ID11_ID12_Expired_shortage_releases_held_crabs_once_and_no_double_refund()
    {
        var fx = await CreateConfirmedOfftakeAsync(orderedCrabs: 10, allocatedCrabs: 5);
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<OfftakeShortageService>().EvaluateBatchAsync(fx.Batch.BatchId, default);

        await using (var db = f.OpenDb())
            await db.ShortageResponses.Where(s => s.OrderId == fx.OrderId).ExecuteUpdateAsync(u => u.SetProperty(s => s.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));

        using (var scope = f.Factory.Services.CreateScope())
        {
            var expired = await scope.ServiceProvider.GetRequiredService<OfftakeShortageService>().ExpireOverdueAsync(default);
            Assert.Equal(1, expired);
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<OfftakeShortageService>().ExpireOverdueAsync(default));
        }

        await using (var db = f.OpenDb())
        {
            Assert.Equal(0, await db.InventoryAllocations.CountAsync(a => a.OrderId == fx.OrderId && a.ReleasedAt == null));
            var s = await db.ShortageResponses.SingleAsync(x => x.OrderId == fx.OrderId);
            Assert.Equal("Expired", s.Status);
            Assert.Equal(0, await db.CrabUnits.CountAsync(c => c.BatchId == fx.Batch.BatchId && c.InventoryStatus == "Allocated"));
        }
    }
}
