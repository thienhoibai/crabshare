using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CrabShare.Api.Common.Paging;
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
    /// <summary>Khách xác nhận cam kết giao xa; bắt buộc khi điểm nhận cách điểm xuất hàng hơn 50 km.</summary>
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
    /// <summary>Hạng tối thiểu chấp nhận: chỉ còn G1 (đạt); SPECIAL của bản cũ được tính như G1.</summary>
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
    long? DeliveryFee = null, DateTimeOffset? PromisedAt = null, DateTimeOffset? ProposedAt = null, string? ScheduleReason = null, Guid? ScheduleVersion = null, long? ScheduleRefund = null,
    /// <summary>Từ mốc này khách được huỷ đợt vì trại trễ và nhận lại đủ cọc; null khi đợt chưa tính trễ.</summary>
    DateTimeOffset? LateFrom = null,
    /// <summary>Đang trễ và khách bấm huỷ nhận lại cọc được ngay.</summary>
    bool CanCancelLate = false,
    /// <summary>
    /// Giờ đang đề nghị là giờ chốt lại sau phân hạng: đồng ý hoặc chọn giờ khác trước hạn này, im lặng thì theo giờ của trại.
    /// Null khi là đổi lịch thường (không đồng ý thì huỷ đợt, nhận lại cọc).
    /// </summary>
    DateTimeOffset? ScheduleReplyDueAt = null,
    /// <summary>Trại xin huỷ đợt từ lúc này và đang chờ Quản trị viên duyệt; khách chưa huỷ đơn được để không mất cọc oan.</summary>
    DateTimeOffset? FarmCancelRequestedAt = null);
public sealed record DepositPaymentResponse(long PaymentRequestId, string ReferenceCode, long Amount, string QrContent, DateTimeOffset ExpiresAt,
    string BatchAccountNo, string Status);
public sealed record DeliveryBasis(string OriginName, string OriginAddress, decimal OriginLat, decimal OriginLng,
    string DestinationAddress, decimal DestinationLat, decimal DestinationLng, decimal DistanceKm,
    string Pricing, long? QuoteId = null, IReadOnlyDictionary<byte, long>? Fees = null, long FarTrancheMinVnd = 0, bool LocalRemainderOrder = false);

/// <summary>Đơn cũ có thể còn phụ phí giao đã ghi; đơn mới không có phụ phí (quyết định 05/12/2026).
/// OutsideRadius: đơn giao xa hơn 50 km và khách đã xác nhận cam kết ghi trong DeliveryTerms.
/// WrongDepositReceived: tổng tiền khách đã chuyển sai số cọc, đã lập lệnh hoàn.
/// BatchTitle: tên Lô người nuôi đặt (vd "Cua gạch Long Bình — đợt tháng 11"), để khách nhận ra Lô thay vì đọc mã Lô.</summary>
public sealed record PreorderResponse(string OrderNo, string BatchCode, string BatchMode, string Status, long EstimatedValue, decimal DepositRatePct,
    long DepositAmount, int ConvertedCrabs, DateTimeOffset PlacedAt, DateTimeOffset? HoldExpiresAt, DateTimeOffset? DepositedAt,
    DateTimeOffset? ConfirmedAt, string DeliveryAddress, decimal? DeliveryDistanceKm, IReadOnlyList<PreorderLineResponse> Lines,
    IReadOnlyList<TrancheResponse> Tranches, DepositPaymentResponse? Deposit, string? CancelReason,
    bool OutsideRadius = false, string? DeliveryTerms = null, long? DeliveryFeeTotal = null, string? RecipientName = null, string? RecipientPhone = null, string? BackupRecipientPhone = null, DeliveryBasis? DeliveryBasis = null, DateOnly? EarliestDeliveryDate = null,
    string? BatchTitle = null, bool IsPrepaidResale = false, DateTimeOffset? CancellationClosesAt = null, long? CancellationDepositLoss = null, string? ResalePaymentStatus = null,
    long? WrongDepositReceived = null, bool IsWholesale = false,
    /// <summary>Tiền hàng đã nhận mà chưa trả của đơn đã mất cọc; null khi không nợ.</summary>
    long? UnpaidDebt = null);

/// <summary>Bộ lọc đơn của khách. State Open = còn việc phải làm hoặc còn nợ, Closed = các đơn còn lại. Q tìm theo mã đơn, tên Lô, tên trại, mã Lô; from/to là ngày đặt.</summary>
public sealed class CustomerOrderQuery : DatedSearchQuery
{
    [AllowedValues(null, "Offtake", "Direct")] public string? Kind { get; set; }
    [AllowedValues(null, "Open", "Closed")] public string? State { get; set; }
    [StringLength(20)] public string? BatchCode { get; set; }
}

/// <param name="Open">Số đơn đang xử lý theo loại đơn và Lô đang chọn, không theo State và Q.</param>
/// <param name="Closed">Số đơn đã xong, cùng phạm vi với Open.</param>
public sealed record CustomerOrderPage(IReadOnlyList<PreorderResponse> Items, int Page, int PageSize, int Total, int Open, int Closed);

/// <summary>Bộ lọc đơn đặt trước của hộ nuôi. Q tìm theo mã đơn, tên và số điện thoại người nhận, tên Lô, mã Lô; from/to là ngày đặt.</summary>
public sealed class OperatorOrderQuery : DatedSearchQuery
{
    [StringLength(20)] public string? BatchCode { get; set; }
    [StringLength(20)] public string? Status { get; set; }
}

/// <summary>Số liệu của mọi đơn thuộc Lô đang chọn (hoặc mọi Lô), không theo trạng thái và từ khoá. Holding là đơn đang giữ hàng.</summary>
public sealed record OperatorOrderSummary(int OrderCount, int HoldingCount, int HoldingCrabs, long HoldingValue);
public sealed record OperatorOrderPage(IReadOnlyList<PreorderResponse> Items, int Page, int PageSize, int Total, OperatorOrderSummary Summary);

/// <summary>LongDistance: cách điểm xuất hàng hơn 50 km, khách phải xác nhận Commitment trước khi đặt.</summary>
public sealed record DeliveryAreaResponse(decimal? DistanceKm, decimal DeliveryRadiusKm, bool HasCoordinates, bool LongDistance, bool ExceedsDeliveryLimit,
    string DispatchSiteName, string DispatchAddress, decimal DispatchLatitude, decimal DispatchLongitude, string Commitment, decimal? ExactDistanceKm = null);

public sealed record SpecAvailability(string SpecCode, string SpecName, long PricePerKg, int ConversionWeightG, int OfferedQuantity, int Committed, int Remaining);
public sealed record AvailabilityResponse(string BatchCode, bool AcceptingPreorders, int SellableCrabs, int CommittedCrabs, int RemainingCrabs,
    IReadOnlyList<SpecAvailability> Specs, int MinOrderCrabs, decimal DepositRatePct, int HoldMinutes, DateOnly? EarliestDeliveryDate = null, long FarTrancheMinVnd = 0, bool AllowLocalRemainder = false,
    decimal MaxOfftakePct = 100);
