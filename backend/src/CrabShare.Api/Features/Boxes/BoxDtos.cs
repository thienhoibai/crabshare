using System.ComponentModel.DataAnnotations;

namespace CrabShare.Api.Features.Boxes;

/// <summary>Khung lớn nhất của một kệ khi dựng mới, đổi kích thước hoặc nới thêm.</summary>
public static class BoxLimits
{
    public const int MaxTiers = 6;
    public const int MaxColumns = 10;
}

public sealed class BoxRangeRequest : IValidatableObject
{
    [Range(1, int.MaxValue)] public int From { get; set; }
    [Range(1, int.MaxValue)] public int To { get; set; }
    [Range(1, 30)] public int Width { get; set; } = 4;
    [MaxLength(10), RegularExpression(@"^[A-Za-z0-9 _-]+$")] public string? RowCode { get; set; }
    [Range(1, short.MaxValue)] public short? RackNo { get; set; }
    [Range(1, BoxLimits.MaxColumns)] public short? ColumnsPerTier { get; set; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (To < From) yield return new ValidationResult("Số cuối phải lớn hơn hoặc bằng số đầu.", [nameof(To)]);
        else if (ColumnsPerTier is > 0 and var cols && (long)To - From + 1 > (long)cols * BoxLimits.MaxTiers)
            yield return new ValidationResult($"Mỗi kệ tối đa {BoxLimits.MaxTiers} tầng, hãy chia dãy hộp sang kệ khác.", [nameof(To)]);
    }
}

public sealed class CreateBoxRequest
{
    [Required, MaxLength(30), RegularExpression(@"^[A-Za-z0-9 _-]+$")]
    public string SlotCode { get; set; } = "";
    [MaxLength(10), RegularExpression(@"^[A-Za-z0-9 _-]+$")] public string? RowCode { get; set; }
    [Range(1, short.MaxValue)] public short? RackNo { get; set; }
    [Range(1, 15)] public short? TierNo { get; set; }
    [Range(1, 50)] public short? ColumnNo { get; set; }
}

public sealed class UpdateBoxRequest
{
    [Required, RegularExpression("^(Available|Maintenance)$")] public string Status { get; set; } = "";
}

public sealed class BoxListQuery
{
    [RegularExpression("^(Available|Occupied|Maintenance)$")] public string? Status { get; set; }
    /// <summary>Số hộp, tên Lô hoặc mã Lô đang nuôi trong hộp. Từ chỉ gồm chữ số thì chỉ so với số hộp.</summary>
    [MaxLength(30)] public string? Search { get; set; }
    [MaxLength(20)] public string? BatchCode { get; set; }
}

/// <summary>Các trạng thái nuôi của một hộp trên sơ đồ.</summary>
public static class BoxPhases
{
    public const string Pattern = "^(Empty|Unnumbered|Growing|Graded|Allocated|Dead|Harvested|Maintenance)$";
}

public sealed class BoxRackIndexQuery
{
    /// <summary>Chỉ lấy kệ có hộp của Lô này và chỉ đếm hộp của Lô.</summary>
    [MaxLength(20)] public string? BatchCode { get; set; }
    /// <summary>Tính số hộp còn nhận cua được cho Lô này: hộp chưa thuộc Lô nào cộng hộp trống Lô đang giữ.</summary>
    [MaxLength(20)] public string? UsableFor { get; set; }
}

/// <summary>Trang của sơ đồ đếm theo kệ, không theo hộp: một kệ có tới 60 hộp nên mỗi trang tối đa 10 kệ.</summary>
public sealed class BoxRackPageQuery
{
    [Range(1, int.MaxValue)] public int Page { get; set; } = 1;
    [Range(1, 10)] public int PageSize { get; set; } = 2;
    /// <summary>Chỉ lấy kệ có hộp của Lô này; kệ vẫn trả đủ mọi hộp.</summary>
    [MaxLength(20)] public string? BatchCode { get; set; }
    /// <summary>Chỉ lấy kệ có hộp ở trạng thái này; kệ vẫn trả đủ mọi hộp.</summary>
    [RegularExpression(BoxPhases.Pattern)] public string? Phase { get; set; }
    /// <summary>Chỉ lấy kệ còn hộp nhận được cua của Lô này; kệ vẫn trả đủ mọi hộp.</summary>
    [MaxLength(20)] public string? UsableFor { get; set; }
    [MaxLength(10)] public string? RowCode { get; set; }
    /// <summary>Số kệ, hoặc số thứ tự nhóm khi <c>loose=true</c>.</summary>
    [Range(1, short.MaxValue)] public short? RackNo { get; set; }
    /// <summary>Chỉ lấy các nhóm hộp chưa xếp kệ.</summary>
    public bool Loose { get; set; }
}

