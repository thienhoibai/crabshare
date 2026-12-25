using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Holding;

public sealed class BoxRequest
{
    [Required, StringLength(12)] public string CrabCode { get; set; } = "";
    [Required, StringLength(30)] public string SlotCode { get; set; } = "";
    /// <summary>Ảnh hộp đã có cua, chụp trong ứng dụng (BR-108, BR-127). Cho phép bỏ trống khi thả nhanh trên sơ đồ.</summary>
    [Range(1, long.MaxValue)] public long? EvidenceId { get; set; }
    /// <summary>Ảnh hộp do camera thiết bị của trại vừa chụp, dùng thay cho ảnh chụp tay (BR-130).</summary>
    [Range(1, long.MaxValue)] public long? DeviceImageId { get; set; }
    /// <summary>Thả bù: mã con đã chết trong hộp này (BR-107).</summary>
    [StringLength(12)] public string? ReplacesCrabCode { get; set; }
}

public sealed class MoveRequest
{
    [Required, StringLength(30)] public string SlotCode { get; set; } = "";
    public long? EvidenceId { get; set; }
    [StringLength(300)] public string? Reason { get; set; }
}

public sealed class CrabEventRequest
{
    /// <summary>Died, Molted, AbnormalFeeding, Inspected.</summary>
    [Required, RegularExpression("^(Died|Molted|AbnormalFeeding|Inspected)$")] public string EventType { get; set; } = "";
    /// <summary>Bắt buộc với sự kiện chết (BR-127).</summary>
    public long? EvidenceId { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    public DateTimeOffset? OccurredAt { get; set; }
}

public sealed class ConfirmStockingPhotoRequest
{
    [Range(1, long.MaxValue)] public long? EvidenceId { get; set; }
    [Range(1, long.MaxValue)] public long? DeviceImageId { get; set; }
    [StringLength(300)] public string? Reason { get; set; }
}

public sealed record InventoryEventResponse(string EventType, DateTimeOffset OccurredAt, string? SlotCode, decimal? WeightG, string? Reason, string Source, long? EvidenceId);
public sealed record BoxHistoryResponse(string SlotCode, DateTimeOffset AssignedAt, DateTimeOffset? LeftAt, string Reason, string? LeaveReason, long? EvidenceId);
public sealed record CrabUnitResponse(string CrabCode, string BatchCode, string? LotCode, string? OriginRegion, DateOnly? HarvestedOn, string Species, string Sex,
    string Maturity, decimal? ReceivedWeightG, string Condition, string InventoryStatus, string? CurrentSlotCode, string? ReplacesCrabCode,
    DateTimeOffset ReceivedAt, IReadOnlyList<BoxHistoryResponse> Boxes, IReadOnlyList<InventoryEventResponse> Events,
    string? GradeAiTag = null, string? GradeAiPrefix = null, string? SupplierName = null, bool OriginNeedsReview = false, string? PendingCheck = null);
public sealed record BoxStateResponse(string SlotCode, string SlotStatus, short? RackNo, short? TierNo, short? ColumnNo, string? CrabCode, string? CrabCondition,
    DateTimeOffset? AssignedAt, string? RowCode = null, long? EvidenceId = null, string? CrabStatus = null, string? PendingCheck = null);
public sealed record HoldingResponse(string HoldingCode, string BatchCode, string Method, DateTimeOffset StockedAt, DateOnly ExpectedEndDate,
    DateTimeOffset? ActualEndAt, string Status, int Boxed, int Dead, int Restocked, int MaxRestock, int Received, bool AllowRestock = true);

/// <summary>
/// WF-05 lưu nuôi (BR-104…111, 120–122, 127–128): đợt lưu nuôi, xếp hộp kèm ảnh thả cua, thả bù trong dự phòng hao hụt,
/// chuyển hộp giữ nguyên con cua, sự kiện tồn không sửa được, cảnh báo chết hàng loạt.
/// </summary>
public sealed class HoldingService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    SourcingService sourcing, PlatformParameters parameters, IAlertRaiser alerts, AllocationService allocations,
    MortalityVoteService mortality, ILogger<HoldingService> logger, CrabShare.Api.Features.Grading.GradingService grading, HarvestOutbox outbox)
{
    private static readonly TimeSpan PhotoFreshness = TimeSpan.FromHours(6);

    public async Task<CrabUnitResponse> BoxAsync(string code, BoxRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        long boxedBatchId = 0;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await access.OperateAsync(code, ct, lockRow: true);
            boxedBatchId = batch.BatchId;
            if (!batch.HasHolding)
                throw new BusinessRuleException("holding.not_holding_batch", "Lô không lưu nuôi thì không xếp hộp (BR-105).");
            if (batch.Status is not ("Sourcing" or "InProduction"))
                throw new BusinessRuleException("holding.batch_status", "Chỉ xếp hộp khi Lô đang nhận cua hoặc đang nuôi.");
            var crab = await UnitAsync(req.CrabCode, batch.BatchId, ct);
            if (crab.InventoryStatus is not ("Received" or "PendingVerification"))
                throw new BusinessRuleException("holding.crab_not_received", "Chỉ xếp hộp con cua vừa nhận, chưa ở hộp nào (BR-106).");
            if (await db.BoxAssignments.AnyAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null, ct))
                throw new BusinessRuleException("holding.crab_already_boxed", "Con cua đã được xếp vào hộp.");
            var slot = await SlotAsync(batch, req.SlotCode, ct);
            if (req.EvidenceId is not null && req.DeviceImageId is not null)
                throw new BusinessRuleException("holding.photo_ambiguous", "Chỉ chọn một nguồn ảnh bằng chứng cho mỗi lần xếp hộp.");
            var now = clock.GetUtcNow();
            if (req.EvidenceId is { } evidenceId)
                await RequireUnusedEvidenceAsync(evidenceId, batch.BatchId, slot.SlotId, crab.CrabUnitId,
                    ["Stocking", "Restock"], "thả cua", crab.ReceivedAt.AddMinutes(-5), now, ct);
            string reason;
            CrabUnit? replaced = null;
            if (req.ReplacesCrabCode is { } dead)
            {
                if (batch.IsCreditA1())
                    throw new BusinessRuleException("holding.restock_disabled", "Lô P nuôi hộp RAS mới không hỗ trợ thả bù thay con chết; con chết giảm số sống thực tế.");
                // BR-107, BR-120, BR-121: thả bù vào hộp có cua chết, trong số con thả bù tối đa và trước hạn thả bù.
                replaced = await UnitAsync(dead, batch.BatchId, ct);
                var lastBox = await db.BoxAssignments.Where(a => a.CrabUnitId == replaced.CrabUnitId).OrderByDescending(a => a.AssignedAt).FirstOrDefaultAsync(ct);
                if (replaced.InventoryStatus != "Dead" || lastBox?.SlotId != slot.SlotId)
                    throw new BusinessRuleException("holding.restock_invalid", "Thả bù phải thay đúng con đã chết trong hộp này (BR-107).");
                if (await db.CrabUnits.AnyAsync(c => c.ReplacesCrabUnitId == replaced.CrabUnitId, ct))
                    throw new ConflictException("holding.already_restocked", "Con cua chết này đã được thả bù.");
                if (batch.StockedAt is { } stocked && now > stocked.AddDays(batch.RestockCutoffDays))
                    throw new BusinessRuleException("holding.restock_cutoff", $"Đã quá hạn thả bù {batch.RestockCutoffDays} ngày kể từ ngày thả.");
                var restocked = await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.Reason == "Restock" && a.LeaveReason != "Returned", ct);
                if (restocked >= await sourcing.MaxRestockAsync(batch, ct))
                    throw new BusinessRuleException("holding.restock_reserve_exhausted", "Đã dùng hết dự phòng hao hụt, không thả bù nữa (BR-120, BR-121).");
                crab.ReplacesCrabUnitId = replaced.CrabUnitId;
                reason = "Restock";
            }
            else
            {
                var stockedCount = await (
                    from a in db.BoxAssignments
                    join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                    where a.BatchId == batch.BatchId
                        && a.Reason == "Stock"
                        && a.LeaveReason != "Returned"
                        && c.InventoryStatus != "Returned"
                    select a.CrabUnitId
                ).Distinct().CountAsync(ct);
                if (stockedCount >= (batch.FundedQuantity ?? batch.SeedQuantity))
                    throw new BusinessRuleException("holding.exceeds_funded", "Tổng số con thả ban đầu không vượt số con được cấp vốn (BR-106).");
                reason = "Stock";
            }
            await AllocateSlotAsync(batch, slot, now, ct);
            long? boxEvidenceId = req.EvidenceId;
            if (req.DeviceImageId is { } deviceImageId)
                boxEvidenceId = await ResolveDeviceBoxPhotoAsync(deviceImageId, batch, slot, crab, reason, now, ct);
            var boxAssignment = new BoxAssignment
            {
                CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, SlotId = slot.SlotId, AssignedAt = now, Reason = reason,
                EvidenceId = boxEvidenceId, ActorId = me.UserId, CreatedAt = now,
            };
            db.BoxAssignments.Add(boxAssignment);
            if (crab.InventoryStatus != "PendingVerification")
                crab.InventoryStatus = "Holding";
            crab.UpdatedAt = now;
            db.InventoryEvents.Add(Event(crab, "Boxed", now, slot.SlotId, boxEvidenceId,
                replaced is null ? $"Thả vào hộp {slot.SlotCode}" : $"Thả bù thay {replaced.CrabCode} ở hộp {slot.SlotCode}"));
            // BR-104, BR-105, BR-109: thả con đầu tiên mở đợt lưu nuôi (Reason = Stock), Lô chuyển InProduction, T0 là ngày giờ đó.
            if (reason == "Stock")
            {
                var (startedHolding, beforeStocked, beforeStatus) = await HoldingStartPolicy.EnsureStartedOnStockBoxAsync(db, batch, now, me.UserId, ct);
                if (startedHolding)
                    await audit.WriteAsync("batch", batch.BatchId, "start_holding",
                        new { status = beforeStatus, stockedAt = beforeStocked },
                        new { batch.Status, stockedAt = batch.StockedAt }, ct);
            }
            await db.SaveChangesAsync(ct);
            if (boxEvidenceId is { } linkedEvId)
            {
                await db.Evidences.Where(e => e.EvidenceRecordId == linkedEvId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(e => e.CrabUnitId, crab.CrabUnitId)
                        .SetProperty(e => e.BoxAssignmentId, boxAssignment.InventoryRecordId)
                        .SetProperty(e => e.EvidenceKind, reason == "Stock" ? "Stocking" : "Restock"), ct);
            }
            await audit.WriteAsync("box_assignment", crab.CrabUnitId, reason.ToLowerInvariant(), null,
                new { crab.CrabCode, slot.SlotCode, evidenceId = boxEvidenceId, req.DeviceImageId, replaces = replaced?.CrabCode }, ct);
        }, ct, IsolationLevel.Serializable);
        // Con cuối vào hộp là lúc nhận cua có thể đã xong: chốt mẫu số và đánh giá những con đã chết trước đó.
        if (!await db.CrabUnits.AnyAsync(c => c.BatchId == boxedBatchId && c.InventoryStatus == "Received", ct))
            await EvaluateSurvivalAsync(boxedBatchId, ct);
        return await CrabAsync(req.CrabCode, ct);
    }

    public async Task<CrabUnitResponse> ConfirmStockingPhotoAsync(string crabCode, ConfirmStockingPhotoRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if ((req.EvidenceId is null) == (req.DeviceImageId is null))
            throw new BusinessRuleException("holding.photo_ambiguous", "Chọn đúng một ảnh bằng chứng hoặc ảnh camera dàn để xác nhận thả hộp.");
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var crab = await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == crabCode.Trim().ToUpperInvariant(), ct)
                       ?? throw new NotFoundException("holding.crab_not_found", "Không tìm thấy con cua.");
            var batch = await access.OperateAsync((await db.Batches.Where(b => b.BatchId == crab.BatchId).Select(b => b.BatchCode).SingleAsync(ct)), ct, lockRow: true);
            if (crab.InventoryStatus is "Dead" or "Destroyed" or "Returned" or "PendingVerification" or "Lost")
                throw new BusinessRuleException("holding.crab_not_confirmable", "Chỉ xác nhận ảnh thả cho con cua đã nghiệm thu hợp lệ.");
            var box = await db.BoxAssignments.SingleOrDefaultAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null, ct)
                      ?? throw new BusinessRuleException("holding.crab_not_in_box", "Con cua chưa ở trong hộp nào.");
            if (box.Reason is not ("Stock" or "Restock"))
                throw new BusinessRuleException("holding.stocking_photo_wrong_reason", "Chỉ xác nhận ảnh thả cho lượt xếp hộp ban đầu hoặc thả bù.");

            var now = clock.GetUtcNow();
            long confirmedEvidenceId;
            if (req.EvidenceId is { } evId)
            {
                if (box.EvidenceId == evId) return;
                if (box.EvidenceId is not null)
                    throw new ConflictException("holding.stocking_photo_already_confirmed", "Lượt thả hộp này đã có ảnh thả được xác nhận.");
                await RequireUnusedEvidenceAsync(evId, batch.BatchId, box.SlotId, crab.CrabUnitId,
                    ["Stocking", "Restock"], "thả cua", box.AssignedAt, now, ct, maxCapturedAt: box.LeftAt, allowUnknownWithReason: req.Reason);
                confirmedEvidenceId = evId;
            }
            else
            {
                var devImgId = req.DeviceImageId!.Value;
                var slot = await db.PhysicalSlots.SingleAsync(s => s.SlotId == box.SlotId, ct);
                confirmedEvidenceId = await ResolveDeviceBoxPhotoAsync(devImgId, batch, slot, crab, box.Reason, now, ct,
                    requireDuringBox: box, manualReason: req.Reason);
                if (box.EvidenceId == confirmedEvidenceId) return;
                if (box.EvidenceId is not null)
                    throw new ConflictException("holding.stocking_photo_already_confirmed", "Lượt thả hộp này đã có ảnh thả được xác nhận.");
            }

            box.EvidenceId = confirmedEvidenceId;
            await db.Evidences.Where(e => e.EvidenceRecordId == confirmedEvidenceId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.CrabUnitId, crab.CrabUnitId)
                    .SetProperty(e => e.BoxAssignmentId, box.InventoryRecordId)
                    .SetProperty(e => e.EvidenceKind, box.Reason == "Stock" ? "Stocking" : "Restock"), ct);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("box_assignment", box.InventoryRecordId, "confirm_stocking_photo", null,
                new { crab.CrabCode, evidenceId = confirmedEvidenceId, req.DeviceImageId, reason = req.Reason?.Trim() }, now, ct);
        }, ct, IsolationLevel.Serializable);
        return await CrabAsync(crabCode.Trim().ToUpperInvariant(), ct);
    }

    public async Task<CrabUnitResponse> MoveAsync(string crabCode, MoveRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var crab = await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == crabCode, ct)
                       ?? throw new NotFoundException("holding.crab_not_found", "Không tìm thấy con cua.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == crab.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            // Quyết định 4A: cua đã phân hạng còn ở trại vẫn nằm trong hộp nên vẫn chuyển hộp được.
            var kept = BoxLinks.KeptAfterGrading(batch) && crab.InventoryStatus is "Graded" or "Allocated";
            if (!kept && crab.InventoryStatus is not ("Holding" or "PendingVerification"))
                throw new BusinessRuleException("holding.crab_not_in_box", "Con cua không ở hộp nào.");
            await HarvestQcGate.RequireSettledAsync(db, crab.CrabUnitId, UnderVerification, ct);
            var current = await db.BoxAssignments.SingleOrDefaultAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null, ct);
            if (current is null)
            {
                // Cua đã rời hộp (khách trả lại, huỷ sau khi rời trại) không tự mở lại hộp cũ: nhận lại bằng một lần xếp hộp có ghi lý do.
                // Con chưa từng ở hộp (lô thanh lý sớm cân thẳng) không có gì để nhận lại, và lô đó không xếp hộp nữa.
                if (!kept || !await db.BoxAssignments.AnyAsync(a => a.CrabUnitId == crab.CrabUnitId, ct))
                    throw new BusinessRuleException("holding.crab_not_in_box", "Con cua không ở hộp nào.");
                if (batch.Status is not ("Harvesting" or "Selling" or "Liquidating"))
                    throw new BusinessRuleException("holding.batch_status", "Lô không còn trong giai đoạn thu hoạch hay giao bán.");
                if (string.IsNullOrWhiteSpace(req.Reason))
                    throw new BusinessRuleException("holding.rebox_reason_required", "Nhận lại cua vào hộp thì ghi lý do để truy vết.");
            }
            var slot = await SlotAsync(batch, req.SlotCode, ct);
            if (slot.SlotId == current?.SlotId) throw new BusinessRuleException("holding.same_box", "Con cua đã ở hộp này.");
            var now = clock.GetUtcNow();
            if (req.EvidenceId is { } moveEvId)
                await RequireUnusedEvidenceAsync(moveEvId, batch.BatchId, slot.SlotId, crab.CrabUnitId,
                    ["Stocking", "Restock", "CaptureResponse", "AlertCheck"], "chuyển hộp", null, now, ct);
            if (current is not null)
            {
                current.LeftAt = now;
                current.LeaveReason = "Moved";
                await db.SaveChangesAsync(ct);
            }
            await AllocateSlotAsync(batch, slot, now, ct);
            // BR-128: chuyển hộp giữ nguyên con cua; không chuyển cua giữa các Lô (hộp phải thuộc cùng hộ nuôi và Lô).
            var nextBox = new BoxAssignment
            {
                CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, SlotId = slot.SlotId, AssignedAt = now, Reason = "Move",
                EvidenceId = req.EvidenceId, ActorId = me.UserId, CreatedAt = now,
            };
            db.BoxAssignments.Add(nextBox);
            db.InventoryEvents.Add(Event(crab, current is null ? "Boxed" : "Moved", now, slot.SlotId, req.EvidenceId,
                req.Reason ?? $"Chuyển sang hộp {slot.SlotCode}"));
            await db.SaveChangesAsync(ct);
            if (current is null)
                await audit.WriteAsync("box_assignment", nextBox.InventoryRecordId, "rebox", null,
                    new { crab.CrabCode, slot.SlotCode, reason = req.Reason }, now, ct);
            if (req.EvidenceId is { } linkedMoveEv)
            {
                await db.Evidences.Where(e => e.EvidenceRecordId == linkedMoveEv)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(e => e.CrabUnitId, crab.CrabUnitId)
                        .SetProperty(e => e.BoxAssignmentId, nextBox.InventoryRecordId), ct);
            }
        }, ct, IsolationLevel.Serializable);
        return await CrabAsync(crabCode, ct);
    }

    /// <summary>
    /// Sự kiện của một con: chết (kèm ảnh hộp, BR-120, BR-127), lột xác, ăn khác thường, kiểm tra. Đang có buổi kiểm thu hoạch thì báo chết
    /// chỉ mở một báo cáo chờ người kiểm kết luận.
    /// </summary>
    public async Task<CrabUnitResponse> RecordAsync(string crabCode, CrabEventRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        long batchId = 0;
        var massMortalityCheck = false;
        var startedSelling = false;
        var notifyOperator = (OperatorId: 0L, BatchCode: "");
        await db.InTransactionAsync(async () =>
        {
            outbox.Clear();
            await audit.LockAsync(ct);
            var crab = await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == crabCode, ct)
                       ?? throw new NotFoundException("holding.crab_not_found", "Không tìm thấy con cua.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == crab.BatchId, ct);
            batchId = batch.BatchId;
            await access.RequireOperatorAsync(batch, ct);

            // Gửi lặp cùng ảnh sau rớt mạng cho sự kiện chết đã ghi nhận, hoặc báo cáo đã gửi người kiểm: trả về idempotent.
            if (req.EventType == "Died" && req.EvidenceId is { } retryEvidenceId &&
                (crab.InventoryStatus == "Dead" && await db.InventoryEvents.AsNoTracking().AnyAsync(e =>
                    e.CrabUnitId == crab.CrabUnitId && e.EventType == "Died" && e.EvidenceId == retryEvidenceId, ct) ||
                 await db.HarvestIncidents.AnyAsync(i => i.CrabUnitId == crab.CrabUnitId && i.Kind == HarvestIncidentKinds.DeathReport &&
                    i.EvidenceId == retryEvidenceId, ct)))
            {
                return;
            }

            if (crab.InventoryStatus is "Dead" or "Destroyed" or "Shipped" or "Delivered" or "Sold" or "Returned" or "Lost")
                throw new BusinessRuleException("holding.crab_closed", "Con cua đã ra khỏi tồn.");
            // Đang chờ kết luận thì không tự ghi gì; hộp trống được Admin chuyển sang chờ ghi chết mới được ghi cua chết.
            var verifying = await HarvestQcGate.UnderVerification(db).SingleOrDefaultAsync(i => i.CrabUnitId == crab.CrabUnitId, ct);
            if (verifying is not null && (verifying.Status != "AwaitingDeathRecord" || req.EventType != "Died"))
                throw new BusinessRuleException(UnderVerification, HarvestQcGate.PendingMessage(verifying.Kind));
            var now = clock.GetUtcNow();
            var box = await db.BoxAssignments.SingleOrDefaultAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null, ct);
            DateTimeOffset at;
            if (req.OccurredAt is { } t)
            {
                if (t > now)
                    throw new BusinessRuleException("holding.invalid_occurred_at", "Thời điểm xảy ra sự kiện không được nằm trong tương lai.");
                if (t < crab.ReceivedAt)
                    throw new BusinessRuleException("holding.invalid_occurred_at", "Thời điểm xảy ra sự kiện không được trước lúc nhận cua.");
                if (box is not null && t < box.AssignedAt)
                    throw new BusinessRuleException("holding.invalid_occurred_at", "Thời điểm xảy ra sự kiện không được trước lúc xếp con cua vào hộp.");
                at = t;
            }
            else
            {
                at = now;
            }

            if (req.EventType == "Died")
            {
                if (req.EvidenceId is not { } evidenceId)
                    throw new BusinessRuleException("holding.photo_required", "Sự kiện chết phải kèm ảnh chụp trực tiếp của hộp (BR-127).");
                await RequireUnusedMortalityEvidenceAsync(evidenceId, batch.BatchId, box?.SlotId, crab.CrabUnitId, now, ct);
                if (verifying is null && await HarvestQcGate.SessionOpenAsync(db, batch, ct))
                {
                    await ReportDeathAsync(batch, crab, box, evidenceId, at, req.Note, now, ct);
                    return;
                }
                await WriteDeathAsync(crab, box, evidenceId, at, req.Note, "App", now, ct);
                massMortalityCheck = true;
            }
            else
            {
                if (req.EventType == "Molted") crab.Condition = "Molting";
                crab.UpdatedAt = now;
                db.InventoryEvents.Add(Event(crab, req.EventType, at, box?.SlotId, req.EvidenceId, req.Note));
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("crab_unit", crab.CrabUnitId, req.EventType.ToLowerInvariant(), null, new { crab.CrabCode, req.EvidenceId, at, req.Note }, ct);
            }
            startedSelling = false;
            if (verifying is not null)
            {
                HarvestPlanner.Close(verifying, "Dead", me.UserId, verifying.ResolutionNote, null, now);
                await db.SaveChangesAsync(ct);
                startedSelling = await grading.EvaluateCompletionAsync(batch, now, ct);
                notifyOperator = (batch.OperatorId, batch.BatchCode);
            }
        }, ct, IsolationLevel.Serializable);
        await outbox.FlushAsync(ct);
        if (startedSelling) await grading.NotifyStartedSellingAsync(notifyOperator.OperatorId, notifyOperator.BatchCode, ct);
        if (massMortalityCheck)
        {
            await CheckMassMortalityAsync(batchId, ct);
            await EvaluateSurvivalAsync(batchId, ct);
        }
        return await CrabAsync(crabCode, ct);
    }

    /// <summary>Buổi kiểm thu hoạch đang diễn ra: chỉ mở báo cáo chờ người kiểm. Tồn, hộp và phân bổ giữ nguyên tới khi có kết luận.</summary>
    private async Task ReportDeathAsync(Batch batch, CrabUnit crab, BoxAssignment? box, long evidenceId, DateTimeOffset at, string? note,
        DateTimeOffset now, CancellationToken ct)
    {
        await TagMortalityPhotoAsync(evidenceId, crab, box, ct);
        var photo = await db.Evidences.Where(e => e.EvidenceRecordId == evidenceId).Select(e => e.FileUri).SingleAsync(ct);
        var inspector = await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct);
        var version = await db.HarvestVisits.Where(v => v.BatchId == batch.BatchId).Select(v => (int?)v.ScheduleVersion).SingleOrDefaultAsync(ct);
        var report = new HarvestIncident
        {
            BatchId = batch.BatchId, Kind = HarvestIncidentKinds.DeathReport, Status = "Open", Severity = "Normal", OpenedAt = now,
            AssignmentId = inspector?.QcRecordId, ScheduleVersion = version ?? 0, CrabUnitId = crab.CrabUnitId, BoxAssignmentId = box?.InventoryRecordId,
            ReportedBy = me.UserId, ReporterRole = "Farmer", Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), EvidenceId = evidenceId,
            OccurredAt = at, PhotoUri = photo, UpdatedAt = now,
            PhotoType = Path.GetExtension(photo).ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" },
        };
        db.HarvestIncidents.Add(report);
        await db.SaveChangesAsync(ct);
        if (inspector is not null)
            outbox.ToQc(inspector.QcUserId, batch.BatchCode, $"Người nuôi báo cua chết · Lô {batch.BatchCode}",
                $"Cua {crab.CrabCode} đang chờ bạn xác nhận. Các con khác vẫn cân bình thường.", $"harvest:death:{report.HarvestIncidentId}",
                EmailTone.Warning, mail: false);
        await audit.WriteAsync("harvest_incident", report.HarvestIncidentId, "report_death", null,
            new { batch.BatchCode, crab.CrabCode, evidenceId, at, report.Note }, ct);
    }

    /// <summary>
    /// Ghi một con chết: ra khỏi tồn, rời hộp, sự kiện Died kèm ảnh, nhả phân bổ. Gọi trong giao dịch đã khoá kiểm toán, sau khi đã kiểm ảnh.
    /// </summary>
    private async Task WriteDeathAsync(CrabUnit crab, BoxAssignment? box, long evidenceId, DateTimeOffset at, string? note, string source,
        DateTimeOffset now, CancellationToken ct)
    {
        crab.InventoryStatus = "Dead";
        crab.Condition = "Dead";
        crab.UpdatedAt = now;
        if (box is not null)
        {
            box.LeftAt = at;
            box.LeaveReason = "Died";
        }
        await TagMortalityPhotoAsync(evidenceId, crab, box, ct);
        var died = Event(crab, "Died", at, box?.SlotId, evidenceId, note);
        died.Source = source;
        db.InventoryEvents.Add(died);
        await db.SaveChangesAsync(ct);
        await allocations.OnDiedAsync(crab.CrabUnitId, ct);
        await audit.WriteAsync("crab_unit", crab.CrabUnitId, "died", null, new { crab.CrabCode, EvidenceId = evidenceId, at, Note = note }, ct);
    }

    private Task TagMortalityPhotoAsync(long evidenceId, CrabUnit crab, BoxAssignment? box, CancellationToken ct)
    {
        var boxId = box?.InventoryRecordId;
        return db.Evidences.Where(e => e.EvidenceRecordId == evidenceId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.CrabUnitId, crab.CrabUnitId)
                .SetProperty(e => e.EvidenceKind, "Mortality")
                .SetProperty(e => e.BoxAssignmentId, boxId), ct);
    }

    /// <summary>Lô vừa mở bán nhờ kết luận này hay không, và thư báo Lô hết cua sống nếu có. Gửi sau khi giao dịch đã ghi xong.</summary>
    internal sealed record ConfirmedDeath(bool StartedSelling, VoteNotice? Notice);

    /// <summary>
    /// Người kiểm xác nhận báo cáo cua chết: trừ tồn, đóng hộp, đóng kết quả phân hạng của con đó rồi xét hoàn tất Lô. Gọi trong giao dịch đã
    /// khoá kiểm toán và dòng Lô, sau khi đã đóng báo cáo.
    /// </summary>
    internal async Task<ConfirmedDeath> ConfirmDeathAsync(Batch batch, HarvestIncident report, DateTimeOffset now, CancellationToken ct)
    {
        var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == report.CrabUnitId, ct);
        if (crab.InventoryStatus is not ("Received" or "Holding" or "Graded" or "Allocated"))
            throw new ConflictException("harvest.crab_changed", "Trạng thái con cua đã đổi. Tải lại trang rồi đối chiếu trước khi kết luận.");
        var box = await db.BoxAssignments.SingleOrDefaultAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null, ct);
        await WriteDeathAsync(crab, box, report.EvidenceId!.Value, report.OccurredAt!.Value, report.Note, "Qc", now, ct);
        await grading.CloseForDeathAsync(batch, crab, report, now, ct);
        // Chết hết cua thì Lô dừng nuôi để đối soát (StockDepletion), không đóng như Lô bị người kiểm loại hết.
        var (_, notice) = await mortality.EvaluateLockedAsync(batch, now, ct);
        return new ConfirmedDeath(await grading.EvaluateCompletionAsync(batch, now, ct), notice);
    }

    /// <summary>
    /// Người kiểm bác báo cáo: con cua về bước cũ rồi xét hoàn tất Lô. Lúc chờ nó không được bù vào đơn nào, nên con đã duyệt mà chưa có đơn
    /// thì xét lại các đợt giao còn thiếu. Trả về Lô vừa mở bán hay không.
    /// </summary>
    internal async Task<bool> RefuseDeathAsync(Batch batch, HarvestIncident report, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.GradeDecisions.SingleOrDefaultAsync(d => d.CrabUnitId == report.CrabUnitId && d.IsCurrent && d.Status == "Approved" &&
                db.CrabUnits.Any(c => c.CrabUnitId == d.CrabUnitId && c.InventoryStatus == "Graded"), ct) is { } approved)
            await allocations.OnApprovedAsync(approved, ct);
        return await grading.EvaluateCompletionAsync(batch, now, ct);
    }

    /// <summary>Phần làm sau khi kết luận đã ghi xong: thư báo Lô hết cua sống và cảnh báo chết hàng loạt.</summary>
    internal async Task AfterConfirmedDeathAsync(long batchId, ConfirmedDeath death, CancellationToken ct)
    {
        await mortality.NotifyAsync(death.Notice, ct);
        await CheckMassMortalityAsync(batchId, ct);
    }

    /// <summary>WF3: đánh giá ngay sau khi đã ghi; lỗi ở đây không làm mất sự kiện, việc định kỳ sẽ đánh giá lại.</summary>
    private async Task EvaluateSurvivalAsync(long batchId, CancellationToken ct)
    {
        try
        {
            await mortality.EvaluateAsync(batchId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Đánh giá tỷ lệ sống của Lô {BatchId} lỗi.", batchId);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>BR-122: chết vượt số con còn thả bù được, hoặc vượt ngưỡng chết hàng loạt trong khung giờ, thì phát cảnh báo khẩn.</summary>
    private async Task CheckMassMortalityAsync(long batchId, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == batchId, ct);
        var now = clock.GetUtcNow();
        var hours = await parameters.GetIntAsync(ParamKeys.MassMortalityWindowHours, null, ct);
        var pct = await parameters.GetAsync(ParamKeys.MassMortalityPct, null, ct);
        // Đếm theo lúc hệ thống nhận sự kiện (CreatedAt), không theo giờ trại tự khai: khai lùi giờ chết không né được cảnh báo.
        var recent = await db.InventoryEvents.CountAsync(e => e.BatchId == batchId && e.EventType == "Died" && e.CreatedAt >= now.AddHours(-hours), ct);
        var boxes = await db.BoxAssignments.Where(a => a.BatchId == batchId).Select(a => a.SlotId).Distinct().CountAsync(ct);
        var deadTotal = await db.CrabUnits.CountAsync(c => c.BatchId == batchId && c.InventoryStatus == "Dead", ct);
        var restocked = await db.BoxAssignments.CountAsync(a => a.BatchId == batchId && a.Reason == "Restock", ct);
        var maxRestock = await sourcing.MaxRestockAsync(batch, ct);
        var restockLeft = Math.Max(0, maxRestock - restocked);
        var unreplaced = deadTotal - restocked;
        if ((boxes > 0 && recent * 100m / boxes >= pct) || (maxRestock > 0 && unreplaced > restockLeft))
            await alerts.RaiseAsync(batchId, AlertType.Mortality, AlertSeverity.Critical,
                $"Chết hàng loạt: ghi nhận {recent} con chết trong {hours} giờ, {unreplaced} con chưa thả bù, còn thả bù được {restockLeft} con (BR-122).",
                TimeSpan.FromMinutes(30), ct);
    }

    /// <summary>
    /// Kiểm tra đồng bộ sự cố chết hàng loạt nghiêm trọng chưa xử lý (quyết định 2A).
    /// Kiểm tra cả bảng Alert lẫn ngưỡng trực tiếp trên InventoryEvents để không duyệt lọt trong khoảng giữa ghi sự kiện chết và tạo cảnh báo.
    /// </summary>
    internal static async Task<(bool Blocking, string? Reason, long? AlertId)> CheckUnresolvedMassMortalityAsync(
        AppDbContext db,
        long batchId,
        PlatformParameters? parameters,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var unresolved = await db.Alerts.AsNoTracking()
            .Where(a => a.BatchId == batchId && a.AlertType == nameof(AlertType.Mortality) && a.Severity == nameof(AlertSeverity.Critical) && a.Status != "Resolved")
            .OrderByDescending(a => a.RaisedAt)
            .Select(a => new { a.CareRecordId, a.Message, a.Status })
            .FirstOrDefaultAsync(ct);
        if (unresolved is not null)
        {
            return (true,
                $"Đang có sự cố chết hàng loạt nghiêm trọng chưa được Admin quyết định tiếp tục hay dừng lô (#{unresolved.CareRecordId}).",
                unresolved.CareRecordId);
        }

        // Một sự cố được xử lý xong khi Admin cho nuôi tiếp, hoặc Admin dừng rồi nhà đầu tư bỏ phiếu chọn nuôi tiếp. Phiếu không có
        // ai bỏ không gỡ được quyết định dừng. Mốc trả về là thời điểm sự cố đã được xét tới.
        var resolved = await db.Alerts.AsNoTracking()
            .Where(a => a.BatchId == batchId && a.AlertType == nameof(AlertType.Mortality) && a.Severity == nameof(AlertSeverity.Critical) && a.Status == "Resolved")
            .Select(a => new { a.CareRecordId, a.ResolutionDecision, a.UpdatedAt })
            .ToListAsync(ct);
        var continued = await db.CollectiveDecisions.AsNoTracking()
            .Where(d => d.BatchId == batchId && d.DecisionKind == "EarlyLiquidation" && d.Status == "Rejected" && d.YesCapital + d.NoCapital > 0)
            .Select(d => d.DecidedAt)
            .ToListAsync(ct);
        var incidents = resolved
            .Select(a => new { a.CareRecordId, a.UpdatedAt, HandledAt = a.ResolutionDecision == "Stop" ? continued.Where(t => t > a.UpdatedAt).Max() : a.UpdatedAt })
            .ToList();
        var stopped = incidents.Where(i => i.HandledAt is null).OrderByDescending(i => i.UpdatedAt).FirstOrDefault();
        if (stopped is not null)
        {
            return (true,
                $"Admin đã quyết định dừng giải ngân thường do sự cố chết hàng loạt (#{stopped.CareRecordId}); cần xử lý qua thanh lý.",
                stopped.CareRecordId);
        }

        // Kiểm tra trực tiếp ngưỡng tử vong theo cửa sổ giờ hiện hành (chống lọt giữa commit sự kiện chết và raised alert).
        // Dùng CreatedAt như CheckMassMortalityAsync để giờ chết khai lùi vẫn bị tính.
        var hours = parameters is not null ? await parameters.GetIntAsync(ParamKeys.MassMortalityWindowHours, null, ct) : 24;
        var pct = parameters is not null ? await parameters.GetAsync(ParamKeys.MassMortalityPct, null, ct) : 10m;
        var windowStart = now.AddHours(-hours);
        var recentDeaths = await db.InventoryEvents.AsNoTracking()
            .Where(e => e.BatchId == batchId && e.EventType == "Died" && e.CreatedAt >= windowStart)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => e.CreatedAt)
            .ToListAsync(ct);
        if (recentDeaths.Count == 0) return (false, null, null);

        var boxes = await db.BoxAssignments.AsNoTracking()
            .Where(a => a.BatchId == batchId)
            .Select(a => a.SlotId)
            .Distinct()
            .CountAsync(ct);
        if (boxes <= 0 || recentDeaths.Count * 100m / boxes < pct) return (false, null, null);

        var latestDeathRecordedAt = recentDeaths[0];
        if (incidents.Any(i => i.HandledAt >= latestDeathRecordedAt)) return (false, null, null);

        return (true,
            $"Đã ghi nhận {recentDeaths.Count}/{boxes} con chết trong {hours} giờ gần nhất (đạt/vượt ngưỡng {pct:0.##}% chết hàng loạt); tạm dừng duyệt giải ngân chờ Admin xử lý sự cố.",
            null);
    }

    // ---------- đọc ----------
    public async Task<CrabUnitResponse> CrabAsync(string crabCode, CancellationToken ct)
    {
        var crab = await db.CrabUnits.AsNoTracking().SingleOrDefaultAsync(c => c.CrabCode == crabCode, ct)
                   ?? throw new NotFoundException("holding.crab_not_found", "Không tìm thấy con cua.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == crab.BatchId, ct);
        await RequireCrabViewerAsync(batch, crab, ct);
        return (await CrabResponsesAsync(batch, [crab], ct)).Single();
    }

    /// <summary>Mô tả nhiều con cua của một Lô; nguồn gốc, hộp và nhật ký chỉ nạp một lần cho cả danh sách.</summary>
    private async Task<IReadOnlyList<CrabUnitResponse>> CrabResponsesAsync(Batch batch, IReadOnlyList<CrabUnit> crabs, CancellationToken ct)
    {
        if (crabs.Count == 0) return [];
        // Một Lô có thể có tới 2.000 con: EF.Parameter gửi cả danh sách trong một tham số thay vì mỗi con một tham số.
        var crabIds = crabs.Select(c => c.CrabUnitId).ToList();
        var lotIds = crabs.Where(c => !c.IsGradingTest).Select(c => c.SupplyLotId!.Value).Distinct().ToList();
        var lots = await db.SupplyLots.AsNoTracking().Where(l => lotIds.Contains(l.SupplyRecordId)).ToDictionaryAsync(l => l.SupplyRecordId, ct);
        var orderIds = lots.Values.Select(l => l.ProcurementOrderId).Distinct().ToList();
        var suppliers = await (
            from po in db.ProcurementOrders.AsNoTracking()
            join pt in db.Parties.AsNoTracking() on po.SupplierPartyId equals pt.PartyId
            where orderIds.Contains(po.SupplyRecordId)
            select new { po.SupplyRecordId, pt.LegalName }
        ).ToDictionaryAsync(x => x.SupplyRecordId, x => x.LegalName, ct);
        var boxesOf = (await db.BoxAssignments.AsNoTracking().Where(a => EF.Parameter(crabIds).Contains(a.CrabUnitId)).OrderBy(a => a.AssignedAt)
            .Select(a => new { a.CrabUnitId, a.SlotId, a.AssignedAt, a.LeftAt, a.Reason, a.LeaveReason, a.EvidenceId }).ToListAsync(ct)).ToLookup(a => a.CrabUnitId);
        var eventsOf = (await db.InventoryEvents.AsNoTracking().Where(e => EF.Parameter(crabIds).Contains(e.CrabUnitId)).OrderBy(e => e.OccurredAt).ThenBy(e => e.InventoryRecordId)
            .ToListAsync(ct)).ToLookup(e => e.CrabUnitId);
        var slotIds = boxesOf.SelectMany(g => g).Select(a => a.SlotId).Concat(eventsOf.SelectMany(g => g).Where(e => e.SlotId != null).Select(e => e.SlotId!.Value)).Distinct().ToList();
        var slots = await db.PhysicalSlots.AsNoTracking().Where(s => EF.Parameter(slotIds).Contains(s.SlotId) && s.OperatorId == batch.OperatorId)
            .ToDictionaryAsync(s => s.SlotId, s => s.SlotCode, ct);
        var replacedIds = crabs.Where(c => c.ReplacesCrabUnitId != null).Select(c => c.ReplacesCrabUnitId!.Value).Distinct().ToList();
        var replaced = replacedIds.Count == 0 ? [] : await db.CrabUnits.Where(c => EF.Parameter(replacedIds).Contains(c.CrabUnitId)).ToDictionaryAsync(c => c.CrabUnitId, c => c.CrabCode, ct);
        var pending = await PendingChecksAsync(batch.BatchId, ct);
        return crabs.Select(crab =>
        {
            var lot = crab.IsGradingTest ? null : lots[crab.SupplyLotId!.Value];
            var supplierName = lot is null ? null : suppliers.GetValueOrDefault(lot.ProcurementOrderId);
            var boxes = boxesOf[crab.CrabUnitId].ToList();
            return new CrabUnitResponse(crab.CrabCode, batch.BatchCode, lot?.LotCode, lot?.OriginRegion, lot?.HarvestedOn, crab.Species, crab.Sex, crab.Maturity,
                crab.ReceivedWeightG, crab.Condition, crab.InventoryStatus,
                boxes.Where(b => b.LeftAt == null).Select(b => slots.GetValueOrDefault(b.SlotId)).FirstOrDefault(),
                crab.ReplacesCrabUnitId is { } r ? replaced[r] : null, crab.ReceivedAt,
                boxes.Select(b => new BoxHistoryResponse(slots.GetValueOrDefault(b.SlotId, ""), b.AssignedAt, b.LeftAt, b.Reason, b.LeaveReason, b.EvidenceId)).ToList(),
                eventsOf[crab.CrabUnitId].Select(e => new InventoryEventResponse(e.EventType, e.OccurredAt, e.SlotId is { } s ? slots.GetValueOrDefault(s) : null, e.WeightG,
                    e.Reason, e.Source, e.EvidenceId)).ToList(), crab.GradeAiTag, batch.GradeAiPrefix, supplierName, lot?.OriginNeedsReview ?? false,
                pending.GetValueOrDefault(crab.CrabUnitId));
        }).ToList();
    }

    /// <summary>Con cua đang chờ kết luận gì: DeathReport (người kiểm) hoặc MissingCrab (Quản trị viên).</summary>
    private Task<Dictionary<long, string>> PendingChecksAsync(long batchId, CancellationToken ct)
        => HarvestQcGate.UnderVerification(db).AsNoTracking().Where(i => i.BatchId == batchId).ToDictionaryAsync(i => i.CrabUnitId!.Value, i => i.Kind, ct);

    public async Task<IReadOnlyList<CrabUnitResponse>> CrabsAsync(string code, string? status, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        return await CrabResponsesAsync(batch, await db.CrabUnits.AsNoTracking().Where(c => c.BatchId == batch.BatchId && (status == null || c.InventoryStatus == status))
            .OrderBy(c => c.CrabUnitId).Take(2000).ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<BoxStateResponse>> BoxesAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var slotIds = await db.SlotAllocations.Where(a => a.BatchId == batch.BatchId && a.ReleasedAt == null).Select(a => a.SlotId).ToListAsync(ct);
        var open = await db.BoxAssignments.AsNoTracking().Where(a => a.BatchId == batch.BatchId && a.LeftAt == null)
            .Join(db.CrabUnits, a => a.CrabUnitId, c => c.CrabUnitId, (a, c) => new { a.SlotId, a.CrabUnitId, c.CrabCode, c.Condition, c.InventoryStatus, a.AssignedAt, a.EvidenceId })
            .ToDictionaryAsync(x => x.SlotId, ct);
        var pending = await PendingChecksAsync(batch.BatchId, ct);
        var slots = await db.PhysicalSlots.AsNoTracking().Where(s => slotIds.Contains(s.SlotId)).OrderBy(s => s.SlotCode)
            .Select(s => new { s.SlotId, s.SlotCode, s.Status, s.RowCode, s.RackNo, s.TierNo, s.ColumnNo }).ToListAsync(ct);
        return slots.Select(s =>
        {
            var crab = open.GetValueOrDefault(s.SlotId);
            return new BoxStateResponse(s.SlotCode, s.Status, s.RackNo, s.TierNo, s.ColumnNo, crab?.CrabCode, crab?.Condition, crab?.AssignedAt, s.RowCode, crab?.EvidenceId, crab?.InventoryStatus,
                crab is null ? null : pending.GetValueOrDefault(crab.CrabUnitId));
        }).ToList();
    }

    public async Task<HoldingResponse> HoldingAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var h = await db.HoldingOperations.AsNoTracking().SingleOrDefaultAsync(x => x.BatchId == batch.BatchId, ct)
                ?? throw new NotFoundException("holding.not_found", "Lô chưa có đợt lưu nuôi.");
        var restocked = await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.Reason == "Restock", ct);
        return new HoldingResponse(h.HoldingCode, batch.BatchCode, h.Method, h.StockedAt, h.ExpectedEndDate, h.ActualEndAt, h.Status,
            await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.LeftAt == null, ct),
            await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId && c.InventoryStatus == "Dead", ct), restocked,
            await sourcing.MaxRestockAsync(batch, ct), await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId, ct), !batch.IsCreditA1());
    }

    // ---------- tiện ích ----------
    private async Task<CrabUnit> UnitAsync(string crabCode, long batchId, CancellationToken ct)
    {
        var crab = await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == crabCode.Trim().ToUpperInvariant(), ct)
                   ?? throw new NotFoundException("holding.crab_not_found", "Không tìm thấy con cua.");
        if (crab.BatchId != batchId) throw new BusinessRuleException("holding.crab_other_batch", "Con cua thuộc Lô khác (BR-128).");
        return crab;
    }

    private async Task<PhysicalSlot> SlotAsync(Batch batch, string slotCode, CancellationToken ct)
    {
        var trimmed = slotCode.Trim();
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
        return slot;
    }

    private async Task AllocateSlotAsync(Batch batch, PhysicalSlot slot, DateTimeOffset now, CancellationToken ct)
    {
        if (!await db.SlotAllocations.AnyAsync(a => a.SlotId == slot.SlotId && a.ReleasedAt == null, ct))
            db.SlotAllocations.Add(new SlotAllocation { BatchId = batch.BatchId, SlotId = slot.SlotId, AllocatedAt = now, CreatedAt = now });
        slot.Status = "Occupied";
        slot.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Ảnh bằng chứng của đúng hộp và Lô, chụp trong ứng dụng/thiết bị, đúng mục đích và chưa gắn con khác (BR-108, BR-127, BR-130, BR-132).</summary>
    private async Task RequireUnusedEvidenceAsync(
        long evidenceId, long batchId, long slotId, long targetCrabId, string[] allowedKinds, string purposeLabel,
        DateTimeOffset? minCapturedAt, DateTimeOffset now, CancellationToken ct,
        DateTimeOffset? maxCapturedAt = null, string? allowUnknownWithReason = null)
    {
        var e = await db.Evidences.AsNoTracking().SingleOrDefaultAsync(x => x.EvidenceRecordId == evidenceId, ct)
                ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh bằng chứng.");
        if (e.BatchId != batchId || e.SlotId != slotId)
            throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh phải chụp đúng hộp của Lô (BR-132).");
        RequireFreshEvidence(e, now);
        if (e.EvidenceKind is not null && !allowedKinds.Contains(e.EvidenceKind))
            throw new BusinessRuleException("evidence.purpose_mismatch", $"Ảnh đã gắn mục đích {e.EvidenceKind}, không thể dùng làm bằng chứng {purposeLabel}.");
        if (minCapturedAt is { } minC && e.CapturedAt is { } c1 && c1 < minC)
            throw new BusinessRuleException("holding.photo_before_received", "Ảnh chụp trước thời điểm hợp lệ của con cua tại hộp này.");
        if (maxCapturedAt is { } maxC && e.CapturedAt is { } c2 && c2 >= maxC)
            throw new BusinessRuleException("holding.photo_after_leave", "Ảnh chụp sau thời điểm con cua đã rời hộp.");
        if (e.CrabUnitId is { } taggedCrab && taggedCrab != targetCrabId)
            throw new BusinessRuleException("evidence.already_used", "Ảnh bằng chứng đã gắn cho mã cua khác.");
        if (await db.BoxAssignments.AsNoTracking().AnyAsync(a => a.EvidenceId == evidenceId && a.CrabUnitId != targetCrabId, ct)
            || await db.InventoryEvents.AsNoTracking().AnyAsync(ev => ev.EventType == "Died" && ev.EvidenceId == evidenceId, ct)
            || await db.IntakeExceptions.AsNoTracking().AnyAsync(ix => ix.EvidenceId == evidenceId, ct))
            throw new BusinessRuleException("evidence.already_used", "Ảnh bằng chứng đã được sử dụng cho một lượt thả hoặc sự kiện khác.");

        var det = await db.EvidenceDetections.AsNoTracking()
            .Where(d => d.EvidenceId == evidenceId)
            .OrderByDescending(d => d.DetectedAt)
            .Select(d => new { d.CrabDetected })
            .FirstOrDefaultAsync(ct);
        if (det?.CrabDetected == false)
            throw new BusinessRuleException("holding.device_image_no_crab", "Ảnh không nhận diện thấy cua trong hộp; không thể dùng xác nhận thả hộp.");
        if (allowUnknownWithReason is not null && det?.CrabDetected == null && string.IsNullOrWhiteSpace(allowUnknownWithReason))
            throw new BusinessRuleException("holding.manual_confirm_reason_required", "AI chưa xác nhận được cua trong ảnh; cần nhập lý do xác nhận thủ công.");
    }

    private async Task RequireUnusedMortalityEvidenceAsync(long evidenceId, long batchId, long? slotId, long targetCrabId, DateTimeOffset now, CancellationToken ct)
    {
        var e = await db.Evidences.AsNoTracking().SingleOrDefaultAsync(x => x.EvidenceRecordId == evidenceId, ct)
                ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh bằng chứng.");
        if (e.BatchId != batchId)
            throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh phải thuộc Lô này.");
        if (slotId is { } sid && e.SlotId is not null && e.SlotId != sid)
            throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh phải chụp đúng hộp của con cua (BR-132).");
        RequireFreshEvidence(e, now);
        if (e.EvidenceKind is not null && e.EvidenceKind != "Mortality")
            throw new BusinessRuleException("evidence.purpose_mismatch", $"Ảnh đã gắn mục đích {e.EvidenceKind}, không thể đổi thành bằng chứng cua chết (BL-05).");
        if ((e.CrabUnitId is { } tagged && tagged != targetCrabId)
            || await db.BoxAssignments.AsNoTracking().AnyAsync(a => a.EvidenceId == evidenceId, ct)
            || await db.InventoryEvents.AsNoTracking().AnyAsync(ev => ev.EventType == "Died" && ev.EvidenceId == evidenceId && ev.CrabUnitId != targetCrabId, ct)
            || await db.IntakeExceptions.AsNoTracking().AnyAsync(ix => ix.EvidenceId == evidenceId && ix.CrabUnitId != targetCrabId, ct))
            throw new BusinessRuleException("evidence.already_used", "Mỗi sự kiện chết phải dùng một ảnh bằng chứng riêng chưa gắn cho con cua hoặc sự kiện khác (BL-05).");
    }

    private async Task<long> ResolveDeviceBoxPhotoAsync(
        long deviceImageId, Batch batch, PhysicalSlot slot, CrabUnit crab, string reason, DateTimeOffset now, CancellationToken ct,
        BoxAssignment? requireDuringBox = null, string? manualReason = null)
    {
        var image = await db.DeviceImages.SingleOrDefaultAsync(i => i.DeviceRecordId == deviceImageId, ct)
                    ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh từ camera thiết bị.");
        if (image.SlotId != slot.SlotId)
            throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh phải chụp đúng hộp của Lô (BR-132).");
        if (!await db.Devices.AsNoTracking().AnyAsync(d => d.DeviceId == image.DeviceId && d.OperatorId == batch.OperatorId, ct))
            throw new ForbiddenException("holding.photo_wrong_operator", "Ảnh không thuộc thiết bị của hộ nuôi.");
        if (image.BatchId is not null && image.BatchId != batch.BatchId)
            throw new BusinessRuleException("holding.photo_wrong_box", "Ảnh camera đang thuộc một Lô khác (BR-132).");
        if (image.CrabUnitId is { } usedByCrab && usedByCrab != crab.CrabUnitId)
            throw new BusinessRuleException("evidence.already_used", "Ảnh camera đã gắn cho một mã cua khác.");
        if (now - image.ReceivedAt > PhotoFreshness || now - image.CapturedAt > PhotoFreshness)
            throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy quét lại.");
        if (requireDuringBox is not null)
        {
            if (image.CapturedAt < requireDuringBox.AssignedAt || (requireDuringBox.LeftAt is { } leftAt && image.CapturedAt >= leftAt))
                throw new BusinessRuleException("holding.photo_outside_occupancy", "Ảnh camera được chụp ngoài khoảng thời gian con cua này ở trong hộp.");
            if (image.CrabDetected == null && string.IsNullOrWhiteSpace(manualReason))
                throw new BusinessRuleException("holding.manual_confirm_reason_required", "AI chưa nhận diện được cua; cần nhập lý do xác nhận thủ công.");
        }
        else if (image.CapturedAt < crab.ReceivedAt.AddMinutes(-5))
        {
            throw new BusinessRuleException("holding.photo_before_received", "Ảnh camera được chụp trước lúc nhận con cua này.");
        }
        if (image.CrabDetected == false)
            throw new BusinessRuleException("holding.device_image_no_crab", "Ảnh camera báo không thấy cua trong hộp; không thể dùng để xác nhận thả cua.");

        var kind = reason == "Stock" ? "Stocking" : "Restock";
        var existing = await db.Evidences.FirstOrDefaultAsync(
            e => e.BatchId == batch.BatchId && e.SlotId == slot.SlotId && e.FileUri == image.FileUri && e.Source == "FarmApi", ct);
        if (existing is not null)
        {
            if (existing.ReviewStatus == "Rejected")
                throw new BusinessRuleException("holding.photo_rejected", "Ảnh đã bị Người thẩm định loại.");
            if (existing.ReviewStatus == "Flagged")
                throw new BusinessRuleException("holding.photo_flagged", "Ảnh đang bị gắn cờ chờ thẩm định.");
            if (existing.EvidenceKind is not null && existing.EvidenceKind != kind)
                throw new BusinessRuleException("evidence.purpose_mismatch", $"Ảnh đã gắn mục đích {existing.EvidenceKind}, không thể đổi mục đích.");
            if ((existing.CrabUnitId is { } existingCrab && existingCrab != crab.CrabUnitId)
                || await db.BoxAssignments.AsNoTracking().AnyAsync(a => a.EvidenceId == existing.EvidenceRecordId && a.CrabUnitId != crab.CrabUnitId, ct))
                throw new BusinessRuleException("evidence.already_used", "Ảnh đã gắn cho lượt thả hộp của con cua khác.");
            existing.CrabUnitId = crab.CrabUnitId;
            existing.EvidenceKind = kind;
            existing.SourceDeviceImageId ??= image.DeviceRecordId;
            image.BatchId = batch.BatchId;
            image.CrabUnitId = crab.CrabUnitId;
            return existing.EvidenceRecordId;
        }

        var evidence = new Infrastructure.Persistence.Entities.Evidence
        {
            BatchId = batch.BatchId,
            SlotId = slot.SlotId,
            CrabUnitId = crab.CrabUnitId,
            SourceDeviceImageId = image.DeviceRecordId,
            MediaType = "Photo",
            Source = "FarmApi",
            EvidenceKind = kind,
            FileUri = image.FileUri,
            Sha256 = image.Sha256,
            CapturedAt = image.CapturedAt,
            ReceivedAt = image.ReceivedAt,
            RiskScore = 0m,
            ReviewStatus = "Accepted",
            CreatedAt = now,
        };
        if (image.CrabDetected is not null || !string.IsNullOrWhiteSpace(image.DetectionModel))
        {
            evidence.EvidenceDetections.Add(new EvidenceDetection
            {
                CrabDetected = image.CrabDetected,
                Confidence = image.DetectionConfidence,
                ModelVersion = image.DetectionModel ?? "unknown",
                DetectedAt = image.ReceivedAt,
            });
        }
        db.Evidences.Add(evidence);
        image.BatchId = batch.BatchId;
        image.CrabUnitId = crab.CrabUnitId;
        await db.SaveChangesAsync(ct);
        return evidence.EvidenceRecordId;
    }

    private static void RequireFreshEvidence(Infrastructure.Persistence.Entities.Evidence e, DateTimeOffset now)
    {
        if (e.Source is not ("InAppCapture" or "FarmApi"))
            throw new BusinessRuleException("holding.photo_not_in_app", "Chỉ nhận ảnh chụp bằng camera trong ứng dụng hoặc camera thiết bị của trại (BR-130).");
        if (e.ReviewStatus == "Rejected")
            throw new BusinessRuleException("holding.photo_rejected", "Ảnh đã bị Người thẩm định loại.");
        if (e.ReviewStatus == "Flagged")
            throw new BusinessRuleException("holding.photo_flagged", "Ảnh đang bị gắn cờ chờ thẩm định.");
        if (now - e.ReceivedAt > PhotoFreshness)
            throw new BusinessRuleException("holding.photo_stale", "Ảnh chụp đã quá cũ; hãy chụp lại.");
    }

    private const string UnderVerification = "holding.crab_under_verification";

    private InventoryEvent Event(CrabUnit crab, string type, DateTimeOffset at, long? slotId, long? evidenceId, string? reason) => new()
    {
        CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = type, OccurredAt = at, Source = "App", SlotId = slotId,
        EvidenceId = evidenceId, Reason = reason, ActorId = me.UserId, CreatedAt = clock.GetUtcNow(),
    };

    /// <summary>BR-142: nhà đầu tư của Lô xem mọi con cua; người nuôi, Admin, QC xem mọi con. Khách xem cua phân bổ cho mình ở nhóm G6.</summary>
    private async Task RequireCrabViewerAsync(Batch batch, CrabUnit crab, CancellationToken ct)
    {
        if (me.IsInRole(Roles.PlatformAdmin) || me.IsInRole(Roles.QcInspector) || me.OperatorId == batch.OperatorId) return;
        if (await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId, ct)) return;
        if (await db.CapitalShares.AnyAsync(s => s.BatchId == batch.BatchId && s.InvestorId == me.UserId, ct)) return;
        if (await CrabVisibility.CustomerSeesAsync(db, me.UserId, crab.CrabUnitId, ct)) return;
        throw new ForbiddenException("holding.crab_hidden", "Bạn không xem được con cua này (BR-142, BR-143).");
    }
}

/// <summary>Khách xem các con cua đã phân bổ cho đơn của mình tới khi giao xong (BR-142).</summary>
public static class CrabVisibility
{
    public static Task<bool> CustomerSeesAsync(AppDbContext db, long userId, long crabUnitId, CancellationToken ct)
        => db.InventoryAllocations.AnyAsync(a => a.CrabUnitId == crabUnitId && (a.Status == "Active" || a.Status == "Shipped") &&
                                                 db.SalesOrders.Any(o => o.OrderId == a.OrderId && o.CustomerId == userId && o.OrderType == "PreOrder"), ct);
}
