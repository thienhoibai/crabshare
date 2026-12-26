using CrabShare.Api.Features.Batches;
using System.Globalization;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Payments;

public interface IPaymentEmailNotifier
{
    Task NotifyTrancheDecisionAsync(long operatorId, string batchCode, byte trancheNo, decimal plannedAmount,
        string newStatus, string? reason, DateTimeOffset? explanationDeadline, CancellationToken ct);

    Task NotifyPayoutSucceededAsync(long instructionId, string instructionType, decimal amount, string reference,
        string batchCode, long? ownerUserId, long? ownerOperatorId, long? contributionInvestorId, long? orderCustomerId,
        CancellationToken ct);

    Task NotifyPaymentMatchedAsync(string purpose, long amount, string referenceCode, string batchCode,
        long? contributionId, long? orderId, CancellationToken ct);

    /// <summary>Báo khách tiền cọc chuyển sai số tiền: khoản đã nhận được hoàn lại, cần chuyển lại đúng số.</summary>
    Task NotifyWrongDepositAsync(long orderId, long received, long expected, DateTimeOffset expiresAt, CancellationToken ct);

    /// <summary>Báo nhà đầu tư tiền góp chuyển sai số tiền: khoản đã nhận được hoàn lại, giữ chỗ vẫn còn tới hạn.</summary>
    Task NotifyWrongContributionAsync(long contributionId, long received, long expected, DateTimeOffset expiresAt, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Báo chủ hộ nuôi mỗi khi một nhà đầu tư chuyển đủ tiền góp vào Lô của họ. Đây là tin duy nhất báo tiền về, cho cả Lô cũ và Lô
    /// ký trước trả sau; Lô ký trước trả sau còn chờ chữ ký thì tin nói luôn việc còn lại: ký trước hạn nào, hay đang chờ Admin đối chiếu bản ký tay.</summary>
    Task NotifyContributionPaidToOperatorAsync(long contributionId, long amount, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// Gửi email thông báo cho các sự kiện tài chính (giải ngân, chi trả quyết toán/hoàn tiền, xác nhận nộp tiền).
/// Luôn được gọi SAU KHI DB transaction đã commit và bọc try/catch để lỗi mạng email không bao giờ làm hỏng giao dịch tiền.
/// </summary>
public sealed class PaymentEmailNotifier(
    AppDbContext db,
    IEmailSender email,
    IOptions<EmailOptions> options,
    ILogger<PaymentEmailNotifier> log,
    InboxWriter? inbox = null) : IPaymentEmailNotifier
{
    private readonly Dictionary<string, string> masked = [];

    /// <summary>Email ghi mã rút gọn; nhớ lại mã đủ để thông báo trên web hiện nguyên mã.</summary>
    private string Mask(string? code)
    {
        var shown = EmailTemplateRenderer.MaskCode(code);
        if (shown.Length > 0) masked[shown] = code!.Trim();
        return shown;
    }

    private string Unmask(string text) => masked.Aggregate(text, (t, m) => t.Replace(m.Key, m.Value));

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task NotifyTrancheDecisionAsync(long operatorId, string batchCode, byte trancheNo, decimal plannedAmount,
        string newStatus, string? reason, DateTimeOffset? explanationDeadline, CancellationToken ct)
    {
        try
        {
            var recipient = await OwnerEmailAsync(operatorId, ct);
            if (recipient is null) return;

            var money = FormatVnd(plannedAmount);
            var code = batchCode;
            var link = $"{BaseUrl()}/operator/disbursements";
            var (tone, badge, subject, heading, detail) = newStatus switch
            {
                "Released" => (
                    EmailTone.Success, "Đã duyệt giải ngân",
                    $"[CrabShare] Đã duyệt giải ngân đợt {trancheNo} — Lô {code}",
                    $"Đợt giải ngân #{trancheNo} của Lô {code} đã được duyệt",
                    $"Số tiền dự kiến: {money}. Quản trị viên sẽ sớm thực hiện lệnh chuyển tiền về tài khoản nhận tiền của hộ nuôi."),
                "NeedsExplanation" => (
                    EmailTone.Warning, "Cần bổ sung giải trình",
                    $"[CrabShare] Yêu cầu giải trình giải ngân đợt {trancheNo} — Lô {code}",
                    $"Cần bổ sung giải trình cho đợt giải ngân #{trancheNo} (Lô {code})",
                    $"Số tiền: {money}. Lý do: {reason ?? "Chưa ghi"}. Hạn giải trình: {(explanationDeadline is { } dl ? FormatVnTime(dl) : "trong 72 giờ")}."),
                "Blocked" => (
                    EmailTone.Danger, "Đã dừng chi giải ngân",
                    $"[CrabShare] Đã dừng chi giải ngân đợt {trancheNo} — Lô {code}",
                    $"Đợt giải ngân #{trancheNo} của Lô {code} đã bị dừng chi",
                    $"Số tiền: {money}. Lý do: {reason ?? "Chưa ghi"}."),
                _ => (
                    EmailTone.Brand, EmailTemplateRenderer.TranslateStatus(newStatus),
                    $"[CrabShare] Cập nhật giải ngân đợt {trancheNo} — Lô {code}",
                    $"Trạng thái đợt giải ngân #{trancheNo} (Lô {code}): {EmailTemplateRenderer.TranslateStatus(newStatus)}",
                    $"Số tiền: {money}."),
            };

            await SendTemplateAsync(recipient, "Giải ngân hộ nuôi", tone, badge, subject, heading, detail, "Xem trạng thái giải ngân", link, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email thông báo giải ngân đợt {TrancheNo} lô {BatchCode}", trancheNo, batchCode);
        }
    }

    public async Task NotifyPayoutSucceededAsync(long instructionId, string instructionType, decimal amount, string reference,
        string batchCode, long? ownerUserId, long? ownerOperatorId, long? contributionInvestorId, long? orderCustomerId,
        CancellationToken ct)
    {
        try
        {
            Recipient? recipient = null;
            if (ownerOperatorId is { } opId)
                recipient = await OwnerEmailAsync(opId, ct);
            else if ((ownerUserId ?? contributionInvestorId ?? orderCustomerId) is { } uid)
                recipient = await UserEmailAsync(uid, ct);
            if (recipient is null) return;

            var money = FormatVnd(amount);
            var code = batchCode;
            var refDisplay = Mask(reference);
            // Đơn hàng dẫn thẳng tới đơn; trại nhận chi trả thì mở Lô của trại, không phải trang của nhà đầu tư.
            var orderNo = orderCustomerId is null ? null : await db.PaymentInstructions.AsNoTracking().Where(i => i.PaymentRecordId == instructionId)
                .Join(db.SalesOrders, i => i.OrderId, o => o.OrderId, (_, o) => o.OrderNo).FirstOrDefaultAsync(ct);
            var home = ownerOperatorId is not null ? $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(batchCode)}"
                : orderNo is not null ? $"{BaseUrl()}/customer/orders/{orderNo}" : $"{BaseUrl()}/investor/portfolio/{Uri.EscapeDataString(batchCode)}";
            var (label, link) = instructionType switch
            {
                "Disbursement" => ("Giải ngân theo mốc", $"{BaseUrl()}/operator/disbursements"),
                "Payout" => ("Chi trả quyết toán", home),
                "Refund" => ("Hoàn tiền", home),
                _ => ("Chi trả", BaseUrl()),
            };
            var subject = $"[CrabShare] {label} thành công {money} — Lô {code}";
            var heading = $"{label} đã được chuyển thành công";
            var detail = $"Số tiền: {money} · Mã lệnh chi: {refDisplay} (#{instructionId}) · Lô: {code}.";
            await SendTemplateAsync(recipient, "Giao dịch chi trả", EmailTone.Success, "Chuyển tiền thành công",
                subject, heading, detail, "Mở CrabShare Web", link, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email thông báo lệnh chi #{InstructionId} ({Type})", instructionId, instructionType);
        }
    }

    public async Task NotifyPaymentMatchedAsync(string purpose, long amount, string referenceCode, string batchCode,
        long? contributionId, long? orderId, CancellationToken ct)
    {
        try
        {
            long? userId = null;
            string? orderNo = null;
            if (contributionId is { } cid)
                userId = await db.Contributions.AsNoTracking().Where(c => c.ContributionId == cid).Select(c => (long?)c.InvestorId).SingleOrDefaultAsync(ct);
            else if (orderId is { } oid)
            {
                var order = await db.SalesOrders.AsNoTracking().Where(o => o.OrderId == oid).Select(o => new { o.CustomerId, o.OrderNo }).SingleOrDefaultAsync(ct);
                userId = order?.CustomerId;
                orderNo = order?.OrderNo;
            }
            if (userId is not { } uid) return;

            var recipient = await UserEmailAsync(uid, ct);
            if (recipient is null) return;

            var money = FormatVnd(amount);
            var code = batchCode;
            var refDisplay = Mask(referenceCode);
            var orderLink = orderNo is null ? $"{BaseUrl()}/customer" : $"{BaseUrl()}/customer/orders/{orderNo}";
            var (purposeVi, link) = purpose switch
            {
                PaymentPurposes.Contribution => ("Góp vốn", $"{BaseUrl()}/investor/portfolio"),
                PaymentPurposes.PreOrderDeposit => ("Đặt cọc đơn hàng", orderLink),
                PaymentPurposes.PreOrderBalance => ("Thanh toán phần còn lại đơn hàng", orderLink),
                PaymentPurposes.OrderPayment => ("Thanh toán đơn hàng", orderLink),
                _ => ("Thanh toán", BaseUrl()),
            };
            var subject = $"[CrabShare] Đã nhận {money} ({purposeVi}) — Mã {refDisplay}";
            var heading = $"Hệ thống đã xác nhận khoản {purposeVi.ToLower(Vi)} của bạn";
            var detail = $"Số tiền: {money} · Mã đối chiếu: {refDisplay} · Lô: {code}.";
            await SendTemplateAsync(recipient, "Xác nhận giao dịch", EmailTone.Success, "Thanh toán thành công",
                subject, heading, detail, "Xem trên CrabShare Web", link, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email xác nhận nộp tiền mã {ReferenceCode}", referenceCode);
        }
    }

    public async Task NotifyContributionPaidToOperatorAsync(long contributionId, long amount, CancellationToken ct)
    {
        try
        {
            var c = await db.Contributions.AsNoTracking()
                .Where(x => x.ContributionId == contributionId)
                .Select(x => new
                {
                    x.Status, x.PaidAt, x.BatchId, x.Batch.BatchCode, x.Batch.OperatorId, x.Batch.TargetCapital, x.Batch.FundingDeadline,
                    SignFirst = x.Batch.FundingPolicyVersion != null, Contract = x.InvestmentContract,
                    InvestorName = x.Investor.InvestorKind == "Organization" && x.Investor.OrganizationName != null
                        ? x.Investor.OrganizationName : x.Investor.User.FullName,
                })
                .SingleOrDefaultAsync(ct);
            // Tiền về khi khoản góp đã hết hạn hoặc Lô đã đóng thì khoản đó được hoàn, không báo người nuôi.
            if (c is null || c.Status is not ("Reserved" or "Confirmed")) return;
            var owner = await OwnerEmailAsync(c.OperatorId, ct);
            if (owner is null) return;

            var money = FormatVnd(amount);
            if (c is { SignFirst: true, Status: "Reserved", Contract: { } contract, PaidAt: { } paidAt })
            {
                var lot = $"Lô {c.BatchCode}";
                var paid = $"Nhà đầu tư {c.InvestorName} đã chuyển {money}";
                var contractLink = $"{BaseUrl()}/operator/contract?id={contract.ContractRecordId}";
                if (ContractService.IsScanPending(contract))
                    await SendTemplateAsync(owner, "Góp vốn", EmailTone.Success, "Đã nhận tiền",
                        $"[CrabShare] {paid} góp vốn {lot}", $"{paid} góp vốn",
                        $"{lot}: tiền đã về tài khoản của Lô. Bản ký tay của hợp đồng {contract.ContractNo} đang chờ Admin đối chiếu, hiện bạn chưa cần ký gì.",
                        "Xem hợp đồng", contractLink, ct);
                else
                    await SendTemplateAsync(owner, "Góp vốn", EmailTone.Brand, "Chờ bạn ký",
                        $"[CrabShare] {paid}, chờ bạn ký hợp đồng {lot}", $"{paid}, chỉ còn chữ ký của bạn",
                        $"{lot}: tiền đã về tài khoản của Lô. Mở hợp đồng {contract.ContractNo}, xem lại rồi bấm Ký số. " +
                        $"Ký trước {FormatVnTime(FundingPolicy.OperatorSignDueAt(paidAt, c.FundingDeadline))}.",
                        "Ký hợp đồng", contractLink, ct);
                return;
            }

            var code = c.BatchCode;
            var confirmed = c.Status == "Confirmed";
            var confirmedTotal = await db.Contributions.AsNoTracking()
                .Where(x => x.BatchId == c.BatchId && x.Status == "Confirmed").SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
            var detail = confirmed
                ? $"Lô {code}: khoản góp đã được xác nhận. Vốn đã xác nhận {FormatVnd(confirmedTotal)} trên {FormatVnd(c.TargetCapital)}."
                : $"Lô {code}: tiền đã về tài khoản của Lô. Khoản góp được xác nhận khi hợp đồng đủ chữ ký hai Bên.";
            var link = confirmed ? $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(c.BatchCode)}" : $"{BaseUrl()}/operator/contract";
            await SendTemplateAsync(owner, "Góp vốn", EmailTone.Success, confirmed ? "Đã xác nhận" : "Đã nhận tiền",
                $"[CrabShare] Nhà đầu tư {c.InvestorName} đã chuyển {money} góp vốn Lô {code}",
                $"Nhà đầu tư {c.InvestorName} đã chuyển {money} góp vốn", detail,
                confirmed ? "Xem Lô" : "Xem hợp đồng", link, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được thông báo tiền góp #{ContributionId} cho người nuôi", contributionId);
        }
    }

    public async Task NotifyWrongDepositAsync(long orderId, long received, long expected, DateTimeOffset expiresAt, CancellationToken ct)
    {
        try
        {
            var order = await db.SalesOrders.AsNoTracking().Where(o => o.OrderId == orderId)
                .Select(o => new { o.OrderNo, o.CustomerId }).SingleAsync(ct);
            if (await UserEmailAsync(order.CustomerId, ct) is not { } recipient) return;
            var detail = $"Bạn đã chuyển {FormatVnd(received)}, tiền cọc cần chuyển là {FormatVnd(expected)}. " +
                         $"Khoản {FormatVnd(received)} đang chờ hoàn lại cho bạn. " +
                         $"Để giữ đơn, hãy chuyển lại đúng {FormatVnd(expected)} trước {FormatVnTime(expiresAt)}.";
            await SendTemplateAsync(recipient, "Tiền cọc", EmailTone.Warning, "Cần chuyển lại",
                $"[CrabShare] Tiền cọc đơn {order.OrderNo} chưa đúng số tiền", "Tiền cọc bạn chuyển chưa đúng số tiền", detail,
                "Xem đơn", $"{BaseUrl()}/customer/orders/{order.OrderNo}", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email báo sai tiền cọc của đơn #{OrderId}", orderId);
        }
    }

    public async Task NotifyWrongContributionAsync(long contributionId, long received, long expected, DateTimeOffset expiresAt, CancellationToken ct)
    {
        try
        {
            var contribution = await db.Contributions.AsNoTracking().Where(c => c.ContributionId == contributionId)
                .Select(c => new { c.InvestorId, c.Batch.BatchCode }).SingleAsync(ct);
            if (await UserEmailAsync(contribution.InvestorId, ct) is not { } recipient) return;
            var detail = $"Bạn đã chuyển {FormatVnd(received)}, số tiền góp cần chuyển là {FormatVnd(expected)}. " +
                         $"Khoản {FormatVnd(received)} đang chờ hoàn lại đủ cho bạn. " +
                         $"Chỗ góp vốn vẫn được giữ: hãy chuyển lại đúng {FormatVnd(expected)} trước {FormatVnTime(expiresAt)}.";
            await SendTemplateAsync(recipient, "Góp vốn", EmailTone.Warning, "Cần chuyển lại",
                $"[CrabShare] Tiền góp Lô {contribution.BatchCode} chưa đúng số tiền",
                "Tiền góp vốn bạn chuyển chưa đúng số tiền", detail, "Xem khoản góp", $"{BaseUrl()}/investor/portfolio", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email báo sai tiền góp #{ContributionId}", contributionId);
        }
    }

    private sealed record Recipient(long UserId, string Email, string FullName);

    private Task<Recipient?> OwnerEmailAsync(long operatorId, CancellationToken ct) =>
        db.OperatorMembers.AsNoTracking()
            .Where(m => m.OperatorId == operatorId && m.MemberRole == "Owner" && m.User.Status == "Active")
            .OrderBy(m => m.UserId)
            .Select(m => new Recipient(m.User.UserId, m.User.Email, m.User.FullName))
            .FirstOrDefaultAsync(ct);

    private Task<Recipient?> UserEmailAsync(long userId, CancellationToken ct) =>
        db.AppUsers.AsNoTracking()
            .Where(u => u.UserId == userId && u.Status == "Active")
            .Select(u => new Recipient(u.UserId, u.Email, u.FullName))
            .SingleOrDefaultAsync(ct);

    private string BaseUrl() => (options.Value.WebBaseUrl ?? "https://crabshare.vercel.app").TrimEnd('/');
    private static string FormatVnd(decimal amount) => $"{amount.ToString("N0", Vi)} đ";
    private static string FormatVnTime(DateTimeOffset at) => at.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm", Vi) + " (UTC+7)";

    private async Task SendTemplateAsync(Recipient to, string category, EmailTone tone, string statusBadge,
        string subject, string heading, string detail, string ctaLabel, string ctaUrl, CancellationToken ct)
    {
        if (inbox is not null)
            await inbox.PushAsync([to.UserId], new InboxMessage(category, Unmask(heading), Unmask(detail), ctaUrl[BaseUrl().Length..], tone), ct);
        // Tin lưu trong hộp thư giữ mã Lô (đổi sang tên lúc đọc); email gửi đi thì ghi tên luôn.
        var named = await LotNames.ForAsync(db, [subject, heading, detail], ct);
        (subject, heading, detail) = (named(subject), named(heading), named(detail));
        var (html, text) = EmailTemplateRenderer.Render(category, tone, statusBadge, to.FullName, heading, detail, ctaLabel, ctaUrl);
        await email.SendAsync(new EmailMessage(to.Email, subject, html, text), ct);
    }
}
