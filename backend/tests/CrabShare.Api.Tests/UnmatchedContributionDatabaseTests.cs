using System.Net;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Tests.Br15;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

/// <summary>
/// Tiền góp chuyển đúng tài khoản của Lô nhưng sai nội dung (Unmatched): Admin ghép vào khoản góp đang chờ tiền, hoặc hoàn về tài khoản đã chuyển.
/// Tiền vào luôn đi qua webhook thật.
/// </summary>
[Trait("Category", "Database")]
public sealed class UnmatchedContributionDatabaseTests(SignFirstFixture f) : IClassFixture<SignFirstFixture>
{
    private const long Amount = 12_000_000;
    private const string Reason = "Biên lai đúng tên và giờ chuyển";

    private sealed record Hold(Br15Scenario.BatchHandle Batch, long InvestorId, HttpClient Investor, HttpClient Owner, long ContributionId, long ContractId);

    /// <summary>Một nhà đầu tư đã giữ chỗ, ký và lấy mã chuyển khoản, chỉ còn chờ tiền.</summary>
    private async Task<Hold> HoldAsync(bool legacy = false, Br15Scenario.BatchHandle? batch = null)
    {
        batch ??= await Br15Scenario.FundingBatchAsync(f, legacyFunding: legacy);
        var (userId, investor) = await Br15Scenario.FundingInvestorAsync(f);
        var id = (await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/batches/{batch.Code}/contributions", new { amount = Amount })))
            .GetProperty("contributionId").GetInt64();
        var contractId = await Br15Scenario.SignAsInvestorAsync(investor, id);
        await Br15Scenario.PaymentReferenceAsync(investor, id);
        return new Hold(batch, userId, investor, batch.Farmer.Client(f), id, contractId);
    }

    /// <summary>Tiền về tài khoản của Lô mà nội dung không có mã nào, nên nằm chờ đối soát.</summary>
    private async Task<long> StrayAsync(Br15Scenario.BatchHandle batch, long amount = Amount, string? txnId = null)
    {
        var result = await Br15Scenario.TransferAsync(f, batch.BatchId, amount, "chuyen tien gop von", txnId);
        Assert.Equal(WebhookResult.Unmatched, result.Outcome);
        return result.TransactionId!.Value;
    }

    private static string Url(long transactionId, string action) => $"/api/admin/payments/unmatched/{transactionId}/{action}";

    private static Task<HttpResponseMessage> MatchAsync(HttpClient admin, long transactionId, long contributionId, string note = Reason)
        => Br15Fixture.PostJson(admin, Url(transactionId, "match-contribution"), new { contributionId, note });

    private static Task<HttpResponseMessage> RefundAsync(HttpClient admin, long transactionId, string note = Reason)
        => Br15Fixture.PostJson(admin, Url(transactionId, "refund"), new { note });

    private static async Task<JsonElement[]> OptionsAsync(HttpClient admin, long transactionId)
        => (await Br15Fixture.Body(await admin.GetAsync(Url(transactionId, "contributions")))).EnumerateArray().ToArray();

    private static async Task RejectedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await Br15Fixture.ErrorCode(response));
    }

    private async Task<ProviderTransaction> TransactionAsync(long id)
    {
        await using var db = f.OpenDb();
        return await db.ProviderTransactions.AsNoTracking().SingleAsync(t => t.PaymentRecordId == id);
    }

    private async Task<(Contribution Row, PaymentRequest Request)> ContributionAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return (await db.Contributions.AsNoTracking().SingleAsync(c => c.ContributionId == hold.ContributionId),
            await db.PaymentRequests.AsNoTracking().SingleAsync(r => r.ContributionId == hold.ContributionId));
    }

    private async Task<List<PaymentApplication>> ApplicationsAsync(long transactionId)
    {
        await using var db = f.OpenDb();
        return await db.PaymentApplications.AsNoTracking().Where(a => a.TransactionId == transactionId).ToListAsync();
    }

    private async Task<List<PaymentInstruction>> RefundsAsync(Br15Scenario.BatchHandle batch)
    {
        await using var db = f.OpenDb();
        return await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.BatchAccount.BatchId == batch.BatchId && i.InstructionType == "Refund").OrderBy(i => i.PaymentRecordId).ToListAsync();
    }

    private async Task<List<AuditLog>> AuditAsync(string entity, long id, string action)
    {
        await using var db = f.OpenDb();
        return await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == entity && a.EntityId == id && a.ActionType == action).ToListAsync();
    }

    private async Task<List<UserNotification>> InboxAsync(long userId)
    {
        await using var db = f.OpenDb();
        return await db.UserNotifications.AsNoTracking().Where(n => n.UserId == userId).OrderBy(n => n.UserRecordId).ToListAsync();
    }

    /// <summary>Giao dịch vẫn chờ đối soát và chưa ai được ghi tiền: còn hoàn được.</summary>
    private async Task StillUnmatchedAsync(long transactionId)
    {
        var transaction = await TransactionAsync(transactionId);
        Assert.Equal("Unmatched", transaction.MatchStatus);
        Assert.Null(transaction.PaymentRequestId);
        Assert.Empty(await ApplicationsAsync(transactionId));
    }

    private async Task StillWaitingAsync(Hold hold)
    {
        var (row, request) = await ContributionAsync(hold);
        Assert.Equal("Reserved", row.Status);
        Assert.Null(row.PaidAt);
        Assert.Equal("Pending", request.Status);
    }

    // ---------- Ghép vào khoản góp ----------

    [Fact]
    public async Task Matched_transfer_continues_like_a_transfer_with_the_right_code()
    {
        var hold = await HoldAsync();
        using var admin = f.Admin();
        var stray = await StrayAsync(hold.Batch);
        await StillWaitingAsync(hold);
        await using var db = f.OpenDb();
        var name = await db.AppUsers.Where(u => u.UserId == hold.InvestorId).Select(u => u.FullName).SingleAsync();
        var (before, _) = await ContributionAsync(hold);
        var option = Assert.Single(await OptionsAsync(admin, stray));
        Assert.Equal(hold.ContributionId, option.GetProperty("contributionId").GetInt64());
        Assert.Equal(name, option.GetProperty("investorName").GetString());
        Assert.Equal(Amount, option.GetProperty("amount").GetInt64());
        Assert.Equal(before.ReservedAt, option.GetProperty("reservedAt").GetDateTimeOffset());
        Assert.Equal(before.ExpiresAt, option.GetProperty("expiresAt").GetDateTimeOffset());
        var (ownerInbox, investorInbox) = ((await InboxAsync(hold.Batch.Farmer.UserId)).Count, (await InboxAsync(hold.InvestorId)).Count);

        var matched = await Br15Fixture.Body(await MatchAsync(admin, stray, hold.ContributionId, $"  {Reason}  "));

        Assert.Equal(name, matched.GetProperty("investorName").GetString());
        Assert.Equal(Amount, matched.GetProperty("amount").GetInt64());
        Assert.False(matched.GetProperty("confirmed").GetBoolean());
        var (row, request) = await ContributionAsync(hold);
        Assert.Equal("Reserved", row.Status);
        Assert.NotNull(row.PaidAt);
        Assert.True(row.ExpiresAt > before.ExpiresAt);   // giữ chỗ tới hạn gọi vốn để người nuôi kịp ký
        Assert.Equal("Paid", request.Status);
        var transaction = await TransactionAsync(stray);
        Assert.Equal(("Matched", (long?)request.PaymentRecordId), (transaction.MatchStatus, transaction.PaymentRequestId));
        var applied = Assert.Single(await ApplicationsAsync(stray));
        Assert.Equal(("Contribution", hold.ContributionId, (decimal)Amount), (applied.TargetType, applied.TargetId, applied.Amount));
        Assert.Single(await AuditAsync("payment_request", request.PaymentRecordId, "paid"));
        var log = Assert.Single(await AuditAsync("provider_transaction", stray, "match_to_contribution"));
        Assert.Equal(f.AdminId, log.ActorUserId);
        using (var body = JsonDocument.Parse(log.NewValue!))
        {
            Assert.Equal(Reason, body.RootElement.GetProperty("note").GetString());
            Assert.Equal(hold.ContributionId, body.RootElement.GetProperty("contributionId").GetInt64());
        }

        var toOwner = Assert.Single((await InboxAsync(hold.Batch.Farmer.UserId)).Skip(ownerInbox));
        Assert.Contains("chỉ còn chữ ký của bạn", toOwner.Title);
        Assert.Equal($"/operator/contract?id={hold.ContractId}", toOwner.Link);
        Assert.Contains("12.000.000 đ", Assert.Single((await InboxAsync(hold.InvestorId)).Skip(investorInbox)).Body);

        await Br15Fixture.Body(await hold.Owner.PostAsync($"/api/contracts/{hold.ContractId}/sign", null));
        Assert.Equal("Confirmed", (await ContributionAsync(hold)).Row.Status);
        Assert.Empty(await RefundsAsync(hold.Batch));
        await RejectedAsync(await admin.GetAsync(Url(stray, "contributions")), HttpStatusCode.Conflict, "payment.transaction_not_matchable");
        await RejectedAsync(await RefundAsync(admin, stray), HttpStatusCode.Conflict, "payment.transaction_not_matchable");
    }

    [Fact]
    public async Task Legacy_contribution_with_both_signatures_is_confirmed_at_once()
    {
        var hold = await HoldAsync(legacy: true);
        await Br15Fixture.Body(await hold.Owner.PostAsync($"/api/contracts/{hold.ContractId}/sign", null));
        using var admin = f.Admin();
        var stray = await StrayAsync(hold.Batch);
        var before = (await InboxAsync(hold.Batch.Farmer.UserId)).Count;

        var matched = await Br15Fixture.Body(await MatchAsync(admin, stray, hold.ContributionId));

        Assert.True(matched.GetProperty("confirmed").GetBoolean());
        Assert.Equal("Confirmed", (await ContributionAsync(hold)).Row.Status);
        Assert.Equal($"/operator/batches/{hold.Batch.Code}", Assert.Single((await InboxAsync(hold.Batch.Farmer.UserId)).Skip(before)).Link);
    }

    [Theory]
    [InlineData(Amount - 1)]
    [InlineData(Amount + 1)]
    public async Task Different_amount_is_not_matched(long received)
    {
        var hold = await HoldAsync();
        using var admin = f.Admin();
        var stray = await StrayAsync(hold.Batch, received);

        Assert.Empty(await OptionsAsync(admin, stray));
        await RejectedAsync(await MatchAsync(admin, stray, hold.ContributionId), HttpStatusCode.UnprocessableEntity, "payment.contribution_wrong_amount");

        await StillUnmatchedAsync(stray);
        await StillWaitingAsync(hold);
    }

    public enum Lapsed { Hold, PaymentRequest, ClosedByJob }

    /// <summary>Hết hạn giữa lúc Admin mở hộp và lúc bấm: không ghép, giao dịch vẫn hoàn được.</summary>
    [Theory]
    [InlineData(Lapsed.Hold)]
    [InlineData(Lapsed.PaymentRequest)]
    [InlineData(Lapsed.ClosedByJob)]
    public async Task Expired_hold_is_not_matched_and_the_money_can_be_refunded(Lapsed lapsed)
    {
        var hold = await HoldAsync();
        using var admin = f.Admin();
        var stray = await StrayAsync(hold.Batch);
        Assert.Single(await OptionsAsync(admin, stray));
        var end = DateTimeOffset.UtcNow.AddSeconds(-1);
        await using (var db = f.OpenDb())
        {
            if (lapsed != Lapsed.PaymentRequest)
                await db.Contributions.Where(c => c.ContributionId == hold.ContributionId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, end));
            if (lapsed != Lapsed.Hold)
                await db.PaymentRequests.Where(r => r.ContributionId == hold.ContributionId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, end));
        }
        if (lapsed == Lapsed.ClosedByJob)
        {
            await using var scope = f.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<FundingCloseService>().ExpireReservationsAsync(CancellationToken.None);
        }
        var (before, _) = await ContributionAsync(hold);

        Assert.Empty(await OptionsAsync(admin, stray));
        await RejectedAsync(await MatchAsync(admin, stray, hold.ContributionId), HttpStatusCode.UnprocessableEntity, "payment.contribution_expired");
        await StillUnmatchedAsync(stray);

        await Br15Fixture.Body(await RefundAsync(admin, stray));
        Assert.Equal("LatePayment", (await TransactionAsync(stray)).MatchStatus);
        var (after, _) = await ContributionAsync(hold);
        Assert.Equal((before.Status, before.PaidAt, before.UpdatedAt), (after.Status, after.PaidAt, after.UpdatedAt));
        Assert.Null(after.PaidAt);
    }

    [Fact]
    public async Task Contribution_that_is_not_waiting_for_money_in_this_lot_is_refused()
    {
        var hold = await HoldAsync();
        var elsewhere = await HoldAsync();
        var (_, unsigned) = await Br15Scenario.FundingInvestorAsync(f);
        var noCode = (await Br15Fixture.Body(await Br15Fixture.PostJson(unsigned, $"/api/batches/{hold.Batch.Code}/contributions", new { amount = Amount })))
            .GetProperty("contributionId").GetInt64();
        using var admin = f.Admin();
        await Br15Fixture.Body(await MatchAsync(admin, await StrayAsync(hold.Batch), hold.ContributionId));
        var stray = await StrayAsync(hold.Batch);

        Assert.Empty(await OptionsAsync(admin, stray));
        foreach (var id in new[] { elsewhere.ContributionId, noCode, hold.ContributionId, long.MaxValue })
            await RejectedAsync(await MatchAsync(admin, stray, id), HttpStatusCode.UnprocessableEntity, "payment.contribution_not_matchable");

        await StillUnmatchedAsync(stray);
        await StillWaitingAsync(elsewhere);
        await RejectedAsync(await MatchAsync(admin, long.MaxValue, hold.ContributionId), HttpStatusCode.NotFound, "payment.transaction_not_found");
    }

    [Fact]
    public async Task Only_the_chosen_investor_is_credited_when_two_wait_for_the_same_amount()
    {
        var first = await HoldAsync();
        var second = await HoldAsync(batch: first.Batch);
        using var admin = f.Admin();
        var stray = await StrayAsync(first.Batch);
        // Người giữ chỗ sau lại hết hạn trước: danh sách xếp theo hạn giữ chỗ, không theo thứ tự giữ.
        await using (var db = f.OpenDb())
            await db.Contributions.Where(c => c.ContributionId == second.ContributionId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.Equal([second.ContributionId, first.ContributionId], (await OptionsAsync(admin, stray)).Select(o => o.GetProperty("contributionId").GetInt64()));

        await Br15Fixture.Body(await MatchAsync(admin, stray, first.ContributionId));

        Assert.NotNull((await ContributionAsync(first)).Row.PaidAt);
        await StillWaitingAsync(second);
        Assert.Equal([second.ContributionId], (await OptionsAsync(admin, await StrayAsync(first.Batch))).Select(o => o.GetProperty("contributionId").GetInt64()));
    }

    // ---------- Hoàn tiền ----------

    [Fact]
    public async Task Refund_goes_back_to_the_account_that_sent_it()
    {
        var hold = await HoldAsync();
        using var admin = f.Admin();
        var txnId = $"BANK-{Guid.NewGuid():N}".PadRight(60, '7');   // mã ngân hàng dài nhất
        var stray = await StrayAsync(hold.Batch, txnId: txnId);
        var reason = "Không rõ ai chuyển " + new string('x', 300 - "Không rõ ai chuyển ".Length);

        var refunded = await Br15Fixture.Body(await RefundAsync(admin, stray, $" {reason} "));

        Assert.Equal(Amount, refunded.GetProperty("amount").GetInt64());
        var refund = Assert.Single(await RefundsAsync(hold.Batch));
        Assert.Equal(refund.PaymentRecordId, refunded.GetProperty("instructionId").GetInt64());
        Assert.Equal(("Created", (decimal)Amount, (long?)null, (long?)null), (refund.Status, refund.Amount, refund.ContributionId, refund.OrderId));
        Assert.Contains(txnId, refund.BeneficiaryNote);   // ghi chú cắt ở 200 ký tự vẫn còn đủ mã giao dịch
        Assert.Contains("Không rõ ai chuyển", refund.BeneficiaryNote);
        var transaction = await TransactionAsync(stray);
        Assert.Equal(("LatePayment", (long?)null, (long?)null), (transaction.MatchStatus, transaction.PaymentRequestId, transaction.InstructionId));
        var applied = Assert.Single(await ApplicationsAsync(stray));
        Assert.Equal(("Refund", refund.PaymentRecordId, (decimal)Amount), (applied.TargetType, applied.TargetId, applied.Amount));
        var log = Assert.Single(await AuditAsync("provider_transaction", stray, "refund"));
        Assert.Equal(f.AdminId, log.ActorUserId);
        using (var body = JsonDocument.Parse(log.NewValue!)) Assert.Equal(reason, body.RootElement.GetProperty("note").GetString());
        await RejectedAsync(await MatchAsync(admin, stray, hold.ContributionId), HttpStatusCode.Conflict, "payment.transaction_not_matchable");

        var sent = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{refund.PaymentRecordId}/send", null));

        Assert.Equal("Succeeded", sent.GetProperty("status").GetString());
        using (var body = JsonDocument.Parse(Assert.Single(await AuditAsync("payment_instruction", refund.PaymentRecordId, "send")).NewValue!))
            Assert.True(body.RootElement.GetProperty("toOriginalSender").GetBoolean());
        await StillWaitingAsync(hold);
    }

    /// <summary>Tiền hàng chuyển đúng mã nhưng sai số tiền: giao dịch đã gắn khoản thu của đơn, lệnh hoàn vẫn mang đơn đó.</summary>
    [Fact]
    public async Task Refund_of_a_wrong_order_payment_keeps_the_order()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, legacyFunding: false);
        var customer = await f.CreateUserAsync("Khách", Roles.Customer);
        var now = DateTimeOffset.UtcNow;
        var code = $"OD{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        long orderId;
        await using (var db = f.OpenDb())
        {
            var order = new SalesOrder
            {
                BatchId = batch.BatchId, CustomerId = customer, OrderNo = code, OrderType = "InvoicedSale", SaleReason = "Surplus", Status = "PendingPayment",
                TotalAmount = 500_000, CreatedAt = now, UpdatedAt = now, PlacedAt = now, RecipientName = "Nhà hàng", RecipientPhone = "0901234567",
                ShippingAddress = "Địa điểm nhận",
            };
            db.SalesOrders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.OrderId;
            db.PaymentRequests.Add(new PaymentRequest
            {
                ReferenceCode = code, BatchAccountId = await db.BatchAccounts.Where(a => a.BatchId == batch.BatchId).Select(a => a.BatchRecordId).SingleAsync(),
                Purpose = PaymentPurposes.OrderPayment, Amount = 500_000, OrderId = orderId, ExpiresAt = now.AddHours(1), CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        }
        var stray = await Br15Scenario.TransferAsync(f, batch.BatchId, 400_000, code);
        Assert.Equal((WebhookResult.Unmatched, PaymentPurposes.OrderPayment), (stray.Outcome, stray.Purpose));
        using var admin = f.Admin();

        await Br15Fixture.Body(await RefundAsync(admin, stray.TransactionId!.Value));

        var refund = Assert.Single(await RefundsAsync(batch));
        Assert.Equal((400_000m, (long?)orderId, (long?)null), (refund.Amount, refund.OrderId, refund.ContributionId));
        await using var check = f.OpenDb();
        Assert.Equal("PendingPayment", (await check.SalesOrders.SingleAsync(o => o.OrderId == orderId)).Status);
        Assert.Equal("Pending", (await check.PaymentRequests.SingleAsync(r => r.OrderId == orderId)).Status);
    }

    [Fact]
    public async Task Refund_needs_an_open_batch_account()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, legacyFunding: false);
        var stray = await StrayAsync(batch);
        await using (var db = f.OpenDb())
            await db.BatchAccounts.Where(a => a.BatchId == batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, "Closed"));
        using var admin = f.Admin();

        await RejectedAsync(await RefundAsync(admin, stray), HttpStatusCode.Conflict, "payment.reconciliation_locked");

        await StillUnmatchedAsync(stray);
        Assert.Empty(await RefundsAsync(batch));
    }

    // ---------- Bấm cùng lúc, chuyển lại cùng lúc ----------

    public enum Clash { BothMatch, BothRefund, MatchAndRefund }

    [Theory]
    [InlineData(Clash.BothMatch)]
    [InlineData(Clash.BothRefund)]
    [InlineData(Clash.MatchAndRefund)]
    public async Task Two_admins_at_once_only_one_succeeds(Clash clash)
    {
        var hold = await HoldAsync();
        using var one = f.Admin();
        using var two = f.Client(await f.CreateUserAsync("Admin thứ hai", Roles.PlatformAdmin), Roles.PlatformAdmin);
        var stray = await StrayAsync(hold.Batch);

        var responses = await Task.WhenAll(
            clash == Clash.BothRefund ? RefundAsync(one, stray) : MatchAsync(one, stray, hold.ContributionId),
            clash == Clash.BothMatch ? MatchAsync(two, stray, hold.ContributionId) : RefundAsync(two, stray));

        var winner = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        await RejectedAsync(Assert.Single(responses, r => r != winner), HttpStatusCode.Conflict, "payment.transaction_not_matchable");
        var matched = clash == Clash.BothMatch || clash == Clash.MatchAndRefund && winner == responses[0];
        Assert.Equal(matched ? "Contribution" : "Refund", Assert.Single(await ApplicationsAsync(stray)).TargetType);
        Assert.Equal(matched ? "Matched" : "LatePayment", (await TransactionAsync(stray)).MatchStatus);
        Assert.Equal(matched ? 0 : 1, (await RefundsAsync(hold.Batch)).Count);
        Assert.Equal(matched ? 1 : 0, (await AuditAsync("provider_transaction", stray, "match_to_contribution")).Count);
        Assert.Equal(matched ? 0 : 1, (await AuditAsync("provider_transaction", stray, "refund")).Count);
        Assert.Equal(matched, (await ContributionAsync(hold)).Row.PaidAt is not null);
    }

    public enum Retransfer { Before, After, AtTheSameTime }

    /// <summary>Nhà đầu tư chuyển lại đúng mã trong lúc Admin ghép khoản cũ: đúng một khoản được ghi, khoản kia hoàn.</summary>
    [Theory]
    [InlineData(Retransfer.Before)]
    [InlineData(Retransfer.After)]
    [InlineData(Retransfer.AtTheSameTime)]
    public async Task Investor_who_transfers_again_is_credited_once(Retransfer when)
    {
        var hold = await HoldAsync();
        using var admin = f.Admin();
        var stray = await StrayAsync(hold.Batch);
        var (_, request) = await ContributionAsync(hold);
        Task<WebhookResult> AgainAsync() => Br15Scenario.TransferAsync(f, hold.Batch.BatchId, Amount, request.ReferenceCode);

        WebhookResult again;
        HttpResponseMessage match;
        if (when == Retransfer.AtTheSameTime)
        {
            var (webhook, manual) = (AgainAsync(), MatchAsync(admin, stray, hold.ContributionId));
            await Task.WhenAll(webhook, manual);
            (again, match) = (await webhook, await manual);
        }
        else if (when == Retransfer.Before) (again, match) = (await AgainAsync(), await MatchAsync(admin, stray, hold.ContributionId));
        else
        {
            match = await MatchAsync(admin, stray, hold.ContributionId);
            again = await AgainAsync();
        }

        if (when != Retransfer.AtTheSameTime) Assert.Equal(when == Retransfer.After, match.IsSuccessStatusCode);
        if (match.IsSuccessStatusCode)
            Assert.Equal(WebhookResult.LatePayment, again.Outcome);
        else
        {
            await RejectedAsync(match, HttpStatusCode.UnprocessableEntity, "payment.contribution_not_matchable");
            Assert.Equal(WebhookResult.Matched, again.Outcome);
            await StillUnmatchedAsync(stray);
            await Br15Fixture.Body(await RefundAsync(admin, stray));
        }
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.PaymentApplications.CountAsync(a => a.TargetType == "Contribution" && a.TargetId == hold.ContributionId));
        Assert.Single(await AuditAsync("payment_request", request.PaymentRecordId, "paid"));
        Assert.Equal(Amount, Assert.Single(await RefundsAsync(hold.Batch)).Amount);
        Assert.NotNull((await ContributionAsync(hold)).Row.PaidAt);
    }

    // ---------- Quyền và dữ liệu vào ----------

    [Fact]
    public async Task Only_admins_can_reconcile()
    {
        var hold = await HoldAsync();
        var stray = await StrayAsync(hold.Batch);
        foreach (var client in new[] { hold.Investor, hold.Owner })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url(stray, "contributions"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await MatchAsync(client, stray, hold.ContributionId)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await RefundAsync(client, stray)).StatusCode);
        }
        await StillUnmatchedAsync(stray);
    }

    [Fact]
    public async Task A_reason_of_5_to_300_characters_is_required()
    {
        var hold = await HoldAsync();
        using var admin = f.Admin();
        var stray = await StrayAsync(hold.Batch);
        foreach (var note in new[] { "", "        ", "  abcd  ", new string('x', 301) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await MatchAsync(admin, stray, hold.ContributionId, note)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await RefundAsync(admin, stray, note)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Br15Fixture.PostJson(admin, Url(stray, "refund"), new { })).StatusCode);
        await StillUnmatchedAsync(stray);
        await StillWaitingAsync(hold);
        await Br15Fixture.Body(await RefundAsync(admin, stray, "  abcde  "));
    }
}
