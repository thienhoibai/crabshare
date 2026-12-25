using System.ComponentModel.DataAnnotations;

namespace CrabShare.Api.Features.Quality;

public static class HarvestIncidentKinds
{
    public const string NoConfirmedQc = "NoConfirmedQc";
    public const string QcNoShow = "QcNoShow";
    public const string QcUnavailable = "QcUnavailable";
    public const string LocationCheck = "LocationCheck";
    public const string SiteNotReady = "SiteNotReady";
    public const string FarmerAbsent = "FarmerAbsent";
    public const string Interruption = "Interruption";
    public const string Handover = "Handover";
    public const string RescheduleRequest = "RescheduleRequest";
    public const string VisitMissed = "VisitMissed";
    public const string MissingCrab = "MissingCrab";
    public const string DeathReport = "DeathReport";

    public static string Label(string kind) => kind switch
    {
        NoConfirmedQc => "Chưa có người kiểm nhận lịch",
        QcNoShow => "Người kiểm chưa đến",
        QcUnavailable => "Người kiểm xin trả lịch",
        LocationCheck => "Chờ xác minh vị trí điểm danh",
        SiteNotReady => "Trại chưa sẵn sàng",
        FarmerAbsent => "Người nuôi vắng mặt",
        Interruption => "Buổi kiểm bị gián đoạn",
        Handover => "Cần bàn giao buổi kiểm",
        RescheduleRequest => "Người nuôi xin đổi lịch",
        VisitMissed => "Quá khung hẹn mà chưa thu hoạch",
        MissingCrab => "Không tìm thấy cua trong hộp",
        DeathReport => "Người nuôi báo cua chết",
        _ => kind,
    };
}

/// <summary>Kết quả điểm danh: CheckedIn (đã có mặt) hoặc PendingVerification (chờ Admin xác minh vị trí).</summary>
public sealed record GradingCheckInResult(string BatchCode, DateTimeOffset? ArrivedAt, string Status, int? DistanceM, long? IncidentId);

public sealed record HarvestProgress(int Total, int Decided, int AwaitingReview, int AwaitingSecondQc, int NotMeasured, int Measuring, int Verifying, int Lost);

public sealed record HarvestLocationInfo(decimal? Latitude, decimal? Longitude, int? AccuracyM, int? DistanceM, string? Reason);

public sealed record HarvestIncidentView(
    long Id, string BatchCode, string Kind, string KindLabel, string Status, string Severity,
    DateTimeOffset OpenedAt, DateTimeOffset? DueAt, bool Overdue, DateTimeOffset? AcknowledgedAt,
    string ReporterRole, string? Note, string? CrabCode, string? SlotCode, bool HasPhoto,
    string? ExplanationChoice, string? ExplanationNote, bool HasExplanationPhoto, DateTimeOffset? ExplainedAt, DateTimeOffset? ExplanationDueAt,
    string? Resolution, string? ResolutionNote, string? Cause, DateTimeOffset? ResolvedAt,
    DateOnly? RequestedDate, string? RequestedSlotCode, long? AssignmentId, int ScheduleVersion,
    HarvestLocationInfo? Location);

/// <summary>Trạng thái buổi QC thu hoạch của một Lô, kèm quyền thao tác của người đang xem. API kiểm lại mọi điều kiện khi ghi.</summary>
public sealed record HarvestVisitView(
    string BatchCode, string BatchStatus, bool Applies,
    DateOnly? ScheduledDate, string? SlotCode, string? SlotLabel, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    string? SiteName, int ScheduleVersion,
    long? AssignmentId, string? QcName, string? ResponseStatus, DateTimeOffset? ResponseDueAt, DateTimeOffset? ArrivedAt, string? ArrivalMethod,
    bool ArrivedToday, bool VerificationPending, DateTimeOffset? HarvestStartedAt,
    bool Paused, string? PauseReason, string? PauseNote, DateTimeOffset? PausedAt, DateTimeOffset? WaitUntil,
    bool CanRespond, bool CanCheckIn, DateTimeOffset? CheckInOpensAt, bool CanStartHarvest, string? StartBlockedReason,
    bool CanMeasure, bool CanDecide, bool CanPause, bool CanResume, bool CanReportQcMissing, bool CanReportInterruption,
    bool CanRequestReschedule, bool CanReportMissingCrab, bool CanReportSiteIssue,
    HarvestProgress Progress, IReadOnlyList<HarvestIncidentView> Incidents);

