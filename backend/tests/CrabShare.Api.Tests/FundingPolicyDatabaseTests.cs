using System.Net;
using System.Net.Http.Json;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Tests.Br15;
using Microsoft.EntityFrameworkCore;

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
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: crabs)));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(crabs, perCrab), Br15Fixture.Json));
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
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
        using var anon = f.Factory.CreateClient();
        var detail = await Br15Fixture.Body(await anon.GetAsync($"/api/batches/{code}"));
        var later = await BatchAsync(code);
        // Tham số chỉ thêm được, không xoá: trả về giá trị cũ cho các ca dùng chung CSDL.
        await SetLimitParametersAsync(maxInvestors: 10, maxPct: 40);
        Assert.Equal(2_000_000, detail.GetProperty("minContribution").GetInt64());
        Assert.Equal(8_000_000m, later.MaxInvestorContribution);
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

    [Theory]
    [InlineData(10, 200_000, null)]          // vốn mục tiêu 2 triệu: trần 40% là 800.000, thấp hơn mức thấp nhất 1 triệu
    [InlineData(40, 500_000, 3_000_000)]     // vốn tối thiểu mở Lô chỉ 15% vốn mục tiêu 20 triệu: nửa của nó thấp hơn 2 triệu
    public async Task Batch_that_cannot_be_split_is_not_approved(int crabs, long perCrab, int? minViable)
    {
        var code = await PendingBatchAsync(crabs, perCrab);
        if (minViable is { } lower)
        {
            await using var db = f.OpenDb();
            await db.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.MinViableCapital, (decimal)lower));
        }

        var response = await ApproveAsync(code);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("batch.investor_limits_unreachable", await Br15Fixture.ErrorCode(response));
        var batch = await BatchAsync(code);
        Assert.Equal("PendingApproval", batch.Status);
        Assert.Null(batch.FundingPolicyVersion);
        Assert.Null(batch.MaxInvestorContribution);
    }
}
