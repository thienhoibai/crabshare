using CrabShare.Api.Features.Batches;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Accounts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Payments;
using CrabShare.Api.Features.Settlement;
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
    PayoutRecipientService recipients, IPaymentEmailNotifier? emailNotifier = null, IWorkflowEmailNotifier? workflowEmail = null,
    PlatformParameters? parameters = null)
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
        NotifyInfo? notify = null;
        var response = await db.InTransactionAsync(async () =>
        {
            notify = null;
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

            var sendNow = Now();
            if (instruction.InstructionType == "Disbursement")
            {
                var batch = instruction.BatchAccount.Batch;
                if (await db.ProcurementOrders.AnyAsync(po => po.BatchId == batch.BatchId &&
                    (po.ProcurementCaseStatus == "Reconciliation" || po.ProcurementCaseStatus == "ManualReview" || po.ProcurementCaseStatus == "Closed"), ct))
                    throw new BusinessRuleException("payment.procurement_stopped", "Lô đang đối soát dừng mua nguồn.");
                if (instruction.ProcurementOrderId is not null)
                {
                    // Tiền cua của hàng QC đã nhận: Lô thanh lý, đang biểu quyết hay cua chết sau đó vẫn phải trả nhà cung cấp.
                    var supplier = await DirectSupplierPay.EvaluateAsync(db, batch, ct);
                    if (supplier.Instruction?.PaymentRecordId != instruction.PaymentRecordId || supplier.OnHold || supplier.AwaitingReview
                        || supplier.PlatformDue != (long)instruction.Amount)
                        throw new BusinessRuleException("payment.supplier_amount_changed",
                            "Số tiền phải trả nhà cung cấp đã đổi từ lúc duyệt. Mở Giải ngân, mục Trả nhà cung cấp để duyệt lại.");
                }
                else if (batch.LiquidationStartedAt is not null || batch.Status == "Liquidating")
                    throw new BusinessRuleException("payment.batch_liquidating",
                        "Lô đã chuyển thanh lý sớm; không gửi lệnh giải ngân thường chưa chuyển.");
                else if (await LiquidationHold.CheckAsync(db, batch, ct) is { } hold)
                    throw new BusinessRuleException("payment.liquidation_vote_pending", hold);

                DisbursementTranche? tranche = instruction.TrancheId is { } tid
                    ? await db.DisbursementTranches.AsNoTracking().SingleOrDefaultAsync(t => t.PaymentRecordId == tid, ct)
                    : null;
                if (tranche is not null && tranche.Status is ("Blocked" or "Stopped"))
                    throw new BusinessRuleException("payment.tranche_stopped",
                        $"Mốc giải ngân đang ở trạng thái {tranche.Status}; không thể gửi lệnh chi.");

                if (instruction.ProcurementOrderId is null && batch is { BatchMode: "P", HasHolding: true } && batch.IsCreditA1())
                {
                    var (mmBlocking, mmReason, _) = await HoldingService.CheckUnresolvedMassMortalityAsync(db, batch.BatchId, parameters, sendNow, ct);
                    if (mmBlocking)
                        throw new BusinessRuleException("payment.mass_mortality_unresolved", mmReason!);

                    if (tranche?.MilestoneKind == "MidCycle")
                    {
                        var receiptTranche = await db.DisbursementTranches.AsNoTracking()
                            .FirstOrDefaultAsync(t => t.BatchId == batch.BatchId && t.MilestoneKind == "Receipt", ct);
                        if (receiptTranche is not null)
                        {
                            var m1Amount = await DirectSupplierPay.OperatorAmountAsync(db, batch, receiptTranche, ct);
                            var m1Ok = await db.PaymentInstructions.AsNoTracking().AnyAsync(i =>
                                i.TrancheId == receiptTranche.PaymentRecordId
                                && i.InstructionType == "Disbursement"
                                && i.Status == "Succeeded"
                                && i.BatchAccountId == instruction.BatchAccountId
                                && i.Amount == m1Amount, ct);
                            if (!m1Ok)
                                throw new BusinessRuleException("payment.m1_not_succeeded",
                                    "Chưa thể gửi lệnh mốc 2 vì lệnh giải ngân mốc 1 chưa xác nhận chuyển tiền thành công.");

                            var stockEvIds = await db.BoxAssignments.AsNoTracking()
                                .Where(a => a.BatchId == batch.BatchId && a.Reason == "Stock" && a.LeaveReason != "Returned" && a.EvidenceId != null)
                                .Select(a => a.EvidenceId!.Value).Distinct().ToListAsync(ct);
                            var badM1Ev = await db.Evidences.AsNoTracking().AnyAsync(e =>
                                e.BatchId == batch.BatchId
                                && (e.ReviewStatus == "Rejected" || e.ReviewStatus == "Flagged")
                                && (e.ReleasedForTrancheId == receiptTranche.PaymentRecordId || stockEvIds.Contains(e.EvidenceRecordId)), ct);
                            if (badM1Ev)
                                throw new BusinessRuleException("payment.m1_evidence_rejected",
                                    "Bằng chứng ảnh thả của mốc 1 bị từ chối hoặc gắn cờ; cần Admin đối soát trước khi gửi lệnh mốc 2.");
                        }

                        if (batch.PaysSupplierDirectly() && (await DirectSupplierPay.EvaluateAsync(db, batch, ct)).PlatformDue > 0)
                            throw new BusinessRuleException("payment.supplier_unpaid", "Tiền cua chưa chuyển xong cho nhà cung cấp; trả nhà cung cấp trước khi gửi lệnh mốc 2.");
                        var payables = await SupplierPayableService.EvaluateBatchPayablesAsync(db, batch.BatchId, sendNow, ct);
                        if (payables.HasBlockingOverdue)
                            throw new BusinessRuleException("payment.payable_overdue",
                                payables.OverdueWithPendingProofCount > 0
                                    ? $"Còn {payables.OverdueRemainingVnd:N0} đ công nợ quá hạn, chờ Admin xác minh chứng từ trả vựa."
                                    : $"Còn {payables.OverdueRemainingVnd:N0} đ công nợ nhà cung cấp quá hạn chưa thanh toán đủ hoặc gia hạn hợp lệ.");
                    }
                }
            }

            var payout = await ResolvePayoutAsync(instruction, ct);
            if (payout is null && instruction.InstructionType is not ("Refund" or "TaxPayment" or "PlatformFee" or "Commission"))
                throw new BusinessRuleException("payment.no_payout_account", "Người nhận chưa có tài khoản nhận tiền đang dùng.");
            if (payout is not null)
            {
                if (payout.Status != "Active" || payout.NameMatchStatus != "Matched")
                    throw new BusinessRuleException("payment.payout_account_unavailable",
                        "Tài khoản nhận tiền cần đang hoạt động và đã đối chiếu tên.");
                var recipient = payout.OwnerUserId is { } userId
                    ? await recipients.ForUserAsync(userId, ct)
                    : payout.OwnerPartyId is { } partyId
                    ? await recipients.ForPartyAsync(partyId, ct)
                    : await recipients.ForOperatorAsync(payout.OwnerOperatorId!.Value, ct);
                if (!recipient.Verified)
                    throw new BusinessRuleException("payment.recipient_unverified",
                        "Hồ sơ người nhận tiền cần được xác minh trước khi gửi lệnh chi.");
                if (payout.OwnerPartyId is null && !LegalNames.Match(recipient.LegalName, payout.AccountHolderName))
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
                instruction.Amount, reference, now), ct);
            instruction.SentAt = now;
            instruction.UpdatedAt = now;
            // Trung gian nhận lệnh nhưng chưa chi (ngân hàng giả lập bên ngoài): lệnh dừng ở Sent, kết quả về sau qua webhook
            // /api/webhooks/payout-result (ConfirmFromBankAsync). Bản sandbox trong API xác nhận ngay nên đi thẳng Succeeded.
            var paid = result is { Accepted: true, Pending: false };
            if (paid)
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
                instruction.Status = result.Accepted ? "Sent" : "Failed";
            await db.SaveChangesAsync(ct);
            if (result is { Accepted: true, Pending: true })
                await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "send", before, new
                {
                    instruction.Status, type = instruction.InstructionType, amount = (long)instruction.Amount, reference,
                    providerOrderId = result.ProviderTransactionId, awaitingProviderResult = true, toOriginalSender = payout is null,
                }, now, ct);
            else
                await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "send", before, new
                {
                    instruction.Status, type = instruction.InstructionType, amount = (long)instruction.Amount, reference,
                    providerTransactionId = result.Accepted ? result.ProviderTransactionId : null, error = result.Error,
                    toOriginalSender = payout is null,
                }, now, ct);

            if (paid)
            {
                await AfterPaidAsync(instruction, reference, now, ct);
                notify = await NotifyInfoAsync(instruction, payout, reference, ct);
            }

            return await db.PaymentInstructions.AsNoTracking().Where(i => i.PaymentRecordId == instructionId)
                .Select(PaymentInstructionQueryService.Projection).SingleAsync(ct);
        }, ct);

        await NotifyAsync(notify, ct);
        return response.Note is { } note ? response with { Note = (await LotNames.ForAsync(db, [note], ct))(note) } : response;
    }

    /// <summary>
    /// Trung gian thanh toán báo kết quả một lệnh chi đã gửi (webhook <c>/api/webhooks/payout-result</c>, dùng với ngân hàng giả lập
    /// bên ngoài). Chạy trong một transaction có khoá chuỗi audit. Chống trùng theo <c>provider_txn_id</c>: báo lặp lại không ghi gì.
    /// - Succeeded: lệnh sang Succeeded, ghi đúng một giao dịch chiều Out, rồi làm các việc theo sau như khi sandbox xác nhận ngay
    ///   (khoản góp Refunded, đóng quyết toán và Lô, email). Ngân hàng là nơi tiền thật sự đi, nên lệnh đang Failed hoặc Created
    ///   (lần gửi bị đứt giữa chừng) mà ngân hàng báo đã chi thì vẫn ghi nhận.
    /// - Failed: chỉ áp cho lệnh đang Sent và đúng lần gửi hiện tại (<c>attempt</c> = sent_at); lệnh sang Failed, gửi lại được (BR-208).
    /// </summary>
    public async Task<PayoutWebhookResult> ConfirmFromBankAsync(PayoutResultNotification n, CancellationToken ct)
    {
        NotifyInfo? notify = null;
        var outcome = await db.InTransactionAsync(async () =>
        {
            notify = null;
            await audit.LockAsync(ct);
            var existing = await db.ProviderTransactions.AsNoTracking().Include(t => t.Instruction)
                .SingleOrDefaultAsync(t => t.ProviderTxnId == n.ProviderTxnId, ct);
            if (existing is not null)
                return new PayoutWebhookResult(PayoutWebhookResult.Duplicate, existing.InstructionId, existing.Instruction?.Status, existing.PaymentRecordId);

            var instructionId = InstructionIdOf(n.Reference)
                                ?? throw new BusinessRuleException("payout.unknown_reference", $"Mã tham chiếu {n.Reference} không phải của lệnh chi nào.");
            var instruction = await db.PaymentInstructions
                .Include(i => i.BatchAccount).ThenInclude(a => a.Batch)
                .Include(i => i.PayoutAccount)
                .Include(i => i.Contribution)
                .SingleOrDefaultAsync(i => i.PaymentRecordId == instructionId, ct)
                ?? throw new BusinessRuleException("payout.unknown_reference", $"Mã tham chiếu {n.Reference} không phải của lệnh chi nào.");
            if (instruction.BatchAccount.ProviderAccountNo != n.AccountNo || instruction.Amount != n.Amount)
                throw new BusinessRuleException("payout.mismatch",
                    $"Kết quả báo về ({n.AccountNo}, {n.Amount:N0} đ) không khớp lệnh chi {n.Reference}.");

            var now = Now();
            var before = new { instruction.Status };
            if (n.Status == PayoutResultNotification.Failed)
            {
                // Kết quả từ chối của một lần gửi cũ (đã gửi lại rồi) hoặc lệnh không còn chờ: bỏ qua, không đổi gì
                if (instruction.Status != "Sent" || (n.Attempt is { } attempt && attempt != instruction.SentAt?.ToUnixTimeMilliseconds()))
                    return new PayoutWebhookResult(PayoutWebhookResult.Ignored, instruction.PaymentRecordId, instruction.Status, null);
                instruction.Status = "Failed";
                instruction.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "provider_reject", before, new
                {
                    instruction.Status, type = instruction.InstructionType, amount = (long)instruction.Amount, reference = n.Reference,
                    providerOrderId = n.ProviderTxnId, error = n.Error, n.OccurredAt,
                }, now, ct);
                return new PayoutWebhookResult(PayoutWebhookResult.Rejected, instruction.PaymentRecordId, instruction.Status, null);
            }

            if (instruction.Status is not ("Sent" or "Failed" or "Created"))
                return new PayoutWebhookResult(PayoutWebhookResult.Ignored, instruction.PaymentRecordId, instruction.Status, null);
            instruction.Status = "Succeeded";
            instruction.SentAt ??= now;
            instruction.CompletedAt = now;
            instruction.UpdatedAt = now;
            var transaction = new ProviderTransaction
            {
                ProviderTxnId = n.ProviderTxnId, BatchAccountId = instruction.BatchAccountId, Direction = "Out",
                Amount = instruction.Amount, ReferenceCode = n.Reference, InstructionId = instruction.PaymentRecordId,
                MatchStatus = "Matched", OccurredAt = n.OccurredAt, ReceivedAt = now,
            };
            db.ProviderTransactions.Add(transaction);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "provider_confirm", before, new
            {
                instruction.Status, type = instruction.InstructionType, amount = (long)instruction.Amount, reference = n.Reference,
                providerTransactionId = n.ProviderTxnId, n.OccurredAt,
            }, now, ct);
            await AfterPaidAsync(instruction, n.Reference, now, ct);
            notify = await NotifyInfoAsync(instruction, await ResolvePayoutAsync(instruction, ct), n.Reference, ct);
            return new PayoutWebhookResult(PayoutWebhookResult.Confirmed, instruction.PaymentRecordId, instruction.Status, transaction.PaymentRecordId);
        }, ct);

        await NotifyAsync(notify, ct);
        return outcome;
    }

    /// <summary>Mã tham chiếu lệnh chi là CHI + số lệnh 8 chữ số (xem SendAsync).</summary>
    internal static long? InstructionIdOf(string? reference)
        => reference is { Length: > 3 and <= 22 } && reference.StartsWith("CHI", StringComparison.Ordinal)
           && reference.AsSpan(3).IndexOfAnyExceptInRange('0', '9') < 0 && long.TryParse(reference.AsSpan(3), out var id) ? id : null;

    /// <summary>Tài khoản nhận tiền của lệnh: tài khoản gắn trên lệnh, nếu không thì tài khoản đang dùng của người nhận lúc gửi.</summary>
    private async Task<PayoutAccount?> ResolvePayoutAsync(PaymentInstruction instruction, CancellationToken ct)
    {
        var payout = instruction.PayoutAccount;
        if (payout is null && instruction.InstructionType == "Refund" && instruction.Contribution is { } refunded)
            payout = await ActivePayoutOfUserAsync(refunded.InvestorId, ct);
        // Chi trả quyết toán (TH-14): nhà đầu tư thêm tài khoản nhận tiền sau lúc duyệt thì lấy tài khoản đang dùng lúc gửi
        if (payout is null && instruction is { InstructionType: "Payout", SettlementLineId: { } lineId })
            payout = await ActivePayoutOfUserAsync(
                await db.SettlementLines.Where(l => l.SettlementRecordId == lineId).Select(l => l.InvestorId).SingleAsync(ct), ct);
        return payout;
    }

    /// <summary>Việc theo sau khi trung gian xác nhận đã chi: khép công nợ nhà cung cấp, khoản góp của lô huỷ sang Refunded, đóng quyết toán và Lô.</summary>
    private async Task AfterPaidAsync(PaymentInstruction instruction, string reference, DateTimeOffset now, CancellationToken ct)
    {
        if (instruction.ProcurementOrderId is not null)
        {
            await DirectSupplierPay.RecordPaidAsync(db, audit, instruction, reference, now, ct);
            return;
        }
        if (instruction.InstructionType == "Refund" && instruction.BatchAccount.Batch.Status == "Cancelled" &&
            await db.ProcurementOrders.AnyAsync(po => po.BatchId == instruction.BatchAccount.BatchId && po.ProcurementCaseStatus == "Closed", ct))
        {
            var paid = await db.PaymentRequests.Where(r => r.BatchAccountId == instruction.BatchAccountId &&
                r.ContributionId == instruction.ContributionId && r.OrderId == instruction.OrderId && r.Status == "Paid" &&
                (r.Purpose == "Contribution" || r.Purpose == "PreOrderDeposit" || r.Purpose == "OfftakeDeposit")).SumAsync(r => r.Amount, ct);
            // AfterPaid can run before the current instruction is flushed.
            var refunded = instruction.Amount + await db.PaymentInstructions.Where(i => i.BatchAccountId == instruction.BatchAccountId &&
                i.ContributionId == instruction.ContributionId && i.OrderId == instruction.OrderId && i.InstructionType == "Refund" &&
                i.Status == "Succeeded" && i.PaymentRecordId != instruction.PaymentRecordId).SumAsync(i => i.Amount, ct);
            if (paid > 0 && refunded == paid)
            {
                if (instruction.ContributionId is { } cid)
                {
                    var c = await db.Contributions.SingleAsync(x => x.ContributionId == cid, ct);
                    c.Status = "Refunded";
                    c.RefundedAt = c.UpdatedAt = now;
                }
                if (instruction.OrderId is { } oid)
                {
                    var o = await db.SalesOrders.SingleAsync(x => x.OrderId == oid, ct);
                    o.Status = "Refunded";
                    o.RefundedAt = o.UpdatedAt = now;
                }
                await db.SaveChangesAsync(ct);
            }
            return;
        }
        // Hoàn 100% vốn của lô huỷ (TH-07) đã được trung gian xác nhận → khoản góp Refunded
        if (instruction is { InstructionType: "Refund", Contribution: { Status: "Confirmed" } contribution }
            && instruction.BatchAccount.Batch.Status == "Cancelled" && instruction.Amount == contribution.Amount)
        {
            contribution.Status = "Refunded";
            contribution.RefundedAt = now;
            contribution.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("contribution", contribution.ContributionId, "refund", new { status = "Confirmed" },
                new { status = contribution.Status, refundedAt = now, InstructionId = instruction.PaymentRecordId }, now, ct);
        }

        // BR-073: hoàn khoản đã trả tiền nhưng hết hạn vì hợp đồng chưa đủ chữ ký → khoản góp Refunded
        if (instruction is { InstructionType: "Refund", Contribution: { Status: "Expired" } expired } && instruction.Amount == expired.Amount)
        {
            expired.Status = "Refunded";
            expired.RefundedAt = now;
            expired.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("contribution", expired.ContributionId, "refund", new { status = "Expired" },
                new { status = expired.Status, refundedAt = now, InstructionId = instruction.PaymentRecordId }, now, ct);
        }

        // Lệnh chi quyết toán cuối cùng đã thành công → bảng quyết toán PaidOut, Lô Closed (BR-209)
        if (instruction.InstructionType is "Payout" or "PlatformFee" or "Commission" or "SupplierPayout")
            await Settlement.SettlementClosing.CloseIfPaidAsync(db, audit, instruction.BatchAccount.BatchId, now, ct);
    }

    private sealed record NotifyInfo(long Id, string Type, decimal Amount, string Ref, long BatchId, string BatchCode,
        long? OwnerUserId, long? OwnerOperatorId, long? InvestorId, long? OrderCustomerId);

    private async Task<NotifyInfo?> NotifyInfoAsync(PaymentInstruction instruction, PayoutAccount? payout, string reference, CancellationToken ct)
    {
        if (instruction.InstructionType is not ("Disbursement" or "Payout" or "Refund")) return null;
        long? orderCustomerId = instruction.OrderId is { } oid
            ? await db.SalesOrders.AsNoTracking().Where(o => o.OrderId == oid).Select(o => (long?)o.CustomerId).SingleOrDefaultAsync(ct)
            : null;
        return new NotifyInfo(instruction.PaymentRecordId, instruction.InstructionType, instruction.Amount, reference,
            instruction.BatchAccount.BatchId, instruction.BatchAccount.Batch.BatchCode, payout?.OwnerUserId, payout?.OwnerOperatorId,
            instruction.Contribution?.InvestorId, orderCustomerId);
    }

    private async Task NotifyAsync(NotifyInfo? notify, CancellationToken ct)
    {
        if (notify is not { } n) return;
        if (emailNotifier is not null)
            await emailNotifier.NotifyPayoutSucceededAsync(n.Id, n.Type, n.Amount, n.Ref, n.BatchCode,
                n.OwnerUserId, n.OwnerOperatorId, n.InvestorId, n.OrderCustomerId, ct);
        if (workflowEmail is not null && n.Type == "Disbursement")
            await workflowEmail.NotifyDisbursementToInvestorsAsync(n.BatchId, n.BatchCode, n.Amount, n.Ref, ct);
    }

    /// <summary>Giao dịch tiền vào chưa khớp được khoản thu, hoặc đến trễ (đã lập lệnh hoàn), để admin đối soát tay.</summary>
    public async Task<PagedResult<UnmatchedTransactionResponse>> ListUnmatchedAsync(UnmatchedTransactionQuery filter, PageQuery paging, CancellationToken ct)
    {
        var rows = db.ProviderTransactions.AsNoTracking().Where(t => t.Direction == "In" && t.MatchStatus != "Matched");
        if (filter.MatchStatus is not null) rows = rows.Where(t => t.MatchStatus == filter.MatchStatus);
        rows = rows.InDays(filter, t => t.OccurredAt);
        foreach (var (word, code) in filter.Words())
        {
            var id = PagingExtensions.AsId(code);
            var amount = PagingExtensions.AsAmount(word);
            var lots = db.Batches.Matching(word);
            rows = rows.Where(t => t.PaymentRecordId == id || t.Amount == amount || t.ProviderTxnId.Contains(code) || lots.Any(b => b.BatchId == t.BatchAccount.BatchId)
                || EF.Functions.Collate(t.ReferenceCode!, PagingExtensions.NoAccent).Contains(word) || t.PaymentRequest!.ReferenceCode.Contains(code));
        }
        return await rows.OrderByDescending(t => t.PaymentRecordId)
            .Select(t => new UnmatchedTransactionResponse(
                t.PaymentRecordId, t.ProviderTxnId, t.BatchAccount.Batch.BatchCode, (long)t.Amount, t.ReferenceCode, t.MatchStatus,
                t.OccurredAt, t.ReceivedAt,
                t.PaymentRequest != null ? t.PaymentRequest.ReferenceCode : null,
                t.PaymentRequest != null ? t.PaymentRequest.Status : null,
                t.PaymentRequest != null ? (long?)t.PaymentRequest.Amount : null))
            .ToPagedAsync(paging, ct);
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}
