using System.Data;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Evidence;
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
            var batch = await db.Batches.SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (receipt.InspectionMode != "Remote")
                throw new BusinessRuleException("sourcing.remote_mode_required", "Chỉ phiếu kiểm từ xa mới hỗ trợ người nuôi tự nhập.");
            if (receipt.Status is not ("Inspecting" or "Flagged"))
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã gửi duyệt hoặc đã đóng.");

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
                if (now - intakeEvidence.ReceivedAt > RemotePhotoFreshness)
                    throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy chụp lại.");
                if (await db.QcInspections.AnyAsync(i => i.IntakeEvidenceId == intakeEvidenceId, ct))
                    throw new ConflictException("sourcing.remote_photo_reused", "Ảnh này đã dùng cho một con cua khác.");
            }

            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);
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
                    intakeEvidence.CrabUnitId = unit.CrabUnitId;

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
            var stockedCount = await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.Reason == "Stock", ct);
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
            if (now - e.ReceivedAt > RemotePhotoFreshness)
                throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy chụp lại.");
            e.CrabUnitId = crab.CrabUnitId;
            e.EvidenceKind = reason == "Stock" ? "Stocking" : "Restock";
            boxEvidenceId = e.EvidenceRecordId;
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
            if (now - img.ReceivedAt > RemotePhotoFreshness)
                throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy quét lại.");
            var kind = reason == "Stock" ? "Stocking" : "Restock";
            var ev = new Infrastructure.Persistence.Entities.Evidence
            {
                BatchId = batch.BatchId, SlotId = slot.SlotId, CrabUnitId = crab.CrabUnitId,
                MediaType = "Photo", Source = "FarmApi", EvidenceKind = kind, FileUri = img.FileUri, Sha256 = img.Sha256,
                CapturedAt = img.CapturedAt, ReceivedAt = img.ReceivedAt,
                RiskScore = img.CrabDetected == false ? Math.Round((img.DetectionConfidence ?? 0) * 15m, 2) : 0m,
                ReviewStatus = img.CrabDetected == false && Math.Round((img.DetectionConfidence ?? 0) * 15m, 2) >= 20 ? "Watch" : "Accepted",
                CreatedAt = now,
            };
            db.Evidences.Add(ev);
            await db.SaveChangesAsync(ct);
            img.BatchId = batch.BatchId;
            img.CrabUnitId = crab.CrabUnitId;
            boxEvidenceId = ev.EvidenceRecordId;
        }

        db.BoxAssignments.Add(new BoxAssignment
        {
            CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, SlotId = slot.SlotId, AssignedAt = now,
            Reason = reason, EvidenceId = boxEvidenceId, ActorId = me.UserId, CreatedAt = now,
        });
        db.InventoryEvents.Add(new InventoryEvent
        {
            CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, EventType = "Boxed", OccurredAt = now, Source = "App",
            SlotId = slot.SlotId, EvidenceId = boxEvidenceId,
            Reason = replaced is null ? $"Thả tạm vào hộp {slot.SlotCode} (chờ QC duyệt)" : $"Thả bù tạm thay {replaced.CrabCode} ở hộp {slot.SlotCode}",
            ActorId = me.UserId, CreatedAt = now,
        });

        if (!await db.HoldingOperations.AnyAsync(h => h.BatchId == batch.BatchId, ct))
        {
            db.HoldingOperations.Add(new HoldingOperation
            {
                HoldingCode = Codes.New("HO", 10), BatchId = batch.BatchId, Method = "Nuôi từng con trong hộp RAS", StockedAt = now,
                ExpectedEndDate = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(batch.CycleDays),
                ResponsibleUserId = me.UserId, Status = "Active", CreatedAt = now,
            });
            batch.Status = "InProduction";
            batch.StockedAt = now;
            batch.UpdatedAt = now;
            await audit.WriteAsync("batch", batch.BatchId, "start_holding", new { status = "Sourcing" }, new { batch.Status, stockedAt = now }, ct);
        }

        return (slot.SlotCode, boxEvidenceId);
    }

    public async Task<GoodsReceiptResponse> SubmitRemoteReceiptAsync(string receiptNo, CancellationToken ct)
    {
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
            if (receipt.AcceptedCount + receipt.RejectedCount == 0)
                throw new BusinessRuleException("sourcing.receipt_empty", "Chưa ghi nhận con cua nào để gửi QC duyệt.");

            var now = clock.GetUtcNow();
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);
            if (batch.IsSingleSupplierV2() && receipt.IsReplacementDelivery)
            {
                if (receipt.VerifiedDeliveredAt is null && po.ReplacementDueAt is { } repDue && now > repDue && po.ShortageIncidentStatus != "AdminLateApproved")
                    throw new BusinessRuleException("sourcing.replacement_overdue",
                        $"Đã quá hạn giao bù ({repDue.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm}); hộ nuôi không thể tự gửi bổ sung, vui lòng liên hệ Admin xử lý.");
                receipt.VerifiedDeliveredAt ??= now;
                receipt.DeliveryTimeliness = po.ReplacementDueAt is null || receipt.VerifiedDeliveredAt <= po.ReplacementDueAt
                    ? "OnTime"
                    : "AdminLateApproved";
            }
            var at = batch.FundingOpenAt ?? batch.ApprovedAt ?? batch.CreatedAt;
            var slaHours = await parameters.GetIntAsync(ParamKeys.RemoteIntakeSlaHours, at, ct);
            var previousStatus = receipt.Status;
            receipt.Status = "PendingVerification";
            receipt.RemoteSubmittedAt ??= now;
            receipt.RemoteReviewDueAt = now.AddHours(slaHours);

            var (assignment, _) = await qc.AssignWithStatusAsync(QcAssignmentKinds.IncomingInspection, batch.BatchId, "GoodsReceipt", receipt.SupplyRecordId, null, ct);
            receipt.QcUserId ??= assignment.QcUserId;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "submit_remote", new { status = previousStatus },
                new { receipt.Status, receipt.AcceptedCount, receipt.RejectedCount, receipt.RemoteSubmittedAt, receipt.RemoteReviewDueAt }, ct);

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

            var batch = await db.Batches.SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            await RequireRemoteReviewerAsync(receipt, batch, ct);

            var now = clock.GetUtcNow();
            var note = req.Note?.Trim();
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);

            switch (req.Decision)
            {
                case "Approve":
                {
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
                    receipt.RemoteReviewNote = note;
                    await db.SaveChangesAsync(ct);
                    if (batch.HasHolding)
                    {
                        var (visit, visitCreated) = await qc.AssignWithStatusAsync(QcAssignmentKinds.SiteVisit, batch.BatchId, "Batch", batch.BatchId, null, ct);
                        if (visitCreated)
                            siteVisitEmail = (visit.QcUserId, batch.BatchCode, $"Kiểm tra thực địa Lô {batch.BatchCode} (phiếu {receipt.ReceiptNo})", note);
                    }
                    await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "remote_require_onsite", null, new { receipt.ReceiptNo, note }, ct);
                    alertBatchId = batch.BatchId;
                    alertMessage = $"Phiếu kiểm từ xa {receipt.ReceiptNo} yêu cầu kiểm tra thực địa: {note}";
                    break;
                }
                case "Reject":
                {
                    receipt.Status = "Cancelled";
                    receipt.CompletedAt = now;
                    receipt.RemoteReviewNote = note;

                    var units = await db.CrabUnits.Where(c => c.GoodsReceiptId == receipt.SupplyRecordId && c.InventoryStatus == "PendingVerification").ToListAsync(ct);
                    var unitIds = units.Select(u => u.CrabUnitId).ToList();
                    var openBoxes = unitIds.Count == 0 ? [] : await db.BoxAssignments
                        .Where(a => unitIds.Contains(a.CrabUnitId) && a.LeftAt == null)
                        .ToListAsync(ct);

                    var freedSlotIds = openBoxes.Select(a => a.SlotId).Distinct().ToList();
                    foreach (var box in openBoxes)
                    {
                        box.LeftAt = now;
                        box.LeaveReason = "Destroyed";
                    }
                    foreach (var unit in units)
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

                    receipt.RejectedCount += receipt.AcceptedCount;
                    receipt.AcceptedCount = 0;
                    receipt.AcceptedWeightG = 0;
                    receipt.AcceptedWeightExactG = 0m;
                    await db.SaveChangesAsync(ct);

                    var accepted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                        db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId)).SumAsync(r => r.AcceptedCount, ct);
                    po.Status = accepted >= po.Quantity ? "Received" : accepted > 0 ? "PartiallyReceived" : "Ordered";
                    if (batch.IsSingleSupplierV2() && po.ShortageIncidentStatus == "WithinWindow" && po.ReplacementDueAt is { } rDue && now > rDue && accepted < po.Quantity)
                        po.ShortageIncidentStatus = "Overdue";
                    po.UpdatedAt = now;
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
