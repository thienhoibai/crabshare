using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

public sealed record MatchOrderRequest(string OrderNo);
public sealed record MatchOrderOption(string OrderNo, decimal TotalAmount, decimal MatchedAmount);
public sealed record MatchedOrderResponse(string OrderNo, long? SettlementId);

public sealed class IncomingReconciliationService(AppDbContext db, IAuditLog audit, TimeProvider clock)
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

    private async Task<ProviderTransaction> LoadUnmatchedAsync(long id, CancellationToken ct)
    {
        var credit = await db.ProviderTransactions.Include(t => t.BatchAccount).Include(t => t.PaymentRequest)
            .SingleOrDefaultAsync(t => t.PaymentRecordId == id, ct)
            ?? throw new NotFoundException("payment.transaction_not_found", "Không tìm thấy giao dịch.");
        if (credit.Direction != "In" || credit.Amount <= 0 || credit.MatchStatus != "Unmatched" || credit.InstructionId != null ||
            await db.PaymentApplications.AnyAsync(a => a.TransactionId == id, ct))
            throw new ConflictException("payment.transaction_not_matchable", "Giao dịch không còn chờ ghép vào đơn.");
        if (credit.BatchAccount.Status != "Open" || await db.Settlements.AnyAsync(s =>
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
