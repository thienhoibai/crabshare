using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// Quy tắc tiền của Lô trả thẳng nhà cung cấp (chủ dự án chốt 25/12/2026): QC nhận xong cua cả Lô thì tiền cua đi từ tài khoản của Lô
/// tới nhà cung cấp trong 24 giờ, tối đa bằng ngân sách tiền cua. Hộ nuôi chỉ nhận phần thức ăn, điện nước và tự trả phần vượt ngân sách.
/// </summary>
internal static class DirectSupplierPay
{
    public const int DeadlineHours = 24;

    /// <param name="Remaining">Còn nợ nhà cung cấp, sau giảm trừ và các khoản đã trả.</param>
    /// <param name="PlatformDue">Phần nền tảng còn phải trả từ tài khoản của Lô; 0 khi đã trả xong hoặc đã dừng mua nguồn.</param>
    /// <param name="OnHold">Có phiếu đang tranh chấp hoặc cần đối soát.</param>
    /// <param name="AwaitingReview">Có chứng từ trả tiền hoặc đề nghị giảm trừ chưa được Admin xét, nên số phải trả còn đổi.</param>
    internal sealed record State(ProcurementOrder? Order, int AcceptedCount, decimal AcceptedWeightG, long NetPayable, long SeedBudget,
        long Remaining, long PlatformDue, bool OnHold, bool AwaitingReview, PaymentInstruction? Instruction)
    {
        public bool IntakeFinalized => Order?.DueDateStatus is "Locked" or "ShortCloseLocked";
        public bool Stopped => Order?.ProcurementCaseStatus is "Reconciliation" or "ManualReview" or "Closed";
        public DateTimeOffset? DueAt => IntakeFinalized ? Order!.IntakeFinalizedAt?.AddHours(DeadlineHours) : null;
    }

    /// <summary>Số tiền chuyển cho hộ nuôi ở một mốc: mốc nhận cua của Lô trả thẳng thì trừ phần tiền cua.</summary>
    public static async Task<long> OperatorAmountAsync(AppDbContext db, Batch batch, DisbursementTranche tranche, CancellationToken ct)
    {
        if (!batch.PaysSupplierDirectly() || tranche.MilestoneKind != "Receipt") return (long)tranche.PlannedAmount;
        var (seedBudget, _) = await SupplierPayableService.ComputeBatchSeedBudgetAsync(db, batch, ct);
        return Math.Max(0L, (long)tranche.PlannedAmount - seedBudget);
    }

    public static async Task<State> EvaluateAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        var order = await db.ProcurementOrders.AsNoTracking().Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled")
            .OrderByDescending(p => p.SupplyRecordId).FirstOrDefaultAsync(ct);
        var (seedBudget, _) = await SupplierPayableService.ComputeBatchSeedBudgetAsync(db, batch, ct);
        if (order is null) return new(null, 0, 0, 0, seedBudget, 0, 0, false, false, null);

        var payables = await PayablesOf(db, order).AsNoTracking().ToListAsync(ct);
        var balances = await SupplierPayableService.ComputeBalancesAsync(db, payables, ct);
        var ids = payables.Select(p => p.SupplyRecordId).ToList();
        var awaitingReview = balances.Values.Any(b => b.PendingPaid > 0) || await db.PayableAdjustments.AsNoTracking()
            .AnyAsync(a => ids.Contains(a.ParentSupplyRecordId) && a.ReviewStatus == "PendingReview" && a.AdjustmentKind != "DueDateExtension", ct);
        var instruction = await db.PaymentInstructions.AsNoTracking().Include(i => i.PayoutAccount)
            .SingleOrDefaultAsync(i => i.ProcurementOrderId == order.SupplyRecordId && i.Status != "Cancelled", ct);

        var net = payables.Sum(p => Math.Max(0L, (long)p.PrincipalAmountVnd - balances[p.SupplyRecordId].ApprovedReduction));
        var remaining = balances.Values.Sum(b => b.Remaining);
        var due = instruction?.Status == "Succeeded" || order.ProcurementCaseStatus == "Closed" ? 0L : Math.Min(remaining, seedBudget);
        return new(order, payables.Sum(p => p.AcceptedCount), payables.Sum(p => p.AcceptedWeightExactG ?? 0), net, seedBudget, remaining, due,
            payables.Any(p => p.ReconciliationFlag is "Disputed" or "NeedsReconciliation"), awaitingReview, instruction);
    }

    /// <summary>Chưa trả xong tiền cua thì chưa chia tiền: khoản nợ này đứng trước phần của nhà đầu tư và hộ nuôi, kể cả khi Lô dừng sớm.</summary>
    public static async Task RequirePaidAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        if (batch.PaysSupplierDirectly() && (await EvaluateAsync(db, batch, ct)).PlatformDue is > 0 and var due)
            throw new BusinessRuleException("settlement.supplier_unpaid",
                $"Còn {due:N0} đ tiền cua chưa trả nhà cung cấp. Trả ở mục Giải ngân trước khi quyết toán.");
    }

    /// <summary>Tiền cua đã tới nhà cung cấp: ghi khoản đã trả lên từng phiếu nhận để công nợ tự khép, không cần ai nộp chứng từ.</summary>
    public static async Task RecordPaidAsync(AppDbContext db, IAuditLog audit, PaymentInstruction instruction, string reference,
        DateTimeOffset now, CancellationToken ct)
    {
        var order = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == instruction.ProcurementOrderId, ct);
        var payables = await PayablesOf(db, order).OrderBy(p => p.SupplyRecordId).ToListAsync(ct);
        var balances = await SupplierPayableService.ComputeBalancesAsync(db, payables, ct);
        var approver = instruction.ApprovedBy ?? throw new InvalidOperationException("Lệnh trả nhà cung cấp thiếu người duyệt.");
        var left = (long)instruction.Amount;
        var allocations = new List<object>();
        foreach (var payable in payables)
        {
            // Phiếu cuối nhận hết phần còn lại, để số dư thừa (nếu nợ vừa giảm) hiện ra ở mục trả thừa chứ không mất dấu.
            var amount = payable == payables[^1] ? left : Math.Min(left, balances[payable.SupplyRecordId].Remaining);
            if (amount <= 0) continue;
            db.SupplierPayments.Add(new SupplierPayment
            {
                PaymentNo = Codes.New("TT", 10), ParentSupplyRecordId = payable.SupplyRecordId, BatchId = payable.BatchId,
                SupplierPartyId = payable.SupplierPartyId, AmountVnd = amount, PaidAt = now, PaymentMethod = "BankTransfer",
                PaymentReference = reference, ReviewStatus = "Verified", SubmittedBy = approver, ReviewedBy = approver, ReviewedAt = now,
                Note = "CrabShare trả thẳng từ tài khoản của Lô", RowVersion = 1, CreatedAt = now, UpdatedAt = now,
            });
            payable.RowVersion++;
            payable.UpdatedAt = now;
            left -= amount;
            allocations.Add(new { payable.PayableNo, amountVnd = amount });
        }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("procurement_order", order.SupplyRecordId, "supplier_paid", null,
            new { order.PoNo, amountVnd = (long)instruction.Amount, reference, allocations }, now, ct);
    }

    private static IQueryable<SupplierPayable> PayablesOf(AppDbContext db, ProcurementOrder order)
        => db.SupplierPayables.Where(p => p.BatchId == order.BatchId && p.RelatedSupplyRecordId == order.SupplyRecordId);
}
