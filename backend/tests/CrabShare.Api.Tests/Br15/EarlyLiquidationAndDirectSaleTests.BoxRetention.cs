using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Quyết định 4A: chia cua hay đã thu tiền chưa phải là giao; ô nuôi chỉ trống khi con cua thật sự được giao (R04).</summary>
public sealed partial class EarlyLiquidationAndDirectSaleTests
{
    [Fact]
    public async Task R04_DistributedCrabsStayInTheirBoxesUntilHandedOverAndACrabThatDiesBeforehandIsNotCounted()
    {
        var (batch, codes, investorId, farmer, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2, startedDaysAgo: 13);
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().AutoOpenSurplusVotesAsync(default);
        string decisionNo;
        await using (var db = f.OpenDb())
        {
            decisionNo = (await db.CollectiveDecisions.SingleAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale" && d.Status == "Open")).DecisionNo;
            var now = DateTimeOffset.UtcNow;
            var slots = await db.PhysicalSlots.Where(p => p.OperatorId == batch.Farmer.OperatorId).OrderBy(p => p.SlotCode).Take(codes.Count).ToListAsync();
            for (var i = 0; i < codes.Count; i++)
            {
                var crabId = await db.CrabUnits.Where(c => c.CrabCode == codes[i]).Select(c => c.CrabUnitId).SingleAsync();
                db.SlotAllocations.Add(new SlotAllocation { BatchId = batch.BatchId, SlotId = slots[i].SlotId, AllocatedAt = now, CreatedAt = now });
                slots[i].Status = "Occupied";
                db.BoxAssignments.Add(new BoxAssignment
                {
                    CrabUnitId = crabId, BatchId = batch.BatchId, SlotId = slots[i].SlotId, AssignedAt = now, Reason = "Stock", ActorId = batch.Farmer.UserId, CreatedAt = now,
                });
            }
            await db.SaveChangesAsync();
        }

        async Task<List<string>> BoxedAsync()
        {
            await using var db = f.OpenDb();
            return await (from a in db.BoxAssignments
                          join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                          where a.BatchId == batch.BatchId && a.LeftAt == null
                          orderby c.CrabCode
                          select c.CrabCode).ToListAsync();
        }

        // Nhà đầu tư chọn dừng bán và chia cua; hết hạn bán thì chốt phiếu và chia.
        using var investor = f.Client(investorId, Roles.Investor);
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
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<DirectSaleService>().SplitDueDistributionsAsync(default));
        }
        await using (var db = f.OpenDb())
            Assert.Equal("Rejected", (await db.CollectiveDecisions.SingleAsync(d => d.DecisionNo == decisionNo)).Status);
        var orders = (await farmer.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/batches/{batch.Code}/distributions")).EnumerateArray().ToList();
        Assert.Equal(2, orders.Sum(o => o.GetProperty("crabs").GetInt32()));
        Assert.Equal(codes.Order().ToList(), await BoxedAsync()); // chia xong cua vẫn ở ô nuôi tới lúc giao

        // Một con chết trước khi giao: không giao, không tính vào phần được chia.
        await using (var db = f.OpenDb())
            await db.CrabUnits.Where(c => c.CrabCode == codes[1]).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Dead"));
        foreach (var order in orders)
        {
            var no = order.GetProperty("orderNo").GetString();
            await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/distributions/{no}/propose", new { handoverAt = DateTimeOffset.UtcNow.AddHours(2) }));
            var handed = await Br15Fixture.Body(await farmer.PostAsync($"/api/distributions/{no}/hand-over", DistributionPhoto()));
            Assert.Equal("Delivered", handed.GetProperty("status").GetString());
            using var owner = f.Client(order.GetProperty("investorId").GetInt64(), Roles.Investor);
            var done = await Br15Fixture.Body(await Br15Fixture.PostJson(owner, $"/api/distributions/{no}/received", new { }));
            Assert.Equal("Completed", done.GetProperty("status").GetString());
            var items = done.GetProperty("items").EnumerateArray().ToList();
            Assert.DoesNotContain(items, i => i.GetProperty("crabCode").GetString() == codes[1]);
            Assert.Equal(items.Sum(i => i.GetProperty("value").GetInt64()), done.GetProperty("value").GetInt64());
        }

        await using (var db = f.OpenDb())
        {
            Assert.Equal("Delivered", await db.CrabUnits.Where(c => c.CrabCode == codes[0]).Select(c => c.InventoryStatus).SingleAsync());
            var dead = await db.CrabUnits.Where(c => c.CrabCode == codes[1]).Select(c => c.CrabUnitId).SingleAsync();
            Assert.Equal("Returned", await db.InventoryAllocations.Where(a => a.CrabUnitId == dead).Select(a => a.Status).SingleAsync());
            var delivered = await db.SalesOrders.Where(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType).SumAsync(o => o.TotalAmount);
            var shares = await Distribution.SharesAsync(db, batch.BatchId, default);
            Assert.Equal((long)delivered, shares.Sum(s => s.Received));
        }
        Assert.DoesNotContain(codes[0], await BoxedAsync());
    }

