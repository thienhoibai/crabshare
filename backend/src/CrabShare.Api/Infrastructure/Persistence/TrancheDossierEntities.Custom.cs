using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>V112: hồ sơ mốc giữa vụ chốt tại một lần gửi. Chỉ thêm, không sửa; phiên bản lớn nhất là hồ sơ hiện hành.</summary>
[Table("tranche_dossier")]
public sealed class TrancheDossier
{
    [Key, Column("dossier_id")] public long DossierId { get; set; }
    [Column("payment_record_id")] public long PaymentRecordId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("version_no")] public int VersionNo { get; set; }
    [Column("submitted_by")] public long SubmittedBy { get; set; }
    [Column("submitted_at"), Precision(3)] public DateTimeOffset SubmittedAt { get; set; }
    /// <summary>Lần gửi hợp lệ đầu tiên: mốc cố định của khoảng ảnh, giữ nguyên khi gửi lại.</summary>
    [Column("first_submitted_at"), Precision(3)] public DateTimeOffset FirstSubmittedAt { get; set; }
    /// <summary>Submitted, hoặc Reconstructed khi dựng lại cho yêu cầu gửi trước khi có hồ sơ.</summary>
    [Column("source"), MaxLength(16), Unicode(false)] public string Source { get; set; } = "Submitted";
    [Column("snapshot_json")] public string SnapshotJson { get; set; } = "{}";
}
