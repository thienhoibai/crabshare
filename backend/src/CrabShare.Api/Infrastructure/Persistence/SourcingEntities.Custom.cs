using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

// V021 — BR v1.5 nhóm D: nguồn hàng, kiểm đầu vào, con cua, sự kiện tồn, đợt lưu nuôi, xếp hộp.

public partial class Evidence
{
    [Column("crab_unit_id")] public long? CrabUnitId { get; set; }
    /// <summary>Stocking, Mortality, Restock, AlertCheck, CaptureResponse, Retake, SiteVisit, ScaleTicket, Document, Claim, Grading.</summary>
    [Column("evidence_kind"), MaxLength(20), Unicode(false)] public string? EvidenceKind { get; set; }
    [Column("parent_evidence_id")] public long? ParentEvidenceId { get; set; }
    [Column("goods_receipt_id")] public long? GoodsReceiptId { get; set; }
    [Column("box_assignment_id")] public long? BoxAssignmentId { get; set; }
    [Column("source_device_image_id")] public long? SourceDeviceImageId { get; set; }
    [Column("released_for_tranche_id")] public long? ReleasedForTrancheId { get; set; }
}

public partial class ProductionLog
{
    [Column("health_observation"), MaxLength(500)] public string? HealthObservation { get; set; }
    [Column("incident_note"), MaxLength(500)] public string? IncidentNote { get; set; }
}

/// <summary>Bảng gộp supply_record (V040): đơn mua (ProcurementOrder), lô cua nhập (SupplyLot) và phiếu nhận (GoodsReceipt) nằm chung một bảng, phân biệt bằng cột record_type.</summary>
[Table("supply_record")]
public abstract class SupplyRecord
{
    [Key, Column("supply_record_id")] public long SupplyRecordId { get; set; }
}

