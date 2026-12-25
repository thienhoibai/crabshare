using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Batches;

/// <summary>
/// Bán kính giao do người nuôi đặt cho từng Lô (BR-048, quyết định 05/12/2026): 50–300 km, không có phụ phí giao.
/// Xa hơn <see cref="LongDistanceFromKm"/> thì người mua phải xác nhận cam kết giao xa.
/// </summary>
public static class DeliveryRange
{
    public const int MinKm = 50;
    public const int MaxKm = 300;
    public const int DefaultKm = 100;
    public const int LongDistanceFromKm = 50;

    public static decimal RadiusOf(CrabShare.Api.Infrastructure.Persistence.Entities.Batch batch) => batch.DeliveryRadiusKm ?? DefaultKm;

    public static bool IsLongDistance(decimal? distanceKm) => distanceKm > LongDistanceFromKm;
}

/// <summary>
/// Điều khoản Lô theo Business Rule v1.5 (BR-018…055). Người nuôi khai cho lô P; Admin khai thay cho lô T và A.
/// Hệ thống tự tính Chi phí chuẩn mỗi con, vốn mục tiêu và số con đặt trước được (BR-035), người nuôi không nhập các số này.
/// </summary>
public sealed class BatchRequest : IValidatableObject
{
    [Required, StringLength(200)] public string Title { get; set; } = "";

    /// <summary>Loại cua theo bảng phân loại (BR-028): FatteningMudCrab (cua thịt), RoeCrab (cua gạch), YoungFemaleCrab (cua cái non), OilRoeCrab (cua gạch dầu).</summary>
    [Required, RegularExpression("^(FatteningMudCrab|RoeCrab|YoungFemaleCrab|OilRoeCrab)$")]
    public string CrabType { get; set; } = "";

    /// <summary>Sản lượng kế hoạch, tính bằng số con (BR-026).</summary>
    [Range(1, 100_000)] public int PlannedQuantity { get; set; }

    /// <summary>Lô có nuôi hoặc lưu giữ ở trại RAS (BR-105). Không lưu nuôi thì mua về, kiểm phẩm rồi giao.</summary>
    public bool HasHolding { get; set; } = true;

    /// <summary>Số ngày nuôi, bắt buộc khi có lưu nuôi (khoảng 4–5 tuần, BR-049).</summary>
    [Range(1, 365)] public short? HoldingDays { get; set; }

    /// <summary>Hạn thả bù tính từ ngày thả (ngày); mặc định 15 ngày.</summary>
    [Range(1, 365)] public short? RestockCutoffDays { get; set; }

    /// <summary>Lô P dùng quy tắc 3 ngày của hệ thống, bỏ qua giá trị này.</summary>
    [Range(1, 30)] public short? SourcingLeadDays { get; set; }

    [Range(50, 5000)] public int? ExpectedAvgWeightG { get; set; }
    /// <summary>Khối lượng cua đầu vào bình quân (g/con) dùng để đối chiếu cỡ chào bán trên lô P.</summary>
    [Range(80, 1200)] public int? InputAvgWeightG { get; set; }
    [StringLength(50)] public string? ExpectedGrade { get; set; }
    /// <summary>Chỉ áp dụng cho lô T và A.</summary>
    [Range(1, 180)] public short SaleDays { get; set; } = 14;
    [Range(typeof(long), "0", "999999999999")] public long? FarTrancheMinVnd { get; set; }
    public bool? AllowLocalRemainder { get; set; }
    [Range(DeliveryRange.MinKm, DeliveryRange.MaxKm, ErrorMessage = "Bán kính giao phải từ {1} đến {2} km.")] public decimal DeliveryRadiusKm { get; set; } = DeliveryRange.DefaultKm;

    /// <summary>Địa điểm xuất hàng của đơn vị thực hiện (trại hoặc kho). Bỏ trống thì dùng trại mặc định.</summary>
    public long? DispatchSiteId { get; set; }

