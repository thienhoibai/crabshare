using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Funding;

/// <summary>
/// Tiền góp vốn về tài khoản lô (webhook TH-06). BR-072: khoản góp chỉ Confirmed khi hợp đồng cũng đã đủ chữ ký; hợp đồng chưa đủ thì
/// khoản góp vẫn giữ chỗ, hạn giữ chỗ lùi tới hạn gọi vốn để các bên kịp ký (quá hạn thì hoàn tiền, BR-073), và chữ ký cuối sẽ xác nhận.
/// Chạy bên trong transaction của webhook; khoản góp không còn Reserved (đã hết hạn/huỷ mà webhook vẫn khớp được, hoặc lô đã
/// đóng) thì chỉ ghi audit để admin đối soát, không tự sửa trạng thái.
/// </summary>
public sealed class ContributionPaymentHandler(AppDbContext db, IAuditLog audit, ILogger<ContributionPaymentHandler> log) : IPaymentPurposeHandler
{
    public string Purpose => PaymentPurposes.Contribution;

    public async Task OnPaidAsync(PaymentRequest request, DateTimeOffset paidAt, CancellationToken ct)
    {
        var contribution = request.ContributionId is { } id
            ? await db.Contributions.SingleOrDefaultAsync(c => c.ContributionId == id, ct)
            : null;
        if (contribution is null)
        {
            log.LogError("Khoản thu {PaymentRequestId} (Contribution) đã Paid nhưng không có khoản góp #{ContributionId}",
                request.PaymentRecordId, request.ContributionId);
            return;
        }

        if (contribution.Status != "Reserved")
        {
            await audit.WriteAsync("contribution", contribution.ContributionId, "payment_after_close",
                new { contribution.Status }, new { PaymentRequestId = request.PaymentRecordId, request.ReferenceCode, amount = (long)request.Amount, paidAt }, paidAt, ct);
            return;
        }

        contribution.PaidAt = paidAt;
        var payment = new { PaymentRequestId = request.PaymentRecordId, request.ReferenceCode, amount = (long)request.Amount };
        if (await ContributionConfirmation.TryConfirmAsync(db, audit, contribution, "payment", payment, paidAt, ct)) return;

        // Đã đủ tiền, còn thiếu chữ ký: giữ chỗ tới hạn gọi vốn (không để đồng hồ giữ chỗ 30 phút làm mất khoản đã trả)
        var deadline = await db.Batches.Where(b => b.BatchId == contribution.BatchId).Select(b => b.FundingDeadline).SingleAsync(ct);
        var before = contribution.ExpiresAt;
        if (deadline is { } until && until > contribution.ExpiresAt) contribution.ExpiresAt = until;
        contribution.UpdatedAt = paidAt;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("contribution", contribution.ContributionId, "paid_awaiting_signature", new { status = "Reserved", expiresAt = before },
            new { status = "Reserved", expiresAt = contribution.ExpiresAt, reason = "Đã nhận đủ tiền, hợp đồng chưa đủ chữ ký (BR-072)", payment }, paidAt, ct);
    }
}
