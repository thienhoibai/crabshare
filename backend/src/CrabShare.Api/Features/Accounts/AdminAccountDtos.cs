using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Accounts;

public sealed class AdminUserQuery
{
    [AllowedValues(null, "Investor", "Customer", "OperatorMember", "PlatformAdmin", "EvidenceReviewer")]
    public string? Role { get; set; }
    [AllowedValues(null, "Active", "Locked", "PendingVerification")]
    public string? Status { get; set; }
    [StringLength(150)]
    public string? Q { get; set; }
}

/// <summary>Q tìm theo mã, họ tên, email hoặc số điện thoại của tài khoản được kiểm tra; from/to là ngày kiểm tra.</summary>
public sealed class AdminKycQuery : DatedSearchQuery
{
    [AllowedValues(null, "Pending", "Passed", "Failed", "ExceptionApproved")]
    public string? Result { get; set; } = "Failed";
    [AllowedValues(null, "OtpDeclaration", "EkycIdFace", "BankNameMatch")]
    public string? CheckType { get; set; }
}

public class AdminAccountDecisionRequest
{
    [Required, StringLength(300)]
    public string Reason { get; set; } = "";
}

/// <summary>Số CCCD đúng dạng theo <see cref="InvestorIdNumbers.Normalize"/>. Câu báo lỗi không chép lại số đã gửi.</summary>
public sealed class CitizenIdNumberAttribute() : ValidationAttribute("Số CCCD phải gồm đúng 12 chữ số.")
{
    public override bool IsValid(object? value) => InvestorIdNumbers.Normalize(value as string) is not null;
}

public sealed class ApproveKycExceptionRequest : AdminAccountDecisionRequest
{
    [Required, CitizenIdNumber]
    public string IdNumber { get; set; } = "";
}

/// <summary>Số CCCD đi trong thân yêu cầu, không nằm trên URL.</summary>
public sealed class AdminIdNumberRequest
{
    [Required, CitizenIdNumber]
    public string IdNumber { get; set; } = "";
}

public sealed record AdminUserResponse(long UserId, string FullName, string Email, string? Phone,
    string Status, IReadOnlyList<string> Roles, string? VerificationStatus, string? IdNumberLast4, DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt);
public sealed record AdminKycResponse(long Id, long UserId, string FullName, string Email, string CheckType,
    string Result, string? ProviderReference, DateTimeOffset? ConsentAt, DateTimeOffset CheckedAt,
    string? FailureReason, long? ReviewedBy, bool CanApproveException);
public sealed record AdminUserDetailResponse(AdminUserResponse User, DateTimeOffset? VerifiedAt, IReadOnlyList<AdminKycResponse> KycChecks);