    /// <summary>Ngày nhận hàng dự kiến; hạn gọi vốn phải trước ngày này (BR-050). Lô P có thể bỏ trống để tự tính từ hạn gọi vốn + SourcingLeadDays.</summary>
    public DateOnly? ExpectedReceiptDate { get; set; }

    /// <summary>Lô P: hạn góp vốn do người nuôi đề xuất khi soạn Lô (từ ngày mai đến tối đa 60 ngày). Admin xác nhận hoặc điều chỉnh khi duyệt.</summary>
    public DateTimeOffset? FundingDeadline { get; set; }

    /// <summary>Lô P (V091): số con tối thiểu mở Lô trong biên chính sách Admin theo loại cua.</summary>
    [Range(1, 100_000)] public int? MinPlannedQuantity { get; set; }

    /// <summary>Lô P (V091): cơ chế chi tiền mua cua đầu vào (DirectToSupplier | CreditReimburseOperator).</summary>
    [RegularExpression("^(DirectToSupplier|CreditReimburseOperator)$")] public string? SeedPayoutMode { get; set; }

    /// <summary>Tương thích ứng dụng cũ. Lô P tính vốn tối thiểu từ dự toán trên máy chủ.</summary>
    [Range(typeof(long), "1", "999999999999999999")] public long? MinViableCapital { get; set; }
    [StringLength(300)] public string? MinViableBasis { get; set; }

    /// <summary>Lô P: tỷ lệ đặt trước tối thiểu để mở Lô (%, BR-077). Bắt buộc với Lô P; ghi vào hợp đồng góp vốn, job chốt vốn dùng tỷ lệ này.</summary>
    [Range(typeof(decimal), "0", "100", ErrorMessage = "Tỷ lệ cọc tối thiểu phải từ 0 đến 100%.")] public decimal? MinPreorderRatioPct { get; set; }

    /// <summary>Lô P: ngưỡng tỷ lệ sống, tỷ lệ thù lao cơ sở và các bậc thù lao (BR-046, BR-047).</summary>
    [Range(typeof(decimal), "0", "100")] public decimal? SurvivalThresholdPct { get; set; }
    [Range(typeof(decimal), "0", "100")] public decimal? BaseRemunerationPct { get; set; }
    public List<RemunerationTierRequest> RemunerationTiers { get; set; } = [];

    /// <summary>Giá sàn mỗi kg và bên cam kết thu mua (BR-044, BR-045). Lô P bỏ trống sẽ tự áp giá sàn chống bán phá giá 85% giá chào thấp nhất và bán sỉ qua nền tảng.</summary>
    public long? FloorPricePerKg { get; set; }
    /// <summary>Tỷ lệ giảm giá cua loại 2 so với cua Đạt cùng khoảng cân (%). Bỏ trống thì giữ mức đã lưu hoặc mức mặc định.</summary>
    public decimal? Grade2DiscountPct { get; set; }
    [Range(1, long.MaxValue)] public long? OfftakeBuyerPartyId { get; set; }

    /// <summary>Nhà cung cấp cua đầu vào dự kiến của Lô (chọn từ danh bạ hoặc khai mới tên + SĐT theo BR-016).</summary>
    [Range(1, long.MaxValue)] public long? SupplierPartyId { get; set; }
    [StringLength(200)] public string? SupplierName { get; set; }
    [StringLength(20)] public string? SupplierPhone { get; set; }

    /// <summary>StandardCost (mặc định) hoặc ActualCost: cơ sở quyết toán ghi trong hợp đồng trước khi gọi vốn (BR-037).</summary>
    [RegularExpression("^(StandardCost|ActualCost)$")] public string SettlementBasis { get; set; } = "StandardCost";

    /// <summary>Lô P V2: mã khoảng cỡ cua đầu vào (100-125, 125-150, 150-200, 200-250, 250-300, 300-350, 350-400; tương thích cũ: 250-350, 350-450).</summary>
    [StringLength(20)] public string? InputWeightBracketId { get; set; }
    /// <summary>Lô P V2: hạn giữ giá thoả thuận với nhà cung cấp.</summary>
    public DateOnly? SupplierPriceValidUntil { get; set; }
    [StringLength(300)] public string? SupplierAgreementNote { get; set; }

