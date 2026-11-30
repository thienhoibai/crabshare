using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Accounts;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// UC40 gửi lệnh chi và đối soát (TH-10, TL-10): admin gửi một lệnh chi (giải ngân, hoàn tiền, chi trả) qua
/// <see cref="IPaymentGateway.SendPayoutAsync"/>. Bản sandbox xác nhận ngay nên lệnh đi thẳng Created → Succeeded và ghi một dòng
/// <c>provider_transaction</c> chiều Out (khớp lệnh); bị từ chối → Failed, gửi lại được. Hoàn vốn góp của lô huỷ thành công thì
/// khoản góp chuyển Refunded (TL-17: chỉ đánh dấu hoàn khi trung gian xác nhận). Hoàn tiền đơn hàng chỉ đổi lệnh chi, không sửa đơn.
/// </summary>
public sealed class PayoutSendService(AppDbContext db, IAuditLog audit, TimeProvider clock, IPaymentGateway gateway,
    PayoutRecipientService recipients, IPaymentEmailNotifier? emailNotifier = null, IWorkflowEmailNotifier? workflowEmail = null)
{
    /// <summary>Đích "trả về đúng tài khoản đã chuyển" khi người nhận chưa khai tài khoản nhận tiền (chỉ dùng với hoàn tiền, bản sandbox).</summary>
    private static readonly (string Bank, string Account, string Name) OriginalSender = ("SOURCE", "ORIGINAL-SENDER", "Tài khoản đã chuyển tiền");

    /// <summary>Đích của lệnh nộp thuế người nuôi khai thay (TL-14 §6.6): tài khoản thu ngân sách tại kho bạc (bản sandbox).</summary>
    private static readonly (string Bank, string Account, string Name) StateTreasury = ("KBNN", "THU-NGAN-SACH", "Kho bạc Nhà nước — thu ngân sách");

    /// <summary>Đích của phí nền tảng (lô P, BR-188) và hoa hồng (lô A, BR-201): tài khoản của CrabShare (bản sandbox).</summary>
    private static readonly (string Bank, string Account, string Name) PlatformAccount = ("CRABSHARE", "PHI-NEN-TANG", "CrabShare — phí nền tảng và hoa hồng");

    private Task<PayoutAccount?> ActivePayoutOfUserAsync(long userId, CancellationToken ct) => db.PayoutAccounts.AsNoTracking()
        .Where(p => p.OwnerUserId == userId && p.Status == "Active")
        .OrderByDescending(p => p.UserRecordId).FirstOrDefaultAsync(ct);

    public async Task<PaymentInstructionResponse> SendAsync(long instructionId, CancellationToken ct)
    {
        (long Id, string Type, decimal Amount, string Ref, long BatchId, string BatchCode, long? OwnerUserId, long? OwnerOperatorId, long? InvestorId, long? OrderCustomerId)? notify = null;
        var response = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var instruction = await db.PaymentInstructions
                .Include(i => i.BatchAccount).ThenInclude(a => a.Batch)
                .Include(i => i.PayoutAccount)
                .Include(i => i.Contribution)
                .SingleOrDefaultAsync(i => i.PaymentRecordId == instructionId, ct)
                ?? throw new NotFoundException("payment.instruction_not_found", "Không tìm thấy lệnh chi.");
            if (instruction.Status is not ("Created" or "Failed"))
                throw new ConflictException("payment.instruction_already_sent", $"Lệnh chi đang ở trạng thái {instruction.Status}, không gửi lại được.");
            if (instruction.BatchAccount.Status != "Open")
                throw new BusinessRuleException("payment.batch_account_unavailable", "Tài khoản chuyên dùng của lô không ở trạng thái mở.");

            var payout = instruction.PayoutAccount;
            if (payout is null && instruction.InstructionType == "Refund" && instruction.Contribution is { } refunded)
                payout = await ActivePayoutOfUserAsync(refunded.InvestorId, ct);
            // Chi trả quyết toán (TH-14): nhà đầu tư thêm tài khoản nhận tiền sau lúc duyệt thì lấy tài khoản đang dùng lúc gửi
            if (payout is null && instruction is { InstructionType: "Payout", SettlementLineId: { } lineId })
                payout = await ActivePayoutOfUserAsync(
                    await db.SettlementLines.Where(l => l.SettlementRecordId == lineId).Select(l => l.InvestorId).SingleAsync(ct), ct);
            if (payout is null && instruction.InstructionType is not ("Refund" or "TaxPayment" or "PlatformFee" or "Commission"))
                throw new BusinessRuleException("payment.no_payout_account", "Người nhận chưa có tài khoản nhận tiền đang dùng.");
            if (payout is not null)
            {
                if (payout.Status != "Active" || payout.NameMatchStatus != "Matched")
                    throw new BusinessRuleException("payment.payout_account_unavailable",
                        "Tài khoản nhận tiền cần đang hoạt động và đã đối chiếu tên.");
                var recipient = payout.OwnerUserId is { } userId
                    ? await recipients.ForUserAsync(userId, ct)
                    : await recipients.ForOperatorAsync(payout.OwnerOperatorId!.Value, ct);
                if (!recipient.Verified)
                    throw new BusinessRuleException("payment.recipient_unverified",
                        "Hồ sơ người nhận tiền cần được xác minh trước khi gửi lệnh chi.");
                if (!LegalNames.Match(recipient.LegalName, payout.AccountHolderName))
                    throw new BusinessRuleException("payment.payout_name_mismatch",
                        "Tên chủ tài khoản chưa khớp tên pháp lý hiện tại. Cần đối chiếu lại tài khoản nhận tiền.");
            }
            var (bank, accountNo, name) = payout is not null ? (payout.BankCode, payout.AccountNo, payout.AccountHolderName)
                : instruction.InstructionType == "TaxPayment" ? StateTreasury
                : instruction.InstructionType is "PlatformFee" or "Commission" ? PlatformAccount : OriginalSender;

            var reference = $"CHI{instruction.PaymentRecordId:D8}";
            var now = Now();
            var before = new { instruction.Status };
            var result = await gateway.SendPayoutAsync(new PayoutRequest(instruction.BatchAccount.ProviderAccountNo, bank, accountNo, name,
                instruction.Amount, reference), ct);
            instruction.SentAt = now;
            instruction.UpdatedAt = now;
            if (result.Accepted)
            {
                instruction.Status = "Succeeded";
                instruction.CompletedAt = now;
                db.ProviderTransactions.Add(new ProviderTransaction
                {
                    ProviderTxnId = result.ProviderTransactionId, BatchAccountId = instruction.BatchAccountId, Direction = "Out",
                    Amount = instruction.Amount, ReferenceCode = reference, InstructionId = instruction.PaymentRecordId,
                    MatchStatus = "Matched", OccurredAt = now, ReceivedAt = now,
                });
            }
            else
                instruction.Status = "Failed";
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "send", before, new
            {
                instruction.Status, type = instruction.InstructionType, amount = (long)instruction.Amount, reference,
                providerTransactionId = result.Accepted ? result.ProviderTransactionId : null, error = result.Error,
                toOriginalSender = payout is null,
            }, now, ct);

            // Hoàn 100% vốn của lô huỷ (TH-07) đã được trung gian xác nhận → khoản góp Refunded
            if (result.Accepted && instruction is { InstructionType: "Refund", Contribution: { Status: "Confirmed" } contribution }
                && instruction.BatchAccount.Batch.Status == "Cancelled" && instruction.Amount == contribution.Amount)
            {
                contribution.Status = "Refunded";
                contribution.RefundedAt = now;
                contribution.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("contribution", contribution.ContributionId, "refund", new { status = "Confirmed" },
                    new { status = contribution.Status, refundedAt = now, InstructionId = instruction.PaymentRecordId }, now, ct);
            }

            // Lệnh chi quyết toán cuối cùng đã thành công → bảng quyết toán PaidOut, Lô Closed (BR-209)
            if (result.Accepted && instruction.InstructionType is "Payout" or "PlatformFee" or "Commission" or "SupplierPayout")
                await Settlement.SettlementClosing.CloseIfPaidAsync(db, audit, instruction.BatchAccount.BatchId, now, ct);

            if (result.Accepted && instruction.InstructionType is "Disbursement" or "Payout" or "Refund")
            {
                long? orderCustomerId = instruction.OrderId is { } oid
                    ? await db.SalesOrders.AsNoTracking().Where(o => o.OrderId == oid).Select(o => (long?)o.CustomerId).SingleOrDefaultAsync(ct)
                    : null;
                notify = (instruction.PaymentRecordId, instruction.InstructionType, instruction.Amount, reference,
                    instruction.BatchAccount.BatchId, instruction.BatchAccount.Batch.BatchCode, payout?.OwnerUserId, payout?.OwnerOperatorId,
                    instruction.Contribution?.InvestorId, orderCustomerId);
            }

            return await db.PaymentInstructions.AsNoTracking().Where(i => i.PaymentRecordId == instructionId)
                .Select(PaymentInstructionQueryService.Projection).SingleAsync(ct);
        }, ct);

        if (notify is { } n)
        {
            if (emailNotifier is not null)
                await emailNotifier.NotifyPayoutSucceededAsync(n.Id, n.Type, n.Amount, n.Ref, n.BatchCode,
                    n.OwnerUserId, n.OwnerOperatorId, n.InvestorId, n.OrderCustomerId, ct);
            if (workflowEmail is not null && n.Type == "Disbursement")
                await workflowEmail.NotifyDisbursementToInvestorsAsync(n.BatchId, n.BatchCode, n.Amount, n.Ref, ct);
        }
        return response;
    }

    /// <summary>Giao dịch tiền vào chưa khớp được khoản thu, hoặc đến trễ (đã lập lệnh hoàn), để admin đối soát tay.</summary>
    public async Task<IReadOnlyList<UnmatchedTransactionResponse>> ListUnmatchedAsync(CancellationToken ct)
        => await db.ProviderTransactions.AsNoTracking()
            .Where(t => t.Direction == "In" && t.MatchStatus != "Matched")
            .OrderByDescending(t => t.PaymentRecordId)
            .Take(200)
            .Select(t => new UnmatchedTransactionResponse(
                t.PaymentRecordId, t.ProviderTxnId, t.BatchAccount.Batch.BatchCode, (long)t.Amount, t.ReferenceCode, t.MatchStatus,
                t.OccurredAt, t.ReceivedAt,
                t.PaymentRequest != null ? t.PaymentRequest.ReferenceCode : null,
                t.PaymentRequest != null ? t.PaymentRequest.Status : null,
                t.PaymentRequest != null ? (long?)t.PaymentRequest.Amount : null))
            .ToListAsync(ct);

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}
