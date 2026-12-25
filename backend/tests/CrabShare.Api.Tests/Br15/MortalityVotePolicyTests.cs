using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>SV17: mốc tỷ lệ sống được chốt theo Lô lúc duyệt; Admin không lưu được bộ mốc sai thứ tự.</summary>
[Trait("Category", "Database")]
public sealed class MortalityVotePolicyTests(SurvivalVoteFixture f) : IClassFixture<SurvivalVoteFixture>
{
    [Fact]
    public async Task SV17_policy_is_snapshotted_at_approval_and_parameter_order_is_enforced()
    {
        var lotA = await SurvivalVoteScenario.ApprovedAsync(f);
        using var admin = f.Admin();

        Task<HttpResponseMessage> Set(string key, int value, DateTimeOffset? from = null)
            => admin.PostAsJsonAsync("/api/admin/parameters", new { key, value, effectiveFrom = from ?? f.Clock.GetUtcNow() });

        // 70/70/30, 30/50/30, 0 và 100 đều bị từ chối.
        Assert.Equal("parameter.invalid_order", await Br15Fixture.ErrorCode(await Set("SurvivalVotePct2", 70)));
        Assert.Equal("parameter.invalid_order", await Br15Fixture.ErrorCode(await Set("SurvivalVotePct1", 30)));
        Assert.Equal("parameter.invalid_order", await Br15Fixture.ErrorCode(await Set("SurvivalVotePct3", 70)));
        Assert.Equal("parameter.out_of_range", await Br15Fixture.ErrorCode(await Set("SurvivalVotePct3", 0)));
        Assert.Equal("parameter.out_of_range", await Br15Fixture.ErrorCode(await Set("SurvivalVotePct1", 100)));

        // Đúng ở hiện tại nhưng làm sai thứ tự tại một thay đổi đã hẹn ngày sau đó thì cũng bị từ chối.
        Assert.Equal(HttpStatusCode.Created, (await Set("SurvivalVotePct2", 65, f.Clock.GetUtcNow().AddDays(10))).StatusCode);
        Assert.Equal("parameter.invalid_order", await Br15Fixture.ErrorCode(await Set("SurvivalVotePct1", 60)));

        Assert.Equal(HttpStatusCode.Created, (await Set("SurvivalVotePct1", 80)).StatusCode);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        var lotB = await SurvivalVoteScenario.ApprovedAsync(f);

        await using var db = f.OpenDb();
        var a = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == lotA.BatchId);
        var b = await db.Batches.AsNoTracking().SingleAsync(x => x.BatchId == lotB.BatchId);
        Assert.Equal((1, (byte)70, (byte)50, (byte)30, 72, 50m, 24),
            (a.SurvivalPolicyVersion!.Value, a.SurvivalVotePct1!.Value, a.SurvivalVotePct2!.Value, a.SurvivalVotePct3!.Value,
             a.SurvivalVoteHours!.Value, a.SurvivalVoteMinTurnoutPct!.Value, a.SurvivalVoteExtensionHours!.Value));
        Assert.Equal(((byte)80, (byte)50, (byte)30), (b.SurvivalVotePct1!.Value, b.SurvivalVotePct2!.Value, b.SurvivalVotePct3!.Value));

        // Hợp đồng của Lô in đúng mốc đã chốt cho Lô đó, không theo tham số đổi sau.
        foreach (var (lot, expected) in new[] { (lotA, "70%, 50% và 30% tỷ lệ sống lũy kế"), (lotB, "80%, 50% và 30% tỷ lệ sống lũy kế") })
        {
            using var operatorClient = lot.Farmer.Client(f);
            var preview = await Br15Fixture.Body(await operatorClient.GetAsync($"/api/batches/{lot.Code}/contract-preview/content"));
            Assert.Equal("CT-2026-08", preview.GetProperty("templateVersion").GetString());
            var values = preview.GetProperty("values");
            Assert.Equal(expected, values.GetProperty("batch.survival_vote_thresholds").GetString());
            Assert.Equal("72", values.GetProperty("batch.vote_hours").GetString());
            Assert.Equal("50", values.GetProperty("batch.vote_min_turnout_pct").GetString());
            Assert.Equal("24", values.GetProperty("batch.vote_extension_hours").GetString());
        }
    }
}
