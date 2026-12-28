using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Tests.Br15;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

/// <summary>Giới hạn góp vốn mỗi người được tính và khoá lúc Admin duyệt Lô.</summary>
[Trait("Category", "Database")]
public sealed class FundingPolicyDatabaseTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    /// <summary>Chi phí chuẩn đúng <paramref name="perCrab"/> đồng mỗi con: vốn mục tiêu = số con × perCrab, vốn tối thiểu mở Lô = 80% số con.</summary>
    private static object CostPlan(int crabs, long perCrab) => new
    {
        items = new object[]
        {
            new { category = "Seed", description = "Cua giống", quantity = (decimal)crabs, unit = "con", unitPrice = perCrab / 2 },
            new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "gói", unitPrice = crabs * perCrab / 5, basis = "Khoán thức ăn tươi trọn vụ theo hợp đồng cung ứng" },
            new { category = "Utilities", description = "Điện nước", quantity = 1m, unit = "gói", unitPrice = crabs * perCrab / 10, basis = "Khoán điện bơm, lọc sinh học và xử lý nước RAS trọn vụ" },
            new { category = "Labour", description = "Nhân công", quantity = 1m, unit = "gói", unitPrice = crabs * perCrab / 10 },
            new { category = "MortalityReserve", description = "Dự phòng hao hụt", quantity = 1m, unit = "gói", unitPrice = crabs * perCrab / 10 },
        },
    };

    private async Task<string> PendingBatchAsync(int crabs, long perCrab = 500_000)
    {
        var farmer = await f.CreateFarmerAsync();
        var code = await DraftBatchAsync(farmer, crabs, perCrab);
        using var client = farmer.Client(f);
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        return code;
    }

    private async Task<string> DraftBatchAsync(Br15Fixture.Farmer farmer, int crabs, long perCrab)
    {
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: crabs)));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(crabs, perCrab), Br15Fixture.Json));
        return code;
    }

    private async Task<HttpResponseMessage> ApproveAsync(string code)
    {
        using var admin = f.Admin();
        return await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1), fundingDeadline = DateTimeOffset.UtcNow.AddDays(10),
        });
    }

    private async Task<Batch> BatchAsync(string code)
    {
        await using var db = f.OpenDb();
        return await db.Batches.AsNoTracking().SingleAsync(b => b.BatchCode == code);
    }

    [Fact]
    public async Task Approving_a_batch_freezes_limits()
    {
        var code = await PendingBatchAsync(40);
        await Br15Fixture.Body(await ApproveAsync(code));
        var approved = await BatchAsync(code);
        Assert.Equal(20_000_000m, approved.TargetCapital);
        Assert.Equal(16_000_000m, approved.MinViableCapital);
        Assert.Equal(2_000_000m, approved.MinContribution);
        Assert.Equal(8_000_000m, approved.MaxInvestorContribution);
        Assert.Equal(FundingPolicy.Version, approved.FundingPolicyVersion);

        // Admin đổi tham số sau khi duyệt: Lô đã duyệt giữ nguyên mức cũ.
        await SetLimitParametersAsync(maxInvestors: 4, maxPct: 30);
        try
        {
            using var anon = f.Factory.CreateClient();
            var detail = await Br15Fixture.Body(await anon.GetAsync($"/api/batches/{code}"));
            var later = await BatchAsync(code);
            Assert.Equal(2_000_000, detail.GetProperty("minContribution").GetInt64());
            Assert.Equal(8_000_000m, later.MaxInvestorContribution);
        }
        finally
        {
            // Tham số chỉ thêm được, không xoá: trả về giá trị cũ cho các ca dùng chung CSDL.
            await SetLimitParametersAsync(maxInvestors: 10, maxPct: 40);
        }
    }

    private async Task SetLimitParametersAsync(int maxInvestors, int maxPct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        db.PlatformParameters.AddRange(
            new PlatformParameter { ParamKey = ParamKeys.MaxInvestorsPerBatch, Value = maxInvestors, EffectiveFrom = now, CreatedAt = now },
            new PlatformParameter { ParamKey = ParamKeys.MaxInvestorPct, Value = maxPct, EffectiveFrom = now, CreatedAt = now });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Batch_that_cannot_be_split_is_not_submitted()
    {
        // Vốn mục tiêu 2 triệu: trần 40% là 800.000, thấp hơn mức thấp nhất 1 triệu.
        var farmer = await f.CreateFarmerAsync();
        var code = await DraftBatchAsync(farmer, 10, 200_000);
        using var client = farmer.Client(f);

        var response = await client.PostAsync($"/api/batches/{code}/submit", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("batch.investor_limits_unreachable", await Br15Fixture.ErrorCode(response));
        Assert.Equal("Draft", (await BatchAsync(code)).Status);

        // Tăng lên 2,5 triệu thì mức thấp nhất bằng mức cao nhất (1 triệu): gửi được.
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(10, 250_000), Br15Fixture.Json));
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        Assert.Equal("PendingApproval", (await BatchAsync(code)).Status);
    }

    /// <summary>Lô đã gửi rồi mới không còn chia được (gửi trước khi có bước chặn lúc gửi, hoặc Admin đổi tham số): lúc duyệt vẫn chặn.</summary>
    [Theory]
    [InlineData(10, 250_000, 1_900_000)]     // nửa vốn tối thiểu mở Lô thấp hơn mức thấp nhất 1 triệu
    [InlineData(40, 500_000, 3_000_000)]     // vốn tối thiểu mở Lô chỉ 15% vốn mục tiêu 20 triệu: nửa của nó thấp hơn 2 triệu
    public async Task Batch_that_cannot_be_split_is_not_approved(int crabs, long perCrab, int minViable)
    {
        var code = await PendingBatchAsync(crabs, perCrab);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.MinViableCapital, (decimal)minViable));

        var response = await ApproveAsync(code);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("batch.investor_limits_unreachable", await Br15Fixture.ErrorCode(response));
        var batch = await BatchAsync(code);
        Assert.Equal("PendingApproval", batch.Status);
        Assert.Null(batch.FundingPolicyVersion);
        Assert.Null(batch.MaxInvestorContribution);
    }

    // ---------- Giữ chỗ ----------

    /// <summary>Lô 20 triệu đã duyệt, đang gọi vốn: mỗi người 2 đến 8 triệu. <paramref name="legacy"/>: đưa về quy tắc cũ, vẫn góp ít nhất 2 triệu.</summary>
    private async Task<Batch> OpenBatchAsync(bool legacy = false)
    {
        var code = await PendingBatchAsync(40);
        await Br15Fixture.Body(await ApproveAsync(code));
        if (legacy)
        {
            await using var db = f.OpenDb();
            await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.FundingPolicyVersion, (int?)null).SetProperty(b => b.MaxInvestorContribution, (decimal?)null));
        }
        return await BatchAsync(code);
    }

    /// <summary>Đổi vốn mục tiêu của Lô đã duyệt sang số lẻ đồng và tính lại mức góp như lúc duyệt.</summary>
    private async Task<Batch> RetargetAsync(Batch batch, long target, long minViable)
    {
        var (min, max) = FundingPolicy.Limits(target, minViable, 1_000_000, 10, 40m);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.TargetCapital, (decimal)target).SetProperty(b => b.MaxCapital, (decimal)target)
                .SetProperty(b => b.MinViableCapital, (decimal)minViable).SetProperty(b => b.MinContribution, (decimal)min)
                .SetProperty(b => b.MaxInvestorContribution, (decimal)max));
        return await BatchAsync(batch.BatchCode);
    }

    /// <summary>Nhà đầu tư đủ điều kiện góp vốn. Mọi ca tạo người góp qua đúng hàm này.</summary>
    private Task<(long UserId, HttpClient Client)> InvestorAsync() => Br15Scenario.FundingInvestorAsync(f);

    private static Task<HttpResponseMessage> ReserveAsync(HttpClient client, Batch batch, object body)
        => client.PostAsJsonAsync($"/api/batches/{batch.BatchCode}/contributions", body);

    private static Task<HttpResponseMessage> ReserveAsync(HttpClient client, Batch batch, long amount)
        => ReserveAsync(client, batch, new { amount });

    private static async Task<JsonElement> ReservedAsync(HttpResponseMessage response)
    {
        var body = await Br15Fixture.Body(response);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return body;
    }

    /// <summary>Kiểm mã lỗi 422 và trả về câu báo cho người dùng.</summary>
    private static async Task<string> RejectedAsync(HttpResponseMessage response, string code)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        return body.RootElement.GetProperty("detail").GetString()!;
    }

    private static async Task<JsonElement> FundingViewAsync(HttpClient client, Batch batch)
        => await Br15Fixture.Body(await client.GetAsync($"/api/funding/batches/{batch.BatchCode}"));

    /// <summary>Giờ trong câu báo làm tròn lên phút: quay lại đúng giờ đó thì phải được nhận.</summary>
    private static string Time(DateTimeOffset at)
    {
        var minute = at.AddTicks(-(at.Ticks % TimeSpan.TicksPerMinute));
        if (minute < at) minute = minute.AddMinutes(1);
        return minute.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm 'ngày' dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Below_the_minimum_is_rejected()
    {
        var batch = await OpenBatchAsync();
        var (_, client) = await InvestorAsync();

        await RejectedAsync(await ReserveAsync(client, batch, 1_999_999), "funding.below_min_contribution");
    }

    [Fact]
    public async Task One_investor_cannot_pass_the_cap_across_contributions()
    {
        var batch = await OpenBatchAsync();
        var (userId, client) = await InvestorAsync();
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 5_000_000, userId);

        var view = await FundingViewAsync(client, batch);
        Assert.Equal(8_000_000, view.GetProperty("maxPerInvestor").GetInt64());
        Assert.Equal(2_000_000, view.GetProperty("myMin").GetInt64());
        Assert.Equal(3_000_000, view.GetProperty("myMax").GetInt64());
        Assert.Equal(JsonValueKind.Null, view.GetProperty("amountBlock").ValueKind);
        Assert.Equal(JsonValueKind.Null, view.GetProperty("waitUntil").ValueKind);
        Assert.True(view.GetProperty("signFirst").GetBoolean());

        var message = await RejectedAsync(await ReserveAsync(client, batch, 3_000_001), "funding.over_investor_limit");
        Assert.Contains("3.000.000 đ", message);
        await ReservedAsync(await ReserveAsync(client, batch, 3_000_000));
    }

    [Fact]
    public async Task Investor_whose_remaining_cap_is_below_the_minimum_is_blocked()
    {
        var batch = await OpenBatchAsync();
        var (userId, client) = await InvestorAsync();
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 7_000_000, userId);

        Assert.Equal("InvestorLimit", (await FundingViewAsync(client, batch)).GetProperty("amountBlock").GetString());
        var message = await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.over_investor_limit");
        Assert.Contains("1.000.000 đ", message);
    }

    [Fact]
    public async Task Last_remainder_must_be_taken_exactly()
    {
        var batch = await OpenBatchAsync();
        foreach (var amount in new long[] { 8_000_000, 8_000_000, 2_500_000 })
            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, amount);
        var (_, client) = await InvestorAsync();

        var view = await FundingViewAsync(client, batch);
        Assert.Equal(1_500_000, view.GetProperty("myMin").GetInt64());
        Assert.Equal(1_500_000, view.GetProperty("myMax").GetInt64());

        var message = await RejectedAsync(await ReserveAsync(client, batch, 1_000_000), "funding.must_take_remainder");
        Assert.Contains("1.500.000 đ", message);
        await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.must_take_remainder");
        await ReservedAsync(await ReserveAsync(client, batch, 1_500_000));
    }

    /// <summary>Góp xong mà phần còn lại nhỏ hơn mức thấp nhất: Lô cũ từ chối, Lô mới nhận và người góp cuối lấy đúng phần lẻ đó.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Leaving_less_than_the_minimum_is_refused_only_on_a_legacy_batch(bool legacy)
    {
        var batch = await OpenBatchAsync(legacy);
        foreach (var amount in new long[] { 8_000_000, 8_000_000 })
            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, amount);
        var (_, client) = await InvestorAsync();

        // Còn 4 triệu, góp ít nhất 2 triệu: góp 2,5 triệu để lại 1,5 triệu.
        var partial = await ReserveAsync(client, batch, 2_500_000);
        if (legacy)
        {
            Assert.Contains("Góp tối đa 2.000.000 đ, hoặc góp đủ 4.000.000 đ", await RejectedAsync(partial, "funding.remainder_below_min"));
            return;
        }
        var id = (await ReservedAsync(partial)).GetProperty("contributionId").GetInt64();
        await using (var db = f.OpenDb())
            await db.Contributions.Where(c => c.ContributionId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "Confirmed").SetProperty(c => c.ConfirmedAt, DateTimeOffset.UtcNow));

        var (_, last) = await InvestorAsync();
        await RejectedAsync(await ReserveAsync(last, batch, 1_000_000), "funding.must_take_remainder");
        await ReservedAsync(await ReserveAsync(last, batch, 1_500_000));
    }

    [Fact]
    public async Task Amount_above_what_the_batch_still_takes_is_over_max_capital()
    {
        var batch = await OpenBatchAsync();
        foreach (var amount in new long[] { 8_000_000, 8_000_000 })
            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, amount);
        var (_, client) = await InvestorAsync();

        await RejectedAsync(await ReserveAsync(client, batch, 4_000_001), "funding.over_max_capital");

        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 4_000_000);
        Assert.Equal("Full", (await FundingViewAsync(client, batch)).GetProperty("amountBlock").GetString());
        await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.over_max_capital");
    }

    [Fact]
    public async Task Space_taken_by_holds_asks_to_wait_until_the_first_hold_ends()
    {
        var batch = await OpenBatchAsync();
        foreach (var amount in new long[] { 8_000_000, 2_000_000 })
            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, amount);
        var first = await ReservedAsync(await ReserveAsync((await InvestorAsync()).Client, batch, 5_000_000));
        await ReservedAsync(await ReserveAsync((await InvestorAsync()).Client, batch, 4_000_000));
        var (_, client) = await InvestorAsync();
        var until = first.GetProperty("expiresAt").GetDateTimeOffset();

        var view = await FundingViewAsync(client, batch);
        Assert.Equal("WaitingForHolds", view.GetProperty("amountBlock").GetString());
        Assert.Equal(until, view.GetProperty("waitUntil").GetDateTimeOffset());

        var message = await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.waiting_for_holds");
        Assert.Equal($"Phần còn trống của lô đang được người khác giữ chỗ. Thử lại sau {Time(until)}.", message);
    }

    /// <summary>Khoản đã trả tiền giữ chỗ tới hạn gọi vốn, nhưng được quyết định sớm hơn: lúc người nuôi hết hạn ký. Người đến sau được hẹn
    /// đúng giờ gần nhất còn ở phía trước, và được biết là đang chờ chữ ký khi mọi khoản chắn chỗ đều đã trả tiền.</summary>
    /// <param name="paidAgoA">Khoản A trả tiền cách đây mấy giờ; null là chưa trả, hết giữ chỗ sau 30 phút.</param>
    /// <param name="waitFor">Khoản quyết định giờ hẹn; null là không còn giờ nào ở phía trước.</param>
    [Theory]
    [InlineData(3d, 1d, "A", "WaitingForSignatures")]
    [InlineData(30d, 1d, "B", "WaitingForSignatures")]
    [InlineData(30d, 26d, null, "WaitingForSignatures")]
    [InlineData(3d, null, "B", "WaitingForHolds")]
    [InlineData(30d, null, "B", "WaitingForHolds")]
    [InlineData(23.8d, null, "A", "WaitingForHolds")]
    public async Task Space_taken_by_paid_holds_asks_to_wait_for_the_operators_signature(double paidAgoA, double? paidAgoB, string? waitFor, string block)
    {
        var batch = await OpenBatchAsync();
        foreach (var amount in new long[] { 8_000_000, 2_000_000 })
            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, amount);
        var a = await HeldSinceAsync(batch, 5_000_000, paidAgoA);
        var b = await HeldSinceAsync(batch, 4_000_000, paidAgoB);
        var (_, client) = await InvestorAsync();
        DateTimeOffset? until = waitFor switch { "A" => a, "B" => b, _ => null };

        var view = await FundingViewAsync(client, batch);
        Assert.Equal(block, view.GetProperty("amountBlock").GetString());
        if (until is { } at) Assert.Equal(at, view.GetProperty("waitUntil").GetDateTimeOffset());
        else Assert.Equal(JsonValueKind.Null, view.GetProperty("waitUntil").ValueKind);

        var message = await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.waiting_for_holds");
        Assert.Equal(block == "WaitingForHolds"
            ? $"Phần còn trống của lô đang được người khác giữ chỗ. Thử lại sau {Time(until!.Value)}."
            : "Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước." + (until is { } time ? $" Xem lại sau {Time(time)}." : ""), message);
    }

    /// <summary>Một người khác giữ chỗ, đã trả tiền <paramref name="paidHoursAgo"/> giờ trước (null: chưa trả). Trả về lúc khoản đó nhả chỗ hoặc hết hạn ký.</summary>
    private async Task<DateTimeOffset> HeldSinceAsync(Batch batch, long amount, double? paidHoursAgo)
    {
        var held = await ReservedAsync(await ReserveAsync((await InvestorAsync()).Client, batch, amount));
        if (paidHoursAgo is not { } hours) return held.GetProperty("expiresAt").GetDateTimeOffset();
        var id = held.GetProperty("contributionId").GetInt64();
        await using var db = f.OpenDb();
        // Tiền về thì khoản giữ chỗ được kéo tới hạn gọi vốn (ContributionPaymentHandler)
        await db.Contributions.Where(c => c.ContributionId == id).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.PaidAt, DateTimeOffset.UtcNow.AddHours(-hours)).SetProperty(c => c.ExpiresAt, batch.FundingDeadline!.Value));
        return (await db.Contributions.Where(c => c.ContributionId == id).Select(c => c.PaidAt).SingleAsync())!.Value.AddHours(24);
    }

    [Fact]
    public async Task Twelve_investors_holding_at_once_leave_exactly_ten_holds()
    {
        var batch = await OpenBatchAsync();
        var clients = new List<HttpClient>();
        for (var i = 0; i < 12; i++) clients.Add((await InvestorAsync()).Client);

        var responses = await Task.WhenAll(clients.Select(c => ReserveAsync(c, batch, 2_000_000)));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var rejected in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
            await RejectedAsync(rejected, "funding.waiting_for_holds");
        await using var db = f.OpenDb();
        Assert.Equal(20_000_000m, await db.Contributions.Where(c => c.BatchId == batch.BatchId).SumAsync(c => c.Amount));
    }

    [Theory]
    [InlineData(20_000_005, 16_000_004, 40, 8_000_002)]
    [InlineData(20_000_005, 16_000_004, 10, 2_000_001)]
    [InlineData(20_000_001, 16_000_001, 10, 2_000_001)]   // 10% = 2.000.000, thiếu 1 đồng so với mức thấp nhất
    [InlineData(20_000_003, 14_000_001, 35, 7_000_000)]   // 35% = 7.000.001, dư 1 đồng so với mức cao nhất
    public async Task Percentage_off_by_one_dong_takes_the_limit(long target, long minViable, int pct, long amount)
    {
        var batch = await RetargetAsync(await OpenBatchAsync(), target, minViable);
        var (_, client) = await InvestorAsync();

        var reserved = await ReservedAsync(await ReserveAsync(client, batch, new { pct }));

        Assert.Equal(amount, reserved.GetProperty("amount").GetInt64());
    }

    [Fact]
    public async Task Legacy_batch_keeps_the_old_rules()
    {
        var batch = await OpenBatchAsync();
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.FundingPolicyVersion, (int?)null).SetProperty(b => b.MaxInvestorContribution, (decimal?)null)
                .SetProperty(b => b.MinContribution, 1_000_000m));
        var (_, client) = await InvestorAsync();

        var view = await FundingViewAsync(client, batch);
        Assert.Equal(1_000_000, view.GetProperty("myMin").GetInt64());
        Assert.Equal(20_000_000, view.GetProperty("myMax").GetInt64());
        foreach (var name in new[] { "maxPerInvestor", "amountBlock", "waitUntil" })
            Assert.Equal(JsonValueKind.Null, view.GetProperty(name).ValueKind);
        Assert.False(view.GetProperty("signFirst").GetBoolean());

        var reserved = await ReservedAsync(await ReserveAsync(client, batch, new { pct = 90 }));
        Assert.Equal(18_000_000, reserved.GetProperty("amount").GetInt64());
    }

    [Fact]
    public async Task Investor_verified_without_an_id_number_can_only_join_legacy_batches()
    {
        var batch = await OpenBatchAsync();
        var (userId, client) = await InvestorAsync();
        Assert.True((await FundingViewAsync(client, batch)).GetProperty("me").GetProperty("kycVerified").GetBoolean());
        await using (var db = f.OpenDb())
            await db.Investors.Where(i => i.UserId == userId).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.IdNumberDigest, (string?)null).SetProperty(i => i.IdNumberLast4, (string?)null));

        Assert.False((await FundingViewAsync(client, batch)).GetProperty("me").GetProperty("kycVerified").GetBoolean());
        await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.kyc_required");

        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.FundingPolicyVersion, (int?)null).SetProperty(b => b.MaxInvestorContribution, (decimal?)null));
        Assert.True((await FundingViewAsync(client, batch)).GetProperty("me").GetProperty("kycVerified").GetBoolean());
        await ReservedAsync(await ReserveAsync(client, batch, 2_000_000));
    }

    // ---------- Giữ chỗ rồi bỏ ----------

    private async Task<long> HoldAsync(HttpClient client, Batch batch)
        => (await ReservedAsync(await ReserveAsync(client, batch, 2_000_000))).GetProperty("contributionId").GetInt64();

    /// <summary>Giữ chỗ, coi như đã giữ được <paramref name="held"/> rồi huỷ qua API.</summary>
    private async Task HoldAndCancelAsync(HttpClient client, Batch batch, TimeSpan held)
    {
        var id = await HoldAsync(client, batch);
        await using (var db = f.OpenDb())
        {
            var row = await db.Contributions.SingleAsync(c => c.ContributionId == id);
            row.ReservedAt -= held;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/contributions/{id}")).StatusCode);
    }

    /// <summary>Lùi cả lúc giữ và lúc hết hạn của mọi khoản người này có ở Lô.</summary>
    private async Task AgeAsync(Batch batch, long investorId, TimeSpan by, long? only = null)
    {
        await using var db = f.OpenDb();
        foreach (var row in await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.InvestorId == investorId
                     && (only == null || c.ContributionId == only)).ToListAsync())
        {
            row.ReservedAt -= by;
            row.ExpiresAt -= by;
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Third_abandoned_hold_blocks_for_24_hours()
    {
        var batch = await OpenBatchAsync();
        var (userId, client) = await InvestorAsync();
        await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));
        await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));
        // Lần thứ ba: hết giờ mà job chưa kịp đổi trạng thái, khoản vẫn mang chữ Reserved.
        await AgeAsync(batch, userId, TimeSpan.FromMinutes(40), only: await HoldAsync(client, batch));

        var message = await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.too_many_abandoned_holds");
        Assert.Contains(Time((await LastEndAsync(batch, userId)).AddHours(24)), message);
        await ReservedAsync(await ReserveAsync(client, await OpenBatchAsync(), 2_000_000));   // Lô khác không ảnh hưởng.

        // Còn 2 phút nữa mới đủ 24 giờ: vẫn chưa được.
        await AgeAsync(batch, userId, await LastEndAsync(batch, userId) - DateTimeOffset.UtcNow.AddHours(-24).AddMinutes(2));
        await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.too_many_abandoned_holds");

        // Qua 24 giờ thì giữ chỗ lại được, nhưng bỏ thêm một lần nữa là phải chờ lại từ đầu.
        await AgeAsync(batch, userId, TimeSpan.FromMinutes(3));
        await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));
        message = await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), "funding.too_many_abandoned_holds");
        Assert.Contains(Time((await LastEndAsync(batch, userId)).AddHours(24)), message);
    }

    private async Task<DateTimeOffset> LastEndAsync(Batch batch, long investorId)
    {
        await using var db = f.OpenDb();
        return await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.InvestorId == investorId).MaxAsync(c => c.ExpiresAt);
    }

    [Fact]
    public async Task Holds_cancelled_quickly_are_not_abandoned()
    {
        var batch = await OpenBatchAsync();
        var (_, client) = await InvestorAsync();
        for (var i = 0; i < 3; i++) await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(4));
        await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));
        await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));

        await ReservedAsync(await ReserveAsync(client, batch, 2_000_000));
    }

    /// <summary>Hai lần huỷ ngay để sửa số tiền: Lô cũ tính là hai lượt giữ chỗ không trả tiền nên phải chờ, Lô mới thì không tính.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_quick_cancels_block_only_a_legacy_batch(bool legacy)
    {
        var batch = await OpenBatchAsync(legacy);
        var (_, client) = await InvestorAsync();
        for (var i = 0; i < 2; i++) await HoldAndCancelAsync(client, batch, TimeSpan.Zero);

        var blockedUntil = (await FundingViewAsync(client, batch)).GetProperty("reserveBlockedUntil");
        var again = await ReserveAsync(client, batch, 2_000_000);

        Assert.Equal(legacy ? JsonValueKind.String : JsonValueKind.Null, blockedUntil.ValueKind);
        if (legacy) await RejectedAsync(again, "funding.reservation_limit");
        else await ReservedAsync(again);
    }

    /// <summary>Trang báo trước giờ được giữ chỗ lại; câu từ chối nêu đúng giờ đó, làm tròn lên phút. Qua giờ đó thì hết báo và giữ chỗ được.</summary>
    [Theory]
    [InlineData(true, "funding.reservation_limit")]
    [InlineData(false, "funding.too_many_abandoned_holds")]
    public async Task Wait_shown_before_trying_is_the_wait_in_the_refusal(bool legacy, string code)
    {
        var batch = await OpenBatchAsync(legacy);
        var (userId, client) = await InvestorAsync();
        for (var i = 0; i < (legacy ? 2 : 3); i++) await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));
        // Các lượt cách nhau 10 phút, mỗi lượt giữ 6 phút, đều lẻ 30 giây để thấy rõ cách làm tròn.
        var minute = DateTimeOffset.UtcNow.AddHours(-1);
        var start = minute.AddTicks(-(minute.Ticks % TimeSpan.TicksPerMinute)).AddSeconds(30);
        DateTimeOffset until;
        await using (var db = f.OpenDb())
        {
            var holds = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.InvestorId == userId).OrderBy(c => c.ContributionId).ToListAsync();
            for (var i = 0; i < holds.Count; i++)
            {
                holds[i].ReservedAt = start.AddMinutes(10 * i);
                holds[i].ExpiresAt = holds[i].ReservedAt.AddMinutes(6);
            }
            await db.SaveChangesAsync();
            until = (legacy ? holds[0].ReservedAt : holds[^1].ExpiresAt).AddHours(24);
        }

        Assert.Equal(until, (await FundingViewAsync(client, batch)).GetProperty("reserveBlockedUntil").GetDateTimeOffset());
        Assert.Contains($"Bạn giữ chỗ lại được sau {Time(until)}.", await RejectedAsync(await ReserveAsync(client, batch, 2_000_000), code));

        await AgeAsync(batch, userId, until - DateTimeOffset.UtcNow);
        Assert.Equal(JsonValueKind.Null, (await FundingViewAsync(client, batch)).GetProperty("reserveBlockedUntil").ValueKind);
        await ReservedAsync(await ReserveAsync(client, batch, 2_000_000));
    }

    /// <summary>Đã chuyển đủ tiền thì không phải bỏ chỗ, kể cả tiền về sau khi hết giữ chỗ (được hoàn lại). Chuyển thiếu thì vẫn là bỏ.</summary>
    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, false)]
    [InlineData(true, 1_000L, true)]
    public async Task Hold_that_was_paid_for_is_not_abandoned(bool late, long? amount, bool abandoned)
    {
        var batch = await OpenBatchAsync();
        var (_, client) = await InvestorAsync();
        await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));
        await HoldAndCancelAsync(client, batch, TimeSpan.FromMinutes(6));
        var id = await HoldAsync(client, batch);
        await Br15Scenario.SignAsInvestorAsync(client, id);
        var reference = await Br15Scenario.PaymentReferenceAsync(client, id);

        if (!late) Assert.Equal("Matched", await Br15Scenario.PayAsync(f, reference, amount));
        await EndHoldAsync(id);
        if (late) Assert.Equal("LatePayment", await Br15Scenario.PayAsync(f, reference, amount));

        var again = await ReserveAsync(client, batch, 2_000_000);
        if (abandoned) await RejectedAsync(again, "funding.too_many_abandoned_holds");
        else await ReservedAsync(again);
    }

    /// <summary>Khoản đã giữ 40 phút và vừa hết hạn; job hết hạn giữ chỗ đã chạy.</summary>
    private async Task EndHoldAsync(long contributionId)
    {
        var now = DateTimeOffset.UtcNow;
        await using (var db = f.OpenDb())
        {
            await db.Contributions.Where(c => c.ContributionId == contributionId).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.ReservedAt, now.AddMinutes(-40)).SetProperty(c => c.ExpiresAt, now.AddSeconds(-1)));
            await db.PaymentRequests.Where(r => r.ContributionId == contributionId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, now.AddSeconds(-1)));
        }
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<FundingCloseService>().ExpireReservationsAsync(CancellationToken.None);
    }
}
