using System.Text.RegularExpressions;

namespace CrabShare.Api.Common;

/// <summary>Quy tắc mã số thuế Việt Nam 2026 (Luật 108/2025/QH15 Điều 11, Thông tư 90/2026/TT-BTC).</summary>
public static class VnTaxRules
{
    private static readonly Regex TenDigitTaxRegex = new(@"\A[0-9]{10}\z", RegexOptions.Compiled);
    private static readonly Regex TwelveDigitPersonalTaxRegex = new(@"\A[0-9]{12}\z", RegexOptions.Compiled);

    /// <summary>Mã số thuế doanh nghiệp gồm đúng 10 chữ số (trùng MSDN).</summary>
    public static bool Is10DigitTaxId(string? value)
        => value is not null && TenDigitTaxRegex.IsMatch(value.Trim());

    /// <summary>Số định danh cá nhân / CCCD 12 chữ số dùng làm mã số thuế cá nhân và hộ kinh doanh.</summary>
    public static bool Is12DigitPersonalTaxId(string? value)
        => value is not null && TwelveDigitPersonalTaxRegex.IsMatch(value.Trim());

    public static string? NormalizeBlankToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