public sealed class BoxFindQuery
{
    [Required, MaxLength(30)] public string Code { get; set; } = "";
    [MaxLength(20)] public string? BatchCode { get; set; }
    /// <summary>Trạng thái đang lọc: hộp khớp trạng thái được ưu tiên, không có thì vẫn trả hộp ở trạng thái khác.</summary>
    [RegularExpression(BoxPhases.Pattern)] public string? Phase { get; set; }
}

public sealed class WizardRowRequest
{
    [Required, MaxLength(10), RegularExpression(@"^[A-Za-z0-9_-]+$")]
    public string RowCode { get; set; } = "";
    [Range(1, 50)] public int RackCount { get; set; } = 1;
    [Range(1, short.MaxValue)] public short StartRackNo { get; set; } = 1;
    [Range(1, BoxLimits.MaxTiers)] public short TiersPerRack { get; set; } = 5;
    [Range(1, BoxLimits.MaxColumns)] public short ColumnsPerTier { get; set; } = 5;
    [MaxLength(60)] public string? RackName { get; set; }
}

public sealed class WizardAutoNumberRequest
{
    [Range(1, 1_000_000)] public int StartFrom { get; set; } = 1;
    [Range(1, 30)] public int Width { get; set; } = 1;
    [RegularExpression("^(Farm|Row|Rack)$")] public string Scope { get; set; } = "Farm";
    [RegularExpression("^(RowFirst|ColFirst)$")] public string Order { get; set; } = "RowFirst";
    [RegularExpression("^(LeftToRight|RightToLeft)$")] public string Horizontal { get; set; } = "LeftToRight";
    [RegularExpression("^(TopToBottom|BottomToTop)$")] public string Vertical { get; set; } = "TopToBottom";
    [MaxLength(10), RegularExpression(@"^[A-Za-z0-9_-]*$")] public string? Prefix { get; set; }
}

public sealed class WizardBoxesRequest : IValidatableObject
{
    [Required, RegularExpression("^(Create|Append|Replace)$")] public string Mode { get; set; } = "Create";
    [Required, MinLength(1), MaxLength(50)] public List<WizardRowRequest> Rows { get; set; } = [];
    public WizardAutoNumberRequest? AutoNumber { get; set; }
    [MaxLength(64)] public string? ExpectedLayoutVersion { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        long total = 0;
        var seenRows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows)
        {
            var code = row.RowCode.Trim();
            if (!seenRows.Add(code))
                yield return new ValidationResult($"Dãy {code} bị khai báo lặp.", [nameof(Rows)]);
            if (row.StartRackNo + row.RackCount - 1 > short.MaxValue)
                yield return new ValidationResult("Số kệ vượt giới hạn cho phép.", [nameof(Rows)]);
            total += (long)row.RackCount * row.TiersPerRack * row.ColumnsPerTier;
        }
        if (total is < 1 or > 2000)
            yield return new ValidationResult("Tổng số ô tạo mỗi lần phải từ 1 đến 2.000.", [nameof(Rows)]);
    }
}

public sealed class RenameRackRequest
{
    [Required, MaxLength(10), RegularExpression(@"^[A-Za-z0-9_-]+$")] public string RowCode { get; set; } = "A";
    [Range(1, short.MaxValue)] public short RackNo { get; set; }
    [MaxLength(60)] public string? RackName { get; set; }
    [MaxLength(64)] public string? ExpectedLayoutVersion { get; set; }
}

public sealed class ResizeRackRequest : IValidatableObject
{
    [Required, MaxLength(10), RegularExpression(@"^[A-Za-z0-9_-]+$")] public string RowCode { get; set; } = "A";
    [Range(1, short.MaxValue)] public short RackNo { get; set; }
    [Range(1, BoxLimits.MaxTiers)] public short TiersPerRack { get; set; } = 5;
    [Range(1, BoxLimits.MaxColumns)] public short ColumnsPerTier { get; set; } = 10;
    [MaxLength(60)] public string? RackName { get; set; }
    public WizardAutoNumberRequest? AutoNumber { get; set; }
    [MaxLength(64)] public string? ExpectedLayoutVersion { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if ((long)TiersPerRack * ColumnsPerTier is < 1 or > 2000)
            yield return new ValidationResult("Tổng số ô của kệ phải từ 1 đến 2.000.", [nameof(TiersPerRack), nameof(ColumnsPerTier)]);
    }
}

public sealed class BulkBoxItemPatch
{
    [Range(1, long.MaxValue)] public long SlotId { get; set; }
    public bool UpdateSlotCode { get; set; }
    [MaxLength(30)] public string? SlotCode { get; set; }
    [RegularExpression("^(Available|Maintenance)$")] public string? Status { get; set; }
}

