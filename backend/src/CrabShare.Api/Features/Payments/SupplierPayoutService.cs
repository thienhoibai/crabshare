using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Accounts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <param name="Status">WaitingIntake (chờ QC nhận đủ cua), Ready, Blocked, Sending, Failed, Paid, NothingDue, Stopped.</param>
/// <param name="AmountVnd">Số nền tảng trả nhà cung cấp: tiền cua thực nhận, tối đa bằng ngân sách tiền cua của Lô.</param>
/// <param name="OperatorOverageVnd">Phần vượt ngân sách, hộ nuôi tự trả nhà cung cấp.</param>
/// <param name="UnderBudgetVnd">Tiền cua chưa dùng tới, giữ lại trong tài khoản của Lô.</param>
/// <param name="DueAt">Hạn trả: 24 giờ từ lúc QC nhận xong cua cả Lô.</param>
public sealed record SupplierPayoutResponse(
    string? PoNo, string BatchCode, string BatchTitle, string OperatorName, long? SupplierPartyId, string? SupplierName, string Status,
    int AcceptedCount, decimal AcceptedWeightKg, long NetPayableVnd, long SeedBudgetVnd, long AmountVnd, long OperatorOverageVnd, long UnderBudgetVnd,
    DateTimeOffset? IntakeFinalizedAt, DateTimeOffset? DueAt, bool IsLate, string? BlockedReason,
    string? BankCode, string? AccountNo, string? AccountHolderName, long? InstructionId, DateTimeOffset? PaidAt);

/// <summary>Status để trống là các khoản chưa trả xong; Paid là đã trả. Q tìm theo tên hoặc mã Lô, tên trại, tên nhà cung cấp.</summary>
public sealed class SupplierPayoutQuery : SearchQuery
{
    [AllowedValues(null, "Paid")] public string? Status { get; set; }
}

public sealed record SupplierPayoutPage(IReadOnlyList<SupplierPayoutResponse> Items, int Page, int PageSize, int Total, int WaitingCount);

/// <summary>Admin duyệt và chuyển tiền cua thẳng cho nhà cung cấp; hộ nuôi theo dõi.</summary>
public sealed class SupplierPayoutService(AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock, PayoutSendService payouts)
{
    public async Task<SupplierPayoutPage> ListAsync(SupplierPayoutQuery filter, PageQuery paging, CancellationToken ct)
    {
        var orders = from p in db.ProcurementOrders.AsNoTracking()
                     join b in db.Batches on p.BatchId equals b.BatchId
                     where p.Status != "Cancelled" && (p.DueDateStatus == "Locked" || p.DueDateStatus == "ShortCloseLocked")
                         && b.SeedPayoutMode == SeedPayoutModes.Direct && b.PayablePolicyVersion >= 2
                     select new
                     {
                         Order = p, Batch = b, Paid = db.PaymentInstructions.Any(i => i.ProcurementOrderId == p.SupplyRecordId && i.Status == "Succeeded"),
                         // Đơn đã đóng đối soát hoặc không con cua nào đạt thì không còn gì để trả.
                         Owed = p.ProcurementCaseStatus != "Closed" && db.SupplierPayables.Any(y => y.RelatedSupplyRecordId == p.SupplyRecordId),
                     };
        var waiting = await orders.CountAsync(x => !x.Paid && x.Owed, ct);
        var paid = filter.Status == "Paid";
        var rows = paid ? orders.Where(x => x.Paid) : orders.Where(x => !x.Paid && x.Owed);
        foreach (var (word, code) in filter.Words())
            rows = rows.Where(x => x.Batch.BatchCode.Contains(code) || EF.Functions.Collate(x.Batch.Title, PagingExtensions.NoAccent).Contains(word)
                || EF.Functions.Collate(x.Batch.Operator.LegalName, PagingExtensions.NoAccent).Contains(word)
                || db.Parties.Any(s => s.PartyId == x.Order.SupplierPartyId && EF.Functions.Collate(s.LegalName, PagingExtensions.NoAccent).Contains(word)));
        var sorted = paid ? rows.OrderByDescending(x => x.Order.IntakeFinalizedAt) : rows.OrderBy(x => x.Order.IntakeFinalizedAt);
        var page = await sorted.ThenBy(x => x.Order.SupplyRecordId).Select(x => x.Batch.BatchId).ToPagedAsync(paging, ct);
        var items = new List<SupplierPayoutResponse>();
        foreach (var batchId in page.Items) items.Add(await DescribeAsync(await LoadAsync(b => b.BatchId == batchId, ct), mask: false, ct));
        return new(items, page.Page, page.PageSize, page.Total, waiting);
    }

