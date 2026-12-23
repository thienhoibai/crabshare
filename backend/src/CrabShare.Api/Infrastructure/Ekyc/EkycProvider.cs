using System.Security.Cryptography;

namespace CrabShare.Api.Infrastructure.Ekyc;

/// <summary>
/// eKYC thương mại (TL-06): đọc CCCD và so khớp khuôn mặt. Chỉ lưu KẾT QUẢ (đạt/không, mã tham chiếu),
/// không lưu ảnh CCCD hay ảnh khuôn mặt.
/// </summary>
public interface IEkycProvider
{
    Task<EkycResult> VerifyAsync(Stream idCardFront, Stream idCardBack, Stream selfie, string expectedName, CancellationToken ct);
}

/// <param name="IdNumber">Số CCCD 12 chữ số trên thẻ. Chỉ dùng trong bộ nhớ lúc xử lý, không lưu và không ghi log.</param>
public sealed record EkycResult(bool Passed, string ProviderReference, string? FullNameOnCard, string? FailureReason, string? IdNumber = null)
{
    /// <summary>ToString tự sinh của record in mọi trường; bản này bỏ số CCCD và họ tên để lỡ ghi log cũng không lộ.</summary>
    public override string ToString() => $"{nameof(EkycResult)} {{ Passed = {Passed}, ProviderReference = {ProviderReference} }}";
}

/// <summary>
/// Bản giả lập: luôn trả về đạt, kèm một số CCCD giả ngẫu nhiên vì không biết tài khoản nào đang gọi và không đọc ảnh.
/// Thay bằng class gọi nhà cung cấp eKYC khi có API key dùng thử.
/// </summary>
public sealed class FakeEkycProvider : IEkycProvider
{
    public Task<EkycResult> VerifyAsync(Stream idCardFront, Stream idCardBack, Stream selfie, string expectedName, CancellationToken ct) =>
        Task.FromResult(new EkycResult(true, $"FAKE-EKYC-{Guid.NewGuid():N}"[..20], expectedName, null,
            $"079{RandomNumberGenerator.GetInt32(1_000_000_000):D9}"));
}
