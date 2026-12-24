using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Operators;

public sealed class OperatorProfileRequest
{
    [Required, MaxLength(200)]
    public string LegalName { get; set; } = "";

    [Required, MaxLength(14)]
    public string TaxCode { get; set; } = "";

    [MaxLength(30)]
    public string? BusinessRegNo { get; set; }

    [Required, MaxLength(300)]
    public string FarmAddress { get; set; } = "";

    [Range(-90, 90)]
    public decimal? FarmLatitude { get; set; }

    [Range(-180, 180)]
    public decimal? FarmLongitude { get; set; }

    /// <summary>Chỉ hỗ trợ Household hoặc Company.</summary>
    [MaxLength(20)]
    public string? PartyType { get; set; }
}

public sealed record OperatorFarmPhotoResponse(long PhotoId, DateTimeOffset CreatedAt);

public sealed record OperatorResponse(long OperatorId, string LegalName, string TaxCode,
    string? BusinessRegNo, string FarmAddress, string Status, DateTimeOffset? SubmittedAt,
    string MemberRole, bool CanEdit, bool CanSubmit,
    string? SuspensionReason = null, string? AppealReason = null, DateTimeOffset? AppealedAt = null,
    string? RejectionReason = null, bool HasFarmPhoto = false,
    decimal? FarmLatitude = null, decimal? FarmLongitude = null,
    IReadOnlyList<OperatorFarmPhotoResponse>? FarmPhotos = null,
    IReadOnlyList<string>? RejectedSections = null);

/// <summary>Các phần của hồ sơ hộ nuôi mà Admin yêu cầu sửa khi từ chối.</summary>
public static class OperatorSections
{
    public const string Legal = "Legal";
    public const string Documents = "Documents";
    public const string Location = "Location";
    public const string Photos = "Photos";

    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        [Legal] = "Thông tin pháp lý và liên hệ", [Documents] = "Giấy chứng nhận đăng ký", [Location] = "Địa chỉ và vị trí trại", [Photos] = "Ảnh dàn nuôi",
    };

    public static List<string> Normalize(IEnumerable<string>? sections)
    {
        var list = (sections ?? []).Distinct().ToList();
        if (list.Any(s => !Labels.ContainsKey(s)))
            throw new CrabShare.Api.Common.Errors.BusinessRuleException("operator.invalid_section", "Phần hồ sơ cần sửa không hợp lệ.");
        return list;
    }

    /// <summary>Lý do kèm tên các phần cần sửa, dùng trong email.</summary>
    public static string? Describe(string? reason, IReadOnlyList<string> sections)
        => sections.Count == 0 ? reason : $"{reason} (phần cần sửa: {string.Join(", ", sections.Select(s => Labels[s]))})";
}

/// <summary>Q tìm theo tên trại, mã số thuế, số đăng ký kinh doanh, hoặc họ tên, email, số điện thoại của chủ hộ.</summary>
public sealed class OperatorListQuery : SearchQuery
{
    [RegularExpression("^(Draft|Submitted|Approved|Rejected|Suspended)$")]
    public string? Status { get; set; }
}

public sealed class ApproveOperatorRequest
{
    // INT >= 0 theo ck_operator_approved_slot_capacity; không tự đặt hạn mức khác.
    [Required, Range(0, int.MaxValue)]
    public int? ApprovedSlotCapacity { get; set; }
}

public sealed class OperatorDecisionRequest
{
    [Required]
    public string Reason { get; set; } = "";
    public bool TaxIdentifierMismatch { get; set; }
    /// <summary>Khi từ chối: các phần chủ trại được sửa (Legal, Documents, Location, Photos). Bỏ trống thì được sửa mọi phần.</summary>
    public List<string>? Sections { get; set; }
}

public sealed class AddOperatorMemberRequest
{
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; set; } = "";
}

public sealed record AdminOperatorResponse(long OperatorId, string LegalName, string TaxCode,
    string? BusinessRegNo, string FarmAddress, string Status, int ApprovedSlotCapacity,
    DateTimeOffset? SubmittedAt, DateTimeOffset? ApprovedAt, long? ApprovedBy,
    string? SuspensionReason = null, string? AppealReason = null, DateTimeOffset? AppealedAt = null,
    string? RejectionReason = null, string? PartyType = null, bool HasFarmPhoto = false, long? PartyId = null,
    decimal? FarmLatitude = null, decimal? FarmLongitude = null,
    IReadOnlyList<OperatorFarmPhotoResponse>? FarmPhotos = null);

public sealed record OperatorMemberResponse(long UserId, string FullName, string Email,
    string MemberRole, DateTimeOffset JoinedAt);
