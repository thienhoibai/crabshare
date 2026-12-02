using System.Globalization;
using System.Net;
using System.Text.Json;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure.Email;

/// <summary>Only enqueue within the business transaction. SMTP runs in a separate worker.</summary>
public sealed class DeliveryQuoteEmails(AppDbContext db, IOptions<EmailOptions> options, TimeProvider clock)
{
    public async Task EnqueueAsync(PreorderDeliveryQuote quote, string eventType, SalesOrder? order, CancellationToken ct)
    {
        var batch = await db.Batches.SingleAsync(b => b.BatchId == quote.BatchId, ct);
        var ownerId = await db.OperatorMembers.Where(m => m.OperatorId == batch.OperatorId && m.MemberRole == "Owner" && m.User.Status == "Active")
            .OrderBy(m => m.UserId).Select(m => (long?)m.UserId).FirstOrDefaultAsync(ct);
        var ids = new HashSet<long>();
        if (eventType is "Requested" or "Accepted" && ownerId is { } owner) ids.Add(owner);
        if (eventType is "Offered" or "Declined" or "Accepted") ids.Add(quote.CustomerId);
        var recipients = await db.AppUsers.Where(u => ids.Contains(u.UserId) && u.Status == "Active").ToListAsync(ct);
        var draft = JsonSerializer.Deserialize<PreorderRequest>(quote.OrderJson)!;
        var fees = quote.FeesJson is null ? [] : JsonSerializer.Deserialize<List<DeliveryQuoteFee>>(quote.FeesJson)!;
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        string Money(long value) => value.ToString("N0", vi) + " đ";
        var schedule = string.Join("\n", (draft.Tranches ?? []).OrderBy(t => t.Seq).Select(t =>
            $"Đợt {t.Seq}, {t.DueDate:dd/MM/yyyy}: " + string.Join(", ", t.Lines.Select(l =>
                $"{l.SpecCode}: " + (l.QtyCrabs is { } count ? $"{count} con" : $"{l.QtyKg} kg"))) +
            (fees.SingleOrDefault(f => f.Seq == t.Seq) is { } fee ? $"; phí giao {Money(fee.DeliveryFee)}" : "")));
        var heading = eventType switch
        {
            "Requested" => "Có yêu cầu báo phí giao xa",
            "Offered" => "Trại đã báo phí giao xa",
            "Declined" => "Trại từ chối yêu cầu giao xa",
            "Accepted" => "Khách đã chấp nhận báo phí — đơn chờ cọc",
            _ => throw new ArgumentOutOfRangeException(nameof(eventType))
        };
        var detail = $"Yêu cầu #{quote.SalesRecordId}, Lô {EmailTemplateRenderer.MaskCode(batch.BatchCode)}.\n" +
            $"Địa chỉ: {quote.DeliveryAddress}. Khoảng cách: {quote.DistanceKm.ToString("N1", vi)} km.\n{schedule}";
        if (quote.Terms is { Length: > 0 }) detail += $"\nĐiều kiện / lý do: {quote.Terms}";
        if (eventType is "Offered" or "Accepted")
            detail += $"\nTổng phí giao: {Money(fees.Sum(f => f.DeliveryFee))}. Phí giao thu khi nghiệm thu từng đợt; tiền cọc chỉ tính trên tiền cua.";
        if (eventType == "Requested") detail += "\nYêu cầu này chưa giữ cua và chưa phát sinh đặt cọc. Vui lòng vào web để báo phí hoặc từ chối.";
        if (eventType == "Offered") detail += "\nCua có thể yếu đi khi vận chuyển xa. Hãy đọc và xác nhận điều kiện cùng phụ phí trên web.";
        if (eventType == "Offered" && quote.ExpiresAt is { } expiry)
            detail += $"\nBáo phí có hiệu lực đến {expiry.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (UTC+7). Khách phải chấp nhận trên web trước khi đặt cọc. Số lượng được kiểm tra lại lúc tạo đơn.";
        if (eventType == "Declined") detail += "\nYêu cầu đã kết thúc, chưa có đơn hoặc khoản cọc. Bạn có thể chọn địa chỉ khác hoặc gửi yêu cầu mới.";
        if (eventType == "Accepted" && order is not null)
            detail += $"\nĐơn {EmailTemplateRenderer.MaskCode(order.OrderNo)} đang chờ cọc {Money((long)order.DepositAmount!)} trước {order.HoldExpiresAt?.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (UTC+7). Email này chưa xác nhận đã nhận cọc. Xem trạng thái và hướng dẫn thanh toán trên web.";

        var now = clock.GetUtcNow();
        foreach (var user in recipients)
        {
            if (string.IsNullOrWhiteSpace(user.Email) || await db.DeliveryQuoteEmails.AnyAsync(e => e.QuoteId == quote.SalesRecordId &&
                    e.EventType == eventType && e.RecipientUserId == user.UserId, ct)) continue;
            var isBuyer = user.UserId == quote.CustomerId;
            var path = isBuyer ? eventType == "Accepted" && order is not null ? $"/khach/don/{Uri.EscapeDataString(order.OrderNo)}"
                : $"/khach/dat-truoc/{Uri.EscapeDataString(batch.BatchCode)}" : "/operator/preorders";
            var body = EmailTemplateRenderer.Render("ĐẶT TRƯỚC · GIAO XA", eventType == "Declined" ? EmailTone.Warning : EmailTone.Brand,
                heading, user.FullName, heading, detail, isBuyer ? "Xem trên CrabShare" : "Xem yêu cầu và đơn", options.Value.WebBaseUrl.TrimEnd('/') + path);
            // Preserve the per-tranche rows while keeping all user-supplied text HTML encoded.
            var encodedDetail = WebUtility.HtmlEncode(detail);
            db.DeliveryQuoteEmails.Add(new DeliveryQuoteEmail
            {
                QuoteId = quote.SalesRecordId, EventType = eventType, RecipientUserId = user.UserId, RecipientEmail = user.Email,
                Subject = $"[CrabShare] {heading} · #{quote.SalesRecordId}",
                HtmlBody = body.Html.Replace(encodedDetail, encodedDetail.Replace("\n", "<br>"), StringComparison.Ordinal), TextBody = body.Text,
                CreatedAt = now, NextAttemptAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
