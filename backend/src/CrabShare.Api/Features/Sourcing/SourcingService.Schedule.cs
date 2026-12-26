using System.Data;
using System.Security.Cryptography;
using System.Text;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Parties;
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

    private static (string Code, string Text) ResolveRescheduleReason(string? reasonCode, string? freeReason)
    {
        var trimmed = freeReason?.Trim() ?? "";
        return reasonCode switch
        {
            "SupplierRescheduled" => ("SupplierRescheduled", "Vựa đổi giờ"),
            "TransportDelayed" => ("TransportDelayed", "Xe giao trễ"),
            "FarmNotReady" => ("FarmNotReady", "Trại chưa sẵn sàng"),
            "Other" when trimmed.Length >= 3 => ("Other", trimmed),
            "Other" => throw new BusinessRuleException("sourcing.reschedule_reason_required", "Vui lòng nhập lý do đổi lịch (tối thiểu 3 ký tự) khi chọn Khác."),
            null or "" when trimmed.Length >= 3 => ("Other", trimmed),
            _ => throw new BusinessRuleException("sourcing.reschedule_reason_required", "Vui lòng chọn lý do đề nghị đổi lịch."),
        };
    }

    private static void ValidateScheduleWindow(
        Batch batch, ProcurementOrder po, DateOnly date, string slotCode, bool isReplacement, DateTimeOffset now, bool allowStartedNotEnded = false)
    {
        if (!QcScheduleSlots.IsValid(slotCode))
            throw new BusinessRuleException("sourcing.invalid_schedule_slot", "Khung giờ hẹn kiểm đầu vào không hợp lệ.");

        var pastViolation = allowStartedNotEnded
            ? QcScheduleSlots.HasSlotEnded(date, slotCode, now)
            : QcScheduleSlots.HasSlotStarted(date, slotCode, now);
        if (pastViolation)
            throw new BusinessRuleException("sourcing.schedule_in_past",
                allowStartedNotEnded
                    ? "Khung giờ kiểm đã kết thúc; vui lòng chọn khung giờ khác."
                    : "Khung giờ hẹn kiểm đã bắt đầu hoặc đã qua; vui lòng chọn khung giờ sắp tới.");

        if (!isReplacement)
        {
            InitialProcurement.RequireOpen(po, now);
            if (po.InitialDeliveryDueAt is { } initialDue && QcScheduleSlots.ExceedsDeadline(date, slotCode, initialDue))
                throw new BusinessRuleException("sourcing.slot_after_initial_due", "Ca nhận phải kết thúc trong hạn giao lần đầu.");
            if (batch.SupplierPriceValidUntil is { } validUntil && date > validUntil)
                throw new BusinessRuleException("sourcing.schedule_exceeds_price_validity",
                    "Ngày hẹn kiểm vượt quá hạn giữ giá của nhà cung cấp; hãy xác nhận gia hạn báo giá trước.");
            return;
        }

        var effectiveDue = ResolveEffectiveReplacementDueAt(po);
        if (effectiveDue is { } due && QcScheduleSlots.ExceedsDeadline(date, slotCode, due))
        {
            var vnDue = due.ToOffset(VietnamOffset);
            throw new BusinessRuleException("sourcing.replacement_overdue",
                po.ShortageIncidentStatus == "AdminLateApproved"
                    ? $"Khung giờ đã chọn kết thúc sau hạn giao muộn được Admin duyệt ({vnDue:dd/MM/yyyy HH:mm})."
                    : $"Khung giờ giao bù kết thúc sau hạn bù gốc ({vnDue:dd/MM/yyyy HH:mm}); vui lòng chọn khung giờ sớm hơn hoặc chờ Admin xử lý sự cố.");
        }
    }

    private async Task<bool> ExpirePendingRescheduleOnPoAsync(ProcurementOrder po, DateTimeOffset now, CancellationToken ct)
    {
        if (po.PendingScheduleStatus != "PendingQcResponse" || po.PendingScheduleExpiresAt is not { } exp || now < exp)
            return false;

        var pendingAssigns = await db.QcAssignments
            .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                        a.TargetType == "ProcurementOrderReschedule" &&
                        a.TargetId == po.SupplyRecordId &&
                        a.Status == "Assigned")
            .ToListAsync(ct);
        foreach (var a in pendingAssigns)
        {
            a.Status = "Cancelled";
            a.ResponseStatus = "TimedOut";
            a.RespondedAt = now;
            a.CompletedAt = now;
            a.ChangeReason = "Hết hạn xác nhận đề nghị đổi lịch trước giờ hẹn";
        }
        if (pendingAssigns.Count > 0)
            await db.SaveChangesAsync(ct);

        po.PendingScheduleStatus = "Expired";
        po.PendingScheduleQcUserId = null;
        po.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<IReadOnlyList<long>> ReleasePoSchedulesAsync(
        ProcurementOrder po, string terminalStatus, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var releasedQcIds = await qc.ReleasePoAssignmentsAsync(po.SupplyRecordId, reason, ct);
        if (po.PendingScheduleStatus == "PendingQcResponse")
            po.PendingScheduleStatus = "Cancelled";
        po.PendingScheduleQcUserId = null;
        po.ScheduleArrivedAt = null;
        po.ScheduleArrivedBy = null;
        po.ScheduleStatus = terminalStatus;
        po.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return releasedQcIds;
    }

    public async Task<ScheduleSlotsResponse> GetPoScheduleSlotsAsync(string poNo, DateOnly? date, CancellationToken ct)
    {
        var po = await db.ProcurementOrders.AsNoTracking().SingleOrDefaultAsync(p => p.PoNo == poNo, ct)
                 ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == po.BatchId, ct);
        await access.RequireOperatorOrAdminReadAsync(batch, ct);

        var isReplacement = po.ShortageStartedAt != null ||
            await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Completed", ct);
        var maxValidDate = isReplacement ? null : batch.SupplierPriceValidUntil;
        var effectiveDue = isReplacement
            ? (po.ShortageIncidentStatus == "AdminLateApproved" ? po.LateDeliveryDueAt : po.ReplacementDueAt)
            : null;
        var activePoQcId = await db.QcAssignments.AsNoTracking()
            .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                        a.TargetType == "ProcurementOrder" &&
                        a.TargetId == po.SupplyRecordId &&
                        a.Status == "Assigned")
            .Select(a => (long?)a.QcUserId)
            .FirstOrDefaultAsync(ct);

        var today = TodayVn(clock.GetUtcNow());
        var targetDate = date ?? po.ScheduledDate ?? (isReplacement ? today : batch.ExpectedReceiptDate) ?? today;
        var site = await ResolveReceivingSiteAsync(batch, po.ScheduleSiteId, ct);
        var (slots, recommended) = await qc.GetSlotAvailabilityAsync(
            batch.BatchId, targetDate, maxValidDate, effectiveDue ?? (isReplacement ? null : po.InitialDeliveryDueAt), activePoQcId, site?.PartyRecordId, ct);
        return new ScheduleSlotsResponse(targetDate, slots, recommended, effectiveDue, maxValidDate);
    }

    internal sealed record AutoAssignOutcome(
        QcAssignment? Assignment,
        string ScheduleStatus,
        string? WaitingReason,
        string? WaitingDetail,
        DateTimeOffset? ResponseDueAt,
        int AttemptNo,
        int MaxAutoAttempts,
        bool EscalatedToAdmin);

    internal async Task<string> ComputeScheduleRoundKeyAsync(ProcurementOrder po, string purpose, CancellationToken ct)
    {
        if (purpose != "Replacement") return "INIT";
        var completedCount = await db.GoodsReceipts.AsNoTracking()
            .CountAsync(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId), ct);
        return $"REP-{completedCount}";
    }

    private static string ComputeSchedulePayloadHash(DateOnly date, string slotCode, long? siteId)
    {
        var canonical = $"{date:yyyy-MM-dd}|{slotCode.Trim()}|{siteId?.ToString() ?? ""}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private async Task<IReadOnlyList<long>> QueryExcludedQcIdsOnSlotAsync(
        long poId, DateOnly date, string slotCode, string purpose, string roundKey, CancellationToken ct)
    {
        return await db.QcAssignments.AsNoTracking()
            .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                        a.TargetType == "ProcurementOrder" &&
                        a.TargetId == poId &&
                        a.ScheduledDate == date &&
                        a.ScheduledSlotCode == slotCode &&
                        a.SchedulePurpose == purpose &&
                        (a.ScheduleRoundKey ?? (purpose == "Replacement" ? "REP-0" : "INIT")) == roundKey &&
                        (a.ResponseStatus == "Declined" || a.ResponseStatus == "TimedOut"))
            .Select(a => a.QcUserId)
            .Distinct()
            .ToListAsync(ct);
    }

    internal async Task<AutoAssignOutcome> TryAutoAssignPoQcInTxAsync(
        Batch batch,
        ProcurementOrder po,
        DateOnly date,
        string slotCode,
        long? siteId,
        string purpose,
        string roundKey,
        int scheduleVersion,
        string assignmentSource,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var settings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
        if (purpose == "Initial" && po.InitialDeliveryDueAt is { } deadline &&
            (now > deadline || QcScheduleSlots.ExceedsDeadline(date, slotCode, deadline) ||
             po.ProcurementCaseStatus is "Reconciliation" or "ManualReview" or "Closed"))
            return new AutoAssignOutcome(null, "WaitingForQc", "DeliveryDeadline", "Đã hết hạn giao lần đầu.", null,
                0, settings.AutoAssignMaxAttempts, false);
        var siteName = siteId is { } sid
            ? await db.PartySites.AsNoTracking().Where(s => s.PartyRecordId == sid).Select(s => s.Name).SingleOrDefaultAsync(ct)
            : null;

        var endedRows = await db.QcAssignments.AsNoTracking()
            .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                        a.TargetType == "ProcurementOrder" &&
                        a.TargetId == po.SupplyRecordId &&
                        a.ScheduledDate == date &&
                        a.ScheduledSlotCode == slotCode &&
                        a.SchedulePurpose == purpose &&
                        (a.ScheduleRoundKey ?? (purpose == "Replacement" ? "REP-0" : "INIT")) == roundKey &&
                        (a.ResponseStatus == "Declined" || a.ResponseStatus == "TimedOut"))
            .Select(a => new { a.QcUserId, a.AssignmentSource })
            .ToListAsync(ct);

        var excludedIds = endedRows.Select(r => r.QcUserId).Distinct().ToList();
        var usedAutoAttempts = endedRows.Count(r =>
            r.AssignmentSource is null or QcResponsePolicy.SourceAutoSchedule or QcResponsePolicy.SourceAutoReassign);

        async Task<AutoAssignOutcome> EscalateAsync(string reason)
        {
            var alreadySameWaiting = po.ScheduleStatus == "WaitingForQc" && po.ScheduleWaitingReason == reason;
            var detail = QcResponsePolicy.DescribeWaitingReason(reason, siteName);
            po.ScheduleStatus = "WaitingForQc";
            po.ScheduleWaitingReason = reason;
            po.ScheduleWaitingDetail = detail;
            po.ScheduleRoundKey = roundKey;
            if (!alreadySameWaiting)
            {
                await alerts.RaiseAsync(
                    batch.BatchId,
                    AlertType.MilestoneDelay,
                    AlertSeverity.High,
                    $"Đơn mua {po.PoNo} ({siteName ?? batch.BatchCode}, {date:dd/MM/yyyy} · {QcScheduleSlots.Label(slotCode) ?? slotCode}): {detail}",
                    TimeSpan.FromHours(1),
                    ct);
            }
            return new AutoAssignOutcome(
                null, "WaitingForQc", reason, detail, null, usedAutoAttempts, settings.AutoAssignMaxAttempts, !alreadySameWaiting);
        }

        if (usedAutoAttempts >= settings.AutoAssignMaxAttempts)
            return await EscalateAsync(QcResponsePolicy.WaitingReasonMaxAttemptsReached);

        var window = QcResponsePolicy.EvaluateAutoResponseWindow(now, date, slotCode, settings);
        if (!window.CanAutoAssign)
            return await EscalateAsync(window.WaitingReason ?? QcResponsePolicy.WaitingReasonUrgentWindow);

        var onSite = await qc.EligibleForOnSiteIncomingAsync(batch.BatchId, siteId, excludedIds, ct);
        if (onSite.MissingSiteProvince)
            return await EscalateAsync(QcResponsePolicy.WaitingReasonMissingSiteProvince);

        var nextAttemptNo = usedAutoAttempts + 1;
        var (assigned, _) = await qc.AssignScheduledForPoAsync(
            batch.BatchId,
            po.SupplyRecordId,
            date,
            slotCode,
            siteId,
            scheduleVersion,
            purpose,
            excludedIds,
            null,
            window.ResponseDueAt,
            nextAttemptNo,
            roundKey,
            assignmentSource,
            ct);

        if (assigned is null)
            return await EscalateAsync(QcResponsePolicy.WaitingReasonNoEligibleQc);

        po.ScheduleStatus = "PendingQcResponse";
        po.ScheduleWaitingReason = null;
        po.ScheduleWaitingDetail = null;
        po.ScheduleRoundKey = roundKey;

        return new AutoAssignOutcome(
            assigned, "PendingQcResponse", null, null, window.ResponseDueAt, nextAttemptNo, settings.AutoAssignMaxAttempts, false);
    }

    internal async Task<(
        bool Handled,
        long? ReplacementQcUserId,
        string BatchCode,
        string SlotLabel,
        DateOnly Date,
        int ExpectedCount)> HandleTimedOutPoAssignmentInTxAsync(
            ProcurementOrder po,
            Batch batch,
            QcAssignment assignment,
            DateTimeOffset now,
            CancellationToken ct)
    {
        if (assignment.Status != "Assigned" || assignment.ResponseStatus != "Pending" || assignment.ResponseDueAt is not { } due || now < due)
            return (false, null, batch.BatchCode, "", default, 0);

        var isAdminDispatched = assignment.AssignmentSource is QcResponsePolicy.SourceAdminManual or QcResponsePolicy.SourceAdminUrgent;
        assignment.ResponseStatus = "TimedOut";
        assignment.RespondedAt = now;
        assignment.CompletedAt = now;
        assignment.Status = isAdminDispatched ? "Cancelled" : "Reassigned";
        assignment.ChangeReason = "Quá hạn phản hồi lịch kiểm";
        await db.SaveChangesAsync(ct);

        var sDate = assignment.ScheduledDate ?? po.ScheduledDate ?? TodayVn(now);
        var sSlot = assignment.ScheduledSlotCode ?? po.ScheduledSlotCode ?? QcScheduleSlots.DefaultSlotCode;
        var slotLabel = QcScheduleSlots.Label(sSlot) ?? sSlot;
        var purpose = assignment.SchedulePurpose ?? po.SchedulePurpose ?? "Initial";
        var roundKey = assignment.ScheduleRoundKey ?? await ComputeScheduleRoundKeyAsync(po, purpose, ct);
        var siteId = assignment.ScheduleSiteId ?? po.ScheduleSiteId;

        var acceptedCompleted = await db.GoodsReceipts.AsNoTracking()
            .Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
            .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
        var expectedCount = Math.Max(0, po.Quantity - acceptedCompleted);

        var nextVer = po.ScheduleVersion + 1;

        if (isAdminDispatched)
        {
            var reason = po.ScheduleWaitingReason ?? QcResponsePolicy.WaitingReasonUrgentWindow;
            var detail = "QC được Admin bố trí khẩn đã quá hạn phản hồi; Admin vui lòng bố trí lại QC khác.";
            po.ScheduleVersion = nextVer;
            po.ScheduleStatus = "WaitingForQc";
            po.ScheduleWaitingReason = reason;
            po.ScheduleWaitingDetail = detail;
            po.ScheduleRoundKey = roundKey;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await alerts.RaiseAsync(
                batch.BatchId,
                AlertType.MilestoneDelay,
                AlertSeverity.High,
                $"Phân công khẩn đơn {po.PoNo} ({sDate:dd/MM/yyyy} · {slotLabel}) đã quá hạn xác nhận; Admin vui lòng bố trí lại QC khác.",
                TimeSpan.FromHours(1),
                ct);
            await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "timeout_admin_schedule", null,
                new
                {
                    po.PoNo,
                    roundKey,
                    sDate,
                    sSlot,
                    expiredQcUserId = assignment.QcUserId,
                    assignment.AssignmentSource,
                    assignment.ResponseDueAt,
                    timedOutAt = now,
                    nextVer,
                }, now, ct);

            return (true, null, batch.BatchCode, slotLabel, sDate, expectedCount);
        }

        var outcome = await TryAutoAssignPoQcInTxAsync(
            batch, po, sDate, sSlot, siteId, purpose, roundKey, nextVer, QcResponsePolicy.SourceAutoReassign, now, ct);

        if (outcome.Assignment is null)
            assignment.Status = "Cancelled";

        po.ScheduleVersion = nextVer;
        po.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "timeout_schedule", null,
            new
            {
                po.PoNo,
                roundKey,
                sDate,
                sSlot,
                expiredQcUserId = assignment.QcUserId,
                previousAttempt = assignment.AttemptNo,
                replacementQcUserId = outcome.Assignment?.QcUserId,
                nextAttempt = outcome.AttemptNo,
                outcome.ScheduleStatus,
                outcome.WaitingReason,
                assignment.ResponseDueAt,
                timedOutAt = now,
                nextVer,
            }, now, ct);

        return (true, outcome.Assignment?.QcUserId, batch.BatchCode, slotLabel, sDate, expectedCount);
    }

    public Task<ProcurementOrderResponse> SchedulePoAsync(string poNo, ScheduleProcurementOrderRequest req, CancellationToken ct)
        => SchedulePoAsync(poNo, req, null, ct);

    public async Task<ProcurementOrderResponse> SchedulePoAsync(
        string poNo, ScheduleProcurementOrderRequest req, string? headerIdempotencyKey, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!QcScheduleSlots.IsValid(req.ScheduledSlotCode))
            throw new BusinessRuleException("sourcing.invalid_schedule_slot", "Khung giờ hẹn kiểm đầu vào không hợp lệ.");
        if (req.ExpectedScheduleVersion is null)
            throw new BusinessRuleException("sourcing.schedule_version_required", "Vui lòng gửi kèm phiên bản lịch hẹn hiện tại.");

        var idemKey = !string.IsNullOrWhiteSpace(headerIdempotencyKey)
            ? headerIdempotencyKey.Trim()
            : (string.IsNullOrWhiteSpace(req.IdempotencyKey) ? null : req.IdempotencyKey.Trim());
        if (idemKey is { Length: > 80 })
            throw new BusinessRuleException("sourcing.invalid_idempotency_key", "Khóa chống gửi lặp tối đa 80 ký tự.");

        (long QcUserId, string BatchCode, string Title, string SlotLabel, DateOnly Date, int ExpectedCount)? mailInfo = null;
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

            var now = clock.GetUtcNow();
            var todayVn = TodayVn(now);
            await ExpirePendingRescheduleOnPoAsync(po, now, ct);

            var payloadHash = ComputeSchedulePayloadHash(req.ScheduledDate, req.ScheduledSlotCode, req.SiteId);
            if (!string.IsNullOrEmpty(idemKey) &&
                (string.Equals(po.ScheduleIdempotencyKey, idemKey, StringComparison.Ordinal) ||
                 string.Equals(po.PendingScheduleIdempotencyKey, idemKey, StringComparison.Ordinal)))
            {
                if (string.Equals(po.ScheduleIdempotencyKey, idemKey, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(po.ScheduleIdempotencyPayloadHash)
                    && !string.Equals(po.ScheduleIdempotencyPayloadHash, payloadHash, StringComparison.Ordinal))
                {
                    throw new ConflictException("sourcing.idempotency_payload_mismatch",
                        "Khoá chống gửi lặp đã được dùng với lịch giao khác; vui lòng tải lại trang.");
                }
                return;
            }

            if (req.ExpectedScheduleVersion.Value != po.ScheduleVersion)
                throw new ConflictException("sourcing.schedule_version_conflict", "Lịch hẹn đã thay đổi; vui lòng tải lại trước khi cập nhật.");

            var isFirstScheduleConfirmation = po.Status == "AwaitingSchedule";
            var recoveredFromExpiredDelivery = false;
            var delayReason = req.DelayReason?.Trim();
            DateOnly? recoveredPrevExpectedDate = null;
            if (isFirstScheduleConfirmation)
            {
                InitialProcurement.RequireOpen(po, now);
                if (po.ScheduleConfirmedAt is null && po.ScheduleDueAt < now && string.IsNullOrWhiteSpace(delayReason))
                {
                    if (po.SupplierChangedAt != null)
                        delayReason = "Đặt lại lịch sau khi Admin phê duyệt thay nhà cung cấp.";
                    else
                        throw new BusinessRuleException("sourcing.delay_reason_required", "Vui lòng giải thích lý do chọn lịch muộn.");
                }
                if (batch.Status != "Sourcing")
                    throw new BusinessRuleException("sourcing.batch_not_open", "Chỉ xác nhận lịch giao cua khi Lô đang ở giai đoạn Đang mua nguồn.");
                if (batch.FundedQuantity is not > 0)
                    throw new BusinessRuleException("sourcing.funded_quantity_missing", "Lô chưa chốt số con được cấp vốn.");
                if (batch.SupplierPartyId is not { } supId ||
                    !await db.Parties.AnyAsync(p => p.PartyId == supId && p.VerificationStatus == "Verified", ct) ||
                    !await parties.HasActiveRoleAsync(supId, PartnerRoleTypes.Supplier, ct))
                    throw new BusinessRuleException("sourcing.supplier_invalid",
                        "Nhà cung cấp đã bị khoá hoặc chưa được xác minh (BR-016); hãy liên hệ Admin xử lý.");
                if (batch.SupplierAgreementStatus == "ReconfirmationRequired" || batch.SupplierAgreementStatus != "Verified")
                    throw new BusinessRuleException("sourcing.supplier_terms_reconfirmation_required",
                        "Điều khoản báo giá cần được gia hạn và Admin kiểm tra hiệu lực trước khi xác nhận lịch giao.");
                if (batch.SupplierPriceValidUntil is { } vu && (vu < todayVn || req.ScheduledDate > vu))
                    throw new BusinessRuleException("sourcing.supplier_price_validity_expired",
                        "Báo giá của nhà cung cấp đã hết hiệu lực trước ngày giao đã chọn; hãy gia hạn báo giá hoặc nhờ Admin dời ngày giao.");

                var expDelivery = batch.ExpectedReceiptDate;
                if (expDelivery is null)
                    throw new BusinessRuleException("sourcing.expected_delivery_expired",
                        "Lô chưa chốt ngày giao dự kiến; hãy liên hệ Admin xử lý.");
                if (expDelivery < todayVn)
                {
                    if (req.ScheduledDate < todayVn)
                        throw new BusinessRuleException("sourcing.expected_delivery_expired",
                            "Ngày hẹn mới phải từ hôm nay trở đi và còn hiệu lực báo giá.");
                    if (string.IsNullOrWhiteSpace(delayReason) || delayReason.Length < 3)
                        throw new BusinessRuleException("sourcing.delay_reason_required",
                            "Ngày giao dự kiến đã qua; vui lòng nhập lý do giao trễ tối thiểu 3 ký tự hoặc liên hệ Admin dời lịch.");
                    var hasPreorderConflict = await db.SalesOrders.AsNoTracking()
                        .AnyAsync(o => o.BatchId == batch.BatchId
                            && (o.OrderType == "PreOrder" || o.OrderType == "Offtake")
                            && o.Status != "Cancelled"
                            && o.Status != "Returned", ct);
                    if (hasPreorderConflict)
                        throw new BusinessRuleException("sourcing.preorder_deadline_conflict",
                            "Lô đã phát sinh đơn đặt trước nên không thể tự dời ngày giao quá hạn; vui lòng liên hệ Admin xử lý.");
                    recoveredFromExpiredDelivery = true;
                    recoveredPrevExpectedDate = expDelivery.Value;
                }
            }

            var hasOpen = await db.GoodsReceipts.AnyAsync(r =>
                r.BatchId == batch.BatchId &&
                (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
            if (hasOpen)
                throw new BusinessRuleException("sourcing.open_receipt_exists", "Đang có phiếu nhận hàng chưa hoàn tất; không thể đổi lịch lúc này.");

            if (req.SiteId is { } requestedSiteId && po.ScheduleSiteId is { } currentSiteId && requestedSiteId != currentSiteId)
                throw new BusinessRuleException("sourcing.schedule_site_immutable", "Không thể thay đổi địa điểm nhận cua qua chức năng đổi lịch.");

            var acceptedCompleted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
            var isReplacement = po.ShortageStartedAt != null ||
                await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Completed", ct);
            var purpose = isReplacement ? "Replacement" : "Initial";
            var samePurposeSchedule = string.Equals(po.SchedulePurpose ?? "Initial", purpose, StringComparison.Ordinal);

            // Bấm lưu đúng lịch đang có của cùng lượt giao -> giữ nguyên hoàn toàn phiên bản, trạng thái & QC.
            if (samePurposeSchedule
                && po.ScheduledDate == req.ScheduledDate
                && po.ScheduledSlotCode == req.ScheduledSlotCode
                && po.ScheduleStatus is "Confirmed" or "PendingQcResponse")
            {
                return;
            }

            ValidateScheduleWindow(batch, po, req.ScheduledDate, req.ScheduledSlotCode, isReplacement, now);
            var site = await ResolveReceivingSiteAsync(batch, req.SiteId ?? po.ScheduleSiteId, ct);
            var expectedCount = Math.Max(0, po.Quantity - acceptedCompleted);

            if (samePurposeSchedule && po.ScheduleStatus == "IncidentReported")
                throw new BusinessRuleException("sourcing.schedule_incident_pending_admin",
                    "Đơn mua đang ở trạng thái báo sự cố lịch kiểm; vui lòng chờ Admin xử lý hoặc bố trí QC.");

            // Trường hợp 1: Lịch hiện tại đã Confirmed -> tạo đề nghị đổi lịch (giữ nguyên lịch cũ đến khi QC mới/cũ nhận).
            if (samePurposeSchedule && po.ScheduleStatus == "Confirmed")
            {
                if (po.ScheduleArrivedAt is not null)
                    throw new BusinessRuleException("sourcing.qc_already_arrived",
                        "QC đã xác nhận có mặt tại trại; không thể tự đề nghị đổi lịch.");
                if (po.ScheduledDate is not { } oldDate || string.IsNullOrWhiteSpace(po.ScheduledSlotCode)
                    || QcScheduleSlots.StartTimeVn(oldDate, po.ScheduledSlotCode) is not { } oldStart
                    || QcScheduleSlots.StartTimeVn(req.ScheduledDate, req.ScheduledSlotCode) is not { } newStart)
                    throw new BusinessRuleException("sourcing.invalid_schedule_slot", "Không xác định được khung giờ hẹn kiểm.");
                if (now >= oldStart)
                    throw new BusinessRuleException("sourcing.schedule_already_started",
                        "Ca kiểm hiện tại đang diễn ra hoặc đã qua; nếu không thể giao hàng vui lòng dùng Báo sự cố.");
                if (oldStart - now < TimeSpan.FromHours(2) || newStart - now < TimeSpan.FromHours(2))
                    throw new BusinessRuleException("sourcing.schedule_lead_time_required",
                        "Cần đề nghị đổi lịch trước tối thiểu 2 giờ so với cả lịch cũ và lịch mới; trường hợp gấp vui lòng dùng Báo sự cố.");
                if (po.OperatorRescheduleCount >= 1)
                    throw new BusinessRuleException("sourcing.schedule_reschedule_limit_reached",
                        "Mỗi lượt giao chỉ được tự đề nghị đổi lịch tối đa 1 lần sau khi QC đã xác nhận; vui lòng dùng Báo sự cố.");
                if (po.PendingScheduleStatus == "PendingQcResponse" || await db.QcAssignments.AnyAsync(a =>
                        a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                        a.TargetType == "ProcurementOrderReschedule" &&
                        a.TargetId == po.SupplyRecordId &&
                        a.Status == "Assigned", ct))
                    throw new ConflictException("sourcing.reschedule_already_pending",
                        "Đơn mua đang có một đề nghị đổi lịch chờ QC xác nhận; hãy chờ phản hồi hoặc huỷ đề nghị trước.");

                var (reasonCode, reasonText) = ResolveRescheduleReason(req.ReasonCode, req.Reason);
                var currentPoAssign = await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(a =>
                    a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                    a.TargetType == "ProcurementOrder" &&
                    a.TargetId == po.SupplyRecordId &&
                    a.Status == "Assigned", ct);
                var proposalRoundKey = await ComputeScheduleRoundKeyAsync(po, purpose, ct);
                var declinedOnNewSlot = await db.QcAssignments.AsNoTracking()
                    .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                                (a.TargetType == "ProcurementOrder" || a.TargetType == "ProcurementOrderReschedule") &&
                                a.TargetId == po.SupplyRecordId &&
                                a.ScheduledDate == req.ScheduledDate &&
                                a.ScheduledSlotCode == req.ScheduledSlotCode &&
                                a.SchedulePurpose == purpose &&
                                (a.ScheduleRoundKey ?? (purpose == "Replacement" ? "REP-0" : "INIT")) == proposalRoundKey &&
                                (a.ResponseStatus == "Declined" || a.ResponseStatus == "TimedOut"))
                    .Select(a => a.QcUserId)
                    .Distinct()
                    .ToListAsync(ct);

                var proposal = await qc.AssignRescheduleProposalAsync(
                    batch.BatchId, po.SupplyRecordId, req.ScheduledDate, req.ScheduledSlotCode,
                    site?.PartyRecordId, po.ScheduleVersion, purpose, declinedOnNewSlot, currentPoAssign?.QcUserId, ct, proposalRoundKey);
                if (proposal is null)
                    throw new BusinessRuleException("sourcing.qc_slot_unavailable",
                        "Khung giờ đề nghị hiện đã hết QC trống lịch; lịch đã chốt cũ vẫn được giữ nguyên.");

                po.PendingScheduleDate = req.ScheduledDate;
                po.PendingScheduleSlotCode = req.ScheduledSlotCode;
                po.PendingScheduleSiteId = site?.PartyRecordId;
                po.PendingScheduleQcUserId = proposal.QcUserId;
                po.PendingScheduleReasonCode = reasonCode;
                po.PendingScheduleReason = reasonText;
                po.PendingScheduleRequestedAt = now;
                po.PendingScheduleExpiresAt = oldStart < newStart ? oldStart : newStart;
                po.PendingScheduleStatus = "PendingQcResponse";
                po.PendingScheduleIdempotencyKey = idemKey;
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);

                mailInfo = (
                    proposal.QcUserId,
                    batch.BatchCode,
                    $"Đề nghị đổi lịch kiểm {po.PoNo}",
                    QcScheduleSlots.Label(req.ScheduledSlotCode) ?? req.ScheduledSlotCode,
                    req.ScheduledDate,
                    expectedCount);
                await audit.WriteAsync("procurement_order", po.SupplyRecordId, "propose_reschedule_qc", null,
                    new { po.PoNo, po.ScheduleVersion, req.ScheduledDate, req.ScheduledSlotCode, reasonCode, reasonText, proposalQcUserId = proposal.QcUserId, expiresAt = po.PendingScheduleExpiresAt }, ct);
                return;
            }

            // Trường hợp 2: Chưa chốt QC (AwaitingSchedule / PendingQcResponse / WaitingForQc) hoặc mở lịch cho lượt giao bù lần đầu.
            var roundKey = await ComputeScheduleRoundKeyAsync(po, purpose, ct);
            var excludedForSlot = await QueryExcludedQcIdsOnSlotAsync(
                po.SupplyRecordId, req.ScheduledDate, req.ScheduledSlotCode, purpose, roundKey, ct);

            var eligibleForNew = await qc.EligibleForSlotAsync(
                batch.BatchId, req.ScheduledDate, req.ScheduledSlotCode, excludedForSlot, site?.PartyRecordId, ct);
            if (samePurposeSchedule && po.ScheduleStatus == "PendingQcResponse" && eligibleForNew.Count == 0)
            {
                throw new BusinessRuleException("sourcing.qc_slot_unavailable",
                    "Khung giờ mới hiện đã hết QC trống lịch hoặc không thuộc địa bàn phù hợp; lịch chờ xác nhận hiện tại vẫn được giữ nguyên.");
            }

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

            var nextVer = po.ScheduleVersion + 1;
            po.ScheduledDate = req.ScheduledDate;
            po.ScheduledSlotCode = req.ScheduledSlotCode;
            po.ScheduleSiteId = site?.PartyRecordId;
            po.ScheduleVersion = nextVer;
            po.SchedulePurpose = purpose;
            po.ScheduleIncidentNote = null;
            po.ScheduleIncidentAt = null;
            po.ScheduleIncidentEvidenceId = null;
            po.ScheduleIdempotencyKey = idemKey;
            po.ScheduleIdempotencyPayloadHash = payloadHash;
            po.ScheduleArrivedAt = null;
            po.ScheduleArrivedBy = null;
            if (po.ProcurementCaseStatus is "SchedulingOverdue" or "MissedDelivery" or "ScheduleAssistance")
            {
                po.ProcurementCaseStatus = null;
                po.ProcurementCaseAt = null;
                po.CaseVersion++;
            }
            if (isFirstScheduleConfirmation)
            {
                po.Status = "Ordered";
                po.ScheduleConfirmedBy = me.UserId;
                po.ScheduleConfirmedAt ??= now;
                if (recoveredFromExpiredDelivery)
                {
                    po.OriginalExpectedDeliveryDate ??= recoveredPrevExpectedDate;
                    po.ExpectedDeliveryDate = req.ScheduledDate;
                    batch.ExpectedReceiptDate = req.ScheduledDate;
                    batch.ExpectedHarvestDate = req.ScheduledDate.AddDays(batch.CycleDays);
                    batch.UpdatedAt = now;
                }
            }
            if (!samePurposeSchedule)
            {
                po.PendingScheduleDate = null;
                po.PendingScheduleSlotCode = null;
                po.PendingScheduleSiteId = null;
                po.PendingScheduleQcUserId = null;
                po.PendingScheduleReasonCode = null;
                po.PendingScheduleReason = null;
                po.PendingScheduleRequestedAt = null;
                po.PendingScheduleExpiresAt = null;
                po.PendingScheduleStatus = null;
                po.PendingScheduleIdempotencyKey = null;
            }

            var outcome = await TryAutoAssignPoQcInTxAsync(
                batch, po, req.ScheduledDate, req.ScheduledSlotCode, site?.PartyRecordId,
                purpose, roundKey, nextVer, QcResponsePolicy.SourceAutoSchedule, now, ct);

            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            if (outcome.Assignment is { } assignedQc)
            {
                mailInfo = (
                    assignedQc.QcUserId,
                    batch.BatchCode,
                    purpose == "Replacement" ? $"Lịch kiểm giao bù {po.PoNo}" : $"Lịch kiểm đầu vào {po.PoNo}",
                    QcScheduleSlots.Label(req.ScheduledSlotCode) ?? req.ScheduledSlotCode,
                    req.ScheduledDate,
                    expectedCount);
            }

            await audit.WriteAsync("procurement_order", po.SupplyRecordId, isFirstScheduleConfirmation ? "confirm_schedule_v2" : "schedule_qc", null,
                new
                {
                    po.PoNo,
                    nextVer,
                    req.ScheduledDate,
                    req.ScheduledSlotCode,
                    purpose,
                    roundKey,
                    po.Status,
                    po.ScheduleStatus,
                    po.ScheduleWaitingReason,
                    qcUserId = outcome.Assignment?.QcUserId,
                    attemptNo = outcome.AttemptNo,
                    responseDueAt = outcome.ResponseDueAt,
                    reason = req.Reason?.Trim(),
                    delayReason,
                    recoveredFromExpiredDelivery,
                    recoveredPrevExpectedDate,
                }, now, ct);
        }, ct, IsolationLevel.Serializable);

        if (mailInfo is { } m && emailNotifier is not null)
        {
            await emailNotifier.NotifyQcAssignedAsync(m.QcUserId, QcAssignmentKinds.IncomingInspection, m.BatchCode,
                m.Title, $"Ngày {m.Date:dd/MM/yyyy} · {m.SlotLabel} · Dự kiến {m.ExpectedCount:N0} con", ct);
        }

        return await OrderAsync(poNo, ct);
    }

    public async Task<ProcurementOrderResponse> AdminRescheduleInitialDeliveryAsync(
        string poNo, AdminRescheduleInitialDeliveryRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("common.admin_required", "Chỉ Quản trị viên mới được đặt lại ngày giao đầu tiên.");

        (long QcUserId, string BatchCode, string Title, string SlotLabel, DateOnly Date, int ExpectedCount)? mailInfo = null;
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
            if (!batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.v2_only", "Chỉ áp dụng cho Lô hợp tác V2.");
            if (po.Status != "AwaitingSchedule" || batch.Status != "Sourcing")
                throw new BusinessRuleException("sourcing.po_not_awaiting_schedule", "Chỉ đặt lại ngày giao đầu tiên khi đơn vẫn đang chờ đặt lịch và Lô đang mua nguồn.");
            if (po.ShortageIncidentStatus == "InfeasibleEscalated")
                throw new BusinessRuleException("sourcing.po_infeasible_escalated", "Đơn mua đã chuyển luồng sự cố không khả thi.");

            var now = clock.GetUtcNow();
            var todayVn = TodayVn(now);
            InitialProcurement.RequireOpen(po, now);
            if (po.InitialDeliveryDueAt is { } limit && req.NewExpectedDeliveryDate > TodayVn(limit))
                throw new BusinessRuleException("sourcing.slot_after_initial_due", "Ngày giao vượt hạn lần đầu.");
            if (req.NewExpectedDeliveryDate < todayVn)
                throw new BusinessRuleException("sourcing.expected_delivery_expired", "Ngày giao mới phải từ hôm nay trở đi.");
            if (batch.SupplierPriceValidUntil is { } vu && (vu < todayVn || req.NewExpectedDeliveryDate > vu))
                throw new BusinessRuleException("sourcing.supplier_price_validity_expired", "Ngày giao mới vượt quá hạn giữ giá của nhà cung cấp.");

            var prevExpectedDate = po.ExpectedDeliveryDate ?? batch.ExpectedReceiptDate;
            po.OriginalExpectedDeliveryDate ??= prevExpectedDate;
            po.ExpectedDeliveryDate = req.NewExpectedDeliveryDate;
            batch.ExpectedReceiptDate = req.NewExpectedDeliveryDate;
            batch.ExpectedHarvestDate = req.NewExpectedDeliveryDate.AddDays(batch.CycleDays);
            batch.UpdatedAt = now;

            if (!string.IsNullOrWhiteSpace(req.ScheduledSlotCode))
            {
                var slotCode = req.ScheduledSlotCode.Trim();
                ValidateScheduleWindow(batch, po, req.NewExpectedDeliveryDate, slotCode, isReplacement: false, now);
                var site = await ResolveReceivingSiteAsync(batch, po.ScheduleSiteId, ct);
                var roundKey = await ComputeScheduleRoundKeyAsync(po, "Initial", ct);
                var nextVer = po.ScheduleVersion + 1;
                po.Status = "Ordered";
                po.ScheduledDate = req.NewExpectedDeliveryDate;
                po.ScheduledSlotCode = slotCode;
                po.ScheduleSiteId = site?.PartyRecordId;
                po.ScheduleVersion = nextVer;
                po.SchedulePurpose = "Initial";
                po.ScheduleConfirmedBy = me.UserId;
                po.ScheduleConfirmedAt ??= now;

                var outcome = await TryAutoAssignPoQcInTxAsync(
                    batch, po, req.NewExpectedDeliveryDate, slotCode, site?.PartyRecordId,
                    "Initial", roundKey, nextVer, QcResponsePolicy.SourceAutoSchedule, now, ct);
                if (outcome.Assignment is { } assignedQc)
                {
                    mailInfo = (
                        assignedQc.QcUserId,
                        batch.BatchCode,
                        $"Lịch kiểm đầu vào {po.PoNo}",
                        QcScheduleSlots.Label(slotCode) ?? slotCode,
                        req.NewExpectedDeliveryDate,
                        po.Quantity);
                }
            }

            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "admin_resched_initial_deliv",
                new { expectedDeliveryDate = prevExpectedDate },
                new { req.NewExpectedDeliveryDate, req.ScheduledSlotCode, reason = req.Reason.Trim(), po.OriginalExpectedDeliveryDate, po.Status }, now, ct);
        }, ct, IsolationLevel.Serializable);

        if (mailInfo is { } m && emailNotifier is not null)
        {
            await emailNotifier.NotifyQcAssignedAsync(m.QcUserId, QcAssignmentKinds.IncomingInspection, m.BatchCode,
                m.Title, $"Ngày {m.Date:dd/MM/yyyy} · {m.SlotLabel} · Dự kiến {m.ExpectedCount:N0} con", ct);
        }

        return await OrderAsync(poNo, ct);
    }

    public async Task<ProcurementOrderResponse> RetryAssignPoQcAsync(string poNo, CancellationToken ct)
    {
        (long QcUserId, string BatchCode, string SlotLabel, DateOnly Date, int ExpectedCount, string Purpose)? mailInfo = null;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (!batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.v2_only", "Chỉ áp dụng cho đơn mua nguồn V2.");
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
            if (po.Status == "AwaitingSchedule")
                throw new BusinessRuleException("sourcing.po_awaiting_schedule", "Đơn mua nguồn đang chờ trại xác nhận lịch giao.");
            if (po.ScheduleStatus != "WaitingForQc")
                throw new BusinessRuleException("sourcing.not_waiting_for_qc", "Đơn mua hiện không ở trạng thái chờ phân công QC.");
            if (po.ScheduledDate is not { } sDate || string.IsNullOrWhiteSpace(po.ScheduledSlotCode))
                throw new BusinessRuleException("sourcing.invalid_schedule_slot", "Đơn mua chưa có khung giờ hẹn để thử phân công lại.");

            var now = clock.GetUtcNow();
            var isReplacement = (po.SchedulePurpose ?? (po.ShortageStartedAt != null ? "Replacement" : "Initial")) == "Replacement";
            ValidateScheduleWindow(batch, po, sDate, po.ScheduledSlotCode, isReplacement, now);

            var acceptedCompleted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
            var purpose = isReplacement ? "Replacement" : "Initial";
            var roundKey = await ComputeScheduleRoundKeyAsync(po, purpose, ct);
            var settings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);

            var endedAutoCount = await db.QcAssignments.AsNoTracking()
                .CountAsync(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                                 a.TargetType == "ProcurementOrder" &&
                                 a.TargetId == po.SupplyRecordId &&
                                 a.ScheduledDate == sDate &&
                                 a.ScheduledSlotCode == po.ScheduledSlotCode &&
                                 a.SchedulePurpose == purpose &&
                                 (a.ScheduleRoundKey ?? (purpose == "Replacement" ? "REP-0" : "INIT")) == roundKey &&
                                 (a.ResponseStatus == "Declined" || a.ResponseStatus == "TimedOut") &&
                                 (a.AssignmentSource == null || a.AssignmentSource == QcResponsePolicy.SourceAutoSchedule || a.AssignmentSource == QcResponsePolicy.SourceAutoReassign), ct);
            if (endedAutoCount >= settings.AutoAssignMaxAttempts)
                throw new BusinessRuleException("sourcing.qc_retry_limit_reached",
                    "Khung giờ này đã dùng hết 3 lượt phân công QC tự động; vui lòng chọn khung giờ khác hoặc chờ Admin bố trí QC.");

            var windowEval = QcResponsePolicy.EvaluateAutoResponseWindow(now, sDate, po.ScheduledSlotCode, settings);
            if (!windowEval.CanAutoAssign)
                throw new BusinessRuleException("sourcing.qc_retry_requires_admin",
                    QcResponsePolicy.DescribeWaitingReason(windowEval.WaitingReason) ?? "Khung giờ cận hẹn hoặc không đủ thời gian phản hồi; Admin đang bố trí QC.");

            var nextVer = po.ScheduleVersion + 1;
            var outcome = await TryAutoAssignPoQcInTxAsync(
                batch, po, sDate, po.ScheduledSlotCode, po.ScheduleSiteId,
                purpose, roundKey, nextVer, QcResponsePolicy.SourceAutoReassign, now, ct);

            if (outcome.Assignment is { } assigned)
            {
                po.ScheduleVersion = nextVer;
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                mailInfo = (
                    assigned.QcUserId,
                    batch.BatchCode,
                    QcScheduleSlots.Label(po.ScheduledSlotCode) ?? po.ScheduledSlotCode,
                    sDate,
                    Math.Max(0, po.Quantity - acceptedCompleted),
                    purpose);
                await audit.WriteAsync("procurement_order", po.SupplyRecordId, "retry_assign_po_qc", null,
                    new { po.PoNo, roundKey, nextVer, sDate, po.ScheduledSlotCode, qcUserId = assigned.QcUserId, outcome.AttemptNo, outcome.ResponseDueAt }, now, ct);
            }
            else
            {
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }
        }, ct, IsolationLevel.Serializable);

        if (mailInfo is { } m && emailNotifier is not null)
        {
            var title = m.Purpose == "Replacement" ? $"Lịch kiểm giao bù {poNo}" : $"Lịch kiểm đầu vào {poNo}";
            await emailNotifier.NotifyQcAssignedAsync(m.QcUserId, QcAssignmentKinds.IncomingInspection, m.BatchCode,
                title, $"Ngày {m.Date:dd/MM/yyyy} · {m.SlotLabel} · Dự kiến {m.ExpectedCount:N0} con", ct);
        }

        return await OrderAsync(poNo, ct);
    }

    public async Task<ProcurementOrderResponse> CancelPendingRescheduleAsync(string poNo, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == po.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);

            if (po.PendingScheduleStatus != "PendingQcResponse")
                throw new BusinessRuleException("sourcing.no_pending_reschedule", "Không có đề nghị đổi lịch nào đang chờ xác nhận.");

            var now = clock.GetUtcNow();
            var pendingAssigns = await db.QcAssignments
                .Where(a => a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                            a.TargetType == "ProcurementOrderReschedule" &&
                            a.TargetId == po.SupplyRecordId &&
                            a.Status == "Assigned")
                .ToListAsync(ct);
            foreach (var a in pendingAssigns)
            {
                a.Status = "Cancelled";
                a.CompletedAt = now;
                a.ChangeReason = "Trại huỷ đề nghị đổi lịch";
            }

            po.PendingScheduleDate = null;
            po.PendingScheduleSlotCode = null;
            po.PendingScheduleSiteId = null;
            po.PendingScheduleQcUserId = null;
            po.PendingScheduleExpiresAt = null;
            po.PendingScheduleStatus = "Cancelled";
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "cancel_pending_reschedule", null,
                new { po.PoNo, po.ScheduleVersion }, ct);
        }, ct, IsolationLevel.Serializable);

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
            if (po.Status == "AwaitingSchedule")
                throw new BusinessRuleException("sourcing.po_awaiting_schedule", "Đơn mua nguồn đang chờ trại xác nhận lịch giao.");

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
            if (po.Status == "AwaitingSchedule")
                throw new BusinessRuleException("sourcing.po_awaiting_schedule", "Đơn mua nguồn đang chờ trại xác nhận lịch giao.");

            var hasOpen = await db.GoodsReceipts.AnyAsync(r =>
                r.BatchId == batch.BatchId &&
                (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
            if (hasOpen)
                throw new BusinessRuleException("sourcing.open_receipt_exists", "Đơn mua đang có phiếu nhận mở; hãy phân công lại trực tiếp trên phiếu nhận.");

            var now = clock.GetUtcNow();
            await ExpirePendingRescheduleOnPoAsync(po, now, ct);

            var acceptedCompleted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
            var purpose = po.SchedulePurpose ?? (po.ShortageStartedAt != null ||
                await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Completed", ct)
                ? "Replacement" : "Initial");
            var isReplacement = purpose == "Replacement";

            var targetDate = req.ScheduledDate ?? po.ScheduledDate ?? batch.ExpectedReceiptDate ?? TodayVn(now);
            var targetSlot = !string.IsNullOrWhiteSpace(req.ScheduledSlotCode)
                ? req.ScheduledSlotCode.Trim()
                : (po.ScheduledSlotCode ?? QcScheduleSlots.DefaultSlotCode);
            var keepingOngoingSlot = req.ScheduledDate is null && req.ScheduledSlotCode is null && po.ScheduleStatus == "IncidentReported";
            ValidateScheduleWindow(batch, po, targetDate, targetSlot, isReplacement, now, allowStartedNotEnded: keepingOngoingSlot);

            var activeReschedules = await db.QcAssignments.Where(a =>
                a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                a.TargetType == "ProcurementOrderReschedule" &&
                a.TargetId == po.SupplyRecordId &&
                a.Status == "Assigned").ToListAsync(ct);
            foreach (var r in activeReschedules)
            {
                r.Status = "Cancelled";
                r.CompletedAt = now;
                r.ChangeReason = "Admin đã bố trí lại QC trên lịch đơn mua";
            }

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
            }
            if (activeReschedules.Count > 0 || current is not null)
                await db.SaveChangesAsync(ct);

            var roundKey = await ComputeScheduleRoundKeyAsync(po, purpose, ct);
            var declinedOrTimedOut = await QueryExcludedQcIdsOnSlotAsync(po.SupplyRecordId, targetDate, targetSlot, purpose, roundKey, ct);
            foreach (var id in declinedOrTimedOut) exclude.Add(id);

            var slaSettings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
            var site = await ResolveReceivingSiteAsync(batch, po.ScheduleSiteId, ct);
            var nextVer = po.ScheduleVersion + 1;
            var autoEval = QcResponsePolicy.EvaluateAutoResponseWindow(now, targetDate, targetSlot, slaSettings);
            var adminSource = (po.ScheduleWaitingReason == QcResponsePolicy.WaitingReasonMaxAttemptsReached || autoEval.CanAutoAssign)
                ? QcResponsePolicy.SourceAdminManual
                : QcResponsePolicy.SourceAdminUrgent;
            var adminDueAt = QcResponsePolicy.ComputeAdminUrgentDueAt(now, targetDate, targetSlot, slaSettings.AdminUrgentMinutes);

            var (assigned, _) = await qc.AssignScheduledForPoAsync(
                batch.BatchId, po.SupplyRecordId, targetDate, targetSlot,
                site?.PartyRecordId, nextVer, purpose, exclude, null,
                adminDueAt, null, roundKey, adminSource, ct);
            if (assigned is null)
                throw new BusinessRuleException("qc.no_replacement",
                    slaSettings.RegionFilterEnabled
                        ? "Không còn Nhân viên kiểm phẩm nào phù hợp địa bàn và trống lịch cho khung giờ này (BR-017)."
                        : "Không còn Nhân viên kiểm phẩm nào khác trống lịch và không xung đột cho khung giờ này (BR-017).");

            po.ScheduledDate = targetDate;
            po.ScheduledSlotCode = targetSlot;
            po.ScheduleSiteId = site?.PartyRecordId;
            po.ScheduleVersion = nextVer;
            po.SchedulePurpose = purpose;
            po.ScheduleRoundKey = roundKey;
            po.ScheduleStatus = "PendingQcResponse";
            po.ScheduleWaitingReason = null;
            po.ScheduleWaitingDetail = null;
            po.ScheduleIncidentNote = null;
            po.ScheduleIncidentAt = null;
            po.ScheduleIncidentEvidenceId = null;
            po.ScheduleArrivedAt = null;
            po.ScheduleArrivedBy = null;
            if (po.PendingScheduleStatus == "PendingQcResponse")
                po.PendingScheduleStatus = "Cancelled";
            po.PendingScheduleDate = null;
            po.PendingScheduleSlotCode = null;
            po.PendingScheduleSiteId = null;
            po.PendingScheduleQcUserId = null;
            po.PendingScheduleExpiresAt = null;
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

        (long QcUserId, string BatchCode, string Title, string Detail)? nextMail = null;
        var txResult = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var assignment = await db.QcAssignments.SingleOrDefaultAsync(a =>
                                 a.QcRecordId == assignmentId &&
                                 a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                                 (a.TargetType == "ProcurementOrder" || a.TargetType == "ProcurementOrderReschedule"), ct)
                             ?? throw new NotFoundException("qc.assignment_not_found", "Không tìm thấy lịch phân công kiểm đầu vào.");
            if (assignment.QcUserId != me.UserId)
                throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công lịch kiểm này (BR-017).");
            if (assignment.Status != "Assigned" || assignment.ResponseStatus != "Pending")
                throw new BusinessRuleException("qc.schedule_already_responded", "Lịch hẹn này đã được phản hồi hoặc đã được thay thế.");

            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {assignment.TargetId}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == po.BatchId, ct);

            if (req.ScheduleVersion != po.ScheduleVersion || assignment.ScheduleVersion != po.ScheduleVersion)
                throw new ConflictException("sourcing.schedule_version_conflict", "Lịch hẹn đã cập nhật phiên bản mới; vui lòng tải lại danh sách việc.");

            var now = clock.GetUtcNow();
            var isRescheduleProposal = assignment.TargetType == "ProcurementOrderReschedule";
            var isReplacement = (assignment.SchedulePurpose ?? po.SchedulePurpose) == "Replacement";

            if (!isRescheduleProposal && assignment.ResponseDueAt is { } respDue && now >= respDue)
            {
                var timeoutOutcome = await HandleTimedOutPoAssignmentInTxAsync(po, batch, assignment, now, ct);
                if (timeoutOutcome.ReplacementQcUserId is { } repQcId)
                {
                    nextMail = (
                        repQcId,
                        timeoutOutcome.BatchCode,
                        isReplacement ? $"Lịch kiểm giao bù {po.PoNo}" : $"Lịch kiểm đầu vào {po.PoNo}",
                        $"Ngày {timeoutOutcome.Date:dd/MM/yyyy} · {timeoutOutcome.SlotLabel} · Dự kiến {timeoutOutcome.ExpectedCount:N0} con");
                }
                return (Expired: true, Response: (QcScheduleRespondResponse?)null);
            }

            var eligibleOnSite = await qc.EligibleForOnSiteIncomingAsync(
                assignment.BatchId, assignment.ScheduleSiteId ?? po.ScheduleSiteId, null, ct);
            if (req.Decision == "Accept")
            {
                if (!isReplacement && po.ProcurementCaseStatus is "Reconciliation" or "ManualReview" or "Closed")
                    throw new BusinessRuleException("sourcing.initial_delivery_deadline_passed", "Đơn mua nguồn đã dừng nhận cua lần đầu để đối soát.");
                if (!isReplacement && po.InitialDeliveryDueAt is { } acceptDue && now > acceptDue)
                    throw new BusinessRuleException("sourcing.initial_delivery_deadline_passed", "Đã quá hạn giao cua lần đầu; không thể nhận lịch cũ.");
                if (eligibleOnSite.MissingSiteProvince || !eligibleOnSite.QcUserIds.Contains(me.UserId))
                    throw new ForbiddenException("qc.not_assigned",
                        eligibleOnSite.RegionFilterEnabled
                            ? "Tài khoản QC không còn đủ điều kiện hoặc không thuộc địa bàn kiểm Lô này (BR-017)."
                            : "Tài khoản QC không còn đủ điều kiện kiểm Lô này (BR-017).");
            }
            else
            {
                var baseEligible = await qc.EligibleAsync(assignment.BatchId, null, ct);
                if (!baseEligible.Contains(me.UserId))
                    throw new ForbiddenException("qc.not_assigned", "Tài khoản QC không còn đủ điều kiện kiểm Lô này (BR-017).");
            }

            if (isRescheduleProposal)
            {
                if (po.PendingScheduleStatus != "PendingQcResponse" || (po.PendingScheduleExpiresAt is { } exp && now >= exp))
                    throw new BusinessRuleException("sourcing.reschedule_expired", "Đề nghị đổi lịch đã hết hiệu lực hoặc đã bị huỷ.");

                if (req.Decision == "Accept")
                {
                    if (po.Status is "Cancelled" or "Received")
                        throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
                    var hasOpen = await db.GoodsReceipts.AnyAsync(r =>
                        r.BatchId == batch.BatchId &&
                        (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
                    if (hasOpen)
                        throw new BusinessRuleException("sourcing.open_receipt_exists", "Đang có phiếu nhận hàng chưa hoàn tất; không thể đổi lịch.");
                    if (assignment.ScheduledDate is not { } nDate || string.IsNullOrWhiteSpace(assignment.ScheduledSlotCode))
                        throw new BusinessRuleException("sourcing.invalid_schedule_slot", "Khung giờ đề nghị đổi lịch không hợp lệ.");

                    ValidateScheduleWindow(batch, po, nDate, assignment.ScheduledSlotCode, isReplacement, now);
                    var qcConflict = await db.QcAssignments.AsNoTracking().AnyAsync(a =>
                        a.Status == "Assigned" &&
                        a.QcUserId == me.UserId &&
                        a.ScheduledDate == nDate &&
                        a.ScheduledSlotCode == assignment.ScheduledSlotCode &&
                        a.QcRecordId != assignment.QcRecordId, ct);
                    if (qcConflict)
                        throw new ConflictException("sourcing.qc_slot_conflict", "Bạn vừa có lịch hẹn khác trùng khung giờ này.");

                    var oldAssign = await db.QcAssignments.SingleOrDefaultAsync(a =>
                        a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                        a.TargetType == "ProcurementOrder" &&
                        a.TargetId == po.SupplyRecordId &&
                        a.Status == "Assigned", ct);
                    long? oldQcId = oldAssign?.QcUserId;
                    if (oldAssign is not null)
                    {
                        oldAssign.Status = "Reassigned";
                        oldAssign.CompletedAt = now;
                        oldAssign.ChangeReason = "Chuyển sang lịch mới đã được QC xác nhận";
                    }
                    assignment.Status = "Completed";
                    assignment.ResponseStatus = "Accepted";
                    assignment.RespondedAt = now;
                    assignment.RespondedBy = me.UserId;
                    assignment.CompletedAt = now;
                    await db.SaveChangesAsync(ct);

                    var nextVer = po.ScheduleVersion + 1;
                    var rescheduled = new QcAssignment
                    {
                        AssignmentKind = QcAssignmentKinds.IncomingInspection,
                        BatchId = po.BatchId,
                        TargetType = "ProcurementOrder",
                        TargetId = po.SupplyRecordId,
                        QcUserId = me.UserId,
                        AssignedAt = now,
                        Status = "Assigned",
                        ScheduledDate = nDate,
                        ScheduledSlotCode = assignment.ScheduledSlotCode,
                        ScheduleSiteId = assignment.ScheduleSiteId ?? po.ScheduleSiteId,
                        ScheduleVersion = nextVer,
                        SchedulePurpose = assignment.SchedulePurpose ?? po.SchedulePurpose ?? "Initial",
                        ResponseStatus = "Accepted",
                        RespondedAt = now,
                        RespondedBy = me.UserId,
                        LinkedPoId = po.SupplyRecordId,
                        ChangeReason = po.PendingScheduleReason,
                    };
                    db.QcAssignments.Add(rescheduled);

                    po.ScheduledDate = nDate;
                    po.ScheduledSlotCode = assignment.ScheduledSlotCode;
                    po.ScheduleSiteId = assignment.ScheduleSiteId ?? po.ScheduleSiteId;
                    po.ScheduleVersion = nextVer;
                    po.ScheduleStatus = "Confirmed";
                    po.OperatorRescheduleCount += 1;
                    po.ScheduleArrivedAt = null;
                    po.ScheduleArrivedBy = null;
                    po.PendingScheduleDate = null;
                    po.PendingScheduleSlotCode = null;
                    po.PendingScheduleSiteId = null;
                    po.PendingScheduleQcUserId = null;
                    po.PendingScheduleExpiresAt = null;
                    po.PendingScheduleStatus = "Accepted";
                    po.UpdatedAt = now;
                    await db.SaveChangesAsync(ct);
                    await qc.NotifyAdminsAsync(rescheduled, replaced: true, ct);

                    if (oldQcId is { } releasedOldQc && releasedOldQc != me.UserId)
                    {
                        nextMail = (
                            releasedOldQc,
                            batch.BatchCode,
                            $"Đã huỷ giữ lịch cũ {po.PoNo}",
                            $"Trại đã đổi sang lịch {nDate:dd/MM/yyyy} · {QcScheduleSlots.Label(assignment.ScheduledSlotCode)} với QC khác; bạn được giải phóng khung giờ cũ.");
                    }

                    await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "accept_reschedule", null,
                        new { po.PoNo, nextVer, nDate, assignment.ScheduledSlotCode, oldQcId, newQcId = me.UserId }, ct);
                    return (Expired: false, Response: (QcScheduleRespondResponse?)new QcScheduleRespondResponse(assignment.QcRecordId, po.PoNo, "Accept", nextVer, po.ScheduleStatus));
                }

                var rejectReason = req.Reason!.Trim();
                assignment.Status = "Cancelled";
                assignment.ResponseStatus = "Declined";
                assignment.RespondedAt = now;
                assignment.RespondedBy = me.UserId;
                assignment.CompletedAt = now;
                assignment.ChangeReason = rejectReason;
                po.PendingScheduleStatus = "Declined";
                po.PendingScheduleQcUserId = null;
                po.PendingScheduleDate = null;
                po.PendingScheduleSlotCode = null;
                po.PendingScheduleSiteId = null;
                po.PendingScheduleExpiresAt = null;
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);

                await alerts.RaiseAsync(
                    po.BatchId,
                    AlertType.MilestoneDelay,
                    AlertSeverity.Medium,
                    $"QC từ chối đề nghị đổi lịch đơn {po.PoNo} ({rejectReason}); lịch cũ đã chốt vẫn được giữ nguyên.",
                    TimeSpan.FromHours(1),
                    ct);
                await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "decline_reschedule", null,
                    new { po.PoNo, po.ScheduleVersion, reason = rejectReason }, ct);
                return (Expired: false, Response: (QcScheduleRespondResponse?)new QcScheduleRespondResponse(assignment.QcRecordId, po.PoNo, "Decline", po.ScheduleVersion, po.ScheduleStatus ?? "Confirmed"));
            }

            if (req.Decision == "Accept")
            {
                if (po.Status is "Cancelled" or "Received")
                    throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
                var hasOpen = await db.GoodsReceipts.AnyAsync(r =>
                    r.BatchId == batch.BatchId &&
                    (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
                if (hasOpen)
                    throw new BusinessRuleException("sourcing.open_receipt_exists", "Đang có phiếu nhận hàng chưa hoàn tất.");
                if (assignment.ScheduledDate is { } aDate && !string.IsNullOrWhiteSpace(assignment.ScheduledSlotCode))
                    ValidateScheduleWindow(batch, po, aDate, assignment.ScheduledSlotCode, isReplacement, now, allowStartedNotEnded: true);

                assignment.ResponseStatus = "Accepted";
                assignment.RespondedAt = now;
                assignment.RespondedBy = me.UserId;
                po.ScheduleStatus = "Confirmed";
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "accept_schedule", null,
                    new { po.PoNo, po.ScheduleVersion, assignment.ScheduledDate, assignment.ScheduledSlotCode }, ct);
                return (Expired: false, Response: (QcScheduleRespondResponse?)new QcScheduleRespondResponse(assignment.QcRecordId, po.PoNo, "Accept", po.ScheduleVersion, po.ScheduleStatus));
            }

            var declineReason = req.Reason!.Trim();
            assignment.Status = "Reassigned";
            assignment.ResponseStatus = "Declined";
            assignment.RespondedAt = now;
            assignment.RespondedBy = me.UserId;
            assignment.CompletedAt = now;
            assignment.ChangeReason = declineReason;
            await db.SaveChangesAsync(ct);

            var acceptedCompleted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;

            var sDate = assignment.ScheduledDate ?? po.ScheduledDate ?? TodayVn(now);
            var sSlot = assignment.ScheduledSlotCode ?? po.ScheduledSlotCode ?? QcScheduleSlots.DefaultSlotCode;
            var purpose = assignment.SchedulePurpose ?? po.SchedulePurpose ?? "Initial";
            var roundKey = assignment.ScheduleRoundKey ?? await ComputeScheduleRoundKeyAsync(po, purpose, ct);
            var siteId = assignment.ScheduleSiteId ?? po.ScheduleSiteId;

            var declineNextVer = po.ScheduleVersion + 1;
            var isAdminDispatched = assignment.AssignmentSource is QcResponsePolicy.SourceAdminManual or QcResponsePolicy.SourceAdminUrgent;

            QcAssignment? nextQc = null;
            if (isAdminDispatched)
            {
                assignment.Status = "Cancelled";
                po.ScheduleVersion = declineNextVer;
                po.ScheduleStatus = "WaitingForQc";
                po.ScheduleWaitingReason = po.ScheduleWaitingReason ?? QcResponsePolicy.WaitingReasonUrgentWindow;
                po.ScheduleWaitingDetail = $"QC được Admin bố trí đã từ chối ({declineReason}); Admin vui lòng bố trí QC khác.";
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await alerts.RaiseAsync(
                    po.BatchId,
                    AlertType.MilestoneDelay,
                    AlertSeverity.High,
                    $"QC từ chối phân công khẩn {po.PoNo} ({sDate:dd/MM/yyyy} · {QcScheduleSlots.Label(sSlot)}): {declineReason}; Admin vui lòng bố trí QC khác.",
                    TimeSpan.FromHours(1),
                    ct);
            }
            else
            {
                var outcome = await TryAutoAssignPoQcInTxAsync(
                    batch, po, sDate, sSlot, siteId, purpose, roundKey, declineNextVer, QcResponsePolicy.SourceAutoReassign, now, ct);
                nextQc = outcome.Assignment;
                if (nextQc is null)
                    assignment.Status = "Cancelled";
                po.ScheduleVersion = declineNextVer;
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }

            if (nextQc is not null)
            {
                nextMail = (
                    nextQc.QcUserId,
                    batch.BatchCode,
                    purpose == "Replacement" ? $"Lịch kiểm giao bù {po.PoNo}" : $"Lịch kiểm đầu vào {po.PoNo}",
                    $"Ngày {sDate:dd/MM/yyyy} · {QcScheduleSlots.Label(sSlot) ?? sSlot} · Dự kiến {Math.Max(0, po.Quantity - acceptedCompleted):N0} con");
            }

            await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "decline_schedule", null,
                new
                {
                    po.PoNo,
                    roundKey,
                    previousVersion = assignment.ScheduleVersion,
                    nextVer = declineNextVer,
                    reason = declineReason,
                    replacementQcUserId = nextQc?.QcUserId,
                    po.ScheduleStatus,
                    po.ScheduleWaitingReason,
                }, now, ct);
            return (Expired: false, Response: (QcScheduleRespondResponse?)new QcScheduleRespondResponse(assignment.QcRecordId, po.PoNo, "Decline", po.ScheduleVersion, po.ScheduleStatus ?? "WaitingForQc"));
        }, ct, IsolationLevel.Serializable);

        if (nextMail is { } m && emailNotifier is not null)
        {
            await emailNotifier.NotifyQcAssignedAsync(m.QcUserId, QcAssignmentKinds.IncomingInspection, m.BatchCode,
                m.Title, m.Detail, ct);
        }

        if (txResult.Expired)
        {
            throw new BusinessRuleException("sourcing.qc_response_expired",
                "Đã quá hạn phản hồi lịch kiểm này; hệ thống đã cập nhật trạng thái và giải phóng khung giờ.");
        }

        return txResult.Response!;
    }

    public async Task<QcScheduleCheckInResponse> CheckInPoScheduleAsync(long assignmentId, CancellationToken ct, bool skipSlotWait = false)
    {
        var checkedIn = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var assignment = await db.QcAssignments.SingleOrDefaultAsync(a =>
                                 a.QcRecordId == assignmentId &&
                                 a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                                 a.TargetType == "ProcurementOrder", ct)
                             ?? throw new NotFoundException("qc.assignment_not_found", "Không tìm thấy lịch phân công kiểm đầu vào.");
            if (assignment.QcUserId != me.UserId)
                throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công lịch kiểm này (BR-017).");
            if (assignment.Status != "Assigned" || assignment.ResponseStatus != "Accepted")
                throw new BusinessRuleException("sourcing.qc_schedule_not_confirmed", "Cần xác nhận nhận lịch trước khi báo có mặt tại trại.");

            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {assignment.TargetId}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            if (assignment.ScheduleVersion != po.ScheduleVersion)
                throw new BusinessRuleException("sourcing.schedule_version_mismatch", "Lịch hẹn đã thay đổi sang phiên bản mới; không thể báo có mặt cho lịch cũ.");
            if (po.ScheduleStatus != "Confirmed")
                throw new BusinessRuleException("sourcing.qc_schedule_not_confirmed", "Lịch hẹn hiện chưa ở trạng thái đã xác nhận.");
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
            if (po.Status == "AwaitingSchedule")
                throw new BusinessRuleException("sourcing.po_awaiting_schedule", "Đơn mua nguồn đang chờ trại xác nhận lịch giao.");

            var now = clock.GetUtcNow();
            if (po.SchedulePurpose != "Replacement")
            {
                var adminVerifiedArrival = po.ProcurementCaseStatus == "VerifyArrival"
                    && po.ScheduleIncidentNote?.StartsWith("[GoodsArrivedQcAbsentVerified]", StringComparison.Ordinal) == true;
                if (!adminVerifiedArrival)
                    InitialProcurement.RequireOpen(po, now);
            }
            if (po.ScheduledDate is { } sDate && !string.IsNullOrWhiteSpace(po.ScheduledSlotCode))
            {
                if (QcScheduleSlots.StartTimeVn(sDate, po.ScheduledSlotCode) is { } slotStart && now < slotStart.AddMinutes(-30) && !skipSlotWait)
                    throw new BusinessRuleException("sourcing.checkin_too_early",
                        $"Chỉ được báo có mặt tại trại trong vòng 30 phút trước giờ hẹn ({slotStart.AddMinutes(-30):dd/MM HH:mm}).");
                if (QcScheduleSlots.HasSlotEnded(sDate, po.ScheduledSlotCode, now))
                    throw new BusinessRuleException("sourcing.schedule_window_passed", "Khung giờ hẹn kiểm đã kết thúc; vui lòng chờ Admin bố trí lại.");
            }

            if (po.ScheduleArrivedAt is { } existingArrived)
                return new QcScheduleCheckInResponse(assignment.QcRecordId, po.PoNo, existingArrived);

            po.ScheduleArrivedAt = now;
            po.ScheduleArrivedBy = me.UserId;
            if (po.PendingScheduleStatus == "PendingQcResponse")
            {
                var pending = await db.QcAssignments.Where(a =>
                    a.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                    a.TargetType == "ProcurementOrderReschedule" &&
                    a.TargetId == po.SupplyRecordId &&
                    a.Status == "Assigned").ToListAsync(ct);
                foreach (var p in pending)
                {
                    p.Status = "Cancelled";
                    p.CompletedAt = now;
                    p.ChangeReason = "QC đã có mặt tại trại";
                }
                po.PendingScheduleStatus = "Cancelled";
                po.PendingScheduleQcUserId = null;
                po.PendingScheduleDate = null;
                po.PendingScheduleSlotCode = null;
                po.PendingScheduleSiteId = null;
                po.PendingScheduleExpiresAt = null;
            }
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "qc_checkin_schedule", null,
                new { po.PoNo, assignment.QcRecordId, qcUserId = me.UserId, arrivedAt = now }, ct);
            return new QcScheduleCheckInResponse(assignment.QcRecordId, po.PoNo, now);
        }, ct, IsolationLevel.Serializable);

        return checkedIn;
    }

    public async Task<int> ExpireAllPendingReschedulesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var expiredPos = await db.ProcurementOrders
            .Where(p => p.PendingScheduleStatus == "PendingQcResponse" && p.PendingScheduleExpiresAt != null && p.PendingScheduleExpiresAt <= now)
            .ToListAsync(ct);
        if (expiredPos.Count == 0) return 0;

        var count = 0;
        foreach (var po in expiredPos)
        {
            if (await ExpirePendingRescheduleOnPoAsync(po, now, ct))
                count++;
        }
        return count;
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
