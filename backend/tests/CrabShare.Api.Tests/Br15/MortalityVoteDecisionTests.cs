using System.Net;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using S = CrabShare.Api.Tests.Br15.SurvivalVoteScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>WF3: chốt phiếu thanh lý sớm, đánh giá lại sau khi tiếp tục nuôi và đề xuất thủ công của người nuôi.</summary>
[Trait("Category", "Database")]
public sealed class MortalityVoteDecisionTests(SurvivalVoteFixture f) : IClassFixture<SurvivalVoteFixture>
{
    private async Task<HttpResponseMessage> VoteAsync(string decisionNo, long investor, string choice)
    {
        using var client = f.Client(investor, Roles.Investor);
        return await Br15Fixture.PostJson(client, $"/api/decisions/{decisionNo}/votes", new { choice });
    }

    private async Task<HttpResponseMessage> ProposeAsync(S.Lot lot, long? incidentAlertId = null, string? idempotencyKey = null)
    {
        using var client = lot.Farmer.Client(f);
        return await Br15Fixture.PostJson(client, $"/api/batches/{lot.Code}/decisions",
            new { kind = "EarlyLiquidation", proposal = "Đề nghị xem lại việc nuôi tiếp Lô này", incidentAlertId, idempotencyKey });
    }

    private async Task<CollectiveDecision> LatestAsync(S.Lot lot) => (await S.DecisionsAsync(f, lot))[^1];

    private async Task ExpireAsync()
    {
        f.Clock.Advance(TimeSpan.FromHours(73));
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().CloseExpiredAsync(CancellationToken.None);
    }

