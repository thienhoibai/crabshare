using System.Security.Cryptography;
using System.Text;

namespace CrabShare.MockBank;

/// <summary>Mục "Bank" trong appsettings.json của ngân hàng giả lập.</summary>
public sealed class BankOptions
{
    public const string Section = "Bank";

    /// <summary>Địa chỉ API CrabShare để báo có và báo kết quả lệnh chi, ví dụ http://localhost:5233.</summary>
    public string CrabShareBaseUrl { get; set; } = "";

    /// <summary>Khoá HMAC-SHA256 dùng chung với CrabShare (Payments:WebhookSecret) cho cả hai chiều.</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>Đặt thì trang ngân hàng phải gửi kèm header X-Operator-Key. Để trống khi chạy trên máy.</summary>
    public string OperatorKey { get; set; } = "";

    /// <summary>File JSON lưu sổ của ngân hàng. Để trống thì chỉ giữ trong bộ nhớ.</summary>
    public string DataFile { get; set; } = "";

    public bool AutoPay { get; set; } = true;
    public int AutoPayDelaySeconds { get; set; } = 5;
    public bool AutoPayout { get; set; } = true;
    public int AutoPayoutDelaySeconds { get; set; } = 3;

    /// <summary>Vòng chạy nền (tự chuyển, tự chi, gửi webhook). Test tắt đi để tự gọi từng bước.</summary>
    public bool BackgroundLoop { get; set; } = true;
}

/// <summary>Cấu hình đổi được ngay trên trang ngân hàng.</summary>
public sealed class BankSettings
{
    public bool AutoPay { get; set; } = true;
    public int AutoPayDelaySeconds { get; set; } = 5;
    public bool AutoPayout { get; set; } = true;
    public int AutoPayoutDelaySeconds { get; set; } = 3;

    /// <summary>Từ chối lệnh chi kế tiếp một lần (để diễn nhánh lệnh chi thất bại rồi gửi lại).</summary>
    public bool RejectNextPayout { get; set; }
}

/// <summary>Tài khoản riêng của một Lô tại ngân hàng. Mọi số tiền là số nguyên VND.</summary>
public sealed class BankAccount
{
    public string AccountNo { get; set; } = "";
    public string BatchCode { get; set; } = "";
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>Số dư lúc ngân hàng bắt đầu theo dõi tài khoản (tài khoản mở tại đây thì bằng 0).</summary>
    public long OpeningBalance { get; set; }

    /// <summary>Tài khoản đã có ở CrabShare từ trước khi nối ngân hàng giả.</summary>
    public bool Adopted { get; set; }

    /// <summary>False khi tài khoản được nhận tạm lúc có giao dịch, chưa được CrabShare báo số dư đầu.</summary>
    public bool OpeningKnown { get; set; } = true;
}

/// <summary>Một mã thu tiền (VietQR) mà CrabShare đăng ký: ngân hàng biết ai sẽ chuyển bao nhiêu, với nội dung gì.</summary>
public sealed class PaymentIntent
{
    public string ReferenceCode { get; set; } = "";
    public string AccountNo { get; set; } = "";
    public long Amount { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Pending, Paid, Expired.</summary>
    public string Status { get; set; } = "Pending";
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Thời điểm ngân hàng tự chuyển khoản thay người trả (khi bật tự động).</summary>
    public DateTimeOffset? PayAt { get; set; }
    public string? TxnId { get; set; }
}

public sealed class BankTransaction
{
    public string TxnId { get; set; } = "";
    public string AccountNo { get; set; } = "";

    /// <summary>In (tiền vào tài khoản Lô) hoặc Out (tiền ra).</summary>
    public string Direction { get; set; } = "In";
    public long Amount { get; set; }
    public string Content { get; set; } = "";
    public string Counterparty { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public string? PayoutId { get; set; }

    /// <summary>Mã giao dịch ở cổng thu bên ngoài (ví dụ VNP14226112) khi tiền về qua cổng đó; dùng chống ghi có hai lần.</summary>
    public string? ExternalRef { get; set; }
}

/// <summary>Lệnh chi CrabShare gửi sang: giải ngân theo mốc, chi trả quyết toán, hoàn tiền, phí.</summary>
public sealed class PayoutOrder
{
    public string PayoutId { get; set; } = "";

    /// <summary>Mã tham chiếu của CrabShare (CHI00000012), cũng là khoá chống gửi trùng.</summary>
    public string Reference { get; set; } = "";

    /// <summary>Dấu lần gửi do CrabShare đặt; gửi kèm lại trong kết quả để CrabShare bỏ qua kết quả của lần gửi cũ.</summary>
    public long? Attempt { get; set; }
    public string FromAccountNo { get; set; } = "";
    public string ToBankCode { get; set; } = "";
    public string ToAccountNo { get; set; } = "";
    public string ToAccountName { get; set; } = "";
    public long Amount { get; set; }

    /// <summary>Pending, Succeeded, Failed.</summary>
    public string Status { get; set; } = "Pending";
    public string? Error { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Thời điểm ngân hàng tự thực hiện (khi bật tự động).</summary>
    public DateTimeOffset? ExecuteAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? TxnId { get; set; }
}

/// <summary>Một lần báo về CrabShare (webhook), giữ lại để gửi lại khi lỗi và để xem nhật ký.</summary>
public sealed class WebhookDelivery
{
    public long Id { get; set; }

    /// <summary>payment (báo có) hoặc payout (kết quả lệnh chi).</summary>
    public string Kind { get; set; } = "payment";
    public string Path { get; set; } = "";
    public string Label { get; set; } = "";

    /// <summary>Thân JSON đúng từng byte đã ký.</summary>
    public string Body { get; set; } = "";

    /// <summary>Pending, Delivered, Rejected (CrabShare trả 4xx), GaveUp (hết số lần thử).</summary>
    public string Status { get; set; } = "Pending";
    public int Attempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public int? LastStatusCode { get; set; }
    public string? LastResponse { get; set; }
    public string? LastError { get; set; }
}

/// <summary>Toàn bộ sổ của ngân hàng giả, lưu thành một file JSON.</summary>
public sealed class BankState
{
    public BankSettings Settings { get; set; } = new();
    public List<BankAccount> Accounts { get; set; } = [];
    public List<PaymentIntent> Intents { get; set; } = [];
    public List<BankTransaction> Transactions { get; set; } = [];
    public List<PayoutOrder> Payouts { get; set; } = [];
    public List<WebhookDelivery> Deliveries { get; set; } = [];
    public long NextSeq { get; set; } = 1;
}

/// <summary>Chữ ký HMAC-SHA256 của thân request (hex chữ thường) ở header X-Signature, cùng cách tính với CrabShare.</summary>
public static class BankSignature
{
    public const string Header = "X-Signature";

    public static string Compute(string secret, string body)
        => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    public static bool Verify(string secret, string body, string? signature)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signature)) return false;
        var expected = Encoding.ASCII.GetBytes(Compute(secret, body));
        var actual = Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant());
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}

/// <summary>Lỗi nghiệp vụ của ngân hàng, trả về dạng { code, message } với mã HTTP tương ứng.</summary>
public sealed class BankException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}