public sealed record HarvestRespondRequest
{
    /// <summary>Accept, Decline hoặc Return (trả lại lịch đã nhận).</summary>
    [Required, RegularExpression("^(Accept|Decline|Return)$")] public string Action { get; set; } = "";
    [MaxLength(500)] public string? Reason { get; set; }
    public int? ScheduleVersion { get; set; }
}

public sealed record HarvestCheckInRequest
{
    public long? AssignmentId { get; set; }
    public int? ScheduleVersion { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public int? AccuracyM { get; set; }
    public DateTimeOffset? SampledAt { get; set; }
    /// <summary>Vị trí không đạt thì gửi yêu cầu để Admin xác minh.</summary>
    public bool RequestVerification { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
}

public sealed record HarvestPauseRequest
{
    [Required, RegularExpression("^(Break|Station|PowerCut|Handover|Other)$")] public string Reason { get; set; } = "";
    [MaxLength(500)] public string? Note { get; set; }
}

public sealed record HarvestReportRequest
{
    [Required, RegularExpression("^(QcNoShow|Interruption|RescheduleRequest|SiteNotReady|FarmerAbsent)$")] public string Kind { get; set; } = "";
    [MaxLength(500)] public string? Note { get; set; }
    public DateOnly? RequestedDate { get; set; }
    [MaxLength(20)] public string? RequestedSlotCode { get; set; }
}

public sealed class MissingCrabRequest
{
    [Required, MaxLength(20)] public string CrabCode { get; set; } = "";
    /// <summary>Hộp mà người kiểm đang đứng trước. Con cua đã đổi sang hộp khác thì phải đối chiếu lại, không mở sự cố.</summary>
    [Required, MaxLength(20)] public string SlotCode { get; set; } = "";
    [MaxLength(500)] public string? Note { get; set; }
    /// <summary>Ảnh chụp trực tiếp hộp trống, thấy rõ mã hộp.</summary>
    public IFormFile? Photo { get; set; }
}

public sealed class HarvestExplanationRequest
{
    [Required, RegularExpression("^(Found|MovedNotSynced|NotFound|Other)$")] public string Choice { get; set; } = "";
    [MaxLength(500)] public string? Note { get; set; }
    public IFormFile? Photo { get; set; }
}

/// <summary>Kết luận của người kiểm về một báo cáo cua chết của người nuôi.</summary>
public sealed record DeathVerdictRequest
{
    /// <summary>true: cua đã chết. false: không xác nhận, con cua trở lại bước kiểm trước đó.</summary>
    [Required] public bool? Confirmed { get; set; }
    /// <summary>Bắt buộc khi không xác nhận: ghi điều đã thấy ở hộp.</summary>
    [MaxLength(500)] public string? Note { get; set; }
}

public sealed record HarvestResolveRequest
{
    [Required, MaxLength(30)] public string Action { get; set; } = "";
    [MaxLength(500)] public string? Note { get; set; }
    [RegularExpression("^(Qc|Farm|System|ForceMajeure)$")] public string? Cause { get; set; }
    public DateTimeOffset? ExpectedArrivalAt { get; set; }
    public DateTimeOffset? RecheckAt { get; set; }
    public long? QcUserId { get; set; }
    public DateOnly? Date { get; set; }
    [MaxLength(20)] public string? SlotCode { get; set; }
    public long? SiteId { get; set; }
    public long? ExpectedAssignmentId { get; set; }
    public DateTimeOffset? FollowUpAt { get; set; }
}

public sealed record HarvestReplaceQcRequest
{
    public long ExpectedAssignmentId { get; set; }
    public long? QcUserId { get; set; }
    [Required, MaxLength(500)] public string Reason { get; set; } = "";
}

public sealed record HarvestRescheduleRequest
{
    public DateOnly Date { get; set; }
    /// <summary>Để trống là điều phối khẩn, không giới hạn khung giờ.</summary>
    [MaxLength(20)] public string? SlotCode { get; set; }
    [Required, MaxLength(500)] public string Reason { get; set; } = "";
    public int? ScheduleVersion { get; set; }
    public long? SiteId { get; set; }
    public long? QcUserId { get; set; }
}
