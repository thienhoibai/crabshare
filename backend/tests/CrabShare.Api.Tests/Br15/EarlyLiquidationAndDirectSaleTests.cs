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
    private async Task<(Br15Scenario.BatchHandle Batch, List<string> CrabCodes, long InvestorId, HttpClient Farmer, HttpClient Admin)> SeedSellingPBatchAsync(bool expired14d, int crabCount = 4)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var investor = await Br15Scenario.CustomerAsync(f);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        await Br15Scenario.InvestAsync(f, batch.Code, investor.UserId);
        var codes = new List<string>();
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var started = expired14d ? now.AddDays(-15) : now.AddDays(-2);
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.Status, "Selling")
                .SetProperty(b => b.SellingStartedAt, started)
                .SetProperty(b => b.CapitalClosedAt, started.AddDays(-20))
                .SetProperty(b => b.OfftakeBuyerPartyId, (long?)null));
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

    [Fact]
    public async Task ID15_ID16_SurplusVote_auto_opens_once_and_rejection_opens_24h_admin_case()
    {
        var (batch, codes, _, farmer, admin) = await SeedSellingPBatchAsync(expired14d: false, crabCount: 2);
        // Trước hạn 14 ngày không mở biểu quyết bán phần dư
        var tooEarly = await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/decisions",
            new { kind = "SurplusSale", proposal = "Đề nghị mở bán phần dư sớm hơn hạn 14 ngày.", votingHours = 24 });
        Assert.Equal("decision.sales_window_open", await Br15Fixture.ErrorCode(tooEarly));

        // Quá 14 ngày: AutoOpenSurplusVotesAsync mở đúng 1 biểu quyết với decision_crab_scope
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddDays(-16)));
        using (var scope = f.Factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>();
            Assert.Equal(1, await svc.AutoOpenSurplusVotesAsync(default));
            Assert.Equal(0, await svc.AutoOpenSurplusVotesAsync(default));
        }

        await using (var db = f.OpenDb())
        {
            var dec = await db.CollectiveDecisions.SingleAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale");
            Assert.Equal(2, await db.DecisionCrabScopes.CountAsync(s => s.DecisionId == dec.BatchRecordId && s.ScopeStatus == "Eligible"));
            Assert.NotNull(dec.ScopeSummaryJson);
            // Trang biểu quyết phải cho biết còn bao nhiêu cua, Lô có bao nhiêu nhà đầu tư và vốn.
            var view = (await farmer.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/batches/{batch.Code}/decisions")).EnumerateArray()
                .Single(d => d.GetProperty("kind").GetString() == "SurplusSale").GetProperty("facts");
            Assert.Equal(2, view.GetProperty("unsold").EnumerateArray().Sum(g => g.GetProperty("crabs").GetInt32()));
            Assert.Equal(await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId), view.GetProperty("totalCrabs").GetInt32());
            Assert.Equal(await db.CapitalShares.CountAsync(s => s.BatchId == batch.BatchId), view.GetProperty("investorCount").GetInt32());
            Assert.True(view.GetProperty("totalCapital").GetInt64() > 0);
            dec.OpenedAt = DateTimeOffset.UtcNow.AddHours(-10);
            dec.ClosesAt = DateTimeOffset.UtcNow.AddMinutes(-1); // 0 phiếu -> Rejected
            await db.SaveChangesAsync();
        }
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().CloseExpiredAsync(default);

        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == batch.BatchId);
            Assert.Equal("PendingReview", b.SurplusAdminCaseStatus);
            b.SurplusAdminDueAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        using (var scope = f.Factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().EscalateOverdueSurplusCasesAsync(default));

        var resolved = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/surplus-cases/{batch.Code}/resolve",
            new { note = "Admin đã ghi nhận hướng xử lý ngoài." }));
        Assert.Equal("Resolved", resolved.GetProperty("caseStatus").GetString());
    }

    [Fact]
    public async Task ID20_ID24_Multi_invoice_direct_sale_requires_evidence_before_revenue_and_flags_mismatch()
    {
        var (batch, codes, _, farmer, admin) = await SeedSellingPBatchAsync(expired14d: true, crabCount: 2);
        using (var scope = f.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().AutoOpenSurplusVotesAsync(default);
        long decId;
        await using (var db = f.OpenDb())
        {
            var dec = await db.CollectiveDecisions.SingleAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale");
            decId = dec.BatchRecordId;
            dec.Status = "Passed"; dec.DecidedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        // Hoá đơn 1: 1 con đầu, giá thương lái A
        var inv1 = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Thương lái A", crabCodes = new[] { codes[0] }, pricePerKg = 350_000 }));
        var orderNo1 = inv1.GetProperty("orderNo").GetString()!;
        Assert.Equal(decId, inv1.GetProperty("decisionId").GetInt64());

        // Không được bán trùng cùng 1 con cua
        var dup = await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Thương lái B", crabCodes = new[] { codes[0] }, pricePerKg = 360_000 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, dup.StatusCode);

        // Thanh toán đúng tiền nhưng chưa có bằng chứng bàn giao -> PaidPendingEvidence, chưa ghi doanh thu
        var ref1 = inv1.GetProperty("payment").GetProperty("referenceCode").GetString()!;
        await Br15Scenario.PayAsync(f, ref1);
        await using (var db = f.OpenDb())
        {
            var o1 = await db.SalesOrders.SingleAsync(o => o.OrderNo == orderNo1);
            Assert.Equal("PaidPendingEvidence", o1.ReconciliationStatus);
            Assert.Equal(0, await db.RevenueLines.CountAsync(r => r.OrderId == o1.OrderId));
        }

        // Bổ sung bằng chứng bàn giao -> Reconciled, Completed, cua Sold, doanh thu ghi đúng 1 lần
        long evId;
        await using (var db = f.OpenDb())
        {
            var ev = new Evidence { MediaType = "Photo", FileUri = "test/handover.jpg", Sha256 = new string('a', 64), Source = "InAppCapture", CapturedAt = DateTimeOffset.UtcNow, ReceivedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow, BatchId = batch.BatchId };
            db.Evidences.Add(ev);
            await db.SaveChangesAsync();
            evId = ev.EvidenceRecordId;
        }
        var done1 = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/direct-sales/{orderNo1}/delivery-evidence", new { deliveryEvidenceId = evId }));
        Assert.Equal("Completed", done1.GetProperty("status").GetString());
        Assert.Equal("Reconciled", done1.GetProperty("reconciliationStatus").GetString());
        await using (var db = f.OpenDb())
        {
            var o1 = await db.SalesOrders.SingleAsync(o => o.OrderNo == orderNo1);
            Assert.Equal(1, await db.RevenueLines.CountAsync(r => r.OrderId == o1.OrderId));
        }

        // Hoá đơn 2: con thứ 2, tiền bị lệch -> PendingAdminReview -> Admin duyệt khớp
        var inv2 = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Thương lái B", crabCodes = new[] { codes[1] }, pricePerKg = 300_000 }));
        var orderNo2 = inv2.GetProperty("orderNo").GetString()!;
        await using (var db = f.OpenDb())
        {
            var o2 = await db.SalesOrders.SingleAsync(o => o.OrderNo == orderNo2);
            var pr = await db.PaymentRequests.SingleAsync(p => p.OrderId == o2.OrderId);
            pr.Amount = o2.TotalAmount - 10_000;
            await db.SaveChangesAsync();
            using var scope = f.Factory.Services.CreateScope();
            var scopedDb = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
            var scopedAudit = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Common.Auditing.IAuditLog>();
            var handler = scope.ServiceProvider.GetServices<IPaymentPurposeHandler>().OfType<DirectSalePaymentHandler>().Single();
            await scopedDb.InTransactionAsync(async () =>
            {
                await scopedAudit.LockAsync(default);
                await handler.OnPaidAsync(pr, DateTimeOffset.UtcNow, default);
            }, default);
        }
        var reconciled2 = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/direct-sales/{orderNo2}/reconcile",
            new { action = "ApproveReconciled", note = "Admin đối soát phần lệch 10k." }));
        Assert.Equal("Completed", reconciled2.GetProperty("status").GetString());
        Assert.Equal("Reconciled", reconciled2.GetProperty("reconciliationStatus").GetString());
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
