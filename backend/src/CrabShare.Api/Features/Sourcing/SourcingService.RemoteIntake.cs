using System.Data;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Evidence;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed partial class SourcingService
{
    private static readonly TimeSpan RemotePhotoFreshness = TimeSpan.FromHours(6);

    public async Task<RemoteIntakeQuotaResponse> GetRemoteIntakeQuotaAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await RequireReceiptViewerAsync(batch, ct);
        return await ComputeRemoteIntakeQuotaAsync(batch, ct);
    }

    private async Task<RemoteIntakeQuotaResponse> ComputeRemoteIntakeQuotaAsync(Batch batch, CancellationToken ct)
    {
        var at = batch.FundingOpenAt ?? batch.ApprovedAt ?? batch.CreatedAt;
        var maxPerReceipt = await parameters.GetIntAsync(ParamKeys.RemoteIntakeMaxPerReceipt, at, ct);
        var minOnSitePct = await parameters.GetAsync(ParamKeys.RemoteIntakeMinOnSitePct, at, ct);
        var maxBatchPct = await parameters.GetAsync(ParamKeys.RemoteIntakeMaxBatchPct, at, ct);
        var slaHours = await parameters.GetIntAsync(ParamKeys.RemoteIntakeSlaHours, at, ct);

        var funded = batch.FundedQuantity ?? batch.SeedQuantity;
        var minOnSiteRequired = minOnSitePct <= 0 ? 0 : (int)Math.Ceiling(funded * minOnSitePct / 100m);
        var isV2 = batch.IsSingleSupplierV2();
        var onSiteCompleted = await db.GoodsReceipts.AsNoTracking()
            .Where(r => r.BatchId == batch.BatchId && r.InspectionMode == "OnSite" && r.Status == "Completed")
            .Select(r => r.AcceptedCount)
            .ToListAsync(ct);
        var hasCompletedOnSite = onSiteCompleted.Count > 0;
        var onSiteAccepted = onSiteCompleted.Sum();

        var pctCap = maxBatchPct <= 0 ? 0 : (int)Math.Ceiling(funded * maxBatchPct / 100m);
        var maxRestock = !isV2 && batch.HasHolding ? await MaxRestockAsync(batch, ct) : 0;
        var batchRemoteCap = maxRestock > 0 ? Math.Min(maxRestock, pctCap) : pctCap;

        var remoteReceipts = await (
            from r in db.GoodsReceipts.AsNoTracking()
            join l in db.SupplyLots.AsNoTracking() on r.SupplyLotId equals l.SupplyRecordId
            where r.BatchId == batch.BatchId && r.InspectionMode == "Remote" && r.Status != "Cancelled"
            select new { r.Status, r.AcceptedCount, r.RejectedCount, l.DeclaredCount }
        ).ToListAsync(ct);

        var remoteUsed = remoteReceipts.Sum(r =>
            r.AcceptedCount + (r.Status is "Inspecting" or "PendingVerification" or "Flagged"
                ? Math.Max(0, r.DeclaredCount - r.AcceptedCount)
                : 0));
        var remoteRemaining = Math.Max(0, batchRemoteCap - remoteUsed);

        string? blockedReason = null;
        if (isV2 && !hasCompletedOnSite)
            blockedReason = "Lần nhận cua đầu tiên bắt buộc kiểm trực tiếp tại trại trước khi mở kiểm từ xa.";
        else if (onSiteAccepted < minOnSiteRequired)
            blockedReason = $"Cần kiểm trực tiếp OnSite tối thiểu {minOnSiteRequired} con ({minOnSitePct:0.##}% sản lượng cấp vốn; hiện đạt {onSiteAccepted} con) trước khi lập phiếu kiểm từ xa.";
        else if (remoteRemaining <= 0)
            blockedReason = $"Lô đã dùng hết trần kiểm đầu vào từ xa ({batchRemoteCap} con).";

        return new RemoteIntakeQuotaResponse(
            Eligible: blockedReason is null,
            BlockedReason: blockedReason,
            FundedQuantity: funded,
            MinOnSiteRequired: minOnSiteRequired,
            OnSiteAccepted: onSiteAccepted,
            MinOnSitePct: minOnSitePct,
            MaxPerReceipt: maxPerReceipt,
            BatchRemoteCap: batchRemoteCap,
            RemoteUsed: remoteUsed,
            RemoteRemaining: remoteRemaining,
            SlaHours: slaHours);
    }

    public async Task<InspectionResponse> RecordRemoteIntakeAsync(string receiptNo, RemoteIntakeCrabRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts
                              .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            var batch = await db.Batches
                            .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {receipt.BatchId}")
                            .SingleAsync(ct);
            await access.RequireOperatorAsync(batch, ct);
            if (receipt.InspectionMode != "Remote")
                throw new BusinessRuleException("sourcing.remote_mode_required", "Chỉ phiếu kiểm từ xa mới hỗ trợ người nuôi tự nhập.");
            if (receipt.Status is not ("Inspecting" or "Flagged"))
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã gửi duyệt hoặc đã đóng.");
            if (receipt.RemoteListLockedAt is not null)
                throw new BusinessRuleException("sourcing.remote_list_locked", "Danh sách cua của phiếu kiểm từ xa đã chốt khi gửi duyệt; chỉ được xử lý chụp lại hoặc kiểm tra thực địa theo phản hồi QC.");

            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            if (receipt.AcceptedCount >= lot.DeclaredCount)
                throw new BusinessRuleException("sourcing.receipt_full", "Đã ghi đạt đủ số con khai báo của phiếu nhận hàng.");

            var now = clock.GetUtcNow();
            var reading = req.WeightReadingToken is { Length: > 0 } token ? ReadWeightTicket(token, receipt, now) : null;
            if (reading?.ReadingId is { } readingId && await db.QcInspections.AnyAsync(i => i.IntakeReadingId == readingId, ct))
                throw new ConflictException("sourcing.weight_previous_crab", "Số cân này đã được ghi cho một con cua.");
            var grossWeight = reading?.WeightG ?? req.WeightG
                ?? throw new BusinessRuleException("sourcing.weight_required", "Cần lấy số cân từ trạm GradeAI hoặc nhập khối lượng cân ngoài.");
            var tareWeight = req.TareWeightG ?? 0m;
            var weight = decimal.Round(grossWeight - tareWeight, 1, MidpointRounding.AwayFromZero);
            if (weight <= 0m)
                throw new BusinessRuleException("sourcing.weight_invalid", "Khối lượng tịnh sau trừ bì phải lớn hơn 0 g.");

            Infrastructure.Persistence.Entities.Evidence? intakeEvidence = null;
            if (reading is null && req.IntakeEvidenceId is null)
                throw new BusinessRuleException("sourcing.remote_photo_required", "Khi dùng cân ngoài bắt buộc phải chụp ảnh trực tiếp trong app thấy rõ cua, đủ 2 càng và số cân.");

            if (req.IntakeEvidenceId is { } intakeEvidenceId)
            {
                intakeEvidence = await db.Evidences.SingleOrDefaultAsync(e => e.EvidenceRecordId == intakeEvidenceId, ct)
                                 ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh kiểm đầu vào từ xa.");
                if (intakeEvidence.BatchId != batch.BatchId || intakeEvidence.Source != "InAppCapture")
                    throw new BusinessRuleException("sourcing.remote_photo_invalid", "Ảnh kiểm đầu vào từ xa phải chụp trực tiếp trong ứng dụng cho đúng Lô này.");
                if (intakeEvidence.ReviewStatus == "Rejected")
                    throw new BusinessRuleException("holding.photo_rejected", "Ảnh đã bị Người thẩm định loại.");
                if (intakeEvidence.ReviewStatus == "Flagged")
                    throw new BusinessRuleException("holding.photo_flagged", "Ảnh đang bị gắn cờ bất thường; vui lòng chụp lại ảnh rõ cua và số cân.");
                if (intakeEvidence.EvidenceKind is not (null or "ScaleTicket"))
                    throw new BusinessRuleException("holding.photo_wrong_purpose", "Ảnh này đã gắn cho mục đích khác (không phải ảnh cân kiểm đầu vào).");
                if (now - intakeEvidence.ReceivedAt > RemotePhotoFreshness)
                    throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy chụp lại.");
                if (intakeEvidence.CrabUnitId is not null
                    || await db.QcInspections.AnyAsync(i => i.IntakeEvidenceId == intakeEvidenceId, ct)
                    || await db.BoxAssignments.AnyAsync(a => a.EvidenceId == intakeEvidenceId, ct)
                    || await db.InventoryEvents.AnyAsync(e => e.EvidenceId == intakeEvidenceId, ct))
                    throw new ConflictException("sourcing.remote_photo_reused", "Ảnh này đã dùng cho một sự kiện hoặc con cua khác.");
            }

            var po = await db.ProcurementOrders
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {lot.ProcurementOrderId}")
                .SingleAsync(ct);
            if (po.ShortageIncidentStatus == "InfeasibleEscalated")
                throw new BusinessRuleException("sourcing.shortage_infeasible_escalated", "Đơn mua đã chuyển cấp xử lý sự cố thiếu hàng không khả thi; không thể nhập thêm cua.");
            if (batch.IsSingleSupplierV2() && receipt.IsReplacementDelivery && receipt.VerifiedDeliveredAt is null
                && ResolveEffectiveReplacementDueAt(po) is { } repDue && now > repDue)
                throw new BusinessRuleException("sourcing.replacement_overdue",
                    $"Đã quá hạn giao bù ({repDue.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm}); hộ nuôi không thể tự nhập thêm cua.");

            var (minWeightG, maxWeightG) = await ResolveEffectiveIncomingWeightRangeAsync(batch, po, ct);
            var reasons = new List<string>();
            if (!req.SpeciesOk) reasons.Add("sai loài");
            if (!MatchesCrabType(batch.CrabType, req.Sex, req.Maturity)) reasons.Add("giới tính hoặc độ trưởng thành không đúng loại cua của Lô");
            if (!req.Alive) reasons.Add("chết");
            if (!req.Healthy) reasons.Add("yếu");
            if (!req.TwoClaws) reasons.Add("thiếu càng");
            if (!req.FoodSafe) reasons.Add("dấu hiệu mất an toàn thực phẩm");
            if (weight < minWeightG) reasons.Add($"khối lượng dưới ngưỡng đầu vào ({minWeightG:0} g)");
            if (weight > maxWeightG) reasons.Add($"khối lượng vượt ngưỡng đầu vào ({maxWeightG:0} g)");
            var accepted = reasons.Count == 0;

            CrabUnit? unit = null;
            string? boxedSlotCode = null;
            long? boxedEvidenceId = null;
            if (accepted)
            {
                await RequireAcceptCapacityAsync(po, batch, forInspect: true, ct);
                unit = new CrabUnit
                {
                    CrabCode = Codes.New("CU", 8), BatchId = batch.BatchId, SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
                    Species = req.Species.Trim(), Sex = req.Sex ?? "Unknown", Maturity = req.Maturity ?? "Unknown",
                    ReceivedWeightG = weight, Condition = "Healthy",
                    InventoryStatus = "PendingVerification", ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
                };
                db.CrabUnits.Add(unit);
                await db.SaveChangesAsync(ct);

                if (intakeEvidence is not null)
                {
                    intakeEvidence.CrabUnitId = unit.CrabUnitId;
                    intakeEvidence.EvidenceKind ??= "ScaleTicket";
                    intakeEvidence.GoodsReceiptId ??= receipt.SupplyRecordId;
                }

                db.InventoryEvents.Add(new InventoryEvent
                {
                    CrabUnitId = unit.CrabUnitId, BatchId = batch.BatchId, EventType = "Received", OccurredAt = now, WeightG = weight,
                    Reason = $"Kiểm từ xa (chờ QC duyệt) · {receipt.ReceiptNo}", Source = "App", SiteId = receipt.SiteId,
                    EvidenceId = intakeEvidence?.EvidenceRecordId, ActorId = me.UserId, CreatedAt = now,
                });

                if (!string.IsNullOrWhiteSpace(req.SlotCode))
                {
                    if (!batch.HasHolding)
                        throw new BusinessRuleException("holding.not_holding_batch", "Lô không lưu nuôi thì không xếp hộp (BR-105).");
                    if (batch.Status is not ("Sourcing" or "InProduction"))
                        throw new BusinessRuleException("holding.batch_status", "Chỉ xếp hộp khi Lô đang nhận cua hoặc đang nuôi.");

                    var (assignedSlotCode, assignedEvidenceId) = await AssignProvisionalBoxAsync(batch, unit, req, now, ct);
                    boxedSlotCode = assignedSlotCode;
                    boxedEvidenceId = assignedEvidenceId;
                }

                receipt.AcceptedCount++;
                receipt.AcceptedWeightExactG = (receipt.AcceptedWeightExactG ?? receipt.AcceptedWeightG) + weight;
                receipt.AcceptedWeightG += (long)decimal.Round(weight, 0, MidpointRounding.AwayFromZero);
            }
            else
            {
                receipt.RejectedCount++;
            }

            var inspection = new QcInspection
            {
                InspectionNo = Codes.New("QC", 10), InspectionKind = "Incoming",
                IntakeReadingId = reading?.ReadingId, IntakeEvidenceId = req.IntakeEvidenceId,
                BatchId = batch.BatchId, GoodsReceiptId = receipt.SupplyRecordId,
                CrabUnitId = unit?.CrabUnitId, InspectorId = me.UserId, InspectedAt = now, Species = req.Species.Trim(),
                Sex = req.Sex ?? "Unknown", Maturity = req.Maturity ?? "Unknown", SpeciesOk = req.SpeciesOk,
                Alive = req.Alive, Healthy = req.Healthy, TwoClaws = req.TwoClaws, FoodSafe = req.FoodSafe,
                WeightG = weight, SensoryResult = req.Note?.Trim(),
                Conclusion = accepted ? "Hold" : "Rejected",
                RejectReason = accepted ? null : "Không đạt: " + string.Join(", ", reasons),
                WeightSource = reading is not null ? "GradeAi" : "ExternalScale",
                TareWeightG = tareWeight > 0m ? tareWeight : null,
                CreatedAt = now,
            };
            db.QcInspections.Add(inspection);
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("qc_inspection", inspection.QcRecordId, "remote_intake", null,
                new
                {
                    receipt.ReceiptNo, reading?.StationCode, req.IntakeEvidenceId, boxedSlotCode, boxedEvidenceId,
                    WeightG = weight, TareWeightG = tareWeight > 0m ? tareWeight : (decimal?)null, inspection.Conclusion,
                }, ct);

            return new InspectionResponse(
                inspection.InspectionNo,
                inspection.Conclusion,
                inspection.RejectReason,
                unit?.CrabCode,
                weight,
                req.IntakeEvidenceId,
                reading is not null,
                unit?.InventoryStatus,
                boxedSlotCode,
                boxedEvidenceId,
                intakeEvidence?.Latitude,
                intakeEvidence?.Longitude,
                null,
                intakeEvidence?.CapturedAt,
                WeightSource: inspection.WeightSource,
                TareWeightG: inspection.TareWeightG);
        }, ct, IsolationLevel.Serializable);
    }

    private async Task<(string SlotCode, long? EvidenceId)> AssignProvisionalBoxAsync(
        Batch batch, CrabUnit crab, RemoteIntakeCrabRequest req, DateTimeOffset now, CancellationToken ct)
    {
        var trimmed = req.SlotCode!.Trim();
        if (trimmed.StartsWith('~'))
            throw new BusinessRuleException("holding.slot_unnumbered", "Ô kệ chưa được đánh số hộp nên chưa thể thả cua.");
        var slot = await db.PhysicalSlots.FromSqlInterpolated(
                       $"SELECT * FROM dbo.physical_slot WITH (UPDLOCK, HOLDLOCK) WHERE operator_id = {batch.OperatorId} AND slot_code = {trimmed}")
                       .SingleOrDefaultAsync(ct)
                   ?? throw new NotFoundException("holding.slot_not_found", "Không tìm thấy hộp của hộ nuôi.");
        if (slot.Status == "Maintenance")
            throw new BusinessRuleException("holding.slot_maintenance", "Hộp đang bảo trì (BR-023).");
        var allocation = await db.SlotAllocations.SingleOrDefaultAsync(a => a.SlotId == slot.SlotId && a.ReleasedAt == null, ct);
        if (allocation is not null && allocation.BatchId != batch.BatchId)
            throw new BusinessRuleException("holding.slot_other_batch", "Hộp đang thuộc một Lô chưa đóng khác (BR-023).");
        if (await db.BoxAssignments.AnyAsync(a => a.SlotId == slot.SlotId && a.LeftAt == null, ct))
            throw new BusinessRuleException("holding.slot_occupied", "Hộp đang có cua sống (BR-024).");

        if (req.BoxEvidenceId is not null && req.DeviceImageId is not null)
            throw new BusinessRuleException("holding.photo_ambiguous", "Chỉ chọn một nguồn ảnh bằng chứng cho mỗi lần xếp hộp.");

        string reason;
        CrabUnit? replaced = null;
        if (!string.IsNullOrWhiteSpace(req.ReplacesCrabCode))
        {
            if (batch.IsCreditA1())
                throw new BusinessRuleException("holding.restock_disabled", "Lô P nuôi hộp RAS mới không hỗ trợ thả bù thay con chết.");
            var deadCode = req.ReplacesCrabCode.Trim().ToUpperInvariant();
            replaced = await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == deadCode && c.BatchId == batch.BatchId, ct)
                       ?? throw new NotFoundException("holding.crab_not_found", "Không tìm thấy con cua đã chết.");
            var lastBox = await db.BoxAssignments.Where(a => a.CrabUnitId == replaced.CrabUnitId).OrderByDescending(a => a.AssignedAt).FirstOrDefaultAsync(ct);
            if (replaced.InventoryStatus != "Dead" || lastBox?.SlotId != slot.SlotId)
                throw new BusinessRuleException("holding.restock_invalid", "Thả bù phải thay đúng con đã chết trong hộp này (BR-107).");
            if (await db.CrabUnits.AnyAsync(c => c.ReplacesCrabUnitId == replaced.CrabUnitId, ct))
                throw new ConflictException("holding.already_restocked", "Con cua chết này đã được thả bù.");
            if (batch.StockedAt is { } stocked && now > stocked.AddDays(batch.RestockCutoffDays))
                throw new BusinessRuleException("holding.restock_cutoff", $"Đã quá hạn thả bù {batch.RestockCutoffDays} ngày kể từ ngày thả.");
            var restocked = await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.Reason == "Restock", ct);
            if (restocked >= await MaxRestockAsync(batch, ct))
                throw new BusinessRuleException("holding.restock_reserve_exhausted", "Đã dùng hết dự phòng hao hụt, không thả bù nữa (BR-120, BR-121).");
            crab.ReplacesCrabUnitId = replaced.CrabUnitId;
            reason = "Restock";
        }
        else
        {
            var stockedCount = await db.BoxAssignments.CountAsync(
                a => a.BatchId == batch.BatchId
                    && a.Reason == "Stock"
                    && a.LeaveReason != "Returned"
                    && db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && c.InventoryStatus != "Returned"),
                ct);
            if (stockedCount >= (batch.FundedQuantity ?? batch.SeedQuantity))
                throw new BusinessRuleException("holding.exceeds_funded", "Tổng số con thả ban đầu không vượt số con được cấp vốn (BR-106).");
            reason = "Stock";
        }

        if (allocation is null)
            db.SlotAllocations.Add(new SlotAllocation { BatchId = batch.BatchId, SlotId = slot.SlotId, AllocatedAt = now, CreatedAt = now });
        slot.Status = "Occupied";
        slot.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        long? boxEvidenceId = null;
        var expectedBoxKind = reason == "Stock" ? "Stocking" : "Restock";
        Infrastructure.Persistence.Entities.Evidence? manualBoxEv = null;
        Infrastructure.Persistence.Entities.Evidence? deviceBoxEv = null;
        if (req.BoxEvidenceId is { } manualBoxEvId)
        {
            var e = await db.Evidences.SingleOrDefaultAsync(x => x.EvidenceRecordId == manualBoxEvId, ct)
                    ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh hộp.");
            if (e.BatchId != batch.BatchId || e.SlotId != slot.SlotId)
                throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh phải chụp đúng hộp của Lô (BR-132).");
            if (e.Source is not ("InAppCapture" or "FarmApi"))
                throw new BusinessRuleException("holding.photo_not_in_app", "Chỉ nhận ảnh chụp trong ứng dụng hoặc camera trại (BR-130).");
            if (e.ReviewStatus == "Rejected")
                throw new BusinessRuleException("holding.photo_rejected", "Ảnh đã bị Người thẩm định loại.");
            if (e.ReviewStatus == "Flagged")
                throw new BusinessRuleException("holding.photo_flagged", "Ảnh đang bị gắn cờ bất thường; vui lòng chụp lại ảnh hộp mới.");
            if (e.EvidenceKind is not null && e.EvidenceKind != expectedBoxKind)
                throw new BusinessRuleException("holding.photo_wrong_purpose", "Ảnh này đã gắn cho mục đích khác (không thể dùng lại để xếp hộp).");
            if (now - e.ReceivedAt > RemotePhotoFreshness)
                throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy chụp lại.");
            if ((e.CrabUnitId is not null && e.CrabUnitId != crab.CrabUnitId)
                || e.BoxAssignmentId is not null
                || await db.BoxAssignments.AnyAsync(a => a.EvidenceId == manualBoxEvId, ct)
                || await db.QcInspections.AnyAsync(i => i.IntakeEvidenceId == manualBoxEvId, ct)
                || await db.InventoryEvents.AnyAsync(ev => ev.EvidenceId == manualBoxEvId, ct))
                throw new ConflictException("holding.photo_reused", "Ảnh hộp này đã dùng cho một sự kiện hoặc con cua khác.");
            e.CrabUnitId = crab.CrabUnitId;
            e.EvidenceKind = expectedBoxKind;
            e.GoodsReceiptId ??= crab.GoodsReceiptId;
            boxEvidenceId = e.EvidenceRecordId;
            manualBoxEv = e;
        }
        else if (req.DeviceImageId is { } deviceImageId)
        {
            var img = await db.DeviceImages.SingleOrDefaultAsync(i => i.DeviceRecordId == deviceImageId, ct)
                      ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh từ camera thiết bị.");
            if (img.SlotId != slot.SlotId)
                throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh phải chụp đúng hộp của Lô (BR-132).");
            if (!await db.Devices.AsNoTracking().AnyAsync(d => d.DeviceId == img.DeviceId && d.OperatorId == batch.OperatorId, ct))
                throw new ForbiddenException("holding.photo_wrong_operator", "Ảnh không thuộc thiết bị của hộ nuôi.");
            if (img.BatchId is not null && img.BatchId != batch.BatchId)
                throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh camera đang thuộc một Lô khác (BR-132).");
            if (img.CrabUnitId is not null && img.CrabUnitId != crab.CrabUnitId)
                throw new ConflictException("holding.photo_reused", "Ảnh camera này đã gắn cho một con cua khác.");
            if (img.CrabDetected == false)
                throw new BusinessRuleException("holding.no_crab_detected", "Camera chưa nhận diện thấy cua trong hộp này.");
            if (now - img.ReceivedAt > RemotePhotoFreshness)
                throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy quét lại.");
            var ev = new Infrastructure.Persistence.Entities.Evidence
            {
                BatchId = batch.BatchId, SlotId = slot.SlotId, CrabUnitId = crab.CrabUnitId, GoodsReceiptId = crab.GoodsReceiptId,
                MediaType = "Photo", Source = "FarmApi", EvidenceKind = expectedBoxKind, FileUri = img.FileUri, Sha256 = img.Sha256,
                CapturedAt = img.CapturedAt, ReceivedAt = img.ReceivedAt,
                RiskScore = 0m,
                ReviewStatus = "Accepted",
                CreatedAt = now,
            };
            db.Evidences.Add(ev);
            await db.SaveChangesAsync(ct);
            img.BatchId = batch.BatchId;
            img.CrabUnitId = crab.CrabUnitId;
            boxEvidenceId = ev.EvidenceRecordId;
            deviceBoxEv = ev;
        }

        var boxAssignment = new BoxAssignment
        {
            CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, SlotId = slot.SlotId, AssignedAt = now,
            Reason = reason, EvidenceId = boxEvidenceId, ActorId = me.UserId, CreatedAt = now,
        };
        db.BoxAssignments.Add(boxAssignment);
        db.InventoryEvents.Add(new InventoryEvent
        {
            CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, EventType = "Boxed", OccurredAt = now, Source = "App",
            SlotId = slot.SlotId, EvidenceId = boxEvidenceId,
            Reason = replaced is null ? $"Thả tạm vào hộp {slot.SlotCode} (chờ QC duyệt)" : $"Thả bù tạm thay {replaced.CrabCode} ở hộp {slot.SlotCode}",
            ActorId = me.UserId, CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        if (manualBoxEv is not null) manualBoxEv.BoxAssignmentId ??= boxAssignment.InventoryRecordId;
        if (deviceBoxEv is not null) deviceBoxEv.BoxAssignmentId ??= boxAssignment.InventoryRecordId;

        if (reason == "Stock")
        {
            var (startedHolding, beforeStockedAt, beforeStatus) = await HoldingStartPolicy.EnsureStartedOnStockBoxAsync(db, batch, now, me.UserId, ct);
            if (startedHolding || beforeStockedAt != batch.StockedAt)
            {
                await audit.WriteAsync("batch", batch.BatchId, "start_holding",
                    new { status = beforeStatus, stockedAt = beforeStockedAt },
                    new { batch.Status, stockedAt = batch.StockedAt }, ct);
            }
        }

        return (slot.SlotCode, boxEvidenceId);
    }

    public Task<GoodsReceiptResponse> SubmitRemoteReceiptAsync(string receiptNo, CancellationToken ct)
        => SubmitRemoteReceiptAsync(receiptNo, null, ct);

    public async Task<GoodsReceiptResponse> SubmitRemoteReceiptAsync(string receiptNo, SubmitRemoteReceiptRequest? req, CancellationToken ct)
    {
        if (req is not null) BatchService.Validate(req);
        var submitted = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts
                              .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (receipt.InspectionMode != "Remote")
                throw new BusinessRuleException("sourcing.remote_mode_required", "Chỉ phiếu kiểm đầu vào từ xa mới gửi duyệt từ xa.");
            if (receipt.Status is not ("Inspecting" or "Flagged"))
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã gửi duyệt hoặc đã đóng.");
            if (req?.ExpectedSubmissionVersion is { } expectedVer && expectedVer != receipt.RemoteSubmissionVersion)
                throw new ConflictException("sourcing.submission_version_conflict", "Phiếu kiểm từ xa đã thay đổi phiên bản; vui lòng tải lại trước khi gửi.");
            if (receipt.Status == "Flagged" && receipt.RemoteFlagReason == "OnSiteRequired")
                throw new BusinessRuleException("sourcing.onsite_verification_required",
                    "Phiếu đã chuyển sang kiểm tra thực địa; vui lòng chờ QC hoàn tất kiểm tra thực địa.");
            if (receipt.AcceptedCount + receipt.RejectedCount == 0)
                throw new BusinessRuleException("sourcing.receipt_empty", "Chưa ghi nhận con cua nào để gửi QC duyệt.");

            var now = clock.GetUtcNow();
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {lot.ProcurementOrderId}")
                .SingleAsync(ct);
            if (po.ShortageIncidentStatus == "InfeasibleEscalated")
                throw new BusinessRuleException("sourcing.shortage_infeasible_escalated", "Đơn mua đã chuyển cấp xử lý sự cố thiếu hàng không khả thi.");

            var isResubmission = receipt.RemoteSubmittedAt is not null || receipt.Status == "Flagged";
            if (receipt.Status == "Flagged" && receipt.RemoteFlagReason == "RetakeRequired")
            {
                var flagAt = receipt.RemoteFlagAt ?? DateTimeOffset.MinValue;
                var receiptUnitIds = await db.CrabUnits.AsNoTracking()
                    .Where(c => c.GoodsReceiptId == receipt.SupplyRecordId && c.InventoryStatus != "Returned")
                    .Select(c => c.CrabUnitId)
                    .ToListAsync(ct);
                var flaggedSlotIds = receiptUnitIds.Count == 0 ? [] : await db.BoxAssignments.AsNoTracking()
                    .Where(a => receiptUnitIds.Contains(a.CrabUnitId) && a.LeftAt == null)
                    .Select(a => a.SlotId)
                    .Distinct()
                    .ToListAsync(ct);

                var priorEvIds = await db.QcInspections.AsNoTracking()
                    .Where(i => i.GoodsReceiptId == receipt.SupplyRecordId && i.IntakeEvidenceId != null)
                    .Select(i => i.IntakeEvidenceId!.Value)
                    .ToListAsync(ct);
                if (receiptUnitIds.Count > 0)
                {
                    var boxEvIds = await db.BoxAssignments.AsNoTracking()
                        .Where(a => receiptUnitIds.Contains(a.CrabUnitId) && a.EvidenceId != null)
                        .Select(a => a.EvidenceId!.Value)
                        .ToListAsync(ct);
                    priorEvIds.AddRange(boxEvIds);
                }

                var priorHashes = await db.Evidences.AsNoTracking()
                    .Where(e => e.BatchId == batch.BatchId
                        && (priorEvIds.Contains(e.EvidenceRecordId)
                            || (e.GoodsReceiptId == receipt.SupplyRecordId && e.ReceivedAt <= flagAt)
                            || (e.CrabUnitId != null && receiptUnitIds.Contains(e.CrabUnitId.Value) && e.ReceivedAt <= flagAt))
                        && e.Sha256 != null)
                    .Select(e => e.Sha256!)
                    .Distinct()
                    .ToListAsync(ct);
                var priorHashSet = priorHashes.ToHashSet(StringComparer.OrdinalIgnoreCase);

                var retakeCandidates = await db.Evidences
                    .Where(e => e.BatchId == batch.BatchId
                        && e.ReceivedAt > flagAt
                        && e.ReviewStatus != "Rejected"
                        && e.ReviewStatus != "Flagged"
                        && (e.GoodsReceiptId == receipt.SupplyRecordId
                            || (e.CrabUnitId != null && receiptUnitIds.Contains(e.CrabUnitId.Value))
                            || (e.SlotId != null && flaggedSlotIds.Contains(e.SlotId.Value))))
                    .ToListAsync(ct);
                var validRetakes = retakeCandidates
                    .Where(e => !string.IsNullOrEmpty(e.Sha256) && !priorHashSet.Contains(e.Sha256))
                    .ToList();
                if (validRetakes.Count == 0)
                    throw new BusinessRuleException("sourcing.retake_evidence_required",
                        "Cần chụp lại ảnh mới hợp lệ (chụp sau thời điểm bị gắn cờ, khác ảnh cũ) cho hộp/cua bị yêu cầu trước khi gửi QC duyệt lại.");

                foreach (var ev in validRetakes)
                    ev.GoodsReceiptId ??= receipt.SupplyRecordId;

                if (flaggedSlotIds.Count > 0)
                {
                    var openReqs = await db.CaptureRequests
                        .Where(r => r.BatchId == batch.BatchId && flaggedSlotIds.Contains(r.SlotId) && r.Status == "Open")
                        .ToListAsync(ct);
                    foreach (var cr in openReqs)
                    {
                        cr.Status = "Fulfilled";
                        cr.FulfilledAt ??= now;
                    }
                }
                receipt.RemoteFlagReason = null;
                receipt.RemoteFlagCrabIds = null;
            }
            else if (!isResubmission)
            {
                var recorded = receipt.AcceptedCount + receipt.RejectedCount;
                if (batch.IsSingleSupplierV2() && recorded < lot.DeclaredCount)
                {
                    var reason = req?.ShortDeliveryReason?.Trim();
                    if (req?.ConfirmedDeliveredCount != recorded || string.IsNullOrWhiteSpace(reason))
                        throw new BusinessRuleException("sourcing.short_delivery_confirmation_required",
                            $"Phiếu nhận mới ghi nhận {recorded}/{lot.DeclaredCount} con; vui lòng xác nhận đúng số giao thực tế ({recorded}) và nhập lý do giao thiếu trước khi gửi duyệt.");
                    receipt.ShortDeliveryConfirmedCount = recorded;
                    receipt.ShortDeliveryReason = reason;
                }

                if (batch.IsSingleSupplierV2() && receipt.IsReplacementDelivery)
                {
                    var effectiveDue = ResolveEffectiveReplacementDueAt(po);
                    if (receipt.VerifiedDeliveredAt is null && effectiveDue is { } repDue && now > repDue)
                        throw new BusinessRuleException("sourcing.replacement_overdue",
                            $"Đã quá hạn giao bù ({repDue.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm}); hộ nuôi không thể tự gửi bổ sung, vui lòng liên hệ Admin xử lý.");
                    receipt.VerifiedDeliveredAt ??= now;
                    receipt.DeliveryTimeliness = po.ReplacementDueAt is null || receipt.VerifiedDeliveredAt <= po.ReplacementDueAt
                        ? "OnTime"
                        : "AdminLateApproved";
                }

                receipt.RemoteListLockedAt ??= now;
            }

            var at = batch.FundingOpenAt ?? batch.ApprovedAt ?? batch.CreatedAt;
            var slaHours = await parameters.GetIntAsync(ParamKeys.RemoteIntakeSlaHours, at, ct);
            var previousStatus = receipt.Status;
            receipt.Status = "PendingVerification";
            receipt.RemoteSubmittedAt ??= now;
            receipt.RemoteReviewDueAt = now.AddHours(slaHours);
            receipt.RemoteSubmissionVersion++;

            var (assignment, _) = await qc.AssignWithStatusAsync(QcAssignmentKinds.IncomingInspection, batch.BatchId, "GoodsReceipt", receipt.SupplyRecordId, null, ct);
            receipt.QcUserId ??= assignment.QcUserId;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "submit_remote", new { status = previousStatus },
                new { receipt.Status, receipt.AcceptedCount, receipt.RejectedCount, receipt.RemoteSubmittedAt, receipt.RemoteReviewDueAt, receipt.RemoteSubmissionVersion, receipt.ShortDeliveryConfirmedCount }, ct);

            return (receipt.QcUserId ?? assignment.QcUserId, batch.BatchCode, receipt.ReceiptNo, receipt.AcceptedCount, receipt.RejectedCount, receipt.RemoteReviewDueAt.Value);
        }, ct, IsolationLevel.Serializable);

        if (emailNotifier is not null)
        {
            await emailNotifier.NotifyQcAssignedAsync(submitted.Item1, QcAssignmentKinds.IncomingInspection, submitted.BatchCode,
                $"Duyệt từ xa phiếu {submitted.ReceiptNo}",
                $"Đạt chờ duyệt: {submitted.AcceptedCount} con · Loại: {submitted.RejectedCount} con · Hạn SLA: {submitted.Item6.ToOffset(TimeSpan.FromHours(7)):dd/MM HH:mm}", ct);
        }
        return await ReceiptAsync(receiptNo, ct);
    }

    public async Task<GoodsReceiptResponse> ReviewRemoteReceiptAsync(string receiptNo, RemoteReceiptReviewRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (req.Decision != "Approve" && string.IsNullOrWhiteSpace(req.Note))
            throw new BusinessRuleException("sourcing.review_note_required", "Cần nhập ghi chú lý do khi yêu cầu chụp lại, kiểm tra thực địa hoặc từ chối.");

        long? alertBatchId = null;
        string? alertMessage = null;
        (long QcUserId, string BatchCode, string Summary, string? Detail)? siteVisitEmail = null;
        (long OperatorId, string BatchCode, string ReceiptNo, int Accepted, int Rejected, long WeightG)? completedEmail = null;

        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts
                              .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            if (receipt.InspectionMode != "Remote")
                throw new BusinessRuleException("sourcing.remote_mode_required", "Phiếu trực tiếp không dùng luồng duyệt từ xa.");
            if (receipt.Status is not ("PendingVerification" or "Flagged"))
                throw new BusinessRuleException("sourcing.receipt_not_pending", "Phiếu chưa gửi duyệt từ xa hoặc đã xử lý xong.");

            var batch = await db.Batches
                            .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {receipt.BatchId}")
                            .SingleAsync(ct);
            await RequireRemoteReviewerAsync(receipt, batch, ct);

            var now = clock.GetUtcNow();
            var note = req.Note?.Trim();
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {lot.ProcurementOrderId}")
                .SingleAsync(ct);

            switch (req.Decision)
            {
                case "WithdrawFlag":
                {
                    if (receipt.Status != "Flagged")
                        throw new BusinessRuleException("sourcing.receipt_not_flagged", "Chỉ phiếu đang bị gắn cờ mới rút được yêu cầu.");

                    var at = batch.FundingOpenAt ?? batch.ApprovedAt ?? batch.CreatedAt;
                    var slaHours = await parameters.GetIntAsync(ParamKeys.RemoteIntakeSlaHours, at, ct);
                    var receiptUnitIds = await db.CrabUnits.AsNoTracking()
                        .Where(c => c.GoodsReceiptId == receipt.SupplyRecordId)
                        .Select(c => c.CrabUnitId)
                        .ToListAsync(ct);
                    var slotIds = receiptUnitIds.Count == 0 ? [] : await db.BoxAssignments.AsNoTracking()
                        .Where(a => receiptUnitIds.Contains(a.CrabUnitId) && a.LeftAt == null)
                        .Select(a => a.SlotId)
                        .Distinct()
                        .ToListAsync(ct);
                    if (slotIds.Count > 0)
                    {
                        var openCaptureReqs = await db.CaptureRequests
                            .Where(r => r.BatchId == batch.BatchId && slotIds.Contains(r.SlotId) && r.Status == "Open")
                            .ToListAsync(ct);
                        foreach (var cr in openCaptureReqs)
                            cr.Status = "Cancelled";
                    }

                    if (receipt.RemoteFlagSiteVisitAssignmentId is { } svId)
                    {
                        var hasReport = await db.SiteVisitReports.AsNoTracking().AnyAsync(r => r.QcAssignmentId == svId, ct);
                        if (!hasReport)
                        {
                            var svAssign = await db.QcAssignments.SingleOrDefaultAsync(a => a.QcRecordId == svId && a.Status == "Assigned", ct);
                            if (svAssign is not null)
                            {
                                svAssign.Status = "Cancelled";
                                svAssign.CompletedAt = now;
                                svAssign.ChangeReason = $"Rút cờ kiểm từ xa: {note}";
                            }
                            receipt.RemoteFlagSiteVisitAssignmentId = null;
                        }
                    }

                    receipt.Status = "PendingVerification";
                    receipt.RemoteFlagReason = null;
                    receipt.RemoteFlagCrabIds = null;
                    receipt.RemoteReviewNote = note;
                    receipt.RemoteReviewDueAt = now.AddHours(slaHours);
                    receipt.RemoteSubmissionVersion++;
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "remote_withdraw_flag", null,
                        new { receipt.ReceiptNo, note, receipt.RemoteSubmissionVersion }, ct);
                    break;
                }
                case "Approve":
                {
                    if (po.ShortageIncidentStatus == "InfeasibleEscalated")
                        throw new BusinessRuleException("sourcing.shortage_infeasible_escalated", "Đơn mua đã chuyển cấp xử lý sự cố thiếu hàng không khả thi; hãy mở lại trước khi duyệt phiếu.");
                    if (receipt.Status == "Flagged")
                    {
                        throw receipt.RemoteFlagReason switch
                        {
                            "RetakeRequired" => new BusinessRuleException("sourcing.retake_pending",
                                "Phiếu đang chờ hộ nuôi chụp lại ảnh mới và gửi duyệt lại; không thể duyệt thẳng khi đang bị gắn cờ."),
                            "OnSiteRequired" => new BusinessRuleException("sourcing.onsite_verification_required",
                                "Phiếu đang chờ hoàn tất kiểm tra thực địa đạt trước khi duyệt."),
                            _ => new BusinessRuleException("sourcing.flagged_cannot_approve",
                                "Phiếu đang bị gắn cờ; hãy rút cờ hoặc yêu cầu gửi duyệt lại trước khi duyệt."),
                        };
                    }
                    if (receipt.RemoteFlagSiteVisitAssignmentId is { } svId)
                    {
                        var svOk = await db.SiteVisitReports.AsNoTracking().AnyAsync(r =>
                            r.QcAssignmentId == svId && r.VisitOutcome != "Anomaly" && r.CrabsSeen > 0, ct);
                        if (!svOk)
                            throw new BusinessRuleException("sourcing.onsite_verification_failed",
                                "Chưa có biên bản kiểm tra thực địa đạt (có thấy cua) cho cờ kiểm từ xa của phiếu này.");
                    }
                    if (receipt.AcceptedCount + receipt.RejectedCount == 0)
                        throw new BusinessRuleException("sourcing.receipt_empty", "Phiếu chưa có con nào được ghi nhận.");
                    var receiptUnits = await db.CrabUnits.Where(c => c.GoodsReceiptId == receipt.SupplyRecordId && c.InventoryStatus != "Returned").ToListAsync(ct);
                    var allUnitIds = receiptUnits.Select(u => u.CrabUnitId).ToList();
                    var hasDead = receiptUnits.Any(u => u.InventoryStatus == "Dead")
                        || (allUnitIds.Count > 0 && await db.InventoryEvents.AnyAsync(e => allUnitIds.Contains(e.CrabUnitId) && e.EventType == "Died", ct));
                    if (hasDead)
                        throw new BusinessRuleException("sourcing.remote_dead_while_pending",
                            "Phiếu kiểm từ xa có cua đã chết trong thời gian chờ duyệt; hãy chuyển kiểm tra thực địa hoặc từ chối phiếu, không duyệt cả phiếu thành cua sống.");

                    var units = receiptUnits.Where(c => c.InventoryStatus == "PendingVerification").ToList();
                    var unitIds = units.Select(u => u.CrabUnitId).ToList();
                    var boxedIds = unitIds.Count == 0 ? [] : await db.BoxAssignments.AsNoTracking()
                        .Where(a => unitIds.Contains(a.CrabUnitId) && a.LeftAt == null)
                        .Select(a => a.CrabUnitId)
                        .Distinct()
                        .ToListAsync(ct);
                    var boxedSet = boxedIds.ToHashSet();
                    foreach (var unit in units)
                    {
                        unit.InventoryStatus = boxedSet.Contains(unit.CrabUnitId) ? "Holding" : "Received";
                        unit.UpdatedAt = now;
                        db.InventoryEvents.Add(new InventoryEvent
                        {
                            CrabUnitId = unit.CrabUnitId, BatchId = batch.BatchId, EventType = "Inspected", OccurredAt = now,
                            Reason = $"QC duyệt kiểm đầu vào từ xa phiếu {receipt.ReceiptNo}" + (string.IsNullOrEmpty(note) ? "" : $": {note}"),
                            Source = "Qc", SiteId = receipt.SiteId, ActorId = me.UserId, CreatedAt = now,
                        });
                    }
                    if (receipt.AcceptedWeightExactG is null or <= 0)
                        receipt.AcceptedWeightExactG = receiptUnits.Where(u => u.ReceivedWeightG != null).Sum(u => u.ReceivedWeightG!.Value);
                    await db.SaveChangesAsync(ct);

                    var fin = await FinalizeReceiptCoreAsync(receipt, lot, batch, po, now, "remote_approve", note, ct);
                    completedEmail = (fin.OperatorId, fin.BatchCode, receipt.ReceiptNo, fin.Accepted, fin.Rejected, fin.WeightG);
                    break;
                }
                case "RequestRetake":
                {
                    receipt.Status = "Flagged";
                    receipt.RemoteFlagReason = "RetakeRequired";
                    receipt.RemoteFlagAt = now;
                    receipt.RemoteSubmissionVersion++;
                    receipt.RemoteReviewNote = note;
                    var boxedSlots = await (
                        from c in db.CrabUnits.AsNoTracking()
                        join a in db.BoxAssignments.AsNoTracking() on c.CrabUnitId equals a.CrabUnitId
                        join s in db.PhysicalSlots.AsNoTracking() on a.SlotId equals s.SlotId
                        where c.GoodsReceiptId == receipt.SupplyRecordId && a.LeftAt == null
                        select new { s.SlotId, s.SlotCode }
                    ).Distinct().ToListAsync(ct);

                    if (req.SlotCodes is { Count: > 0 })
                    {
                        var wanted = req.SlotCodes.Select(x => x.Trim()).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        boxedSlots = boxedSlots.Where(s => wanted.Contains(s.SlotCode)).ToList();
                        if (boxedSlots.Count == 0)
                            throw new BusinessRuleException("holding.slot_not_found", "Không tìm thấy hộp thuộc phiếu nhận này để yêu cầu chụp lại.");
                    }

                    receipt.RemoteFlagCrabIds = boxedSlots.Count > 0 ? string.Join(",", boxedSlots.Select(s => s.SlotCode)) : null;

                    var captureHours = await parameters.GetIntAsync(ParamKeys.CaptureRequestHours, null, ct);
                    foreach (var target in boxedSlots)
                    {
                        if (!await db.CaptureRequests.AnyAsync(r => r.SlotId == target.SlotId && r.Status == "Open", ct))
                        {
                            db.CaptureRequests.Add(new CaptureRequest
                            {
                                BatchId = batch.BatchId, SlotId = target.SlotId, RequestedAt = now, DueAt = now.AddHours(captureHours), Status = "Open", CreatedAt = now,
                            });
                        }
                    }
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "remote_request_retake", null,
                        new { receipt.ReceiptNo, note, slots = boxedSlots.Select(s => s.SlotCode).ToArray() }, ct);
                    alertBatchId = batch.BatchId;
                    alertMessage = $"Kiểm từ xa phiếu {receipt.ReceiptNo} cần chụp lại: {note}";
                    break;
                }
                case "RequireOnSite":
                {
                    receipt.Status = "Flagged";
                    receipt.RemoteFlagReason = "OnSiteRequired";
                    receipt.RemoteFlagAt = now;
                    receipt.RemoteSubmissionVersion++;
                    receipt.RemoteReviewNote = note;
                    var (visit, visitCreated) = await qc.AssignWithStatusAsync(QcAssignmentKinds.SiteVisit, batch.BatchId, "GoodsReceipt", receipt.SupplyRecordId, null, ct);
                    visit.SchedulePurpose = "RemoteVerify";
                    visit.LinkedReceiptId = receipt.SupplyRecordId;
                    receipt.RemoteFlagSiteVisitAssignmentId = visit.QcRecordId;
                    if (visitCreated)
                        siteVisitEmail = (visit.QcUserId, batch.BatchCode, $"Kiểm tra thực địa phiếu {receipt.ReceiptNo} (Lô {batch.BatchCode})", note);
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "remote_require_onsite", null,
                        new { receipt.ReceiptNo, note, siteVisitAssignmentId = visit.QcRecordId }, ct);
                    alertBatchId = batch.BatchId;
                    alertMessage = $"Phiếu kiểm từ xa {receipt.ReceiptNo} yêu cầu kiểm tra thực địa: {note}";
                    break;
                }
                case "Reject":
                {
                    receipt.Status = "Cancelled";
                    receipt.CompletedAt = now;
                    receipt.RemoteReviewNote = note;
                    receipt.RemoteFlagReason = null;
                    receipt.RemoteFlagCrabIds = null;

                    var units = await db.CrabUnits
                        .Where(c => c.GoodsReceiptId == receipt.SupplyRecordId && (c.InventoryStatus == "PendingVerification" || c.InventoryStatus == "Dead"))
                        .ToListAsync(ct);
                    var pendingUnits = units.Where(c => c.InventoryStatus == "PendingVerification").ToList();
                    var unitIds = units.Select(u => u.CrabUnitId).ToList();
                    var openBoxes = unitIds.Count == 0 ? [] : await db.BoxAssignments
                        .Where(a => unitIds.Contains(a.CrabUnitId) && a.LeftAt == null)
                        .ToListAsync(ct);

                    var freedSlotIds = openBoxes.Select(a => a.SlotId).Distinct().ToList();
                    foreach (var box in openBoxes)
                    {
                        box.LeftAt = now;
                        box.LeaveReason = "Returned";
                    }
                    foreach (var unit in pendingUnits)
                    {
                        unit.InventoryStatus = "Returned";
                        unit.UpdatedAt = now;
                        db.InventoryEvents.Add(new InventoryEvent
                        {
                            CrabUnitId = unit.CrabUnitId, BatchId = batch.BatchId, EventType = "Returned", OccurredAt = now,
                            Reason = $"Từ chối kiểm đầu vào từ xa phiếu {receipt.ReceiptNo}: {note}", Source = "Qc",
                            SiteId = receipt.SiteId, ActorId = me.UserId, CreatedAt = now,
                        });
                    }
                    await db.SaveChangesAsync(ct);

                    foreach (var slotId in freedSlotIds)
                    {
                        if (!await db.BoxAssignments.AnyAsync(a => a.SlotId == slotId && a.LeftAt == null, ct))
                        {
                            var slot = await db.PhysicalSlots.SingleAsync(s => s.SlotId == slotId, ct);
                            slot.Status = "Available";
                            slot.UpdatedAt = now;
                            var alloc = await db.SlotAllocations.SingleOrDefaultAsync(a => a.SlotId == slotId && a.BatchId == batch.BatchId && a.ReleasedAt == null, ct);
                            if (alloc is not null) alloc.ReleasedAt = now;
                        }
                    }

                    if (freedSlotIds.Count > 0)
                    {
                        var openCaptures = await db.CaptureRequests
                            .Where(r => r.BatchId == batch.BatchId && freedSlotIds.Contains(r.SlotId) && r.Status == "Open")
                            .ToListAsync(ct);
                        foreach (var cr in openCaptures)
                            cr.Status = "Cancelled";
                    }

                    if (receipt.RemoteFlagSiteVisitAssignmentId is { } svId)
                    {
                        var svAssign = await db.QcAssignments.SingleOrDefaultAsync(a => a.QcRecordId == svId && a.Status == "Assigned", ct);
                        if (svAssign is not null)
                        {
                            svAssign.Status = "Cancelled";
                            svAssign.CompletedAt = now;
                            svAssign.ChangeReason = $"Phiếu kiểm từ xa {receipt.ReceiptNo} đã bị từ chối";
                        }
                    }

                    receipt.RejectedCount += receipt.AcceptedCount;
                    receipt.AcceptedCount = 0;
                    receipt.AcceptedWeightG = 0;
                    receipt.AcceptedWeightExactG = 0m;
                    await db.SaveChangesAsync(ct);
                    await HoldingStartPolicy.ReconcileAfterProvisionalRejectAsync(db, batch, now, ct);

                    var accepted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                        db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId)).SumAsync(r => r.AcceptedCount, ct);
                    po.Status = accepted >= po.Quantity ? "Received" : accepted > 0 ? "PartiallyReceived" : "Ordered";
                    if (batch.IsSingleSupplierV2() && (po.ShortageIncidentStatus == "WithinWindow" || po.ShortageIncidentStatus == "AdminLateApproved")
                        && ResolveEffectiveReplacementDueAt(po) is { } rDue && now > rDue && accepted < po.Quantity)
                        po.ShortageIncidentStatus = "Overdue";
                    po.UpdatedAt = now;
                    await db.SaveChangesAsync(ct);
                    await qc.CompleteAsync(QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
                    await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "remote_reject", null, new { receipt.ReceiptNo, note }, ct);
                    alertBatchId = batch.BatchId;
                    alertMessage = $"Phiếu kiểm đầu vào từ xa {receipt.ReceiptNo} bị từ chối: {note}";
                    break;
                }
            }
        }, ct, IsolationLevel.Serializable);

        if (alertBatchId is { } abid && alertMessage is not null)
            await alerts.RaiseAsync(abid, AlertType.EvidenceFlag, AlertSeverity.High, alertMessage[..Math.Min(300, alertMessage.Length)], TimeSpan.FromHours(4), ct);
        if (siteVisitEmail is { } sve && emailNotifier is not null)
            await emailNotifier.NotifyQcAssignedAsync(sve.QcUserId, QcAssignmentKinds.SiteVisit, sve.BatchCode, sve.Summary, sve.Detail, ct);
        if (completedEmail is { } ce && emailNotifier is not null)
            await emailNotifier.NotifyIncomingInspectionCompletedAsync(ce.OperatorId, ce.BatchCode, ce.ReceiptNo, ce.Accepted, ce.Rejected, ce.WeightG, ct);
        await NotifyGradingQcAsync(ct);

        return await ReceiptAsync(receiptNo, ct);
    }

    public async Task<EvidenceImageContent> OpenReceiptEvidenceAsync(string receiptNo, long evidenceId, CancellationToken ct)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.ReceiptNo == receiptNo, ct)
                      ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == receipt.BatchId, ct);
        await RequireReceiptViewerAsync(batch, ct);

        var row = await db.Evidences.AsNoTracking().SingleOrDefaultAsync(e => e.EvidenceRecordId == evidenceId && e.BatchId == receipt.BatchId, ct)
                  ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh của phiếu nhận hàng.");
        return await evidenceImages.OpenAsync(row.FileUri, row.MediaType, ct);
    }

    public async Task<IReadOnlyList<GoodsReceiptResponse>> PendingRemoteReceiptsAsync(CancellationToken ct)
    {
        var isAdmin = me.IsInRole(Roles.PlatformAdmin);
        var isQc = me.IsInRole(Roles.QcInspector);
        var isReviewer = await IsActiveReviewerAsync(ct);
        if (!isAdmin && !isQc && !isReviewer)
            throw new ForbiddenException("sourcing.reviewer_required", "Chỉ Nhân viên kiểm phẩm, Kiểm định viên hoặc Admin mới xem hàng đợi kiểm từ xa.");

        var query = db.GoodsReceipts.AsNoTracking()
            .Where(r => r.InspectionMode == "Remote" && (r.Status == "PendingVerification" || r.Status == "Flagged"));

        if (!isAdmin)
        {
            if (isQc && !isReviewer)
                query = query.Where(r => r.QcUserId == me.UserId);
            else if (isReviewer && !isQc)
            {
                query = query.Where(r =>
                    !db.CapitalShares.Any(s => s.BatchId == r.BatchId && s.InvestorId == me.UserId) &&
                    !db.Contributions.Any(c => c.BatchId == r.BatchId && c.InvestorId == me.UserId && (c.Status == "Confirmed" || c.ConfirmedAt != null)));
            }
        }

        var nos = await query.OrderBy(r => r.RemoteReviewDueAt ?? r.CreatedAt).Select(r => r.ReceiptNo).ToListAsync(ct);
        var list = new List<GoodsReceiptResponse>(nos.Count);
        foreach (var no in nos) list.Add(await ReceiptAsync(no, ct));
        return list;
    }

    private async Task RequireReceiptViewerAsync(Batch batch, CancellationToken ct)
    {
        if (me.IsInRole(Roles.PlatformAdmin) || me.IsInRole(Roles.QcInspector)) return;
        if (me.OperatorId == batch.OperatorId || await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId, ct)) return;
        if (await IsActiveReviewerAsync(ct) && !await HasReviewerConflictAsync(batch.BatchId, batch.OperatorId, ct)) return;
        throw new ForbiddenException("batch.not_operator", "Bạn không có quyền xem phiếu nhận hàng này.");
    }

    private async Task RequireRemoteReviewerAsync(GoodsReceipt receipt, Batch batch, CancellationToken ct)
    {
        if (me.IsInRole(Roles.QcInspector))
        {
            var assigned = await db.QcAssignments.AsNoTracking().AnyAsync(a =>
                a.AssignmentKind == QcAssignmentKinds.IncomingInspection && a.TargetType == "GoodsReceipt"
                && a.TargetId == receipt.SupplyRecordId && a.Status == "Assigned" && a.QcUserId == me.UserId, ct);
            if (assigned) return;
        }
        if (await IsActiveReviewerAsync(ct))
        {
            if (await HasReviewerConflictAsync(batch.BatchId, batch.OperatorId, ct))
                throw new ForbiddenException("evidence.reviewer_conflict", "Không được duyệt kiểm từ xa cho Lô mà bạn có quyền lợi liên quan.");
            return;
        }
        throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công duyệt phiếu kiểm đầu vào từ xa này (BR-017).");
    }

    private Task<bool> IsActiveReviewerAsync(CancellationToken ct)
        => !me.IsInRole(Roles.EvidenceReviewer)
            ? Task.FromResult(false)
            : db.AppUsers.AnyAsync(u => u.UserId == me.UserId && u.Status == "Active"
                && u.AppUserRoles.Any(r => r.RoleCode == Roles.EvidenceReviewer), ct);

    private async Task<bool> HasReviewerConflictAsync(long batchId, long operatorId, CancellationToken ct)
        => await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == operatorId, ct)
           || await db.CapitalShares.AnyAsync(s => s.BatchId == batchId && s.InvestorId == me.UserId, ct)
           || await db.Contributions.AnyAsync(c => c.BatchId == batchId && c.InvestorId == me.UserId && (c.Status == "Confirmed" || c.ConfirmedAt != null), ct);
}
