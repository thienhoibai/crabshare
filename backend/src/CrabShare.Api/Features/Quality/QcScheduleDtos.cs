using System.ComponentModel.DataAnnotations;

namespace CrabShare.Api.Features.Quality;

/// <summary>Tình trạng một việc QC trên lịch, do máy chủ tính để mọi màn hình hiện giống nhau.</summary>
public static class QcScheduleStates
{
    /// <summary>Đã mời, chờ QC xác nhận.</summary>
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    /// <summary>Chỉ khi có sự kiện bắt đầu thật: đã tới nơi giao cua, đã kiểm con đầu tiên hoặc đã điểm danh tại trại.</summary>
    public const string InProgress = "InProgress";
    /// <summary>Đã nhận lịch nhưng quá giờ mà chưa có kết quả.</summary>
    public const string Overdue = "Overdue";
    /// <summary>Đã giao người nhưng chưa có khung giờ.</summary>
    public const string NoSlot = "NoSlot";
    /// <summary>Đề nghị đổi lịch đang chờ QC; lịch đã chốt vẫn là một dòng riêng và chỉ dòng đó được đếm.</summary>
    public const string Proposed = "Proposed";
    public const string Completed = "Completed";
    public const string Anomaly = "Anomaly";
    /// <summary>Đã thay người, đã hủy, bị từ chối hoặc hết hạn.</summary>
    public const string Ended = "Ended";
}

public sealed class QcScheduleQuery
{
    /// <summary>Ngày đầu (giờ Việt Nam); bỏ trống là hôm nay.</summary>
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    /// <summary>Tên Lô, tên trại hoặc mã Lô (đường dẫn trong thông báo dùng mã).</summary>
    [StringLength(100)] public string? Batch { get; set; }
    public long? QcUserId { get; set; }
    [StringLength(100)] public string? Site { get; set; }
    [StringLength(20)] public string? Kind { get; set; }
    /// <summary>Một giá trị của QcScheduleStates. NoSlot không phụ thuộc ngày đang xem.</summary>
    [StringLength(20)] public string? State { get; set; }
    [Range(1, int.MaxValue)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 50;
}

public sealed record QcScheduleItem(long AssignmentId, string BatchCode, string Kind, string? Purpose, string TargetType, string? TargetCode, string State,
    DateOnly? ScheduledDate, string? SlotCode, string? SlotLabel, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, string? SiteName, string? SiteAddress,
    long QcUserId, string QcName, string Status, string? ResponseStatus, DateTimeOffset? ResponseDueAt, DateTimeOffset? RespondedAt, int? AttemptNo,
    string? Source, DateTimeOffset AssignedAt, DateTimeOffset? CompletedAt, string? Reason, string? RoundKey, string? ReportNo);

/// <summary>Đếm theo toàn bộ kết quả lọc, không theo trang. Total không tính dòng đề nghị đổi lịch.</summary>
public sealed record QcScheduleTotals(int Total, int Pending, int Accepted, int InProgress, int Overdue, int NoSlot, int Proposed, int Completed, int Anomaly);

/// <summary>Việc cần Admin xử lý, luôn hiện dù đang xem ngày nào.</summary>
/// <param name="Kind">NoConfirmedQc, ReceiptPending, DataError, Anomaly, ReportMissing, Overdue, IncomingNeedsQc, NoSlot.</param>
/// <param name="Level">Urgent, Early hoặc Normal.</param>
public sealed record QcScheduleAttention(string Kind, string Level, string BatchCode, string Message, DateTimeOffset? EligibleAt, DateTimeOffset? OpenedAt,
    string? SiteName, long? AssignmentId, string? AssignmentKind, string? QcName, DateTimeOffset? ResponseDueAt, string? RoundKey, string? TargetCode,
    IReadOnlyList<string> AllowedActions);

public sealed record QcScheduleResponse(DateOnly From, DateOnly To, bool AutoAssignOn, QcScheduleTotals Totals, IReadOnlyList<QcScheduleAttention> Attention,
    IReadOnlyList<QcScheduleItem> Items, int Page, int PageSize, int Total);

/// <summary>Visit chỉ có với lịch thăm trại giữa vụ.</summary>
public sealed record QcScheduleDetail(QcScheduleItem Item, IReadOnlyList<QcScheduleItem> History, AdminVisitResponse? Visit);

public sealed record VisitAlertResponse(string Kind, string Level, string Message, DateTimeOffset OpenedAt, DateTimeOffset? UrgentAt, DateTimeOffset? ClosedAt, string? CloseReason);

/// <summary>State: NotDue khi Lô chưa tới kỳ, còn lại là trạng thái vòng thăm (Waiting, Open, NeedsAdmin, Completed, Stopped).</summary>
public sealed record AdminVisitResponse(string BatchCode, string State, string? Reason, string? ReasonText, int Version, string? RoundKey, int? RoundNo,
    bool AutoAssignOn, DateTimeOffset? HalfCycleAt, DateTimeOffset? EligibleAt, DateTimeOffset? SearchUntil, string? SiteName, string? SiteAddress,
    string? RequestReason, string? HandledByName, DateTimeOffset? HandledAt, QcScheduleItem? Current, IReadOnlyList<QcScheduleItem> History,
    IReadOnlyList<VisitAlertResponse> Alerts, IReadOnlyList<string> AllowedActions);

/// <summary>Lịch thăm trại dành cho chủ hộ. State: None (chưa có lịch được xác nhận), Scheduled, Cancelled, Completed.</summary>
public sealed record FarmVisitResponse(string State, DateOnly? ScheduledDate, string? SlotLabel, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    string? SiteName, string? SiteAddress, string? QcName);
