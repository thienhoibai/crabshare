using System.Net;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using static CrabShare.Api.Tests.Br15.SurvivalVoteScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Hướng dẫn WF3 §7.3: API đọc tình trạng tỷ lệ sống và số liệu trên phiếu cho web, mobile.</summary>
[Trait("Category", "Database")]
public sealed class MortalityVoteApiTests(SurvivalVoteFixture f) : IClassFixture<SurvivalVoteFixture>
{
    [Fact]
    public async Task Status_before_intake_is_finalised_has_no_count_instead_of_zero_percent()
    {
        var lot = await ApprovedAsync(f, planned: 10);
        await FundAsync(f, lot, 10);
        await IntakeAsync(f, lot, 6, finalized: false);

        var status = await StatusAsync(lot, lot.Farmer.Client(f));

        Assert.True(status.GetProperty("applies").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("baseCount").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("survivalPct").ValueKind);
        Assert.Equal([70, 50, 30], Ints(status, "thresholds"));
        Assert.Equal(70, status.GetProperty("nextThreshold").GetInt32());
        Assert.False(status.GetProperty("depleted").GetBoolean());
    }

    [Fact]
    public async Task Open_vote_shows_numbers_at_open_and_now_with_the_investors_own_weight()
    {
        var (lot, investors, crabs) = await StockedAsync(f, 10, 6, 4);
        await KillAsync(f, lot, crabs.Take(3));
        await EvaluateAsync(f, lot);
        await KillAsync(f, lot, crabs.Skip(3).Take(1));
        using var investor = f.Client(investors[1], Roles.Investor);

        var vote = Assert.Single((await Br15Fixture.Body(await investor.GetAsync($"/api/batches/{lot.Code}/decisions"))).EnumerateArray());

        Assert.Equal("AutoSurvival", vote.GetProperty("source").GetString());
        Assert.Equal(70, vote.GetProperty("triggerThresholdPct").GetInt32());
        var survival = vote.GetProperty("survival");
        Assert.Equal(10, survival.GetProperty("baseCount").GetInt32());
        Assert.Equal(3, survival.GetProperty("deadAtOpen").GetInt32());
        Assert.Equal(4, survival.GetProperty("deadLatest").GetInt32());
        Assert.Equal(4 * lot.CostPerCrab, survival.GetProperty("myCapital").GetInt64());
        Assert.Equal(40m, survival.GetProperty("myWeightPct").GetDecimal());
        Assert.Equal(0, survival.GetProperty("disbursedCapital").GetInt64());
        Assert.Equal(10 * lot.CostPerCrab, survival.GetProperty("undisbursedCapital").GetInt64());

        var status = await StatusAsync(lot, investor);
        Assert.Equal(6, status.GetProperty("alive").GetInt32());
        Assert.Equal(60m, status.GetProperty("survivalPct").GetDecimal());
        Assert.Equal([70], Ints(status, "passedThresholds"));
        Assert.Equal(50, status.GetProperty("nextThreshold").GetInt32());
        Assert.Equal(vote.GetProperty("decisionNo").GetString(), status.GetProperty("openDecisionNo").GetString());
        Assert.False(status.GetProperty("canPropose").GetBoolean());
        Assert.False(string.IsNullOrEmpty(status.GetProperty("disbursementHold").GetString()));
    }

    [Fact]
    public async Task After_investors_keep_farming_a_new_proposal_needs_something_worse()
    {
        var (lot, investors, crabs) = await StockedAsync(f, 10, 10);
        await KillAsync(f, lot, crabs.Take(3));
        await EvaluateAsync(f, lot);
        var open = Assert.Single(await DecisionsAsync(f, lot));
        using var investor = f.Client(investors[0], Roles.Investor);
        await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/decisions/{open.DecisionNo}/votes", new { choice = "No" }));
        using var farmer = lot.Farmer.Client(f);

        var status = await StatusAsync(lot, farmer);
        Assert.True(status.GetProperty("canPropose").GetBoolean());
        Assert.True(status.GetProperty("needsNewIncident").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("disbursementHold").ValueKind);

        await KillAsync(f, lot, crabs.Skip(3).Take(1));
        Assert.False((await StatusAsync(lot, farmer)).GetProperty("needsNewIncident").GetBoolean());
    }

    [Fact]
    public async Task Someone_without_a_stake_cannot_read_the_status()
    {
        var (lot, _, _) = await StockedAsync(f, 10, 10);
        var outsider = await f.CreateUserAsync("Người ngoài", Roles.Investor);
        using var client = f.Client(outsider, Roles.Investor);

        var response = await client.GetAsync($"/api/batches/{lot.Code}/survival-status");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static async Task<JsonElement> StatusAsync(Lot lot, HttpClient client)
        => await Br15Fixture.Body(await client.GetAsync($"/api/batches/{lot.Code}/survival-status"));

    private static int[] Ints(JsonElement element, string name)
        => element.GetProperty(name).EnumerateArray().Select(x => x.GetInt32()).ToArray();
}
