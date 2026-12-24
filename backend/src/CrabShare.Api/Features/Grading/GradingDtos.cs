using System.ComponentModel.DataAnnotations;

namespace CrabShare.Api.Features.Grading;

/// <summary>
/// Số đo nhập tay (BR-151, BR-153, BR-226): lượt đo Manual nhập khối lượng cân tay và chiều dài mai thước kẹp;
/// lượt đo Station chỉ bổ sung số thước kẹp khi ảnh lỗi hoặc AI không chắc (khối lượng luôn lấy từ cân của trạm).
/// </summary>
public sealed class MeasurementValuesRequest : IValidatableObject
{
    [Range(typeof(decimal), "30", "1500", ErrorMessage = "Khối lượng phải từ 30 đến 1.500 g.")] public decimal? WeightG { get; set; }
    [Range(typeof(decimal), "3", "20", ErrorMessage = "Chiều dài mai phải từ 3 đến 20 cm.")] public decimal? CarapaceLengthCm { get; set; }
    [Range(typeof(decimal), "4", "28", ErrorMessage = "Chiều rộng mai phải từ 4 đến 28 cm.")] public decimal? CarapaceWidthCm { get; set; }
    [Range(typeof(decimal), "0", "20", ErrorMessage = "Dải mép phải từ 0 đến 20 mm.")] public decimal? EdgeBandMm { get; set; }

    /// <summary>
    /// Mã quyết định của đề xuất đang xem khi nhập. Bắt buộc (cùng <see cref="ExpectedVersionNo"/>) khi con cua đã có đề xuất;
    /// bỏ trống cả hai chỉ ở lần ghi đầu. Lệch bản hiện hành thì máy chủ trả 409 và không ghi gì.
    /// </summary>
    public string? ExpectedDecisionNo { get; set; }
    /// <summary>Số phiên bản (versionNo) của đề xuất đang xem khi nhập.</summary>
    public int? ExpectedVersionNo { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (CarapaceWidthCm is { } w && CarapaceLengthCm is { } l && w <= l)
            yield return new ValidationResult("Chiều rộng mai phải lớn hơn chiều dài mai.", [nameof(CarapaceWidthCm)]);
    }
}

public sealed class ApproveDecisionRequest
{
    /// <summary>Hạng cuối; bỏ trống thì lấy hạng đề xuất. Chỉ được bằng hoặc thấp hơn hạng đề xuất từ số đo.</summary>
    [RegularExpression("^(G1|BELOW)$", ErrorMessage = "Hạng chỉ còn Đạt (G1) hoặc Chưa đạt (BELOW).")] public string? FinalGrade { get; set; }
    /// <summary>Phán quyết gạch của QC (Fishes/Animals 2026): None (Gđ I–II), Low (Gđ III–IV), High (Gđ V). Bắt buộc với Cua gạch và Cua gạch dầu.</summary>
    [RegularExpression("^(None|Low|High)$")] public string? RoeAssessment { get; set; }
    [StringLength(300)] public string? SensoryNote { get; set; }
    /// <summary>Bắt buộc khi hạng cuối thấp hơn hạng đề xuất.</summary>
    [StringLength(300)] public string? Reason { get; set; }
}

public sealed class HoldDecisionRequest
{
    [Required, StringLength(300, MinimumLength = 3)] public string Reason { get; set; } = "";
}

public sealed class RejectDecisionRequest
{
    [Required, RegularExpression("^(Alive|Weak|Dead)$")] public string LiveStatus { get; set; } = "";
    [Required, RegularExpression("^(Pass|Fail)$")] public string FoodSafety { get; set; } = "";
    [Required, StringLength(300, MinimumLength = 3)] public string Reason { get; set; } = "";
    /// <summary>Ảnh chụp trong app (BR-156).</summary>
    [Required] public IFormFile? Photo { get; set; }
}

public sealed class ReviseDecisionRequest
{
    /// <summary>
    /// Không còn là lựa chọn: khoảng cân tính từ số gram. Client cũ còn gửi thì chỉ nhận đúng khoảng tính lại, khác thì từ chối.
    /// </summary>
    [RegularExpression("^(M|L|XL|XXL|OUT)$")] public string? FinalSize { get; set; }
    /// <summary>Số cân lại (g). Có giá trị khác số đang lưu thì khoảng cân và đề xuất được tính lại.</summary>
    [Range(typeof(decimal), "30", "1500", ErrorMessage = "Khối lượng phải từ 30 đến 1.500 g.")] public decimal? WeightG { get; set; }
    /// <summary>Chiều dài mai đo lại bằng thước kẹp; bỏ trống thì dùng số đã đo.</summary>
    [Range(typeof(decimal), "3", "20", ErrorMessage = "Chiều dài mai phải từ 3 đến 20 cm.")] public decimal? CarapaceLengthCm { get; set; }
    [Required, RegularExpression("^(G1|BELOW)$", ErrorMessage = "Hạng chỉ còn Đạt (G1) hoặc Chưa đạt (BELOW).")] public string FinalGrade { get; set; } = "";
    /// <summary>Phán quyết gạch của QC (None, Low, High); bỏ trống thì giữ nguyên giá trị của phiên bản trước.</summary>
    [RegularExpression("^(None|Low|High)$")] public string? RoeAssessment { get; set; }
    [Required, StringLength(300, MinimumLength = 3)] public string Reason { get; set; } = "";
    /// <summary>Ảnh chụp trong app (BR-157).</summary>
    [Required] public IFormFile? Photo { get; set; }
}

public sealed record MeasurementValueResponse(string Metric, decimal Value, string Unit, string Method, decimal? Confidence, string VerificationStatus,
    DateTimeOffset RecordedAt);

