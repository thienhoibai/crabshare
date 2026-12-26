using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// Xử lý một giao dịch tiền VÀO do trung gian thanh toán báo về (TH-06, TL-10 §5): ghi <c>provider_transaction</c> đúng một
/// dòng cho mỗi <c>provider_txn_id</c>, khớp mã đối chiếu trong nội dung chuyển khoản với <c>payment_request</c>, rồi báo
/// module chủ của khoản thu qua <see cref="IPaymentPurposeHandler"/>. Toàn bộ chạy trong một transaction có khoá chuỗi audit,
/// nên hai webhook cùng lúc chạy lần lượt; webhook gửi lặp lại trả <see cref="WebhookResult.Duplicate"/> và không ghi gì.
/// </summary>
public sealed partial class PaymentWebhookService(
    AppDbContext db, IAuditLog audit, TimeProvider clock, RefundService refunds,
    IEnumerable<IPaymentPurposeHandler> handlers, ILogger<PaymentWebhookService> log,
    IPaymentEmailNotifier? emailNotifier = null, IWorkflowEmailNotifier? workflowEmail = null)
{
    private const int ReferenceCodeMaxLength = 60;
    internal sealed record MatchedEmailInfo(string Purpose, long Amount, string ReferenceCode, string BatchCode, long? ContributionId, long? OrderId,
        long? ExpectedAmount = null, DateTimeOffset ExpiresAt = default);

    public async Task<WebhookResult> ProcessAsync(ProviderPaymentNotification txn, CancellationToken ct)
    {
        try
        {
            var (result, matched) = await db.InTransactionAsync(() => ProcessInsideTransactionAsync(txn, ct), ct);
            if (matched is { ExpectedAmount: { } expected })
            {
                if (emailNotifier is not null && matched.OrderId is { } wrongOrderId)
                    await emailNotifier.NotifyWrongDepositAsync(wrongOrderId, matched.Amount, expected, matched.ExpiresAt, ct);
                else if (emailNotifier is not null && matched.ContributionId is { } wrongContributionId)
                    await emailNotifier.NotifyWrongContributionAsync(wrongContributionId, matched.Amount, expected, matched.ExpiresAt, ct);
            }
            else if (matched is not null)
                await NotifyMatchedAsync(matched, ct);
            return result;
        }
        catch (DbUpdateException ex) when (IsDuplicateProviderTxn(ex))
        {
            // Hai webhook cùng provider_txn_id chạy sát nhau: dòng kia đã commit trước, coi lần này là gửi lại
            db.ChangeTracker.Clear();
            var existing = await db.ProviderTransactions.AsNoTracking()
                .Include(t => t.PaymentRequest)
                .SingleAsync(t => t.ProviderTxnId == txn.ProviderTxnId, ct);
            return Duplicate(existing);
        }
    }

    /// <summary>Báo các bên sau khi một khoản thu đã <c>Paid</c> và transaction đã lưu; dùng cho webhook và khi Admin ghép tay.</summary>
    internal async Task NotifyMatchedAsync(MatchedEmailInfo matched, CancellationToken ct)
    {
        if (emailNotifier is not null)
            await emailNotifier.NotifyPaymentMatchedAsync(matched.Purpose, matched.Amount, matched.ReferenceCode,
                matched.BatchCode, matched.ContributionId, matched.OrderId, ct);
        // Tiền đã lưu: bên gọi ngắt kết nối lúc này thì vẫn phải báo, vì lần gửi lại chỉ còn là giao dịch trùng và không báo nữa
        if (emailNotifier is not null && matched is { Purpose: PaymentPurposes.Contribution, ContributionId: { } paidContributionId })
            await emailNotifier.NotifyContributionPaidToOperatorAsync(paidContributionId, matched.Amount, CancellationToken.None);
        if (workflowEmail is not null && matched is { Purpose: PaymentPurposes.PreOrderDeposit, OrderId: { } oid })
            await workflowEmail.NotifyPreorderDepositedToOperatorAsync(oid, matched.BatchCode, matched.Amount, matched.ReferenceCode, ct);
    }

    private async Task<(WebhookResult Result, MatchedEmailInfo? Matched)> ProcessInsideTransactionAsync(ProviderPaymentNotification txn, CancellationToken ct)
    {
        await audit.LockAsync(ct);
        var existing = await db.ProviderTransactions.AsNoTracking().Include(t => t.PaymentRequest)
            .SingleOrDefaultAsync(t => t.ProviderTxnId == txn.ProviderTxnId, ct);
        if (existing is not null)
        {
            log.LogInformation("Webhook gửi lại giao dịch {ProviderTxnId}, đã ghi ở transaction_id {TransactionId}", txn.ProviderTxnId, existing.PaymentRecordId);
            return (Duplicate(existing), null);
        }

        var account = await db.BatchAccounts.AsNoTracking().Include(a => a.Batch).SingleOrDefaultAsync(a => a.ProviderAccountNo == txn.AccountNo, ct)
                      ?? throw new BusinessRuleException("payment.unknown_account", $"Không có tài khoản lô nào mang số {txn.AccountNo}.");
        var now = AuditChain.Timestamp(clock.GetUtcNow());
        var content = txn.Content?.Trim() ?? "";
        var transaction = new ProviderTransaction
        {
            ProviderTxnId = txn.ProviderTxnId,
            BatchAccountId = account.BatchRecordId,
            Direction = "In",
            Amount = txn.Amount,
            ReferenceCode = content.Length > ReferenceCodeMaxLength ? content[..ReferenceCodeMaxLength] : (content.Length == 0 ? null : content),
            MatchStatus = WebhookResult.Unmatched,
            OccurredAt = txn.OccurredAt,
            ReceivedAt = now,
        };
        db.ProviderTransactions.Add(transaction);

        var request = await FindRequestAsync(content, ct);
        bool delayedResale = request is not null && request.BatchAccountId == account.BatchRecordId &&
            request.Amount == txn.Amount && txn.OccurredAt < request.ExpiresAt && request.ExpiresAt <= now &&
            request.Purpose == PaymentPurposes.OrderPayment && (request.Status is "Pending" or "Expired") &&
            await RestoreTimelyResaleAsync(request, now, ct);
        string reason;
        long? refundInstructionId = null;
        var wrongAmount = false;
        if (request is null)
        {
            reason = "Không tìm thấy mã đối chiếu trong nội dung chuyển khoản.";
        }
        else if (request.BatchAccountId != account.BatchRecordId)
        {
            reason = $"Mã {request.ReferenceCode} thuộc tài khoản lô khác (chuyển nhầm tài khoản).";
            request = null;
        }
        else if (!delayedResale && (request.Status != "Pending" || request.ExpiresAt <= now || request.ExpiresAt <= txn.OccurredAt))
        {
            // Tiền đến khi khoản thu đã hết hạn / huỷ / đã trả: ghi nhận trả trễ và lập lệnh hoàn (TL-10 §5.3)
            transaction.PaymentRequestId = request.PaymentRecordId;
            transaction.MatchStatus = WebhookResult.LatePayment;
            var before = request.Status;
            if (request.Status == "Pending")
            {
                request.Status = "Expired";
                request.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("payment_request", request.PaymentRecordId, "expire", new { status = before },
                    new { status = request.Status, reason = "Tiền đến sau hạn" }, now, ct);
            }
            var refund = await refunds.CreateRefundAsync(account.BatchRecordId, txn.Amount, request.ContributionId, request.OrderId,
                $"Hoàn tiền trả trễ: {request.ReferenceCode} (giao dịch {txn.ProviderTxnId})", now, ct);
            refundInstructionId = refund.PaymentRecordId;
            reason = $"Khoản thu {request.ReferenceCode} đã {before} khi tiền đến; lập lệnh hoàn #{refund.PaymentRecordId}.";
        }
        else if (request.Amount != txn.Amount && request.Purpose is (PaymentPurposes.PreOrderDeposit or PaymentPurposes.Contribution))
        {
            // Cọc hoặc vốn góp chuyển sai số tiền: không tính là đã trả, lập lệnh hoàn đủ số đã nhận và báo người chuyển.
            // Đơn hoặc giữ chỗ vẫn còn tới hạn nên người đó chuyển lại đúng số được.
            var what = request.Purpose == PaymentPurposes.Contribution ? "vốn góp" : "cọc";
            transaction.PaymentRequestId = request.PaymentRecordId;
            transaction.MatchStatus = WebhookResult.LatePayment;
            var refund = await refunds.CreateRefundAsync(account.BatchRecordId, txn.Amount, request.ContributionId, request.OrderId,
                $"Hoàn {what} chuyển sai số tiền: {request.ReferenceCode} (giao dịch {txn.ProviderTxnId})", now, ct);
            refundInstructionId = refund.PaymentRecordId;
            wrongAmount = true;
            reason = $"Số tiền {txn.Amount:N0} khác tiền {what} {request.Amount:N0} của mã {request.ReferenceCode}; lập lệnh hoàn #{refund.PaymentRecordId}.";
        }
        else if (request.Amount != txn.Amount)
        {
            transaction.PaymentRequestId = request.PaymentRecordId;
            reason = $"Số tiền {txn.Amount:N0} khác số tiền yêu cầu {request.Amount:N0} của mã {request.ReferenceCode}; chờ đối soát tay.";
        }
        else
        {
            await ApplyMatchAsync(transaction, request, now, ct);
            reason = $"Khớp mã {request.ReferenceCode}, khoản thu chuyển sang Paid.";
        }

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("provider_transaction", transaction.PaymentRecordId, "receive", null, new
        {
            txn.ProviderTxnId, txn.AccountNo, amount = txn.Amount, content, txn.OccurredAt,
            transaction.MatchStatus, transaction.PaymentRequestId, refundInstructionId, reason,
        }, now, ct);
        var matchedInfo = (wrongAmount || transaction.MatchStatus == WebhookResult.Matched) && request is not null
            ? new MatchedEmailInfo(request.Purpose, txn.Amount, request.ReferenceCode, account.Batch.BatchCode, request.ContributionId, request.OrderId,
                wrongAmount ? (long)request.Amount : null, request.ExpiresAt)
            : null;
        return (new WebhookResult(transaction.MatchStatus, transaction.PaymentRecordId, request?.ReferenceCode,
            transaction.PaymentRequestId, request?.Purpose, refundInstructionId), matchedInfo);
    }

    /// <summary>
    /// Ghi một giao dịch là tiền trả cho một khoản thu đang chờ, đúng số tiền: khoản thu <c>Paid</c>, phân bổ tiền, audit, rồi báo module chủ.
    /// Dùng cho webhook và khi Admin ghép tay. Gọi BÊN TRONG transaction đã khoá chuỗi audit; người gọi đã kiểm khoản thu còn nhận được tiền.
    /// </summary>
    internal async Task ApplyMatchAsync(ProviderTransaction transaction, PaymentRequest request, DateTimeOffset now, CancellationToken ct)
    {
        transaction.PaymentRequestId = request.PaymentRecordId;
        transaction.MatchStatus = WebhookResult.Matched;
        request.Status = "Paid";
        request.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        // BR-068: giao dịch được phân bổ vào đúng nghĩa vụ nó trả; một giao dịch không phân bổ quá số tiền của nó (trigger CSDL).
        db.PaymentApplications.Add(new PaymentApplication
        {
            TransactionId = transaction.PaymentRecordId, TargetType = ApplicationTarget(request.Purpose),
            TargetId = request.ContributionId ?? request.OrderId ?? request.OfftakeId ?? request.PaymentRecordId,
            Amount = transaction.Amount, Status = "Applied", AppliedAt = now,
        });
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("payment_request", request.PaymentRecordId, "paid", new { status = "Pending" },
            new { status = "Paid", transaction.ProviderTxnId, amount = (long)transaction.Amount, transaction.OccurredAt }, now, ct);

        var handler = handlers.FirstOrDefault(h => h.Purpose == request.Purpose);
        if (handler is null)
            log.LogWarning("Chưa có IPaymentPurposeHandler cho mục đích {Purpose}; khoản thu {PaymentRequestId} đã Paid nhưng module chủ chưa được báo",
                request.Purpose, request.PaymentRecordId);
        else
            await handler.OnPaidAsync(request, now, ct);
    }

    /// <summary>
    /// Nội dung chuyển khoản do người chuyển gõ, có thể kèm chữ khác ("GV1234567890A gop von lo 2"), nên tách thành các
    /// cụm chữ-số in hoa ≤ 13 ký tự rồi tìm payment_request có mã trùng một cụm. Nhiều cụm trùng (hiếm) thì ưu tiên mã còn Pending.
    /// </summary>
    private async Task<PaymentRequest?> FindRequestAsync(string content, CancellationToken ct)
    {
        var tokens = TokenPattern().Matches(content.ToUpperInvariant())
            .Select(m => m.Value)
            .Where(t => t.Length <= PaymentRequestService.ReferenceCodeLength)
            .Distinct()
            .ToList();
        if (tokens.Count == 0) return null;
        var candidates = await db.PaymentRequests.Where(r => tokens.Contains(r.ReferenceCode)).ToListAsync(ct);
        return candidates.OrderBy(r => r.Status == "Pending" ? 0 : 1).ThenByDescending(r => r.PaymentRecordId).FirstOrDefault();
    }

    private async Task<bool> RestoreTimelyResaleAsync(PaymentRequest request, DateTimeOffset now, CancellationToken ct)
    {
        var order = await db.SalesOrders.SingleOrDefaultAsync(o => o.OrderId == request.OrderId, ct);
        if (order is null || !order.IsPrepaidResale || order.PaidAt != null) return false;
        if (order.Status == "PendingPayment") return true;
        if (order.Status != "Cancelled" || order.CancelReason != "Hết thời gian giữ gói mua lại") return false;
        var held = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId).ToListAsync(ct);
        if (held.Count == 0 || held.Any(a => a.Status != "Released")) return false;
        var ids = held.Select(a => a.CrabUnitId).ToList();
        if (await db.InventoryAllocations.AnyAsync(a => ids.Contains(a.CrabUnitId) && a.OrderId != order.OrderId && a.ReleasedAt == null, ct)) return false;
        var usable = await (from c in db.CrabUnits join g in db.GradeDecisions on c.CrabUnitId equals g.CrabUnitId
            where ids.Contains(c.CrabUnitId) && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned") &&
                g.Status == "Approved" && g.IsCurrent && !g.IsSubstandard
            select new { Crab = c, g.GradeDecisionId }).ToDictionaryAsync(x => x.Crab.CrabUnitId, ct);
        if (held.Any(a => !usable.TryGetValue(a.CrabUnitId, out var x) || x.GradeDecisionId != a.GradeDecisionId)) return false;
        foreach (var a in held)
        {
            a.Status = "Active";
            a.ReleasedAt = null;
            a.ReleaseReason = null;
            usable[a.CrabUnitId].Crab.InventoryStatus = "Allocated";
            usable[a.CrabUnitId].Crab.UpdatedAt = now;
        }
        await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "Allocated").SetProperty(t => t.UpdatedAt, now), ct);
        order.Status = "PendingPayment";
        order.CancelledAt = null;
        order.CancelReason = null;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("sales_order", order.OrderId, "restore_timely_resale", null, new { order.Status }, now, ct);
        return true;
    }

    private static WebhookResult Duplicate(ProviderTransaction existing)
        => new(WebhookResult.Duplicate, existing.PaymentRecordId, existing.PaymentRequest?.ReferenceCode,
            existing.PaymentRequestId, existing.PaymentRequest?.Purpose, null);

    /// <summary>Loại nghĩa vụ mà khoản thu trả (BR-068).</summary>
    internal static string ApplicationTarget(string purpose) => purpose switch
    {
        PaymentPurposes.Contribution => "Contribution",
        PaymentPurposes.PreOrderDeposit => "OrderDeposit",
        PaymentPurposes.PreOrderBalance => "TrancheBalance",
        PaymentPurposes.OrderPayment => "OrderPayment",
        _ => "Other",
    };

    private static bool IsDuplicateProviderTxn(DbUpdateException ex)
        => ex.InnerException is SqlException { Number: 2627 or 2601 } sql && sql.Message.Contains("uq_provider_transaction_provider_txn_id");

    [GeneratedRegex("[A-Z0-9]+")]
    private static partial Regex TokenPattern();
}
