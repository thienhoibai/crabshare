using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>V111 — Kế hoạch buổi QC thu hoạch của Lô lưu nuôi. Một dòng mỗi Lô, có cả khi chưa tìm được người kiểm.</summary>
[Table("harvest_visit")]
public sealed class HarvestVisit
{
    [Key, Column("harvest_visit_id")] public long HarvestVisitId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("scheduled_date")] public DateOnly ScheduledDate { get; set; }
    /// <summary>Null là buổi điều phối khẩn (thanh lý sớm, Admin gọi ngay): không giới hạn khung giờ.</summary>
    [Column("slot_code"), MaxLength(20), Unicode(false)] public string? SlotCode { get; set; }
    [Column("site_id")] public long? SiteId { get; set; }
    [Column("site_name"), MaxLength(200)] public string? SiteName { get; set; }
    [Column("site_latitude"), Precision(9, 6)] public decimal? SiteLatitude { get; set; }
    [Column("site_longitude"), Precision(9, 6)] public decimal? SiteLongitude { get; set; }
    [Column("schedule_version")] public int ScheduleVersion { get; set; } = 1;
    [Column("started_at"), Precision(3)] public DateTimeOffset? StartedAt { get; set; }
    [Column("paused_at"), Precision(3)] public DateTimeOffset? PausedAt { get; set; }
    /// <summary>Break, Station, PowerCut, Handover, Other.</summary>
    [Column("pause_reason"), MaxLength(20), Unicode(false)] public string? PauseReason { get; set; }
    [Column("pause_note"), MaxLength(500)] public string? PauseNote { get; set; }
    [Column("paused_by")] public long? PausedBy { get; set; }
    /// <summary>Hạn kiểm tra lại khi Admin quyết định chờ Nhân viên kiểm phẩm.</summary>
    [Column("wait_until"), Precision(3)] public DateTimeOffset? WaitUntil { get; set; }
    [Column("notified_t60_at"), Precision(3)] public DateTimeOffset? NotifiedT60At { get; set; }
    [Column("notified_t15_at"), Precision(3)] public DateTimeOffset? NotifiedT15At { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>V111 — Sự cố của buổi thu hoạch. Lịch sử thay đổi nằm ở nhật ký kiểm toán.</summary>
[Table("harvest_incident")]
public sealed class HarvestIncident
{
    [Key, Column("harvest_incident_id")] public long HarvestIncidentId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("assignment_id")] public long? AssignmentId { get; set; }
    [Column("schedule_version")] public int ScheduleVersion { get; set; }
    [Column("kind"), MaxLength(30), Unicode(false)] public string Kind { get; set; } = "";
    /// <summary>Open, AwaitingDeathRecord, Resolved, Cancelled.</summary>
    [Column("status"), MaxLength(30), Unicode(false)] public string Status { get; set; } = "Open";
    /// <summary>Normal, Urgent.</summary>
    [Column("severity"), MaxLength(10), Unicode(false)] public string Severity { get; set; } = "Normal";
    [Column("crab_unit_id")] public long? CrabUnitId { get; set; }
    [Column("box_assignment_id")] public long? BoxAssignmentId { get; set; }
    [Column("reported_by")] public long? ReportedBy { get; set; }
    /// <summary>Qc, Farmer, Admin, System.</summary>
    [Column("reporter_role"), MaxLength(20), Unicode(false)] public string ReporterRole { get; set; } = "System";
    [Column("opened_at"), Precision(3)] public DateTimeOffset OpenedAt { get; set; }
    [Column("note"), MaxLength(500)] public string? Note { get; set; }
    [Column("photo_uri"), MaxLength(500)] public string? PhotoUri { get; set; }
    [Column("photo_type"), MaxLength(100), Unicode(false)] public string? PhotoType { get; set; }
    /// <summary>V117 — Báo cua chết: ảnh bằng chứng người nuôi gửi. Cùng ảnh gửi lại không mở thêm báo cáo.</summary>
    [Column("evidence_id")] public long? EvidenceId { get; set; }
    /// <summary>V117 — Báo cua chết: thời điểm chết người nuôi khai, thành giờ của sự kiện khi người kiểm xác nhận.</summary>
    [Column("occurred_at"), Precision(3)] public DateTimeOffset? OccurredAt { get; set; }
    [Column("latitude"), Precision(9, 6)] public decimal? Latitude { get; set; }
    [Column("longitude"), Precision(9, 6)] public decimal? Longitude { get; set; }
    [Column("accuracy_m")] public int? AccuracyM { get; set; }
    [Column("distance_m")] public int? DistanceM { get; set; }
    [Column("location_reason"), MaxLength(40), Unicode(false)] public string? LocationReason { get; set; }
    [Column("requested_date")] public DateOnly? RequestedDate { get; set; }
    [Column("requested_slot_code"), MaxLength(20), Unicode(false)] public string? RequestedSlotCode { get; set; }
    [Column("explanation_choice"), MaxLength(30), Unicode(false)] public string? ExplanationChoice { get; set; }
    [Column("explanation_note"), MaxLength(500)] public string? ExplanationNote { get; set; }
    [Column("explanation_photo_uri"), MaxLength(500)] public string? ExplanationPhotoUri { get; set; }
    [Column("explanation_photo_type"), MaxLength(100), Unicode(false)] public string? ExplanationPhotoType { get; set; }
    [Column("explained_by")] public long? ExplainedBy { get; set; }
    [Column("explained_at"), Precision(3)] public DateTimeOffset? ExplainedAt { get; set; }
    [Column("explanation_due_at"), Precision(3)] public DateTimeOffset? ExplanationDueAt { get; set; }
    [Column("explanation_overdue_at"), Precision(3)] public DateTimeOffset? ExplanationOverdueAt { get; set; }
    [Column("due_at"), Precision(3)] public DateTimeOffset? DueAt { get; set; }
    [Column("overdue_at"), Precision(3)] public DateTimeOffset? OverdueAt { get; set; }
    [Column("acknowledged_at"), Precision(3)] public DateTimeOffset? AcknowledgedAt { get; set; }
    [Column("acknowledged_by")] public long? AcknowledgedBy { get; set; }
    [Column("reminder_count")] public int ReminderCount { get; set; }
    [Column("last_reminded_at"), Precision(3)] public DateTimeOffset? LastRemindedAt { get; set; }
    [Column("resolution"), MaxLength(30), Unicode(false)] public string? Resolution { get; set; }
    [Column("resolution_note"), MaxLength(500)] public string? ResolutionNote { get; set; }
    /// <summary>Qc, Farm, System, ForceMajeure.</summary>
    [Column("cause"), MaxLength(20), Unicode(false)] public string? Cause { get; set; }
    [Column("resolved_by")] public long? ResolvedBy { get; set; }
    [Column("resolved_at"), Precision(3)] public DateTimeOffset? ResolvedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}
