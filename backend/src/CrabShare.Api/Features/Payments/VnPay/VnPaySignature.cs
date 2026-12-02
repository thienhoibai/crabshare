using System.Security.Cryptography;
using System.Text;

namespace CrabShare.Api.Features.Payments.VnPay;

/// <summary>
/// Chữ ký của Cổng thanh toán VNPAY (API PAY 2.1.0): các tham số <c>vnp_*</c> sắp tăng dần theo tên, mỗi cặp viết
/// <c>urlencode(tên)=urlencode(giá trị)</c> nối bằng <c>&amp;</c>, rồi HMAC-SHA512 với Secret Key, ra hex chữ thường.
/// Cách mã hoá khớp <c>urlencode</c> của PHP trong code mẫu của VNPAY: chữ, số và <c>- _ .</c> giữ nguyên, khoảng trắng thành <c>+</c>,
/// còn lại thành <c>%XX</c> chữ hoa theo UTF-8.
/// </summary>
public static class VnPaySignature
{
    public const string HashParam = "vnp_SecureHash";
    public const string HashTypeParam = "vnp_SecureHashType";

    public static string Encode(string value)
    {
        var text = new StringBuilder(value.Length + 16);
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            var c = (char)b;
            if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.') text.Append(c);
            else if (c == ' ') text.Append('+');
            else text.Append('%').Append(b.ToString("X2"));
        }
        return text.ToString();
    }

    /// <summary>Chuỗi dữ liệu để ký, cũng là phần query của URL thanh toán (chưa gồm vnp_SecureHash). Bỏ tham số rỗng như code mẫu.</summary>
    public static string BuildData(IEnumerable<KeyValuePair<string, string>> parameters)
        => string.Join('&', parameters
            .Where(p => !string.IsNullOrEmpty(p.Value) && p.Key != HashParam && p.Key != HashTypeParam)
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{Encode(p.Key)}={Encode(p.Value)}"));

    public static string Sign(string secret, string data)
        => Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(data))).ToLowerInvariant();

    /// <summary>
    /// Kiểm chữ ký của kết quả VNPAY gửi về (IPN hoặc trang trả về): chỉ lấy các tham số <c>vnp_*</c>, so sánh thời gian cố định.
    /// </summary>
    public static bool Verify(string secret, IEnumerable<KeyValuePair<string, string>> query)
    {
        if (string.IsNullOrWhiteSpace(secret)) return false;
        var vnp = query.Where(p => p.Key.StartsWith("vnp_", StringComparison.Ordinal)).ToList();
        var given = vnp.FirstOrDefault(p => p.Key == HashParam).Value;
        if (string.IsNullOrWhiteSpace(given)) return false;
        var expected = Encoding.ASCII.GetBytes(Sign(secret, BuildData(vnp)));
        var actual = Encoding.ASCII.GetBytes(given.Trim().ToLowerInvariant());
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
