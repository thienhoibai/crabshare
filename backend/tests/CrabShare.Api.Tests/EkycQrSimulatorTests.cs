using CrabShare.Api.Common;
using CrabShare.Api.Infrastructure.Ekyc;
using SkiaSharp;
using ZXing;
using ZXing.QrCode;

namespace CrabShare.Api.Tests;

/// <summary>eKYC giả lập đọc mã QR trên CCCD gắn chip: ảnh có QR hợp lệ thì đạt và trả họ tên trên thẻ; không có QR thì không đạt.</summary>
public sealed class EkycQrSimulatorTests
{
    private const string SampleQr = "079099001234|025123456|Nguyễn Văn An|01021999|Nam|12 Lê Lợi, Phường Bến Nghé, Quận 1, TP Hồ Chí Minh|15082021";

    /// <summary>Ảnh giống ảnh chụp: nền xám nhạt, mã QR nhỏ ở góc trên bên phải.</summary>
    internal static MemoryStream CardPhoto(string? qr, int width = 1600, int height = 1000, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xE8, 0xEC, 0xE9));
        using var text = new SKPaint { Color = new SKColor(0x30, 0x30, 0x30) };
        canvas.DrawRect(80, 300, 900, 40, text);
        canvas.DrawRect(80, 380, 700, 40, text);
        if (qr is not null)
        {
            var writer = new BarcodeWriterPixelData
            {
                Format = BarcodeFormat.QR_CODE,
                Options = new QrCodeEncodingOptions { Width = 300, Height = 300, Margin = 2, CharacterSet = "UTF-8" },
            };
            var data = writer.Write(qr);
            using var qrBitmap = new SKBitmap(new SKImageInfo(data.Width, data.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            System.Runtime.InteropServices.Marshal.Copy(data.Pixels, 0, qrBitmap.GetPixels(), data.Pixels.Length);
            canvas.DrawBitmap(qrBitmap, width - data.Width - 80, 80);
        }
        using var image = surface.Snapshot();
        using var encoded = image.Encode(format, 90);
        return new MemoryStream(encoded.ToArray());
    }

    [Fact]
    public async Task Card_photo_with_qr_passes_and_returns_the_name_on_card()
    {
        var provider = new QrCccdEkycProvider();
        await using var front = CardPhoto(SampleQr);
        await using var back = CardPhoto(null);
        await using var selfie = CardPhoto(null, 600, 800);

        var result = await provider.VerifyAsync(front, back, selfie, "NGUYEN VAN AN", CancellationToken.None);

        Assert.True(result.Passed, result.FailureReason);
        Assert.Equal("Nguyễn Văn An", result.FullNameOnCard);
        Assert.Matches(@"^SIM-QR-1234-[0-9a-f]{8}$", result.ProviderReference);
        Assert.DoesNotContain("079099001234", result.ProviderReference);
        Assert.Equal("079099001234", result.IdNumber);
        Assert.True(LegalNames.Match("NGUYEN VAN AN", result.FullNameOnCard!));
    }

    /// <summary>Lỡ ghi cả kết quả vào log thì số CCCD và họ tên cũng không lộ.</summary>
    [Fact]
    public void Printing_a_result_or_a_card_shows_no_personal_data()
    {
        var card = CccdQr.Parse(SampleQr)!;
        var printed = $"{new EkycResult(true, "SIM-QR-1234-abcdef01", card.FullName, null, card.IdNumber)} {card}";
        Assert.Contains("SIM-QR-1234-abcdef01", printed);
        foreach (var personal in new[] { card.IdNumber, card.OldIdNumber!, card.FullName, card.Address! })
            Assert.DoesNotContain(personal, printed);
    }

    [Fact]
    public async Task Fake_provider_returns_a_new_12_digit_number_each_time()
    {
        var numbers = new HashSet<string>();
        for (var i = 0; i < 20; i++)
        {
            var result = await new FakeEkycProvider().VerifyAsync(Stream.Null, Stream.Null, Stream.Null, "Nguyễn Văn An", CancellationToken.None);
            Assert.Matches(@"\A079[0-9]{9}\z", result.IdNumber);
            Assert.DoesNotContain(result.IdNumber!, result.ProviderReference);
            numbers.Add(result.IdNumber!);
        }
        Assert.Equal(20, numbers.Count);
    }

    [Fact]
    public async Task Qr_on_the_back_side_is_also_read()
    {
        await using var front = CardPhoto(null);
        await using var back = CardPhoto(SampleQr, format: SKEncodedImageFormat.Png);
        await using var selfie = CardPhoto(null, 600, 800);
        var result = await new QrCccdEkycProvider().VerifyAsync(front, back, selfie, "Nguyễn Văn An", CancellationToken.None);
        Assert.True(result.Passed, result.FailureReason);
    }

    [Fact]
    public async Task Photo_without_qr_fails_with_a_retake_hint()
    {
        await using var front = CardPhoto(null);
        await using var back = CardPhoto(null);
        await using var selfie = CardPhoto(null, 600, 800);
        var result = await new QrCccdEkycProvider().VerifyAsync(front, back, selfie, "Nguyễn Văn An", CancellationToken.None);
        Assert.False(result.Passed);
        Assert.Null(result.FullNameOnCard);
        Assert.Null(result.IdNumber);
        Assert.Contains("Không đọc được mã QR", result.FailureReason);
        Assert.StartsWith("SIM-QR-0000-", result.ProviderReference);
    }

    [Fact]
    public async Task Qr_that_is_not_a_cccd_fails()
    {
        await using var front = CardPhoto("https://example.com/not-an-id");
        await using var back = CardPhoto(null);
        await using var selfie = CardPhoto(null, 600, 800);
        var result = await new QrCccdEkycProvider().VerifyAsync(front, back, selfie, "Nguyễn Văn An", CancellationToken.None);
        Assert.False(result.Passed);
        Assert.Contains("không đúng định dạng", result.FailureReason);
    }

    [Theory]
    [InlineData(SampleQr, "079099001234", "Nguyễn Văn An")]
    [InlineData("001203004567||Trần  Thị   Bình|31122003|Nữ|Hà Nội|01072024", "001203004567", "Trần Thị Bình")]
    public void Parse_reads_id_and_name(string qr, string id, string name)
    {
        var card = CccdQr.Parse(qr);
        Assert.NotNull(card);
        Assert.Equal(id, card.IdNumber);
        Assert.Equal(name, card.FullName);
    }

    [Theory]
    [InlineData("12345|x|Nguyễn Văn An")]
    [InlineData("999099001234|x|Nguyễn Văn An")]
    [InlineData("079099001234")]
    [InlineData("079099001234|025123456| ")]
    public void Parse_rejects_bad_content(string qr) => Assert.Null(CccdQr.Parse(qr));
}
