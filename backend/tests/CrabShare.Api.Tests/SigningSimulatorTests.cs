using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Infrastructure.Signing;

namespace CrabShare.Api.Tests;

/// <summary>Ký số giả lập (CA kiểm thử): hai chữ ký nối đuôi trên cùng PDF hợp đồng, chữ ký nào cũng kiểm được bằng CMS.</summary>
public sealed class SigningSimulatorTests
{
    private static byte[] ContractPdf(string body = "# Hợp đồng\n\nNội dung mẫu có dấu tiếng Việt.") =>
        new ContractPdfRenderer().Render(new ContractDocument("HD20261205-000001", "v1", new string('a', 64), new DateTimeOffset(2026, 12, 5, 2, 0, 0, TimeSpan.Zero),
            "Hộ nuôi Long Bình", "Nguyễn Văn An", body));

    private sealed record Signature(int[] Range, SignedCms Cms, string Field);

    private static List<Signature> Signatures(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var list = new List<Signature>();
        foreach (Match m in Regex.Matches(text, @"/ByteRange \[(\d+) (\d+) (\d+) (\d+)\s*\]"))
        {
            var r = Enumerable.Range(1, 4).Select(i => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture)).ToArray();
            byte[] signedPart = [.. pdf.AsSpan(r[0], r[1]), .. pdf.AsSpan(r[2], r[3])];
            var hex = text.Substring(r[1] + 1, r[2] - r[1] - 2);
            var raw = Convert.FromHexString(hex);
            AsnDecoder.ReadEncodedValue(raw, AsnEncodingRules.BER, out _, out _, out var length);
            var cms = new SignedCms(new ContentInfo(signedPart), detached: true);
            cms.Decode(raw.AsSpan(0, length));
            var field = Regex.Matches(text, @"/T \((CrabShare\.[^)]*)\)").Select(x => x.Groups[1].Value).ElementAtOrDefault(list.Count) ?? "";
            list.Add(new Signature(r, cms, field));
        }
        return list;
    }

    [Fact]
    public async Task Two_signatures_both_verify_and_first_file_stays_a_prefix()
    {
        using var service = new TestCaSigningService(TimeProvider.System);
        var draft = ContractPdf();

        var operatorSigned = await service.SignAsync(draft, "Trần Thị Bình — Hộ nuôi Long Bình", "Operator", CancellationToken.None);
        var fullySigned = await service.SignAsync(operatorSigned.Pdf, "Nguyễn Văn An", "Investor", CancellationToken.None);

        Assert.True(operatorSigned.Pdf.AsSpan(0, draft.Length).SequenceEqual(draft));
        Assert.True(fullySigned.Pdf.AsSpan(0, operatorSigned.Pdf.Length).SequenceEqual(operatorSigned.Pdf));
        Assert.StartsWith("SIM-CA-Operator-", operatorSigned.ProviderReference);
        Assert.StartsWith("SIM-CA-Investor-", fullySigned.ProviderReference);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fullySigned.Pdf)), fullySigned.Sha256);

        var signatures = Signatures(fullySigned.Pdf);
        Assert.Equal(2, signatures.Count);
        // Chữ ký đầu chỉ phủ tới hết bản người nuôi ký; chữ ký sau phủ tới hết file
        Assert.Equal(operatorSigned.Pdf.Length, signatures[0].Range[2] + signatures[0].Range[3]);
        Assert.Equal(fullySigned.Pdf.Length, signatures[1].Range[2] + signatures[1].Range[3]);
        foreach (var signature in signatures)
        {
            signature.Cms.CheckSignature(verifySignatureOnly: true);
            var signer = signature.Cms.SignerInfos[0].Certificate!;
            Assert.Equal(service.CaCertificate.SubjectName.Name, signer.IssuerName.Name);
            Assert.Contains(signature.Cms.Certificates.Cast<X509Certificate2>(), c => c.Thumbprint == service.CaCertificate.Thumbprint);
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(service.CaCertificate);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            Assert.True(chain.Build(signer), string.Join("; ", chain.ChainStatus.Select(s => s.StatusInformation)));
        }
        Assert.Contains("Trần Thị Bình", signatures[0].Cms.SignerInfos[0].Certificate!.Subject);
        Assert.Contains("Nguyễn Văn An", signatures[1].Cms.SignerInfos[0].Certificate!.Subject);
        Assert.Equal(["CrabShare.BenA.NguoiNuoi", "CrabShare.BenB.NhaDauTu"], signatures.Select(s => s.Field));
    }

    [Fact]
    public async Task Investor_may_sign_first_and_the_farm_signature_still_lands_in_its_own_box()
    {
        using var service = new TestCaSigningService(TimeProvider.System);
        var draft = ContractPdf();

        var investorSigned = await service.SignAsync(draft, "Nguyễn Văn An", "Investor", CancellationToken.None);
        var fullySigned = await service.SignAsync(investorSigned.Pdf, "Trần Thị Bình — Hộ nuôi Long Bình", "Operator", CancellationToken.None);

        Assert.True(fullySigned.Pdf.AsSpan(0, investorSigned.Pdf.Length).SequenceEqual(investorSigned.Pdf));
        var signatures = Signatures(fullySigned.Pdf);
        Assert.Equal(2, signatures.Count);
        Assert.Equal(investorSigned.Pdf.Length, signatures[0].Range[2] + signatures[0].Range[3]);
        Assert.Equal(fullySigned.Pdf.Length, signatures[1].Range[2] + signatures[1].Range[3]);
        foreach (var signature in signatures) signature.Cms.CheckSignature(verifySignatureOnly: true);
        Assert.Contains("Nguyễn Văn An", signatures[0].Cms.SignerInfos[0].Certificate!.Subject);
        Assert.Contains("Trần Thị Bình", signatures[1].Cms.SignerInfos[0].Certificate!.Subject);
        Assert.Equal(["CrabShare.BenB.NhaDauTu", "CrabShare.BenA.NguoiNuoi"], signatures.Select(s => s.Field));
    }

    [Fact]
    public async Task Changing_one_byte_after_signing_breaks_the_signature()
    {
        using var service = new TestCaSigningService(TimeProvider.System);
        var signed = (await service.SignAsync(ContractPdf(), "Trần Thị Bình", "Operator", CancellationToken.None)).Pdf;
        var tampered = (byte[])signed.Clone();
        var at = Encoding.Latin1.GetString(tampered).IndexOf("Hộ nuôi", StringComparison.Ordinal);
        // Đổi một byte trong phần đầu file (thuộc vùng được ký)
        tampered[at > 0 ? at : 20] ^= 0x01;
        var signature = Signatures(tampered).Single();
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => signature.Cms.CheckSignature(true));
    }

    [Fact]
    public async Task Multi_page_contract_and_old_fake_stamp_still_sign()
    {
        var body = "# Hợp đồng dài\n\n" + string.Join("\n\n", Enumerable.Range(1, 120).Select(i => $"Điều {i}. Nội dung khá dài để tràn sang trang sau."));
        var pdf = ContractPdf(body);
        // Bản đã ký kiểu cũ (dòng chú thích nối đuôi) vẫn ký tiếp được
        var legacy = (await new FakeSigningService(TimeProvider.System).SignAsync(pdf, "Trần Thị Bình", "Operator", CancellationToken.None)).Pdf;
        using var service = new TestCaSigningService(TimeProvider.System);
        var signed = await service.SignAsync(legacy, "Nguyễn Văn An", "Investor", CancellationToken.None);
        var signature = Signatures(signed.Pdf).Single();
        signature.Cms.CheckSignature(true);
        Assert.Matches(@"/Count [2-9]", Encoding.Latin1.GetString(pdf));
    }

    [Fact]
    public void Ascii_strips_vietnamese_marks_for_the_stamp() =>
        Assert.Equal("Tran Thi Binh - Ho nuoi Dong Thap", PdfIncrementalSigner.Ascii("Trần Thị Bình — Hộ nuôi Đồng Tháp"));
}
