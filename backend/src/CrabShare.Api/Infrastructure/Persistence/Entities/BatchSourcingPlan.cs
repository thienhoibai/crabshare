using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>Kế hoạch thu mua cua đầu vào đa nguồn / đa đợt theo từng phiên bản dự toán chi phí (V091).</summary>
[Table("batch_sourcing_plan")]
public sealed class BatchSourcingPlan
{
    [Key, Column("sourcing_plan_id")] public long SourcingPlanId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("cost_version_id")] public long CostVersionId { get; set; }
    [Column("sequence_no")] public byte SequenceNo { get; set; }
    [Column("supplier_party_id")] public long? SupplierPartyId { get; set; }
    [Column("supplier_name"), MaxLength(200)] public string SupplierName { get; set; } = "";
    [Column("supplier_phone"), MaxLength(20), Unicode(false)] public string SupplierPhone { get; set; } = "";
    [Column("input_weight_bracket_id"), MaxLength(20), Unicode(false)] public string InputWeightBracketId { get; set; } = "";
    [Column("planned_quantity")] public int PlannedQuantity { get; set; }
    [Column("planned_weight_kg"), Precision(12, 3)] public decimal PlannedWeightKg { get; set; }
    [Column("unit_price_per_kg"), Precision(18, 0)] public decimal UnitPricePerKg { get; set; }
    [Column("planned_amount_vnd"), Precision(18, 0)] public decimal PlannedAmountVnd { get; set; }
    [Column("expected_offset_days")] public short ExpectedOffsetDays { get; set; }
    [Column("payout_mode"), MaxLength(24), Unicode(false)] public string PayoutMode { get; set; } = "DirectToSupplier";
    [Column("note"), MaxLength(300)] public string? Note { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}
