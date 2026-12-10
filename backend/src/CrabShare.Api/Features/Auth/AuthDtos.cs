using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace CrabShare.Api.Features.Auth;

internal static class AuthValidation
{
    private static readonly Regex EmailTldRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]{2,}$", RegexOptions.Compiled);
    private static readonly Regex PhoneSeparatorsRegex = new(@"[ ().\-]", RegexOptions.Compiled);
    private static readonly Regex VnPhoneRegex = new(@"^(?:0|\+84)[1-9][0-9]{8,9}$", RegexOptions.Compiled);

    public static bool IsValidEmail(string? email)
        => !string.IsNullOrWhiteSpace(email) && EmailTldRegex.IsMatch(email.Trim());

    public static bool IsValidVnPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return false;
        var normalized = PhoneSeparatorsRegex.Replace(phone.Trim(), "");
        return VnPhoneRegex.IsMatch(normalized);
    }
}

/// <summary>Vai trò được tự đăng ký. Operator tạo tài khoản nền kèm PartnerRole(Farmer, Pending) để nộp hồ sơ ở Features/Operators (UC04).</summary>
public enum SelfRegisterRole { Customer, Investor, Operator }

// Request: class có { get; set; } + DataAnnotations → [ApiController] tự trả 400 nếu sai.
// Response: record (chỉ trả ra, không cần kiểm tra).

public sealed class RegisterRequest : IValidatableObject
{
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; set; } = "";

    [Required, MinLength(8), MaxLength(100)]
    public string Password { get; set; } = "";

    [Required, MaxLength(150)]
    public string FullName { get; set; } = "";

    [Required, Phone, MaxLength(15)]
    public string Phone { get; set; } = "";

    /// <summary>Gửi dạng chữ: "Customer" hoặc "Investor".</summary>
    public SelfRegisterRole Role { get; set; } = SelfRegisterRole.Customer;

    /// <summary>Loại đối tác (BR-001): Individual, Household, Company. Mặc định cá nhân. Nhà đầu tư chỉ dùng Individual.</summary>
    [RegularExpression("^(Individual|Household|Company)$")]
    public string PartyType { get; set; } = "Individual";

    /// <summary>Tên pháp lý của tổ chức (tên cửa hàng, doanh nghiệp). Bắt buộc khi không phải cá nhân.</summary>
    [MaxLength(200)]
    public string? LegalName { get; set; }

    /// <summary>Mã số doanh nghiệp hoặc hộ kinh doanh, nếu có.</summary>
    [MaxLength(30)]
    public string? RegistrationNo { get; set; }

    /// <summary>Loại khách B2B (BR-014): Restaurant, Trader, Wholesaler, Agent, CentralKitchen, Other.</summary>
    [RegularExpression("^(Restaurant|Trader|Wholesaler|Agent|CentralKitchen|Other)$")]
    public string? CustomerType { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(Email) && !AuthValidation.IsValidEmail(Email))
            yield return new ValidationResult("Nhập địa chỉ email hợp lệ.", [nameof(Email)]);
        if (!string.IsNullOrWhiteSpace(Phone) && !AuthValidation.IsValidVnPhone(Phone))
            yield return new ValidationResult("Số điện thoại Việt Nam không hợp lệ.", [nameof(Phone)]);
    }
}

public sealed class LoginRequest
{
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; set; } = "";

    [Required, MaxLength(100)]
    public string Password { get; set; } = "";
}

public sealed class GoogleLoginRequest
{
    [Required, MaxLength(4096)]
    public string IdToken { get; set; } = "";

    /// <summary>Vai trò khi người dùng đã chọn sẵn từ màn đăng ký ("Customer", "Investor", "Operator"). Null khi bấm từ trang đăng nhập.</summary>
    public SelfRegisterRole? Role { get; set; }
}

public sealed class CompleteGoogleSignupRequest
{
    [Required, MaxLength(2048)]
    public string PendingToken { get; set; } = "";

    [Required]
    public SelfRegisterRole? Role { get; set; }
}

public sealed class ForgotPasswordRequest
{
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; set; } = "";
}

public sealed class ResetPasswordRequest
{
    [Required, MaxLength(512)]
    public string Token { get; set; } = "";

    [Required, MinLength(8), MaxLength(100)]
    public string NewPassword { get; set; } = "";
}

public sealed class UpdateAccountProfileRequest : IValidatableObject
{
    [Required, MaxLength(150)]
    public string FullName { get; set; } = "";

    [Phone, MaxLength(15)]
    public string? Phone { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(Phone) && !AuthValidation.IsValidVnPhone(Phone))
            yield return new ValidationResult("Số điện thoại Việt Nam không hợp lệ.", [nameof(Phone)]);
    }
}

public sealed class ChangePasswordRequest
{
    [MaxLength(100)]
    public string? CurrentPassword { get; set; }

    [Required, MinLength(8), MaxLength(100)]
    public string NewPassword { get; set; } = "";
}

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, MeResponse User);

public sealed record GoogleAuthResponse(
    string? AccessToken,
    DateTimeOffset? ExpiresAt,
    MeResponse? User,
    bool RequiresRoleSelection = false,
    string? PendingToken = null,
    string? Email = null,
    string? FullName = null);

public sealed record ForgotPasswordResponse(string Message);

public sealed record VerifyResetTokenResponse(string MaskedEmail);

public sealed record MeResponse(
    long UserId,
    string Email,
    string FullName,
    string? Phone,
    string Status,
    IReadOnlyList<string> Roles,
    long? OperatorId,
    bool CustomerProfileRequired = false,
    bool OperatorOnboardingPending = false);

public sealed record RoleGrantResponse(string RoleCode, DateTimeOffset GrantedAt);

public sealed record QcProfileSummary(
    DateTimeOffset GrantedAt,
    int PendingTasksCount,
    int IncomingInspectedCrabsCount,
    int ApprovedCrabsCount,
    int AcceptedClaimsCount,
    int CompletedSiteVisitsCount);

public sealed record ReviewerProfileSummary(
    DateTimeOffset GrantedAt,
    int PendingFlaggedCount,
    int ReviewedTotalCount,
    int PassCount,
    int NeedMoreEvidenceCount,
    int FailCount);

public sealed record AdminProfileSummary(
    DateTimeOffset GrantedAt,
    int AuditActionsCount,
    int VerifiedPartiesCount,
    int ApprovedOperatorsCount);

public sealed record AccountProfileResponse(
    long UserId,
    string Email,
    string FullName,
    string? Phone,
    string Status,
    bool HasPassword,
    bool GoogleLinked,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt,
    string? PartyCode,
    IReadOnlyList<RoleGrantResponse> RoleGrants,
    QcProfileSummary? QcSummary = null,
    ReviewerProfileSummary? ReviewerSummary = null,
    AdminProfileSummary? AdminSummary = null);
