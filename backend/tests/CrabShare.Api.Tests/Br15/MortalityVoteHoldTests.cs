using System.Net;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using S = CrabShare.Api.Tests.Br15.SurvivalVoteScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>WF3: đang biểu quyết thanh lý sớm thì không chi mốc và không thu hoạch thương phẩm; cùng một sự cố không khoá lại lần hai.</summary>
[Trait("Category", "Database")]
public sealed class MortalityVoteHoldTests(SurvivalVoteFixture f) : IClassFixture<SurvivalVoteFixture>
{
    private async Task<string?> HoldAsync(S.Lot lot)
    {
        await using var db = f.OpenDb();
        return await LiquidationHold.CheckAsync(db, await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == lot.BatchId), CancellationToken.None);
    }

    private async Task<bool> MassMortalityBlocksAsync(S.Lot lot)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await using var db = f.OpenDb();
        var parameters = scope.ServiceProvider.GetRequiredService<PlatformParameters>();
        return (await HoldingService.CheckUnresolvedMassMortalityAsync(db, lot.BatchId, parameters, f.Clock.GetUtcNow(), CancellationToken.None)).Blocking;
    }

    private async Task<long> MortalityAlertAsync(S.Lot lot)
    {
        await using var db = f.OpenDb();
        return await db.Alerts.Where(a => a.BatchId == lot.BatchId && a.AlertType == "Mortality")
            .OrderByDescending(a => a.CareRecordId).Select(a => a.CareRecordId).FirstAsync();
    }

    private async Task<HttpResponseMessage> ResolveAsync(long alertId, string decision)
    {
        using var admin = f.Admin();
        return await Br15Fixture.PostJson(admin, $"/api/admin/alerts/{alertId}/resolve", new { note = "Đã xác minh tại trại", decision });
    }

    private async Task VoteAsync(S.Lot lot, long investor, string choice)
    {
        var open = (await S.DecisionsAsync(f, lot)).Single(d => d.Status == "Open");
        using var client = f.Client(investor, Roles.Investor);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/decisions/{open.DecisionNo}/votes", new { choice }));
    }

    private async Task<(S.Lot Lot, long Investor, IReadOnlyList<string> Crabs)> VotingAsync()
    {
        var (lot, investors, crabs) = await S.StockedAsync(f);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await S.DieAsync(f, lot, crabs.Take(12));
        return (lot, investors[0], crabs);
    }

    [Fact]
    public async Task SV13_an_open_vote_blocks_request_release_send_and_resend()
    {
        var (lot, investor, _) = await VotingAsync();
        long trancheId, instructionId;
        byte trancheNo;
        using var operatorClient = lot.Farmer.Client(f);
        using var admin = f.Admin();
        await using (var db = f.OpenDb())
        {
            var tranche = await db.DisbursementTranches.Where(t => t.BatchId == lot.BatchId).OrderBy(t => t.TrancheNo).FirstAsync();
            (trancheId, trancheNo) = (tranche.PaymentRecordId, tranche.TrancheNo);
        }

        var request = await Br15Fixture.PostJson(operatorClient, $"/api/batches/{lot.Code}/tranches/{trancheNo}/request", new { });
        Assert.Equal("tranche.liquidation_vote_pending", await Br15Fixture.ErrorCode(request));

        await using (var db = f.OpenDb())
            await db.DisbursementTranches.Where(t => t.PaymentRecordId == trancheId).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, "Requested"));
        var release = await Br15Fixture.PostJson(admin, $"/api/admin/tranches/{trancheId}/release", new { });
        Assert.Equal("tranche.liquidation_vote_pending", await Br15Fixture.ErrorCode(release));

        await using (var db = f.OpenDb())
        {
            var now = f.Clock.GetUtcNow();
            var account = await db.BatchAccounts.Where(a => a.BatchId == lot.BatchId).Select(a => a.BatchRecordId).SingleAsync();
            var payout = await db.PayoutAccounts.Where(p => p.OwnerOperatorId == lot.Farmer.OperatorId).Select(p => p.UserRecordId).FirstAsync();
            var instruction = new PaymentInstruction
            {
                BatchAccountId = account, InstructionType = "Disbursement", Amount = 1_000_000, PayoutAccountId = payout, TrancheId = trancheId,
                Status = "Created", BeneficiaryNote = "Giải ngân đợt 1", CreatedAt = now, UpdatedAt = now,
            };
            db.PaymentInstructions.Add(instruction);
            await db.SaveChangesAsync();
            instructionId = instruction.PaymentRecordId;
        }
        var send = await Br15Fixture.PostJson(admin, $"/api/admin/payment-instructions/{instructionId}/send", new { });
        Assert.Equal("payment.liquidation_vote_pending", await Br15Fixture.ErrorCode(send));
        await using (var db = f.OpenDb())
            await db.PaymentInstructions.Where(i => i.PaymentRecordId == instructionId).ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, "Failed"));
        var resend = await Br15Fixture.PostJson(admin, $"/api/admin/payment-instructions/{instructionId}/send", new { });
        Assert.Equal("payment.liquidation_vote_pending", await Br15Fixture.ErrorCode(resend));

        await VoteAsync(lot, investor, "No");
        Assert.Null(await HoldAsync(lot));
    }

    [Fact]
    public async Task A_crossed_mark_without_a_vote_still_holds_payouts()
    {
        var (lot, _, crabs) = await S.StockedAsync(f);
        await S.KillAsync(f, lot, crabs.Take(12)); // chưa đánh giá lần nào

        Assert.Contains("70%", await HoldAsync(lot));
        Assert.Empty(await S.DecisionsAsync(f, lot));
    }

    [Fact]
    public async Task SV11_admin_continue_does_not_release_an_open_vote()
    {
        var (lot, _, _) = await VotingAsync();

        Assert.Equal(HttpStatusCode.OK, (await ResolveAsync(await MortalityAlertAsync(lot), "Continue")).StatusCode);

        Assert.NotNull(await HoldAsync(lot));
    }

    [Fact]
    public async Task SV11_investors_continuing_after_an_admin_stop_unblocks_that_incident_but_not_new_ones()
    {
        var (lot, investor, crabs) = await VotingAsync();
        var vote = Assert.Single(await S.DecisionsAsync(f, lot));
        var incident = await MortalityAlertAsync(lot);
        Assert.Equal(incident, vote.IncidentAlertId); // một sự cố, một cảnh báo, một phiếu
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await ResolveAsync(incident, "Stop")).StatusCode);
        Assert.True(await MassMortalityBlocksAsync(lot));

        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await VoteAsync(lot, investor, "No");
        Assert.False(await MassMortalityBlocksAsync(lot));

        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await S.DieAsync(f, lot, crabs.Skip(12).Take(1));
        Assert.True(await MassMortalityBlocksAsync(lot));
    }

    [Fact]
    public async Task SV11_a_vote_nobody_answered_does_not_clear_an_admin_stop()
    {
        var (lot, _, _) = await VotingAsync();
        var incident = await MortalityAlertAsync(lot);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        await ResolveAsync(incident, "Stop");
        Assert.Equal("alerts.status_changed", await Br15Fixture.ErrorCode(await ResolveAsync(incident, "Continue")));

        for (var i = 0; i < 2; i++)
        {
            f.Clock.Advance(TimeSpan.FromHours(73));
            await using var scope = f.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().CloseExpiredAsync(CancellationToken.None);
        }
        Assert.True(await MassMortalityBlocksAsync(lot));

        // Đã có kết quả ghi nhận: Admin đánh giá lại được.
        Assert.Equal(HttpStatusCode.OK, (await ResolveAsync(incident, "Continue")).StatusCode);
        Assert.False(await MassMortalityBlocksAsync(lot));
    }

    [Fact]
    public async Task SV21_normal_harvest_waits_for_the_vote_and_liquidation_harvest_is_not_held()
    {
        var (lot, investor, _) = await VotingAsync();
        using var operatorClient = lot.Farmer.Client(f);

        await Br15Scenario.ArriveInspectorAsync(f, lot.Code);
        var blocked = await Br15Fixture.PostJson(operatorClient, $"/api/batches/{lot.Code}/start-harvest", new { });
        Assert.Equal("grading.harvest_vote_pending", await Br15Fixture.ErrorCode(blocked));

        await VoteAsync(lot, investor, "Yes");
        var after = await Br15Fixture.PostJson(operatorClient, $"/api/batches/{lot.Code}/start-harvest", new { });
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }
}