    /// <summary>Chào giá theo quy cách (BR-043).</summary>
    public List<OfferRequest> Offers { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (HasHolding && HoldingDays is null)
            yield return new("Lô có lưu nuôi phải khai số ngày nuôi.", [nameof(HoldingDays)]);
        if (Offers is null || Offers.Count == 0)
            yield return new("Cần ít nhất một chào giá theo quy cách.", [nameof(Offers)]);
        else if (Offers.Select(o => o.SpecCode?.Trim().ToUpperInvariant()).Distinct().Count() != Offers.Count)
            yield return new("Mỗi quy cách chỉ có một chào giá.", [nameof(Offers)]);
        if (RemunerationTiers is null)
            yield return new("Danh sách bậc thù lao không hợp lệ.", [nameof(RemunerationTiers)]);
    }
}

public sealed class RemunerationTierRequest
{
    [Range(typeof(decimal), "0", "100")] public decimal SurvivalFromPct { get; set; }
    [Range(typeof(decimal), "0", "100")] public decimal SurvivalToPct { get; set; }
    [Range(typeof(decimal), "0", "100")] public decimal RatePct { get; set; }
}

public sealed class OfferRequest
{
    [Required, StringLength(40)] public string SpecCode { get; set; } = "";
    [Range(typeof(long), "1", "999999999999999999")] public long PricePerKg { get; set; }
    /// <summary>Khối lượng quy đổi mỗi con (gram) để đổi kg đặt ra số con (BR-087).</summary>
    [Range(50, 5000)] public int? ConversionWeightG { get; set; }
    [Range(1, 100_000)] public int? OfferedQuantity { get; set; }
}

/// <summary>Kế hoạch chi phí cho cả Lô và các mốc giải ngân (BR-030…036, BR-145).</summary>
public sealed class CostPlanRequest
{
    [Required] public List<CostItemRequest> Items { get; set; } = [];
    /// <summary>Bỏ trống thì hệ thống tạo mốc mặc định: nhận cua xong, giữa vụ, quyết toán (BR-145).</summary>
    public List<MilestoneRequest>? Milestones { get; set; }
    /// <summary>Lô P V2: mã khoảng cỡ cua đầu vào (server tự tính kg dự toán theo N × gram đại diện).</summary>
    [StringLength(20)] public string? InputWeightBracketId { get; set; }
    /// <summary>Lô P V2: sai số khối lượng cua đầu vào (±%) do người nuôi tự khai, ghi vào hợp đồng. Bắt buộc trước khi gửi duyệt.</summary>
    [Range(typeof(decimal), "0.1", "50", ErrorMessage = "Sai số khối lượng cua phải từ 0,1% đến 50%.")] public decimal? SeedWeightTolerancePct { get; set; }
    /// <summary>Quỹ dự phòng sự cố đã bỏ: chỉ nhận null hoặc 0, lớn hơn 0 thì báo lỗi.</summary>
    [Range(typeof(long), "0", "999999999999999999")] public long? ContingencyAmountVnd { get; set; }
    /// <summary>Lô P (V091): cơ chế chi tiền mua cua đầu vào.</summary>
    [RegularExpression("^(DirectToSupplier|CreditReimburseOperator)$")] public string? SeedPayoutMode { get; set; }
    /// <summary>Lô P (V091): kế hoạch thu mua đa nguồn / đa đợt (tổng plannedQuantity == sản lượng kế hoạch).</summary>
    public List<SourcingPlanRequest>? SourcingPlans { get; set; }
}