    [Fact]
    public async Task R04b_Legacy_invoiced_sale_keeps_box_allocated_and_handover_blocks_mortality_at_farm()
    {
        var (batch, codes, _, farmer, _) = await SeedSellingPBatchAsync(expired14d: true, crabCount: 2);
        long handoverEvidenceId;
        long deathEvidenceId;
        long orderId;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var slots = await db.PhysicalSlots.Where(p => p.OperatorId == batch.Farmer.OperatorId).OrderBy(p => p.SlotCode).Take(codes.Count).ToListAsync();
            var crabs = await db.CrabUnits.Where(c => codes.Contains(c.CrabCode)).ToDictionaryAsync(c => c.CrabCode);
            for (var i = 0; i < codes.Count; i++)
            {
                var crab = crabs[codes[i]];
                db.SlotAllocations.Add(new SlotAllocation { BatchId = batch.BatchId, SlotId = slots[i].SlotId, AllocatedAt = now, CreatedAt = now });
                slots[i].Status = "Occupied";
                db.BoxAssignments.Add(new BoxAssignment
                {
                    CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, SlotId = slots[i].SlotId, AssignedAt = now, Reason = "Stock", ActorId = batch.Farmer.UserId, CreatedAt = now,
                });
            }
            var handover = new Evidence
            {
                MediaType = "Photo", FileUri = "test/handover-r04b.jpg", Sha256 = new string('c', 64), Source = "InAppCapture", CapturedAt = now, ReceivedAt = now, CreatedAt = now,
                BatchId = batch.BatchId,
            };
            var death = new Evidence
            {
                MediaType = "Photo", FileUri = "test/death-r04b.jpg", Sha256 = new string('d', 64), Source = "InAppCapture", CapturedAt = now.AddMinutes(1), ReceivedAt = now.AddMinutes(1), CreatedAt = now.AddMinutes(1),
                BatchId = batch.BatchId, SlotId = slots[0].SlotId,
            };
            db.Evidences.AddRange(handover, death);
            await db.SaveChangesAsync();
            handoverEvidenceId = handover.EvidenceRecordId;
            deathEvidenceId = death.EvidenceRecordId;

            // Đơn bán trực tiếp cũ chưa thu tiền -> con cua vẫn ở hộp, phase = Allocated.
            var allocatedCrab = crabs[codes[0]];
            var grade = await db.GradeDecisions.SingleAsync(d => d.CrabUnitId == allocatedCrab.CrabUnitId && d.IsCurrent);
            var order = new SalesOrder
            {
                OrderNo = $"DS{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
                CustomerId = batch.Farmer.UserId,
                BatchId = batch.BatchId,
                OrderType = "InvoicedSale",
                SaleReason = "Surplus",
                Status = OrderStatus.PendingPayment,
                TotalAmount = 140_000,
                RecipientName = "Thương lái B",
                RecipientPhone = "",
                ShippingAddress = "",
                BuyerName = "Thương lái B",
                SaleKg = 0.400m,
                SalePricePerKg = 350_000,
                PlacedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.SalesOrders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.OrderId;
            db.InventoryAllocations.Add(new InventoryAllocation
            {
                CrabUnitId = allocatedCrab.CrabUnitId,
                BatchId = batch.BatchId,
                OrderId = order.OrderId,
                GradeDecisionId = grade.GradeDecisionId,
                CrabSpecId = grade.SpecId,
                Status = "Active",
                AllocatedAt = now,
                ActorId = batch.Farmer.UserId,
                CreatedAt = now,
            });
            allocatedCrab.InventoryStatus = "Allocated";
            allocatedCrab.UpdatedAt = now;
            await db.SaveChangesAsync();
        }

        var layout = await Br15Fixture.Body(await farmer.GetAsync($"/api/boxes/layout?batchCode={batch.Code}"));
        Assert.Equal(1, layout.GetProperty("items").EnumerateArray().Count(i => i.GetProperty("phase").GetString() == "Allocated"));
        Assert.Equal(1, layout.GetProperty("items").EnumerateArray().Count(i => i.GetProperty("phase").GetString() == "Graded"));

        // Đơn cũ đã có bằng chứng bàn giao trước khi thu tiền -> chặn báo chết tại trại.
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            await db.SalesOrders.Where(o => o.OrderId == orderId).ExecuteUpdateAsync(u => u
                .SetProperty(o => o.DeliveryEvidenceId, handoverEvidenceId)
                .SetProperty(o => o.DeliveredRecordedAt, now)
                .SetProperty(o => o.ReconciliationStatus, "DeliveredPendingPayment"));
        }
        Assert.Equal("holding.already_handed_over", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(farmer, $"/api/crab-units/{codes[0]}/events",
                new { eventType = "Died", evidenceId = deathEvidenceId, note = "Thử báo chết sau giao" })));
    }
}