public sealed record AiInferenceResponse(string ImageKind, string ModelName, string ModelVersion, bool IsSimulated, string Status, string? ImageQuality,
    decimal? CarapaceLengthCm, decimal? CarapaceWidthCm, decimal? CarapaceAreaCm2, decimal? EdgeBandMm, decimal? Confidence, string? ErrorReason,
    DateTimeOffset CreatedAt);

public sealed record GradeDecisionResponse(string DecisionNo, string BatchCode, string CrabCode, string SessionNo, int RuleSetVersion, int VersionNo,
    string Status, bool IsCurrent, decimal? WeightG, decimal? CarapaceLengthCm, decimal? CIndex, decimal? EdgeBandMm, string? ProposedSize,
    string? ProposedCLevel, string? ProposedSensory, string? ProposedGrade, IReadOnlyList<string> HoldReasons, string? FinalSize, string? FinalGrade,
    string? SpecCode, bool IsSubstandard, string? LiveStatus, string? FoodSafety, string? RoeAssessment, string? SensoryNote, string? Reason, bool HasPhoto,
    long? DecidedBy, DateTimeOffset? DecidedAt, long? HeldBy, long? SecondQcId, DateTimeOffset? SecondConfirmedAt, DateTimeOffset CreatedAt, long CrabUnitId,
    /// <summary>Mốc chỉ số C để Đạt (chắc thịt) theo bộ quy tắc của quyết định: C dưới mốc này là Chưa đạt. Null nếu bộ quy tắc không dùng C.</summary>
    decimal? CPassMark = null,
    /// <summary>Hộp RAS đang giữ con cua (quyết định 4A). Null khi cua không ở hộp nào.</summary>
    string? BoxCode = null);

public sealed record SessionMeasurementsResponse(SessionResponse Session, IReadOnlyList<MeasurementValueResponse> Values,
    IReadOnlyList<AiInferenceResponse> Inferences, GradeDecisionResponse? Decision);

public sealed record SpecCount(string SpecCode, string Size, string Grade, int Count);

/// <summary>Tổng hợp phân hạng của Lô: số con đã nhận, chờ đo, chờ duyệt, đã duyệt theo quy cách, loại bỏ, dưới chuẩn.</summary>
public sealed record BatchGradingSummary(string BatchCode, string BatchStatus, string CrabType, int? RuleSetVersion, int Received, int NotMeasured,
    int Draft, int Hold, int Approved, int Rejected, int Substandard, IReadOnlyList<SpecCount> BySpec, long? AssignedQcUserId,
    /// <summary>Lô có lưu nuôi: cua chờ cân đang ở hộp (Holding); không lưu nuôi thì vừa nhận (Received). Không suy được từ trạng thái Lô,
    /// vì Lô thanh lý sớm (Liquidating) thuộc cả hai loại.</summary>
    bool HasHolding,
    /// <summary>Người cân phân hạng: Unassigned (chưa phân), Assigned (đã phân, chưa tới trại), OnSite (đã điểm danh), Done (xong việc).</summary>
    string QcStage = "Unassigned", DateTimeOffset? QcArrivedAt = null,
    /// <summary>Cua đang xác minh hộp trống và cua đã kết luận thất thoát; không nằm trong số chờ cân hay số loại.</summary>
    int Verifying = 0, int Lost = 0);

public sealed class GradeRuleRequest
{
    [Required, RegularExpression("^(Size|PhysicalFactor|Sensory|Exclusion)$")] public string RuleKind { get; set; } = "";
    [Required, RegularExpression("^(WeightG|CIndex|EdgeBandMm|Alive|FoodSafe)$")] public string Metric { get; set; } = "";
    public decimal? LowerBound { get; set; }
    public decimal? UpperBound { get; set; }
    [Required, StringLength(20)] public string Unit { get; set; } = "";
    [Required, RegularExpression("^(M|L|XL|XXL|OUT|G1|BELOW|REJECT)$")] public string ResultLabel { get; set; } = "";
    [RegularExpression("^(LowerInclusive|UpperInclusive|BothInclusive)$")] public string Boundary { get; set; } = "LowerInclusive";
    [Range(0, 100)] public int SortOrder { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

public sealed class CreateRuleSetRequest
{
    [Required, RegularExpression("^(FatteningMudCrab|RoeCrab|YoungFemaleCrab|OilRoeCrab)$")] public string CrabType { get; set; } = "";
    [Range(typeof(decimal), "0", "20")] public decimal? NearThresholdPct { get; set; }
    public DateTimeOffset? EffectiveFrom { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    /// <summary>Bỏ trống thì chép quy tắc của bộ đang áp dụng.</summary>
    public List<GradeRuleRequest>? Rules { get; set; }
}

public sealed class ReplaceRulesRequest
{
    [Required, MinLength(1)] public List<GradeRuleRequest> Rules { get; set; } = [];
    [Range(typeof(decimal), "0", "20")] public decimal? NearThresholdPct { get; set; }
    [StringLength(500)] public string? Note { get; set; }
}

public sealed record GradeRuleResponse(long Id, string RuleKind, string Metric, decimal? LowerBound, decimal? UpperBound, string Unit, string ResultLabel,
    string Boundary, int SortOrder, string? Note);

public sealed record GradeRuleSetResponse(long Id, string CrabType, int VersionNo, string Status, DateTimeOffset EffectiveFrom, decimal NearThresholdPct,
    string? Note, DateTimeOffset? ApprovedAt, IReadOnlyList<GradeRuleResponse> Rules);

public sealed record GradingStandardResponse(string StandardCode, string Revision, string Issuer, string Scope, DateOnly EffectiveFrom, string? Note,
    IReadOnlyList<GradeRuleSetResponse> RuleSets);