public sealed class SourcingPlanRequest
{
    public long? SupplierPartyId { get; set; }
    [Required, StringLength(200)] public string SupplierName { get; set; } = "";
    [Required, StringLength(20)] public string SupplierPhone { get; set; } = "";
    [Required, StringLength(20)] public string InputWeightBracketId { get; set; } = "";
    [Range(1, 100_000)] public int PlannedQuantity { get; set; }
    [Range(typeof(long), "1", "999999999999")] public long UnitPricePerKg { get; set; }
    [Range(0, 30)] public short ExpectedOffsetDays { get; set; }
    [Required, RegularExpression("^(DirectToSupplier|CreditReimburseOperator)$")] public string PayoutMode { get; set; } = "DirectToSupplier";
    [StringLength(300)] public string? Note { get; set; }
}

public sealed record SourcingPlanResponse(
    byte SequenceNo,
    long? SupplierPartyId,
    string SupplierName,
    string SupplierPhone,
    string InputWeightBracketId,
    int PlannedQuantity,
    decimal PlannedWeightKg,
    long UnitPricePerKg,
    long PlannedAmountVnd,
    short ExpectedOffsetDays,
    string PayoutMode,
    string? Note);

public sealed record CapitalScenarioSummary(
    int Crabs,
    long TotalCapital,
    long SeedAmount,
    long FeedAmount,
    long UtilitiesAmount,
    long ContingencyAmount,
    long CostPerCrab);

public sealed record DisbursementRuleSummaryResponse(
    string Code,
    string Title,
    string CostBehavior,
    long TargetAmount,
    long MinViableAmount,
    string BeneficiaryLabel,
    string DrawdownMode,
    string DrawdownModeLabel,
    IReadOnlyList<string> EvidenceRequirements,
    string ProtectionNote,
    string UnusedFundsRule);

public sealed record CapitalPlanWarningResponse(string Code, string Level, string Message);

/// <summary>Cách tính tiền thức ăn của Lô nhập giá theo kg: số kg do máy tính, giá do người nuôi nhập.</summary>
public sealed record FeedPlanSummaryResponse(
    decimal QuantityKg,
    long UnitPriceVnd,
    long PerCrabPerDayVnd,
    decimal DailyPct,
    int FundedDays,
    int InvestorSaleDays,
    long? PeerMedianPriceVnd,
    int PeerBatchCount,
    /// <summary>Sai số của số kg thức ăn ước tính, tính bằng %.</summary>
    decimal EstimateTolerancePct);

/// <summary>Khối lượng cua đầu vào theo kế hoạch và sai số người nuôi tự khai.</summary>
public sealed record SeedPlanSummaryResponse(decimal QuantityKg, long UnitPriceVnd, decimal TolerancePct);

public sealed record CapitalPlanSummaryResponse(
    long PolicyId,
    int MinPlannedQuantity,
    int PlannedQuantity,
    string SeedPayoutMode,
    decimal OpsM1SharePct,
    long ContingencyAmountVnd,
    CapitalScenarioSummary TargetScenario,
    CapitalScenarioSummary MinViableScenario,
    IReadOnlyList<DisbursementRuleSummaryResponse> DisbursementRules,
    IReadOnlyList<SourcingPlanResponse> SourcingPlans,
    IReadOnlyList<CapitalPlanWarningResponse> Warnings,
    string OfftakeDepositRule,
    string OperatorSkinInGameNote,
    FeedPlanSummaryResponse? FeedPlan = null,
    SeedPlanSummaryResponse? SeedPlan = null);

public sealed class CostItemRequest : IValidatableObject
{
    [Required, RegularExpression("^(Seed|Feed|Utilities|Labour|MortalityReserve|Depreciation|Other|Contingency)$")]
    public string Category { get; set; } = "";
    [Required, StringLength(200)] public string Description { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999.999")] public decimal Quantity { get; set; }
    [Required, StringLength(20)] public string Unit { get; set; } = "";
    [Range(typeof(long), "0", "999999999999999999")] public long UnitPrice { get; set; }
    [StringLength(300)] public string? Basis { get; set; }
    /// <summary>Batch (Lô chịu, mặc định), Executor (người nuôi tự chịu), Supplier.</summary>
    [RegularExpression("^(Batch|Executor|Supplier)$")] public string CostBearer { get; set; } = "Batch";

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (decimal.Round(Quantity, 3) != Quantity)
            yield return new("Số lượng có tối đa 3 chữ số thập phân.", [nameof(Quantity)]);
    }
}