    private async Task<string> StatusAsync(S.Lot lot)
    {
        await using var db = f.OpenDb();
        return (await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == lot.BatchId)).Status;
    }

    private async Task<long> CriticalAlertAsync(S.Lot lot, string message)
    {
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAlertRaiser>()
            .RaiseAsync(lot.BatchId, AlertType.WaterQuality, AlertSeverity.Critical, message, TimeSpan.FromHours(1), CancellationToken.None);
        await using var db = f.OpenDb();
        return await db.Alerts.Where(a => a.BatchId == lot.BatchId && a.AlertType == "WaterQuality").Select(a => a.CareRecordId).SingleAsync();
    }

    [Fact]
    public async Task SV02_continuing_at_every_mark_gives_exactly_three_votes_and_never_forces_liquidation()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f);
        var dead = 0;
        foreach (var (count, mark) in new[] { (12, 70), (8, 50), (8, 30) })
        {
            await S.DieAsync(f, lot, crabs.Skip(dead).Take(count));
            dead += count;
            var vote = await LatestAsync(lot);
            Assert.Equal(("Open", (byte)mark), (vote.Status, vote.TriggerThresholdPct!.Value));
            await Br15Fixture.Body(await VoteAsync(vote.DecisionNo, investors[0], "No"));
        }

        await S.DieAsync(f, lot, crabs.Skip(dead).Take(8)); // còn 4/40

        var all = await S.DecisionsAsync(f, lot);
        Assert.Equal(3, all.Count);
        Assert.All(all, d => Assert.Equal(("Rejected", "Majority"), (d.Status, d.CloseReason)));
        Assert.Equal(28, all[^1].DeadAtClose);
        Assert.Equal("InProduction", await StatusAsync(lot));
    }

    [Fact]
    public async Task SV03_after_a_continue_the_operator_may_reopen_only_when_things_got_worse()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f);
        await S.KillAsync(f, lot, crabs.Take(28)); // 12/40 = 30%
        await S.EvaluateAsync(f, lot);
        await Br15Fixture.Body(await VoteAsync((await LatestAsync(lot)).DecisionNo, investors[0], "No"));

        Assert.Equal("decision.no_new_risk", await Br15Fixture.ErrorCode(await ProposeAsync(lot)));

        await S.DieAsync(f, lot, crabs.Skip(28).Take(1)); // 11/40: các mốc đã dùng hết nên không tự mở
        Assert.Single(await S.DecisionsAsync(f, lot));

        var first = await Br15Fixture.Body(await ProposeAsync(lot, idempotencyKey: "lan-1"));
        var again = await Br15Fixture.Body(await ProposeAsync(lot, idempotencyKey: "lan-1"));
        Assert.Equal(first.GetProperty("decisionNo").GetString(), again.GetProperty("decisionNo").GetString());
        Assert.Equal("decision.open_exists", await Br15Fixture.ErrorCode(await ProposeAsync(lot, idempotencyKey: "lan-2")));

        var manual = await LatestAsync(lot);
        Assert.Equal(("Operator", 29, 2), (manual.OpenedSource, manual.DeadAtOpen!.Value, (await S.DecisionsAsync(f, lot)).Count));
        Assert.Equal("InProduction", await StatusAsync(lot));
    }

    [Fact]
    public async Task SV05_marks_crossed_while_a_vote_is_open_are_handled_only_after_it_closes()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f);
        await S.DieAsync(f, lot, crabs.Take(29)); // 70% mở phiếu, rồi còn 11/40 = 27,5%
        var first = Assert.Single(await S.DecisionsAsync(f, lot));

        await Br15Fixture.Body(await VoteAsync(first.DecisionNo, investors[0], "No"));

        var all = await S.DecisionsAsync(f, lot);
        Assert.Equal([("Rejected", (byte)70), ("Open", (byte)30)], all.Select(d => (d.Status, d.TriggerThresholdPct!.Value)));
        Assert.Equal([(70, true), (50, false), (30, true)], await S.ThresholdsAsync(f, lot));

        var (passed, passedInvestors, passedCrabs) = await S.StockedAsync(f);
        await S.DieAsync(f, passed, passedCrabs.Take(29));
        await Br15Fixture.Body(await VoteAsync((await LatestAsync(passed)).DecisionNo, passedInvestors[0], "Yes"));
        Assert.Equal("Liquidating", await StatusAsync(passed));
        Assert.Single(await S.DecisionsAsync(f, passed));
    }

    [Fact]
    public async Task SV14_capital_tie_goes_to_more_people_and_exactly_half_does_not_close_early()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f, 40, 8, 12, 20);
        await S.DieAsync(f, lot, crabs.Take(12));
        var vote = await LatestAsync(lot);

        await Br15Fixture.Body(await VoteAsync(vote.DecisionNo, investors[0], "Yes"));
        await Br15Fixture.Body(await VoteAsync(vote.DecisionNo, investors[1], "Yes"));
        Assert.Equal("Open", (await LatestAsync(lot)).Status); // đúng 50% chưa đủ để chốt sớm
        Assert.Equal("decision.already_voted", await Br15Fixture.ErrorCode(await VoteAsync(vote.DecisionNo, investors[0], "No")));

        await Br15Fixture.Body(await VoteAsync(vote.DecisionNo, investors[2], "No"));
        Assert.Equal(("Passed", "AllVoted"), ((await LatestAsync(lot)).Status, (await LatestAsync(lot)).CloseReason));
    }

    [Fact]
    public async Task SV14_full_tie_is_not_passed()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f, 40, 20, 20);
        await S.DieAsync(f, lot, crabs.Take(12));
        var vote = await LatestAsync(lot);
        await Br15Fixture.Body(await VoteAsync(vote.DecisionNo, investors[0], "Yes"));
        await Br15Fixture.Body(await VoteAsync(vote.DecisionNo, investors[1], "No"));

        Assert.Equal("Rejected", (await LatestAsync(lot)).Status);
    }

    [Fact]
    public async Task SV14_no_vote_at_all_extends_once_then_records_no_votes_and_minority_alone_can_pass()
    {
        var (silent, _, silentCrabs) = await S.StockedAsync(f);
        await S.DieAsync(f, silent, silentCrabs.Take(12));
        var (few, fewInvestors, fewCrabs) = await S.StockedAsync(f, 40, 8, 32);
        await S.DieAsync(f, few, fewCrabs.Take(12));
        await Br15Fixture.Body(await VoteAsync((await LatestAsync(few)).DecisionNo, fewInvestors[0], "Yes"));

        await ExpireAsync();
        Assert.Equal("Open", (await LatestAsync(silent)).Status);
        Assert.NotNull((await LatestAsync(silent)).ExtendedAt);

        await ExpireAsync();
        var none = await LatestAsync(silent);
        Assert.Equal(("Rejected", "NoVotes"), (none.Status, none.CloseReason));
        Assert.Equal("Passed", (await LatestAsync(few)).Status);
        Assert.Equal("Liquidating", await StatusAsync(few));
    }

    [Fact]
    public async Task SV15_a_voter_who_lost_the_right_after_opening_cannot_silently_change_the_result()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f, 40, 20, 20);
        await S.DieAsync(f, lot, crabs.Take(12));
        var vote = await LatestAsync(lot);
        await using (var db = f.OpenDb())
        {
            db.OperatorMembers.Add(new OperatorMember { OperatorId = lot.Farmer.OperatorId, UserId = investors[1], MemberRole = "Staff", JoinedAt = f.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        }

        var refused = await VoteAsync(vote.DecisionNo, investors[1], "No");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("decision.eligibility_changed", await Br15Fixture.ErrorCode(refused));
        await using var check = f.OpenDb();
        Assert.True(await check.Alerts.AnyAsync(a => a.BatchId == lot.BatchId && a.AlertType == "SurvivalVote" && a.Message.Contains("đối soát")));
    }

    [Fact]
    public async Task SV16_no_liquidation_vote_is_stacked_on_the_surplus_phase()
    {
        var (lot, _, _) = await S.StockedAsync(f);
        var now = f.Clock.GetUtcNow();
        await using (var db = f.OpenDb())
        {
            db.CollectiveDecisions.Add(new CollectiveDecision
            {
                DecisionNo = $"QD{Guid.NewGuid():N}"[..12], BatchId = lot.BatchId, DecisionKind = "SurplusSale", Proposal = "Bán phần dư của Lô",
                OpenedSource = "AutoSurplus", OpenedAt = now, ClosesAt = now.AddHours(72), Status = "Rejected", EligibleCapital = 1,
            });
            await db.Batches.Where(b => b.BatchId == lot.BatchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Selling"));
            await db.SaveChangesAsync();
        }

        Assert.Equal("decision.surplus_phase", await Br15Fixture.ErrorCode(await ProposeAsync(lot)));
    }

    [Fact]
    public async Task SV19_a_new_serious_incident_allows_a_proposal_once_and_only_for_its_own_lot()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f);
        var (other, _, _) = await S.StockedAsync(f);
        await S.DieAsync(f, lot, crabs.Take(12));
        await Br15Fixture.Body(await VoteAsync((await LatestAsync(lot)).DecisionNo, investors[0], "No"));

        var foreign = await CriticalAlertAsync(other, "Mất điện bơm ở Lô khác");
        Assert.Equal("decision.incident_invalid", await Br15Fixture.ErrorCode(await ProposeAsync(lot, foreign)));

        var mine = await CriticalAlertAsync(lot, "Nước nhiễm amoniac vượt ngưỡng");
        await Br15Fixture.Body(await ProposeAsync(lot, mine));
        var manual = await LatestAsync(lot);
        Assert.Equal(mine, manual.IncidentAlertId);

        await Br15Fixture.Body(await VoteAsync(manual.DecisionNo, investors[0], "No"));
        Assert.Equal("decision.incident_invalid", await Br15Fixture.ErrorCode(await ProposeAsync(lot, mine)));
    }

    [Fact]
    public async Task A_proposal_that_coincides_with_an_unhandled_mark_returns_the_system_vote()
    {
        var (lot, _, crabs) = await S.StockedAsync(f);
        await S.KillAsync(f, lot, crabs.Take(12));

        var response = await Br15Fixture.Body(await ProposeAsync(lot));

        var vote = Assert.Single(await S.DecisionsAsync(f, lot));
        Assert.Equal(vote.DecisionNo, response.GetProperty("decisionNo").GetString());
        Assert.Equal("AutoSurvival", vote.OpenedSource);
    }
}
