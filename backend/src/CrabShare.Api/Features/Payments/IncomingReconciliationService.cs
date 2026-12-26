using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

public sealed record MatchOrderRequest(string OrderNo);
public sealed record MatchOrderOption(string OrderNo, decimal TotalAmount, decimal MatchedAmount);
public sealed record MatchedOrderResponse(string OrderNo, long? SettlementId);

public sealed class MatchContributionRequest
{
    [Range(1, long.MaxValue, ErrorMessage = "Chọn khoản góp cần ghép.")]
    public long ContributionId { get; set; }

    /// <summary>Căn cứ ghép: vì sao biết khoản tiền này là của người đó.</summary>
    [Required(ErrorMessage = "Ghi căn cứ ghép."), StringLength(300, MinimumLength = 5, ErrorMessage = "Căn cứ ghép cần từ 5 đến 300 ký tự.")]
    public string Note { get; set => field = value?.Trim() ?? ""; } = "";
}

public sealed class RefundTransactionRequest
{
    /// <summary>Lý do hoàn.</summary>
    [Required(ErrorMessage = "Ghi lý do hoàn."), StringLength(300, MinimumLength = 5, ErrorMessage = "Lý do hoàn cần từ 5 đến 300 ký tự.")]
    public string Note { get; set => field = value?.Trim() ?? ""; } = "";
}

public sealed record MatchContributionOption(long ContributionId, string InvestorName, long Amount, DateTimeOffset ReservedAt, DateTimeOffset ExpiresAt);
/// <param name="Confirmed">Khoản góp đã đủ tiền và đủ chữ ký.</param>
public sealed record MatchedContributionResponse(string InvestorName, long Amount, bool Confirmed);
public sealed record RefundedTransactionResponse(long InstructionId, long Amount);

/// <summary>Admin đối soát tay tiền vào chưa khớp: ghép vào đơn bán, ghép vào khoản góp đang chờ tiền, hoặc hoàn về tài khoản đã chuyển.</summary>
public sealed class IncomingReconciliationService(AppDbContext db, IAuditLog audit, TimeProvider clock, PaymentWebhookService webhook, RefundService refunds)
{
    public async Task<IReadOnlyList<MatchOrderOption>> OptionsAsync(long id, CancellationToken ct)
    {
        var credit = await LoadUnmatchedAsync(id, ct);
        return await EligibleOrders(credit).ToListAsync(ct);
    }

