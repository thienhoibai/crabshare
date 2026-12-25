using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

/// <summary>
/// UC39 duyệt quyết toán + phát lệnh chi trả + đóng lô (TH-14, TL-14 Bước 5–6, §6.6).
/// Khi duyệt, kiểm lại sáu điều kiện BR-183 và đối chiếu số dư với tổng cần chi của lô P/A.
/// Lập lệnh chi theo phương thức của lô. Sau khi mọi lệnh thành công, đóng bảng quyết toán và lô.
/// </summary>
public sealed class SettlementPayoutService(
    AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock, SettlementService settlements,
    SettlementReadinessService readiness, PayoutSendService payouts)
{
    public Task<SettlementResponse> ApproveAsync(long settlementId, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var s = await db.Settlements
            .Include(x => x.Batch).ThenInclude(b => b.BatchAccount)
            .Include(x => x.Batch).ThenInclude(b => b.Operator)
            .Include(x => x.SettlementLines)
            .Include(x => x.SettlementFeedbacks)
            .SingleOrDefaultAsync(x => x.SettlementRecordId == settlementId, ct)
            ?? throw new NotFoundException("settlement.not_found", "Không tìm thấy bảng quyết toán.");
        var now = Now();
        if (SettlementService.LockedStatuses.Contains(s.Status))
            throw new ConflictException("settlement.already_approved", "Bảng quyết toán đã được duyệt.");
        var isP = s.SettlementMode == "P";
        if (isP)
        {
            // BR-202: lô P công bố cho nhà đầu tư phản hồi trong hạn; hết hạn và không còn phản hồi chưa xử lý thì Admin duyệt.
            if (s.Status == "Draft")
                throw new BusinessRuleException("settlement.not_proposed", "Cần công bố bảng và chờ hết hạn góp ý trước khi duyệt.");
            if (s.SettlementFeedbacks.Any(f => f.Status == "Open"))
                throw new BusinessRuleException("settlement.open_feedback", "Còn góp ý của nhà đầu tư chưa trả lời.");
            if (s.FeedbackDeadline is not { } deadline)
                throw new BusinessRuleException("settlement.not_proposed", "Bảng chưa công bố nên chưa có hạn góp ý.");
            if (now < deadline)
                throw new BusinessRuleException("settlement.window_open", $"Chưa hết hạn góp ý ({deadline.ToOffsetVietnam():dd/MM/yyyy HH:mm}).");
        }
        if (s.Batch.BatchAccount is not { Status: "Open" } account)
            throw new BusinessRuleException("payment.batch_account_unavailable", "Tài khoản chuyên dùng của lô không ở trạng thái mở.");
        // Lô T, A duyệt thẳng từ bảng nháp nên chốt doanh thu và mã trả nợ ở đây; lô P đã chốt lúc công bố.
        if (!isP)
        {
            await SettlementService.RequireCurrentRevenueAsync(db, s, ct);
            await SettlementService.CancelDebtCodesAsync(db, s.BatchId, now, ct);
        }

        if (isP) await DirectSupplierPay.RequirePaidAsync(db, s.Batch, ct);
        await settlements.RequireCurrentMidCycleAsync(s.Batch, s, ct);

        // 4B / GN18–GN19: chặn duyệt quyết toán khi còn lệnh giải ngân đang chờ/lỗi/tranh chấp hoặc còn tiền tiết kiệm mua cua chưa đối soát đủ.
        if (s.SettlementMode == "P" && s.Batch.IsSingleSupplierV2())
        {
            var unresolvedDisbursements = await db.PaymentInstructions.AsNoTracking()
                .CountAsync(i => i.BatchAccountId == account.BatchRecordId
                    && i.InstructionType == "Disbursement"
                    && (i.Status == "Created" || i.Status == "Sent" || i.Status == "Failed" || i.Status == "Disputed"), ct);
            if (unresolvedDisbursements > 0)
                throw new BusinessRuleException("settlement.pending_disbursements",
                    $"Còn {unresolvedDisbursements} lệnh giải ngân ở trạng thái chờ gửi, đang chuyển, thất bại hoặc tranh chấp; hãy xử lý dứt điểm trước khi duyệt quyết toán.");

            if (s.ReconciliationStatus == "PendingData")
                throw new BusinessRuleException("settlement.seed_reconciliation_pending",
                    "Dữ liệu mua cua, chứng từ hoặc giảm nợ chưa hoàn tất để chốt khoản tiết kiệm mua cua (4B).");
            if (s.ReconciliationStatus == "AwaitingRecovery" || s.SeedRecoveryOutstandingVnd > 0)
                throw new BusinessRuleException("settlement.seed_recovery_required",
                    $"Chờ đối soát tiền mua cua: còn thiếu {(long)s.SeedRecoveryOutstandingVnd:N0} đ cần hoàn trả hoặc cấn trừ hợp lệ về lô trước khi phát lệnh cuối.");
        }

        var conditions = await readiness.ConditionsAsync(s.Batch, ct);
        var pending = conditions.Where(c => !c.Met).ToList();
        if (pending.Count > 0)
        {
            var reasons = pending.Select(c => c.Code == "money_matched"
                ? $"Còn {c.Pending} giao dịch của lô chưa khớp."
                : $"Điều kiện {c.No} chưa đạt ({c.Pending} mục chờ): {c.Description}.");
            throw new BusinessRuleException("settlement.not_ready", $"Chưa thể duyệt quyết toán. {string.Join(" ", reasons)}");
        }

        // Nợ tiền cua của nhà đầu tư trừ vào tiền chia: ghi vào biên bản trước để phụ phí giao xa đã bù được tính là đã thu.
        if (isP) await SettlementService.ApplyDebtOffsetsAsync(db, audit, s, now, ct);
        var collectedDeliveryFees = await CollectedDeliveryFeesAsync(s.BatchId, ct);

        // BR-196 / 4B: lỗ vượt tổng vốn do người nuôi chịu, trừ vào phần Chi phí chuẩn chưa giải ngân.
        // Nếu có cấn trừ tiết kiệm mua cua hợp lệ (chỉ khi điều khoản cho phép), trừ khỏi số tiền trả người nuôi.
        var grossOperatorAmount = isP ? s.OperatorRemuneration + Math.Max(0, s.UndisbursedCost - s.UncoveredLoss) + collectedDeliveryFees : 0;
        var operatorAmount = isP ? Math.Max(0, grossOperatorAmount - s.SeedRecoveryOffsetVnd) : 0;
        var supplierAmount = s.SettlementMode == "A" ? s.SupplierPayout + collectedDeliveryFees : 0;
        var required = isP ? s.SettlementLines.Sum(l => l.NetPayout) + operatorAmount + s.PlatformFee
            : s.SettlementMode == "A" ? s.CommissionAmount + supplierAmount : 0;
        // BR-199, BR-205: chỉ duyệt khi số dư tài khoản của Lô theo đối soát (sau mọi lệnh chi khác) khớp tổng cần chi.
        var balance = await LedgerBalanceAsync(account.BatchRecordId, ct);
        if (s.SettlementMode != "T" && balance != required)
            throw new BusinessRuleException("settlement.balance_mismatch",
                $"Số dư tài khoản của Lô theo đối soát là {balance:N0} đ, khác tổng cần chi {required:N0} đ (BR-199, BR-205).");

        s.Status = "Approved";
        s.ApprovedBy = me.UserId;
        s.ApprovedAt = now;
        s.UpdatedAt = now;

        var instructions = new List<PaymentInstruction>();
        PaymentInstruction Add(string type, decimal amount, long? payoutAccountId, long? lineId, string note)
        {
            var i = new PaymentInstruction
            {
                BatchAccountId = account.BatchRecordId, InstructionType = type, Amount = amount, PayoutAccountId = payoutAccountId,
                SettlementLineId = lineId, BeneficiaryNote = note.Length > 200 ? note[..200] : note, Status = "Created", CreatedAt = now, UpdatedAt = now,
            };
            db.PaymentInstructions.Add(i);
            instructions.Add(i);
            return i;
        }

        async Task<long> OperatorAccountAsync() => await db.PayoutAccounts.AsNoTracking()
                .Where(p => p.OwnerOperatorId == s.Batch.OperatorId && p.Status == "Active")
                .OrderByDescending(p => p.UserRecordId).Select(p => (long?)p.UserRecordId).FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("payment.no_payout_account", "Đơn vị thực hiện chưa có tài khoản nhận tiền đang dùng.");
        // BR-207: phí nền tảng cho nền tảng; phần Chi phí chuẩn chưa giải ngân (mốc cuối) và thù lao cho người nuôi; từng nhà đầu tư.
        if (s.PlatformFee > 0 && isP)
            Add("PlatformFee", s.PlatformFee, null, null, $"Phí nền tảng {s.PlatformFeeRatePct}% doanh thu thực thu lô {s.Batch.BatchCode}");
        if (operatorAmount > 0)
        {
            var feePart = collectedDeliveryFees > 0 ? $" + phụ phí giao xa {collectedDeliveryFees:N0} đ" : "";
            Add("Payout", operatorAmount, await OperatorAccountAsync(), null,
                $"Chi phí chuẩn chưa giải ngân {Math.Max(0, s.UndisbursedCost - s.UncoveredLoss):N0} đ + thù lao {s.OperatorRemuneration:N0} đ{feePart} lô {s.Batch.BatchCode}");
        }
        // Lô A (BR-201): hoa hồng cho nền tảng, phần còn lại (kèm phụ phí giao xa nếu có) cho nhà cung cấp.
        if (s.SettlementMode == "A")
        {
            if (s.CommissionAmount > 0) Add("Commission", s.CommissionAmount, null, null, $"Hoa hồng {s.CommissionPct}% lô {s.Batch.BatchCode}");
            if (supplierAmount > 0) Add("SupplierPayout", supplierAmount, await OperatorAccountAsync(), null,
                collectedDeliveryFees > 0 ? $"Tiền hàng và phụ phí giao xa {collectedDeliveryFees:N0} đ trả nhà cung cấp lô {s.Batch.BatchCode}"
                    : $"Tiền hàng trả nhà cung cấp lô {s.Batch.BatchCode}");
        }
        // Từng nhà đầu tư; tài khoản nhận tiền chọn lúc gửi nếu bây giờ chưa có
        var investorIds = s.SettlementLines.Select(l => l.InvestorId).ToList();
        var investorAccounts = await db.PayoutAccounts.AsNoTracking()
            .Where(p => p.OwnerUserId != null && investorIds.Contains(p.OwnerUserId.Value) && p.Status == "Active")
            .Select(p => new { p.OwnerUserId, PayoutAccountId = p.UserRecordId }).ToListAsync(ct);
        foreach (var line in s.SettlementLines.Where(l => l.NetPayout > 0).OrderBy(l => l.InvestorId))
            Add("Payout", line.NetPayout, investorAccounts.Where(a => a.OwnerUserId == line.InvestorId).Select(a => (long?)a.PayoutAccountId).Max(),
                line.SettlementRecordId, $"Chi trả quyết toán lô {s.Batch.BatchCode}");

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("settlement", s.SettlementRecordId, "approve", new { status = "Proposed" }, new
        {
            s.Status, approvedBy = me.UserId, approvedAt = now, s.RevisionNo, revenuePool = (long)s.RevenuePool, taxTotal = (long)s.TaxTotal,
            instructions = instructions.Select(i => new { InstructionId = i.PaymentRecordId, i.InstructionType, amount = (long)i.Amount, i.SettlementLineId }),
        }, now, ct);
        foreach (var i in instructions)
            await audit.WriteAsync("payment_instruction", i.PaymentRecordId, "create", null,
                new { type = i.InstructionType, amount = (long)i.Amount, i.SettlementLineId, i.PayoutAccountId, settlementId = s.SettlementRecordId }, now, ct);

        // Không còn khoản chi nào (lô T quyết toán nội bộ, hoặc không có gì để chi): đóng ngay (BR-209).
        if (instructions.Count == 0)
            await SettlementClosing.CloseIfPaidAsync(db, audit, s.BatchId, now, ct);
        return await settlements.DescribeAsync(s.SettlementRecordId, SettlementService.Viewer.Admin, ct);
    }, ct, System.Data.IsolationLevel.Serializable);

    /// <summary>Phụ phí giao xa đã thu của Lô: phí trên hoá đơn còn hiệu lực, trừ phần nằm trong khoản nợ chưa thu của đơn đã mất cọc.</summary>
    internal async Task<long> CollectedDeliveryFeesAsync(long batchId, CancellationToken ct)
    {
        var invoiced = await db.Invoices.AsNoTracking().Where(i => i.BatchId == batchId && i.Status == "Active" && i.DeliveryFee != null)
            .SumAsync(i => (decimal?)i.DeliveryFee, ct) ?? 0;
        var uncollected = await db.DeliveryAcceptances.AsNoTracking()
            .Where(a => a.UncollectedDeliveryFee != null && db.SalesOrders.Any(o => o.OrderId == a.OrderId && o.BatchId == batchId))
            .SumAsync(a => (decimal?)a.UncollectedDeliveryFee, ct) ?? 0;
        return (long)(invoiced - uncollected);
    }

    /// <summary>Số dư theo đối soát: tiền vào trừ tiền ra đã thực hiện, trừ các lệnh chi khác đã lập mà chưa thực hiện (hoàn tiền, giải ngân).</summary>
    internal async Task<long> LedgerBalanceAsync(long batchAccountId, CancellationToken ct)
    {
        var moves = await db.ProviderTransactions.AsNoTracking().Where(t => t.BatchAccountId == batchAccountId)
            .GroupBy(t => t.Direction).Select(g => new { g.Key, Amount = g.Sum(t => t.Amount) }).ToListAsync(ct);
        var pending = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.BatchAccountId == batchAccountId && (i.Status == "Created" || i.Status == "Sent"))
            .SumAsync(i => (decimal?)i.Amount, ct) ?? 0;
        return (long)(moves.Where(m => m.Key == "In").Sum(m => m.Amount) - moves.Where(m => m.Key == "Out").Sum(m => m.Amount) - pending);
    }

    /// <summary>Đối soát tiền hoàn thật (ProviderTransaction Direction='In') hoặc cấn trừ hợp lệ cho khoản tiết kiệm mua cua (4B).</summary>
    public Task<SettlementResponse> ReconcileSeedRecoveryAsync(long settlementId, ReconcileSeedRecoveryRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var s = await db.Settlements.Include(x => x.Batch).ThenInclude(b => b.BatchAccount)
                .SingleOrDefaultAsync(x => x.SettlementRecordId == settlementId, ct)
                ?? throw new NotFoundException("settlement.not_found", "Không tìm thấy bảng quyết toán.");
            if (SettlementService.LockedStatuses.Contains(s.Status))
                throw new ConflictException("settlement.locked", "Bảng quyết toán đã duyệt.");
            if (s.Batch.BatchAccount is not { } account)
                throw new BusinessRuleException("payment.batch_account_unavailable", "Lô chưa có tài khoản chuyên dùng.");
            if (s.SeedRecoveryRequiredVnd <= 0)
                throw new BusinessRuleException("settlement.no_recovery_required", "Bảng quyết toán này không có khoản tiết kiệm mua cua cần hoàn trả.");

            var now = Now();
            if (req.ProviderTransactionId is { } txnId)
            {
                var txn = await db.ProviderTransactions
                    .SingleOrDefaultAsync(t => t.PaymentRecordId == txnId && t.BatchAccountId == account.BatchRecordId, ct)
                    ?? throw new NotFoundException("payment.transaction_not_found", "Không tìm thấy giao dịch tiền vào của lô.");
                if (txn.Direction != "In")
                    throw new BusinessRuleException("settlement.invalid_recovery_txn", "Chỉ gắn giao dịch tiền vào (Direction = In) để đối soát hoàn trả.");
                if (txn.ReconciliationSettlementId is not null && txn.ReconciliationSettlementId != s.SettlementRecordId)
                    throw new ConflictException("settlement.txn_already_used", "Giao dịch tiền vào này đã được dùng cho bảng quyết toán khác.");
                txn.ReconciliationPurpose = "SeedSavingsRecovery";
                txn.ReconciliationSettlementId = s.SettlementRecordId;
                txn.MatchStatus = "Matched";
            }

            if (req.AuthorizedOffsetVnd is { } offset)
            {
                var collectedDeliveryFees = await CollectedDeliveryFeesAsync(s.BatchId, ct);
                var maxOperatorOffset = (long)(s.OperatorRemuneration + Math.Max(0, s.UndisbursedCost - s.UncoveredLoss) + collectedDeliveryFees);
                var maxAllowedOffset = Math.Min((long)s.SeedRecoveryRequiredVnd, maxOperatorOffset);
                if (offset < 0 || offset > maxAllowedOffset)
                    throw new BusinessRuleException("settlement.invalid_offset",
                        $"Số tiền cấn trừ phải từ 0 đến {maxAllowedOffset:N0} đ (không vượt số cần hoàn trả hoặc khoản được phép trả hộ nuôi).");
                if (offset > 0 && string.IsNullOrWhiteSpace(req.Note))
                    throw new BusinessRuleException("settlement.offset_note_required", "Cần ghi căn cứ điều khoản cho phép cấn trừ.");
                s.SeedRecoveryOffsetVnd = offset;
            }

            await db.SaveChangesAsync(ct);
            var paid = (long)(await db.ProviderTransactions.AsNoTracking()
                .Where(t => t.ReconciliationPurpose == "SeedSavingsRecovery" && t.ReconciliationSettlementId == s.SettlementRecordId && t.Direction == "In")
                .SumAsync(t => (decimal?)t.Amount, ct) ?? 0);
            s.SeedRecoveryPaidVnd = paid;
            s.SeedRecoveryOutstandingVnd = Math.Max(0L, (long)s.SeedRecoveryRequiredVnd - (long)s.SeedRecoveryOffsetVnd - paid);
            s.ReconciliationStatus = s.SeedRecoveryOutstandingVnd > 0 ? "AwaitingRecovery" : "Reconciled";
            s.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("settlement", s.SettlementRecordId, "reconcile_seed_recov", null,
                new { req.ProviderTransactionId, offset = (long)s.SeedRecoveryOffsetVnd, paid, outstanding = (long)s.SeedRecoveryOutstandingVnd, s.ReconciliationStatus, req.Note }, now, ct);
            return await settlements.DescribeAsync(s.SettlementRecordId, SettlementService.Viewer.Admin, ct);
        }, ct, System.Data.IsolationLevel.Serializable);

    /// <summary>Gửi mọi lệnh chi quyết toán còn Created/Failed của lô (thuế, người nuôi, nhà đầu tư), từng lệnh một transaction.</summary>
    public async Task<SettlementResponse> SendPayoutsAsync(long settlementId, CancellationToken ct)
    {
        var s = await db.Settlements.AsNoTracking().Where(x => x.SettlementRecordId == settlementId)
            .Select(x => new { x.Status, BatchAccountId = x.Batch.BatchAccount!.BatchRecordId })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("settlement.not_found", "Không tìm thấy bảng quyết toán.");
        if (s.Status != "Approved")
            throw new BusinessRuleException("settlement.not_approved", "Chỉ gửi lệnh chi của bảng đã duyệt và chưa chi xong.");
        var pending = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.BatchAccountId == s.BatchAccountId && (i.InstructionType == "Payout" || i.InstructionType == "PlatformFee"
                        || i.InstructionType == "Commission" || i.InstructionType == "SupplierPayout")
                        && (i.Status == "Created" || i.Status == "Failed"))
            .OrderBy(i => i.PaymentRecordId).Select(i => i.PaymentRecordId).ToListAsync(ct);
        foreach (var id in pending)
            await payouts.SendAsync(id, ct);
        return await settlements.DescribeAsync(settlementId, SettlementService.Viewer.Admin, ct);
    }

    /// <summary>
    /// Chỉ Development: dời mốc công bố về quá khứ để hết hạn góp ý ngay (giữ đúng CHECK cửa sổ ≥ 7 ngày), phục vụ demo đầu-cuối.
    /// </summary>
    public Task<SettlementResponse> EndFeedbackWindowForDemoAsync(long settlementId, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var s = await db.Settlements.SingleOrDefaultAsync(x => x.SettlementRecordId == settlementId, ct)
                ?? throw new NotFoundException("settlement.not_found", "Không tìm thấy bảng quyết toán.");
        if (s.Status is not ("Proposed" or "Disputed") || s.ProposedAt is not { } proposedAt || s.FeedbackDeadline is not { } deadline)
            throw new BusinessRuleException("settlement.not_proposed", "Bảng chưa công bố.");
        var now = Now();
        var window = deadline - proposedAt;
        s.FeedbackDeadline = now.AddMinutes(-1);
        s.ProposedAt = s.FeedbackDeadline - window;
        s.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("settlement", s.SettlementRecordId, "dev_end_feedback_window", new { proposedAt, feedbackDeadline = deadline },
            new { s.ProposedAt, s.FeedbackDeadline, reason = "Development: kết thúc hạn góp ý để demo" }, now, ct);
        return await settlements.DescribeAsync(s.SettlementRecordId, SettlementService.Viewer.Admin, ct);
    }, ct);

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}

