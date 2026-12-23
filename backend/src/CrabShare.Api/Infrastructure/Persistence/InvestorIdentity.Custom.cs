using System.ComponentModel.DataAnnotations.Schema;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

// V109 — một số CCCD chỉ dùng cho một tài khoản nhà đầu tư.

public partial class Investor
{
    /// <summary>
    /// Mã băm có khoá của số CCCD đã xác minh (PartyDirectory.RelatedIdDigest), không trùng giữa các nhà đầu tư.
    /// Trống: chưa xác minh, hoặc đã xác minh trước khi hệ thống lưu mã này.
    /// </summary>
    [Column("id_number_digest", TypeName = "char(64)")] public string? IdNumberDigest { get; set; }
    [Column("id_number_last4", TypeName = "char(4)")] public string? IdNumberLast4 { get; set; }
}