    public Task<MatchedOrderResponse> MatchAsync(long id, MatchOrderRequest input, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var credit = await LoadUnmatchedAsync(id, ct);
            var orderNo = input.OrderNo?.Trim();
            if (string.IsNullOrEmpty(orderNo))
                throw new BusinessRuleException("payment.order_required", "Chọn đơn cần ghép.");
            var option = await EligibleOrders(credit, orderNo).SingleOrDefaultAsync(ct)
                ?? throw new BusinessRuleException("payment.order_not_matchable",
                    "Đơn không còn khoản thiếu bằng số tiền này trong cùng lô. Hãy kiểm tra lại giao dịch.");
            var orderId = await db.SalesOrders.Where(o => o.OrderNo == option.OrderNo && o.BatchId == credit.BatchAccount.BatchId)
                .Select(o => o.OrderId).SingleAsync(ct);
            var legacy = await UnallocatedMatchedCredits(credit.BatchAccountId)
                .Where(t => t.PaymentRequestId == null ? t.ReferenceCode == option.OrderNo : t.PaymentRequest!.OrderId == orderId)
                .ToListAsync(ct);
            var now = AuditChain.Timestamp(clock.GetUtcNow());
            foreach (var receipt in legacy.Append(credit))
            {
                db.PaymentApplications.Add(new PaymentApplication
                {
                    TransactionId = receipt.PaymentRecordId, TargetType = PaymentPurposes.OrderPayment,
                    TargetId = orderId, Amount = receipt.Amount, AppliedAt = now,
                });
            }
            credit.MatchStatus = "Matched";
            await audit.WriteAsync("provider_transaction", id, "match_to_order",
                new { matchStatus = "Unmatched" },
                new { credit.MatchStatus, credit.ProviderTxnId, credit.Amount, option.OrderNo, orderId, option.MatchedAmount,
                    legacyTransactionIds = legacy.Select(t => t.PaymentRecordId).ToArray() }, now, ct);
            return new MatchedOrderResponse(option.OrderNo, await db.Settlements.Where(s => s.BatchId == credit.BatchAccount.BatchId)
                .Select(s => (long?)s.SettlementRecordId).SingleOrDefaultAsync(ct));
        }, ct);

    public async Task<IReadOnlyList<MatchContributionOption>> ContributionOptionsAsync(long id, CancellationToken ct)
    {
        var credit = await LoadUnmatchedAsync(id, ct);
        return await WaitingContributions(credit, clock.GetUtcNow())
            .OrderBy(r => r.Contribution!.ExpiresAt).ThenBy(r => r.ContributionId).Select(ToOption).ToListAsync(ct);
    }

    /// <summary>Ghép vào khoản góp Admin chọn rồi đi tiếp đúng đường của webhook khi khớp mã: ghi tiền, xác nhận khoản góp nếu đủ chữ ký, báo các bên.</summary>
    public async Task<MatchedContributionResponse> MatchContributionAsync(long id, MatchContributionRequest input, CancellationToken ct)
    {
        var (response, matched) = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var credit = await LoadUnmatchedAsync(id, ct);
            var now = AuditChain.Timestamp(clock.GetUtcNow());
            var waiting = WaitingContributions(credit, now).Where(r => r.ContributionId == input.ContributionId);
            var option = await waiting.Select(ToOption).SingleOrDefaultAsync(ct)
                ?? throw await WhyNotWaitingAsync(credit, input.ContributionId, now, ct);
            var request = await waiting.SingleAsync(ct);
            var before = new { matchStatus = credit.MatchStatus, credit.PaymentRequestId };
            await webhook.ApplyMatchAsync(credit, request, now, ct);
            await audit.WriteAsync("provider_transaction", id, "match_to_contribution", before,
                new { credit.MatchStatus, credit.PaymentRequestId, credit.ProviderTxnId, amount = option.Amount, option.ContributionId, input.Note }, now, ct);
            var confirmed = await db.Contributions.AnyAsync(c => c.ContributionId == option.ContributionId && c.Status == "Confirmed", ct);
            return (new MatchedContributionResponse(option.InvestorName, option.Amount, confirmed),
                new PaymentWebhookService.MatchedEmailInfo(request.Purpose, option.Amount, request.ReferenceCode, credit.BatchAccount.Batch.BatchCode,
                    request.ContributionId, request.OrderId));
        }, ct);
        await webhook.NotifyMatchedAsync(matched, ct);
        return response;
    }

    /// <summary>Lập lệnh hoàn đủ số đã nhận; Admin gửi lệnh ở danh sách lệnh chi. Tiền đến muộn không đổi số đã chốt nên hoàn được cả khi quyết toán đã duyệt.</summary>
    public Task<RefundedTransactionResponse> RefundAsync(long id, RefundTransactionRequest input, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var credit = await LoadUnmatchedAsync(id, ct, allowSettled: true);
            var now = AuditChain.Timestamp(clock.GetUtcNow());
            // Ghi chú lệnh cắt ở 200 ký tự: mã giao dịch là căn cứ trả về đúng tài khoản nên đứng trước lý do.
            var refund = await refunds.CreateRefundAsync(credit.BatchAccountId, credit.Amount, credit.PaymentRequest?.ContributionId, credit.PaymentRequest?.OrderId,
                $"Hoàn giao dịch {credit.ProviderTxnId}: {input.Note}", now, ct);
            credit.MatchStatus = WebhookResult.LatePayment;
            db.PaymentApplications.Add(new PaymentApplication
            {
                TransactionId = id, TargetType = "Refund", TargetId = refund.PaymentRecordId, Amount = credit.Amount, AppliedAt = now,
            });
            await audit.WriteAsync("provider_transaction", id, "refund", new { matchStatus = WebhookResult.Unmatched },
                new { credit.MatchStatus, credit.ProviderTxnId, amount = (long)credit.Amount, refundInstructionId = refund.PaymentRecordId, input.Note }, now, ct);
            return new RefundedTransactionResponse(refund.PaymentRecordId, (long)credit.Amount);
        }, ct);

    /// <summary>Yêu cầu thanh toán của các khoản góp ở cùng Lô còn giữ chỗ, chưa trả, chờ đúng số tiền này. Danh sách chọn và lúc ghép cùng dùng.</summary>
    private IQueryable<PaymentRequest> WaitingContributions(ProviderTransaction credit, DateTimeOffset now)
        => db.PaymentRequests.Where(r => r.BatchAccountId == credit.BatchAccountId && r.Purpose == PaymentPurposes.Contribution &&
            r.Status == "Pending" && r.ExpiresAt > now && r.Amount == credit.Amount &&
            r.Contribution!.Status == "Reserved" && r.Contribution.PaidAt == null && r.Contribution.ExpiresAt > now);

    private static readonly Expression<Func<PaymentRequest, MatchContributionOption>> ToOption = r => new MatchContributionOption(
        r.Contribution!.ContributionId,
        r.Contribution.Investor.InvestorKind == "Organization" && r.Contribution.Investor.OrganizationName != null
            ? r.Contribution.Investor.OrganizationName : r.Contribution.Investor.User.FullName,
        (long)r.Amount, r.Contribution.ReservedAt, r.Contribution.ExpiresAt);

    private async Task<BusinessRuleException> WhyNotWaitingAsync(ProviderTransaction credit, long contributionId, DateTimeOffset now, CancellationToken ct)
    {
        var last = await db.PaymentRequests.AsNoTracking().Include(r => r.Contribution)
            .Where(r => r.ContributionId == contributionId && r.BatchAccountId == credit.BatchAccountId && r.Purpose == PaymentPurposes.Contribution)
            .OrderByDescending(r => r.PaymentRecordId).FirstOrDefaultAsync(ct);
        if (last?.Contribution is not { PaidAt: null, Status: "Reserved" or "Expired" } contribution || last.Status is not ("Pending" or "Expired"))
            return new BusinessRuleException("payment.contribution_not_matchable",
                "Khoản góp này không còn chờ tiền trong Lô nhận giao dịch. Hãy chọn khoản khác hoặc hoàn tiền.");
        if (contribution.Status == "Expired" || contribution.ExpiresAt <= now || last.Status == "Expired" || last.ExpiresAt <= now)
            return new BusinessRuleException("payment.contribution_expired", "Khoản góp đã hết thời gian giữ chỗ nên không ghép được. Hãy hoàn tiền.");
        return new BusinessRuleException("payment.contribution_wrong_amount",
            $"Giao dịch {credit.Amount:N0} đ khác số tiền {last.Amount:N0} đ khoản góp cần chuyển. Hãy hoàn tiền để nhà đầu tư chuyển lại đúng số.");
    }

    /// <param name="allowSettled">Vẫn nhận giao dịch khi bảng quyết toán đã duyệt, miễn tài khoản Lô còn mở (chỉ dùng để hoàn tiền).</param>
    private async Task<ProviderTransaction> LoadUnmatchedAsync(long id, CancellationToken ct, bool allowSettled = false)
    {
        var credit = await db.ProviderTransactions.Include(t => t.BatchAccount).ThenInclude(a => a.Batch).Include(t => t.PaymentRequest)
            .SingleOrDefaultAsync(t => t.PaymentRecordId == id, ct)
            ?? throw new NotFoundException("payment.transaction_not_found", "Không tìm thấy giao dịch.");
        if (credit.Direction != "In" || credit.Amount <= 0 || credit.MatchStatus != "Unmatched" || credit.InstructionId != null ||
            await db.PaymentApplications.AnyAsync(a => a.TransactionId == id, ct))
            throw new ConflictException("payment.transaction_not_matchable", "Giao dịch này đã được xử lý.");
        if (credit.BatchAccount.Status != "Open" || !allowSettled && await db.Settlements.AnyAsync(s =>
            s.BatchId == credit.BatchAccount.BatchId && s.ApprovedAt != null, ct))
            throw new ConflictException("payment.reconciliation_locked", "Tài khoản lô đã đóng hoặc bảng quyết toán đã được duyệt.");
        return credit;
    }

    // Some historical receipts have the order number but no application row.
    private IQueryable<ProviderTransaction> UnallocatedMatchedCredits(long accountId)
        => db.ProviderTransactions.Where(t => t.BatchAccountId == accountId && t.Direction == "In" && t.MatchStatus == "Matched" &&
            t.InstructionId == null && (t.PaymentRequestId == null || t.PaymentRequest!.Purpose == PaymentPurposes.OrderPayment) &&
            !db.PaymentApplications.Any(a => a.TransactionId == t.PaymentRecordId));

    private IQueryable<MatchOrderOption> EligibleOrders(ProviderTransaction credit, string? orderNo = null)
    {
        var applied = db.PaymentApplications.Where(a => a.TargetType == PaymentPurposes.OrderPayment && a.Status == "Applied");
        var legacy = UnallocatedMatchedCredits(credit.BatchAccountId);
        var orders = db.SalesOrders.Where(o => o.BatchId == credit.BatchAccount.BatchId &&
            (o.OrderType == "InvoicedSale" || o.OrderType == "FinalOrder") && o.PaidAt != null && o.Status != "Cancelled" && o.Status != "Returned");
        if (orderNo != null)
            orders = orders.Where(o => o.OrderNo == orderNo);
        if (credit.PaymentRequest is { } request)
            orders = orders.Where(o => request.Purpose == PaymentPurposes.OrderPayment && request.OrderId == o.OrderId &&
                request.Status == "Paid");
        return from o in orders
               let allocated = applied.Where(a => a.TargetId == o.OrderId).Sum(a => (decimal?)a.Amount) ?? 0
               let historical = legacy.Where(t => t.PaymentRequestId == null ? t.ReferenceCode == o.OrderNo : t.PaymentRequest!.OrderId == o.OrderId)
                   .Sum(t => (decimal?)t.Amount) ?? 0
               where o.TotalAmount - allocated - historical == credit.Amount
               orderby o.OrderNo
               select new MatchOrderOption(o.OrderNo, o.TotalAmount, allocated + historical);
    }
}
