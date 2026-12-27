using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// G7: sáu điều kiện chờ quyết toán (BR-183), quyết toán lô P với phí trên doanh thu thực thu, Chi phí chuẩn trừ, bậc thù lao theo tỷ lệ sống
/// (BR-187 – BR-199), lô T (BR-200), lô A (BR-201), duyệt khi số dư theo đối soát khớp (BR-205), đóng Lô khi mọi lệnh chi thành công (BR-209),
/// biểu quyết theo vốn và thanh lý sớm (BR-210, BR-211), ba số tiền (BR-232), cổng bằng chứng của mốc giải ngân và biên bản thăm trại (BR-145, BR-233).
/// </summary>
[Trait("Category", "Database")]
public sealed class SettlementV15Tests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private async Task<long> QcAsync(long batchId, string kind = "GradingSession")
    {
        await using var db = f.OpenDb();
        return await db.QcAssignments.Where(a => a.BatchId == batchId && a.AssignmentKind == kind).OrderByDescending(a => a.QcRecordId)
            .Select(a => a.QcUserId).FirstAsync();
    }

    /// <summary>Đo tay (320 g, CL 7,5 cm → FAT-L-G1) rồi Nhân viên kiểm phẩm được phân duyệt.</summary>
    private async Task GradeAsync(long batchId, string crabCode)
    {
        string code;
        await using (var db = f.OpenDb()) code = await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.BatchCode).SingleAsync();
        using var weigher = await Br15Scenario.WeigherAsync(f, code);
        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode, procedure = "Manual" }));
        var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/measurement-sessions/{session.GetProperty("sessionNo").GetString()}/values",
            new { weightG = 320m, carapaceLengthCm = 7.5m }));
        using var qc = f.Client(await QcAsync(batchId), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{measured.GetProperty("decision").GetProperty("decisionNo").GetString()}/approve", new { }));
    }

    /// <summary>
    /// Dựng sẵn việc bán hết cua còn lại trên web: mỗi con 0,32 kg theo cân phân hạng, cua đã giao, có hoá đơn, doanh thu và tiền vào tài khoản Lô.
    /// Luồng đặt mua, giao và nghiệm thu có test riêng; ở đây chỉ cần kết quả bán để thử quyết toán.
    /// </summary>
    private async Task<long> SellRemainingAsync(HttpClient farmer, string code, long batchId, long price)
    {
        _ = farmer;
        _ = code;
        var buyer = await Br15Scenario.CustomerAsync(f);
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Features.Delivery.SalesLedger>();
        var now = DateTimeOffset.UtcNow;
        var batch = await db.Batches.SingleAsync(b => b.BatchId == batchId);
        var crabs = await db.CrabUnits.Where(c => c.BatchId == batchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")).ToListAsync();
        var total = CrabShare.Api.Features.Delivery.SalesLedger.Money(crabs.Count * 0.32m * price);
        var order = new SalesOrder
        {
            OrderNo = $"T{Guid.NewGuid():N}"[..16], CustomerId = buyer.UserId, BatchId = batchId, OrderType = "PreOrder", Status = "Completed",
            TotalAmount = total, DepositAmount = total, RecipientName = "Khách sỉ", RecipientPhone = "", ShippingAddress = "", PlacedAt = now, CreatedAt = now, UpdatedAt = now,
            CompletedAt = now,
        };
        db.SalesOrders.Add(order);
        foreach (var c in crabs) { c.InventoryStatus = "Delivered"; c.UpdatedAt = now; }
        await db.SaveChangesAsync();
        await db.InTransactionAsync(async () =>
        {
            await ledger.IssueInvoiceAsync(order, batch, null, total, buyer.PartyId, "Khách sỉ", now, CancellationToken.None);
            await ledger.RecognizeAsync(batchId, "PreOrderDelivered", order.OrderId, total, $"Bán {order.OrderNo}", now, CancellationToken.None);
        }, CancellationToken.None);
        var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batchId);
        db.ProviderTransactions.Add(new ProviderTransaction
        {
            ProviderTxnId = $"SALE-{Guid.NewGuid():N}", BatchAccountId = account.BatchRecordId, Direction = "In", Amount = total,
            ReferenceCode = order.OrderNo, MatchStatus = "Matched", OccurredAt = now, ReceivedAt = now,
        });
        await db.SaveChangesAsync();
        return (long)total;
    }

    /// <summary>Lỗi nghiệp vụ 422 tranche.not_eligible kèm lý do trong detail.</summary>
    private static async Task<string> DetailAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("tranche.not_eligible", body.GetProperty("code").GetString());
        return body.GetProperty("detail").GetString()!;
    }

    private async Task AdvanceAsync()
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SettlementReadinessService>().AdvanceAsync(CancellationToken.None);
    }

    /// <summary>Tài khoản nhận tiền đang dùng, tên chủ tài khoản trùng tên pháp lý của người nhận: lệnh chi đối chiếu lại tên này trước khi gửi (BR-012, BR-013).</summary>
    private async Task PayoutAccountAsync(long? userId, long? operatorId)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var partyId = userId is { } user
            ? await db.AppUsers.Where(u => u.UserId == user).Select(u => u.PartyId).SingleAsync()
            : await db.Operators.Where(o => o.OperatorId == operatorId).Select(o => o.PartyId).SingleAsync();
        var legalName = await db.Parties.Where(p => p.PartyId == partyId).Select(p => p.LegalName).SingleAsync();
        var existing = operatorId is { } opId
            ? await db.PayoutAccounts.SingleOrDefaultAsync(p => p.OwnerOperatorId == opId && p.Status == "Active")
            : await db.PayoutAccounts.SingleOrDefaultAsync(p => p.OwnerUserId == userId && p.Status == "Active");
        if (existing is not null)
        {
            existing.AccountHolderName = legalName;
            existing.NameMatchStatus = "Matched";
            existing.UpdatedAt = now;
            await db.SaveChangesAsync();
            return;
        }
        db.PayoutAccounts.Add(new PayoutAccount
        {
            OwnerUserId = userId, OwnerOperatorId = operatorId, BankCode = "VCB", AccountNo = $"{f.Next():D10}", AccountHolderName = legalName,
            NameMatchStatus = "Matched", Status = "Active", CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private async Task CheckReconciliationBeforeApprovalAsync(HttpClient admin, HttpClient farmer, long id, long batchId, string batchCode)
    {
        await using var db = f.OpenDb();
        var account = await db.BatchAccounts.Where(a => a.BatchId == batchId).Select(a => a.BatchRecordId).SingleAsync();
        var before = await db.PaymentInstructions.CountAsync(i => i.BatchAccountId == account);
        var approve = $"/api/admin/settlements/{id}/approve";

        ProviderTransaction Movement(string direction) => new()
        {
            BatchAccountId = account, ProviderTxnId = $"WF04-{Guid.NewGuid():N}", ReferenceCode = "WF04-TEST",
            Direction = direction, Amount = 1, MatchStatus = "Matched",
            OccurredAt = DateTimeOffset.UtcNow, ReceivedAt = DateTimeOffset.UtcNow,
        };

        var credit = Movement("In");
        db.ProviderTransactions.Add(credit);
        await db.SaveChangesAsync();
        Assert.Equal("settlement.balance_mismatch", await Br15Fixture.ErrorCode(await admin.PostAsync(approve, null))); // thừa 1 đ

        var debit = Movement("Out");
        db.ProviderTransactions.AddRange(debit, Movement("Out"));
        await db.SaveChangesAsync();
        Assert.Equal("settlement.balance_mismatch", await Br15Fixture.ErrorCode(await admin.PostAsync(approve, null))); // thiếu 1 đ

        credit.MatchStatus = "Unmatched";
        var previous = Movement("In");
        var now = DateTimeOffset.UtcNow;
        var order = new SalesOrder
        {
            BatchId = batchId, CustomerId = await db.SalesOrders.Where(o => o.BatchId == batchId).Select(o => o.CustomerId).FirstAsync(),
            OrderNo = $"OD{Guid.NewGuid():N}"[..12].ToUpperInvariant(), OrderType = "InvoicedSale", SaleReason = "Surplus", Status = "Completed",
            TotalAmount = previous.Amount + credit.Amount, PaidAt = now, CompletedAt = now, CreatedAt = now, UpdatedAt = now,
            PlacedAt = now, RecipientName = "Nhà hàng", RecipientPhone = "0901234567", ShippingAddress = "Địa điểm nhận",
        };
        previous.ReferenceCode = order.OrderNo;
        db.SalesOrders.Add(order);
        db.ProviderTransactions.Add(previous); // số dư đã khớp, còn một khoản chưa đối soát
        await db.SaveChangesAsync();
        var check = await Br15Fixture.Body(await admin.GetAsync($"/api/batches/{batchCode}/settlement-readiness"));
        var conditions = check.GetProperty("conditions").EnumerateArray().ToArray();
        Assert.Equal(7, conditions.Length);
        var missing = Assert.Single(conditions, c => !c.GetProperty("met").GetBoolean());
        Assert.Equal("money_matched", missing.GetProperty("code").GetString());
        Assert.Equal(1, missing.GetProperty("pending").GetInt32());

        using var rejected = await admin.PostAsync(approve, null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("settlement.not_ready", problem.GetProperty("code").GetString());
        Assert.Contains("1 giao dịch của lô chưa khớp", problem.GetProperty("detail").GetString());
        Assert.Equal("settlement.not_approved", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/settlements/{id}/send-payouts", null)));
        var sheet = await db.Settlements.AsNoTracking().Include(s => s.Batch).SingleAsync(s => s.SettlementRecordId == id);
        Assert.Equal("Proposed", sheet.Status);
        Assert.Equal("Settling", sheet.Batch.Status);
        Assert.Null(sheet.ApprovedAt);
        Assert.Equal(before, await db.PaymentInstructions.CountAsync(i => i.BatchAccountId == account));

        var matchUrl = $"/api/admin/payments/unmatched/{credit.PaymentRecordId}";
        Assert.Equal(HttpStatusCode.Forbidden, (await farmer.GetAsync(matchUrl + "/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(farmer, matchUrl + "/match", new { order.OrderNo })).StatusCode);
        var options = await Br15Fixture.Body(await admin.GetAsync(matchUrl + "/orders"));
        var option = Assert.Single(options.EnumerateArray());
        Assert.Equal(order.OrderNo, option.GetProperty("orderNo").GetString());
        Assert.Equal(previous.Amount, option.GetProperty("matchedAmount").GetDecimal());
        Assert.Equal("payment.order_not_matchable", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, matchUrl + "/match", new { orderNo = "OD-OTHER" })));
        var readsBefore = await db.ProviderTransactions.CountAsync(t => t.BatchAccountId == account);
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            Br15Fixture.PostJson(admin, matchUrl + "/match", new { order.OrderNo })));
        var matched = await Br15Fixture.Body(Assert.Single(responses, r => r.IsSuccessStatusCode));
        Assert.Equal(id, matched.GetProperty("settlementId").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, Assert.Single(responses, r => !r.IsSuccessStatusCode).StatusCode);
        Assert.Equal(2, await db.PaymentApplications.CountAsync(a => a.TargetId == order.OrderId && a.TargetType == "OrderPayment"));
        Assert.Equal(order.TotalAmount, await db.PaymentApplications.Where(a => a.TargetId == order.OrderId && a.TargetType == "OrderPayment").SumAsync(a => a.Amount));
        Assert.Equal(readsBefore, await db.ProviderTransactions.CountAsync(t => t.BatchAccountId == account));
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.EntityType == "provider_transaction" && a.EntityId == credit.PaymentRecordId && a.ActionType == "match_to_order"));
        var ready = await Br15Fixture.Body(await admin.GetAsync($"/api/batches/{batchCode}/settlement-readiness"));
        Assert.True(ready.GetProperty("ready").GetBoolean());
        debit.MatchStatus = "Unmatched"; // cùng số dư, chỉ còn một giao dịch chi chưa khớp
        await db.SaveChangesAsync();
        Assert.Equal("settlement.not_ready", await Br15Fixture.ErrorCode(await admin.PostAsync(approve, null)));
        debit.MatchStatus = "Matched";
        await db.SaveChangesAsync();
    }

    private static Task<HttpResponseMessage> RefundAsync(HttpClient admin, long transactionId)
        => Br15Fixture.PostJson(admin, $"/api/admin/payments/unmatched/{transactionId}/refund", new { note = "Chuyển nhầm nội dung, không rõ người góp" });

    /// <summary>Một khoản chuyển sai nội dung chặn duyệt quyết toán; Admin lập lệnh hoàn thì hết chặn. Trả về lệnh hoàn còn chờ gửi.</summary>
    private async Task<long> RefundUnmatchedBeforeApprovalAsync(HttpClient admin, long id, long batchId, string batchCode)
    {
        var stray = await Br15Scenario.TransferAsync(f, batchId, 3_000_000, "chuyen tien gop von");
        Assert.Equal("Unmatched", stray.Outcome);
        var blocked = await Br15Fixture.Body(await admin.GetAsync($"/api/batches/{batchCode}/settlement-readiness"));
        var missing = Assert.Single(blocked.GetProperty("conditions").EnumerateArray(), c => !c.GetProperty("met").GetBoolean());
        Assert.Equal("money_matched", missing.GetProperty("code").GetString());
        Assert.Equal("settlement.not_ready", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null)));

        var refund = await Br15Fixture.Body(await RefundAsync(admin, stray.TransactionId!.Value));

        var ready = await Br15Fixture.Body(await admin.GetAsync($"/api/batches/{batchCode}/settlement-readiness"));
        Assert.True(ready.GetProperty("ready").GetBoolean());
        return refund.GetProperty("instructionId").GetInt64();
    }

    /// <summary>Tiền tới khi bảng đã duyệt hoặc Lô đã đóng: không ghép được nữa nhưng vẫn hoàn được, và gửi được lệnh hoàn.</summary>
    private async Task RefundAfterApprovalAsync(HttpClient admin, long batchId)
    {
        var late = (await Br15Scenario.TransferAsync(f, batchId, 1_000_000, "chuyen tien gop von")).TransactionId!.Value;
        using var match = await Br15Fixture.PostJson(admin, $"/api/admin/payments/unmatched/{late}/match-contribution", new { contributionId = 1, note = "Biên lai đúng tên" });
        Assert.Equal(HttpStatusCode.Conflict, match.StatusCode);
        Assert.Equal("payment.reconciliation_locked", await Br15Fixture.ErrorCode(match));
        await SendAsync(admin, (await Br15Fixture.Body(await RefundAsync(admin, late))).GetProperty("instructionId").GetInt64());
    }

    private static async Task SendAsync(HttpClient admin, long instructionId)
        => Assert.Equal("Succeeded", (await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{instructionId}/send", null)))
            .GetProperty("status").GetString());

    [Theory]
    [InlineData(0L, false)]
    [InlineData(200_000L, false)]
    [InlineData(0L, true)]
    public async Task P_batch_settles_with_fee_on_revenue_standard_cost_survival_tier_then_balance_checked_payouts_close_the_batch(long deliveryFee, bool strayMoney)
    {
        var fundingBatch = await Br15Scenario.FundingBatchAsync(f);
        using (var earlyFarmer = fundingBatch.Farmer.Client(f))
        {
            var duringFunding = await Br15Fixture.Body(await earlyFarmer.GetAsync($"/api/batches/{fundingBatch.Code}/settlement-readiness"));
            Assert.False(duringFunding.GetProperty("ready").GetBoolean());
            Assert.False(duringFunding.GetProperty("conditions")[0].GetProperty("met").GetBoolean());
        }

        await f.CreateUserAsync("Kiểm phẩm", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 2);
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        foreach (var c in set.CrabCodes) await GradeAsync(set.Batch.BatchId, c);

        var notYet = await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{set.Batch.Code}/settlement-readiness"));
        Assert.False(notYet.GetProperty("ready").GetBoolean());
        Assert.False(notYet.GetProperty("conditions")[0].GetProperty("met").GetBoolean()); // 2 con chưa bán
        var revenue = await SellRemainingAsync(farmer, set.Batch.Code, set.Batch.BatchId, 410_000);
        Assert.Equal(262_400, revenue);
        if (deliveryFee > 0)
        {
            // Isolate settlement handling of a collected transport charge from goods revenue.
            await using var db = f.OpenDb();
            var invoice = await db.Invoices.SingleAsync(i => i.BatchId == set.Batch.BatchId && i.Status == "Active");
            invoice.Amount += deliveryFee;
            invoice.DeliveryFee = deliveryFee;
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == set.Batch.BatchId);
            db.ProviderTransactions.Add(new ProviderTransaction
            {
                ProviderTxnId = $"SHIP-{Guid.NewGuid():N}", BatchAccountId = account.BatchRecordId,
                Direction = "In", Amount = deliveryFee, ReferenceCode = "SHIP-TEST", MatchStatus = "Matched",
                OccurredAt = DateTimeOffset.UtcNow, ReceivedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        // Quyết định 2A: bán hết rồi mà mốc giữa vụ chưa xử lý thì Lô chưa chờ quyết toán.
        var waiting = await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{set.Batch.Code}/settlement-readiness"));
        Assert.False(waiting.GetProperty("ready").GetBoolean());
        var midCycle = waiting.GetProperty("conditions").EnumerateArray().Single(c => c.GetProperty("code").GetString() == "midcycle_settled");
        Assert.False(midCycle.GetProperty("met").GetBoolean());
        await using (var db = f.OpenDb())
            await db.DisbursementTranches.Where(t => t.BatchId == set.Batch.BatchId && t.MilestoneKind == "MidCycle")
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "Stopped"));

        var ready = await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{set.Batch.Code}/settlement-readiness"));
        Assert.True(ready.GetProperty("ready").GetBoolean());
        await AdvanceAsync();

        using var admin = f.Admin();
        var calc = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{set.Batch.Code}/settlements", new { }));
        var id = calc.GetProperty("settlementId").GetInt64();
        var b = calc.GetProperty("breakdown");
        // Phí 2 % × 262.400 = 5.248; Chi phí chuẩn trừ = 500.001 × 200 con = 100.000.200; Pool = 262.400 − 5.248 − 100.000.200.
        Assert.Equal("P", b.GetProperty("mode").GetString());
        Assert.Equal(deliveryFee, b.GetProperty("collectedDeliveryFees").GetInt64());
        Assert.Equal(5_248, b.GetProperty("platformFee").GetInt64());
        Assert.Equal(100_000_200, calc.GetProperty("lockedStandardCost").GetInt64());
        Assert.Equal(-99_743_048, calc.GetProperty("revenuePool").GetInt64());
        Assert.Equal(100m, b.GetProperty("survivalRatePct").GetDecimal());
        Assert.Equal(10m, calc.GetProperty("operatorSharePct").GetDecimal()); // bậc 85–100 %
        Assert.Equal(0, calc.GetProperty("operatorRemuneration").GetInt64()); // Pool âm: không có thù lao
        Assert.Equal(257_152, calc.GetProperty("lines")[0].GetProperty("netPayout").GetInt64()); // vốn − phần lỗ
        Assert.Equal(100_000_200, b.GetProperty("undisbursedCost").GetInt64());
        Assert.Equal("Settling", calc.GetProperty("batchStatus").GetString());

        Assert.Equal("settlement.not_proposed", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/settlements/{id}/propose", new { feedbackDays = 7 }));
        Assert.Equal("settlement.window_open", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null)));
        await Br15Fixture.Body(await admin.PostAsync($"/api/dev/settlements/{id}/end-feedback-window", null));
        await using (var db = f.OpenDb())
            await db.PayoutAccounts.Where(p => p.OwnerOperatorId == set.Batch.Farmer.OperatorId && p.Status == "Active")
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, "Closed"));
        Assert.Equal("payment.no_payout_account", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null)));

        long investor;
        await using (var db = f.OpenDb())
            investor = await db.CapitalShares.Where(s => s.BatchId == set.Batch.BatchId).Select(s => s.InvestorId).SingleAsync();
        await PayoutAccountAsync(null, set.Batch.Farmer.OperatorId);
        await PayoutAccountAsync(investor, null);
        // Không phụ phí: đi thẳng tới duyệt. Có phụ phí: thử chặn sai lệch rồi xử lý trên cùng bảng.
        if (deliveryFee > 0) await CheckReconciliationBeforeApprovalAsync(admin, farmer, id, set.Batch.BatchId, set.Batch.Code);
        // Tiền chuyển sai nội dung: lệnh hoàn mới lập, chưa gửi, đã được trừ khỏi số dư nên số chia cho mọi người giữ nguyên.
        long? refundId = strayMoney ? await RefundUnmatchedBeforeApprovalAsync(admin, id, set.Batch.BatchId, set.Batch.Code) : null;
        // BR-205: số dư theo đối soát = 100.000.200 góp + 262.400 tiền hàng = 257.152 + 100.000.200 + 5.248.
        var approved = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        Assert.Equal("Settling", approved.GetProperty("batchStatus").GetString());
        Assert.Equal("settlement.already_approved", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null)));
        await using (var db = f.OpenDb())
        {
            var account = await db.BatchAccounts.Where(a => a.BatchId == set.Batch.BatchId).Select(a => a.BatchRecordId).SingleAsync();
            var instructions = await db.PaymentInstructions.Where(i => i.BatchAccountId == account).Select(i => new { i.InstructionType, i.Amount }).ToListAsync();
            Assert.Contains(instructions, i => i.InstructionType == "PlatformFee" && i.Amount == 5_248);
            Assert.Contains(instructions, i => i.InstructionType == "Payout" && i.Amount == 100_000_200 + deliveryFee);
            Assert.Contains(instructions, i => i.InstructionType == "Payout" && i.Amount == 257_152);
        }
        if (refundId is { } waitingRefund)
        {
            await SendAsync(admin, waitingRefund);
            await RefundAfterApprovalAsync(admin, set.Batch.BatchId);
        }
        var paid = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{id}/send-payouts", null));
        Assert.Equal("Closed", paid.GetProperty("batchStatus").GetString());
        Assert.Equal("Closed", paid.GetProperty("status").GetString());
        if (strayMoney) await RefundAfterApprovalAsync(admin, set.Batch.BatchId);

        using var investorClient = f.Client(investor, Roles.Investor);
        var money = await Br15Fixture.Body(await investorClient.GetAsync($"/api/batches/{set.Batch.Code}/money-summary"));
        // Nhà đầu tư có vốn ở Lô xem được các điều kiện quyết toán (Lô lưu nuôi có thêm mốc giữa vụ); nhà đầu tư khác thì không.
        var seen = await Br15Fixture.Body(await investorClient.GetAsync($"/api/batches/{set.Batch.Code}/settlement-readiness"));
        Assert.Equal(7, seen.GetProperty("conditions").GetArrayLength());
        using (var outsider = f.Client(await f.CreateUserAsync("Nhà đầu tư ngoài Lô", Roles.Investor), Roles.Investor))
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/batches/{set.Batch.Code}/settlement-readiness")).StatusCode);
        Assert.Equal(100_000_200, money.GetProperty("mine").GetProperty("contributed").GetInt64());
        Assert.Equal(0, money.GetProperty("batch").GetProperty("heldInAccount").GetInt64());
    }

    /// <summary>Lô đang bán vẫn giữ hộp; hết cua thì trả hộp, trừ hộp còn cua và hộp đang bảo trì không đổi trạng thái.</summary>
    [Fact]
    public async Task Finished_batch_returns_its_boxes_to_the_farm()
    {
        var batch = (await Br15Scenario.CrabsAsync(f, 5)).Batch;
        await using var db = f.OpenDb();
        Task SetStatus(string status) => db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, status));
        Task<int> Held() => db.SlotAllocations.CountAsync(a => a.BatchId == batch.BatchId && a.ReleasedAt == null);
        Task<int> Free() => db.PhysicalSlots.CountAsync(s => s.OperatorId == batch.Farmer.OperatorId && s.Status == "Available");
        var freeBefore = await Free();

        var live = await db.BoxAssignments.Where(a => a.BatchId == batch.BatchId).OrderBy(a => a.InventoryRecordId).Select(a => new { a.InventoryRecordId, a.SlotId }).ToListAsync();
        await db.BoxAssignments.Where(a => a.BatchId == batch.BatchId && a.InventoryRecordId != live[0].InventoryRecordId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.LeftAt, DateTimeOffset.UtcNow.AddMinutes(1)).SetProperty(a => a.LeaveReason, "Harvested"));
        await db.PhysicalSlots.Where(s => s.SlotId == live[1].SlotId).ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Maintenance"));

        await SetStatus("Selling");
        await AdvanceAsync();
        Assert.Equal(5, await Held());

        await SetStatus("AwaitingSettlement");
        await AdvanceAsync();
        Assert.Equal(1, await Held());
        Assert.Equal(freeBefore + 3, await Free());
        Assert.Equal("Maintenance", await db.PhysicalSlots.Where(s => s.SlotId == live[1].SlotId).Select(s => s.Status).SingleAsync());

        await AdvanceAsync(); // Chạy lặp không đổi gì thêm.
        Assert.Equal(freeBefore + 3, await Free());
    }

    [Fact]
    public async Task T_batch_settles_internally_and_A_batch_pays_commission_and_supplier()
    {
        await f.CreateUserAsync("Kiểm phẩm", Roles.QcInspector);
        using var admin = f.Admin();

        // Lô T (BR-200): kết quả = doanh thu − giá vốn mua cua − chi phí trực tiếp có chứng từ; CrabShare hưởng lãi, chịu lỗ.
        var t = await Br15Scenario.TBatchAsync(f, holding: false);
        using (var farmer = t.Farmer.Client(f))
        {
            await using var db = f.OpenDb();
            foreach (var c in await Br15Scenario.ReceiveAsync(db, t.BatchId, t.Farmer.UserId, 2)) await GradeAsync(t.BatchId, c);
            Assert.Equal(204_800, await SellRemainingAsync(farmer, t.Code, t.BatchId, 320_000));
        }
        await AdvanceAsync();
        var tCalc = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{t.Code}/settlements", new { }));
        Assert.Equal("T", tCalc.GetProperty("breakdown").GetProperty("mode").GetString());
        Assert.Equal(150_000, tCalc.GetProperty("lockedStandardCost").GetInt64());
        Assert.Equal(54_800, tCalc.GetProperty("revenuePool").GetInt64());
        var tId = tCalc.GetProperty("settlementId").GetInt64();
        var tSources = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/settlements/{tId}/sources"));
        var purchase = Assert.Single(tSources.GetProperty("purchases").EnumerateArray());
        Assert.Equal(600, purchase.GetProperty("acceptedWeightG").GetInt64());
        Assert.Equal(250_000m, purchase.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(150_000, purchase.GetProperty("amount").GetInt64());
        Assert.Equal(0, tCalc.GetProperty("lines").GetArrayLength());
        var tDone = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{tCalc.GetProperty("settlementId").GetInt64()}/approve", null));
        Assert.Equal("Closed", tDone.GetProperty("batchStatus").GetString());

        // Lô A (BR-201): hoa hồng 8 % trên hàng đã giao và đã thu tiền; phần còn lại chi cho nhà cung cấp.
        var farmerA = await f.CreateFarmerAsync();
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        long supplier;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var party = new Party { LegalName = $"Hợp tác xã cua {f.Next()}", PartyType = "Company", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now };
            party.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
            db.Parties.Add(party);
            await db.SaveChangesAsync();
            supplier = party.PartyId;
        }
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/batches", new
        {
            batchMode = "A", operatorId = farmerA.OperatorId, supplierPartyId = supplier, commissionPct = 8m, terms = Br15Scenario.Terms(buyer, holding: false),
        }));
        var aCode = created.GetProperty("batchCode").GetString()!;
        await Br15Fixture.Body(await admin.PutAsJsonAsync($"/api/batches/{aCode}/cost-plan", Br15Scenario.CostPlan(), Br15Fixture.Json));
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{aCode}/submit", null));
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{aCode}/approve", new { preorderDeadline = DateTimeOffset.UtcNow.AddDays(10) }));
        long aId;
        await using (var db = f.OpenDb()) aId = await db.Batches.Where(x => x.BatchCode == aCode).Select(x => x.BatchId).SingleAsync();
        using (var farmer = farmerA.Client(f))
        {
            await using var db = f.OpenDb();
            foreach (var c in await Br15Scenario.ReceiveAsync(db, aId, farmerA.UserId, 2)) await GradeAsync(aId, c);
            await SellRemainingAsync(farmer, aCode, aId, 320_000);
        }
        await AdvanceAsync();
        var aCalc = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{aCode}/settlements", new { }));
        Assert.Equal(16_384, aCalc.GetProperty("breakdown").GetProperty("commissionAmount").GetInt64());
        Assert.Equal(188_416, aCalc.GetProperty("breakdown").GetProperty("supplierPayout").GetInt64());
        await PayoutAccountAsync(null, farmerA.OperatorId);
        var aId2 = aCalc.GetProperty("settlementId").GetInt64();
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{aId2}/approve", null));
        var aDone = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{aId2}/send-payouts", null));
        Assert.Equal("Closed", aDone.GetProperty("batchStatus").GetString());
    }

    [Fact]
    public async Task Capital_weighted_vote_excludes_the_farmer_and_passed_liquidation_stops_unreleased_milestones()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var a = await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        var bInvestor = await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 60 * Br15Scenario.CostPerCrab);
        // Bên liên quan của người nuôi là tài khoản nhà đầu tư riêng nhưng không được biểu quyết ở quyết định có xung đột lợi ích (BR-211).
        var relatedInvestor = await f.CreateUserAsync("Em ruột chủ hộ", Roles.Investor);
        var relatedPartyId = await f.PartyIdOfUserAsync(relatedInvestor);
        await using (var db = f.OpenDb())
        {
            db.RelatedParties.Add(new RelatedParty
            {
                PartyId = batch.Farmer.PartyId, FullName = "Em ruột chủ hộ", Relation = "Em ruột",
                IdNumberDigest = new string('b', 64), IdNumberLast4 = "6789", LinkedPartyId = relatedPartyId,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 40 * Br15Scenario.CostPerCrab, relatedInvestor);
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));

        using var farmer = batch.Farmer.Client(f);
        var decision = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/decisions",
            new { kind = "EarlyLiquidation", proposal = "Dịch bệnh ở vùng nuôi, đề nghị thanh lý sớm", votingHours = 48 }));
        var no = decision.GetProperty("decisionNo").GetString()!;
        Assert.Equal(160 * Br15Scenario.CostPerCrab, decision.GetProperty("eligibleCapital").GetInt64()); // vốn của bên liên quan không biểu quyết
        using (var relatedClient = f.Client(relatedInvestor, Roles.Investor))
            Assert.Equal("decision.not_eligible", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(relatedClient, $"/api/decisions/{no}/votes", new { choice = "Yes" })));
        await using (var notices = f.OpenDb())
        {
            var title = $"Lô {batch.Code} mở biểu quyết";
            notices.UserNotifications.AddRange(new[] { a, bInvestor }.Select(u => new UserNotification { UserId = u, Category = "Biểu quyết", Title = title, Body = "Mời bỏ phiếu", Link = "/investor/decisions", CreatedAt = DateTimeOffset.UtcNow }));
            await notices.SaveChangesAsync();
        }
        async Task<bool> UnreadAsync(long user)
        {
            await using var notices = f.OpenDb();
            return await notices.UserNotifications.AnyAsync(n => n.UserId == user && n.ReadAt == null && n.Link == "/investor/decisions");
        }
        using (var b = f.Client(bInvestor, Roles.Investor))
            Assert.Equal("Open", (await Br15Fixture.Body(await Br15Fixture.PostJson(b, $"/api/decisions/{no}/votes", new { choice = "No" }))).GetProperty("status").GetString());
        // Người đã bỏ phiếu không bị nhắc lại; người chưa bỏ phiếu thì vẫn còn tin mời.
        Assert.False(await UnreadAsync(bInvestor));
        Assert.True(await UnreadAsync(a));
        using (var investorA = f.Client(a, Roles.Investor))
        {
            var passed = await Br15Fixture.Body(await Br15Fixture.PostJson(investorA, $"/api/decisions/{no}/votes", new { choice = "Yes" }));
            Assert.Equal("Passed", passed.GetProperty("status").GetString());
            Assert.Equal(62.5m, passed.GetProperty("yesPct").GetDecimal());
            Assert.Equal("decision.closed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(investorA, $"/api/decisions/{no}/votes", new { choice = "No" })));
        }
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == batch.BatchId);
            Assert.Equal("Liquidating", b.Status);
            Assert.NotNull(b.LiquidationStartedAt);
            Assert.All(await db.DisbursementTranches.Where(t => t.BatchId == batch.BatchId).ToListAsync(), t => Assert.Equal("Stopped", t.Status));
        }
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await farmer.PostAsync($"/api/batches/{batch.Code}/tranches/1/request", null)));
    }

    /// <summary>Lô đang nuôi có 4 nhà đầu tư 10/10/30/50% vốn và một cuộc biểu quyết thanh lý sớm đang mở.</summary>
    private async Task<(long BatchId, string Code, long[] Investors, string DecisionNo)> LiquidationVoteAsync()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var investors = new List<long>();
        foreach (var crabs in new[] { 20, 20, 60, 100 })
            investors.Add(await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, crabs * Br15Scenario.CostPerCrab));
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        using var farmer = batch.Farmer.Client(f);
        var decision = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/decisions",
            new { kind = "EarlyLiquidation", proposal = "Dịch bệnh ở vùng nuôi, đề nghị thanh lý sớm", votingHours = 48 }));
        return (batch.BatchId, batch.Code, investors.ToArray(), decision.GetProperty("decisionNo").GetString()!);
    }

    private async Task VoteAsync(string no, long investor, string choice)
    {
        using var client = f.Client(investor, Roles.Investor);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/decisions/{no}/votes", new { choice }));
    }

    /// <summary>Đẩy hạn về quá khứ rồi chạy việc nền chốt biểu quyết.</summary>
    private async Task<(string Status, DateTimeOffset ClosesAt, DateTimeOffset? ExtendedAt)> ExpireVoteAsync(string no)
    {
        await using (var db = f.OpenDb())
            await db.CollectiveDecisions.Where(d => d.DecisionNo == no).ExecuteUpdateAsync(u => u
                .SetProperty(d => d.OpenedAt, DateTimeOffset.UtcNow.AddDays(-3)).SetProperty(d => d.ClosesAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CollectiveDecisionService>().CloseExpiredAsync(CancellationToken.None);
        await using var check = f.OpenDb();
        var d = await check.CollectiveDecisions.SingleAsync(x => x.DecisionNo == no);
        return (d.Status, d.ClosesAt, d.ExtendedAt);
    }

    private async Task<string> BatchStatusAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.Status).SingleAsync();
    }

    [Fact]
    public async Task Low_turnout_liquidation_vote_is_extended_once_then_counts_the_votes_cast()
    {
        var v = await LiquidationVoteAsync();
        await VoteAsync(v.DecisionNo, v.Investors[0], "Yes"); // chỉ 10% vốn bỏ phiếu
        var first = await ExpireVoteAsync(v.DecisionNo);
        Assert.Equal("Open", first.Status);
        Assert.NotNull(first.ExtendedAt);
        Assert.InRange(first.ClosesAt, DateTimeOffset.UtcNow.AddHours(23.9), DateTimeOffset.UtcNow.AddHours(24.1));
        Assert.NotEqual("Liquidating", await BatchStatusAsync(v.BatchId));

        Assert.Equal("Passed", (await ExpireVoteAsync(v.DecisionNo)).Status);
        Assert.Equal("Liquidating", await BatchStatusAsync(v.BatchId));
    }

    [Fact]
    public async Task Liquidation_vote_nobody_answers_keeps_the_batch_farming()
    {
        var v = await LiquidationVoteAsync();
        var before = await BatchStatusAsync(v.BatchId);
        Assert.Equal("Open", (await ExpireVoteAsync(v.DecisionNo)).Status);
        Assert.Equal("Rejected", (await ExpireVoteAsync(v.DecisionNo)).Status);
        Assert.Equal(before, await BatchStatusAsync(v.BatchId));
    }

    [Fact]
    public async Task Enough_turnout_closes_at_the_first_deadline_and_equal_capital_is_settled_by_head_count()
    {
        var enough = await LiquidationVoteAsync();
        await VoteAsync(enough.DecisionNo, enough.Investors[2], "Yes"); // 30%
        await VoteAsync(enough.DecisionNo, enough.Investors[0], "No");
        await VoteAsync(enough.DecisionNo, enough.Investors[1], "No"); // 20%, đông người hơn nhưng ít vốn hơn
        var closed = await ExpireVoteAsync(enough.DecisionNo);
        Assert.Equal("Passed", closed.Status);
        Assert.Null(closed.ExtendedAt);

        var tie = await LiquidationVoteAsync();
        await VoteAsync(tie.DecisionNo, tie.Investors[3], "No"); // 50% vốn, 1 người
        for (var i = 0; i < 3; i++) await VoteAsync(tie.DecisionNo, tie.Investors[i], "Yes"); // 50% vốn, 3 người
        await using var db = f.OpenDb();
        Assert.Equal("Passed", (await db.CollectiveDecisions.SingleAsync(d => d.DecisionNo == tie.DecisionNo)).Status);
    }

    [Fact]
    public async Task Liquidation_vote_cannot_pull_a_batch_back_after_it_finished_selling()
    {
        var v = await LiquidationVoteAsync();
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == v.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, "AwaitingSettlement"));
        await VoteAsync(v.DecisionNo, v.Investors[2], "Yes");
        await VoteAsync(v.DecisionNo, v.Investors[3], "Yes");
        Assert.Equal("AwaitingSettlement", await BatchStatusAsync(v.BatchId));
        await using var check = f.OpenDb();
        Assert.Equal("Cancelled", (await check.CollectiveDecisions.SingleAsync(d => d.DecisionNo == v.DecisionNo)).Status);
    }

    [Fact]
    public async Task Milestones_open_only_with_their_evidence_and_the_mid_cycle_one_needs_an_on_farm_site_visit_report()
    {
        var qcUser = await f.CreateUserAsync("Kiểm phẩm thăm trại", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 2);
        using var farmer = set.Batch.Farmer.Client(f);
        Assert.Contains("2/200", await DetailAsync(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/tranches/1/request", null)));

        // Giả định mốc nhận cua đã giải ngân; mốc giữa vụ kiểm ảnh hộp và biên bản thăm trại.
        await using (var db = f.OpenDb())
            await db.DisbursementTranches.Where(t => t.BatchId == set.Batch.BatchId && t.TrancheNo == 1)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "Released").SetProperty(t => t.ReleasedAt, DateTimeOffset.UtcNow.AddDays(-1)));
        Assert.Contains("2 hộp", await DetailAsync(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/tranches/2/request", null)));

        using var admin = f.Admin();
        var camera = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices",
            new { deviceCode = $"RC-{f.Next()}", deviceType = "RailCamera", operatorId = set.Batch.Farmer.OperatorId, rackCode = "R01" }));
        await using (var db = f.OpenDb())
        {
            var deviceId = await db.Devices.Where(d => d.DeviceCode == camera.GetProperty("device").GetProperty("deviceCode").GetString()).Select(d => d.DeviceId).SingleAsync();
            var now = DateTimeOffset.UtcNow;
            foreach (var slot in await db.BoxAssignments.Where(x => x.BatchId == set.Batch.BatchId && x.LeftAt == null).Select(x => x.SlotId).ToListAsync())
                db.DeviceImages.Add(new DeviceImage
                {
                    DeviceId = deviceId, BatchId = set.Batch.BatchId, SlotId = slot, MessageId = Guid.NewGuid(), CapturedAt = now, ReceivedAt = now, FileUri = "devices/test.jpg",
                    Sha256 = new string('a', 64), CrabDetected = true, CreatedAt = now,
                });
            await db.SaveChangesAsync();
        }
        Assert.Contains("thăm trại", await DetailAsync(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/tranches/2/request", null)));

        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{set.Batch.Code}/site-visits", null));
        var assignment = await QcAsync(set.Batch.BatchId, "SiteVisit");
        long assignmentId;
        await using (var db = f.OpenDb())
            assignmentId = await db.QcAssignments.Where(x => x.BatchId == set.Batch.BatchId && x.AssignmentKind == "SiteVisit").Select(x => x.QcRecordId).SingleAsync();
        using var qc = f.Client(assignment, Roles.QcInspector);
        var qcTasks = await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"));
        var visitTask = qcTasks.EnumerateArray().Single(t => t.GetProperty("assignmentId").GetInt64() == assignmentId);
        var loc = visitTask.GetProperty("location");
        Assert.False(string.IsNullOrWhiteSpace(loc.GetProperty("siteName").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(loc.GetProperty("address").GetString()));
        Assert.True(loc.GetProperty("latitude").GetDecimal() != 0m);
        Assert.True(loc.GetProperty("longitude").GetDecimal() != 0m);
        Assert.False(string.IsNullOrWhiteSpace(loc.GetProperty("contactName").GetString()) && string.IsNullOrWhiteSpace(loc.GetProperty("contactPhone").GetString()));
        MultipartFormDataContent Report(decimal lat, decimal lng)
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent(lat.ToString(System.Globalization.CultureInfo.InvariantCulture)), "Latitude" },
                { new StringContent(lng.ToString(System.Globalization.CultureInfo.InvariantCulture)), "Longitude" },
                { new StringContent("0001,0002"), "BoxCodes" }, { new StringContent("2"), "CrabsSeen" },
                { new StringContent("Hai hộp đủ nước, cua khoẻ, nhật ký khớp"), "Findings" },
            };
            var photo = new ByteArrayContent(Br15Scenario.Jpeg("visit"));
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(photo, "Photo", "visit.jpg");
            return form;
        }
        Assert.Equal("sitevisit.not_at_farm", await Br15Fixture.ErrorCode(await qc.PostAsync($"/api/qc/site-visits/{assignmentId}/report", Report(10.77m, 106.70m))));
        var report = await Br15Fixture.Body(await qc.PostAsync($"/api/qc/site-visits/{assignmentId}/report", Report(8.7601m, 105.0502m)));
        Assert.True(report.GetProperty("distanceToFarmM").GetInt32() < 100);
        var remainingTasks = await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"));
        Assert.DoesNotContain(remainingTasks.EnumerateArray(), t => t.GetProperty("assignmentId").GetInt64() == assignmentId);

        var requested = await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/tranches/2/request", null));
        Assert.Equal("Requested", requested.GetProperty("status").GetString());
        _ = qcUser;
    }

    [Fact]
    public async Task Milestone_1_unlocks_when_all_funded_crabs_are_boxed_with_photo_even_with_unboxed_restock_reserve_crab()
    {
        var set = await Br15Scenario.CrabsAsync(f, 2);
        await PayoutAccountAsync(null, set.Batch.Farmer.OperatorId);

        long secondAssignmentId;
        long secondEvidenceId;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            await db.Batches.Where(b => b.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.FundedQuantity, 2));

            var receipt = await db.GoodsReceipts.FirstAsync(r => r.BatchId == set.Batch.BatchId);
            var assignments = await db.BoxAssignments.Where(a => a.BatchId == set.Batch.BatchId && a.Reason == "Stock")
                .OrderBy(a => a.InventoryRecordId).ToListAsync();
            Assert.Equal(2, assignments.Count);

            var ev1 = new Evidence
            {
                BatchId = set.Batch.BatchId, SlotId = assignments[0].SlotId, CrabUnitId = assignments[0].CrabUnitId,
                MediaType = "Photo", Source = "FarmApi", EvidenceKind = "Stocking", FileUri = "devices/b1.jpg",
                Sha256 = new string('1', 64), CapturedAt = now, ReceivedAt = now, ReviewStatus = "Accepted", RiskScore = 0m, CreatedAt = now,
            };
            var ev2 = new Evidence
            {
                BatchId = set.Batch.BatchId, SlotId = assignments[1].SlotId, CrabUnitId = assignments[1].CrabUnitId,
                MediaType = "Photo", Source = "InAppCapture", EvidenceKind = "Stocking", FileUri = "evidence/b2.jpg",
                Sha256 = new string('2', 64), CapturedAt = now, ReceivedAt = now, ReviewStatus = "Accepted", RiskScore = 0m, CreatedAt = now,
            };
            db.Evidences.AddRange(ev1, ev2);
            await db.SaveChangesAsync();

            assignments[0].EvidenceId = ev1.EvidenceRecordId;
            // Để trống ảnh con thứ 2 trước để xác nhận mốc 1 vẫn báo thiếu đúng 1 con.
            secondAssignmentId = assignments[1].InventoryRecordId;
            secondEvidenceId = ev2.EvidenceRecordId;

            // Thêm 1 con dự phòng thả bù đang ở trạng thái Received (chưa xếp hộp, ReplacesCrabUnitId = null).
            db.CrabUnits.Add(new CrabUnit
            {
                CrabCode = $"CU{Guid.NewGuid():N}"[..10].ToUpperInvariant(),
                BatchId = set.Batch.BatchId,
                SupplyLotId = receipt.SupplyLotId,
                GoodsReceiptId = receipt.SupplyRecordId,
                Species = "Scylla paramamosain",
                Sex = "Male",
                Maturity = "Mature",
                ReceivedWeightG = 400,
                InventoryStatus = "Received",
                ReceivedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        using var farmer = set.Batch.Farmer.Client(f);
        Assert.Contains("Còn 1 con chưa có ảnh thả cua", await DetailAsync(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/tranches/1/request", null)));

        // Bổ sung đủ ảnh cho 2/2 con được cấp vốn; con thứ 3 vẫn ở trạng thái Received chờ thả bù -> mốc 1 phải mở.
        await using (var db = f.OpenDb())
        {
            await db.BoxAssignments.Where(a => a.InventoryRecordId == secondAssignmentId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.EvidenceId, secondEvidenceId));
        }

        var requested = await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/tranches/1/request", null));
        Assert.Equal("Requested", requested.GetProperty("status").GetString());
    }
}
