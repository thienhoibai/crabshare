using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>Chính sách giải ngân và định mức chi phí theo từng loại cua (append-only, BR-218, V091).</summary>
[Table("batch_capital_policy")]
public sealed class BatchCapitalPolicy
{
    [Key, Column("policy_id")] public long PolicyId { get; set; }
    [Column("crab_type"), MaxLength(20), Unicode(false)] public string CrabType { get; set; } = "";
    [Column("min_viable_ratio_min_pct"), Precision(5, 2)] public decimal MinViableRatioMinPct { get; set; }
    [Column("min_viable_ratio_default_pct"), Precision(5, 2)] public decimal MinViableRatioDefaultPct { get; set; }
    [Column("min_viable_ratio_max_pct"), Precision(5, 2)] public decimal MinViableRatioMaxPct { get; set; }
    [Column("contingency_max_pct"), Precision(5, 2)] public decimal ContingencyMaxPct { get; set; }
    [Column("ops_m1_share_pct"), Precision(5, 2)] public decimal OpsM1SharePct { get; set; }
    [Column("allow_direct_supplier_payout")] public bool AllowDirectSupplierPayout { get; set; } = true;
    [Column("allow_credit_reimburse_payout")] public bool AllowCreditReimbursePayout { get; set; } = true;
    [Column("max_sourcing_lots")] public byte MaxSourcingLots { get; set; } = 4;
    [Column("feed_pct_default_per_day"), Precision(5, 2)] public decimal FeedPctDefaultPerDay { get; set; }
    [Column("feed_pct_hard_cap_per_day"), Precision(5, 2)] public decimal FeedPctHardCapPerDay { get; set; }
    [Column("feed_unit_price_ref_vnd"), Precision(18, 0)] public decimal FeedUnitPriceRefVnd { get; set; }
    [Column("feed_unit_price_hard_max_vnd"), Precision(18, 0)] public decimal FeedUnitPriceHardMaxVnd { get; set; }
    [Column("utilities_rate_default_vnd"), Precision(18, 0)] public decimal UtilitiesRateDefaultVnd { get; set; }
    [Column("utilities_rate_hard_max_vnd"), Precision(18, 0)] public decimal UtilitiesRateHardMaxVnd { get; set; }
    [Column("effective_from"), Precision(3)] public DateTimeOffset EffectiveFrom { get; set; }
    [Column("created_by")] public long? CreatedBy { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}
