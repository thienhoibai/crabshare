using System.ComponentModel.DataAnnotations;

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
    IReadOnlyList<OperatorFarmPhotoResponse>? FarmPhotos = null);

public sealed class OperatorListQuery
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
