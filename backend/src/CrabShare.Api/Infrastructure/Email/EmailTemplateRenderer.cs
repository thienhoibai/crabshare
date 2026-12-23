using System.Net;

namespace CrabShare.Api.Infrastructure.Email;

public enum EmailTone
{
    Brand,
    Success,
    Warning,
    Danger,
}

/// <summary>
/// Chuẩn hóa mã hiển thị (rút gọn mã GUID dài), che địa chỉ email thử nghiệm,
/// và dựng giao diện Email HTML đồng bộ với bộ thiết kế Web CrabShare (nền #f2f5f3, thanh đầu #12352b, nhấn #1f6b4f).
/// </summary>
public static class EmailTemplateRenderer
{
    /// <summary>Mã nhúng của logo trong thư; SmtpEmailSender đính kèm ảnh theo mã này.</summary>
    public const string LogoContentId = "crabshare-mark";

    public const string SandboxNoteMarker = "<!--crabshare-sandbox-note-->";

    /// <summary>
    /// Rút gọn mã dài (> 14 ký tự, ví dụ B-5dcae6f02d744b019d -> B-5DCA…019D)
    /// để tiêu đề và nội dung email gọn mắt, giữ nguyên các mã ngắn dễ đọc (CS-2611-P1, CHI00000042...).
    /// </summary>
    public static string MaskCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        var trimmed = code.Trim();
        if (trimmed.Length <= 14) return trimmed.ToUpperInvariant();

        var dash = trimmed.IndexOf('-');
        if (dash is >= 1 and <= 4)
        {
            var prefix = trimmed[..(dash + 1)].ToUpperInvariant();
            var rest = trimmed[(dash + 1)..];
            if (rest.Length > 8)
                return $"{prefix}{rest[..4].ToUpperInvariant()}…{rest[^4..].ToUpperInvariant()}";
        }

        return $"{trimmed[..6].ToUpperInvariant()}…{trimmed[^4..].ToUpperInvariant()}";
    }

    /// <summary>
    /// Che bớt phần tên tài khoản của địa chỉ thử nghiệm (vd: u12-530b...c6feb@test.local -> u12***feb@test.local).
    /// </summary>
    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "";
        var trimmed = email.Trim();
        var at = trimmed.IndexOf('@');
        if (at <= 0) return "***";

        var local = trimmed[..at];
        var domain = trimmed[at..];
        if (local.Length <= 2) return $"{local[0]}***{domain}";
        if (local.Length <= 5) return $"{local[..2]}***{domain}";
        return $"{local[..3]}***{local[^3..]}{domain}";
    }

    public static string TranslateStatus(string? status) => status switch
    {
        "PendingApproval" => "Chờ duyệt",
        "NeedsRevision" => "Cần chỉnh sửa",
        "Funding" => "Đang gọi vốn",
        "Sourcing" => "Đang thu mua nguồn",
        "InProduction" => "Đang nuôi",
        "Harvesting" => "Đang thu hoạch",
        "Selling" => "Đang mở bán",
        "Cancelled" => "Đã huỷ",
        "Rejected" => "Bị từ chối",
        "Approved" => "Đã duyệt",
        "Closed" => "Đã đóng",
        "Proposed" => "Đã công bố",
        "Released" => "Đã duyệt chi",
        "NeedsExplanation" => "Cần giải trình",
        "Blocked" => "Đã dừng chi",
        "Flagged" => "Cần giải trình",
        _ => status ?? "",
    };

    public static (string Html, string Text) Render(
        string category,
        EmailTone tone,
        string statusBadge,
        string fullName,
        string heading,
        string detail,
        string ctaLabel,
        string ctaUrl)
    {
        var (badgeBg, badgeFg, borderColor) = tone switch
        {
            EmailTone.Success => ("#e3f3eb", "#12603d", "#1d8a5a"),
            EmailTone.Warning => ("#fcead9", "#9a5b00", "#e29a17"),
            EmailTone.Danger => ("#fdeaea", "#c2262c", "#e5484d"),
            _ => ("#e4eae6", "#17543e", "#1f6b4f"),
        };

        var text = $"CrabShare · {category}\n[{statusBadge}]\n\nXin chào {fullName},\n\n{heading}\n{detail}\n\n{ctaLabel}: {ctaUrl}\n\n— Hệ thống CrabShare";
        var html =
            $"""
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="background-color:#f2f5f3;padding:24px 12px;margin:0;font-family:'Segoe UI',Arial,Helvetica,sans-serif">
              <tr>
                <td align="center">
                  <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="max-width:560px;background-color:#ffffff;border:1px solid #dce2de;border-radius:8px;overflow:hidden">
                    <tr>
                      <td style="background-color:#12352b;padding:16px 24px">
                        <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0">
                          <tr>
                            <td valign="middle">
                              <table role="presentation" cellspacing="0" cellpadding="0" border="0">
                                <tr>
                                  <td valign="middle"><img src="cid:{LogoContentId}" width="36" height="30" alt="" style="display:block;border:0" /></td>
                                  <td style="padding-left:10px;font-size:17px;font-weight:700;letter-spacing:-0.02em;color:#eef4f1">CrabShare</td>
                                </tr>
                              </table>
                            </td>
                            <td align="right" valign="middle" style="font-size:12px;font-weight:600;color:#b5c6be">{WebUtility.HtmlEncode(category)}</td>
                          </tr>
                        </table>
                      </td>
                    </tr>
                    <tr>
                      <td style="padding:24px 24px 22px;color:#17211d">
                        <p style="margin:0 0 14px">
                          <span style="display:inline-block;padding:5px 12px;border-radius:6px;background-color:{badgeBg};color:{badgeFg};font-size:12px;font-weight:700;letter-spacing:0.01em">{WebUtility.HtmlEncode(statusBadge)}</span>
                        </p>
                        <h1 style="margin:0 0 12px;font-size:20px;line-height:1.35;font-weight:700;letter-spacing:-0.02em;color:#17211d">{WebUtility.HtmlEncode(heading)}</h1>
                        <p style="margin:0 0 14px;font-size:15px;line-height:1.5;color:#2b3631">Xin chào <b>{WebUtility.HtmlEncode(fullName)}</b>,</p>
                        <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="margin:0 0 22px">
                          <tr>
                            <td style="background-color:#f6f8f7;border-left:3px solid {borderColor};border-radius:6px;padding:14px 16px;font-size:14px;line-height:1.6;color:#2b3631">
                              {WebUtility.HtmlEncode(detail).Replace("\r\n", "\n").Replace("\n", "<br />")}
                            </td>
                          </tr>
                        </table>
                        <p style="margin:0">
                          <a href="{WebUtility.HtmlEncode(ctaUrl)}" style="display:inline-block;padding:12px 24px;border-radius:6px;background-color:#1f6b4f;color:#ffffff;text-decoration:none;font-size:14px;font-weight:700">{WebUtility.HtmlEncode(ctaLabel)} &rarr;</a>
                        </p>
                      </td>
                    </tr>
                    <tr>
                      <td style="background-color:#f7f9f8;border-top:1px solid #e4eae6;padding:14px 24px;font-size:12px;line-height:1.5;color:#55625b">
                        Đây là email tự động từ hệ thống CrabShare. Vui lòng không trả lời trực tiếp email này.
                        {SandboxNoteMarker}
                      </td>
                    </tr>
                  </table>
                </td>
              </tr>
            </table>
            """;

        return (html, text);
    }
}
