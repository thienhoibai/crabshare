using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Ghi bù nhật ký và hồ sơ mốc giữa vụ: ghi bù trước khi gửi thì mở được mốc, gửi rồi thì kỳ nhật ký đó khép lại.</summary>
public sealed partial class Wf04DisbursementM1M2Tests
{
    private static object LogFor(DateOnly day) => new { ph = 7.8m, waterTempC = 28.5m, salinityPpt = 20.0m, feedKg = 1.2m, note = "Ghi bù theo sổ tay của trại", logDate = day.ToString("yyyy-MM-dd") };

    private async Task<string[]> BackfillDaysAsync(HttpClient client, BatchCtx ctx) =>
        [.. (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/production-thresholds"))).GetProperty("backfillDays").EnumerateArray().Select(d => d.GetString()!)];

    private async Task RemoveLogsAsync(BatchCtx ctx, params DateOnly[] days)
    {
        await using var db = f.OpenDb();
        Assert.Equal(days.Length, await db.ProductionLogs.Where(l => l.BatchId == ctx.BatchId && days.Contains(l.LogDate)).ExecuteDeleteAsync());
    }

    /// <summary>Không có cảnh báo nào cho hai ngày thiếu.</summary>
    [Fact]
    public async Task TwoMissedDaysWithoutAnyAlertAreBackfilledAndThenTheMilestoneOpens()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        DateOnly first;
        await using (var db = f.OpenDb())
            first = (await db.ProductionLogs.Where(l => l.BatchId == ctx.BatchId).MinAsync(l => l.LogDate)).AddDays(2);
        var second = first.AddDays(1);
        await RemoveLogsAsync(ctx, first, second);
        await AssertM2BlockedAsync(ctx, "tranche.missing_logs", $"{first:dd/MM}, {second:dd/MM}");

        using var farmer = ctx.Farmer.Client(f);
        Assert.Equal([first.ToString("yyyy-MM-dd"), second.ToString("yyyy-MM-dd")], await BackfillDaysAsync(farmer, ctx));
        foreach (var day in new[] { first, second })
            Assert.True((await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{ctx.Code}/production-logs", LogFor(day)))).GetProperty("backfilled").GetBoolean());

        await RequestM2Async(ctx);
        Assert.Equal("Requested", (await M2Async(ctx)).GetProperty("status").GetString());
    }

    /// <summary>
    /// Gửi rồi mà mất một nhật ký trong kỳ thì Admin đối soát, hộ nuôi không ghi đè được. Yêu cầu gửi trước khi có hồ sơ chốt cũng khoá theo giờ gửi gốc.
    /// Ngày sau kỳ đã chốt vẫn ghi bù được khi Lô còn nuôi.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSubmittedJournalPeriodIsClosedToBackfillButLaterDaysAreNot(bool dossierKept)
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var trancheId = await RequestM2Async(ctx);
        DateOnly last;
        await using (var db = f.OpenDb())
        {
            last = await db.ProductionLogs.Where(l => l.BatchId == ctx.BatchId).MaxAsync(l => l.LogDate);
            if (!dossierKept) await db.TrancheDossiers.Where(d => d.PaymentRecordId == trancheId).ExecuteDeleteAsync();
        }
        // Ngày của mốc nửa chu kỳ không thuộc kỳ nhật ký; ngày liền trước là ngày cuối kỳ.
        var closed = last.AddDays(-1);
        await RemoveLogsAsync(ctx, closed, last);
        f.Clock.Advance(TimeSpan.FromDays(2));
        using var farmer = ctx.Farmer.Client(f);

        Assert.Equal([last.ToString("yyyy-MM-dd"), last.AddDays(1).ToString("yyyy-MM-dd")], await BackfillDaysAsync(farmer, ctx));
        var refused = await Br15Fixture.PostJson(farmer, $"/api/batches/{ctx.Code}/production-logs", LogFor(closed));
        Assert.Equal("production.backfill_not_allowed", await Br15Fixture.ErrorCode(refused));
        Assert.Contains("mốc giữa vụ", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{ctx.Code}/production-logs", LogFor(last)));
    }
}
