using System.Globalization;
using System.Net;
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
}

/// <summary>
/// Gửi email thông báo cho các sự kiện tài chính (giải ngân, chi trả quyết toán/hoàn tiền, xác nhận nộp tiền).
/// Luôn được gọi SAU KHI DB transaction đã commit và bọc try/catch để lỗi mạng email không bao giờ làm hỏng giao dịch tiền.
/// </summary>
public sealed class PaymentEmailNotifier(
    AppDbContext db,
    IEmailSender email,
    IOptions<EmailOptions> options,
    ILogger<PaymentEmailNotifier> log) : IPaymentEmailNotifier
{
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
            var link = $"{BaseUrl()}/operator/disbursements";
            var (subject, heading, detail) = newStatus switch
            {
                "Released" => (
                    $"[CrabShare] Đã duyệt giải ngân đợt {trancheNo} — Lô {batchCode}",
                    $"Đợt giải ngân #{trancheNo} của Lô {batchCode} đã được duyệt",
                    $"Số tiền dự kiến: {money}. Quản trị viên sẽ sớm thực hiện lệnh chuyển tiền về tài khoản nhận tiền của hộ nuôi."),
                "NeedsExplanation" => (
                    $"[CrabShare] Yêu cầu giải trình giải ngân đợt {trancheNo} — Lô {batchCode}",
                    $"Cần bổ sung giải trình cho đợt giải ngân #{trancheNo} (Lô {batchCode})",
                    $"Số tiền: {money}. Lý do: {reason ?? "Chưa ghi"}. Hạn giải trình: {(explanationDeadline is { } dl ? FormatVnTime(dl) : "trong 72 giờ")}."),
                "Blocked" => (
                    $"[CrabShare] Đã dừng chi giải ngân đợt {trancheNo} — Lô {batchCode}",
                    $"Đợt giải ngân #{trancheNo} của Lô {batchCode} đã bị dừng chi",
                    $"Số tiền: {money}. Lý do: {reason ?? "Chưa ghi"}."),
                _ => (
                    $"[CrabShare] Cập nhật giải ngân đợt {trancheNo} — Lô {batchCode}",
                    $"Trạng thái đợt giải ngân #{trancheNo} (Lô {batchCode}): {newStatus}",
                    $"Số tiền: {money}."),
            };

            await SendTemplateAsync(recipient.Email, recipient.FullName, subject, heading, detail, "Xem trạng thái giải ngân", link, ct);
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
            var (label, link) = instructionType switch
            {
                "Disbursement" => ("Giải ngân theo mốc", $"{BaseUrl()}/operator/disbursements"),
                "Payout" => ("Chi trả quyết toán", $"{BaseUrl()}/investor/portfolio"),
                "Refund" => ("Hoàn tiền", $"{BaseUrl()}/investor/portfolio"),
                _ => ("Chi trả", BaseUrl()),
            };
            var subject = $"[CrabShare] {label} thành công {money} — Lô {batchCode}";
            var heading = $"{label} đã được chuyển thành công";
            var detail = $"Số tiền: {money} · Mã lệnh chi: {reference} (#{instructionId}) · Lô: {batchCode}.";
            await SendTemplateAsync(recipient.Email, recipient.FullName, subject, heading, detail, "Mở CrabShare Web", link, ct);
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
            if (contributionId is { } cid)
                userId = await db.Contributions.AsNoTracking().Where(c => c.ContributionId == cid).Select(c => (long?)c.InvestorId).SingleOrDefaultAsync(ct);
            else if (orderId is { } oid)
                userId = await db.SalesOrders.AsNoTracking().Where(o => o.OrderId == oid).Select(o => (long?)o.CustomerId).SingleOrDefaultAsync(ct);
            if (userId is not { } uid) return;

            var recipient = await UserEmailAsync(uid, ct);
            if (recipient is null) return;

            var money = FormatVnd(amount);
            var (purposeVi, link) = purpose switch
            {
                PaymentPurposes.Contribution => ("Góp vốn", $"{BaseUrl()}/investor/portfolio"),
                PaymentPurposes.PreOrderDeposit => ("Đặt cọc đơn hàng", $"{BaseUrl()}/orders"),
                PaymentPurposes.PreOrderBalance => ("Thanh toán phần còn lại đơn hàng", $"{BaseUrl()}/orders"),
                PaymentPurposes.OrderPayment => ("Thanh toán đơn hàng", $"{BaseUrl()}/orders"),
                _ => ("Thanh toán", BaseUrl()),
            };
            var subject = $"[CrabShare] Đã nhận {money} ({purposeVi}) — Mã {referenceCode}";
            var heading = $"Hệ thống đã xác nhận khoản {purposeVi.ToLower(Vi)} của bạn";
            var detail = $"Số tiền: {money} · Mã đối chiếu: {referenceCode} · Lô: {batchCode}.";
            await SendTemplateAsync(recipient.Email, recipient.FullName, subject, heading, detail, "Xem trên CrabShare Web", link, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email xác nhận nộp tiền mã {ReferenceCode}", referenceCode);
        }
    }

    private sealed record Recipient(string Email, string FullName);

    private Task<Recipient?> OwnerEmailAsync(long operatorId, CancellationToken ct) =>
        db.OperatorMembers.AsNoTracking()
            .Where(m => m.OperatorId == operatorId && m.MemberRole == "Owner" && m.User.Status == "Active")
            .OrderBy(m => m.UserId)
            .Select(m => new Recipient(m.User.Email, m.User.FullName))
            .FirstOrDefaultAsync(ct);

    private Task<Recipient?> UserEmailAsync(long userId, CancellationToken ct) =>
        db.AppUsers.AsNoTracking()
            .Where(u => u.UserId == userId && u.Status == "Active")
            .Select(u => new Recipient(u.Email, u.FullName))
            .SingleOrDefaultAsync(ct);

    private string BaseUrl() => (options.Value.WebBaseUrl ?? "https://crabshare.vercel.app").TrimEnd('/');
    private static string FormatVnd(decimal amount) => $"{amount.ToString("N0", Vi)} đ";
    private static string FormatVnTime(DateTimeOffset at) => at.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm", Vi) + " (UTC+7)";

    private Task SendTemplateAsync(string to, string fullName, string subject, string heading, string detail, string ctaLabel, string ctaUrl, CancellationToken ct)
    {
        var text = $"Xin chào {fullName},\n\n{heading}\n{detail}\n\n{ctaLabel}: {ctaUrl}\n\n— Hệ thống CrabShare";
        var html =
            $"""
            <div style="font-family:Arial,sans-serif;max-width:560px;margin:0 auto;padding:20px;color:#1b1915;border:1px solid #e6e0d4;border-radius:12px">
              <p style="margin:0 0 8px;font-size:13px;color:#6b655a">CrabShare · Thông báo giao dịch</p>
              <h2 style="margin:0 0 12px;font-size:18px">{WebUtility.HtmlEncode(heading)}</h2>
              <p style="margin:0 0 8px">Xin chào <b>{WebUtility.HtmlEncode(fullName)}</b>,</p>
              <p style="margin:0 0 16px;line-height:1.5">{WebUtility.HtmlEncode(detail)}</p>
              <p style="margin:0 0 16px">
                <a href="{WebUtility.HtmlEncode(ctaUrl)}" style="display:inline-block;padding:10px 16px;background:#1b1915;color:#fff;text-decoration:none;border-radius:8px;font-weight:600">{WebUtility.HtmlEncode(ctaLabel)}</a>
              </p>
              <p style="margin:0;font-size:12px;color:#6b655a">Đây là email tự động từ hệ thống CrabShare. Vui lòng không trả lời trực tiếp email này.</p>
            </div>
            """;
        return email.SendAsync(new EmailMessage(to, subject, html, text), ct);
    }
}
