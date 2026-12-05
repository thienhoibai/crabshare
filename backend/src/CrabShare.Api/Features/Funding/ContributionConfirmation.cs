using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Funding;

/// <summary>
/// BR-072: khoản góp được xác nhận khi đã nhận đủ tiền VÀ hợp đồng đủ chữ ký (hai chữ ký số, hoặc bản ký ngoài hệ thống Admin đã nhận).
/// Hai việc này làm song song, việc nào xong sau thì việc đó gọi <see cref="TryConfirmAsync"/>: tiền về (webhook) hoặc chữ ký cuối.
/// BR-073: hết hạn gọi vốn mà còn thiếu tiền hoặc thiếu chữ ký thì khoản đó hết hạn, phần đã trả được hoàn (xem FundingCloseService).
/// </summary>
public static class ContributionConfirmation
{
    public static Task<bool> IsPaidAsync(AppDbContext db, long contributionId, CancellationToken ct) =>
        db.PaymentRequests.AnyAsync(r => r.ContributionId == contributionId && r.Purpose == PaymentPurposes.Contribution && r.Status == "Paid", ct);

    public static Task<bool> IsFullySignedAsync(AppDbContext db, long contributionId, CancellationToken ct) =>
        db.InvestmentContracts.AnyAsync(c => c.ContributionId == contributionId && c.Status == ContractStatuses.FullySigned, ct);

    /// <summary>Khoản đang giữ chỗ đã đủ tiền và đủ chữ ký thì chuyển Confirmed và ghi audit; chưa đủ thì để nguyên. Trả true khi vừa xác nhận.</summary>
    /// <param name="trigger">Việc vừa hoàn tất: <c>payment</c> hoặc <c>contract</c>.</param>
    public static async Task<bool> TryConfirmAsync(AppDbContext db, IAuditLog audit, Contribution contribution, string trigger, object? detail,
        DateTimeOffset now, CancellationToken ct)
    {
        if (contribution.Status != "Reserved") return false;
        if (!await IsFullySignedAsync(db, contribution.ContributionId, ct) || !await IsPaidAsync(db, contribution.ContributionId, ct)) return false;
        contribution.Status = "Confirmed";
        contribution.ConfirmedAt = now;
        contribution.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("contribution", contribution.ContributionId, "confirm", new { status = "Reserved" },
            new { status = "Confirmed", confirmedAt = now, trigger, detail }, now, ct);
        return true;
    }
}
