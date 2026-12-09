using System.ComponentModel.DataAnnotations;

namespace CrabShare.Api.Features.Accounts;

public static class VnBanks
{
    public static readonly IReadOnlySet<string> SupportedBankCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "VCB", "BIDV", "CTG", "ICB", "VBA", "AGRIBANK", "TCB", "MB", "MBBANK",
        "ACB", "VPB", "TPB", "STB", "HDB", "VIB", "SHB", "OCB", "MSB", "LPB",
        "SEAB", "EIB", "NAB", "BAB", "ABB", "VAB", "BVB", "KLB", "PGB", "SCB",
        "NCB", "CAKE", "UBANK", "TIMO",
    };

    public static bool IsSupported(string? code)
        => !string.IsNullOrWhiteSpace(code) && SupportedBankCodes.Contains(code.Trim());
}

public sealed class PayoutAccountRequest : IValidatableObject
{
    [Required, StringLength(20), RegularExpression(@"^[A-Za-z0-9_-]+$", ErrorMessage = "Mã ngân hàng chỉ gồm chữ, số, dấu gạch ngang hoặc gạch dưới.")]
    public string BankCode { get; set; } = "";
    [Required, StringLength(30), RegularExpression(@"^[0-9]{4,30}$", ErrorMessage = "Số tài khoản cần từ 4 đến 30 chữ số.")]
    public string AccountNo { get; set; } = "";
    [Required, StringLength(150)]
    public string AccountHolderName { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(BankCode) && !VnBanks.IsSupported(BankCode))
            yield return new ValidationResult("Mã ngân hàng không thuộc danh sách ngân hàng hỗ trợ (NAPAS/VietQR).", [nameof(BankCode)]);
    }
}

public sealed record PayoutAccountResponse(long PayoutAccountId, string BankCode, string AccountNo,
    string AccountHolderName, string NameMatchStatus, string Status, DateTimeOffset UpdatedAt);

public sealed record PayoutProfileResponse(string OwnerType, string ExpectedHolderName, PayoutAccountResponse? Account,
    bool RecipientVerified = true, string VerificationMethod = "Ekyc");

public sealed class AddressRequest
{
    [Required, StringLength(150)]
    public string RecipientName { get; set; } = "";
    [Required, RegularExpression(@"^(0[0-9]{9}|\+84[0-9]{9})$", ErrorMessage = "Số điện thoại cần 10 chữ số bắt đầu bằng 0, hoặc dạng +84.")]
    public string RecipientPhone { get; set; } = "";
    [Required, StringLength(300)]
    public string AddressLine { get; set; } = "";
    [Required, StringLength(100)]
    public string Province { get; set; } = "";
    public bool IsDefault { get; set; }
}

public sealed record AddressResponse(long AddressId, string RecipientName, string RecipientPhone,
    string AddressLine, string Province, bool IsDefault, DateTimeOffset CreatedAt);
