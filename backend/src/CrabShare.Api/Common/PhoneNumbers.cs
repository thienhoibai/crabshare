using System.Text.RegularExpressions;

namespace CrabShare.Api.Common;

/// <summary>Số điện thoại Việt Nam viết theo nhiều cách ("0767201075", "+84767201075", "84 767 201 075") vẫn là một số.</summary>
public static partial class PhoneNumbers
{
    [GeneratedRegex(@"^0(?:3[2-9]|5[25689]|7[06-9]|8[1-9]|9[0-46-9])\d{7}$")]
    private static partial Regex VnMobileRegex();

    [GeneratedRegex(@"^02\d{8,9}$")]
    private static partial Regex VnLandlineRegex();

    /// <summary>
    /// Chuẩn hoá số điện thoại Việt Nam về dạng quốc gia bắt đầu bằng 0 (vd: 0912345678, 02903812345).
    /// Chấp nhận di động 10 số theo đầu số nhà mạng hiện hành (03, 05, 07, 08, 09) và máy bàn (02, 10–11 số).
    /// </summary>
    public static bool TryNormalizeVietnam(string? raw, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var typed = raw.Trim();
        if (typed.Any(c => !char.IsDigit(c) && c is not (' ' or '.' or '-' or '(' or ')' or '+')))
            return false;
        if (typed.IndexOf('+', 1) >= 0) return false;
        var digits = new string(typed.Where(char.IsDigit).ToArray());
        var national = typed.StartsWith('+') && digits.StartsWith("84") ? "0" + digits[2..]
            : digits.StartsWith("84") && digits.Length is 11 or 12 ? "0" + digits[2..]
            : digits.StartsWith('0') ? digits
            : null;
        if (national is null || (!VnMobileRegex().IsMatch(national) && !VnLandlineRegex().IsMatch(national)))
            return false;
        normalized = national;
        return true;
    }

    /// <summary>
    /// Mọi cách viết thường gặp của cùng một số, để so trùng với dữ liệu đã lưu theo cách người dùng gõ.
    /// Số không nhận ra được dạng Việt Nam thì chỉ trả về chính nó.
    /// </summary>
    public static IReadOnlyList<string> Variants(string phone)
    {
        var typed = phone.Trim();
        var digits = new string(typed.Where(char.IsDigit).ToArray());
        var national = typed.StartsWith('+') && digits.StartsWith("84") ? "0" + digits[2..]
            : digits.StartsWith("84") && digits.Length is 11 or 12 ? "0" + digits[2..]
            : digits.StartsWith('0') ? digits
            : null;
        if (national is null || national.Length < 9) return [typed];
        return new[] { typed, national, "+84" + national[1..], "84" + national[1..] }.Distinct().ToList();
    }
}
