using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Quyết định 4A: chỉ con đã thật sự xuất khỏi trại mới rời hộp (R02).</summary>
public sealed partial class DeliveryTests
{
    /// <summary>Xếp mọi con của Lô vào hộp 0001, 0002…: trạng thái sau khi duyệt hạng mà cua vẫn ở trại.</summary>
    private async Task BoxEveryCrabAsync(Setup s)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var crabs = await db.CrabUnits.Where(c => c.BatchId == s.Batch.BatchId).OrderBy(c => c.CrabUnitId).Select(c => c.CrabUnitId).ToListAsync();
        var slots = await db.PhysicalSlots.Where(p => p.OperatorId == s.Batch.Farmer.OperatorId).OrderBy(p => p.SlotCode).Take(crabs.Count).ToListAsync();
        for (var i = 0; i < crabs.Count; i++)
        {
            db.SlotAllocations.Add(new SlotAllocation { BatchId = s.Batch.BatchId, SlotId = slots[i].SlotId, AllocatedAt = now, CreatedAt = now });
            slots[i].Status = "Occupied";
            db.BoxAssignments.Add(new BoxAssignment
            {
                CrabUnitId = crabs[i], BatchId = s.Batch.BatchId, SlotId = slots[i].SlotId, AssignedAt = now, Reason = "Stock", ActorId = s.Batch.Farmer.UserId, CreatedAt = now,
            });
        }
        await db.SaveChangesAsync();
    }

    private async Task<Dictionary<string, (DateTimeOffset? LeftAt, string? LeaveReason)>> BoxLinksAsync(Setup s)
    {
        await using var db = f.OpenDb();
        return await (from a in db.BoxAssignments
                      join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                      where a.BatchId == s.Batch.BatchId
                      select new { c.CrabCode, a.LeftAt, a.LeaveReason })
            .ToDictionaryAsync(x => x.CrabCode, x => (x.LeftAt, x.LeaveReason));
    }

    [Fact]
    public async Task R02_ShippingClosesOnlyTheBoxesOfTheCrabsThatLeftTheFarm()
    {
        var s = await OrderAsync(("FAT-L-G1", 10)); // đơn đặt trước tối thiểu 10 con quy đổi (BR-087)
        var codes = await ReceiveAsync(s.Batch, 12);
        foreach (var code in codes) await GradeAsync(s, code, LSpecial);
        await BoxEveryCrabAsync(s);

        var picked = (await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/batches/{s.Batch.Code}/allocations"))).EnumerateArray().ToList();
        Assert.Equal(10, picked.Count);
        Assert.All(picked, a => Assert.True(a.GetProperty("inBox").GetBoolean()));
        var shipped = picked.Select(a => a.GetProperty("crabCode").GetString()!).ToHashSet();

        var tranche = await TrancheAsync(s);
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(2), transportCondition = "Thùng xốp, đá khô, 18–22 °C" }));
        // Lập chuyến chưa phải là xuất: cua vẫn ở trong hộp.
        Assert.All((await BoxLinksAsync(s)).Values, l => Assert.Null(l.LeftAt));

        tranche = await TrancheAsync(s);
        var no = tranche.GetProperty("shipmentNo").GetString()!;
        var body = new { lines = Lines(tranche, (3.2m, null)) };
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", body));
        var after = await BoxLinksAsync(s);
        Assert.False((await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", body)).IsSuccessStatusCode);

        Assert.Equal(after, await BoxLinksAsync(s));
        Assert.All(codes.Where(shipped.Contains), c => Assert.Equal("Harvested", after[c].LeaveReason));
        Assert.All(codes.Where(c => !shipped.Contains(c)), c => Assert.Null(after[c].LeftAt));
    }
}
