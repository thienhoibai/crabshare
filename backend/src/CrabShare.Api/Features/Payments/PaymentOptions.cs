namespace CrabShare.Api.Features.Payments;

/// <summary>Mục "Payments" trong appsettings.json.</summary>
public sealed class PaymentOptions
{
    public const string Section = "Payments";

    /// <summary>
    /// Khoá HMAC-SHA256 mà trung gian thanh toán dùng ký thân webhook (header X-Signature, hex chữ thường).
    /// Bản giả lập đặt trong appsettings.Development.json; khi có sandbox thật thì lấy từ biến môi trường / secret.
    /// Khi dùng ngân hàng giả lập (<see cref="Provider"/> = MockBank), CrabShare cũng ký các lệnh gửi sang bằng khoá này.
    /// </summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>
    /// Cổng thanh toán đang dùng. <c>Fake</c> (mặc định): bản giả lập nằm trong API, xác nhận ngay.
    /// <c>MockBank</c>: ngân hàng giả lập chạy riêng bên ngoài (backend/tools/CrabShare.MockBank), nói chuyện qua HTTP và webhook.
    /// </summary>
    public string Provider { get; set; } = FakeProvider;

    public MockBankOptions MockBank { get; set; } = new();

    public const string FakeProvider = "Fake";
    public const string MockBankProvider = "MockBank";

    public bool UsesMockBank => string.Equals(Provider, MockBankProvider, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Mục "Payments:MockBank": địa chỉ ngân hàng giả lập bên ngoài.</summary>
public sealed class MockBankOptions
{
    /// <summary>Ví dụ http://localhost:5290.</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>Thời gian chờ mỗi lần gọi sang ngân hàng.</summary>
    public int TimeoutSeconds { get; set; } = 8;

    /// <summary>Định kỳ báo cho ngân hàng các tài khoản Lô đã có từ trước kèm số dư theo đối soát.</summary>
    public bool SyncAccounts { get; set; } = true;

    /// <summary>
    /// Đăng ký từng mã thu tiền với ngân hàng giả để nó tự "chuyển khoản" thay người trả. Mặc định tắt: tiền vào Lô đi qua
    /// Cổng thanh toán VNPAY như thật, ngân hàng giả chỉ lo tiền ra (lệnh chi, hoàn tiền, giải ngân). Chỉ bật khi cần diễn không có VNPAY.
    /// </summary>
    public bool RegisterPaymentIntents { get; set; }
}