public sealed class BulkUpdateBoxesRequest : IValidatableObject
{
    [MaxLength(64)] public string? ExpectedLayoutVersion { get; set; }
    public bool ConfirmOccupiedRename { get; set; }
    [Required, MinLength(1), MaxLength(2000)] public List<BulkBoxItemPatch> Updates { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        var seen = new HashSet<long>();
        foreach (var item in Updates)
        {
            if (!seen.Add(item.SlotId))
                yield return new ValidationResult($"Ô #{item.SlotId} bị gửi lặp trong một yêu cầu.", [nameof(Updates)]);
            if (!item.UpdateSlotCode && string.IsNullOrEmpty(item.Status))
                yield return new ValidationResult("Mỗi ô cập nhật phải đổi số hộp hoặc đổi trạng thái.", [nameof(Updates)]);
        }
    }
}

public sealed class RemoveBoxesRequest
{
    [Required, MinLength(1), MaxLength(2000)] public List<long> SlotIds { get; set; } = [];
    [MaxLength(64)] public string? ExpectedLayoutVersion { get; set; }
}

public sealed class AssignBoxPositionRequest
{
    [Required, MaxLength(10), RegularExpression(@"^[A-Za-z0-9_-]+$")] public string RowCode { get; set; } = "A";
    [Range(1, short.MaxValue)] public short RackNo { get; set; }
    [Range(1, 15)] public short TierNo { get; set; }
    [Range(1, 50)] public short ColumnNo { get; set; }
    [MaxLength(64)] public string? ExpectedLayoutVersion { get; set; }
}

public sealed record BoxEvidenceResponse(long Id, DateTimeOffset ReceivedAt, string ReviewStatus);
public sealed record BoxResponse(string SlotCode, string Status, string? RowCode, short? RackNo, short? TierNo, short? ColumnNo,
    string? BatchCode = null, BoxEvidenceResponse? LatestEvidence = null);
public sealed record BoxRangeResponse(int Created, string From, string To);

public sealed record BoxLayoutStats(
    int Total,
    int Numbered,
    int Unnumbered,
    int Occupied,
    int Available,
    int Maintenance,
    int DeadWaitingRestock,
    int Harvested);

public sealed record BoxLayoutItemResponse(
    long SlotId,
    string? SlotCode,
    string Status,
    string Phase,
    string? RowCode,
    short? RackNo,
    short? TierNo,
    short? ColumnNo,
    string? BatchCode,
    string? CrabCode,
    string? CrabCondition,
    decimal? CrabWeightG,
    DateTimeOffset? AssignedAt,
    string? DeadCrabCode,
    BoxEvidenceResponse? LatestEvidence,
    string? RackName = null);

public sealed record BoxLayoutResponse(
    int ApprovedSlotCapacity,
    string LayoutVersion,
    BoxLayoutStats Stats,
    IReadOnlyList<BoxLayoutItemResponse> Items);

/// <summary>Một kệ trong mục lục, hoặc một nhóm hộp chưa xếp kệ (<c>IsLoose</c>, không có dãy, tầng, cột).</summary>
/// <param name="Usable">Hộp đã đánh số, không bảo trì, chưa có cua và chưa thuộc Lô khác.</param>
/// <param name="Phases">Số hộp theo trạng thái nuôi; trạng thái không có hộp nào thì không có khoá.</param>
public sealed record BoxRackSummary(
    string? RowCode,
    short RackNo,
    bool IsLoose,
    string? RackName,
    int Tiers,
    int Columns,
    int Total,
    int Numbered,
    int Occupied,
    int Usable,
    IReadOnlyDictionary<string, int> Phases);

/// <param name="NextSlotNumber">Số hộp gợi ý tiếp theo: số lớn nhất đang dùng cộng một.</param>
/// <param name="UsableBoxes">Số hộp còn nhận cua được trong cả trại, không phụ thuộc bộ lọc Lô.</param>
public sealed record BoxRackIndexResponse(
    int ApprovedSlotCapacity,
    string LayoutVersion,
    int NextSlotNumber,
    int UsableBoxes,
    BoxLayoutStats Stats,
    IReadOnlyList<BoxRackSummary> Racks);

public sealed record BoxRackResponse(string? RowCode, short RackNo, bool IsLoose, IReadOnlyList<BoxLayoutItemResponse> Items);

/// <summary>Hộp nằm ở kệ nào, hoặc ở nhóm hộp chưa xếp kệ thứ mấy.</summary>
public sealed record BoxLocationResponse(long SlotId, string SlotCode, string Phase, string? RowCode, short RackNo, bool IsLoose);

/// <param name="Box">Null khi không có hộp nào khớp.</param>
public sealed record BoxFindResponse(BoxLocationResponse? Box);

public sealed record WizardBoxesResponse(int Created, int Total, string LayoutVersion);
public sealed record BulkUpdateBoxesResponse(int Updated, string LayoutVersion);
public sealed record RemoveBoxesResponse(int Removed, string LayoutVersion);
