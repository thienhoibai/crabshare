using System.Net.Http.Headers;
using System.Text.Json;
using CrabShare.Api.Features.Quality;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Quyết định 4A: cua đã duyệt vẫn ở đúng hộp gốc cho tới khi rời trại hoặc ra khỏi tồn (R01, R03, R05).</summary>
public sealed partial class GradingTests
{
    private sealed record Link(string CrabCode, string SlotCode, DateTimeOffset AssignedAt, DateTimeOffset? LeftAt, string Reason, string? LeaveReason);

    private async Task<List<Link>> LinksAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await (from a in db.BoxAssignments.AsNoTracking()
                      join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                      join s in db.PhysicalSlots on a.SlotId equals s.SlotId
                      where a.BatchId == batchId
                      orderby a.InventoryRecordId
                      select new Link(c.CrabCode, s.SlotCode, a.AssignedAt, a.LeftAt, a.Reason, a.LeaveReason)).ToListAsync();
    }

    private async Task ApproveAllAsync(HttpClient weigher, IEnumerable<string> codes)
    {
        foreach (var code in codes)
        {
            var no = Text(await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, code, 410m, 8.3m)), "decisionNo");
            await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{no}/approve", new { }));
        }
    }

    private static async Task<HttpResponseMessage> UploadFarmPhotoAsync(HttpClient farmer, string batchCode, string slotCode, string? slotEventType = null,
        string? crabCode = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(batchCode), "BatchCode" },
            { new StringContent(slotCode), "SlotCode" },
            { new StringContent(DateTimeOffset.UtcNow.ToString("O")), "CapturedAt" },
            { new StringContent("8.7600"), "Latitude" },
            { new StringContent("105.0500"), "Longitude" },
        };
        if (slotEventType is not null) form.Add(new StringContent(slotEventType), "SlotEventType");
        if (crabCode is not null) form.Add(new StringContent(crabCode), "CrabCode");
        var image = new ByteArrayContent(Br15Scenario.Jpeg($"{slotCode}{slotEventType}{Guid.NewGuid():N}"));
        image.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(image, "Image", "box.jpg");
        return await farmer.PostAsync("/api/evidence", form);
    }

    private static Task<HttpResponseMessage> MoveAsync(HttpClient farmer, string crabCode, string slotCode, string? reason)
        => Br15Fixture.PostJson(farmer, $"/api/crab-units/{crabCode}/move", new { slotCode, reason });

    [Fact]
    public async Task R01_ApprovingEveryCrabKeepsEachOneInItsOwnBox()
    {
        var (set, farmer, weigher, _) = await HarvestingAsync(3);
        var before = await LinksAsync(set.Batch.BatchId);

        await ApproveAllAsync(weigher, set.CrabCodes);

        Assert.Equal(before, await LinksAsync(set.Batch.BatchId));
        await using (var db = f.OpenDb())
        {
            Assert.Equal("Selling", await db.Batches.Where(b => b.BatchId == set.Batch.BatchId).Select(b => b.Status).SingleAsync());
            Assert.All(await db.CrabUnits.Where(c => c.BatchId == set.Batch.BatchId).Select(c => c.InventoryStatus).ToListAsync(), s => Assert.Equal("Graded", s));
            // Cua chờ giao không còn là "hộp đang nuôi": thăm trại giữa vụ không bốc các hộp này (BR-233).
            var sample = await SiteVisitSample.ForAssignmentAsync(db, 1, set.Batch.BatchId, "Batch", null, null, "seed", CancellationToken.None);
            Assert.Empty(sample!.Required);
        }
        var boxes = await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{set.Batch.Code}/boxes"));
        var held = boxes.EnumerateArray().Where(b => b.GetProperty("crabCode").ValueKind == JsonValueKind.String).ToList();
        Assert.Equal(3, held.Count);
        Assert.All(held, b => Assert.Equal("Graded", b.GetProperty("crabStatus").GetString()));
        var layout = await Br15Fixture.Body(await farmer.GetAsync($"/api/boxes/layout?batchCode={set.Batch.Code}"));
        Assert.Equal(3, layout.GetProperty("items").EnumerateArray().Count(i => i.GetProperty("phase").GetString() == "Graded"));
        // Cua còn trong hộp thì ảnh hộp vẫn gửi được dù Lô đã chuyển sang bán.
        await Br15Fixture.Body(await UploadFarmPhotoAsync(farmer, set.Batch.Code, before[0].SlotCode));

        // §4.3: Lô Selling còn cua trong hộp vẫn nằm trong danh sách ghi nhật ký và ghi được.
        var careBatches = await Br15Fixture.Body(await farmer.GetAsync("/api/operators/me/production-batches"));
        var row = careBatches.GetProperty("items").EnumerateArray().Single(b => b.GetProperty("batchCode").GetString() == set.Batch.Code);
        Assert.True(row.GetProperty("canRecord").GetBoolean());
        Assert.Equal(3, row.GetProperty("aliveCount").GetInt32());
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{set.Batch.Code}/production-logs",
            new { ph = 8.0m, waterTempC = 28.5m, salinityPpt = 20.0m, feedKg = 0.2m, feedMode = "Actual", note = "Chăm sóc chờ bán" }));
    }

    [Fact]
    public async Task R03_AGradedCrabThatDiesBeforeDeliveryFreesOnlyItsOwnBox()
    {
        var (set, farmer, weigher, _) = await HarvestingAsync(2);
        await ApproveAllAsync(weigher, set.CrabCodes);
        var slot = (await LinksAsync(set.Batch.BatchId)).Single(l => l.CrabCode == set.CrabCodes[0]).SlotCode;

        var photo = await Br15Fixture.Body(await UploadFarmPhotoAsync(farmer, set.Batch.Code, slot, "Mortality", set.CrabCodes[0]));
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/crab-units/{set.CrabCodes[0]}/events",
            new { eventType = "Died", evidenceId = photo.GetProperty("id").GetInt64(), note = "Chết trước giờ giao" }));

        var links = await LinksAsync(set.Batch.BatchId);
        Assert.Equal("Died", links.Single(l => l.CrabCode == set.CrabCodes[0]).LeaveReason);
        Assert.Null(links.Single(l => l.CrabCode == set.CrabCodes[1]).LeftAt);
    }

    [Fact]
    public async Task R05_ACrabComingBackNeedsAFreeBoxAndAReasonAndDoesNotTakeOverItsOldOne()
    {
        var (set, farmer, weigher, _) = await HarvestingAsync(2);
        await ApproveAllAsync(weigher, set.CrabCodes);
        var (first, second) = (set.CrabCodes[0], set.CrabCodes[1]);
        var oldBox = (await LinksAsync(set.Batch.BatchId)).Single(l => l.CrabCode == first).SlotCode;
        // Con thứ nhất đã xuất trại; hộp cũ của nó được dùng cho con thứ hai (chuyển hộp để bảo trì), rồi khách trả lại.
        await using (var db = f.OpenDb())
        {
            var id = await db.CrabUnits.Where(c => c.CrabCode == first).Select(c => c.CrabUnitId).SingleAsync();
            await db.BoxAssignments.Where(a => a.CrabUnitId == id).ExecuteUpdateAsync(u => u
                .SetProperty(a => a.LeftAt, DateTimeOffset.UtcNow).SetProperty(a => a.LeaveReason, "Harvested"));
        }
        await Br15Fixture.Body(await MoveAsync(farmer, second, oldBox, "Bảo trì hộp"));

        Assert.Equal("holding.slot_occupied", await Br15Fixture.ErrorCode(await MoveAsync(farmer, first, oldBox, "Khách trả lại")));
        Assert.Equal("holding.rebox_reason_required", await Br15Fixture.ErrorCode(await MoveAsync(farmer, first, "0010", null)));
        await Br15Fixture.Body(await MoveAsync(farmer, first, "0010", "Khách trả lại"));

        var open = (await LinksAsync(set.Batch.BatchId)).Where(l => l.LeftAt is null).ToDictionary(l => l.CrabCode);
        Assert.Equal((oldBox, "Move"), (open[second].SlotCode, open[second].Reason));
        Assert.Equal(("0010", "Move"), (open[first].SlotCode, open[first].Reason));
        await using var check = f.OpenDb();
        // Nhận lại hay chuyển hộp không đổi trạng thái, hạng hay quyền bán.
        Assert.All(await check.CrabUnits.Where(c => c.BatchId == set.Batch.BatchId).Select(c => c.InventoryStatus).ToListAsync(), s => Assert.Equal("Graded", s));
        Assert.Equal(2, await check.GradeDecisions.CountAsync(d => d.BatchId == set.Batch.BatchId && d.IsCurrent && d.Status == "Approved"));
    }
}
