using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using S = CrabShare.Api.Tests.Br15.SurvivalVoteScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>WF3: khi nào hệ thống tự mở biểu quyết thanh lý sớm theo tỷ lệ sống.</summary>
[Trait("Category", "Database")]
public sealed class MortalityVoteTests(SurvivalVoteFixture f) : IClassFixture<SurvivalVoteFixture>
{
    [Fact]
    public async Task SV01_one_vote_at_exactly_seventy_percent_and_no_duplicate()
    {
        var (lot, _, crabs) = await S.StockedAsync(f);

        await S.DieAsync(f, lot, crabs.Take(11));
        Assert.Empty(await S.DecisionsAsync(f, lot));

        await S.DieAsync(f, lot, crabs.Skip(11).Take(1));
        var vote = Assert.Single(await S.DecisionsAsync(f, lot));
        Assert.Equal(("EarlyLiquidation", "Open", "AutoSurvival", (byte)70, 40, 12),
            (vote.DecisionKind, vote.Status, vote.OpenedSource, vote.TriggerThresholdPct!.Value, vote.BaseCount!.Value, vote.DeadAtOpen!.Value));
        Assert.Null(vote.ProposedBy);
        Assert.Equal(TimeSpan.FromHours(72), vote.ClosesAt - vote.OpenedAt);
        Assert.StartsWith("Có đồng ý thanh lý sớm số cua còn sống của lô này không?", vote.Proposal);
        Assert.Equal(40 * lot.CostPerCrab, (long)vote.EligibleCapital);

        await S.DieAsync(f, lot, crabs.Skip(12).Take(1));
        Assert.Single(await S.DecisionsAsync(f, lot));
        Assert.Equal([(70, true)], await S.ThresholdsAsync(f, lot));
    }

    [Fact]
    public async Task SV04_one_evaluation_crossing_two_marks_opens_only_the_lower_one()
    {
        var (lot, _, crabs) = await S.StockedAsync(f);

        await S.KillAsync(f, lot, crabs.Take(22)); // còn 18/40 = 45%
        Assert.Equal("Opened", (await S.EvaluateAsync(f, lot)).State);
        await S.KillAsync(f, lot, crabs.Skip(22).Take(1)); // 17/40 = 42,5%
        Assert.Equal("OpenExists", (await S.EvaluateAsync(f, lot)).State);

        var vote = Assert.Single(await S.DecisionsAsync(f, lot));
        Assert.Equal((byte)50, vote.TriggerThresholdPct);
        Assert.Equal([(70, false), (50, true)], await S.ThresholdsAsync(f, lot));
    }

    [Fact]
    public async Task SV06_denominator_is_what_was_accepted_not_the_plan_and_a_retry_counts_once()
    {
        var (lot, _, crabs) = await S.StockedAsync(f, 40, 32);

        await S.DieAsync(f, lot, crabs.Take(9)); // 23/32 = 71,875%
        Assert.Empty(await S.DecisionsAsync(f, lot));

        using var client = lot.Farmer.Client(f);
        var photo = await S.DeathPhotoAsync(f, lot, crabs[9]);
        for (var i = 0; i < 2; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{crabs[9]}/events",
                new { eventType = "Died", evidenceId = photo, note = "Gửi lại sau rớt mạng" }));

        var vote = Assert.Single(await S.DecisionsAsync(f, lot));
        Assert.Equal((32, 10, (byte)70), (vote.BaseCount!.Value, vote.DeadAtOpen!.Value, vote.TriggerThresholdPct!.Value));

