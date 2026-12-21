using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// Tạo lệnh hoàn tiền (payment_instruction loại Refund, trạng thái Created) từ tài khoản của lô. Dùng chung cho:
/// tiền đến sau hạn (TH-06), huỷ đơn đã trả (NH-07), khiếu nại (NH-11), lô huỷ vì thiếu vốn (TH-07).
/// Gọi BÊN TRONG transaction của module; hàm tự SaveChanges và ghi audit. Lô không mở thì CancelledBatchRefundService tự gửi;
/// các trường hợp khác Admin gửi ở TH-10.
/// </summary>
public sealed class RefundService(AppDbContext db, IAuditLog audit)
{
    /// <param name="contributionId">Khoản góp được hoàn (hoặc null).</param>
    /// <param name="orderId">Đơn hàng được hoàn (hoặc null).</param>
    /// <param name="note">Lý do, hiện cho admin lúc đối soát.</param>
    public async Task<PaymentInstruction> CreateRefundAsync(long batchAccountId, decimal amount, long? contributionId, long? orderId,
        string note, DateTimeOffset now, CancellationToken ct, bool refundsResaleGoods = false)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "Số tiền hoàn phải lớn hơn 0.");
        var instruction = new PaymentInstruction
        {
            BatchAccountId = batchAccountId,
            InstructionType = "Refund",
            Amount = amount,
            ContributionId = contributionId,
            OrderId = orderId,
            RefundsResaleGoods = refundsResaleGoods,
            BeneficiaryNote = note.Length > 200 ? note[..200] : note,
            Status = "Created",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.PaymentInstructions.Add(instruction);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "create", null,
            new { type = "Refund", amount = (long)amount, contributionId, orderId, note }, now, ct);
        return instruction;
    }

    /// <summary>BR-073: khoản góp đã trả tiền nhưng chưa đủ chữ ký thì hoàn đúng số đã trả. Trả về số tiền vừa lập lệnh hoàn.</summary>
    public async Task<decimal> RefundPaidContributionAsync(Contribution contribution, string note, DateTimeOffset now, CancellationToken ct)
    {
        var paid = await db.PaymentRequests
            .Where(r => r.ContributionId == contribution.ContributionId && r.Purpose == PaymentPurposes.Contribution && r.Status == "Paid")
            .SumAsync(r => (decimal?)r.Amount, ct) ?? 0;
        if (paid <= 0) return 0;
        var accountId = await db.BatchAccounts.Where(a => a.BatchId == contribution.BatchId).Select(a => (long?)a.BatchRecordId)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"Khoản góp #{contribution.ContributionId} đã trả tiền nhưng lô không có tài khoản chuyên dùng để hoàn.");
        await CreateRefundAsync(accountId, paid, contribution.ContributionId, null, note, now, ct);
        return paid;
    }
}
