namespace CrabShare.Api.Infrastructure.Payments;

/// <summary>
/// Cổng thanh toán của tổ chức trung gian (TL-02, TL-10). Mỗi lô có một tài khoản ảo; tiền góp vốn
/// và tiền hàng đều chuyển vào tài khoản của lô bằng VietQR động. Nền tảng không giữ tiền.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>
    /// Tạo yêu cầu thu tiền VietQR động cho một nghĩa vụ (khoản góp, đơn hàng, cọc bao tiêu). Gọi lại với cùng tham số
    /// phải trả cùng nội dung QR: màn hình tải lại sẽ hỏi lại thay vì lưu chuỗi QR trong CSDL.
    /// </summary>
    Task<VietQrPayment> CreateVietQrAsync(VietQrRequest request, CancellationToken ct);

    /// <summary>Gửi lệnh chi từ tài khoản của lô (giải ngân, chi trả quyết toán, hoàn tiền).</summary>
    Task<PayoutResult> SendPayoutAsync(PayoutRequest request, CancellationToken ct);
}

/// <param name="ReferenceCode">Mã đối chiếu tối đa 13 ký tự, không dấu (TL-10), nằm trong nội dung chuyển khoản.</param>
public sealed record VietQrRequest(string BatchAccountNo, decimal Amount, string ReferenceCode, DateTimeOffset ExpiresAt);

/// <param name="QrContent">Chuỗi nội dung QR; web và app tự vẽ ảnh QR từ chuỗi này.</param>
public sealed record VietQrPayment(string ReferenceCode, string QrContent, decimal Amount, DateTimeOffset ExpiresAt);

/// <param name="Reference">Mã tham chiếu của lệnh chi, cũng là khoá chống gửi trùng ở phía trung gian.</param>
/// <param name="RequestedAt">Thời điểm gửi lần này (bằng <c>sent_at</c> của lệnh). Trung gian gửi kèm lại trong kết quả để nhận ra kết quả của lần gửi cũ.</param>
public sealed record PayoutRequest(string FromBatchAccountNo, string ToBankCode, string ToAccountNo, string ToAccountName, decimal Amount, string Reference,
    DateTimeOffset? RequestedAt = null);

/// <param name="Accepted">Trung gian nhận lệnh. Khi <paramref name="Pending"/> = false nghĩa là tiền đã chi xong.</param>
/// <param name="Pending">Trung gian đã nhận lệnh nhưng chưa chi: kết quả về sau qua webhook <c>/api/webhooks/payout-result</c>, lệnh ở trạng thái Sent.</param>
public sealed record PayoutResult(bool Accepted, string ProviderTransactionId, string? Error, bool Pending = false);

/// <summary>
/// Cổng thanh toán nằm ngoài API và tự giữ sổ riêng (ngân hàng giả lập): công cụ demo "giả lập đã chuyển khoản" phải nhờ chính
/// cổng đó chuyển tiền rồi báo có, để sổ hai bên khớp nhau.
/// </summary>
public interface IExternalPaymentSimulator
{
    /// <summary>Nhờ trung gian chuyển khoản ngay cho một mã đối chiếu; trả về thân trả lời của webhook báo có (JSON của WebhookResult).</summary>
    Task<string> PayNowAsync(string batchAccountNo, string referenceCode, long amount, CancellationToken ct);
}

/// <summary>
/// Cổng thanh toán nằm ngoài API và tự giữ sổ tài khoản của Lô (ngân hàng giả lập): khi tiền thu qua kênh khác (Cổng VNPAY) đã về
/// tài khoản của Lô thì báo cho nó ghi có, để sổ của nó đủ tiền cho các lệnh chi sau này. Gọi lại với cùng mã giao dịch không ghi hai lần.
/// </summary>
public interface IIncomingCreditSink
{
    Task RecordCreditAsync(string batchAccountNo, long amount, string providerTxnId, string content, DateTimeOffset occurredAt, CancellationToken ct);
}

public interface IBatchAccountProvisioner
{
    // Providers must be idempotent by batch code. The current sandbox has no external side effects.
    Task<(string ProviderName,string AccountNo)> OpenBatchAccountAsync(string batchCode,CancellationToken ct);
}

/// <summary>
/// Bản giả lập để dev và demo: không gọi ra ngoài. Tiền "về" khi gọi endpoint giả lập webhook
/// (sẽ làm trong Features/Payments). Thay bằng class gọi sandbox thật khi có tài khoản.
/// </summary>
public sealed class FakePaymentGateway : IPaymentGateway, IBatchAccountProvisioner
{
    public Task<(string ProviderName,string AccountNo)> OpenBatchAccountAsync(string batchCode,CancellationToken ct)
        => Task.FromResult(("Trung gian thanh toán (sandbox)","SBX"+batchCode.Replace("-","")));
    public Task<VietQrPayment> CreateVietQrAsync(VietQrRequest r, CancellationToken ct)
    {
        var content = $"VIETQR|SANDBOX|{r.BatchAccountNo}|{r.Amount:0}|{r.ReferenceCode}";
        return Task.FromResult(new VietQrPayment(r.ReferenceCode, content, r.Amount, r.ExpiresAt));
    }

    /// <summary>
    /// Idempotent theo <see cref="PayoutRequest.Reference"/> như trung gian thật (TL-10: khoá idempotency): gửi lại cùng mã tham chiếu
    /// (ví dụ EF chạy lại transaction khi kết nối chập chờn) nhận lại đúng mã giao dịch cũ, không sinh giao dịch thứ hai.
    /// </summary>
    public Task<PayoutResult> SendPayoutAsync(PayoutRequest r, CancellationToken ct) =>
        Task.FromResult(new PayoutResult(true, $"FAKE-OUT-{r.Reference}", null));
}
