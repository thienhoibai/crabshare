using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

// V020 — BR v1.5 nhóm C: đặt trước theo quy cách, dòng đơn, đợt giao.

public partial class SalesOrder
{
    [NotMapped] public bool IsPrepaidResale => OrderType == "InvoicedSale" && SaleReason == "ForfeitResale" && DeliverySiteId != null && HoldExpiresAt != null;
    [Column("delivery_basis")] public string? DeliveryBasisJson { get; set; }
    [Column("backup_recipient_phone"), MaxLength(20)] public string? BackupRecipientPhone { get; set; }
    [Column("customer_party_id")] public long? CustomerPartyId { get; set; }
    [Column("delivery_site_id")] public long? DeliverySiteId { get; set; }
    [Column("delivery_distance_km"), Precision(7, 1)] public decimal? DeliveryDistanceKm { get; set; }
    [Column("estimated_value"), Precision(18, 0)] public decimal? EstimatedValue { get; set; }
    [Column("deposit_rate_pct"), Precision(5, 2)] public decimal? DepositRatePct { get; set; }
    [Column("hold_expires_at"), Precision(3)] public DateTimeOffset? HoldExpiresAt { get; set; }
    [Column("deposited_at"), Precision(3)] public DateTimeOffset? DepositedAt { get; set; }
    [Column("confirmed_at"), Precision(3)] public DateTimeOffset? ConfirmedAt { get; set; }
    [Column("cancel_requested_at"), Precision(3)] public DateTimeOffset? CancelRequestedAt { get; set; }
    [Column("forfeited_at"), Precision(3)] public DateTimeOffset? ForfeitedAt { get; set; }
    [Column("refunded_at"), Precision(3)] public DateTimeOffset? RefundedAt { get; set; }
    [Column("outside_radius")] public bool OutsideRadius { get; set; }
    [Column("delivery_terms"), MaxLength(500)] public string? DeliveryTerms { get; set; }
    [Column("delivery_fee_total"), Precision(18, 0)] public decimal? DeliveryFeeTotal { get; set; }
}

public sealed class SalesOrderLine : SalesRecord
{
    [Column("order_id")] public long OrderId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("offer_id")] public long OfferId { get; set; }
    [Column("spec_id")] public long SpecId { get; set; }
    /// <summary>ByCount hoặc ByKg (BR-087).</summary>
    [Column("order_mode"), MaxLength(10), Unicode(false)] public string OrderMode { get; set; } = "";
    [Column("qty_crabs")] public int? QtyCrabs { get; set; }
    [Column("qty_kg"), Precision(12, 3)] public decimal? QtyKg { get; set; }
    [Column("converted_crabs")] public int ConvertedCrabs { get; set; }
    [Column("price_per_kg"), Precision(18, 0)] public decimal PricePerKg { get; set; }
    [Column("conversion_weight_g")] public int ConversionWeightG { get; set; }
    [Column("min_grade_code"), MaxLength(10), Unicode(false)] public string? MinGradeCode { get; set; }
    [Column("estimated_kg"), Precision(12, 3)] public decimal EstimatedKg { get; set; }
    [Column("estimated_value"), Precision(18, 0)] public decimal EstimatedValue { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    public ProductSpecification Spec { get; set; } = null!;
}

public sealed class DeliveryTranche : DeliveryRecord
{
    [Column("promised_at")] public DateTimeOffset? PromisedAt { get; set; }
    [Column("proposed_at")] public DateTimeOffset? ProposedAt { get; set; }
    [Column("schedule_reason"), MaxLength(300)] public string? ScheduleReason { get; set; }
    [Column("schedule_check_at")] public DateTimeOffset? ScheduleCheckAt { get; set; }
    [Column("schedule_version")] public Guid? ScheduleVersion { get; set; }
    /// <summary>Tiền cọc của đợt đã hoàn vì lỗi của trại: trễ lịch hoặc trại huỷ đợt.</summary>
    [Column("schedule_refund"), Precision(18,0)] public decimal? ScheduleRefund { get; set; }
    /// <summary>Lúc giờ giao được chốt lại sau phân hạng; đơn bao tiêu chỉ tính trễ từ mốc này.</summary>
    [Column("schedule_confirmed_at"), Precision(3)] public DateTimeOffset? ScheduleConfirmedAt { get; set; }
    /// <summary>
    /// Có giá trị khi đề nghị đang chờ là lần chốt lại giờ đầu tiên sau phân hạng (không phải lỗi của trại): nhà đầu tư đồng ý hoặc chọn giờ khác,
    /// im lặng tới hạn này thì theo giờ của trại. Hệ thống chốt thay thì giữ nguyên giá trị để biết là tự động.
    /// </summary>
    [Column("schedule_reply_due_at"), Precision(3)] public DateTimeOffset? ScheduleReplyDueAt { get; set; }
    /// <summary>Trại xin huỷ đợt khi vẫn còn đủ cua, chờ Quản trị viên duyệt.</summary>
    [Column("cancel_requested_at"), Precision(3)] public DateTimeOffset? CancelRequestedAt { get; set; }
    [Column("cancel_request_reason"), MaxLength(300)] public string? CancelRequestReason { get; set; }
    [Column("order_id")] public long OrderId { get; set; }
    [Column("seq")] public byte Seq { get; set; }
    [Column("due_date")] public DateOnly DueDate { get; set; }
    /// <summary>Planned, Allocated, Dispatched, Accepted, Completed, Cancelled.</summary>
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Planned";
    [Column("preorder_delivery_fee"), Precision(18, 0)] public decimal? DeliveryFee { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
    public List<DeliveryTrancheLine> Lines { get; set; } = [];
}

public sealed class PreorderDeliveryQuote : SalesRecord
{
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("quote_origin_lat"), Precision(10,7)] public decimal? OriginLatitude { get; set; }
    [Column("quote_origin_lng"), Precision(10,7)] public decimal? OriginLongitude { get; set; }
    [Column("quote_customer_id")] public long CustomerId { get; set; }
    [Column("delivery_site_id")] public long DeliverySiteId { get; set; }
    [Column("delivery_address"), MaxLength(500)] public string DeliveryAddress { get; set; } = "";
    [Column("latitude"), Precision(10, 7)] public decimal Latitude { get; set; }
    [Column("longitude"), Precision(10, 7)] public decimal Longitude { get; set; }
    [Column("distance_km"), Precision(7, 1)] public decimal DistanceKm { get; set; }
    [Column("order_json")] public string OrderJson { get; set; } = "";
    /// <summary>Requested, Offered, Declined, Used.</summary>
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Requested";
    [Column("terms"), MaxLength(500)] public string? Terms { get; set; }
    [Column("fees_json")] public string? FeesJson { get; set; }
    [Column("expires_at"), Precision(3)] public DateTimeOffset? ExpiresAt { get; set; }
    [Column("order_id")] public long? OrderId { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    public Batch Batch { get; set; } = null!;
}

public sealed class DeliveryTrancheLine : DeliveryRecord
{
    [Column("tranche_id")] public long TrancheId { get; set; }
    [Column("line_id")] public long LineId { get; set; }
    [Column("qty_crabs")] public int? QtyCrabs { get; set; }
    [Column("qty_kg"), Precision(12, 3)] public decimal? QtyKg { get; set; }
    [Column("converted_crabs")] public int ConvertedCrabs { get; set; }
}
