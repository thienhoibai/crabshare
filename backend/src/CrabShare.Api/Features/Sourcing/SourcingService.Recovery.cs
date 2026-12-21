using System.Data;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed partial class SourcingService
{
    /// <summary>
    /// Cho phép người nuôi (hoặc Admin) huỷ phiếu nhận khi chưa kiểm con nào (0 con đã ghi), trả lại hạn mức đơn mua nguồn và Lô.
    /// </summary>
    public async Task<GoodsReceiptResponse> CancelReceiptAsync(string receiptNo, ReceiptCancelRequest? req, CancellationToken ct)
    {
        if (req is not null) BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts
                              .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            if (!me.IsInRole(Roles.PlatformAdmin))
                await access.RequireOperatorAsync(batch, ct);

            if (receipt.Status is not ("Inspecting" or "PendingVerification" or "Flagged"))
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng hoặc đã huỷ.");
            if (receipt.AcceptedCount + receipt.RejectedCount > 0)
                throw new BusinessRuleException("sourcing.receipt_has_inspections",
                    "Phiếu đã kiểm ít nhất 1 con; không thể tự huỷ — hãy hoàn tất phiếu hoặc nhờ Admin xử lý.");

            var now = clock.GetUtcNow();
            var previousStatus = receipt.Status;
            var reason = string.IsNullOrWhiteSpace(req?.Reason) ? null : req.Reason.Trim();
            receipt.Status = "Cancelled";
            receipt.CompletedAt = now;
            if (reason is not null) receipt.RemoteReviewNote = reason;

            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);
            await db.IncomingGradeAiAssessments
                .Where(a => a.ReceiptId == receipt.SupplyRecordId && a.InspectionId == null && a.Status != "Cancelled")
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, "Cancelled"), ct);
            await qc.CancelAsync(QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);

            if (batch.IsSingleSupplierV2() && receipt.InspectionMode == "OnSite" && receipt.SourceScheduleAssignmentId != null)
            {
                po.ScheduleStatus = await qc.RestorePoScheduleAfterCancelAsync(
                    batch.BatchId,
                    po.SupplyRecordId,
                    receipt.QcUserId,
                    po.ScheduledDate,
                    po.ScheduledSlotCode,
                    po.ScheduleSiteId ?? receipt.SiteId,
                    po.ScheduleVersion,
                    po.SchedulePurpose,
                    ct);
                if (po.ScheduleStatus != "Confirmed")
                {
                    po.ScheduleArrivedAt = null;
                    po.ScheduleArrivedBy = null;
                }
                po.UpdatedAt = now;
            }
            if (batch.IsSingleSupplierV2() && po.InitialDeliveryDueAt is { } initialDue &&
                !InitialProcurement.HasRealDelivery(po) && now > initialDue)
            {
                await ReleasePoSchedulesAsync(po, "NotRequired", "Phiếu nhận 0 con đã huỷ sau hạn giao lần đầu", now, ct);
                po.ProcurementCaseStatus = po.ExtensionLimitAt is { } extLimit && now >= extLimit
                    ? "Reconciliation"
                    : "DeliveryOverdue";
                po.ProcurementCaseAt ??= initialDue;
                po.ProcurementReviewDueAt ??= po.ProcurementCaseAt.Value.AddHours(batch.ProcAdminReviewHours ?? 24);
                po.CaseVersion++;
                po.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "cancel",
                new { status = previousStatus }, new { receipt.Status, reason, poScheduleStatus = po.ScheduleStatus }, ct);
        }, ct, IsolationLevel.Serializable);

        return await ReceiptAsync(receiptNo, ct);
    }

    /// <summary>Admin phân công lại ngẫu nhiên một QC khác khi QC hiện tại gặp sự cố giữa chừng (BR-017).</summary>
    public async Task<GoodsReceiptResponse> ReassignReceiptQcAsync(string receiptNo, AdminReceiptActionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (string.IsNullOrWhiteSpace(req.Reason))
            throw new BusinessRuleException("sourcing.reason_required", "Cần nhập lý do phân công lại QC.");

        var reassigned = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts
                              .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            if (receipt.Status is not ("Inspecting" or "PendingVerification" or "Flagged"))
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng, không cần phân công lại.");

            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            var (oldQcUserId, assignment) = await qc.ReassignAsync(
                QcAssignmentKinds.IncomingInspection, receipt.BatchId, "GoodsReceipt", receipt.SupplyRecordId, ct);
            receipt.QcUserId = assignment.QcUserId;
            await db.SaveChangesAsync(ct);

            var reason = req.Reason.Trim();
            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "admin_reassign_qc",
                new { qcUserId = oldQcUserId },
                new { qcUserId = assignment.QcUserId, assignmentId = assignment.QcRecordId, reason }, ct);

            return (assignment.QcUserId, batch.BatchCode, receipt.ReceiptNo, reason);
        }, ct, IsolationLevel.Serializable);

        if (emailNotifier is not null)
        {
            await emailNotifier.NotifyQcAssignedAsync(reassigned.QcUserId, QcAssignmentKinds.IncomingInspection,
                reassigned.BatchCode, $"Phân công lại phiếu {reassigned.ReceiptNo}", reassigned.reason, ct);
        }

        return await ReceiptAsync(receiptNo, ct);
    }

    /// <summary>
    /// Admin đóng hoặc huỷ phiếu sự cố bị treo: nếu đã kiểm >= 1 con thì chốt Completed theo số thực tế để nhả hạn mức phần còn thiếu;
    /// nếu chưa kiểm con nào (0 con) thì huỷ phiếu (Cancelled).
    /// </summary>
    public async Task<GoodsReceiptResponse> AdminCloseReceiptAsync(string receiptNo, AdminReceiptActionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (string.IsNullOrWhiteSpace(req.Reason))
            throw new BusinessRuleException("sourcing.reason_required", "Cần nhập lý do đóng phiếu sự cố.");

        (long OperatorId, string BatchCode, int Accepted, int Rejected, long WeightG)? completedInfo = null;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts
                              .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            if (receipt.Status is not ("Inspecting" or "PendingVerification" or "Flagged"))
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");

            var now = clock.GetUtcNow();
            var reason = req.Reason.Trim();
            if (receipt.AcceptedCount + receipt.RejectedCount == 0)
            {
                var prevStatus = receipt.Status;
                receipt.Status = "Cancelled";
                receipt.CompletedAt = now;
                receipt.RemoteReviewNote = reason;
                var lotCancel = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
                var poCancel = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lotCancel.ProcurementOrderId, ct);
                var batchCancel = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == receipt.BatchId, ct);
                await db.IncomingGradeAiAssessments
                    .Where(a => a.ReceiptId == receipt.SupplyRecordId && a.InspectionId == null && a.Status != "Cancelled")
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, "Cancelled"), ct);
                await qc.CancelAsync(QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
                if (batchCancel.IsSingleSupplierV2() && receipt.InspectionMode == "OnSite" && receipt.SourceScheduleAssignmentId != null)
                {
                    poCancel.ScheduleStatus = await qc.RestorePoScheduleAfterCancelAsync(
                        batchCancel.BatchId,
                        poCancel.SupplyRecordId,
                        receipt.QcUserId,
                        poCancel.ScheduledDate,
                        poCancel.ScheduledSlotCode,
                        poCancel.ScheduleSiteId ?? receipt.SiteId,
                        poCancel.ScheduleVersion,
                        poCancel.SchedulePurpose,
                        ct);
                    if (poCancel.ScheduleStatus != "Confirmed")
                    {
                        poCancel.ScheduleArrivedAt = null;
                        poCancel.ScheduleArrivedBy = null;
                    }
                    poCancel.UpdatedAt = now;
                }
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "admin_cancel",
                    new { status = prevStatus }, new { receipt.Status, reason, poScheduleStatus = poCancel.ScheduleStatus }, ct);
                return;
            }

            if (receipt.InspectionMode == "Remote" && receipt.Status == "Flagged")
            {
                throw new BusinessRuleException("sourcing.flagged_cannot_force_close",
                    "Phiếu kiểm từ xa đang bị gắn cờ (cần chụp lại hoặc kiểm tra thực địa); hãy rút cờ hoặc hoàn tất xác minh trước khi đóng phiếu.");
            }
            if (receipt.InspectionMode == "Remote"
                && await db.CrabUnits.AnyAsync(c => c.GoodsReceiptId == receipt.SupplyRecordId && c.InventoryStatus == "PendingVerification", ct))
            {
                throw new BusinessRuleException("sourcing.remote_review_required",
                    "Phiếu kiểm từ xa đang có cua chờ duyệt; hãy duyệt từ xa (Approve/Reject) hoặc phân công lại QC.");
            }

            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {lot.ProcurementOrderId}")
                .SingleAsync(ct);
            if (po.ShortageIncidentStatus == "InfeasibleEscalated")
                throw new BusinessRuleException("sourcing.shortage_infeasible_escalated",
                    "Đơn mua đã chuyển cấp xử lý sự cố thiếu hàng không khả thi; hãy mở lại đơn mua trước khi đóng phiếu.");
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            receipt.UninspectedCount = Math.Max(0, lot.DeclaredCount + (receipt.ReplacementDeliveredCount ?? 0) - (receipt.AcceptedCount + receipt.RejectedCount));
            receipt.CloseReason = reason;
            receipt.ClosedBy = me.UserId;
            completedInfo = await FinalizeReceiptCoreAsync(receipt, lot, batch, po, now, "admin_force_complete", reason, ct);
        }, ct, IsolationLevel.Serializable);

        if (completedInfo is { } c && emailNotifier is not null)
        {
            await emailNotifier.NotifyIncomingInspectionCompletedAsync(
                c.OperatorId, c.BatchCode, receiptNo, c.Accepted, c.Rejected, c.WeightG, ct);
        }
        await NotifyGradingQcAsync(ct);

        return await ReceiptAsync(receiptNo, ct);
    }
}
