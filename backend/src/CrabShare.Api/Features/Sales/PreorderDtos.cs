using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CrabShare.Api.Features.Batches;

namespace CrabShare.Api.Features.Sales;

/// <summary>Đặt trước sỉ theo quy cách (BR-085…092, BR-234). Mỗi đơn chỉ chứa cua của một Lô.</summary>
public sealed class PreorderRequest : IValidatableObject
{
    [StringLength(100)] public string? RecipientName { get; set; }
    [StringLength(20)] public string? RecipientPhone { get; set; }
    [StringLength(20)] public string? BackupRecipientPhone { get; set; }
    [RegularExpression("^(Restaurant|Trader|Wholesaler|Agent|CentralKitchen|Other)$")]
    public string? CustomerType { get; set; }
    [Required, StringLength(20)] public string BatchCode { get; set; } = "";
    /// <summary>Một địa chỉ giao của khách dùng chung cho mọi đợt trong đơn. Bắt buộc có tọa độ để kiểm tra bán kính.</summary>
    [Range(1, long.MaxValue)] public long DeliverySiteId { get; set; }
    [Required] public List<PreorderLineRequest> Lines { get; set; } = [];
    /// <summary>Chia đơn thành các đợt giao (BR-234). Bỏ trống thì một đợt duy nhất.</summary>
    public List<TrancheRequest>? Tranches { get; set; }
    /// <summary>Mã báo phí giao ngoài bán kính đã được người nuôi chấp thuận.</summary>
    public long? DeliveryQuoteId { get; set; }
    /// <summary>Tổng phụ phí khách vừa xem, dùng để đối chiếu với biểu phí hiện hành trước khi giữ đơn.</summary>
    [Range(0, 5_000_000_000L)] public long? ExpectedDeliveryFeeTotal { get; set; }
    /// <summary>Khách đồng ý điều kiện và phụ phí giao ngoài bán kính của người nuôi.</summary>
    public bool AcceptDeliveryTerms { get; set; }
    public bool AcceptFreshnessRisk { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Lines is null || Lines.Count == 0)
            yield return new("Đơn cần ít nhất một dòng.", [nameof(Lines)]);
        else if (Lines.Select(l => l.SpecCode?.Trim().ToUpperInvariant()).Distinct().Count() != Lines.Count)
            yield return new("Mỗi quy cách chỉ một dòng.", [nameof(Lines)]);
    }
}

