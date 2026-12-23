using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static CrabShare.Api.Tests.Br15.SurvivalVoteScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Hướng dẫn WF3 §6.3: lô không còn cua sống thì dừng nuôi và đối soát, không biểu quyết bán (SV08, SV18).</summary>
[Trait("Category", "Database")]
public sealed class MortalityVoteDepletionTests(SurvivalVoteFixture f) : IClassFixture<SurvivalVoteFixture>
{
    [Fact]
    public async Task SV08_last_death_cancels_open_vote_keeps_ballots_and_stops_farming_once()
    {
        // Hai nhà đầu tư nửa vốn: một người bầu thì phiếu vẫn mở (đúng 50% chưa đóng sớm).
        var (lot, investors, crabs) = await StockedAsync(f, 10, 5, 5);
        var created = await DisbursementAsync(lot, "Created", 1_000_000);
        await HoldingAsync(lot);

        await KillAsync(f, lot, crabs.Take(9));
        Assert.Equal("Opened", (await EvaluateAsync(f, lot)).State);
        var open = Assert.Single(await DecisionsAsync(f, lot));
        await VoteAsync(open.DecisionNo, investors[0], "No");

        await DieAsync(f, lot, crabs.Skip(9));

        var decision = Assert.Single(await DecisionsAsync(f, lot));
        Assert.Equal("Cancelled", decision.Status);
        Assert.Equal("NoLiveStock", decision.CloseReason);
        Assert.Equal(10, decision.DeadAtClose);
        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.Votes.CountAsync(v => v.DecisionId == decision.BatchRecordId));
            var batch = await db.Batches.SingleAsync(b => b.BatchId == lot.BatchId);
            Assert.Equal("ClosingNoStock", batch.Status);
            Assert.NotNull(batch.StockDepletedAt);
            Assert.Null(batch.LiquidationStartedAt);
            Assert.Equal("Closed", (await db.HoldingOperations.SingleAsync(h => h.BatchId == lot.BatchId)).Status);
            Assert.False(await db.DisbursementTranches.AnyAsync(t => t.BatchId == lot.BatchId &&
                (t.Status == "Planned" || t.Status == "Requested" || t.Status == "NeedsExplanation")));
            Assert.Equal("Cancelled", (await db.PaymentInstructions.SingleAsync(i => i.PaymentRecordId == created)).Status);
            Assert.False(await db.SalesOrders.AnyAsync(o => o.BatchId == lot.BatchId && o.OrderType != "PreOrder"));
            Assert.False(await db.RevenueLines.AnyAsync(r => r.BatchId == lot.BatchId));
            Assert.True(await db.Alerts.AnyAsync(a => a.BatchId == lot.BatchId && a.AlertType == "SurvivalVote" &&
                a.Message.Contains("không còn cua sống")));
        }

        var stoppedAt = await DepletedAtAsync(lot);
        Assert.Equal("NotApplicable", (await EvaluateAsync(f, lot)).State);
        Assert.Equal(stoppedAt, await DepletedAtAsync(lot));
        Assert.Single(await DecisionsAsync(f, lot));
    }

    [Fact]
    public async Task SV08_nothing_alive_when_intake_is_finalised_opens_no_vote_and_closes_farming()
    {
        var lot = await ApprovedAsync(f, planned: 10);
        await FundAsync(f, lot, 10);
        var crabs = await IntakeAsync(f, lot, 10, finalized: false);
        await KillAsync(f, lot, crabs);
        Assert.Equal("IntakePending", (await EvaluateAsync(f, lot)).State);
        await FinaliseIntakeAsync(lot);

        Assert.Equal("AllDead", (await EvaluateAsync(f, lot)).State);

        Assert.Empty(await DecisionsAsync(f, lot));
        Assert.Empty(await ThresholdsAsync(f, lot));
        await using var db = f.OpenDb();
        var batch = await db.Batches.SingleAsync(b => b.BatchId == lot.BatchId);
        Assert.Equal("ClosingNoStock", batch.Status);
        Assert.Equal(10, batch.SurvivalBaseCount);
        Assert.False(await db.SalesOrders.AnyAsync(o => o.BatchId == lot.BatchId));
    }

    [Fact]
    public async Task SV18_all_dead_refunds_the_undelivered_deposit_once_and_keeps_the_supplier_debt()
    {
        var lot = await ApprovedAsync(f, planned: 40);
        var customer = await Br15Scenario.CustomerAsync(f);
        var orderNo = "";
        await FundAsync(f, lot, beforeClose: async () => orderNo = await DepositedOfftakeAsync(lot, customer, 10), 40);
        var crabs = await IntakeAsync(f, lot, 40);
        const long released = 2_000_000;
        await DisbursementAsync(lot, "Succeeded", released);
        await SupplierDebtAsync(lot, 4_000_000);

        await KillAsync(f, lot, crabs);
        await EvaluateAsync(f, lot);
        await EvaluateAsync(f, lot);

        long orderId;
        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == orderNo);
            orderId = order.OrderId;
            var refund = Assert.Single(await db.PaymentInstructions
                .Where(i => i.InstructionType == "Refund" && i.OrderId == orderId).ToListAsync());
            Assert.Equal(order.DepositAmount, refund.Amount);
            Assert.NotEqual("Forfeited", order.Status);
            Assert.Equal(1, await db.SupplierPayables.CountAsync(p => p.BatchId == lot.BatchId));
            await db.PaymentInstructions.Where(i => i.PaymentRecordId == refund.PaymentRecordId)
                .ExecuteUpdateAsync(u => u.SetProperty(i => i.Status, "Succeeded"));
        }

        // Còn nợ vựa thì chưa được chờ quyết toán, càng không đóng Lô.
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SettlementReadinessService>().AdvanceAsync(default);
        var app = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
        var batch = await app.Batches.SingleAsync(b => b.BatchId == lot.BatchId);
        Assert.Equal("ClosingNoStock", batch.Status);

        // Vốn chưa giải ngân không tính là chi phí đã dùng.
        var figures = await scope.ServiceProvider.GetRequiredService<SettlementService>().FiguresAsync(batch, default);
        Assert.Equal(released, figures.Deductible);
        Assert.True(figures.StandardDeductible > released);
        Assert.False(figures.AppliesSeedSavings4B);
    }

    [Fact]
    public async Task SV08_open_goods_receipt_keeps_the_lot_open_and_holds_disbursement()
    {
        var (lot, _, crabs) = await StockedAsync(f, planned: 10);
        Assert.Equal("NothingToDo", (await EvaluateAsync(f, lot)).State);
        await using (var db = f.OpenDb())
        {
            var done = await db.GoodsReceipts.FirstAsync(r => r.BatchId == lot.BatchId);
            db.GoodsReceipts.Add(new GoodsReceipt
            {
                ReceiptNo = $"GR{Guid.NewGuid():N}"[..12], SupplyLotId = done.SupplyLotId, BatchId = lot.BatchId,
                ReceivedAt = f.Clock.GetUtcNow(), ReceivedBy = lot.Farmer.UserId, Status = "Inspecting", CreatedAt = f.Clock.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        }
        await KillAsync(f, lot, crabs);

        Assert.Equal("AllDead", (await EvaluateAsync(f, lot)).State);

        await using var scope = f.Factory.Services.CreateAsyncScope();
        var app = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
        var batch = await app.Batches.SingleAsync(b => b.BatchId == lot.BatchId);
        Assert.Equal("InProduction", batch.Status);
        Assert.Null(batch.StockDepletedAt);
        Assert.Contains("không còn cua sống", await LiquidationHold.CheckAsync(app, batch, default));
    }

    [Fact]
    public async Task SV08_lot_without_the_survival_policy_also_stops_when_the_last_crab_dies()
    {
        var (lot, _, crabs) = await StockedAsync(f, planned: 10);
        await DropSurvivalPolicyAsync(f, lot.BatchId);

        await DieAsync(f, lot, crabs);

        Assert.Empty(await DecisionsAsync(f, lot));
        await using var check = f.OpenDb();
        Assert.Equal("ClosingNoStock", (await check.Batches.SingleAsync(b => b.BatchId == lot.BatchId)).Status);
    }

    private async Task VoteAsync(string decisionNo, long investorId, string choice)
    {
        using var client = f.Client(investorId, CrabShare.Api.Common.Auth.Roles.Investor);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/decisions/{decisionNo}/votes", new { choice }));
    }

    private async Task<DateTimeOffset?> DepletedAtAsync(Lot lot)
    {
        await using var db = f.OpenDb();
        return (await db.Batches.SingleAsync(b => b.BatchId == lot.BatchId)).StockDepletedAt;
    }

    private async Task<long> DisbursementAsync(Lot lot, string status, long amount)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == lot.BatchId);
        var tranche = await db.DisbursementTranches.Where(t => t.BatchId == lot.BatchId && t.Status == "Planned")
            .OrderBy(t => t.TrancheNo).FirstAsync();
        var instruction = new PaymentInstruction
        {
            BatchAccountId = account.BatchRecordId, InstructionType = "Disbursement", Amount = amount, TrancheId = tranche.PaymentRecordId,
            BeneficiaryNote = "test", Status = status, CreatedAt = now, UpdatedAt = now,
        };
        db.PaymentInstructions.Add(instruction);
        await db.SaveChangesAsync();
        return instruction.PaymentRecordId;
    }

    private async Task HoldingAsync(Lot lot)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        db.HoldingOperations.Add(new HoldingOperation
        {
            HoldingCode = $"HO{Guid.NewGuid():N}"[..12], BatchId = lot.BatchId, Method = "Hộp RAS", StockedAt = now,
            ExpectedEndDate = DateOnly.FromDateTime(now.UtcDateTime).AddDays(30), ResponsibleUserId = lot.Farmer.UserId,
            Status = "Active", CreatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private async Task FinaliseIntakeAsync(Lot lot)
    {
        await using var db = f.OpenDb();
        var po = await db.ProcurementOrders.Where(p => p.BatchId == lot.BatchId && p.Status != "Cancelled")
            .OrderBy(p => p.SupplyRecordId).FirstAsync();
        po.Status = "Received";
        po.DueDateStatus = "Locked";
        po.IntakeFinalizedAt = f.Clock.GetUtcNow();
        await db.SaveChangesAsync();
    }

    private async Task<string> DepositedOfftakeAsync(Lot lot, Br15Scenario.Customer customer, int crabs)
    {
        await Br15Scenario.InvestAsync(f, lot.Code, customer.UserId);
        using var buyer = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders", new
        {
            batchCode = lot.Code, deliverySiteId = customer.SiteId,
            lines = new[] { new { specCode = "FAT-XXL-G1", mode = "ByCount", qtyCrabs = crabs } },
        }));
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        return order.GetProperty("orderNo").GetString()!;
    }

    private async Task SupplierDebtAsync(Lot lot, long amount)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var po = await db.ProcurementOrders.Where(p => p.BatchId == lot.BatchId && p.Status != "Cancelled")
            .OrderBy(p => p.SupplyRecordId).FirstAsync();
        var receiptId = (await db.GoodsReceipts.FirstAsync(r => r.BatchId == lot.BatchId)).SupplyRecordId;
        var due = DateOnly.FromDateTime(now.UtcDateTime).AddDays(7);
        db.SupplierPayables.Add(new SupplierPayable
        {
            PayableNo = $"PN{Guid.NewGuid():N}"[..20], ParentSupplyRecordId = po.SupplyRecordId, BatchId = lot.BatchId,
            SupplierPartyId = po.SupplierPartyId, AcceptedCount = 40, AcceptedWeightExactG = 16_000, UnitPrice = 250_000,
            PrincipalAmountVnd = amount, CompletedAt = now, CreditDays = 7, CreatedAt = now, UpdatedAt = now,
            RelatedSupplyRecordId = receiptId, OriginalDueDate = due, EffectiveDueDate = due,
        });
        await db.SaveChangesAsync();
    }
}