public sealed class MilestoneRequest
{
    [Range(1, 20)] public byte No { get; set; }
    /// <summary>Receipt (nhận cua xong), MidCycle (giữa vụ), Settlement (quyết toán), Contingency (dự phòng sự cố), Custom.</summary>
    [Required, RegularExpression("^(Receipt|MidCycle|Settlement|Contingency|Custom)$")] public string Kind { get; set; } = "";
    [Required, StringLength(100)] public string Name { get; set; } = "";
    [Range(typeof(decimal), "0.01", "100")] public decimal Pct { get; set; }
    [StringLength(300)] public string? UnlockCondition { get; set; }
}

/// <summary>Admin tạo lô T (CrabShare mua bán) hoặc lô A (nhà cung cấp bán thẳng, CrabShare thu hoa hồng) (BR-018, BR-020).</summary>
public sealed class AdminBatchRequest
{
    [Required, RegularExpression("^(T|A)$")] public string BatchMode { get; set; } = "";
    /// <summary>Hộ nuôi hoặc trại đối tác vận hành nhận hàng, kiểm phẩm, lưu giữ cho Lô.</summary>
    [Range(1, long.MaxValue)] public long OperatorId { get; set; }
    /// <summary>Lô A: nhà cung cấp được kết nối, là đơn vị thực hiện và bên bán pháp lý (BR-019, BR-025).</summary>
    public long? SupplierPartyId { get; set; }
    /// <summary>Lô A: tỷ lệ hoa hồng theo hợp đồng đại lý (BR-201).</summary>
    [Range(typeof(decimal), "0", "100")] public decimal? CommissionPct { get; set; }
    [Required] public BatchRequest Terms { get; set; } = new();
}

public sealed class ApproveBatchRequest
{
    /// <summary>Lô P: thời điểm mở và hạn gọi vốn.</summary>
    public DateTimeOffset? FundingOpenAt { get; set; }
    public DateTimeOffset? FundingDeadline { get; set; }
    /// <summary>Lô P: Admin có thể tinh chỉnh ngày nhận hàng dự kiến sau hạn gọi vốn (BR-050).</summary>
    public DateOnly? ExpectedReceiptDate { get; set; }
    /// <summary>Lô T, A: hạn nhận đặt trước (BR-085).</summary>
    public DateTimeOffset? PreorderDeadline { get; set; }
}

/// <summary>Một phần của Lô mà Admin thấy sai, kèm góp ý. Section: Plan (kế hoạch nuôi), Costs (chi phí), Prices (giá bán), Share (chia lời), Other (vấn đề khác).</summary>
public sealed record BatchReviewIssue(
    [Required, RegularExpression("^(Plan|Costs|Prices|Share|Other)$")] string Section,
    [Required, StringLength(300)] string Note);

/// <summary>Admin chỉ ra từng phần sai qua <see cref="Issues"/>. <see cref="Reason"/> là ghi chú chung, bắt buộc khi không chọn phần nào.</summary>
public sealed class RejectBatchRequest : IValidatableObject
{
    [StringLength(300)] public string? Reason { get; set; }
    [MaxLength(5)] public List<BatchReviewIssue>? Issues { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (string.IsNullOrWhiteSpace(Reason) && Issues is not { Count: > 0 })
            yield return new ValidationResult("Hãy chọn phần cần sửa và ghi góp ý.", [nameof(Issues)]);
        if (Issues is { } issues && issues.Select(i => i.Section).Distinct().Count() != issues.Count)
            yield return new ValidationResult("Mỗi phần chỉ góp ý một lần.", [nameof(Issues)]);
    }
}

