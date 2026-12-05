using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

public partial class AppDbContext
{
    public DbSet<ShipmentReweigh> ShipmentReweighs => Set<ShipmentReweigh>();
    public DbSet<ShipmentAgreement> ShipmentAgreements => Set<ShipmentAgreement>();
}

[Table("shipment_agreement"), PrimaryKey(nameof(ShipmentId), nameof(Stage))]
public sealed class ShipmentAgreement
{
    [Column("shipment_id")] public long ShipmentId { get; set; }
    [Column("stage", TypeName = "varchar(16)")] public string Stage { get; set; } = "";
    [Column("status", TypeName = "varchar(20)")] public string Status { get; set; } = "Pending";
    [Column("submitted_by")] public long SubmittedBy { get; set; }
    [Column("submitted_at")] public DateTimeOffset SubmittedAt { get; set; }
    [Column("request_json")] public string RequestJson { get; set; } = "";
    [Column("shortage_pct"), Precision(12,6)] public decimal? ShortagePct { get; set; }
    [Column("support_amount"), Precision(18,0)] public decimal SupportAmount { get; set; }
    [Column("refund_deposit"), Precision(18,0)] public decimal RefundDeposit { get; set; }
    [Column("reply_by")] public long? ReplyBy { get; set; }
    [Column("reply_at")] public DateTimeOffset? ReplyAt { get; set; }
    [Column("reply_note")] public string? ReplyNote { get; set; }
}

[Table("shipment_reweigh")]
public sealed class ShipmentReweigh
{
    [Column("id")] public long Id { get; set; }
    [Column("shipment_id")] public long ShipmentId { get; set; }
    [Column("crab_unit_id")] public long CrabUnitId { get; set; }
    [Column("actor_id")] public long ActorId { get; set; }
    [Column("measured_at")] public DateTimeOffset MeasuredAt { get; set; }
    [Column("net_g"), Precision(9,1)] public decimal NetG { get; set; }
    [Column("source")] public string Source { get; set; } = "";
    [Column("request_id")] public Guid RequestId { get; set; }
}