public sealed class ProcurementOrder : SupplyRecord
{
    [Column("case_version")] public int CaseVersion { get; set; }
    [Column("farm_restricted")] public bool FarmRestricted { get; set; }
    [Column("schedule_due_at"), Precision(3)] public DateTimeOffset? ScheduleDueAt { get; set; }
    [Column("scheduling_overdue_at"), Precision(3)] public DateTimeOffset? SchedulingOverdueAt { get; set; }
    [Column("first_delivery_evidence_at"), Precision(3)] public DateTimeOffset? FirstDeliveryEvidenceAt { get; set; }
    [Column("first_delivery_evidence_source"), MaxLength(40), Unicode(false)] public string? FirstDeliveryEvidenceSource { get; set; }
    [Column("first_delivery_receipt_no"), MaxLength(30), Unicode(false)] public string? FirstDeliveryReceiptNo { get; set; }
    [Column("original_initial_delivery_due_at"), Precision(3)] public DateTimeOffset? OriginalInitialDeliveryDueAt { get; set; }
    [Column("initial_delivery_due_at"), Precision(3)] public DateTimeOffset? InitialDeliveryDueAt { get; set; }
    [Column("extension_limit_at"), Precision(3)] public DateTimeOffset? ExtensionLimitAt { get; set; }
    [Column("extension_approved_at"), Precision(3)] public DateTimeOffset? ExtensionApprovedAt { get; set; }
    [Column("extension_approved_by")] public long? ExtensionApprovedBy { get; set; }
    [Column("supplier_changed_at"), Precision(3)] public DateTimeOffset? SupplierChangedAt { get; set; }
    [Column("supplier_changed_by")] public long? SupplierChangedBy { get; set; }
    [Column("procurement_case_status"), MaxLength(40), Unicode(false)] public string? ProcurementCaseStatus { get; set; }
    [Column("procurement_case_at"), Precision(3)] public DateTimeOffset? ProcurementCaseAt { get; set; }
    [Column("procurement_review_due_at"), Precision(3)] public DateTimeOffset? ProcurementReviewDueAt { get; set; }
    [Column("procurement_escalated_at"), Precision(3)] public DateTimeOffset? ProcurementEscalatedAt { get; set; }
    [Column("procurement_case_owner_id")] public long? ProcurementCaseOwnerId { get; set; }
    [Column("procurement_blocked_reason"), MaxLength(500)] public string? ProcurementBlockedReason { get; set; }
    [Column("procurement_request")] public string? ProcurementRequest { get; set; }
    [Column("procurement_notice_stage")] public int? ProcurementNoticeStage { get; set; }
    [Column("reconciliation_version")] public int ReconciliationVersion { get; set; }
    [Column("reconciliation_snapshot")] public string? ReconciliationSnapshot { get; set; }
    [Column("po_no"), MaxLength(20), Unicode(false)] public string PoNo { get; set; } = "";
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("supplier_party_id")] public long SupplierPartyId { get; set; }
    [Column("ordered_on")] public DateOnly OrderedOn { get; set; }
    [Column("agreed_spec"), MaxLength(300)] public string AgreedSpec { get; set; } = "";
    [Column("quantity")] public int Quantity { get; set; }
    [Column("unit_price"), Precision(18, 0)] public decimal UnitPrice { get; set; }
    [Column("expected_delivery_date")] public DateOnly? ExpectedDeliveryDate { get; set; }
    [Column("credit_days")] public int? CreditDays { get; set; }
    [Column("agreement_ref"), MaxLength(120)] public string? AgreementRef { get; set; }
    [Column("payment_terms"), MaxLength(120)] public string? PaymentTerms { get; set; }
    [Column("planned_unit_price"), Precision(18, 0)] public decimal? PlannedUnitPrice { get; set; }
    [Column("min_weight_g")] public int? MinWeightG { get; set; }
    [Column("max_weight_g")] public int? MaxWeightG { get; set; }
    [Column("price_variance_reason"), MaxLength(500)] public string? PriceVarianceReason { get; set; }
    [Column("sourcing_terms_version")] public byte SourcingTermsVersion { get; set; } = 1;
    [Column("terms_version_no")] public int? TermsVersionNo { get; set; }
    [Column("replacement_window_hours")] public int? ReplacementWindowHours { get; set; }
    [Column("shortage_started_at"), Precision(3)] public DateTimeOffset? ShortageStartedAt { get; set; }
    [Column("replacement_due_at"), Precision(3)] public DateTimeOffset? ReplacementDueAt { get; set; }
    [Column("shortage_incident_status"), MaxLength(30), Unicode(false)] public string? ShortageIncidentStatus { get; set; }
    [Column("shortage_incident_note"), MaxLength(500)] public string? ShortageIncidentNote { get; set; }
    [Column("shortage_incident_resolved_by")] public long? ShortageIncidentResolvedBy { get; set; }
    [Column("shortage_incident_resolved_at"), Precision(3)] public DateTimeOffset? ShortageIncidentResolvedAt { get; set; }
    [Column("confirm_idempotency_key"), MaxLength(80), Unicode(false)] public string? ConfirmIdempotencyKey { get; set; }
    [Column("scheduled_date")] public DateOnly? ScheduledDate { get; set; }
    [Column("scheduled_slot_code"), MaxLength(20), Unicode(false)] public string? ScheduledSlotCode { get; set; }
    [Column("schedule_site_id")] public long? ScheduleSiteId { get; set; }
    [Column("schedule_version")] public int ScheduleVersion { get; set; }
    [Column("schedule_status"), MaxLength(30), Unicode(false)] public string? ScheduleStatus { get; set; }
    [Column("schedule_purpose"), MaxLength(20), Unicode(false)] public string? SchedulePurpose { get; set; }
    [Column("schedule_incident_note"), MaxLength(500)] public string? ScheduleIncidentNote { get; set; }
    [Column("schedule_incident_at"), Precision(3)] public DateTimeOffset? ScheduleIncidentAt { get; set; }
    [Column("schedule_incident_evidence_id")] public long? ScheduleIncidentEvidenceId { get; set; }
    [Column("pending_schedule_date")] public DateOnly? PendingScheduleDate { get; set; }
    [Column("pending_schedule_slot_code"), MaxLength(20), Unicode(false)] public string? PendingScheduleSlotCode { get; set; }
    [Column("pending_schedule_site_id")] public long? PendingScheduleSiteId { get; set; }
    [Column("pending_schedule_qc_user_id")] public long? PendingScheduleQcUserId { get; set; }
    [Column("pending_schedule_reason_code"), MaxLength(40), Unicode(false)] public string? PendingScheduleReasonCode { get; set; }
    [Column("pending_schedule_reason"), MaxLength(300)] public string? PendingScheduleReason { get; set; }
    [Column("pending_schedule_requested_at"), Precision(3)] public DateTimeOffset? PendingScheduleRequestedAt { get; set; }
    [Column("pending_schedule_expires_at"), Precision(3)] public DateTimeOffset? PendingScheduleExpiresAt { get; set; }
    [Column("pending_schedule_status"), MaxLength(30), Unicode(false)] public string? PendingScheduleStatus { get; set; }
    [Column("pending_schedule_idempotency_key"), MaxLength(80), Unicode(false)] public string? PendingScheduleIdempotencyKey { get; set; }
    [Column("schedule_idempotency_key"), MaxLength(80), Unicode(false)] public string? ScheduleIdempotencyKey { get; set; }
    [Column("operator_reschedule_count")] public int OperatorRescheduleCount { get; set; }
    [Column("schedule_arrived_at"), Precision(3)] public DateTimeOffset? ScheduleArrivedAt { get; set; }
    [Column("schedule_arrived_by")] public long? ScheduleArrivedBy { get; set; }
    [Column("late_delivery_due_at"), Precision(3)] public DateTimeOffset? LateDeliveryDueAt { get; set; }
    [Column("creation_source"), MaxLength(30), Unicode(false)] public string? CreationSource { get; set; }
    [Column("schedule_confirmed_by")] public long? ScheduleConfirmedBy { get; set; }
    [Column("schedule_confirmed_at"), Precision(3)] public DateTimeOffset? ScheduleConfirmedAt { get; set; }
    [Column("schedule_waiting_reason"), MaxLength(50), Unicode(false)] public string? ScheduleWaitingReason { get; set; }
    [Column("schedule_waiting_detail"), MaxLength(400)] public string? ScheduleWaitingDetail { get; set; }
    [Column("schedule_round_key"), MaxLength(40), Unicode(false)] public string? ScheduleRoundKey { get; set; }
    [Column("schedule_idempotency_payload_hash"), MaxLength(64), Unicode(false)] public string? ScheduleIdempotencyPayloadHash { get; set; }
    [Column("original_expected_delivery_date")] public DateOnly? OriginalExpectedDeliveryDate { get; set; }
    [Column("expected_delivery_updated_at"), Precision(3)] public DateTimeOffset? ExpectedDeliveryUpdatedAt { get; set; }
    [Column("expected_delivery_updated_by")] public long? ExpectedDeliveryUpdatedBy { get; set; }
    [Column("expected_delivery_change_reason"), MaxLength(300)] public string? ExpectedDeliveryChangeReason { get; set; }
    [Column("infeasible_reopened_at"), Precision(3)] public DateTimeOffset? InfeasibleReopenedAt { get; set; }
    [Column("infeasible_reopened_by")] public long? InfeasibleReopenedBy { get; set; }
    [Column("infeasible_reopen_reason"), MaxLength(300)] public string? InfeasibleReopenReason { get; set; }
    [Column("payable_policy_version")] public byte? PayablePolicyVersion { get; set; }
    [Column("due_date_status"), MaxLength(25), Unicode(false)] public string? DueDateStatus { get; set; }
    [Column("intake_finalized_at"), Precision(3)] public DateTimeOffset? IntakeFinalizedAt { get; set; }
    [Column("common_original_due_date")] public DateOnly? CommonOriginalDueDate { get; set; }
    [Column("common_effective_due_date")] public DateOnly? CommonEffectiveDueDate { get; set; }
    [Column("short_close_reason"), MaxLength(500)] public string? ShortCloseReason { get; set; }
    [Column("short_close_approved_by")] public long? ShortCloseApprovedBy { get; set; }
    [Column("short_close_approved_at"), Precision(3)] public DateTimeOffset? ShortCloseApprovedAt { get; set; }
    [Column("admin_case_due_at"), Precision(3)] public DateTimeOffset? AdminCaseDueAt { get; set; }
    [Column("admin_case_escalated_at"), Precision(3)] public DateTimeOffset? AdminCaseEscalatedAt { get; set; }
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Ordered";
    [Column("created_by")] public long? CreatedBy { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class SupplyLot : SupplyRecord
{
    [Column("lot_code"), MaxLength(30), Unicode(false)] public string LotCode { get; set; } = "";
    [Column("procurement_order_id")] public long ProcurementOrderId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("origin_region"), MaxLength(150)] public string OriginRegion { get; set; } = "";
    [Column("origin_needs_review")] public bool OriginNeedsReview { get; set; }
    [Column("harvested_on")] public DateOnly HarvestedOn { get; set; }
    [Column("declared_species"), MaxLength(60)] public string DeclaredSpecies { get; set; } = "";
    [Column("declared_count")] public int DeclaredCount { get; set; }
    [Column("declared_weight_kg"), Precision(12, 3)] public decimal? DeclaredWeightKg { get; set; }
    [Column("sourcing_terms_version")] public byte SourcingTermsVersion { get; set; } = 1;
    [Column("trace_status"), MaxLength(20), Unicode(false)] public string TraceStatus { get; set; } = "Declared";
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

public sealed class GoodsReceipt : SupplyRecord
{
    [Column("receipt_no"), MaxLength(20), Unicode(false)] public string ReceiptNo { get; set; } = "";
    [Column("supply_lot_id")] public long SupplyLotId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("site_id")] public long? SiteId { get; set; }
    [Column("received_at"), Precision(3)] public DateTimeOffset ReceivedAt { get; set; }
    [Column("received_by")] public long ReceivedBy { get; set; }
    [Column("qc_user_id")] public long? QcUserId { get; set; }
    [Column("accepted_count")] public int AcceptedCount { get; set; }
    [Column("rejected_count")] public int RejectedCount { get; set; }
    [Column("replacement_delivered_count")] public int? ReplacementDeliveredCount { get; set; }
    [Column("uninspected_count")] public int? UninspectedCount { get; set; }
    [Column("accepted_weight_g")] public long AcceptedWeightG { get; set; }
    [Column("accepted_weight_exact_g"), Precision(12, 1)] public decimal? AcceptedWeightExactG { get; set; }
    /// <summary>Inspecting, PendingVerification, Flagged, Completed, Cancelled.</summary>
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Inspecting";
    /// <summary>OnSite, Remote.</summary>
    [Column("inspection_mode"), MaxLength(20), Unicode(false)] public string InspectionMode { get; set; } = "OnSite";
    [Column("remote_submitted_at"), Precision(3)] public DateTimeOffset? RemoteSubmittedAt { get; set; }
    [Column("remote_review_due_at"), Precision(3)] public DateTimeOffset? RemoteReviewDueAt { get; set; }
    [Column("remote_review_note"), MaxLength(500)] public string? RemoteReviewNote { get; set; }
    [Column("remote_flag_reason"), MaxLength(30), Unicode(false)] public string? RemoteFlagReason { get; set; }
    [Column("remote_flag_at"), Precision(3)] public DateTimeOffset? RemoteFlagAt { get; set; }
    [Column("remote_flag_crab_ids"), MaxLength(400)] public string? RemoteFlagCrabIds { get; set; }
    [Column("remote_flag_site_visit_assignment_id")] public long? RemoteFlagSiteVisitAssignmentId { get; set; }
    [Column("remote_submission_version")] public int RemoteSubmissionVersion { get; set; }
    [Column("remote_list_locked_at"), Precision(3)] public DateTimeOffset? RemoteListLockedAt { get; set; }
    [Column("short_delivery_confirmed_count")] public int? ShortDeliveryConfirmedCount { get; set; }
    [Column("short_delivery_reason"), MaxLength(300)] public string? ShortDeliveryReason { get; set; }
    [Column("completed_at"), Precision(3)] public DateTimeOffset? CompletedAt { get; set; }
    [Column("close_reason"), MaxLength(300)] public string? CloseReason { get; set; }
    [Column("closed_by")] public long? ClosedBy { get; set; }
    [Column("handover_ref"), MaxLength(120)] public string? HandoverRef { get; set; }
    [Column("is_replacement_delivery")] public bool IsReplacementDelivery { get; set; }
    [Column("verified_delivered_at"), Precision(3)] public DateTimeOffset? VerifiedDeliveredAt { get; set; }
    [Column("delivery_timeliness"), MaxLength(25), Unicode(false)] public string? DeliveryTimeliness { get; set; }
    [Column("receipt_idempotency_key"), MaxLength(80), Unicode(false)] public string? ReceiptIdempotencyKey { get; set; }
    [Column("source_schedule_assignment_id")] public long? SourceScheduleAssignmentId { get; set; }
    [Column("note"), MaxLength(300)] public string? Note { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Khoản công nợ phải trả vựa phát sinh theo từng phiếu nhận Completed có số đạt &gt; 0.</summary>
public sealed class SupplierPayable : SupplyRecord
{
    [Column("payable_no"), MaxLength(24), Unicode(false)] public string PayableNo { get; set; } = "";
    [Column("parent_supply_record_id")] public long ParentSupplyRecordId { get; set; }
    [Column("related_supply_record_id")] public long? RelatedSupplyRecordId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("supplier_party_id")] public long SupplierPartyId { get; set; }
    [Column("accepted_count")] public int AcceptedCount { get; set; }
    [Column("accepted_weight_exact_g"), Precision(12, 1)] public decimal? AcceptedWeightExactG { get; set; }
    [Column("unit_price"), Precision(18, 0)] public decimal UnitPrice { get; set; }
    [Column("principal_amount_vnd"), Precision(18, 0)] public decimal PrincipalAmountVnd { get; set; }
    [Column("completed_at"), Precision(3)] public DateTimeOffset? CompletedAt { get; set; }
    [Column("credit_days")] public int? CreditDays { get; set; }
    [Column("original_due_date")] public DateOnly? OriginalDueDate { get; set; }
    [Column("effective_due_date")] public DateOnly? EffectiveDueDate { get; set; }
    [Column("payable_policy_version")] public byte? PayablePolicyVersion { get; set; }
    [Column("due_date_status"), MaxLength(25), Unicode(false)] public string? DueDateStatus { get; set; }
    [Column("intake_finalized_at"), Precision(3)] public DateTimeOffset? IntakeFinalizedAt { get; set; }
    [Column("qc_minutes_ref"), MaxLength(40), Unicode(false)] public string? QcMinutesRef { get; set; }
    [Column("qc_minutes_snapshot")] public string? QcMinutesSnapshot { get; set; }
    [Column("cost_actual_id")] public long? CostActualId { get; set; }
    [Column("supplier_verified_handover")] public bool SupplierVerifiedHandover { get; set; }
    [Column("reconciliation_flag"), MaxLength(30), Unicode(false)] public string? ReconciliationFlag { get; set; }
    [Column("row_version")] public int RowVersion { get; set; } = 1;
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Giao dịch báo đã trả vựa ngoài hệ thống; chờ Admin kiểm chứng từ trước khi giảm nợ.</summary>
public sealed class SupplierPayment : SupplyRecord
{
    [Column("payment_no"), MaxLength(24), Unicode(false)] public string PaymentNo { get; set; } = "";
    [Column("parent_supply_record_id")] public long ParentSupplyRecordId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("supplier_party_id")] public long SupplierPartyId { get; set; }
    [Column("amount_vnd"), Precision(18, 0)] public decimal? AmountVnd { get; set; }
    [Column("paid_at"), Precision(3)] public DateTimeOffset PaidAt { get; set; }
    [Column("payment_method"), MaxLength(30), Unicode(false)] public string PaymentMethod { get; set; } = "BankTransfer";
    [Column("payment_reference"), MaxLength(120)] public string? PaymentReference { get; set; }
    [Column("idempotency_key"), MaxLength(80), Unicode(false)] public string? IdempotencyKey { get; set; }
    [Column("proof_kind"), MaxLength(30), Unicode(false)] public string? ProofKind { get; set; }
    [Column("is_operator_advance")] public bool IsOperatorAdvance { get; set; }
    [Column("review_status"), MaxLength(25), Unicode(false)] public string? ReviewStatus { get; set; }
    [Column("submitted_by")] public long SubmittedBy { get; set; }
    [Column("reviewed_by")] public long? ReviewedBy { get; set; }
    [Column("reviewed_at"), Precision(3)] public DateTimeOffset? ReviewedAt { get; set; }
    [Column("review_note"), MaxLength(500)] public string? ReviewNote { get; set; }
    [Column("payment_report_id")] public long? PaymentReportId { get; set; }
    [Column("row_version")] public int RowVersion { get; set; } = 1;
    [Column("note"), MaxLength(300)] public string? Note { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Đề nghị gia hạn, giảm trừ hoặc đảo ghi nhận trên khoản công nợ vựa.</summary>
public sealed class PayableAdjustment : SupplyRecord
{
    [Column("adjustment_no"), MaxLength(24), Unicode(false)] public string AdjustmentNo { get; set; } = "";
    [Column("parent_supply_record_id")] public long ParentSupplyRecordId { get; set; }
    [Column("related_supply_record_id")] public long? RelatedSupplyRecordId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("supplier_party_id")] public long SupplierPartyId { get; set; }
    [Column("adjustment_kind"), MaxLength(30), Unicode(false)] public string AdjustmentKind { get; set; } = "";
    [Column("amount_vnd"), Precision(18, 0)] public decimal? AmountVnd { get; set; }
    [Column("before_due_date")] public DateOnly? BeforeDueDate { get; set; }
    [Column("after_due_date")] public DateOnly? AfterDueDate { get; set; }
    [Column("reason"), MaxLength(500)] public string? Reason { get; set; }
    [Column("review_status"), MaxLength(25), Unicode(false)] public string? ReviewStatus { get; set; }
    [Column("submitted_by")] public long SubmittedBy { get; set; }
    [Column("reviewed_by")] public long? ReviewedBy { get; set; }
    [Column("reviewed_at"), Precision(3)] public DateTimeOffset? ReviewedAt { get; set; }
    [Column("review_note"), MaxLength(500)] public string? ReviewNote { get; set; }
    [Column("adjustment_scope"), MaxLength(20), Unicode(false)] public string? AdjustmentScope { get; set; }
    [Column("row_version")] public int RowVersion { get; set; } = 1;
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Báo trả tổng cho một nhóm công nợ V2 (một lần chuyển tiền, một chứng từ, nhiều dòng phân bổ SupplierPayment).</summary>
public sealed class SupplierPaymentReport : SupplyRecord
{
    [Column("payment_no"), MaxLength(24), Unicode(false)] public string PaymentNo { get; set; } = "";
    [Column("parent_supply_record_id")] public long ParentSupplyRecordId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("supplier_party_id")] public long SupplierPartyId { get; set; }
    [Column("amount_vnd"), Precision(18, 0)] public decimal AmountVnd { get; set; }
    [Column("paid_at"), Precision(3)] public DateTimeOffset PaidAt { get; set; }
    [Column("payment_method"), MaxLength(30), Unicode(false)] public string PaymentMethod { get; set; } = "BankTransfer";
    [Column("payment_reference"), MaxLength(120)] public string? PaymentReference { get; set; }
    [Column("idempotency_key"), MaxLength(80), Unicode(false)] public string? IdempotencyKey { get; set; }
    [Column("request_fingerprint"), MaxLength(64), Unicode(false)] public string? RequestFingerprint { get; set; }
    [Column("proof_kind"), MaxLength(30), Unicode(false)] public string? ProofKind { get; set; }
    [Column("is_operator_advance")] public bool IsOperatorAdvance { get; set; }
    [Column("review_status"), MaxLength(25), Unicode(false)] public string ReviewStatus { get; set; } = "PendingReview";
    [Column("submitted_by")] public long SubmittedBy { get; set; }
    [Column("reviewed_by")] public long? ReviewedBy { get; set; }
    [Column("reviewed_at"), Precision(3)] public DateTimeOffset? ReviewedAt { get; set; }
    [Column("review_note"), MaxLength(500)] public string? ReviewNote { get; set; }
    [Column("note"), MaxLength(300)] public string? Note { get; set; }
    [Column("row_version")] public int RowVersion { get; set; } = 1;
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Chứng từ thoả thuận vựa, bàn giao, chuyển khoản, biên nhận hoặc giải trình gắn với lô / công nợ / báo trả / điều chỉnh.</summary>
public sealed class SupplierDocument : SupplyRecord
{
    [Column("parent_supply_record_id")] public long? ParentSupplyRecordId { get; set; }
    [Column("related_supply_record_id")] public long? RelatedSupplyRecordId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("supplier_party_id")] public long? SupplierPartyId { get; set; }
    [Column("doc_kind"), MaxLength(30), Unicode(false)] public string DocKind { get; set; } = "";
    [Column("file_uri"), MaxLength(500)] public string FileUri { get; set; } = "";
    [Column("content_type"), MaxLength(100), Unicode(false)] public string ContentType { get; set; } = "";
    [Column("file_size_bytes")] public long FileSizeBytes { get; set; }
    [Column("sha256"), MaxLength(64), Unicode(false)] public string Sha256 { get; set; } = "";
    [Column("uploaded_by")] public long UploadedBy { get; set; }
    [Column("note"), MaxLength(300)] public string? Note { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Hồ sơ ngoại lệ thiếu ảnh thả cho đúng một con cua đã nghiệm thu nhưng chết trước khi có ảnh thả.</summary>
public sealed class IntakeException : SupplyRecord
{
    [Column("exception_no"), MaxLength(24), Unicode(false)] public string ExceptionNo { get; set; } = "";
    [Column("parent_supply_record_id")] public long ParentSupplyRecordId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("crab_unit_id")] public long CrabUnitId { get; set; }
    [Column("mortality_event_id")] public long MortalityEventId { get; set; }
    [Column("evidence_id")] public long EvidenceId { get; set; }
    [Column("reason"), MaxLength(500)] public string? Reason { get; set; }
    [Column("review_status"), MaxLength(25), Unicode(false)] public string? ReviewStatus { get; set; }
    [Column("submitted_by")] public long SubmittedBy { get; set; }
    [Column("reviewed_by")] public long? ReviewedBy { get; set; }
    [Column("reviewed_at"), Precision(3)] public DateTimeOffset? ReviewedAt { get; set; }
    [Column("review_note"), MaxLength(500)] public string? ReviewNote { get; set; }
    [Column("row_version")] public int RowVersion { get; set; } = 1;
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

[Table("crab_unit")]
public sealed class CrabUnit
{
    [Key, Column("crab_unit_id")] public long CrabUnitId { get; set; }
    [Column("crab_code"), MaxLength(12), Unicode(false)] public string CrabCode { get; set; } = "";
    [Column("is_grading_test")] public bool IsGradingTest { get; set; }
    [Column("gradeai_tag"), MaxLength(23), Unicode(false)] public string? GradeAiTag { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("supply_lot_id")] public long? SupplyLotId { get; set; }
    [Column("goods_receipt_id")] public long? GoodsReceiptId { get; set; }
    [Column("species"), MaxLength(60)] public string Species { get; set; } = "";
    [Column("sex"), MaxLength(10), Unicode(false)] public string Sex { get; set; } = "";
    [Column("maturity"), MaxLength(20), Unicode(false)] public string Maturity { get; set; } = "";
    [Column("received_weight_g"), Precision(7, 1)] public decimal? ReceivedWeightG { get; set; }
    /// <summary>Healthy, Weak, Molting, Dead.</summary>
    [Column("condition"), MaxLength(20), Unicode(false)] public string Condition { get; set; } = "Healthy";
    /// <summary>Received, Holding, Graded, Allocated, Shipped, Delivered, Sold, Dead, Destroyed, Returned.</summary>
    [Column("inventory_status"), MaxLength(20), Unicode(false)] public string InventoryStatus { get; set; } = "Received";
    [Column("replaces_crab_unit_id")] public long? ReplacesCrabUnitId { get; set; }
    [Column("received_at"), Precision(3)] public DateTimeOffset ReceivedAt { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
    [Column("updated_at"), Precision(3)] public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Bảng gộp qc_record (V041): phân công kiểm phẩm (Assignment), phiếu kiểm phẩm (Inspection) và báo cáo thăm trại (SiteVisitReport) nằm chung một bảng, phân biệt bằng cột record_type.</summary>
[Table("qc_record")]
public abstract class QcRecord
{
    [Key, Column("qc_record_id")] public long QcRecordId { get; set; }
}

public sealed class QcAssignment : QcRecord
{
    /// <summary>IncomingInspection, GradingSession, SecondReview, SiteVisit, Dispatch, Dispute.</summary>
    [Column("assignment_kind"), MaxLength(20), Unicode(false)] public string AssignmentKind { get; set; } = "";
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("target_type"), MaxLength(30), Unicode(false)] public string TargetType { get; set; } = "";
    [Column("target_id")] public long TargetId { get; set; }
    [Column("qc_user_id")] public long QcUserId { get; set; }
    [Column("assigned_at"), Precision(3)] public DateTimeOffset AssignedAt { get; set; }
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Assigned";
    [Column("completed_at"), Precision(3)] public DateTimeOffset? CompletedAt { get; set; }
    [Column("scheduled_date")] public DateOnly? ScheduledDate { get; set; }
    [Column("scheduled_slot_code"), MaxLength(20), Unicode(false)] public string? ScheduledSlotCode { get; set; }
    [Column("schedule_site_id")] public long? ScheduleSiteId { get; set; }
    [Column("schedule_version")] public int? ScheduleVersion { get; set; }
    [Column("schedule_purpose"), MaxLength(20), Unicode(false)] public string? SchedulePurpose { get; set; }
    /// <summary>Pending, Accepted, Declined, TimedOut.</summary>
    [Column("response_status"), MaxLength(20), Unicode(false)] public string? ResponseStatus { get; set; }
    [Column("responded_at"), Precision(3)] public DateTimeOffset? RespondedAt { get; set; }
    [Column("responded_by")] public long? RespondedBy { get; set; }
    [Column("change_reason"), MaxLength(500)] public string? ChangeReason { get; set; }
    [Column("linked_po_id")] public long? LinkedPoId { get; set; }
    [Column("linked_receipt_id")] public long? LinkedReceiptId { get; set; }
    [Column("response_due_at"), Precision(3)] public DateTimeOffset? ResponseDueAt { get; set; }
    [Column("reminder_sent_at"), Precision(3)] public DateTimeOffset? ReminderSentAt { get; set; }
    [Column("attempt_no")] public int? AttemptNo { get; set; }
    [Column("schedule_round_key"), MaxLength(40), Unicode(false)] public string? ScheduleRoundKey { get; set; }
    [Column("assignment_source"), MaxLength(30), Unicode(false)] public string? AssignmentSource { get; set; }
    /// <summary>Giờ điểm danh có mặt tại trại, tách khỏi giờ trả lời lịch (<see cref="RespondedAt"/>).</summary>
    [Column("arrived_at"), Precision(3)] public DateTimeOffset? ArrivedAt { get; set; }
    /// <summary>Gps, AdminVerified, Legacy, Direct.</summary>
    [Column("arrival_method"), MaxLength(20), Unicode(false)] public string? ArrivalMethod { get; set; }
    [Column("arrival_confirmed_by")] public long? ArrivalConfirmedBy { get; set; }
    [Column("arrival_distance_m")] public int? ArrivalDistanceM { get; set; }
    [Column("arrival_accuracy_m")] public int? ArrivalAccuracyM { get; set; }
    /// <summary>Chuỗi ngẫu nhiên để bốc hộp phải kiểm khi thăm trại; giữ bí mật, không trả ra API.</summary>
    [Column("sample_seed"), MaxLength(32), Unicode(false)] public string? SampleSeed { get; set; }
    /// <summary>QC từ chối vì bận khung (Slot) hay không nhận cả chuyến (Visit).</summary>
    [Column("decline_scope"), MaxLength(10), Unicode(false)] public string? DeclineScope { get; set; }
}

[Table("qc_inspector_region")]
public sealed class QcInspectorRegion
{
    [Key, Column("qc_inspector_region_id")] public long QcInspectorRegionId { get; set; }
    [Column("qc_user_id")] public long QcUserId { get; set; }
    [Column("province_code"), MaxLength(10), Unicode(false)] public string ProvinceCode { get; set; } = "";
    [Column("province_name"), MaxLength(100)] public string ProvinceName { get; set; } = "";
    [Column("approval_status"), MaxLength(20), Unicode(false)] public string ApprovalStatus { get; set; } = "Pending";
    [Column("submitted_at"), Precision(3)] public DateTimeOffset SubmittedAt { get; set; }
    [Column("reviewed_at"), Precision(3)] public DateTimeOffset? ReviewedAt { get; set; }
    [Column("reviewed_by")] public long? ReviewedBy { get; set; }
    [Column("review_note"), MaxLength(300)] public string? ReviewNote { get; set; }
}

public sealed class QcInspection : QcRecord
{
    [Column("intake_reading_id")] public Guid? IntakeReadingId { get; set; }
    [Column("intake_evidence_id")] public long? IntakeEvidenceId { get; set; }
    [Column("inspection_no"), MaxLength(20), Unicode(false)] public string InspectionNo { get; set; } = "";
    /// <summary>Incoming, Grading, Dispatch, Dispute.</summary>
    [Column("inspection_kind"), MaxLength(20), Unicode(false)] public string InspectionKind { get; set; } = "";
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("goods_receipt_id")] public long? GoodsReceiptId { get; set; }
    [Column("crab_unit_id")] public long? CrabUnitId { get; set; }
    [Column("inspector_id")] public long InspectorId { get; set; }
    [Column("inspected_at"), Precision(3)] public DateTimeOffset InspectedAt { get; set; }
    [Column("species"), MaxLength(60)] public string? Species { get; set; }
    [Column("sex"), MaxLength(10), Unicode(false)] public string? Sex { get; set; }
    [Column("maturity"), MaxLength(20), Unicode(false)] public string? Maturity { get; set; }
    [Column("species_ok")] public bool? SpeciesOk { get; set; }
    [Column("alive")] public bool? Alive { get; set; }
    [Column("healthy")] public bool? Healthy { get; set; }
    [Column("two_claws")] public bool? TwoClaws { get; set; }
    [Column("food_safe")] public bool? FoodSafe { get; set; }
    [Column("weight_g"), Precision(7, 1)] public decimal? WeightG { get; set; }
    [Column("sensory_result"), MaxLength(300)] public string? SensoryResult { get; set; }
    /// <summary>Accepted, Rejected, Hold.</summary>
    [Column("conclusion"), MaxLength(20), Unicode(false)] public string Conclusion { get; set; } = "";
    [Column("reject_reason"), MaxLength(300)] public string? RejectReason { get; set; }
    [Column("replaces_inspection_id")] public long? ReplacesInspectionId { get; set; }
    /// <summary>ReturnedToSupplier, Destroyed, ReplacedInPlace.</summary>
    [Column("rejection_disposition"), MaxLength(20), Unicode(false)] public string? RejectionDisposition { get; set; }
    /// <summary>GradeAi, ExternalScale.</summary>
    [Column("weight_source"), MaxLength(20), Unicode(false)] public string? WeightSource { get; set; }
    [Column("external_scale_reason"), MaxLength(300)] public string? ExternalScaleReason { get; set; }
    [Column("tare_weight_g"), Precision(7, 1)] public decimal? TareWeightG { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Bảng gộp inventory_record (V042): sự kiện tồn (Event), xếp hộp (BoxAssignment) và phân bổ cua cho đơn (Allocation) nằm chung một bảng, phân biệt bằng cột record_type.</summary>
[Table("inventory_record")]
public abstract class InventoryRecord
{
    [Key, Column("inventory_record_id")] public long InventoryRecordId { get; set; }
}

public sealed class InventoryEvent : InventoryRecord
{
    [Column("crab_unit_id")] public long CrabUnitId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("event_type"), MaxLength(20), Unicode(false)] public string EventType { get; set; } = "";
    [Column("occurred_at"), Precision(3)] public DateTimeOffset OccurredAt { get; set; }
    [Column("quantity")] public int Quantity { get; set; } = 1;
    [Column("weight_g"), Precision(7, 1)] public decimal? WeightG { get; set; }
    [Column("reason"), MaxLength(300)] public string? Reason { get; set; }
    /// <summary>App, Station, Device, System, Qc.</summary>
    [Column("source"), MaxLength(20), Unicode(false)] public string Source { get; set; } = "App";
    [Column("slot_id")] public long? SlotId { get; set; }
    [Column("site_id")] public long? SiteId { get; set; }
    [Column("evidence_id")] public long? EvidenceId { get; set; }
    [Column("actor_id")] public long? ActorId { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

public sealed class HoldingOperation : BatchRecord
{
    [Column("holding_code"), MaxLength(20), Unicode(false)] public string HoldingCode { get; set; } = "";
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("method"), MaxLength(100)] public string Method { get; set; } = "";
    [Column("stocked_at"), Precision(3)] public DateTimeOffset StockedAt { get; set; }
    [Column("expected_end_date")] public DateOnly ExpectedEndDate { get; set; }
    [Column("actual_end_at"), Precision(3)] public DateTimeOffset? ActualEndAt { get; set; }
    [Column("responsible_user_id")] public long ResponsibleUserId { get; set; }
    /// <summary>Active, Harvesting, Closed.</summary>
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Active";
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

public sealed class BoxAssignment : InventoryRecord
{
    [Column("crab_unit_id")] public long CrabUnitId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("slot_id")] public long SlotId { get; set; }
    [Column("assigned_at"), Precision(3)] public DateTimeOffset AssignedAt { get; set; }
    [Column("left_at"), Precision(3)] public DateTimeOffset? LeftAt { get; set; }
    /// <summary>Stock, Restock, Move.</summary>
    [Column("box_reason"), MaxLength(20), Unicode(false)] public string Reason { get; set; } = "";
    /// <summary>Moved, Died, Harvested, Destroyed, Returned.</summary>
    [Column("leave_reason"), MaxLength(20), Unicode(false)] public string? LeaveReason { get; set; }
    [Column("evidence_id")] public long? EvidenceId { get; set; }
    [Column("actor_id")] public long ActorId { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

[Table("procurement_terms_history")]
public sealed class ProcurementTermsHistory
{
    [Key, Column("history_id")] public long HistoryId { get; set; }
    [Column("po_id")] public long PoId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("terms_version_no")] public int TermsVersionNo { get; set; }
    [Column("supplier_party_id")] public long SupplierPartyId { get; set; }
    [Column("unit_price"), Precision(18, 0)] public decimal UnitPrice { get; set; }
    [Column("credit_days")] public int CreditDays { get; set; }
    [Column("replacement_window_hours")] public int ReplacementWindowHours { get; set; }
    [Column("min_weight_g")] public int? MinWeightG { get; set; }
    [Column("max_weight_g")] public int? MaxWeightG { get; set; }
    [Column("price_valid_until")] public DateOnly? PriceValidUntil { get; set; }
    [Column("agreement_doc_id")] public long? AgreementDocId { get; set; }
    [Column("reason"), MaxLength(500)] public string? Reason { get; set; }
    [Column("requested_by")] public long? RequestedBy { get; set; }
    [Column("approved_by")] public long? ApprovedBy { get; set; }
    [Column("effective_at"), Precision(3)] public DateTimeOffset EffectiveAt { get; set; }
    [Column("is_active")] public bool IsActive { get; set; } = true;
}

[Table("operator_creation_restriction")]
public sealed class OperatorCreationRestriction
{
    [Key, Column("restriction_id")] public long RestrictionId { get; set; }
    [Column("operator_id")] public long OperatorId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("po_id")] public long PoId { get; set; }
    [Column("status"), MaxLength(20), Unicode(false)] public string Status { get; set; } = "Active";
    [Column("fault_category"), MaxLength(40), Unicode(false)] public string FaultCategory { get; set; } = "Undetermined";
    [Column("reason"), MaxLength(500)] public string Reason { get; set; } = "";
    [Column("evidence_id")] public long? EvidenceId { get; set; }
    [Column("decided_by")] public long DecidedBy { get; set; }
    [Column("decided_at"), Precision(3)] public DateTimeOffset DecidedAt { get; set; }
    [Column("reviewed_by")] public long? ReviewedBy { get; set; }
    [Column("reviewed_at"), Precision(3)] public DateTimeOffset? ReviewedAt { get; set; }
    [Column("review_note"), MaxLength(500)] public string? ReviewNote { get; set; }
}

[Table("procurement_idempotency")]
public sealed class ProcurementIdempotency
{
    [Key, Column("idempotency_id")] public long IdempotencyId { get; set; }
    [Column("scope"), MaxLength(40), Unicode(false)] public string Scope { get; set; } = "";
    [Column("target_key"), MaxLength(60), Unicode(false)] public string TargetKey { get; set; } = "";
    [Column("idempotency_key"), MaxLength(80), Unicode(false)] public string IdempotencyKey { get; set; } = "";
    [Column("payload_hash"), MaxLength(64), Unicode(false)] public string PayloadHash { get; set; } = "";
    [Column("response_json")] public string ResponseJson { get; set; } = "";
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}

[Table("procurement_refund_obligation")]
public sealed class ProcurementRefundObligation
{
    [Key, Column("obligation_id")] public long ObligationId { get; set; }
    [Column("batch_id")] public long BatchId { get; set; }
    [Column("obligation_kind"), MaxLength(30), Unicode(false)] public string ObligationKind { get; set; } = "";
    [Column("source_record_id")] public long SourceRecordId { get; set; }
    [Column("instruction_id")] public long InstructionId { get; set; }
    [Column("amount"), Precision(18, 0)] public decimal Amount { get; set; }
    [Column("reconciliation_version")] public int ReconciliationVersion { get; set; }
    [Column("created_at"), Precision(3)] public DateTimeOffset CreatedAt { get; set; }
}
