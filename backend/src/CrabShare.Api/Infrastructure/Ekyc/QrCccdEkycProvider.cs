using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SkiaSharp;
using ZXing;
using ZXing.Common;

namespace CrabShare.Api.Infrastructure.Ekyc;

/// <summary>Chọn bộ eKYC: <c>Fake</c> (luôn đạt, mặc định) hoặc <c>QrCccd</c> (giả lập: đọc mã QR trên CCCD gắn chip).</summary>
public sealed class EkycOptions
{
    public const string Section = "Ekyc";
    public const string FakeProvider = "Fake";
    public const string QrCccdProvider = "QrCccd";
    public string Provider { get; set; } = FakeProvider;
}

/// <summary>
/// eKYC giả lập chạy trong hệ thống, thay cho nhà cung cấp eKYC thương mại khi chưa có API key: đọc mã QR in trên căn cước công dân gắn
/// chip (chuỗi "số CCCD|số CMND cũ|họ tên|ngày sinh|giới tính|địa chỉ|ngày cấp"), kiểm số CCCD 12 chữ số, rồi trả họ tên trên
/// thẻ để <c>AccountService</c> đối chiếu tên pháp lý trong hồ sơ và số CCCD để chống trùng tài khoản. Không so khớp khuôn mặt với ảnh chân dung (bước này của nhà cung cấp
/// thật); không lưu ảnh, không lưu số CCCD đầy đủ (mã tham chiếu chỉ giữ 4 số cuối).
/// </summary>
public sealed class QrCccdEkycProvider : IEkycProvider
{
    private const int MaxSide = 1800;

    public async Task<EkycResult> VerifyAsync(Stream idCardFront, Stream idCardBack, Stream selfie, string expectedName, CancellationToken ct)
    {
        var text = await ReadQrAsync(idCardFront, ct) ?? await ReadQrAsync(idCardBack, ct);
        if (text is null)
            return Fail(null, "Không đọc được mã QR trên CCCD. Chụp lại mặt có mã QR thật rõ, đủ sáng, không bị lóa.");
        var card = CccdQr.Parse(text);
        if (card is null)
            return Fail(null, "Mã QR không đúng định dạng căn cước công dân gắn chip.");
        return new EkycResult(true, Reference(card), card.FullName, null, card.IdNumber);
    }

    private static EkycResult Fail(CccdQr? card, string reason) => new(false, Reference(card), null, reason);

    private static string Reference(CccdQr? card) =>
        $"SIM-QR-{(card is null ? "0000" : card.IdNumber[^4..])}-{RandomNumberGenerator.GetHexString(8, lowercase: true)}";

    /// <summary>Đọc mã QR từ ảnh (JPEG/PNG/WebP). Ảnh lớn thử thêm một bản thu nhỏ; không đọc được thì trả null.</summary>
    public static async Task<string?> ReadQrAsync(Stream image, CancellationToken ct)
    {
        if (image.CanSeek) image.Position = 0;
        using var buffer = new MemoryStream();
        await image.CopyToAsync(buffer, ct);
        using var bitmap = SKBitmap.Decode(buffer.ToArray());
        if (bitmap is null) return null;
        if (Decode(bitmap) is { } text) return text;
        var side = Math.Max(bitmap.Width, bitmap.Height);
        if (side <= MaxSide) return null;
        var scale = (float)MaxSide / side;
        using var smaller = bitmap.Resize(new SKImageInfo((int)(bitmap.Width * scale), (int)(bitmap.Height * scale)),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return smaller is null ? null : Decode(smaller);
    }

    private static string? Decode(SKBitmap bitmap)
    {
        using var gray = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Gray8, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(gray))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(bitmap, 0, 0);
        }
        var pixels = new byte[gray.Width * gray.Height];
        var span = gray.GetPixelSpan();
        for (var y = 0; y < gray.Height; y++)
            span.Slice(y * gray.RowBytes, gray.Width).CopyTo(pixels.AsSpan(y * gray.Width));
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true, TryInverted = true, CharacterSet = "UTF-8",
                PossibleFormats = [BarcodeFormat.QR_CODE],
            },
        };
        return reader.Decode(new RGBLuminanceSource(pixels, gray.Width, gray.Height, RGBLuminanceSource.BitmapFormat.Gray8))?.Text;
    }
}

/// <summary>Nội dung mã QR trên căn cước công dân gắn chip, các trường cách nhau bởi '|'.</summary>
public sealed partial record CccdQr(string IdNumber, string? OldIdNumber, string FullName, DateOnly? BirthDate, string? Gender,
    string? Address, DateOnly? IssueDate)
{
    /// <summary>Không in thông tin trên thẻ: ToString tự sinh của record in cả số CCCD.</summary>
    public override string ToString() => nameof(CccdQr);

    public static CccdQr? Parse(string text)
    {
        var parts = text.Trim().Split('|');
        if (parts.Length < 3) return null;
        var id = parts[0].Trim();
        if (!IdPattern().IsMatch(id)) return null;
        var province = int.Parse(id[..3], CultureInfo.InvariantCulture);
        if (province is < 1 or > 96) return null;
        var name = string.Join(' ', parts[2].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length < 2) return null;
        return new CccdQr(id, Field(parts, 1), name, Date(Field(parts, 3)), Field(parts, 4), Field(parts, 5), Date(Field(parts, 6)));
    }

    private static string? Field(string[] parts, int index) =>
        index < parts.Length && parts[index].Trim() is { Length: > 0 } value ? value : null;

    private static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value, "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    [GeneratedRegex(@"^\d{12}$")]
    private static partial Regex IdPattern();
}
