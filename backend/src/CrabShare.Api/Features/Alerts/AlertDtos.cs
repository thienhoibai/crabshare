using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Alerts;

public enum AlertType { Mortality, WaterQuality, MilestoneDelay, LowStock, DataSilence, EvidenceFlag, DeviceOffline, NoCrabDetected, MissingCareLog, HarvestDue, HarvestOverdue, TransportLoss, SurvivalVote }
public enum AlertSeverity { Low, Medium, High, Critical }

public sealed record AlertResponse(long Id, string BatchCode, string FarmName, string Type, string Severity,
    string Message, DateTimeOffset RaisedAt, DateTimeOffset AckDeadline, string Status,
    DateTimeOffset? AcknowledgedAt, long? AcknowledgedBy, string? ResponseNote, DateTimeOffset? EscalatedAt,
    string? ResolutionNote = null, string? ResolutionDecision = null, string? BatchTitle = null);

public sealed class AlertFilter
{
    [RegularExpression("^(Open|Acknowledged|Escalated|Resolved)$")]
    public string? Status { get; init; }
}

public sealed class AcknowledgeAlertRequest
{
    [Required, StringLength(300), RegularExpression(@"[\s\S]*\S[\s\S]*", ErrorMessage = "Vui lòng ghi cách xử lý cảnh báo.")]
    public string ResponseNote { get; init; } = "";
}

/// <summary>Bộ lọc cảnh báo của hộ nuôi. Group Open = chưa đóng (gồm cả cảnh báo đã chuyển Admin). Q tìm theo tên Lô, mã Lô, nội dung; from/to là ngày phát sinh.</summary>
public sealed class AlertListQuery : DatedSearchQuery
{
    /// <summary>Loại cảnh báo, ví dụ WaterQuality, Mortality.</summary>
    [StringLength(40)] public string? Type { get; set; }
    [RegularExpression("^(Low|Medium|High|Critical)$")] public string? Severity { get; set; }
    [AllowedValues(null, "Open", "Acknowledged", "Resolved")]
    public string? Group { get; set; }
}

public sealed record AlertPage(IReadOnlyList<AlertResponse> Items, int Page, int PageSize, int Total, IReadOnlyList<StatusCount> Statuses);

/// <summary>Bộ lọc cảnh báo của Admin. Q tìm theo số cảnh báo, tên Lô, mã Lô, tên trại, nội dung; from/to là ngày phát sinh.</summary>
public sealed class AdminAlertFilter : DatedSearchQuery
{
    [RegularExpression("^(Open|Acknowledged|Escalated|Resolved)$")]
    public string? Status { get; init; } = "Escalated";
    [RegularExpression("^(Low|Medium|High|Critical)$")]
    public string? Severity { get; init; }
    /// <summary>Loại cảnh báo, ví dụ WaterQuality, Mortality.</summary>
    [StringLength(40)]
    public string? Type { get; init; }
}

public sealed class ResolveAlertRequest
{
    [Required, StringLength(300), RegularExpression(@"[\s\S]*\S[\s\S]*", ErrorMessage = "Vui lòng ghi kết quả xử lý cảnh báo.")]
    public string Note { get; init; } = "";
    /// <summary>Bắt buộc với cảnh báo chết hàng loạt: Continue (tiếp tục) hoặc Stop (dừng / chuyển thanh lý).</summary>
    [RegularExpression("^(Continue|Stop)$")]
    public string? Decision { get; init; }
}

/// <summary>Ngưỡng cấu hình cho Production/Catalog; không giả định mọi loại cua cùng ngưỡng.</summary>
public sealed class AlertThresholds
{
    public decimal PhMin { get; init; } = 7.5m;
    public decimal PhMax { get; init; } = 8.5m;
    public decimal WaterTempMinC { get; init; } = 25m;
    public decimal WaterTempMaxC { get; init; } = 32m;
    public decimal SalinityMinPpt { get; init; } = 10m;
    public decimal SalinityMaxPpt { get; init; } = 30m;
    public decimal MortalityPercent { get; init; } = 5m;
    public decimal LowStockKg { get; init; } = 10m;
}