public sealed class CancelBatchRequest
{
    [Required, StringLength(300)] public string Reason { get; set; } = "";
}

public sealed class CostActualRequest
{
    [Range(1, long.MaxValue)] public long CostItemId { get; set; }
    [Range(typeof(long), "1", "999999999999999999")] public long Amount { get; set; }
    public DateOnly IncurredOn { get; set; }
    /// <summary>Ảnh hoặc bản chụp chứng từ đã tải lên (bằng chứng loại Invoice), hoặc số chứng từ.</summary>
    public long? DocumentEvidenceId { get; set; }
    [StringLength(100)] public string? DocumentRef { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

/// <summary>Q tìm theo tên Lô, tên trại, mã Lô; from/to là ngày dự kiến nhận cua.</summary>
public sealed class BatchListQuery : DatedSearchQuery
{
    [RegularExpression("^(Draft|PendingApproval|NeedsRevision|Rejected|Funding|Cancelled|Sourcing|Stocked|InProduction|Harvesting|Selling|ClosingNoStock|Liquidating|AwaitingSettlement|Settling|Settlement|Closed)$")]
    public string? Status { get; set; }
    [RegularExpression("^(P|T|A)$")] public string? BatchMode { get; set; }
    [RegularExpression("^(FatteningMudCrab|RoeCrab|YoungFemaleCrab|OilRoeCrab)$")] public string? CrabType { get; set; }
    /// <summary>Lọc theo giai đoạn (gộp nhiều trạng thái); bỏ qua khi đã có Status.</summary>
    [RegularExpression("^(Prep|Funding|Farming|Selling|Done)$")] public string? Phase { get; set; }

    public static readonly IReadOnlyDictionary<string, string[]> PhaseStatuses = new Dictionary<string, string[]>
    {
        ["Prep"] = ["Draft", "PendingApproval", "NeedsRevision"],
        ["Funding"] = ["Funding", "Sourcing", "Stocked"],
        ["Farming"] = ["InProduction", "Harvesting"],
        ["Selling"] = ["Selling", "ClosingNoStock", "Liquidating", "AwaitingSettlement", "Settling", "Settlement"],
        ["Done"] = ["Closed", "Rejected", "Cancelled"],
    };

    public string[]? PhaseStatusList() => Status == null && Phase != null && PhaseStatuses.TryGetValue(Phase, out var s) ? s : null;
}

public sealed record SpecResponse(long SpecId, string SpecCode, string CrabType, string SizeCode, string GradeCode, string LiveCondition, string Name,
    long? RefMinPricePerKg = null, long? RefMaxPricePerKg = null, decimal? RefMapePct = null,
    decimal? WeightFromG = null, decimal? WeightToG = null, string? WeightBoundary = null, int? ConversionWeightG = null);
public sealed record OfferResponse(long OfferId, string SpecCode, string SpecName, string SizeCode, string GradeCode, long PricePerKg,
    int ConversionWeightG, int OfferedQuantity, long? RefMinPricePerKg = null, long? RefMaxPricePerKg = null, decimal? RefMapePct = null);
public sealed record RemunerationTierResponse(byte TierNo, decimal SurvivalFromPct, decimal SurvivalToPct, decimal RatePct);
public sealed record CostItemResponse(long CostItemId, string Category, string Description, decimal Quantity, string Unit, long UnitPrice,
    long Amount, string? Basis, string? CostBearer, long ActualAmount, CostItemAssessmentResponse? Assessment = null);
public sealed record MilestoneResponse(byte No, string Kind, string Name, decimal Pct, string UnlockCondition, long? PlannedAmount);
public sealed record CostPlanResponse(short VersionNo, string Status, long Total, long CostPerCrab, long LockedTotal,
    IReadOnlyList<CostItemResponse> Items, IReadOnlyList<MilestoneResponse> Milestones, DateTimeOffset? LockedAt,
    CostPlanAssessmentResponse? Assessment = null, decimal? SeedWeightTolerancePct = null);
public sealed record PartyRefResponse(long PartyId, string PartyCode, string LegalName);
public sealed record SupplierRefResponse(long PartyId, string PartyCode, string LegalName, string? Phone, string VerificationStatus);
public sealed record SiteRefResponse(long SiteId, string SiteCode, string Name, string AddressLine, decimal? Latitude, decimal? Longitude);

public sealed class SubmitBatchRequest
{
    public int? TermsVersion { get; set; }
    public bool? SupplierTermsConfirmed { get; set; }
    /// <summary>Phiên bản mẫu hợp đồng mà người tạo Lô đã đọc hết trước khi gửi duyệt; ghi vào nhật ký.</summary>
    [StringLength(40)] public string? ContractReadVersion { get; set; }
}

public sealed class UploadSupplierAgreementRequest
{
    [Required] public Microsoft.AspNetCore.Http.IFormFile? File { get; set; }
    public DateOnly? PriceValidUntil { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

public sealed class ReconfirmSupplierTermsRequest
{
    [Required] public Microsoft.AspNetCore.Http.IFormFile? File { get; set; }
    [Required] public DateOnly? PriceValidUntil { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

public sealed class VerifySupplierTermsRequest
{
    [StringLength(300)] public string? Note { get; set; }
}

public sealed record SupplierTermsSummaryResponse(
    int TermsVersion,
    long? SupplierPartyId,
    string? SupplierName,
    string? SupplierVerificationStatus,
    bool SupplierRoleActive,
    string? InputWeightBracketId,
    int? InputMinWeightG,
    int? InputMaxWeightG,
    int? InputRepresentativeWeightG,
    long? PricePerKgVnd,
    long? PlannedSeedBudgetVnd,
    int? ReplacementWindowHours,
    int? CreditDays,
    DateOnly? PriceValidUntil,
    long? AgreementDocId,
    string? AgreementDocUrl,
    string? AgreementStatus,
    string? AgreementNote,
    DateTimeOffset? AgreedAt,
    DateTimeOffset? VerifiedAt);

public sealed record BatchResponse(
    string BatchCode, string BatchMode, string Status, string Title, string CrabType, long OperatorId,
    PartyRefResponse? Executor, int PlannedQuantity, int? FundedQuantity, bool HasHolding, short? HoldingDays, short RestockCutoffDays,
    int? ExpectedAvgWeightG, string? ExpectedGrade, short? SaleDays, decimal? DeliveryRadiusKm, SiteRefResponse? DispatchSite,
    DateOnly? ExpectedReceiptDate, long TargetCapital, long MinViableCapital, string? MinViableBasis, long MinContribution,
    decimal? SurvivalThresholdPct, decimal? BaseRemunerationPct, IReadOnlyList<RemunerationTierResponse> RemunerationTiers,
    long? FloorPricePerKg, PartyRefResponse? OfftakeBuyer, string SettlementBasis, decimal? PlatformFeeRatePct,
    IReadOnlyList<OfferResponse> Offers, CostPlanResponse? CostPlan,
    DateTimeOffset? FundingOpenAt, DateTimeOffset? FundingDeadline, DateTimeOffset? PreorderDeadline,
    string? RejectionReason, string? CancelReason, bool CanEdit, bool CanSubmit, bool CanCancel, long FarTrancheMinVnd, bool AllowLocalRemainder,
    decimal? MinPreorderRatioPct, short SourcingLeadDays = 3, SupplierRefResponse? PlannedSupplier = null,
    string SourcingPolicy = "Legacy", bool AllowRestock = true,
    byte SourcingTermsVersion = 1,
    SupplierTermsSummaryResponse? SupplierTerms = null,
    int? MinPlannedQuantity = null,
    long ContingencyBudgetVnd = 0,
    string? SeedPayoutMode = null,
    CapitalPlanSummaryResponse? CapitalPlanSummary = null,
    decimal? Grade2DiscountPct = null,
    IReadOnlyList<BatchReviewIssue>? ReviewIssues = null);
