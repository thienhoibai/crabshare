using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>Một vòng thăm trại giữa vụ của Lô (V113). Lịch và biên bản thật vẫn nằm ở qc_record.</summary>
[Table("qc_visit_dispatch")]
public sealed class QcVisitDispatch
{
    [Key, Column("dispatch_id")] public long DispatchId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("round_no")] public int RoundNo { get; set; }
    [Column("round_key"), MaxLength(40), Unicode(false)] public string RoundKey { get; set; } = "";
    /// <summary>Waiting, Open, NeedsAdmin, Completed, Stopped.</summary>
    [Column("state"), MaxLength(20), Unicode(false)] public string State { get; set; } = "";
    [Column("reason"), MaxLength(30), Unicode(false)] public string? Reason { get; set; }
    [Column("eligible_at"), Precision(3)] public DateTimeOffset? EligibleAt { get; set; }
    [Column("current_assignment_id")] public long? CurrentAssignmentId { get; set; }
    [Column("request_reason"), MaxLength(300)] public string? RequestReason { get; set; }
    [Column("requested_by")] public long? RequestedBy { get; set; }
    /// <summary>Admin thử lại lúc nào: các lần từ chối, quá hạn trước mốc này không còn loại QC khỏi vòng.</summary>
    [Column("search_reset_at"), Precision(3)] public DateTimeOffset? SearchResetAt { get; set; }
    [Column("escalated_at"), Precision(3)] public DateTimeOffset? EscalatedAt { get; set; }
    [Column("handled_by")] public long? HandledBy { get; set; }
    [Column("handled_at"), Precision(3)] public DateTimeOffset? HandledAt { get; set; }
    [ConcurrencyCheck, Column("version")] public int Version { get; set; } = 1;
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Sự cố lịch QC cần Admin xem (V113); mỗi vòng thăm có tối đa một dòng đang mở cho mỗi loại.</summary>
[Table("qc_visit_alert")]
public sealed class QcVisitAlert
{
    [Key, Column("alert_id")] public long AlertId { get; set; }
    [Column("dispatch_id")] public long DispatchId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    /// <summary>NoConfirmedQc, ReceiptPending, DataError, Anomaly, ReportMissing.</summary>
    [Column("kind"), MaxLength(20), Unicode(false)] public string Kind { get; set; } = "";
    /// <summary>Normal, Early (từ E − 24 giờ), Urgent (từ E).</summary>
    [Column("level"), MaxLength(10), Unicode(false)] public string Level { get; set; } = "Normal";
    [Column("reason"), MaxLength(30), Unicode(false)] public string? Reason { get; set; }
    [Column("message"), MaxLength(500)] public string Message { get; set; } = "";
    [Column("eligible_at"), Precision(3)] public DateTimeOffset? EligibleAt { get; set; }
    [Column("opened_at"), Precision(3)] public DateTimeOffset OpenedAt { get; set; }
    [Column("urgent_at"), Precision(3)] public DateTimeOffset? UrgentAt { get; set; }
    [Column("closed_at"), Precision(3)] public DateTimeOffset? ClosedAt { get; set; }
    [Column("close_reason"), MaxLength(30), Unicode(false)] public string? CloseReason { get; set; }
}

/// <summary>Email lịch QC chờ gửi (V113), mỗi sự kiện và người nhận một dòng. Thông báo trên web là <see cref="UserNotification"/>.</summary>
[Table("qc_notice")]
public sealed class QcNotice
{
    [Key, Column("notice_id")] public long NoticeId { get; set; }
    [Column("event_key"), MaxLength(120), Unicode(false)] public string EventKey { get; set; } = "";
    [Column("recipient_user_id")] public long RecipientUserId { get; set; }
    [Column("kind"), MaxLength(30), Unicode(false)] public string Kind { get; set; } = "";
    [Column("batch_id")] public long? BatchId { get; set; }
    [Column("assignment_id")] public long? AssignmentId { get; set; }
    [Column("title"), MaxLength(200)] public string Title { get; set; } = "";
    [Column("body"), MaxLength(1500)] public string Body { get; set; } = "";
    [Column("link"), MaxLength(200), Unicode(false)] public string Link { get; set; } = "";
    /// <summary>Info, High.</summary>
    [Column("severity"), MaxLength(10), Unicode(false)] public string Severity { get; set; } = "Info";
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("sent_at"), Precision(3)] public DateTimeOffset? SentAt { get; set; }
    [Column("attempts")] public int Attempts { get; set; }
    /// <summary>Đang có tiến trình gửi thư này tới lúc nào; quá giờ thì tiến trình khác được gửi lại.</summary>
    [Column("claimed_until"), Precision(3)] public DateTimeOffset? ClaimedUntil { get; set; }
    [Column("last_error"), MaxLength(300)] public string? LastError { get; set; }
}
