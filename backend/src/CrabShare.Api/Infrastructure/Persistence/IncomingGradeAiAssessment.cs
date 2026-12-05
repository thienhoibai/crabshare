using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

[Table("incoming_gradeai_assessment")]
public sealed class IncomingGradeAiAssessment
{
    [Key, Column("incoming_assessment_id")] public long IncomingAssessmentId { get; set; }
    [Column("receipt_id")] public long ReceiptId { get; set; }
    [Column("crab_number")] public int CrabNumber { get; set; }
    [Column("session_no"), MaxLength(64), Unicode(false)] public string SessionNo { get; set; } = "";
    [Column("crab_tag"), MaxLength(40), Unicode(false)] public string CrabTag { get; set; } = "";
    [Column("station_device_id")] public long? StationDeviceId { get; set; }
    [Column("status"), MaxLength(12), Unicode(false)] public string Status { get; set; } = "";
    [Column("opened_at")] public DateTimeOffset OpenedAt { get; set; }
    [Column("expires_at")] public DateTimeOffset ExpiresAt { get; set; }
    [Column("captured_at")] public DateTimeOffset? CapturedAt { get; set; }
    [Column("message_id")] public Guid? MessageId { get; set; }
    [Column("weight_g"), Precision(7, 1)] public decimal? WeightG { get; set; }
    [Column("camera_height_mm")] public int? CameraHeightMm { get; set; }
    [Column("carapace_length_cm"), Precision(6, 2)] public decimal? CarapaceLengthCm { get; set; }
    [Column("c_index"), Precision(14, 4)] public decimal? CIndex { get; set; }
    [Column("proposed_size"), MaxLength(8), Unicode(false)] public string? ProposedSize { get; set; }
    [Column("proposed_grade"), MaxLength(8), Unicode(false)] public string? ProposedGrade { get; set; }
    [Column("hold_reasons"), MaxLength(200), Unicode(false)] public string? HoldReasons { get; set; }
    [Column("white_image_uri"), MaxLength(500)] public string? WhiteImageUri { get; set; }
    [Column("white_sha256"), MaxLength(64), Unicode(false)] public string? WhiteSha256 { get; set; }
    [Column("red_image_uri"), MaxLength(500)] public string? RedImageUri { get; set; }
    [Column("red_sha256"), MaxLength(64), Unicode(false)] public string? RedSha256 { get; set; }
    [Column("roe_sign")] public bool? RoeSign { get; set; }
    [Column("is_demo")] public bool IsDemo { get; set; }
    [Column("inspection_id")] public long? InspectionId { get; set; }
    [Column("review_action"), MaxLength(12), Unicode(false)] public string? ReviewAction { get; set; }
    [Column("reviewed_grade"), MaxLength(8), Unicode(false)] public string? ReviewedGrade { get; set; }
    [Column("roe_assessment"), MaxLength(8), Unicode(false)] public string? RoeAssessment { get; set; }
    [Column("review_reason"), MaxLength(300)] public string? ReviewReason { get; set; }
}