    public async Task<SupplierPayoutResponse> GetForOperatorAsync(string batchCode, CancellationToken ct)
    {
        var batch = await LoadAsync(b => b.BatchCode == batchCode, ct);
        if (!await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId && m.User.Status == "Active", ct))
            throw new ForbiddenException("supplier_payout.access_denied", "Bạn không vận hành Lô này.");
        RequireDirect(batch);
        return await DescribeAsync(batch, mask: true, ct);
    }

    /// <summary>
    /// Duyệt và chuyển trong một lần bấm. Lệnh bị ngân hàng từ chối thì bấm lại sẽ gửi tiếp chính lệnh đó, lấy tài khoản và số tiền mới nhất;
    /// không bao giờ có hai lệnh còn hiệu lực cho một đơn mua.
    /// </summary>
    public async Task<SupplierPayoutResponse> PayAsync(string poNo, CancellationToken ct)
    {
        var (batchId, instructionId) = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var found = await db.ProcurementOrders.AsNoTracking().SingleOrDefaultAsync(p => p.PoNo == poNo, ct)
                        ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await LoadAsync(b => b.BatchId == found.BatchId, ct);
            RequireDirect(batch);
            var state = await DirectSupplierPay.EvaluateAsync(db, batch, ct);
            if (state.Order?.SupplyRecordId != found.SupplyRecordId)
                throw new BusinessRuleException("supplier_payout.not_ready", "Đơn mua này không còn hiệu lực.");
            if (state.Instruction?.Status is "Succeeded" or "Sent" or "Disputed")
                throw new ConflictException("supplier_payout.already_sent", state.Instruction.Status == "Succeeded"
                    ? "Tiền cua của Lô này đã chuyển cho nhà cung cấp."
                    : "Lệnh trả nhà cung cấp đang chờ ngân hàng xác nhận.");
            var account = await ActiveAccountAsync(state.Order.SupplierPartyId, ct);
            if (await BlockerAsync(batch, state, account, ct) is { } blocked)
                throw new BusinessRuleException("supplier_payout.not_ready", blocked);

            var now = AuditChain.Timestamp(clock.GetUtcNow());
            var supplier = await db.Parties.AsNoTracking().Where(p => p.PartyId == state.Order.SupplierPartyId).Select(p => p.LegalName).SingleAsync(ct);
            var instruction = state.Instruction is { } old
                ? await db.PaymentInstructions.SingleAsync(i => i.PaymentRecordId == old.PaymentRecordId, ct)
                : db.PaymentInstructions.Add(new PaymentInstruction
                {
                    BatchAccountId = batch.BatchAccount!.BatchRecordId, InstructionType = "Disbursement", Status = "Created",
                    ProcurementOrderId = state.Order.SupplyRecordId, CreatedAt = now,
                }).Entity;
            instruction.Amount = state.PlatformDue;
            instruction.PayoutAccountId = account!.UserRecordId;
            instruction.ApprovedBy = me.UserId;
            var note = $"Trả tiền cua lô {batch.BatchCode} cho {supplier}";
            instruction.BeneficiaryNote = note.Length > 200 ? note[..200] : note;
            instruction.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, state.Instruction is null ? "create" : "reapprove", null,
                new { type = "Disbursement", amount = state.PlatformDue, state.Order.PoNo, state.Order.SupplierPartyId, instruction.PayoutAccountId }, now, ct);
            return (batch.BatchId, instruction.PaymentRecordId);
        }, ct, IsolationLevel.Serializable);

        await payouts.SendAsync(instructionId, ct);
        return await DescribeAsync(await LoadAsync(b => b.BatchId == batchId, ct), mask: false, ct);
    }

    internal async Task<SupplierPayoutResponse> DescribeAsync(Batch batch, bool mask, CancellationToken ct)
    {
        var state = await DirectSupplierPay.EvaluateAsync(db, batch, ct);
        var supplierId = state.Order?.SupplierPartyId ?? batch.SupplierPartyId;
        var supplier = supplierId is { } id ? await db.Parties.AsNoTracking().Where(p => p.PartyId == id).Select(p => p.LegalName).SingleOrDefaultAsync(ct) : null;
        var sent = state.Instruction?.Status is "Succeeded" or "Sent" or "Disputed" ? state.Instruction : null;
        var account = sent?.PayoutAccount ?? (supplierId is { } party ? await ActiveAccountAsync(party, ct) : null);
        var blocked = sent is null && state is { IntakeFinalized: true, PlatformDue: > 0 } ? await BlockerAsync(batch, state, account, ct) : null;
        var status = state.Instruction?.Status == "Succeeded" ? "Paid"
            : sent is not null ? "Sending"
            : state.Stopped ? "Stopped"
            : !state.IntakeFinalized ? "WaitingIntake"
            : state.PlatformDue == 0 ? "NothingDue"
            : blocked is not null ? "Blocked"
            : state.Instruction?.Status == "Failed" ? "Failed" : "Ready";
        return new(state.Order?.PoNo, batch.BatchCode, batch.Title, batch.Operator.LegalName, supplierId, supplier, status,
            state.AcceptedCount, decimal.Round(state.AcceptedWeightG / 1000m, 3), state.NetPayable, state.SeedBudget,
            sent is null ? state.PlatformDue : (long)sent.Amount,
            Math.Max(0L, state.NetPayable - state.SeedBudget), state.IntakeFinalized ? Math.Max(0L, state.SeedBudget - state.NetPayable) : 0L,
            state.Order?.IntakeFinalizedAt, state.DueAt, status is "Ready" or "Blocked" or "Failed" && state.DueAt < clock.GetUtcNow(), blocked,
            account?.BankCode, account is null ? null : mask ? SupplierAccountService.Mask(account.AccountNo) : account.AccountNo, account?.AccountHolderName,
            state.Instruction?.PaymentRecordId, state.Instruction?.Status == "Succeeded" ? state.Instruction.CompletedAt : null);
    }

    private async Task<string?> BlockerAsync(Batch batch, DirectSupplierPay.State state, PayoutAccount? account, CancellationToken ct)
    {
        if (state.Stopped) return "Lô đang đối soát dừng mua nguồn.";
        if (!state.IntakeFinalized) return "QC chưa nhận xong cua của cả Lô.";
        if (state.OnHold) return "Có phiếu nhận đang tranh chấp hoặc cần đối soát. Xử lý ở Công nợ nhà cung cấp trước.";
        if (state.AwaitingReview) return "Còn chứng từ trả tiền hoặc đề nghị giảm trừ chờ Admin xét ở Công nợ nhà cung cấp.";
        if (state.PlatformDue <= 0) return "Không còn khoản nào phải trả nhà cung cấp.";
        if (account is null) return "Nhà cung cấp chưa có tài khoản ngân hàng được xác minh.";
        if (batch.BatchAccount is not { Status: "Open" } batchAccount) return "Tài khoản chuyên dùng của Lô không ở trạng thái mở.";
        // TH-15: tổng giải ngân không vượt số vốn đã chốt.
        var disbursed = await db.PaymentInstructions.Where(i => i.BatchAccountId == batchAccount.BatchRecordId && i.InstructionType == "Disbursement"
                && i.Status != "Failed" && i.Status != "Cancelled" && i.ProcurementOrderId == null)
            .SumAsync(i => (decimal?)i.Amount, ct) ?? 0;
        return disbursed + state.PlatformDue > (batch.TotalConfirmedCapital ?? 0)
            ? $"Tổng giải ngân sẽ vượt số vốn đã chốt ({batch.TotalConfirmedCapital ?? 0:N0} đ)." : null;
    }

    private Task<PayoutAccount?> ActiveAccountAsync(long partyId, CancellationToken ct)
        => db.PayoutAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.OwnerPartyId == partyId && a.Status == "Active" && a.NameMatchStatus == "Matched", ct);

    private async Task<Batch> LoadAsync(System.Linq.Expressions.Expression<Func<Batch, bool>> match, CancellationToken ct)
        => await db.Batches.AsNoTracking().Include(b => b.Operator).Include(b => b.BatchAccount).SingleOrDefaultAsync(match, ct)
           ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");

    private static void RequireDirect(Batch batch)
    {
        if (!batch.PaysSupplierDirectly())
            throw new NotFoundException("supplier_payout.not_applicable", "Lô này trả tiền cua theo cách cũ: tiền về hộ nuôi rồi hộ nuôi trả nhà cung cấp.");
    }
}
