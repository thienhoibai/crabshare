using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure.Email;

/// <summary>
/// Cấu hình gửi email qua SMTP (mặc định Gmail App Password: smtp.gmail.com:587, STARTTLS).
/// Mặc định Enabled = false để không gửi email thật khi chạy test hoặc chưa khai báo thông tin đăng nhập.
/// </summary>
public sealed class EmailOptions
{
    public const string Section = "Email";

    public bool Enabled { get; set; }
    public string SmtpHost { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "CrabShare";
    public string WebBaseUrl { get; set; } = "https://crabshare.vercel.app";
    /// <summary>Khi bật Email thật và test với tài khoản mẫu (.local/.test/.invalid), chuyển hướng thư về địa chỉ Gmail thật này để tránh bounce.</summary>
    public string OverrideRecipient { get; set; } = "";
}

public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);

    /// <summary>Gửi và chờ kết quả, dành cho nơi tự lưu thư và tự gửi lại; lỗi máy chủ thư ném ra cho nơi gọi.</summary>
    Task SendNowAsync(EmailMessage message, CancellationToken ct) => SendAsync(message, ct);
}

/// <summary>
/// Gửi email qua SMTP chuẩn .NET. Khi chưa bật Enabled hoặc thiếu cấu hình chỉ ghi log an toàn, không ném lỗi làm ảnh hưởng luồng tiền.
/// </summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> log) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var opt = options.Value;
        if (string.IsNullOrWhiteSpace(message.To)) return;
        if (!opt.Enabled)
        {
            log.LogInformation("Email chưa bật (Email:Enabled=false); bỏ qua gửi tới {To} — tiêu đề: {Subject}", message.To, message.Subject);
            return;
        }
        if (string.IsNullOrWhiteSpace(opt.SmtpHost) || string.IsNullOrWhiteSpace(opt.Username) || string.IsNullOrWhiteSpace(opt.Password))
        {
            log.LogWarning("Email đang bật nhưng thiếu SmtpHost/Username/Password; bỏ qua gửi tới {To}", message.To);
            return;
        }

        var (targetEmail, htmlBody, textBody) = ResolveRecipient(message, opt);
        if (targetEmail is null)
        {
            log.LogInformation("Bỏ qua gửi email thật tới tài khoản mẫu {To} vì chưa cấu hình Email:OverrideRecipient.", message.To);
            return;
        }

        var fromAddress = string.IsNullOrWhiteSpace(opt.FromAddress) ? opt.Username : opt.FromAddress;
        using var mail = new MailMessage
        {
            From = new MailAddress(fromAddress, string.IsNullOrWhiteSpace(opt.FromName) ? "CrabShare" : opt.FromName, Encoding.UTF8),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
        };
        mail.To.Add(new MailAddress(targetEmail));
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(textBody, Encoding.UTF8, MediaTypeNames.Text.Plain));
        mail.AlternateViews.Add(CreateHtmlView(htmlBody));

        using var client = new SmtpClient(opt.SmtpHost.Trim(), opt.SmtpPort)
        {
            EnableSsl = opt.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(opt.Username.Trim(), opt.Password),
            Timeout = 15_000,
        };
        await client.SendMailAsync(mail, ct);
        log.LogInformation("Đã gửi email tới {To} (gốc: {OriginalTo}) — {Subject}", targetEmail, message.To, message.Subject);
    }

    /// <summary>Phần HTML kèm logo nhúng, nên logo vẫn hiện khi người nhận không tải được ảnh từ web.</summary>
    internal static AlternateView CreateHtmlView(string htmlBody)
    {
        var view = AlternateView.CreateAlternateViewFromString(htmlBody, Encoding.UTF8, MediaTypeNames.Text.Html);
        if (htmlBody.Contains($"cid:{EmailTemplateRenderer.LogoContentId}", StringComparison.Ordinal))
        {
            var image = typeof(SmtpEmailSender).Assembly.GetManifestResourceStream("CrabShare.Api.Email.crabshare-mark.png")
                ?? throw new InvalidOperationException("Thiếu tệp logo nhúng cho email.");
            view.LinkedResources.Add(new LinkedResource(image, MediaTypeNames.Image.Png)
            {
                ContentId = EmailTemplateRenderer.LogoContentId,
                TransferEncoding = TransferEncoding.Base64,
                ContentType = { Name = "crabshare-mark.png" },
            });
        }
        return view;
    }

    internal static bool IsLocalTestAddress(string email)
    {
        var trimmed = email.Trim();
        return trimmed.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith(".test", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
    }

    internal static (string? TargetEmail, string HtmlBody, string TextBody) ResolveRecipient(EmailMessage message, EmailOptions opt)
    {
        var originalTo = message.To.Trim();
        if (!IsLocalTestAddress(originalTo))
            return (originalTo, message.HtmlBody, message.TextBody);

        if (string.IsNullOrWhiteSpace(opt.OverrideRecipient))
            return (null, message.HtmlBody, message.TextBody);

        var redirect = opt.OverrideRecipient.Trim();
        var masked = EmailTemplateRenderer.MaskEmail(originalTo);
        var noteText = $"\n[Chế độ thử nghiệm · chuyển hướng từ tài khoản mẫu {masked}]";
        var noteHtml = $"<br><span style=\"color:#7c8982\">Chế độ thử nghiệm · chuyển hướng từ tài khoản mẫu: <b>{WebUtility.HtmlEncode(masked)}</b></span>";
        var html = message.HtmlBody.Contains(EmailTemplateRenderer.SandboxNoteMarker, StringComparison.Ordinal)
            ? message.HtmlBody.Replace(EmailTemplateRenderer.SandboxNoteMarker, noteHtml, StringComparison.Ordinal)
            : message.HtmlBody + $"<p style=\"margin:10px 0 0;font-size:12px;color:#7c8982\">{noteHtml[4..]}</p>";
        return (redirect, html, message.TextBody + noteText);
    }
}
