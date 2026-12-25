using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Quyết định 4A: lập hoá đơn hay đã thu tiền chưa phải là giao; hộp chỉ trống khi con cua thật sự được giao (R04).</summary>
public sealed partial class EarlyLiquidationAndDirectSaleTests
{
    [Fact]
    public async Task R04_AnExternalSaleKeepsTheCrabInItsBoxUntilItIsHandedOver()
    {
        var (batch, codes, _, farmer, _) = await SeedSellingPBatchAsync(expired14d: true, crabCount: 2);
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().AutoOpenSurplusVotesAsync(default);
        long evidenceId;
        await using (var db = f.OpenDb())
        {
            var decision = await db.CollectiveDecisions.SingleAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale");
            decision.Status = "Passed";
            decision.DecidedAt = DateTimeOffset.UtcNow;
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
            var photo = new Evidence
            {
                MediaType = "Photo", FileUri = "test/handover-r04.jpg", Sha256 = new string('b', 64), Source = "InAppCapture", CapturedAt = now, ReceivedAt = now, CreatedAt = now,
                BatchId = batch.BatchId,
            };
            db.Evidences.Add(photo);
            await db.SaveChangesAsync();
            evidenceId = photo.EvidenceRecordId;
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

        var invoice = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Thương lái A", crabCodes = new[] { codes[0] }, pricePerKg = 350_000 }));
        await Br15Scenario.PayAsync(f, invoice.GetProperty("payment").GetProperty("referenceCode").GetString()!);
        Assert.Equal(codes.Order().ToList(), await BoxedAsync());

        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/direct-sales/{invoice.GetProperty("orderNo").GetString()}/delivery-evidence",
            new { deliveryEvidenceId = evidenceId }));

        Assert.Equal([codes[1]], await BoxedAsync());
    }

    [Fact]
    public async Task R04b_Handover_before_payment_closes_box_and_blocks_mortality_at_farm()
    {
        var (batch, codes, _, farmer, _) = await SeedSellingPBatchAsync(expired14d: true, crabCount: 2);
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().AutoOpenSurplusVotesAsync(default);
        long handoverEvidenceId;
        long deathEvidenceId;
        await using (var db = f.OpenDb())
        {
            var decision = await db.CollectiveDecisions.SingleAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale");
            decision.Status = "Passed";
            decision.DecidedAt = DateTimeOffset.UtcNow;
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
        }

        // Lập hoá đơn chưa trả tiền -> con cua vẫn ở hộp, phase = Allocated.
        var invoice = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Thương lái B", crabCodes = new[] { codes[0] }, pricePerKg = 350_000 }));
        var orderNo = invoice.GetProperty("orderNo").GetString()!;
        var layout = await Br15Fixture.Body(await farmer.GetAsync($"/api/boxes/layout?batchCode={batch.Code}"));
        Assert.Equal(1, layout.GetProperty("items").EnumerateArray().Count(i => i.GetProperty("phase").GetString() == "Allocated"));
        Assert.Equal(1, layout.GetProperty("items").EnumerateArray().Count(i => i.GetProperty("phase").GetString() == "Graded"));

        // Giao hàng trước khi thu tiền -> hộp đóng ngay và chặn báo chết tại trại.
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/direct-sales/{orderNo}/delivery-evidence",
            new { deliveryEvidenceId = handoverEvidenceId }));
        Assert.Equal("holding.already_handed_over", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(farmer, $"/api/crab-units/{codes[0]}/events",
                new { eventType = "Died", evidenceId = deathEvidenceId, note = "Thử báo chết sau giao" })));
        await using (var db = f.OpenDb())
        {
            var closed = await (from a in db.BoxAssignments
                                join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                                where a.BatchId == batch.BatchId && c.CrabCode == codes[0]
                                select new { a.LeftAt, a.LeaveReason }).SingleAsync();
            Assert.NotNull(closed.LeftAt);
            Assert.Equal("Harvested", closed.LeaveReason);
        }
    }
}
