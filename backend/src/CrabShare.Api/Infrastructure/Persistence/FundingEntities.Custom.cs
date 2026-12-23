using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

// V108 — giới hạn góp vốn và ký hợp đồng trước trả tiền sau.

public partial class Batch
{
    /// <summary>Quy tắc góp vốn chốt lúc duyệt Lô (FundingPolicy.Version); Lô duyệt trước đó để trống.</summary>
    [Column("funding_policy_version")] public int? FundingPolicyVersion { get; set; }
    [Column("max_investor_contribution"), Precision(18, 0)] public decimal? MaxInvestorContribution { get; set; }
}

public partial class Contribution
{
    [Column("paid_at"), Precision(3)] public DateTimeOffset? PaidAt { get; set; }
    /// <summary>Mốc email nhắc ký đã gửi, 0 là chưa gửi.</summary>
    [Column("sign_notice_stage")] public byte SignNoticeStage { get; set; }
}
