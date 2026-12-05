using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace CrabShare.Api.Infrastructure.Signing;

/// <summary>Chọn bộ ký hợp đồng: <c>TestCa</c> (ký số thật bằng CA kiểm thử, mặc định) hoặc <c>Fake</c> (chỉ nối dòng chú thích).</summary>
public sealed class SigningOptions
{
    public const string Section = "Signing";
    public const string TestCaProvider = "TestCa";
    public const string FakeProvider = "Fake";
    public string Provider { get; set; } = TestCaProvider;
}

/// <summary>
/// Ký số giả lập chạy hoàn toàn trong hệ thống, thay cho dịch vụ ký từ xa (Viettel-CA, VNPT SmartCA) khi chưa có tài khoản tích hợp.
/// Giống dịch vụ thật ở mọi bước kỹ thuật: mỗi người ký có chứng thư số riêng (RSA 2048, khoá chỉ nằm trong bộ nhớ) do
/// "CrabShare Test CA" cấp; chữ ký CMS/PKCS#7 tách rời (SHA-256) được nhúng vào PDF theo kiểu nối đuôi nên chữ ký trước vẫn kiểm được.
/// Khác dịch vụ thật: CA không nằm trong danh sách tin cậy của Bộ TT&amp;TT nên chữ ký không có giá trị pháp lý; CA sinh lại mỗi lần
/// khởi động (chữ ký cũ vẫn kiểm được vì chứng thư được nhúng trong file).
/// </summary>
public sealed class TestCaSigningService : IDigitalSigningService, IDisposable
{
    public const string CaCommonName = "CrabShare Test CA (giả lập)";
    private readonly TimeProvider clock;
    private readonly RSA caKey = RSA.Create(2048);
    private readonly X509Certificate2 caCert;
    private readonly ConcurrentDictionary<string, Lazy<(X509Certificate2 Cert, RSA Key)>> signers = new();

    public TestCaSigningService(TimeProvider clock)
    {
        this.clock = clock;
        var now = clock.GetUtcNow();
        var name = new X500DistinguishedNameBuilder();
        name.AddCountryOrRegion("VN");
        name.AddOrganizationName("CrabShare (môi trường giả lập)");
        name.AddOrganizationalUnitName("Chứng thư kiểm thử, không có giá trị pháp lý");
        name.AddCommonName(CaCommonName);
        var request = new CertificateRequest(name.Build(), caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        caCert = request.CreateSelfSigned(now.AddYears(-1), now.AddYears(10));
    }

    /// <summary>Chứng thư gốc của CA kiểm thử (để kiểm chữ ký hoặc cài làm tin cậy trên máy demo).</summary>
    public X509Certificate2 CaCertificate => caCert;

    public Task<SignedDocument> SignAsync(byte[] pdf, string signerName, string signerRole, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var signedAt = clock.GetUtcNow();
        var (cert, key) = signers.GetOrAdd($"{signerRole}|{signerName}", _ => new(() => Issue(signerName, signerRole, signedAt))).Value;
        var investor = signerRole == "Investor";
        var look = new PdfIncrementalSigner.Appearance(
            investor ? "CrabShare.BenB.NhaDauTu" : "CrabShare.BenA.NguoiNuoi",
            investor ? "Ben B - Nha dau tu" : "Ben A - Nguoi nuoi",
            signerName, signedAt, RightSide: investor);
        var reason = investor ? "Nhà đầu tư ký hợp đồng góp vốn" : "Chủ hộ nuôi ký hợp đồng góp vốn";
        var signed = PdfIncrementalSigner.Sign(pdf, look, signerName, reason, data => Cms(data, cert, key, signedAt));
        var hash = Convert.ToHexStringLower(SHA256.HashData(signed));
        return Task.FromResult(new SignedDocument(signed, hash, signedAt, $"SIM-CA-{signerRole}-{cert.SerialNumber}"));
    }

    private (X509Certificate2, RSA) Issue(string signerName, string signerRole, DateTimeOffset now)
    {
        var key = RSA.Create(2048);
        var name = new X500DistinguishedNameBuilder();
        name.AddCountryOrRegion("VN");
        name.AddOrganizationName("CrabShare (môi trường giả lập)");
        name.AddOrganizationalUnitName(signerRole == "Investor" ? "Nhà đầu tư" : "Chủ hộ nuôi");
        name.AddCommonName(signerName);
        var request = new CertificateRequest(name.Build(), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.4.1.311.10.3.12"), new Oid("1.3.6.1.5.5.7.3.4")], false)); // Document Signing, Email Protection
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(caCert, true, false));
        var serial = RandomNumberGenerator.GetBytes(12);
        serial[0] &= 0x7F;
        var cert = request.Create(caCert.SubjectName, X509SignatureGenerator.CreateForRSA(caKey, RSASignaturePadding.Pkcs1),
            now.AddYears(-1), now.AddYears(5), serial);
        return (cert, key);
    }

    private byte[] Cms(byte[] data, X509Certificate2 cert, RSA key, DateTimeOffset signedAt)
    {
        var cms = new SignedCms(new ContentInfo(data), detached: true);
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, cert, key)
        {
            DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"), // SHA-256
            IncludeOption = X509IncludeOption.EndCertOnly,
        };
        signer.Certificates.Add(caCert);
        signer.SignedAttributes.Add(new Pkcs9SigningTime(signedAt.UtcDateTime));
        cms.ComputeSignature(signer, silent: true);
        return cms.Encode();
    }

    public void Dispose()
    {
        foreach (var lazy in signers.Values.Where(l => l.IsValueCreated))
        {
            lazy.Value.Key.Dispose();
            lazy.Value.Cert.Dispose();
        }
        caCert.Dispose();
        caKey.Dispose();
    }
}
