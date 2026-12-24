using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Lịch thu hoạch của Lô lưu nuôi: chặn thu hoạch quá sớm, bắt lý do và ảnh khi sớm, gia hạn do Admin duyệt, nhắc và báo khi quá hạn.</summary>
[Trait("Category", "Database")]
public sealed class HarvestScheduleTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private static DateOnly Today => HoldingRules.VnDay(DateTimeOffset.UtcNow);

    /// <summary>Đặt lại đợt lưu nuôi: đã nuôi <paramref name="daysAgo"/> ngày, đến hạn sau <paramref name="dueInDays"/> ngày (âm là đã quá hạn).</summary>
    private async Task<(short Min, short Max)> ScheduleAsync(long batchId, int daysAgo, int dueInDays)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        await db.HoldingOperations.Where(h => h.BatchId == batchId).ExecuteUpdateAsync(s => s
            .SetProperty(h => h.StockedAt, now.AddDays(-daysAgo))
            .SetProperty(h => h.ExpectedEndDate, Today.AddDays(dueInDays)));
        var crabType = await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.CrabType).SingleAsync();
        return HoldingRules.DayBounds(crabType);
    }

    private async Task<long> PhotoAsync(long batchId)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var slotId = await db.BoxAssignments.Where(a => a.BatchId == batchId).Select(a => a.SlotId).FirstAsync();
        var ev = new Evidence
        {
            BatchId = batchId, SlotId = slotId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), CapturedAt = now, ReceivedAt = now, Source = "InAppCapture",
            ReviewStatus = "Accepted", CreatedAt = now,
        };
        db.Evidences.Add(ev);
        await db.SaveChangesAsync();
        return ev.EvidenceRecordId;
    }

    [Fact]
    public async Task Harvest_before_the_minimum_holding_days_is_blocked()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var (min, _) = await ScheduleAsync(set.Batch.BatchId, 2, 20);
        using var farmer = set.Batch.Farmer.Client(f);

        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        var res = await Br15Fixture.PostJson(farmer, $"/api/batches/{set.Batch.Code}/start-harvest", new { reasonCode = "SizeReached" });
        Assert.Equal("harvest.too_early", await Br15Fixture.ErrorCode(res));

        var window = await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{set.Batch.Code}/harvest-window"));
        Assert.True(window.GetProperty("tooEarly").GetBoolean());
        Assert.Equal(min, window.GetProperty("minDays").GetInt16());
    }

    [Fact]
    public async Task Harvest_much_earlier_than_due_needs_a_reason_and_a_photo_and_is_recorded()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var (min, _) = await ScheduleAsync(set.Batch.BatchId, 0, 10);
        await ScheduleAsync(set.Batch.BatchId, min + 1, 10);
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        var url = $"/api/batches/{set.Batch.Code}/start-harvest";

        Assert.Equal("harvest.early_reason_required", await Br15Fixture.ErrorCode(await farmer.PostAsync(url, null)));
        Assert.Equal("harvest.early_note_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, url, new { reasonCode = "Other" })));
        Assert.Equal("harvest.early_photo_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, url, new { reasonCode = "SizeReached" })));

        var photo = await PhotoAsync(set.Batch.BatchId);
        var ok = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, url, new { reasonCode = "Disease", reasonNote = "Vài con lờ đờ", evidenceId = photo }));
        Assert.Equal("Harvesting", ok.GetProperty("status").GetString());

        await using var db = f.OpenDb();
        var row = await db.HoldingScheduleChanges.SingleAsync(c => c.BatchId == set.Batch.BatchId && c.Kind == "EarlyHarvest");
        Assert.Equal(10, row.Days);
        Assert.Equal("Disease", row.ReasonCode);
        Assert.Equal(photo, row.EvidenceId);
    }

    [Fact]
    public async Task Harvest_within_the_tolerance_needs_no_reason()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var (min, _) = await ScheduleAsync(set.Batch.BatchId, 0, 0);
        await ScheduleAsync(set.Batch.BatchId, min + 5, 2);
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        var ok = await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        Assert.Equal("Harvesting", ok.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Operator_requests_one_extension_and_admin_approval_moves_the_due_date()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var (_, max) = await ScheduleAsync(set.Batch.BatchId, 0, 0);
        // Đã nuôi max − 10 ngày và đến hạn hôm nay: còn tối đa 10 ngày để gia hạn.
        await ScheduleAsync(set.Batch.BatchId, max - 10, 0);
        using var farmer = set.Batch.Farmer.Client(f);
        var url = $"/api/batches/{set.Batch.Code}/holding/extension";

        Assert.Equal("holding.extension_too_long", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, url, new { days = 12, reasonCode = "Undersized" })));
        Assert.Equal("holding.extension_note_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, url, new { days = 5, reasonCode = "Other" })));
        var pending = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, url, new { days = 5, reasonCode = "Undersized", reasonNote = "Mai còn mềm" }));
        Assert.Equal("Pending", pending.GetProperty("status").GetString());
        Assert.Equal("holding.extension_exists", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, url, new { days = 2, reasonCode = "Molting" })));

        var id = pending.GetProperty("id").GetInt64();
        using var admin = f.Admin();
        var list = await Br15Fixture.Body(await admin.GetAsync("/api/admin/holding-extensions?status=Pending&pageSize=100"));
        Assert.Contains(list.GetProperty("items").EnumerateArray(), e => e.GetProperty("id").GetInt64() == id);
        Assert.Equal("holding.extension_reject_note", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(admin, $"/api/admin/holding-extensions/{id}/decision", new { approve = false })));
        var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/holding-extensions/{id}/decision", new { approve = true, note = "Đồng ý" }));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());

        var window = await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{set.Batch.Code}/harvest-window"));
        Assert.Equal(Today.AddDays(5).ToString("yyyy-MM-dd"), window.GetProperty("dueDate").GetString());
        Assert.Equal(5, window.GetProperty("daysToDue").GetInt32());
        Assert.False(window.GetProperty("canRequestExtension").GetBoolean());
        Assert.Equal("holding.extension_exists", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, url, new { days = 1, reasonCode = "Molting" })));
        // Khách (không thuộc trại) thấy thông báo dời ngày, không thấy số liệu vận hành.
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f);
        var notice = await Br15Fixture.Body(await buyer.GetAsync($"/api/batches/{set.Batch.Code}/harvest-notice"));
        Assert.Equal("Extended", notice.GetProperty("kind").GetString());
        Assert.Equal(5, notice.GetProperty("days").GetInt32());
        Assert.Equal(Today.AddDays(5).ToString("yyyy-MM-dd"), notice.GetProperty("dueDate").GetString());
    }

    [Fact]
    public async Task Overdue_batch_gets_daily_alerts_and_is_escalated_once()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var (min, _) = await ScheduleAsync(set.Batch.BatchId, 0, 0);
        await ScheduleAsync(set.Batch.BatchId, min + 5, -5);

        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<HarvestScheduleService>().RunAsync(CancellationToken.None);
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<HarvestScheduleService>().RunAsync(CancellationToken.None);

        await using var db = f.OpenDb();
        var kinds = await db.HoldingScheduleChanges.Where(c => c.BatchId == set.Batch.BatchId).Select(c => c.Kind).ToListAsync();
        Assert.Equal(1, kinds.Count(k => k == "OverdueNotice"));
        Assert.Equal(1, kinds.Count(k => k == "OverdueEscalated"));
        var alert = await db.Alerts.SingleAsync(a => a.BatchId == set.Batch.BatchId && a.AlertType == "HarvestOverdue");
        Assert.Equal("High", alert.Severity);
        Assert.Contains("quá hạn thu hoạch 5 ngày", alert.Message);
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f);
        var notice = await Br15Fixture.Body(await buyer.GetAsync($"/api/batches/{set.Batch.Code}/harvest-notice"));
        Assert.Equal("Overdue", notice.GetProperty("kind").GetString());
        Assert.Equal(5, notice.GetProperty("days").GetInt32());
    }

    [Fact]
    public async Task Running_costs_on_overdue_days_are_not_charged_to_the_batch()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var (min, _) = await ScheduleAsync(set.Batch.BatchId, 0, 0);
        await ScheduleAsync(set.Batch.BatchId, min + 5, -5);
        await using (var db = f.OpenDb())
        {
            var items = await db.StandardCostItems
                .Where(i => db.StandardCostVersions.Any(v => v.CostRecordId == i.CostVersionId && v.BatchId == set.Batch.BatchId))
                .GroupBy(i => i.Category).Select(g => new { Category = g.Key, Id = g.Min(i => i.CostRecordId) }).ToDictionaryAsync(x => x.Category, x => x.Id);
            var now = DateTimeOffset.UtcNow;
            CostActual Cost(string category, long amount, int dayOffset) => new()
            {
                BatchId = set.Batch.BatchId, CostItemId = items[category], Amount = amount, DocumentRef = "HD-TEST",
                IncurredOn = Today.AddDays(dayOffset), RecordedBy = f.AdminId, RecordedAt = now,
            };
            db.CostActuals.AddRange(
                Cost("Feed", 70_000, -6),             // trước hạn: lô chịu
                Cost("Feed", 100_000, -2),            // quá hạn: người nuôi chịu
                Cost("Utilities", 50_000, 0),         // quá hạn: người nuôi chịu
                Cost("Seed", 300_000, -2));           // không phải chi phí vận hành hằng ngày
            await db.SaveChangesAsync();
        }

        using var scope = f.Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var batch = await sp.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>().Batches.SingleAsync(b => b.BatchId == set.Batch.BatchId);
        var (days, cost) = await sp.GetRequiredService<SettlementService>().OverdueCostAsync(batch, CancellationToken.None);
        Assert.Equal(5, days);
        Assert.Equal(150_000, cost);
    }
}