public sealed class PreorderLineRequest : IValidatableObject
{
    [Required, StringLength(40)] public string SpecCode { get; set; } = "";
    /// <summary>ByCount (theo số con) hoặc ByKg (theo kg) (BR-087).</summary>
    [Required, RegularExpression("^(ByCount|ByKg)$")] public string Mode { get; set; } = "ByCount";
    [Range(1, 100_000)] public int? QtyCrabs { get; set; }
    [Range(typeof(decimal), "0.001", "100000")] public decimal? QtyKg { get; set; }
    /// <summary>Hạng tối thiểu chấp nhận: SPECIAL hoặc G1.</summary>
    [RegularExpression("^(SPECIAL|G1)$")] public string? MinGrade { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Mode == "ByCount" && (QtyCrabs is null || QtyKg is not null))
            yield return new("Dòng đặt theo số con phải có số con, không có kg.", [nameof(QtyCrabs)]);
        if (Mode == "ByKg" && (QtyKg is null || QtyCrabs is not null))
            yield return new("Dòng đặt theo kg phải có số kg, không có số con.", [nameof(QtyKg)]);
        if (QtyKg is { } kg && decimal.Round(kg, 3) != kg)
            yield return new("Số kg có tối đa 3 chữ số thập phân.", [nameof(QtyKg)]);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class TrancheRequest
{
    [Range(1, 50)] public byte Seq { get; set; }
    public DateOnly DueDate { get; set; }
    public TimeOnly? ReceiveTime { get; set; }
    [Required] public List<TrancheLineRequest> Lines { get; set; } = [];
}

public sealed class TrancheLineRequest
{
    [Required, StringLength(40)] public string SpecCode { get; set; } = "";
    [Range(1, 100_000)] public int? QtyCrabs { get; set; }
    [Range(typeof(decimal), "0.001", "100000")] public decimal? QtyKg { get; set; }
}

public sealed class SplitTranchesRequest
{
    [Required] public List<TrancheRequest> Tranches { get; set; } = [];
}

public sealed class CancelPreorderRequest
{
    [StringLength(300)] public string? Reason { get; set; }
}

public sealed record PreorderLineResponse(long LineId, string SpecCode, string SpecName, string Mode, int? QtyCrabs, decimal? QtyKg,
    int ConvertedCrabs, long PricePerKg, int ConversionWeightG, string? MinGrade, decimal EstimatedKg, long EstimatedValue);
public sealed record TrancheLineResponse(string SpecCode, int? QtyCrabs, decimal? QtyKg, int ConvertedCrabs);
public sealed record TrancheResponse(long TrancheId, byte Seq, DateOnly DueDate, string Status, IReadOnlyList<TrancheLineResponse> Lines,
    long? DeliveryFee = null, DateTimeOffset? PromisedAt = null, DateTimeOffset? ProposedAt = null, string? ScheduleReason = null, Guid? ScheduleVersion = null, long? ScheduleRefund = null);
public sealed record DepositPaymentResponse(long PaymentRequestId, string ReferenceCode, long Amount, string QrContent, DateTimeOffset ExpiresAt,
    string BatchAccountNo, string Status);
public sealed record DeliveryBasis(string OriginName, string OriginAddress, decimal OriginLat, decimal OriginLng,
    string DestinationAddress, decimal DestinationLat, decimal DestinationLng, decimal DistanceKm,
    string Pricing, DeliveryFeeBand? Band, long? QuoteId, IReadOnlyDictionary<byte,long> Fees);

public sealed record PreorderResponse(string OrderNo, string BatchCode, string BatchMode, string Status, long EstimatedValue, decimal DepositRatePct,
    long DepositAmount, int ConvertedCrabs, DateTimeOffset PlacedAt, DateTimeOffset? HoldExpiresAt, DateTimeOffset? DepositedAt,
    DateTimeOffset? ConfirmedAt, string DeliveryAddress, decimal? DeliveryDistanceKm, IReadOnlyList<PreorderLineResponse> Lines,
    IReadOnlyList<TrancheResponse> Tranches, DepositPaymentResponse? Deposit, string? CancelReason,
    bool OutsideRadius = false, string? DeliveryTerms = null, long? DeliveryFeeTotal = null, string? RecipientName = null, string? RecipientPhone = null, string? BackupRecipientPhone = null, DeliveryBasis? DeliveryBasis = null, DateOnly? EarliestDeliveryDate = null);

public sealed record DeliveryAreaResponse(decimal? DistanceKm, decimal? DeliveryRadiusKm, bool HasCoordinates, bool RequiresDeliveryQuote, bool ExceedsDeliveryLimit,
    string DispatchSiteName, string DispatchAddress, decimal DispatchLatitude, decimal DispatchLongitude,
    long? FeePerTranche, IReadOnlyList<DeliveryFeeBand> FeeBands, decimal? ExactDistanceKm = null, bool TariffUnavailable = false)
{
    // Compatibility with clients that use this flag for the non-standard delivery flow.
    public bool OutsideRadius => ExactDistanceKm >= DeliveryRange.QuoteFromKm;
}

public sealed class DeliveryQuoteFee
{
    [Range(1, 50)] public byte Seq { get; set; }
    [Range(0, 100_000_000)] public long DeliveryFee { get; set; }
}

public sealed class DeliveryQuoteDecisionRequest
{
    public bool Accept { get; set; }
    [Required, StringLength(500, MinimumLength = 3)] public string Terms { get; set; } = "";
    public List<DeliveryQuoteFee>? Fees { get; set; }
}

public sealed record DeliveryQuoteResponse(long QuoteId, string BatchCode, string DeliveryAddress, decimal DistanceKm, string Status,
    DateTimeOffset? ExpiresAt, string? Terms, IReadOnlyList<DeliveryQuoteFee>? Fees, long? TotalDeliveryFee, long? OrderId,
    IReadOnlyList<PreorderLineRequest> Lines, IReadOnlyList<TrancheRequest> Tranches, long DeliverySiteId, decimal Latitude, decimal Longitude, decimal? OriginLatitude = null, decimal? OriginLongitude = null, bool NeedsNewOffer = false, long? PreviousTotalFee = null);

public sealed record SpecAvailability(string SpecCode, string SpecName, long PricePerKg, int ConversionWeightG, int OfferedQuantity, int Committed, int Remaining);
public sealed record AvailabilityResponse(string BatchCode, bool AcceptingPreorders, int SellableCrabs, int CommittedCrabs, int RemainingCrabs,
    IReadOnlyList<SpecAvailability> Specs, int MinOrderCrabs, decimal DepositRatePct, int HoldMinutes, DateOnly? EarliestDeliveryDate = null);
