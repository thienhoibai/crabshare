using System.Net.Http.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Admin;
using CrabShare.Api.Features.Devices;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Số câu lệnh SQL của một danh sách không được tăng theo số dòng (N+1).</summary>
[Trait("Category", "Database")]
public sealed class QueryCountTests(ListFixture f) : IClassFixture<ListFixture>
{
    [Fact]
    public async Task Order_lists()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var customerId = await f.CreateUserAsync("Khách", Roles.Customer);
        for (var i = 0; i < 8; i++)
            await f.OrderAsync((await f.BatchAsync(farmer.OperatorId, "Selling")).BatchId, customerId, "Confirmed");
        using var customer = f.Client(customerId, Roles.Customer);
        using var client = farmer.Client(f);
        await f.AssertConstantAsync(customer, "/api/preorders?pageSize=1", "/api/preorders?pageSize=8", 8);
        await f.AssertConstantAsync(client, "/api/operators/me/preorders?pageSize=1", "/api/operators/me/preorders?pageSize=8", 8);
    }

    [Fact]
    public async Task Batch_lists()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var word = f.Token("KP");
        for (var i = 0; i < 8; i++)
            await f.BatchAsync(farmer.OperatorId, "InProduction", edit: b =>
            { b.BatchMode = "P"; b.ApprovedAt = DateTimeOffset.UtcNow; b.Title = word; b.DispatchSiteId = farmer.FarmSiteId; b.ExecutorPartyId = farmer.PartyId; });
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        using var anonymous = f.Factory.CreateClient();
        foreach (var (who, path) in new[] { (client, "/api/operators/me/batches?"), (admin, "/api/admin/batches?"), (anonymous, "/api/batches?scope=all&") })
            await f.AssertConstantAsync(who, $"{path}q={word}&pageSize=1", $"{path}q={word}&pageSize=8", 8);
    }

    [Fact]
    public async Task Harvest_incident_queue()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var word = f.Token("SC");
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 6; i++)
        {
            var batch = await f.BatchAsync(farmer.OperatorId, "Harvesting", edit: b => b.Title = word);
            var qcId = await f.CreateUserAsync(f.Token("Kiểm "));
            await f.SaveAsync(Crab(batch.BatchId, "Holding"),
                new QcAssignment { AssignmentKind = "GradingSession", BatchId = batch.BatchId, TargetType = "Batch", TargetId = batch.BatchId, QcUserId = qcId, AssignedAt = now, Status = "Assigned" },
                new HarvestIncident { BatchId = batch.BatchId, Kind = "QcNoShow", Status = "Open", Severity = "Normal", ReporterRole = "System", OpenedAt = now, UpdatedAt = now });
        }
        using var admin = f.Admin();
        await f.AssertConstantAsync(admin, $"/api/admin/harvest-incidents?q={word}&pageSize=1", $"/api/admin/harvest-incidents?q={word}&pageSize=6", 6);
    }

    [Fact]
    public async Task Surplus_cases_and_their_batch_filter()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var now = DateTimeOffset.UtcNow;
        var batches = new List<Batch>();
        for (var i = 0; i < 6; i++)
            batches.Add(await f.BatchAsync(farmer.OperatorId, "Selling", edit: b => { b.SurplusAdminCaseStatus = "PendingReview"; b.SurplusAdminCaseAt = now; }));
        await f.SaveAsync(Crab(batches[0].BatchId, "Graded"), Crab(batches[0].BatchId, "Returned"), Crab(batches[0].BatchId, "Dead"), Crab(batches[1].BatchId, "Graded"));
        using var admin = f.Admin();

        var one = await ListFixture.GetAsync(admin, $"/api/admin/surplus-cases?batchCode={batches[0].BatchCode}");
        Assert.Equal(1, one.GetArrayLength());
        Assert.Equal(batches[0].BatchCode, one[0].GetProperty("batchCode").GetString());
        Assert.Contains(one[0].EnumerateObject(), p => p.Value.ValueKind == System.Text.Json.JsonValueKind.Number && p.Value.GetInt64() == 2);
        await f.AssertConstantAsync(admin, $"/api/admin/surplus-cases?batchCode={batches[0].BatchCode}", "/api/admin/surplus-cases", 6);
    }

    private CrabUnit Crab(long batchId, string status, long lotId = 0, long? receiptId = null) => new()
    {
        CrabCode = f.Token("C"), BatchId = batchId, SupplyLotId = lotId, GoodsReceiptId = receiptId, Species = "Scylla paramamosain", Condition = "Healthy",
        InventoryStatus = status, ReceivedWeightG = 300, ReceivedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Crabs_and_goods_receipts_of_a_batch()
    {
        var farmer = await f.CreateFarmerAsync(3);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var small = await f.BatchAsync(farmer.OperatorId, "InProduction");
        var large = await f.BatchAsync(farmer.OperatorId, "InProduction");
        await using var db = f.OpenDb();
        var slots = await db.PhysicalSlots.Where(s => s.OperatorId == farmer.OperatorId).OrderBy(s => s.SlotId).ToListAsync();
        var crabs = new List<CrabUnit>();
        foreach (var (batch, count) in new[] { (small, 1), (large, 7) })
        {
            var po = new ProcurementOrder { PoNo = f.Token("PO"), BatchId = batch.BatchId, SupplierPartyId = farmer.PartyId, OrderedOn = today, AgreedSpec = "Cua thịt", Quantity = count, UnitPrice = 250_000, Status = "Received", CreatedBy = farmer.UserId, CreatedAt = now, UpdatedAt = now };
            await f.SaveAsync(po);
            for (var i = 0; i < count; i++)
            {
                var lot = new SupplyLot { LotCode = f.Token("LN"), ProcurementOrderId = po.SupplyRecordId, BatchId = batch.BatchId, OriginRegion = "Năm Căn", HarvestedOn = today, DeclaredSpecies = "Scylla paramamosain", DeclaredCount = 1, DeclaredWeightKg = 0.3m, CreatedAt = now };
                await f.SaveAsync(lot);
                var receipt = new GoodsReceipt { ReceiptNo = f.Token("PN"), SupplyLotId = lot.SupplyRecordId, BatchId = batch.BatchId, Status = "Completed", AcceptedCount = 1, ReceivedAt = now, CreatedAt = now };
                await f.SaveAsync(receipt);
                var crab = Crab(batch.BatchId, "Holding", lot.SupplyRecordId, receipt.SupplyRecordId);
                await f.SaveAsync(crab);
                if (batch == large) crabs.Add(crab);
            }
        }
        await f.SaveAsync(
            new BoxAssignment { CrabUnitId = crabs[0].CrabUnitId, BatchId = large.BatchId, SlotId = slots[0].SlotId, AssignedAt = now.AddHours(-2), LeftAt = now.AddHours(-1), Reason = "Stock", LeaveReason = "Moved" },
            new BoxAssignment { CrabUnitId = crabs[0].CrabUnitId, BatchId = large.BatchId, SlotId = slots[1].SlotId, AssignedAt = now.AddHours(-1), Reason = "Move" },
            new InventoryEvent { CrabUnitId = crabs[0].CrabUnitId, BatchId = large.BatchId, SlotId = slots[1].SlotId, EventType = "Moved", OccurredAt = now.AddHours(-1), CreatedAt = now });
        using var client = farmer.Client(f);

        await f.AssertConstantAsync(client, $"/api/batches/{small.BatchCode}/crab-units", $"/api/batches/{large.BatchCode}/crab-units", 7);
        await f.AssertConstantAsync(client, $"/api/batches/{small.BatchCode}/goods-receipts", $"/api/batches/{large.BatchCode}/goods-receipts", 7);
        // Mỗi dòng của danh sách phải giống hệt bản xem chi tiết.
        var list = await ListFixture.GetAsync(client, $"/api/batches/{large.BatchCode}/crab-units");
        for (var i = 0; i < crabs.Count; i++)
            Assert.Equal((await ListFixture.GetAsync(client, $"/api/crab-units/{crabs[i].CrabCode}")).GetRawText(), list[i].GetRawText());
        Assert.Equal(slots[1].SlotCode, list[0].EnumerateObject().First(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.String && p.Value.GetString() == slots[1].SlotCode).Value.GetString());
        foreach (var receipt in (await ListFixture.GetAsync(client, $"/api/batches/{large.BatchCode}/goods-receipts")).EnumerateArray())
            Assert.Equal((await ListFixture.GetAsync(client, $"/api/goods-receipts/{receipt.GetProperty("receiptNo").GetString()}")).GetRawText(), receipt.GetRawText());
    }

    [Fact]
    public async Task Offline_job_reads_each_offline_device_once()
    {
        var farmer = await f.CreateFarmerAsync(8);
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var slots = await db.PhysicalSlots.Where(s => s.OperatorId == farmer.OperatorId).ToListAsync();
        // Mỗi hộp một camera. Lô đầu có ba hộp, các Lô sau mỗi Lô một hộp.
        var batches = new List<Batch>();
        for (var i = 0; i < slots.Count; i++)
        {
            if (i is 0 or > 2) batches.Add(await f.BatchAsync(farmer.OperatorId, "InProduction"));
            await f.SaveAsync(new SlotAllocation { SlotId = slots[i].SlotId, BatchId = batches[^1].BatchId, AllocatedAt = now });
        }
        Task LoseAsync(params int[] boxes) => f.SaveAsync(boxes.Select(i => (object)new Device
        {
            DeviceCode = f.Token("CAM"), DeviceType = "Camera", OperatorId = farmer.OperatorId, ScopeType = "Box", ScopeSlotId = slots[i].SlotId, Source = "Real", Status = "Active",
            KeyHash = f.Token("K").PadRight(64, '0'), KeyPrefix = "k", LastSeenAt = now.AddDays(-1), CreatedAt = now.AddDays(-2), UpdatedAt = now,
        }).ToArray());

        await LoseAsync(6);
        var few = await f.CommandsAsync<DeviceOfflineService>(s => s.RunAsync(default));

        // Lô đầu mất ba máy cùng lúc: khẩn cấp. Ba Lô khác mỗi Lô một máy: mức cao.
        await LoseAsync(0, 1, 2, 3, 4, 5);
        var lost = 0;
        await f.CommandsAsync<DeviceOfflineService>(async s => lost = await s.RunAsync(default));
        Assert.Equal(6, lost);
        var alerts = await db.Alerts.Where(a => a.AlertType == "DeviceOffline" && a.Batch.OperatorId == farmer.OperatorId).ToDictionaryAsync(a => a.BatchId, a => a.Severity);
        Assert.Equal("Critical", alerts[batches[0].BatchId]);
        Assert.All(batches.Skip(1).Take(4), b => Assert.Equal("High", alerts[b.BatchId]));

        // Đã có bảy máy mất kết nối: thêm một máy hỏng vẫn tốn đúng bằng lần đầu, không quét lại từng máy cũ.
        await LoseAsync(7);
        Assert.Equal(few, await f.CommandsAsync<DeviceOfflineService>(s => s.RunAsync(default)));
    }

    [Fact]
    public async Task Audit_log_page_can_skip_the_chain_check_that_reads_the_whole_log()
    {
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLog>();
            await db.InTransactionAsync(async () => { await audit.WriteAsync("batch", 1, "test", null, new { a = 1 }, default); return true; }, default);
        }
        using var admin = f.Admin();
        var full = (await admin.GetFromJsonAsync<AuditLogPage>("/api/admin/audit-log"))!;
        Assert.True(full.Chain!.IsValid);
        var fast = (await admin.GetFromJsonAsync<AuditLogPage>("/api/admin/audit-log?verifyChain=false"))!;
        Assert.Null(fast.Chain);
        Assert.Equal(full.Total, fast.Total);
        Assert.Equal(full.ThroughAuditId, fast.ThroughAuditId);
    }
}