        // Xuống tiếp 16/32 khi phiếu đang mở: không chồng phiếu, chỉ ghi đã báo mốc mới cho cử tri.
        await S.DieAsync(f, lot, crabs.Skip(10).Take(6));
        vote = Assert.Single(await S.DecisionsAsync(f, lot));
        Assert.Equal((byte)50, vote.NotifiedThresholdPct);
        Assert.Equal([(70, true)], await S.ThresholdsAsync(f, lot));
    }

    [Fact]
    public async Task SV07_incomplete_intake_does_not_fix_the_denominator_until_short_close()
    {
        var lot = await S.ApprovedAsync(f);
        await S.FundAsync(f, lot, 40);
        var crabs = await S.IntakeAsync(f, lot, 16, finalized: false);

        await S.KillAsync(f, lot, crabs.Take(8));
        Assert.Equal("IntakePending", (await S.EvaluateAsync(f, lot)).State);
        await using (var db = f.OpenDb())
            Assert.Null((await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == lot.BatchId)).SurvivalBaseCount);

        // Kết thúc thiếu hợp lệ: N là số thực nhận, không phải 40 đã cấp vốn.
        await using (var db = f.OpenDb())
            await db.ProcurementOrders.Where(p => p.BatchId == lot.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.DueDateStatus, "ShortCloseLocked").SetProperty(p => p.IntakeFinalizedAt, f.Clock.GetUtcNow()));
        var result = await S.EvaluateAsync(f, lot);

        Assert.Equal(("Opened", 16, 8, 8), (result.State, result.BaseCount!.Value, result.Dead!.Value, result.Alive!.Value));
        Assert.Equal((byte)50, Assert.Single(await S.DecisionsAsync(f, lot)).TriggerThresholdPct);
    }

    [Fact]
    public async Task SV09_nothing_accepted_is_not_zero_percent_survival()
    {
        var lot = await S.ApprovedAsync(f);
        await S.FundAsync(f, lot, 40);
        await S.IntakeAsync(f, lot, 0);

        Assert.Equal("NothingReceived", (await S.EvaluateAsync(f, lot)).State);
        Assert.Empty(await S.DecisionsAsync(f, lot));
        await using var db = f.OpenDb();
        Assert.Null((await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == lot.BatchId)).SurvivalBaseCount);
    }

    [Fact]
    public async Task SV10_twelve_deaths_within_a_day_open_the_vote_and_keep_the_mass_mortality_alert()
    {
        var (lot, _, crabs) = await S.StockedAsync(f);
        await S.DieAsync(f, lot, crabs.Take(12));

        Assert.Equal((byte)70, Assert.Single(await S.DecisionsAsync(f, lot)).TriggerThresholdPct);
        await using var db = f.OpenDb();
        Assert.True(await db.Alerts.AnyAsync(a => a.BatchId == lot.BatchId && a.AlertType == "Mortality" && a.Severity == "Critical"));
    }

    [Fact]
    public async Task SV12_concurrent_evaluations_open_exactly_one_vote()
    {
        var (lot, _, crabs) = await S.StockedAsync(f);
        await S.KillAsync(f, lot, crabs.Take(12));

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => S.EvaluateAsync(f, lot)));

        Assert.Single(await S.DecisionsAsync(f, lot));
        Assert.Equal([(70, true)], await S.ThresholdsAsync(f, lot));
    }

    [Fact]
    public async Task SV15_no_eligible_voter_opens_nothing_and_asks_admin()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f);
        await using (var db = f.OpenDb())
        {
            // Nhà đầu tư duy nhất lại là người của hộ nuôi: xung đột lợi ích, không được biểu quyết.
            db.OperatorMembers.Add(new OperatorMember { OperatorId = lot.Farmer.OperatorId, UserId = investors[0], MemberRole = "Staff", JoinedAt = f.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        }

        await S.KillAsync(f, lot, crabs.Take(12));
        Assert.Equal("NoVoters", (await S.EvaluateAsync(f, lot)).State);
        Assert.Empty(await S.DecisionsAsync(f, lot));
        Assert.Empty(await S.ThresholdsAsync(f, lot));
        await using (var db = f.OpenDb())
        {
            Assert.True(await db.Alerts.AnyAsync(a => a.BatchId == lot.BatchId && a.AlertType == "SurvivalVote"));
            await db.OperatorMembers.Where(m => m.UserId == investors[0]).ExecuteDeleteAsync();
        }

        Assert.Equal("Opened", (await S.EvaluateAsync(f, lot)).State);
    }

    [Theory]
    [InlineData("NoPolicy", "NotApplicable")]
    [InlineData("Harvesting", "NotStage")]
    [InlineData("Selling", "NotStage")]
    public async Task SV20_old_lots_and_later_stages_do_not_open_automatically(string variant, string expected)
    {
        var (lot, _, crabs) = await S.StockedAsync(f);
        await using (var db = f.OpenDb())
        {
            var batch = db.Batches.Where(b => b.BatchId == lot.BatchId);
            if (variant == "NoPolicy") await batch.ExecuteUpdateAsync(s => s.SetProperty(b => b.SurvivalPolicyVersion, (int?)null));
            else await batch.ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, variant));
        }
        await S.KillAsync(f, lot, crabs.Take(30));

        Assert.Equal(expected, (await S.EvaluateAsync(f, lot)).State);
        Assert.Empty(await S.DecisionsAsync(f, lot));
    }
}
