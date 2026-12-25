using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

/// <summary>Ghi bù nhật ký: quyền tính theo thời gian nuôi thật của Lô, không theo việc cảnh báo còn mở hay không.</summary>
public partial class ProductionLogTests
{
    private static Dictionary<string, object?> InputFor(string day) { var input = Input(); input["logDate"] = day; return input; }

    private static string[] BackfillDays(JsonElement source) => [.. source.GetProperty("backfillDays").EnumerateArray().Select(d => d.GetString()!)];

    private static async Task<string[]> BackfillDaysAsync(HttpClient client, Farm farm) => BackfillDays(await client.GetFromJsonAsync<JsonElement>(ThresholdPath(farm)));

    private Task<bool> AlreadyLogged(Farm farm, int offsetDays, string source = "Manual") => Db(async db =>
    {
        var now = DateTimeOffset.UtcNow;
        db.ProductionLogs.Add(new ProductionLog
        {
            BatchId = farm.BatchId, LogDate = DateOnly.Parse(VnDay(offsetDays), CultureInfo.InvariantCulture), Source = source, PlausibilityFlag = "Ok", ReceivedAt = now, CreatedAt = now,
        });
        await db.SaveChangesAsync();
        return true;
    });

    private Task<bool> SilenceAlertOn(Farm farm, int offsetDays, string status) => Db(async db =>
    {
        var raised = new DateTimeOffset(DateOnly.Parse(VnDay(offsetDays), CultureInfo.InvariantCulture).ToDateTime(new TimeOnly(18, 30)), TimeSpan.FromHours(7));
        db.Alerts.Add(new Alert
        {
            BatchId = farm.BatchId, AlertType = "DataSilence", Severity = "Medium", Message = "Chưa có nhật ký.", Status = status,
            RaisedAt = raised, AckDeadline = raised.AddHours(2), EscalatedAt = raised.AddHours(2), CreatedAt = raised, UpdatedAt = raised,
        });
        await db.SaveChangesAsync();
        return true;
    });

    /// <summary>
    /// Thả cua ba hôm trước, ngày thả đã ghi, hai ngày sau bỏ trống. Bộ quét không tạo cảnh báo thứ hai khi cảnh báo đầu còn mở (gộp),
    /// Admin có thể đã đóng, hoặc bộ quét không chạy tối đó.
    /// </summary>
    [Theory]
    [InlineData("Escalated")]
    [InlineData("Resolved")]
    [InlineData(null)]
    public async Task Two_missed_days_in_a_row_can_be_backfilled_whatever_happened_to_their_alert(string? alertStatus)
    {
        var farm = await Setup(); var staffId = await AddStaff(farm);
        using var owner = Client(farm.UserId); using var staff = Client(staffId);
        await AlreadyLogged(farm, -3);
        if (alertStatus is not null) await SilenceAlertOn(farm, -2, alertStatus);
        Assert.Equal([VnDay(-2), VnDay(-1)], await BackfillDaysAsync(owner, farm));

        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        foreach (var (client, person, day) in new[] { (owner, farm.UserId, VnDay(-2)), (staff, staffId, VnDay(-1)) })
        {
            using var response = await client.PostAsJsonAsync(Path(farm), InputFor(day));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var log = await response.Content.ReadFromJsonAsync<JsonElement>();
            // Dấu vết: ngày chăm sóc, giờ nhập thật, người nhập, dấu ghi bù.
            Assert.Equal(day, log.GetProperty("logDate").GetString());
            Assert.InRange(log.GetProperty("createdAt").GetDateTimeOffset(), before, DateTimeOffset.UtcNow.AddSeconds(1));
            Assert.Equal(person, log.GetProperty("recordedBy").GetInt64());
            Assert.True(log.GetProperty("backfilled").GetBoolean());
            var id = log.GetProperty("id").GetInt64();
            Assert.True(await Db(db => db.AuditLogs.AnyAsync(a => a.EntityType == "production_log" && a.EntityId == id && a.ActionType == "backfill" && a.ActorUserId == person)));
        }

        Assert.Empty(await BackfillDaysAsync(owner, farm));
        Assert.False(await Db(db => db.Alerts.AnyAsync(a => a.BatchId == farm.BatchId && a.Status != "Resolved")));
        await AssertChain();
    }

