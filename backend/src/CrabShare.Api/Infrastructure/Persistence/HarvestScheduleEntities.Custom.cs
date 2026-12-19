using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>V084 — Thay đổi lịch thu hoạch của Lô lưu nuôi: thu hoạch sớm, đề nghị gia hạn và các mốc nhắc đã gửi.</summary>
[Table("holding_schedule_change")]
public sealed class HoldingScheduleChange
{
    [Key, Column("holding_schedule_change_id")] public long HoldingScheduleChangeId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    /// <summary>EarlyHarvest, Extension, DueNotice, OverdueNotice, OverdueEscalated, MaxReached.</summary>
    [Column("kind"), MaxLength(30), Unicode(false)] public string Kind { get; set; } = "";
    /// <summary>Recorded, Pending, Approved, Rejected.</summary>
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Recorded";
    [Column("days")] public int Days { get; set; }
    [Column("reason_code"), MaxLength(30), Unicode(false)] public string? ReasonCode { get; set; }
    [Column("reason_note"), MaxLength(300)] public string? ReasonNote { get; set; }
    [Column("evidence_id")] public long? EvidenceId { get; set; }
    [Column("previous_end_date")] public DateOnly? PreviousEndDate { get; set; }
    [Column("new_end_date")] public DateOnly? NewEndDate { get; set; }
    [Column("notice_date")] public DateOnly? NoticeDate { get; set; }
    [Column("requested_by")] public long? RequestedBy { get; set; }
    [Column("requested_at"), Precision(3)] public DateTimeOffset RequestedAt { get; set; }
    [Column("decided_by")] public long? DecidedBy { get; set; }
    [Column("decided_at"), Precision(3)] public DateTimeOffset? DecidedAt { get; set; }
    [Column("decision_note"), MaxLength(300)] public string? DecisionNote { get; set; }
}
