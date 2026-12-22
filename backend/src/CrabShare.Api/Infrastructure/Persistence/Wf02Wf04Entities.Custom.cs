using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

[Table("decision_crab_scope")]
public sealed class DecisionCrabScope
{
    [Key, Column("scope_id")] public long ScopeId { get; set; }
    [Column("decision_id")] public long DecisionId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("crab_unit_id")] public long CrabUnitId { get; set; }
    /// <summary>Eligible, Reserved, Sold, Excluded, Released.</summary>
    [Column("scope_status"), MaxLength(25), Unicode(false)] public string ScopeStatus { get; set; } = "Eligible";
    [Column("locked_at"), Precision(3)] public DateTimeOffset LockedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

[Table("shortage_response")]
public sealed class ShortageResponse
{
    [Key, Column("shortage_id")] public long ShortageId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("order_id")] public long OrderId { get; set; }
    [Column("tranche_id")] public long TrancheId { get; set; }
    [Column("line_id")] public long LineId { get; set; }
    [Column("version")] public int Version { get; set; } = 1;
    [Column("ordered_crabs")] public int OrderedCrabs { get; set; }
    [Column("allocated_crabs")] public int AllocatedCrabs { get; set; }
    [Column("missing_crabs")] public int MissingCrabs { get; set; }
    [Column("estimated_refund_accept"), Precision(18, 0)] public decimal EstimatedRefundAccept { get; set; }
    [Column("estimated_refund_cancel"), Precision(18, 0)] public decimal EstimatedRefundCancel { get; set; }
    /// <summary>Pending, AcceptedPartial, CancelledByBuyer, Expired, AutoCancelledZero.</summary>
    [Column("status"), MaxLength(25), Unicode(false)] public string Status { get; set; } = "Pending";
    [Column("issued_at"), Precision(3)] public DateTimeOffset IssuedAt { get; set; }
    [Column("expires_at"), Precision(3)] public DateTimeOffset ExpiresAt { get; set; }
    [Column("responded_at"), Precision(3)] public DateTimeOffset? RespondedAt { get; set; }
    [Column("responded_by")] public long? RespondedBy { get; set; }
    [Column("note"), MaxLength(300)] public string? Note { get; set; }
    [Column("refund_amount"), Precision(18, 0)] public decimal RefundAmount { get; set; }
    [Column("refund_instruction_id")] public long? RefundInstructionId { get; set; }
    [Column("idempotency_key"), MaxLength(120), Unicode(false)] public string? IdempotencyKey { get; set; }
}
