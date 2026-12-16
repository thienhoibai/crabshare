using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed partial class SourcingService
{
    private async Task<PartySite?> ResolveReceivingSiteAsync(Batch batch, long? requestedSiteId, CancellationToken ct)
    {
        var ownParty = await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
        if (requestedSiteId is { } sid)
        {
            return await db.PartySites.AsNoTracking()
                       .SingleOrDefaultAsync(s => s.PartyRecordId == sid
                           && (s.PartyId == ownParty || s.PartyId == batch.ExecutorPartyId)
                           && (s.SiteType == "Farm" || s.SiteType == "QcStation" || s.SiteType == "Warehouse"), ct)
                   ?? throw new NotFoundException("sourcing.site_not_found", "Địa điểm nhận không thuộc đơn vị thực hiện.");
        }

        if (batch.DispatchSiteId is { } dispatchId)
        {
            var dispatchSite = await db.PartySites.AsNoTracking()
                .SingleOrDefaultAsync(s => s.PartyRecordId == dispatchId, ct);
            if (dispatchSite is not null) return dispatchSite;
        }

        return await db.PartySites.AsNoTracking()
            .Where(s => (s.PartyId == ownParty || s.PartyId == batch.ExecutorPartyId) && s.Status == "Active"
                && (s.SiteType == "Farm" || s.SiteType == "QcStation" || s.SiteType == "Warehouse"))
            .OrderByDescending(s => s.SiteType == "Farm")
            .ThenByDescending(s => s.IsDefault)
            .ThenBy(s => s.PartyRecordId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ScheduleSlotsResponse> GetPoScheduleSlotsAsync(string poNo, DateOnly? date, CancellationToken ct)
    {
        var po = await db.ProcurementOrders.AsNoTracking().SingleOrDefaultAsync(p => p.PoNo == poNo, ct)
                 ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == po.BatchId, ct);
        await access.RequireOperatorOrAdminReadAsync(batch, ct);

        var targetDate = date ?? po.ScheduledDate ?? batch.ExpectedReceiptDate ?? TodayVn(clock.GetUtcNow());
        var (slots, recommended) = await qc.GetSlotAvailabilityAsync(batch.BatchId, targetDate, ct);
        return new ScheduleSlotsResponse(targetDate, slots, recommended);
    }

    public async Task<ProcurementOrderResponse> SchedulePoAsync(string poNo, ScheduleProcurementOrderRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!QcScheduleSlots.IsValid(req.ScheduledSlotCode))
            throw new BusinessRuleException("sourcing.invalid_schedule_slot", "Khung giờ hẹn kiểm đầu vào không hợp lệ.");

        (long QcUserId, string BatchCode, string SlotLabel, DateOnly Date, int ExpectedCount, string Purpose)? mailInfo = null;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches
                            .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {po.BatchId}")
                            .SingleAsync(ct);
            await access.RequireOperatorAsync(batch, ct);
            if (!batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.v2_only", "Lịch kiểm trước khi giao chỉ áp dụng cho Lô hợp tác V2.");
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
            if (po.ShortageIncidentStatus == "InfeasibleEscalated")
                throw new BusinessRuleException("sourcing.po_infeasible_escalated", "Đơn mua đã chuyển luồng sự cố không khả thi.");

            if (req.ExpectedScheduleVersion is { } expectedVer && expectedVer != po.ScheduleVersion)
                throw new ConflictException("sourcing.schedule_version_conflict", "Lịch hẹn đã thay đổi; vui lòng tải lại trước khi cập nhật.");

            var hasOpen = await db.GoodsReceipts.AnyAsync(r =>
                r.BatchId == batch.BatchId &&
                (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
            if (hasOpen)
                throw new BusinessRuleException("sourcing.open_receipt_exists", "Đang có phiếu nhận hàng chưa hoàn tất; không thể đổi lịch lúc này.");

            var now = clock.GetUtcNow();
            var todayVn = TodayVn(now);
            if (req.ScheduledDate < todayVn || QcScheduleSlots.IsSlotInPast(req.ScheduledDate, req.ScheduledSlotCode, now))
                throw new BusinessRuleException("sourcing.schedule_in_past", "Không thể đặt lịch kiểm ở thời điểm đã qua.");

            var acceptedCompleted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
            var isReplacement = po.ShortageStartedAt != null ||
                await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Completed", ct);
            var purpose = isReplacement ? "Replacement" : "Initial";

            if (!isReplacement)
            {
                if (batch.SupplierPriceValidUntil is { } validUntil && req.ScheduledDate > validUntil)
                    throw new BusinessRuleException("sourcing.schedule_exceeds_price_validity",
                        "Ngày hẹn kiểm vượt quá hạn giữ giá của nhà cung cấp; hãy xác nhận gia hạn báo giá trước.");
            }
            else if (po.ReplacementDueAt is { } repDue)
            {
                var repDueDate = DateOnly.FromDateTime(repDue.ToOffset(VietnamOffset).DateTime);
                if (req.ScheduledDate > repDueDate && po.ShortageIncidentStatus != "AdminLateApproved")
                    throw new BusinessRuleException("sourcing.replacement_overdue",
                        "Lịch giao bù trực tiếp vượt quá hạn giao bù; cần Admin chấp thuận giao muộn trước.");
            }

            var site = await ResolveReceivingSiteAsync(batch, req.SiteId ?? po.ScheduleSiteId, ct);
            var activeExisting = await db.QcAssignments.SingleOrDefaultAsync(a =>
                a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                a.TargetType == "ProcurementOrder" &&
                a.TargetId == po.SupplyRecordId &&
                a.Status == "Assigned", ct);
            if (activeExisting is not null)
            {
                activeExisting.Status = "Reassigned";
                activeExisting.CompletedAt = now;
                activeExisting.ChangeReason = string.IsNullOrWhiteSpace(req.Reason) ? "Trại cập nhật lịch hẹn" : req.Reason.Trim();
                await db.SaveChangesAsync(ct);
            }

            var declinedOnSlot = await db.QcAssignments.AsNoTracking()
                .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                            a.TargetType == "ProcurementOrder" &&
                            a.TargetId == po.SupplyRecordId &&
                            a.ScheduledDate == req.ScheduledDate &&
                            a.ScheduledSlotCode == req.ScheduledSlotCode &&
                            a.SchedulePurpose == purpose &&
                            a.ResponseStatus == "Declined")
                .Select(a => a.QcUserId)
                .Distinct()
                .ToListAsync(ct);

            var nextVer = po.ScheduleVersion + 1;
            var (assigned, _) = await qc.AssignScheduledForPoAsync(
                batch.BatchId, po.SupplyRecordId, req.ScheduledDate, req.ScheduledSlotCode,
                site?.PartyRecordId, nextVer, purpose, declinedOnSlot, ct);

            po.ScheduledDate = req.ScheduledDate;
            po.ScheduledSlotCode = req.ScheduledSlotCode;
            po.ScheduleSiteId = site?.PartyRecordId;
            po.ScheduleVersion = nextVer;
            po.SchedulePurpose = purpose;
            po.ScheduleStatus = assigned is not null ? "PendingQcResponse" : "WaitingForQc";
            po.ScheduleIncidentNote = null;
            po.ScheduleIncidentAt = null;
            po.ScheduleIncidentEvidenceId = null;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            if (assigned is null)
            {
                await alerts.RaiseAsync(
                    batch.BatchId,
                    AlertType.MilestoneDelay,
                    AlertSeverity.High,
                    $"Đơn mua {po.PoNo} ({req.ScheduledDate:dd/MM/yyyy} · {QcScheduleSlots.Label(req.ScheduledSlotCode)}) chưa có QC trống lịch; cần Admin bố trí QC.",
                    TimeSpan.FromHours(1),
                    ct);
            }
            else
            {
                mailInfo = (
                    assigned.QcUserId,
                    batch.BatchCode,
                    QcScheduleSlots.Label(req.ScheduledSlotCode) ?? req.ScheduledSlotCode,
                    req.ScheduledDate,
                    Math.Max(0, po.Quantity - acceptedCompleted),
                    purpose);
            }

            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "schedule_qc", null,
                new { po.PoNo, nextVer, req.ScheduledDate, req.ScheduledSlotCode, purpose, po.ScheduleStatus, qcUserId = assigned?.QcUserId, reason = req.Reason?.Trim() }, ct);
        }, ct, IsolationLevel.Serializable);

        if (mailInfo is { } m && emailNotifier is not null)
        {
            var title = m.Purpose == "Replacement" ? $"Lịch kiểm giao bù {poNo}" : $"Lịch kiểm đầu vào {poNo}";
            await emailNotifier.NotifyQcAssignedAsync(m.QcUserId, QcAssignmentKinds.IncomingInspection, m.BatchCode,
                title, $"Ngày {m.Date:dd/MM/yyyy} · {m.SlotLabel} · Dự kiến {m.ExpectedCount:N0} con", ct);
        }

        return await OrderAsync(poNo, ct);
    }

    public async Task<ProcurementOrderResponse> ReportPoScheduleIncidentAsync(string poNo, ReportScheduleIncidentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches
                            .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {po.BatchId}")
                            .SingleAsync(ct);
            await access.RequireOperatorAsync(batch, ct);
            if (!batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.v2_only", "Chỉ áp dụng cho đơn mua nguồn V2.");
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");

            var now = clock.GetUtcNow();
            if (req.EvidenceId is { } evId)
            {
                var okEv = await db.Evidences.AsNoTracking()
                    .AnyAsync(e => e.EvidenceRecordId == evId && e.BatchId == batch.BatchId && e.ReviewStatus != "Rejected", ct);
                if (!okEv)
                    throw new NotFoundException("holding.photo_not_found", "Không tìm thấy bằng chứng hợp lệ thuộc Lô này.");
            }

            po.ScheduleIncidentNote = $"[{req.IncidentKind}] {req.Reason.Trim()}";
            if (po.ScheduleIncidentNote.Length > 500)
                po.ScheduleIncidentNote = po.ScheduleIncidentNote[..500];
            po.ScheduleIncidentAt = now;
            po.ScheduleIncidentEvidenceId = req.EvidenceId;
            if (req.IncidentKind is "QcNoShow" or "GoodsArrivedQcAbsent")
                po.ScheduleStatus = "IncidentReported";
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await alerts.RaiseAsync(
                batch.BatchId,
                AlertType.MilestoneDelay,
                AlertSeverity.High,
                $"Trại báo sự cố lịch kiểm {po.PoNo} ({req.IncidentKind}): {req.Reason.Trim()}",
                TimeSpan.FromHours(1),
                ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "report_schedule_incident", null,
                new { po.PoNo, req.IncidentKind, req.Reason, req.EvidenceId, po.ScheduleStatus, reportedAt = now }, ct);
        }, ct, IsolationLevel.Serializable);

        return await OrderAsync(poNo, ct);
    }

    public async Task<ProcurementOrderResponse> AdminReassignPoQcAsync(string poNo, AdminReassignPoQcRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("sourcing.admin_required", "Chỉ Admin mới được bố trí hoặc phân công lại QC cho lịch đơn mua.");
        if (!string.IsNullOrWhiteSpace(req.ScheduledSlotCode) && !QcScheduleSlots.IsValid(req.ScheduledSlotCode))
            throw new BusinessRuleException("sourcing.invalid_schedule_slot", "Khung giờ hẹn kiểm đầu vào không hợp lệ.");

        (long QcUserId, string BatchCode, string SlotLabel, DateOnly Date, int ExpectedCount)? mailInfo = null;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct);
            if (!batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.v2_only", "Chỉ áp dụng cho đơn mua nguồn V2.");
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");

            var hasOpen = await db.GoodsReceipts.AnyAsync(r =>
                r.BatchId == batch.BatchId &&
                (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
            if (hasOpen)
                throw new BusinessRuleException("sourcing.open_receipt_exists", "Đơn mua đang có phiếu nhận mở; hãy phân công lại trực tiếp trên phiếu nhận.");

            var now = clock.GetUtcNow();
            var targetDate = req.ScheduledDate ?? po.ScheduledDate ?? batch.ExpectedReceiptDate ?? TodayVn(now);
            var targetSlot = !string.IsNullOrWhiteSpace(req.ScheduledSlotCode)
                ? req.ScheduledSlotCode.Trim()
                : (po.ScheduledSlotCode ?? QcScheduleSlots.DefaultSlotCode);
            if (QcScheduleSlots.IsSlotInPast(targetDate, targetSlot, now))
                throw new BusinessRuleException("sourcing.schedule_in_past", "Không thể bố trí QC vào khung giờ đã qua.");

            var acceptedCompleted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
            var purpose = po.SchedulePurpose ?? (po.ShortageStartedAt != null ||
                await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Completed", ct)
                ? "Replacement" : "Initial");

            var current = await db.QcAssignments.SingleOrDefaultAsync(a =>
                a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                a.TargetType == "ProcurementOrder" &&
                a.TargetId == po.SupplyRecordId &&
                a.Status == "Assigned", ct);
            var exclude = new HashSet<long>();
            if (current is not null)
            {
                exclude.Add(current.QcUserId);
                current.Status = "Reassigned";
                current.CompletedAt = now;
                current.ChangeReason = req.Reason.Trim();
                await db.SaveChangesAsync(ct);
            }

            var declinedOnSlot = await db.QcAssignments.AsNoTracking()
                .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                            a.TargetType == "ProcurementOrder" &&
                            a.TargetId == po.SupplyRecordId &&
                            a.ScheduledDate == targetDate &&
                            a.ScheduledSlotCode == targetSlot &&
                            a.ResponseStatus == "Declined")
                .Select(a => a.QcUserId)
                .Distinct()
                .ToListAsync(ct);
            foreach (var id in declinedOnSlot) exclude.Add(id);

            var site = await ResolveReceivingSiteAsync(batch, po.ScheduleSiteId, ct);
            var nextVer = po.ScheduleVersion + 1;
            var (assigned, _) = await qc.AssignScheduledForPoAsync(
                batch.BatchId, po.SupplyRecordId, targetDate, targetSlot,
                site?.PartyRecordId, nextVer, purpose, exclude, ct);
            if (assigned is null)
                throw new BusinessRuleException("qc.no_replacement", "Không còn Nhân viên kiểm phẩm nào khác trống lịch và không xung đột cho khung giờ này (BR-017).");

            po.ScheduledDate = targetDate;
            po.ScheduledSlotCode = targetSlot;
            po.ScheduleSiteId = site?.PartyRecordId;
            po.ScheduleVersion = nextVer;
            po.SchedulePurpose = purpose;
            po.ScheduleStatus = "PendingQcResponse";
            po.ScheduleIncidentNote = null;
            po.ScheduleIncidentAt = null;
            po.ScheduleIncidentEvidenceId = null;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            mailInfo = (
                assigned.QcUserId,
                batch.BatchCode,
                QcScheduleSlots.Label(targetSlot) ?? targetSlot,
                targetDate,
                Math.Max(0, po.Quantity - acceptedCompleted));

            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "admin_reassign_po_qc",
                new { previousQcUserId = current?.QcUserId },
                new { qcUserId = assigned.QcUserId, nextVer, targetDate, targetSlot, reason = req.Reason.Trim() }, ct);
        }, ct, IsolationLevel.Serializable);

        if (mailInfo is { } m && emailNotifier is not null)
        {
            await emailNotifier.NotifyQcAssignedAsync(m.QcUserId, QcAssignmentKinds.IncomingInspection, m.BatchCode,
                $"Bố trí kiểm đầu vào {poNo}", $"Ngày {m.Date:dd/MM/yyyy} · {m.SlotLabel} · Dự kiến {m.ExpectedCount:N0} con", ct);
        }

        return await OrderAsync(poNo, ct);
    }

    public async Task<QcScheduleRespondResponse> RespondQcScheduleAsync(long assignmentId, RespondQcScheduleRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (req.Decision == "Decline" && string.IsNullOrWhiteSpace(req.Reason))
            throw new BusinessRuleException("qc.reason_required", "Vui lòng nhập lý do khi từ chối lịch kiểm.");

        (long QcUserId, string BatchCode, string PoNo, string SlotLabel, DateOnly Date, int ExpectedCount)? nextMail = null;
        var result = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var assignment = await db.QcAssignments.SingleOrDefaultAsync(a =>
                                 a.QcRecordId == assignmentId &&
                                 a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                                 a.TargetType == "ProcurementOrder", ct)
                             ?? throw new NotFoundException("qc.assignment_not_found", "Không tìm thấy lịch phân công kiểm đầu vào.");
            if (assignment.QcUserId != me.UserId)
                throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công lịch kiểm này (BR-017).");
            if (assignment.Status != "Assigned" || assignment.ResponseStatus != "Pending")
                throw new BusinessRuleException("qc.schedule_already_responded", "Lịch hẹn này đã được phản hồi hoặc đã được thay thế.");

            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {assignment.TargetId}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            if (req.ScheduleVersion != po.ScheduleVersion || assignment.ScheduleVersion != po.ScheduleVersion)
                throw new ConflictException("sourcing.schedule_version_conflict", "Lịch hẹn đã cập nhật phiên bản mới; vui lòng tải lại danh sách việc.");

            var eligible = await qc.EligibleAsync(assignment.BatchId, null, ct);
            if (!eligible.Contains(me.UserId))
                throw new ForbiddenException("qc.not_assigned", "Tài khoản QC không còn đủ điều kiện kiểm Lô này (BR-017).");

            var now = clock.GetUtcNow();
            if (req.Decision == "Accept")
            {
                assignment.ResponseStatus = "Accepted";
                assignment.RespondedAt = now;
                assignment.RespondedBy = me.UserId;
                po.ScheduleStatus = "Confirmed";
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "accept_schedule", null,
                    new { po.PoNo, po.ScheduleVersion, assignment.ScheduledDate, assignment.ScheduledSlotCode }, ct);
                return new QcScheduleRespondResponse(assignment.QcRecordId, po.PoNo, "Accept", po.ScheduleVersion, po.ScheduleStatus);
            }

            var declineReason = req.Reason!.Trim();
            assignment.Status = "Reassigned";
            assignment.ResponseStatus = "Declined";
            assignment.RespondedAt = now;
            assignment.RespondedBy = me.UserId;
            assignment.CompletedAt = now;
            assignment.ChangeReason = declineReason;
            await db.SaveChangesAsync(ct);

            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == po.BatchId, ct);
            var acceptedCompleted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;

            var sDate = assignment.ScheduledDate ?? po.ScheduledDate ?? TodayVn(now);
            var sSlot = assignment.ScheduledSlotCode ?? po.ScheduledSlotCode ?? QcScheduleSlots.DefaultSlotCode;
            var purpose = assignment.SchedulePurpose ?? po.SchedulePurpose ?? "Initial";
            var excluded = await db.QcAssignments.AsNoTracking()
                .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                            a.TargetType == "ProcurementOrder" &&
                            a.TargetId == po.SupplyRecordId &&
                            a.ScheduledDate == sDate &&
                            a.ScheduledSlotCode == sSlot &&
                            a.SchedulePurpose == purpose &&
                            a.ResponseStatus == "Declined")
                .Select(a => a.QcUserId)
                .Distinct()
                .ToListAsync(ct);

            var (nextQc, _) = await qc.AssignScheduledForPoAsync(
                po.BatchId, po.SupplyRecordId, sDate, sSlot,
                assignment.ScheduleSiteId ?? po.ScheduleSiteId, po.ScheduleVersion, purpose, excluded, ct);

            po.ScheduleStatus = nextQc is not null ? "PendingQcResponse" : "WaitingForQc";
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            if (nextQc is null)
            {
                await alerts.RaiseAsync(
                    po.BatchId,
                    AlertType.MilestoneDelay,
                    AlertSeverity.High,
                    $"QC từ chối lịch kiểm {po.PoNo} ({sDate:dd/MM/yyyy} · {QcScheduleSlots.Label(sSlot)}) và không còn QC thay thế; cần Admin bố trí QC.",
                    TimeSpan.FromHours(1),
                    ct);
            }
            else
            {
                nextMail = (
                    nextQc.QcUserId,
                    batch.BatchCode,
                    po.PoNo,
                    QcScheduleSlots.Label(sSlot) ?? sSlot,
                    sDate,
                    Math.Max(0, po.Quantity - acceptedCompleted));
            }

            await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "decline_schedule", null,
                new { po.PoNo, po.ScheduleVersion, reason = declineReason, replacementQcUserId = nextQc?.QcUserId, po.ScheduleStatus }, ct);
            return new QcScheduleRespondResponse(assignment.QcRecordId, po.PoNo, "Decline", po.ScheduleVersion, po.ScheduleStatus);
        }, ct, IsolationLevel.Serializable);

        if (nextMail is { } m && emailNotifier is not null)
        {
            await emailNotifier.NotifyQcAssignedAsync(m.QcUserId, QcAssignmentKinds.IncomingInspection, m.BatchCode,
                $"Lịch kiểm đầu vào {m.PoNo}", $"Ngày {m.Date:dd/MM/yyyy} · {m.SlotLabel} · Dự kiến {m.ExpectedCount:N0} con", ct);
        }

        return result;
    }

    public async Task<ScaleEvidenceUploadResponse> UploadScaleEvidenceAsync(string receiptNo, IFormFile file, CancellationToken ct)
    {
        if (images is null || files is null)
            throw new InvalidOperationException("Chưa cấu hình lưu trữ ảnh bằng chứng.");
        if (file is null || file.Length <= 0)
            throw new AppException(400, "evidence.image_required", "Vui lòng chọn ảnh chụp cân ngoài.");

        var receipt = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.ReceiptNo == receiptNo, ct)
                      ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        if (receipt.InspectionMode == "Remote")
            throw new BusinessRuleException("sourcing.remote_mode_required", "Phiếu kiểm từ xa dùng API upload ảnh kiểm từ xa.");
        if (receipt.Status != "Inspecting")
            throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");
        await qc.RequireAssignedAsync(me.UserId, QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);

        var now = clock.GetUtcNow();
        var processed = await images.ReadAsync(file, ct);
        await using var stream = new MemoryStream(processed.Bytes, writable: false);
        var stored = await files.SaveAsync(stream, "scale" + processed.Extension, processed.ContentType, $"scale-evidence/{now:yyyy/MM}", ct);

        try
        {
            var created = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var ev = new CrabShare.Api.Infrastructure.Persistence.Entities.Evidence
                {
                    BatchId = receipt.BatchId,
                    SlotId = null,
                    CrabUnitId = null,
                    MediaType = "Photo",
                    Source = "InAppCapture",
                    EvidenceKind = "ScaleTicket",
                    FileUri = stored.Uri,
                    Sha256 = processed.Sha256,
                    PerceptualHash = null,
                    CapturedAt = now,
                    ReceivedAt = now,
                    Latitude = null,
                    Longitude = null,
                    RiskScore = 0m,
                    ReviewStatus = "Accepted",
                    CreatedAt = now,
                };
                db.Evidences.Add(ev);
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("evidence", ev.EvidenceRecordId, "upload_scale_ticket", null,
                    new { receipt.ReceiptNo, ev.Sha256, uploadedBy = me.UserId }, ct);
                return new ScaleEvidenceUploadResponse(ev.EvidenceRecordId, ev.Sha256, ev.CapturedAt ?? now);
            }, ct);
            return created;
        }
        catch
        {
            await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }
}
