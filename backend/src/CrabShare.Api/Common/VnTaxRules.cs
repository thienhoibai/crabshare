using System.Text.RegularExpressions;

namespace CrabShare.Api.Common;

/// <summary>Quy tắc mã số thuế Việt Nam 2026 (Luật 108/2025/QH15 Điều 11, Thông tư 90/2026/TT-BTC).</summary>
public static class VnTaxRules
{
    private static readonly Regex TenDigitTaxRegex = new(@"\A[0-9]{10}\z", RegexOptions.Compiled);
    private static readonly Regex TwelveDigitPersonalTaxRegex = new(@"\A[0-9]{12}\z", RegexOptions.Compiled);

    private static readonly Regex HouseholdRegRegex = new(@"\A(?:[0-9]{10}|[0-9]{2}[A-Z]8[0-9]{6})\z", RegexOptions.Compiled);

    /// <summary>Mã số thuế doanh nghiệp gồm đúng 10 chữ số (trùng MSDN).</summary>
    public static bool Is10DigitTaxId(string? value)
        => value is not null && TenDigitTaxRegex.IsMatch(value.Trim());

    /// <summary>Số định danh cá nhân / CCCD 12 chữ số dùng làm mã số thuế cá nhân và hộ kinh doanh.</summary>
    public static bool Is12DigitPersonalTaxId(string? value)
        => value is not null && TwelveDigitPersonalTaxRegex.IsMatch(value.Trim());

    /// <summary>Số trên giấy chứng nhận hộ kinh doanh: bỏ khoảng trắng, chữ cái viết hoa.</summary>
    public static string? NormalizeHouseholdRegNo(string? value)
        => NormalizeBlankToNull(value)?.Replace(" ", "").ToUpperInvariant();

    /// <summary>
    /// Ba dạng còn lưu hành: 12 chữ số (giấy từ 1/7/2025, trùng số định danh chủ hộ), 10 chữ số (mã số thuế hộ cũ),
    /// hoặc 2 số tỉnh + 1 chữ cái huyện + "8" + 6 số thứ tự (ví dụ 61A8000214).
    /// Chưa đối chiếu nguyên văn Điều 91 Nghị định 168/2025/NĐ-CP nên nhận cả ba. Bản web: vnBusinessReg.ts.
    /// </summary>
    public static bool IsHouseholdRegNo(string regNo, string taxCode)
        => Is12DigitPersonalTaxId(regNo) ? regNo == taxCode : HouseholdRegRegex.IsMatch(regNo);

    public static string? NormalizeBlankToNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
