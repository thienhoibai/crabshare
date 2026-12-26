using System.Net;
using System.Text.Json;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Sơ đồ hộp chia trang theo kệ (/api/boxes/racks, /racks/paged, /find, /next-free, /codes).</summary>
[Trait("Category", "Database")]
public sealed class BoxRackPagingTests(ListFixture f) : IClassFixture<ListFixture>
{
    private sealed record Farm(Br15Fixture.Farmer Farmer, HttpClient Client, IReadOnlyDictionary<string, long> SlotIds);

    /// <summary>
    /// Trại có dãy A2 (kệ 1, 2) và dãy A10 (kệ 1), mỗi kệ 2 tầng × 3 cột đánh số liên tiếp 1–18, cùng <paramref name="loose"/> hộp lẻ số 19 trở đi.
    /// </summary>
    private async Task<Farm> FarmAsync(int loose = 0)
    {
        var farmer = await f.CreateFarmerAsync(0);
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var no = 1;
        foreach (var (row, rack) in new[] { ("A2", 1), ("A2", 2), ("A10", 1) })
            for (short tier = 1; tier <= 2; tier++)
                for (short column = 1; column <= 3; column++)
                    db.PhysicalSlots.Add(new PhysicalSlot
                    {
                        OperatorId = farmer.OperatorId, SlotCode = $"{no++}", RowCode = row, RackNo = (short)rack, TierNo = tier, ColumnNo = column,
                        RackName = row == "A10" ? "Giàn cuối" : null, Status = "Available", CreatedAt = now, UpdatedAt = now,
                    });
        for (var i = 0; i < loose; i++)
            db.PhysicalSlots.Add(new PhysicalSlot { OperatorId = farmer.OperatorId, SlotCode = $"{no++}", Status = "Available", CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();
        return new Farm(farmer, farmer.Client(f), await db.PhysicalSlots.Where(s => s.OperatorId == farmer.OperatorId).ToDictionaryAsync(s => s.SlotCode, s => s.SlotId));
    }

    /// <summary>Xếp một con cua vào hộp; <paramref name="leaveReason"/> khác null là con đó đã rời hộp.</summary>
    private async Task<string> BoxAsync(Batch batch, long slotId, string status = "Holding", string? leaveReason = null, bool keepAllocation = true)
    {
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var crab = new CrabUnit
        {
            CrabCode = f.Token("CU"), BatchId = batch.BatchId, Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = 410,
            Condition = "Healthy", InventoryStatus = status, ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.CrabUnits.Add(crab);
        await db.SaveChangesAsync();
        db.BoxAssignments.Add(new BoxAssignment
        {
            CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, SlotId = slotId, AssignedAt = now.AddDays(-2), Reason = "Stock", ActorId = 1, CreatedAt = now,
            LeftAt = leaveReason is null ? null : now, LeaveReason = leaveReason,
        });
        if (keepAllocation) db.SlotAllocations.Add(new SlotAllocation { BatchId = batch.BatchId, SlotId = slotId, AllocatedAt = now.AddDays(-2), CreatedAt = now });
        await db.SaveChangesAsync();
        if (leaveReason is null) await db.PhysicalSlots.Where(s => s.SlotId == slotId).ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Occupied"));
        return crab.CrabCode;
    }

    private Task PhotoAsync(long batchId, long slotId, double hoursAgo, string review, string source = "FarmApi")
        => f.SaveAsync(new Evidence
        {
            BatchId = batchId, SlotId = slotId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg", Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            CapturedAt = DateTimeOffset.UtcNow.AddHours(-hoursAgo), ReceivedAt = DateTimeOffset.UtcNow.AddHours(-hoursAgo), Source = source, ReviewStatus = review, CreatedAt = DateTimeOffset.UtcNow,
        });

    private static async Task<JsonElement> GetAsync(HttpClient client, string path) => await Br15Fixture.Body(await client.GetAsync(path));
    private static string Key(JsonElement rack) => rack.GetProperty("isLoose").GetBoolean() ? $"Lẻ {rack.GetProperty("rackNo").GetInt32()}" : $"{rack.GetProperty("rowCode").GetString()}|{rack.GetProperty("rackNo").GetInt32()}";
    private static string[] Keys(JsonElement racks) => racks.EnumerateArray().Select(Key).ToArray();
    private static string[] Codes(JsonElement rack) => rack.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("slotCode").GetString() ?? "").ToArray();
    private static JsonElement Box(JsonElement source, string code) => source.EnumerateArray().Single(i => i.GetProperty("slotCode").GetString() == code);

    [Fact]
    public async Task Pages_are_whole_racks_in_the_same_order_as_the_index()
    {
        var farm = await FarmAsync(loose: 60);
        var index = await GetAsync(farm.Client, "/api/boxes/racks");
        // A2 đứng trước A10; hộp lẻ gom từng nhóm 50, đứng sau mọi kệ.
        string[] order = ["A2|1", "A2|2", "A10|1", "Lẻ 1", "Lẻ 2"];
        Assert.Equal(order, Keys(index.GetProperty("racks")));
        Assert.Equal(78, index.GetProperty("stats").GetProperty("total").GetInt32());
        Assert.Equal(79, index.GetProperty("nextSlotNumber").GetInt32());
        Assert.Equal(78, index.GetProperty("usableBoxes").GetInt32());
        var last = index.GetProperty("racks")[2];
        Assert.Equal("Giàn cuối", last.GetProperty("rackName").GetString());
        Assert.Equal((2, 3, 6), (last.GetProperty("tiers").GetInt32(), last.GetProperty("columns").GetInt32(), last.GetProperty("total").GetInt32()));

        var seen = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            var body = await GetAsync(farm.Client, $"/api/boxes/racks/paged?page={page}&pageSize=2");
            Assert.Equal(5, body.GetProperty("total").GetInt32());
            seen.AddRange(Keys(body.GetProperty("items")));
        }
        Assert.Equal(order, seen);
        Assert.Empty((await GetAsync(farm.Client, "/api/boxes/racks/paged?page=4&pageSize=2")).GetProperty("items").EnumerateArray());

        var one = (await GetAsync(farm.Client, "/api/boxes/racks/paged?rowCode=A2&rackNo=2&pageSize=1")).GetProperty("items");
        Assert.Equal(["7", "8", "9", "10", "11", "12"], Codes(Assert.Single(one.EnumerateArray())));
        var loose = (await GetAsync(farm.Client, "/api/boxes/racks/paged?loose=true&page=2&pageSize=1")).GetProperty("items");
        Assert.Equal(["69", "70", "71", "72", "73", "74", "75", "76", "77", "78"], Codes(Assert.Single(loose.EnumerateArray())));
        Assert.Equal(78, (await GetAsync(farm.Client, "/api/boxes/codes")).GetArrayLength());
        // Phiên bản sơ đồ trùng với bản cũ thì các lệnh ghi (kiểm tra đồng thời) vẫn dùng được.
        Assert.Equal((await GetAsync(farm.Client, "/api/boxes/layout")).GetProperty("layoutVersion").GetString(), index.GetProperty("layoutVersion").GetString());

        foreach (var bad in new[] { "page=0", "pageSize=11", "phase=Broken" })
            Assert.Equal(HttpStatusCode.BadRequest, (await farm.Client.GetAsync($"/api/boxes/racks/paged?{bad}")).StatusCode);
    }

    [Fact]
    public async Task Phase_and_batch_filters_keep_whole_racks_and_match_the_full_layout()
    {
        var farm = await FarmAsync(loose: 2);
        var mine = await f.BatchAsync(farm.Farmer.OperatorId, "InProduction");
        var other = await f.BatchAsync(farm.Farmer.OperatorId, "Selling");
        var growing = await BoxAsync(mine, farm.SlotIds["1"]);
        var dead = await BoxAsync(mine, farm.SlotIds["2"], "Dead", "Died");
        await BoxAsync(mine, farm.SlotIds["3"], "Sold", "Harvested");
        await BoxAsync(other, farm.SlotIds["7"], "Graded");
        await BoxAsync(other, farm.SlotIds["8"], "Allocated");
        await BoxAsync(mine, farm.SlotIds["19"]);
        await using (var db = f.OpenDb())
        {
            await db.PhysicalSlots.Where(s => s.SlotId == farm.SlotIds["13"]).ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Maintenance"));
            await db.PhysicalSlots.Where(s => s.SlotId == farm.SlotIds["14"]).ExecuteUpdateAsync(u => u.SetProperty(s => s.SlotCode, "~A10-01-01-02"));
        }

        var expected = new Dictionary<string, string> { ["1"] = "Growing", ["2"] = "Dead", ["3"] = "Harvested", ["7"] = "Graded", ["8"] = "Allocated", ["13"] = "Maintenance", ["20"] = "Empty" };
        var layout = await GetAsync(farm.Client, "/api/boxes/layout");
        var paged = (await GetAsync(farm.Client, "/api/boxes/racks/paged?pageSize=10")).GetProperty("items");
        var boxes = paged.EnumerateArray().SelectMany(r => r.GetProperty("items").EnumerateArray()).ToDictionary(i => i.GetProperty("slotId").GetInt64(), i => i.GetRawText());
        Assert.Equal(20, boxes.Count);
        Assert.All(layout.GetProperty("items").EnumerateArray(), i => Assert.Equal(i.GetRawText(), boxes[i.GetProperty("slotId").GetInt64()]));
        foreach (var (code, phase) in expected) Assert.Equal(phase, Box(layout.GetProperty("items"), code).GetProperty("phase").GetString());
        Assert.Equal(growing, Box(layout.GetProperty("items"), "1").GetProperty("crabCode").GetString());
        Assert.Equal(dead, Box(layout.GetProperty("items"), "2").GetProperty("deadCrabCode").GetString());
        Assert.Single(layout.GetProperty("items").EnumerateArray(), i => i.GetProperty("phase").GetString() == "Unnumbered");

        // Lọc trạng thái: chỉ còn kệ có hộp khớp, kệ vẫn đủ 6 hộp.
        var graded = await GetAsync(farm.Client, "/api/boxes/racks/paged?phase=Graded");
        Assert.Equal(1, graded.GetProperty("total").GetInt32());
        Assert.Equal(6, Assert.Single(graded.GetProperty("items").EnumerateArray()).GetProperty("items").GetArrayLength());

        Assert.Equal(["A2|2"], Keys((await GetAsync(farm.Client, "/api/boxes/racks/paged?phase=Allocated")).GetProperty("items")));

        // Lọc Lô: đếm riêng hộp của Lô, kệ trả đủ hộp, hộp lẻ chỉ lấy của Lô.
        var index = await GetAsync(farm.Client, $"/api/boxes/racks?batchCode={mine.BatchCode}");
        Assert.Equal(["A2|1", "Lẻ 1"], Keys(index.GetProperty("racks")));
        Assert.Equal(4, index.GetProperty("stats").GetProperty("total").GetInt32());
        Assert.Equal(1, index.GetProperty("stats").GetProperty("deadWaitingRestock").GetInt32());
        Assert.Equal(1, index.GetProperty("racks")[0].GetProperty("phases").GetProperty("Dead").GetInt32());
        var ofBatch = (await GetAsync(farm.Client, $"/api/boxes/racks/paged?batchCode={mine.BatchCode}")).GetProperty("items");
        Assert.Equal(6, ofBatch[0].GetProperty("items").GetArrayLength());
        Assert.Equal(["19"], Codes(ofBatch[1]));
        Assert.Equal(HttpStatusCode.NotFound, (await farm.Client.GetAsync("/api/boxes/racks?batchCode=KHONGCO")).StatusCode);

        // Còn nhận cua: 20 hộp trừ 1 bảo trì, 1 chưa số, 6 hộp đang thuộc hai Lô; riêng Lô này dùng lại được hộp 2 và 3 đang trống.
        Assert.Equal(12, index.GetProperty("usableBoxes").GetInt32());
        var free = await GetAsync(farm.Client, $"/api/boxes/racks?usableFor={mine.BatchCode}");
        Assert.Equal(14, free.GetProperty("usableBoxes").GetInt32());

        // Kệ A10 chỉ còn hộp 14–18: bảo trì cả bốn hộp đã đánh số thì kệ không còn hộp nhận cua (hộp 14 chưa có số).
        await using (var db = f.OpenDb())
            await db.PhysicalSlots.Where(s => s.OperatorId == farm.Farmer.OperatorId && s.RowCode == "A10" && s.SlotCode != "~A10-01-01-02")
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Maintenance"));
        free = await GetAsync(farm.Client, $"/api/boxes/racks?usableFor={mine.BatchCode}");
        var usable = await GetAsync(farm.Client, $"/api/boxes/racks/paged?usableFor={mine.BatchCode}&pageSize=10");
        string[] withFree = ["A2|1", "A2|2", "Lẻ 1"];
        Assert.Equal(withFree, Keys(usable.GetProperty("items")));
        Assert.Equal(withFree, free.GetProperty("racks").EnumerateArray().Where(r => r.GetProperty("usable").GetInt32() > 0).Select(Key));
    }

    [Fact]
    public async Task Latest_photo_is_the_newest_one_of_the_current_batch()
    {
        var farm = await FarmAsync();
        var batch = await f.BatchAsync(farm.Farmer.OperatorId, "InProduction");
        await BoxAsync(batch, farm.SlotIds["1"]);
        await BoxAsync(batch, farm.SlotIds["2"]);
        await PhotoAsync(batch.BatchId, farm.SlotIds["1"], 5, "Accepted");
        await PhotoAsync(batch.BatchId, farm.SlotIds["1"], 1, "Flagged");
        await PhotoAsync(batch.BatchId, farm.SlotIds["1"], 0.5, "Pending", source: "QcCapture");
        await PhotoAsync(batch.BatchId, farm.SlotIds["2"], 24 * 30, "Accepted"); // trước khi thả cua
        await PhotoAsync(batch.BatchId + 100_000, farm.SlotIds["2"], 1, "Accepted"); // của Lô khác

        var rack = (await GetAsync(farm.Client, "/api/boxes/racks/paged?pageSize=1")).GetProperty("items")[0].GetProperty("items");
        Assert.Equal("Flagged", Box(rack, "1").GetProperty("latestEvidence").GetProperty("reviewStatus").GetString());
        Assert.Equal(JsonValueKind.Null, Box(rack, "2").GetProperty("latestEvidence").ValueKind);
        await f.AssertConstantAsync(farm.Client, "/api/boxes/racks/paged?pageSize=1", "/api/boxes/racks/paged?pageSize=3", 3);
    }

    [Fact]
    public async Task Find_prefers_the_exact_number_and_next_free_walks_the_racks_in_order()
    {
        var farm = await FarmAsync(loose: 55);
        var batch = await f.BatchAsync(farm.Farmer.OperatorId, "InProduction");
        await BoxAsync(batch, farm.SlotIds["7"]);

        async Task<JsonElement> Find(string query) => (await GetAsync(farm.Client, $"/api/boxes/find?{query}")).GetProperty("box");
        var exact = await Find("code=2");
        Assert.Equal(("2", "A2|1"), (exact.GetProperty("slotCode").GetString(), Key(exact)));
        Assert.Equal("Lẻ 2", Key(await Find("code=73")));
        Assert.Equal(JsonValueKind.Null, (await Find("code=999")).ValueKind);
        // Đang lọc "Đang nuôi" mà gõ 7: hộp 7 đang nuôi; gõ 8 thì vẫn ra hộp 8 kèm trạng thái để web bỏ bộ lọc.
        Assert.Equal("7", (await Find("code=7&phase=Growing")).GetProperty("slotCode").GetString());
        Assert.Equal("Empty", (await Find("code=8&phase=Growing")).GetProperty("phase").GetString());
        Assert.Equal("4", (await GetAsync(farm.Client, "/api/boxes?search=4&pageSize=5")).GetProperty("items")[0].GetProperty("slotCode").GetString());

        // Hết kệ A2|1 thì sang kệ kế, bỏ qua hộp 7 đang có cua; hộp cuối trại thì quay lại đầu.
        async Task<string?> Next(string code) => (await GetAsync(farm.Client, $"/api/boxes/{farm.SlotIds[code]}/next-free")).GetProperty("box").GetProperty("slotCode").GetString();
        Assert.Equal("2", await Next("1"));
        Assert.Equal("8", await Next("6"));
        Assert.Equal("1", await Next("73"));

        var stranger = await FarmAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/boxes/{farm.SlotIds["1"]}/next-free")).StatusCode);
        Assert.Equal(3, (await GetAsync(stranger.Client, "/api/boxes/racks/paged")).GetProperty("total").GetInt32());
    }
}
