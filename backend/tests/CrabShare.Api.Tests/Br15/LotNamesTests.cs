using System.Net;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Người dùng không phải đọc hay nhớ mã Lô: mã mới ngắn, câu chữ trả ra gọi Lô bằng tên.</summary>
public sealed class LotNamesTextTests
{
    [Theory]
    [InlineData("Lô B-5dcae6f02d744b019d đến hạn thu hoạch.", "Cua gạch tháng 12", "Lô Cua gạch tháng 12 đến hạn thu hoạch.")]
    [InlineData("Bằng chứng #4 của lô B-5dcae6f02d744b019d vừa đổi", "Cua gạch", "Bằng chứng #4 của lô Cua gạch vừa đổi")]
    [InlineData("Giải ngân đợt 1 lô B-5dcae6f02d744b019d", "Lô vỗ béo", "Giải ngân đợt 1 Lô vỗ béo")]
    [InlineData("Mã đối chiếu: X · Lô: B-5dcae6f02d744b019d.", "Lô vỗ béo", "Mã đối chiếu: X · Lô: Lô vỗ béo.")]
    [InlineData("Lô B-khac-ma chưa đổi", "Cua gạch", "Lô B-khac-ma chưa đổi")]
    [InlineData("Mở /operator/batches/B-5dcae6f02d744b019d", "Cua gạch", "Mở /operator/batches/B-5dcae6f02d744b019d")]
    public void Lot_mentions_are_replaced_by_the_name(string text, string title, string expected)
        => Assert.Equal(expected, LotNames.Use(text, "B-5dcae6f02d744b019d", title));
}

[Trait("Category", "Database")]
public sealed class LotNamesTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private async Task<string> DraftAsync(Br15Fixture.Farmer farmer, long buyer)
    {
        using var client = farmer.Client(f);
        return (await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer)))).GetProperty("batchCode").GetString()!;
    }

    private static async Task<List<string>> CodesAsync(HttpClient client)
        => (await Br15Fixture.Body(await client.GetAsync("/api/batches/names"))).EnumerateArray().Select(x => x.GetProperty("code").GetString()!).ToList();

    [Fact]
    public async Task New_lots_get_short_unique_codes_even_when_created_at_the_same_time()
    {
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        var farmers = new[] { await f.CreateFarmerAsync(), await f.CreateFarmerAsync(), await f.CreateFarmerAsync() };
        var codes = await Task.WhenAll(farmers.Select(x => DraftAsync(x, buyer)));
        Assert.All(codes, c => Assert.Matches(new Regex(@"^P-\d{4}-\d{2,}$"), c));
        Assert.Equal(codes.Length, codes.Distinct().Count());
    }

    [Fact]
    public async Task Names_list_hides_drafts_of_other_farms()
    {
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        var mine = await f.CreateFarmerAsync();
        var draft = await DraftAsync(mine, buyer);
        var open = await Br15Scenario.FundingBatchAsync(f, slots: 250);

        using var owner = mine.Client(f);
        Assert.Contains(draft, await CodesAsync(owner));
        using var admin = f.Admin();
        Assert.Contains(draft, await CodesAsync(admin));

        using var other = open.Farmer.Client(f);
        using var investor = f.Client(await f.CreateUserAsync("Nhà đầu tư", Roles.Investor), Roles.Investor);
        foreach (var client in new[] { other, investor })
        {
            var codes = await CodesAsync(client);
            Assert.DoesNotContain(draft, codes);
            Assert.Contains(open.Code, codes);
        }
        using var anonymous = f.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/batches/names")).StatusCode);
    }

    [Fact]
    public async Task Stored_messages_with_a_code_are_read_with_the_lot_name()
    {
        var farmer = await f.CreateFarmerAsync();
        var code = await DraftAsync(farmer, await Br15Scenario.OfftakeBuyerAsync(f));
        var now = DateTimeOffset.UtcNow;
        await using (var db = f.OpenDb())
        {
            var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();
            await db.Batches.Where(b => b.BatchId == batchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Title, "Cua gạch Năm Căn"));
            db.UserNotifications.Add(new UserNotification { UserId = farmer.UserId, Category = "Lô", Title = $"Lô {code} đã góp đủ vốn", Body = $"Mở Lô {code} sớm.", Link = $"/operator/batches/{code}", CreatedAt = now });
            db.Alerts.Add(new Alert { BatchId = batchId, AlertType = "HarvestDue", Severity = "High", Message = $"Lô {code} đến hạn thu hoạch hôm nay.", Status = "Open", RaisedAt = now, AckDeadline = now.AddHours(4), CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync();
        }
        using var client = farmer.Client(f);
        var note = (await Br15Fixture.Body(await client.GetAsync("/api/me/inbox"))).GetProperty("items").EnumerateArray().Single(x => x.GetProperty("link").GetString() == $"/operator/batches/{code}");
        Assert.Equal("Lô Cua gạch Năm Căn đã góp đủ vốn", note.GetProperty("title").GetString());
        Assert.Equal("Mở Lô Cua gạch Năm Căn sớm.", note.GetProperty("body").GetString());

        // Tìm cảnh báo theo tên Lô, gõ không dấu.
        var alert = Assert.Single((await Br15Fixture.Body(await client.GetAsync("/api/operators/me/alerts/paged?q=cua gach nam can"))).GetProperty("items").EnumerateArray());
        Assert.Equal("Lô Cua gạch Năm Căn đến hạn thu hoạch hôm nay.", alert.GetProperty("message").GetString());
        Assert.Equal("Cua gạch Năm Căn", alert.GetProperty("batchTitle").GetString());
        await using var check = f.OpenDb();
        Assert.True(await check.Alerts.AnyAsync(a => a.Message == $"Lô {code} đến hạn thu hoạch hôm nay."));
    }
}