    [Fact]
    public async Task A_filled_day_cannot_be_backfilled_again_and_the_refusal_names_that_day()
    {
        var farm = await Setup(); using var client = Client(farm.UserId);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(farm), InputFor(VnDay(-1)))).StatusCode);

        var refused = await Error(await client.PostAsJsonAsync(Path(farm), InputFor(VnDay(-1))), HttpStatusCode.Conflict, "production.log_exists");

        Assert.Contains(DateOnly.Parse(VnDay(-1), CultureInfo.InvariantCulture).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), refused.GetProperty("detail").GetString());
        Assert.Equal(1, await Db(db => db.ProductionLogs.CountAsync(l => l.BatchId == farm.BatchId)));
    }

    [Fact]
    public async Task Two_people_backfilling_the_same_day_at_once_leave_one_log()
    {
        var farm = await Setup(); var staffId = await AddStaff(farm);
        using var owner = Client(farm.UserId); using var staff = Client(staffId);

        var replies = await Task.WhenAll(owner.PostAsJsonAsync(Path(farm), InputFor(VnDay(-1))), staff.PostAsJsonAsync(Path(farm), InputFor(VnDay(-1))));

        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created);
        await Error(Assert.Single(replies, r => r.StatusCode != HttpStatusCode.Created), HttpStatusCode.Conflict, "production.log_exists");
        Assert.Equal(1, await Db(db => db.ProductionLogs.CountAsync(l => l.BatchId == farm.BatchId)));
        foreach (var reply in replies) reply.Dispose();
    }

    [Fact]
    public async Task Todays_log_is_not_marked_as_backfill()
    {
        var farm = await Setup(); using var client = Client(farm.UserId);
        using var response = await client.PostAsJsonAsync(Path(farm), Input());
        var log = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(log.GetProperty("backfilled").GetBoolean());
        Assert.False((await client.GetFromJsonAsync<JsonElement>(Path(farm))).GetProperty("items")[0].GetProperty("backfilled").GetBoolean());
    }

    /// <summary>Số liệu phần mềm trại gửi không thay nhật ký chăm sóc: mốc giữa vụ chỉ tính bản ghi tay.</summary>
    [Fact]
    public async Task A_day_with_only_farm_software_readings_still_needs_a_care_log()
    {
        var farm = await Setup(); using var client = Client(farm.UserId);
        await AlreadyLogged(farm, -3); await AlreadyLogged(farm, -2); await AlreadyLogged(farm, -1, "FarmApi");

        Assert.Equal([VnDay(-1)], await BackfillDaysAsync(client, farm));
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(farm), InputFor(VnDay(-1)))).StatusCode);
    }

    [Fact]
    public async Task Missing_days_follow_the_vietnam_calendar_from_the_day_the_crabs_went_in()
    {
        var farm = await Setup();
        // 00:30 ngày 19/10 giờ Việt Nam, còn là 18/10 theo UTC.
        await Db(db => db.Batches.Where(b => b.BatchId == farm.BatchId)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.StockedAt, new DateTimeOffset(2026, 10, 18, 17, 30, 0, TimeSpan.Zero))));
        var clock = new Clock(new DateTimeOffset(2026, 10, 20, 16, 59, 59, TimeSpan.Zero));
        using var factory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var client = factory.CreateClient(); Authenticate(client, farm.UserId);

        Assert.Equal(["2026-10-19"], await BackfillDaysAsync(client, farm));
        var refused = await Error(await client.PostAsJsonAsync(Path(farm), InputFor("2026-10-18")), HttpStatusCode.UnprocessableEntity, "production.backfill_not_allowed");
        Assert.Contains("19/10/2026", refused.GetProperty("detail").GetString());

        clock.Now = clock.Now.AddSeconds(1);
        Assert.Equal(["2026-10-19", "2026-10-20"], await BackfillDaysAsync(client, farm));
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(farm), InputFor("2026-10-19"))).StatusCode);
    }

    [Fact]
    public async Task Each_lot_in_the_list_shows_its_own_missing_days_even_while_it_is_being_harvested()
    {
        var farm = await Setup(status: "Harvesting"); using var client = Client(farm.UserId);
        await AlreadyLogged(farm, -3); await AlreadyLogged(farm, -1);
        var second = "LOG-" + Guid.NewGuid().ToString("N")[..12];
        await Db(async db =>
        {
            var now = DateTimeOffset.UtcNow;
            db.Batches.Add(new Batch
            {
                BatchCode = second, OperatorId = farm.OperatorId, CrabType = "FatteningMudCrab", Title = "Log Test 2", Status = "InProduction", SeedQuantity = 100, ExpectedOutputKg = 50,
                CycleDays = 90, RestockCutoffDays = 10, MinViableCapital = 100, TargetCapital = 200, MaxCapital = 300, MinContribution = 10, OperatorSharePct = 5, FrozenStockCapMonths = 1,
                OfftakePreorderCapPct = 0, OfftakeDepositPct = 10, StockedAt = now.AddDays(-1), CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
            return true;
        });

        var lots = (await client.GetFromJsonAsync<JsonElement>("/api/operators/me/production-batches")).GetProperty("items").EnumerateArray()
            .ToDictionary(b => b.GetProperty("batchCode").GetString()!, BackfillDays);

        Assert.Equal([VnDay(-2)], lots[farm.Code]);
        Assert.Equal([VnDay(-1)], lots[second]);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(farm), InputFor(VnDay(-2)))).StatusCode);
    }

    /// <summary>Hết giai đoạn ghi nhật ký thì không ghi bù nữa; ngày thiếu đi theo đường giải trình của mốc giữa vụ.</summary>
    [Theory]
    [InlineData("Selling")]
    [InlineData("AwaitingSettlement")]
    public async Task A_lot_past_harvest_offers_no_backfill_and_points_to_the_mid_cycle_explanation(string status)
    {
        var farm = await Setup(configure: false, status: status); using var client = Client(farm.UserId);

        Assert.Empty(await BackfillDaysAsync(client, farm));
        var refused = await Error(await client.PostAsJsonAsync(Path(farm), InputFor(VnDay(-1))), HttpStatusCode.UnprocessableEntity, "production.invalid_state");
        Assert.Contains("mốc giữa vụ", refused.GetProperty("detail").GetString());
    }
}
