using System.Net;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Kiểm thử Lỗi 4, 5, 6 (ID 13–16, 20–24): thanh lý sớm, phạm vi quyết định, tự mở biểu quyết dư, hồ sơ Admin 24h, đối soát hoá đơn đa thương lái.</summary>
[Trait("Category", "Database")]
public sealed partial class EarlyLiquidationAndDirectSaleTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private async Task<(Br15Scenario.BatchHandle Batch, List<string> CrabCodes, long InvestorId, HttpClient Farmer, HttpClient Admin)> SeedSellingPBatchAsync(bool expired14d, int crabCount = 4, int? startedDaysAgo = null, bool equalCapital = false)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var investor = await Br15Scenario.CustomerAsync(f);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        await Br15Scenario.InvestAsync(f, batch.Code, investor.UserId);
        // Các Lô thử ở đây chỉ có vài con: để một đơn tối thiểu là 1 con cho vẫn đủ để biểu quyết và giảm giá.
        await SetMinOrderCrabsAsync(1);
        var codes = new List<string>();
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var started = startedDaysAgo is { } ago ? now.AddDays(-ago) : expired14d ? now.AddDays(-15) : now.AddDays(-2);
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.Status, "Selling")
                .SetProperty(b => b.SellingStartedAt, started)
                .SetProperty(b => b.CapitalClosedAt, started.AddDays(-20))
                .SetProperty(b => b.OfftakeBuyerPartyId, (long?)null));
            if (equalCapital)
                await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed").ExecuteUpdateAsync(u => u.SetProperty(c => c.Amount, 1_000_000m));
            var contribs = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed")
                .GroupBy(c => c.InvestorId).Select(g => new { InvestorId = g.Key, Amount = g.Sum(x => x.Amount) }).ToListAsync();
            foreach (var c in contribs)
                db.CapitalShares.Add(new CapitalShare { BatchId = batch.BatchId, InvestorId = c.InvestorId, ConfirmedAmount = c.Amount, SnapshottedAt = now, CreatedAt = now });
            var specId = await db.ProductSpecifications.Where(s => s.SpecCode == "FAT-L-G1").Select(s => s.OfferRecordId).SingleAsync();
            var ruleSetId = await db.GradeRuleSets.Select(r => r.GradingRuleId).FirstAsync();
            var raw = await Br15Scenario.ReceiveAsync(db, batch.BatchId, batch.Farmer.UserId, crabCount, "Graded");
            foreach (var code in raw)
            {
                var crab = await db.CrabUnits.SingleAsync(c => c.CrabCode == code);
                var ms = new MeasurementSession
                {
                    SessionNo = $"MS{Guid.NewGuid():N}"[..12].ToUpperInvariant(), BatchId = batch.BatchId, CrabUnitId = crab.CrabUnitId,
                    Procedure = "Manual", OpenedBy = batch.Farmer.UserId, OpenedAt = now, Status = "Measured", WeightG = 400, CreatedAt = now, UpdatedAt = now,
                };
                db.MeasurementSessions.Add(ms);
                await db.SaveChangesAsync();
                db.GradeDecisions.Add(new GradeDecision
                {
                    DecisionNo = $"GD{Guid.NewGuid():N}"[..12].ToUpperInvariant(), CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId,
                    MeasurementSessionId = ms.MeasurementRecordId, RuleSetId = ruleSetId, VersionNo = 1, IsCurrent = true, Status = "Approved", LiveStatus = "Alive", FoodSafety = "Pass",
                    FinalSize = "L", FinalGrade = "G1", SpecId = specId, WeightG = 400, DecidedBy = batch.Farmer.UserId, DecidedAt = now, CreatedAt = now, UpdatedAt = now,
                });
                codes.Add(code);
            }
            await db.SaveChangesAsync();
        }
        return (batch, codes, investor.UserId, batch.Farmer.Client(f), f.Admin());
    }

    private async Task SetMinOrderCrabsAsync(int crabs)
    {
        await using var db = f.OpenDb();
        await db.Database.ExecuteSqlAsync($"INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note) VALUES ('MinOrderCrabs', {crabs}, SYSDATETIMEOFFSET(), N'Test')");
    }

    [Fact]
    public async Task A_leftover_smaller_than_one_order_is_split_at_the_deadline_without_a_vote_or_discount()
    {
        var (batch, codes, _, _, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2, startedDaysAgo: 13);
        await SetMinOrderCrabsAsync(3);
        await AutoOpenAsync();
        Assert.Empty(await SurplusVotesAsync(batch.BatchId));
        Assert.Equal(0, await SplitDueAsync()); // còn hạn bán

        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddDays(-14).AddMinutes(-1)));
        await AutoOpenAsync();
        Assert.Empty(await SurplusVotesAsync(batch.BatchId));
        Assert.Equal(1, await SplitDueAsync());
        await using var check = f.OpenDb();
        var orders = await check.SalesOrders.Where(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType).Select(o => o.OrderId).ToListAsync();
        Assert.Equal(codes.Count, await check.InventoryAllocations.CountAsync(a => orders.Contains(a.OrderId) && a.ReleasedAt == null));
    }

    private async Task AutoOpenAsync()
    {
        using var scope = f.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().AutoOpenSurplusVotesAsync(default);
    }

    private async Task<List<CollectiveDecision>> SurplusVotesAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await db.CollectiveDecisions.AsNoTracking().Where(d => d.BatchId == batchId && d.DecisionKind == "SurplusSale").OrderBy(d => d.BatchRecordId).ToListAsync();
    }

    private async Task<System.Text.Json.JsonElement?> WholesaleLotAsync(HttpClient client, string code)
        => (await Br15Fixture.Body(await client.GetAsync("/api/wholesale"))).EnumerateArray()
            .Where(l => l.GetProperty("batchCode").GetString() == code).Select(l => (System.Text.Json.JsonElement?)l).SingleOrDefault();

    [Fact]
    public async Task Surplus_vote_opens_only_in_the_last_two_days_and_no_votes_start_a_discount_round_closed_to_the_lots_investors()
    {
        var (batch, codes, investorId, farmer, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2);
        // Không ai tự mở biểu quyết cua còn lại; hệ thống mở ở 2 ngày cuối hạn bán.
        Assert.Equal("decision.surplus_auto_only", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/decisions",
            new { kind = "SurplusSale", proposal = "Đề nghị biểu quyết sớm.", votingHours = 24 })));
        await AutoOpenAsync();
        Assert.Empty(await SurplusVotesAsync(batch.BatchId)); // còn 12 ngày bán

        // Còn 1 ngày: mở đúng một phiếu, đóng đúng hạn bán; trong lúc biểu quyết vẫn bán giá gốc.
        var close = DateTimeOffset.UtcNow.AddDays(1);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, close.AddDays(-14)));
        await AutoOpenAsync();
        await AutoOpenAsync();
        var vote = Assert.Single(await SurplusVotesAsync(batch.BatchId));
        Assert.Equal("Open", vote.Status);
        Assert.True(Math.Abs((vote.ClosesAt - close).TotalSeconds) < 2);
        await using (var db = f.OpenDb())
            Assert.Equal(2, await db.DecisionCrabScopes.CountAsync(s => s.DecisionId == vote.BatchRecordId && s.ScopeStatus == "Eligible"));
        var view = (await farmer.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/batches/{batch.Code}/decisions")).EnumerateArray()
            .Single(d => d.GetProperty("kind").GetString() == "SurplusSale").GetProperty("facts");
        Assert.Equal(2, view.GetProperty("unsold").EnumerateArray().Sum(g => g.GetProperty("crabs").GetInt32()));
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f, investor: false);
        var before = Assert.NotNull(await WholesaleLotAsync(buyer, batch.Code));
        var original = before.GetProperty("items")[0].GetProperty("pricePerKg").GetInt64();
        Assert.Equal(System.Text.Json.JsonValueKind.Null, before.GetProperty("discountPct").ValueKind);

        // Hết hạn bán, không ai bỏ phiếu: giảm giá (mặc định), bán thêm 7 ngày, trả trước 100 %.
        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddDays(-14).AddMinutes(-1)));
            await db.CollectiveDecisions.Where(d => d.BatchRecordId == vote.BatchRecordId)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.OpenedAt, DateTimeOffset.UtcNow.AddHours(-48)).SetProperty(d => d.ClosesAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().CloseExpiredAsync(default);
        vote = Assert.Single(await SurplusVotesAsync(batch.BatchId));
        Assert.Equal("Passed", vote.Status);
        Assert.Equal("NoVotes", vote.CloseReason);
        var lot = Assert.NotNull(await WholesaleLotAsync(buyer, batch.Code));
        Assert.Equal(20m, lot.GetProperty("discountPct").GetDecimal());
        Assert.Equal(100m, lot.GetProperty("depositRatePct").GetDecimal());
        Assert.Equal(SurplusRound.DiscountedPrice(original, 20m), lot.GetProperty("items")[0].GetProperty("pricePerKg").GetInt64());
        var endsAt = lot.GetProperty("discountEndsAt").GetDateTimeOffset();
        Assert.True(Math.Abs((endsAt - DateTimeOffset.UtcNow.AddDays(7)).TotalMinutes) < 5);

        // Nhà đầu tư của Lô không mua trong đợt giảm giá của chính Lô mình.
        using var investor = f.Client(investorId, Roles.Customer);
        Assert.Equal("wholesale.discount_investor", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(investor, "/api/wholesale/orders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId, receiveAt = DateTimeOffset.UtcNow.AddDays(1),
            lines = new[] { new { specCode = "FAT-L-G1", crabs = 2 } },
        })));
    }

    [Fact]
    public async Task Sold_out_cancels_the_vote_and_crabs_that_come_back_after_the_deadline_get_the_default_discount()
    {
        var (batch, codes, _, _, _) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2, startedDaysAgo: 13);
        await AutoOpenAsync();
        Assert.Equal("Open", Assert.Single(await SurplusVotesAsync(batch.BatchId)).Status);

        // Bán hết giữa lúc biểu quyết: không còn gì để giảm giá hay chia.
        await using (var db = f.OpenDb())
            await db.CrabUnits.Where(c => c.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Sold"));
        await AutoOpenAsync();
        var cancelled = Assert.Single(await SurplusVotesAsync(batch.BatchId));
        Assert.Equal(("Cancelled", "SoldOut"), (cancelled.Status, cancelled.CloseReason));

        // Qua hạn bán thì một con khách trả về: không có kết quả nào nên áp dụng mặc định giảm giá, đủ 7 ngày tính từ lúc áp dụng.
        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddDays(-15)));
            await db.CrabUnits.Where(c => c.CrabCode == codes[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Returned"));
        }
        await AutoOpenAsync();
        await AutoOpenAsync();
        var votes = await SurplusVotesAsync(batch.BatchId);
        Assert.Equal(2, votes.Count);
        Assert.Equal(("Passed", "NoResult"), (votes[1].Status, votes[1].CloseReason));
        await using (var db = f.OpenDb())
        {
            using var scope = f.Factory.Services.CreateScope();
            var parameters = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Common.Parameters.PlatformParameters>();
            var round = Assert.IsType<DiscountRound>(await SurplusRound.DiscountAsync(db, parameters, await db.Batches.SingleAsync(b => b.BatchId == batch.BatchId), default));
            Assert.True(round.IsActive(DateTimeOffset.UtcNow));
            Assert.True(Math.Abs((round.EndsAt - DateTimeOffset.UtcNow.AddDays(7)).TotalMinutes) < 5);
        }
    }

    [Fact]
    public async Task ID13_ID14_EarlyLiquidation_cancels_unreceived_PO_and_advances_0crab_batch()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var investor = await Br15Scenario.CustomerAsync(f);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        await Br15Scenario.InvestAsync(f, batch.Code, investor.UserId);
        using var farmer = batch.Farmer.Client(f);
        using var investorClient = f.Client(investor.UserId, Roles.Investor);

        long poId;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.Status, "Sourcing")
                .SetProperty(b => b.CapitalClosedAt, now));
            db.CapitalShares.Add(new CapitalShare { BatchId = batch.BatchId, InvestorId = investor.UserId, ConfirmedAmount = 100 * Br15Scenario.CostPerCrab, SnapshottedAt = now, CreatedAt = now });
            var supplier = new Party { LegalName = $"Vựa TL {f.Next()}", PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now };
            db.Parties.Add(supplier);
            await db.SaveChangesAsync();
            var po = new ProcurementOrder
            {
                PoNo = $"PO{Guid.NewGuid():N}"[..12], BatchId = batch.BatchId, SupplierPartyId = supplier.PartyId,
                OrderedOn = DateOnly.FromDateTime(now.UtcDateTime), AgreedSpec = "Cua thịt", Quantity = 20, UnitPrice = 250_000,
                Status = "Ordered", CreatedBy = batch.Farmer.UserId, CreatedAt = now, UpdatedAt = now,
            };
            db.ProcurementOrders.Add(po);
            db.SalesOrders.Add(new SalesOrder
            {
                OrderNo = $"PD{Guid.NewGuid():N}"[..12], CustomerId = investor.UserId, BatchId = batch.BatchId, OrderType = "PreOrder",
                Status = "PendingDeposit", TotalAmount = 1_000_000, DepositAmount = 200_000, RecipientName = "Khách", RecipientPhone = "0900000000",
                ShippingAddress = "Địa chỉ", PlacedAt = now, CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
            poId = po.SupplyRecordId;
        }

        // Mở biểu quyết thanh lý sớm và bỏ phiếu Yes (chỉ có 1 NĐT đủ quyền -> Passed ngay)
        var dec = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/decisions",
            new { kind = "EarlyLiquidation", proposal = "Thanh lý sớm do nguồn cua đầu vào không đạt.", votingHours = 24 }));
        var decNo = dec.GetProperty("decisionNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(investorClient, $"/api/decisions/{decNo}/votes", new { choice = "Yes" }));

        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == batch.BatchId);
            var d = await db.CollectiveDecisions.SingleAsync(x => x.DecisionNo == decNo);
            Assert.Equal("Liquidating", b.Status);
            // Không còn con cua trống vẫn phải ghi mốc QC xong, nếu không cua quay về sau này sẽ kẹt.
            Assert.NotNull(await db.CollectiveDecisions.Where(d => d.BatchRecordId == b.LiquidationDecisionId).Select(d => d.ScopeLockedAt).SingleAsync());
            Assert.Equal("Sourcing", b.LiquidationPreviousStatus);
            Assert.Equal(d.BatchRecordId, b.LiquidationDecisionId);
            Assert.Equal("Cancelled", await db.ProcurementOrders.Where(p => p.SupplyRecordId == poId).Select(p => p.Status).SingleAsync());
            Assert.Equal(0, await db.SalesOrders.CountAsync(o => o.BatchId == batch.BatchId && o.Status == "PendingDeposit"));
        }

        // Lô Liquidating 0 con cua nhưng đã hết nghĩa vụ -> AdvanceAsync chuyển sang AwaitingSettlement
        using (var scope = f.Factory.Services.CreateScope())
        {
            var readiness = scope.ServiceProvider.GetRequiredService<SettlementReadinessService>();
            var moved = await readiness.AdvanceAsync(default);
            Assert.True(moved >= 1);
        }
        await using (var db = f.OpenDb())
            Assert.Equal("AwaitingSettlement", await db.Batches.Where(b => b.BatchId == batch.BatchId).Select(b => b.Status).SingleAsync());
    }
}