/// <summary>
/// BR-209: đóng lô đã duyệt khi mọi lệnh chi quyết toán đã thành công. Chạy trong transaction đã khoá chuỗi audit.
/// </summary>
public static class SettlementClosing
{
    public static async Task<bool> CloseIfPaidAsync(AppDbContext db, IAuditLog audit, long batchId, DateTimeOffset now, CancellationToken ct)
    {
        var settlement = await db.Settlements.Include(s => s.Batch).ThenInclude(b => b.BatchAccount).Include(s => s.SettlementLines)
            .SingleOrDefaultAsync(s => s.BatchId == batchId, ct);
        if (settlement is not { Status: "Approved", ApprovedAt: { } approvedAt }) return false;
        // BR-209: Lô đóng khi mọi lệnh chi của quyết toán đã thành công (nhà đầu tư, người nuôi, phí nền tảng, hoa hồng, nhà cung cấp).
        var accountId = settlement.Batch.BatchAccount?.BatchRecordId ?? 0;
        if (await db.PaymentInstructions.AnyAsync(i => i.BatchAccountId == accountId && i.CreatedAt >= approvedAt && i.Status != "Succeeded"
                && (i.InstructionType == "Payout" || i.InstructionType == "PlatformFee" || i.InstructionType == "Commission" || i.InstructionType == "SupplierPayout"), ct))
            return false;
        var lineIds = settlement.SettlementLines.Where(l => l.NetPayout > 0).Select(l => l.SettlementRecordId).ToList();

        settlement.Status = "PaidOut";
        settlement.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("settlement", settlement.SettlementRecordId, "paid_out", new { status = "Approved" },
            new { settlement.Status, paidLines = lineIds.Count }, now, ct);

        var batch = settlement.Batch;
        var before = batch.Status;
        batch.Status = "Closed";
        batch.ClosedAt = now;
        batch.UpdatedAt = now;
        settlement.Status = "Closed";
        settlement.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("batch", batch.BatchId, "close", new { status = before }, new { batch.Status, closedAt = now, batch.BatchCode }, now, ct);
        await audit.WriteAsync("settlement", settlement.SettlementRecordId, "close", new { status = "PaidOut" }, new { settlement.Status }, now, ct);
        return true;
    }
}

internal static class VietnamTime
{
    public static DateTimeOffset ToOffsetVietnam(this DateTimeOffset value) => value.ToOffset(TimeSpan.FromHours(7));
}
