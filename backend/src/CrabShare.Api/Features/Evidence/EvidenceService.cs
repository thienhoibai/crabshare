using System.Data;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Detection;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Evidence;

public sealed class EvidenceService(AppDbContext db, ICurrentUser me, EvidenceAccess access,
    EvidenceImageProcessor images, IFileStorage storage, ICrabDetector detector, IOptions<EvidenceOptions> options,
    TimeProvider clock, ILogger<EvidenceService> logger, IAlertRaiser? alerts = null)
{
    private sealed record CaptureContext(long BatchId, long? SlotId, string BatchCode, string? SlotCode, long? CrabItemId = null,
        long? GoodsReceiptId = null, long? CrabUnitId = null, long? ParentEvidenceId = null);

    public async Task<EvidenceResponse> UploadAsync(UploadEvidenceRequest request, CancellationToken ct)
    {
        Validate(request);
        var receivedAt = Now();
        var capturedAt = AuditChain.Timestamp(request.CapturedAt!.Value.ToUniversalTime());
        if (capturedAt > receivedAt.AddMinutes(5))
            throw new AppException(400, "evidence.capture_in_future", "Giờ chụp đang ở tương lai. Vui lòng kiểm tra đồng hồ điện thoại.");
        // Kiểm tra quyền trước khi giải mã, chạy detector hoặc lưu bất kỳ file nào.
        var initialContext = await RequireContextAsync(request, receivedAt, ct);
        var image = await images.ReadAsync(request.Image!, ct);
        var detection = await DetectAsync(image.Bytes, ct);
        await using var stream = new MemoryStream(image.Bytes, writable: false);
        var stored = await storage.SaveAsync(stream, "capture" + image.Extension, image.ContentType,
            $"evidence/{receivedAt:yyyy/MM}", ct);
        try
        {
            if (stored.Sha256 != image.Sha256 || stored.SizeBytes != image.Bytes.Length)
                throw new IOException("Storage content does not match the uploaded evidence.");
            var isNewUpload = false;
            var response = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var previous = await AuditChain.LockAndReadTailAsync(db, ct);
                // Mỗi retry của cùng lần xử lý dùng một file_uri riêng. Nếu commit đã thành công
                // nhưng mất phản hồi DB, không thêm hàng/audit thứ hai hoặc xoá file đã được tham chiếu.
                var operatorId = await access.RequireOperatorAsync(ct);
                var committed = await db.Evidences.AsNoTracking().Include(e => e.EvidenceDetections).Include(e => e.CaptureRequest)
                    .SingleOrDefaultAsync(e => e.FileUri == stored.Uri && e.Batch.OperatorId == operatorId, ct);
                if (committed is not null)
                {
                    var actualDetection = committed.EvidenceDetections.Single();
                    var persistedDetection = new CrabDetectionResult(actualDetection.CrabDetected, actualDetection.Confidence, actualDetection.ModelVersion);
                    var originalAudit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == "Evidence" && a.EntityId == committed.EvidenceRecordId && a.ActionType == "UploadEvidence")
                        .Select(a => a.NewValue).FirstAsync(ct);
                    using var content = System.Text.Json.JsonDocument.Parse(originalAudit!);
                    await transaction.CommitAsync(ct);
                    return Response(committed, initialContext, persistedDetection, content.RootElement.GetProperty("duplicateMatch").GetString()!);
                }

                var context = await RequireContextAsync(request, receivedAt, ct);

                var match = await DuplicateAsync(image, ct);
                decimal risk = match == "Exact" ? 100 : match == "Similar" ? 80 : 0;
                if (receivedAt - capturedAt > TimeSpan.FromHours(options.Value.StaleCaptureHours)) risk = Math.Max(risk, 40);
                // Nhận diện chỉ là tín hiệu yếu cho đến khi TSK-13 có mô hình đã đánh giá.
                if (detection.CrabDetected == false) risk = Math.Max(risk, (detection.Confidence ?? 0) * 15);
                var status = risk >= 70 ? "Flagged" : risk >= 20 ? "Watch" : "Accepted";
                var evidence = new Infrastructure.Persistence.Entities.Evidence
                {
                    BatchId = context.BatchId, SlotId = context.SlotId, CaptureRequestId = request.CaptureRequestId,
                    CrabItemId = context.CrabItemId,
                    GoodsReceiptId = context.GoodsReceiptId,
                    CrabUnitId = context.CrabUnitId,
                    ParentEvidenceId = context.ParentEvidenceId,
                    EvidenceKind = request.SlotEventType switch
                    {
                        "RemoteIntake" => "ScaleTicket",
                        "Mortality" => "Mortality",
                        "Retake" => "Retake",
                        _ => null,
                    },
                    MediaType = "Photo", Source = "InAppCapture", FileUri = stored.Uri, Sha256 = image.Sha256,
                    PerceptualHash = image.PerceptualHash, CapturedAt = capturedAt, ReceivedAt = receivedAt,
                    Latitude = Math.Round(request.Latitude!.Value, 6), Longitude = Math.Round(request.Longitude!.Value, 6),
                    RiskScore = Math.Round(risk, 2), ReviewStatus = status, CreatedAt = receivedAt,
                };
                evidence.EvidenceDetections.Add(new EvidenceDetection
                {
                    CrabDetected = detection.CrabDetected, Confidence = detection.Confidence,
                    ModelVersion = detection.ModelVersion, DetectedAt = receivedAt,
                });
                db.Evidences.Add(evidence);
                string? requestOld = null;
                if (request.CaptureRequestId is { } requestId)
                {
                    var capture = await db.CaptureRequests.SingleAsync(r => r.EvidenceRecordId == requestId, ct);
                    evidence.CaptureRequest = capture;
                    var hasRetakeGr = await db.GoodsReceipts.AsNoTracking().AnyAsync(g =>
                        g.BatchId == context.BatchId && g.Status == "Flagged" && g.RemoteFlagReason == "RetakeRequired", ct);
                    if (status != "Flagged" && detection.CrabDetected != false && (!hasRetakeGr || request.SlotEventType == "Retake"))
                    {
                        requestOld = AuditChain.Snapshot(new { capture.Status, capture.FulfilledAt });
                        capture.Status = "Fulfilled"; capture.FulfilledAt = receivedAt;
                    }
                }
                await db.SaveChangesAsync(ct);
                AppendAudit("Evidence", evidence.EvidenceRecordId, "UploadEvidence", null,
                    AuditChain.Snapshot(new { evidence.BatchId, evidence.SlotId, evidence.CrabItemId, evidence.CaptureRequestId, evidence.ParentEvidenceId, evidence.Source,
                        evidence.Sha256, evidence.PerceptualHash, evidence.CapturedAt, evidence.ReceivedAt,
                        evidence.Latitude, evidence.Longitude, evidence.RiskScore, evidence.ReviewStatus,
                        DuplicateMatch = match, Detection = detection }), previous, receivedAt);
                await db.SaveChangesAsync(ct);
                if (requestOld is not null)
                {
                    previous = await AuditChain.LockAndReadTailAsync(db, ct);
                    var capture = evidence.CaptureRequest!;
                    AppendAudit("CaptureRequest", capture.EvidenceRecordId, "FulfillCaptureRequest", requestOld,
                        AuditChain.Snapshot(new { capture.Status, capture.FulfilledAt, EvidenceId = evidence.EvidenceRecordId }), previous, receivedAt);
                    await db.SaveChangesAsync(ct);
                }
                await transaction.CommitAsync(ct);
                isNewUpload = true;
                return Response(evidence, context, detection, match);
            });
            // BR-119, BR-134: ảnh không thấy cua ở hộp đang nuôi -> phát cảnh báo và tạo yêu cầu chụp bổ sung.
            if (isNewUpload && detection.CrabDetected == false && request.SlotEventType is not ("Boxed" or "Restocked" or "RemoteIntake")
                && initialContext.SlotId is { } alertSlotId && alerts is not null)
            {
                await alerts.RaiseAsync(initialContext.BatchId, AlertType.NoCrabDetected, AlertSeverity.High,
                    $"Ảnh bằng chứng hộp {initialContext.SlotCode} không thấy cua trong khi hộp đang nuôi; hãy tới kiểm tra.",
                    TimeSpan.FromHours(4), ct);
                await EnsureCaptureRequestAsync(initialContext.BatchId, alertSlotId, receivedAt, ct);
            }
            return response;
        }
        catch
        {
            // File ở ngoài SQL transaction: chỉ xoá sau khi xác nhận không có hàng đã commit.
            // Nếu DB không truy cập được, giữ file để không làm hỏng một commit chưa xác định.
            try
            {
                db.ChangeTracker.Clear();
                if (!await db.Evidences.AsNoTracking().AnyAsync(e => e.FileUri == stored.Uri, CancellationToken.None))
                    await storage.DeleteAsync(stored.Uri, CancellationToken.None);
            }
            catch (Exception cleanupError)
            { logger.LogWarning("Evidence cleanup deferred for {File}: {ErrorType}", stored.Uri, cleanupError.GetType().Name); }
            throw;
        }
    }

    private async Task<CaptureContext> RequireContextAsync(UploadEvidenceRequest request, DateTimeOffset receivedAt, CancellationToken ct)
    {
        var operatorId = await access.RequireOperatorAsync(ct);
        if (!string.IsNullOrWhiteSpace(request.TagCode))
        {
            if (request.CaptureRequestId is not null || request.SlotEventType is not null)
                throw new AppException(400, "evidence.tag_context_invalid", "Không thể kết hợp tem với yêu cầu chụp hoặc sự kiện thả bù.");
            var tag = await db.CrabTags.AsNoTracking()
                .Include(t => t.CrabItem).ThenInclude(c => c.Batch).ThenInclude(b => b.Operator)
                .Include(t => t.CrabItem).ThenInclude(c => c.SlotAllocation).ThenInclude(a => a.Slot)
                .SingleOrDefaultAsync(t => t.TagCode == request.TagCode.Trim() && t.CrabItem.Batch.OperatorId == operatorId, ct)
                ?? throw new NotFoundException("evidence.tag_not_found", "Không tìm thấy tem của hộ nuôi.");
            if (tag.Status != "Printed" || tag.CrabItem.Batch.Operator.Status is not ("Approved" or "Suspended"))
                throw new BusinessRuleException("evidence.tag_inactive", "Chỉ chụp xác nhận cho tem đã in thuộc hộ nuôi đã được duyệt.");
            return new(tag.CrabItem.BatchId, tag.CrabItem.SlotAllocation.SlotId, tag.CrabItem.Batch.BatchCode,
                tag.CrabItem.SlotAllocation.Slot.SlotCode, tag.CrabItemId);
        }
        var isRemoteIntake = request.SlotEventType == "RemoteIntake";
        var isMortality = request.SlotEventType == "Mortality";
        var isRetake = request.SlotEventType == "Retake";
        var slotOptional = isRemoteIntake || isMortality || isRetake;
        if (string.IsNullOrWhiteSpace(request.BatchCode) || (!slotOptional && string.IsNullOrWhiteSpace(request.SlotCode)))
            throw new AppException(400, "evidence.metadata_required", "Cần có lô, hộp hoặc mã tem, ảnh, thời gian chụp và vị trí hợp lệ.");
        var batch = await db.Batches.AsNoTracking().Include(b => b.Operator)
            .SingleOrDefaultAsync(b => b.BatchCode == request.BatchCode.Trim() && b.OperatorId == operatorId, ct)
            ?? throw new NotFoundException("evidence.batch_not_found", "Không tìm thấy lô của hộ nuôi.");
        // BR v1.5: ảnh hộp chụp ngay trước khi xếp cua (thả lần đầu khi Lô đang nhận cua, hoặc thả bù khi đang nuôi).
        // BR-006: hộ nuôi Suspended vẫn hoàn tất Lô đang chạy.
        var boxing = request.SlotEventType == "Boxed";
        if (isRemoteIntake || isRetake || isMortality)
        {
            if (batch.Status is not ("Sourcing" or "Stocked" or "InProduction" or "Harvesting" or "Selling" or "Liquidating")
                || batch.Operator.Status is not ("Approved" or "Suspended"))
                throw new BusinessRuleException("evidence.batch_inactive", "Lô chưa mở hoặc đã kết thúc giai đoạn ghi nhận bằng chứng.");
            if (isRemoteIntake)
            {
                if (request.CaptureRequestId is not null)
                    throw new AppException(400, "evidence.remote_capture_request_invalid", "Ảnh kiểm đầu vào từ xa không gắn yêu cầu chụp lại.");
                var farmParty = batch.Operator.PartyId;
                var siteCoords = await db.PartySites.AsNoTracking()
                    .Where(s => s.PartyId == farmParty && s.Status == "Active" && (s.SiteType == "Farm" || s.SiteType == "QcStation") && s.Latitude != null && s.Longitude != null)
                    .Select(s => new { s.Latitude, s.Longitude })
                    .ToListAsync(ct);
                if (siteCoords.Count > 0)
                {
                    var minMeters = siteCoords.Min(s => (int)Math.Round(
                        BatchExploreService.DistanceKm(s.Latitude!.Value, s.Longitude!.Value, request.Latitude!.Value, request.Longitude!.Value) * 1000));
                    if (minMeters > SiteVisitService.MaxDistanceM)
                        throw new BusinessRuleException("evidence.not_at_farm",
                            $"Vị trí chụp cách trại {minMeters:N0} m; ảnh kiểm đầu vào từ xa phải chụp tại trại hoặc trạm (tối đa {SiteVisitService.MaxDistanceM:N0} m).");
                }
            }

            long? resolvedReceiptId = null;
            if (!string.IsNullOrWhiteSpace(request.GoodsReceiptNo))
            {
                var grNo = request.GoodsReceiptNo.Trim().ToUpperInvariant();
                var gr = await db.GoodsReceipts.AsNoTracking()
                    .Where(g => g.BatchId == batch.BatchId && g.ReceiptNo == grNo)
                    .Select(g => new { g.SupplyRecordId })
                    .SingleOrDefaultAsync(ct)
                    ?? throw new NotFoundException("evidence.receipt_not_found", "Không tìm thấy phiếu nhận thuộc Lô này.");
                resolvedReceiptId = gr.SupplyRecordId;
            }

            long? resolvedCrabId = null;
            if (!string.IsNullOrWhiteSpace(request.CrabCode))
            {
                var crabCode = request.CrabCode.Trim().ToUpperInvariant();
                var crab = await db.CrabUnits.AsNoTracking()
                    .Where(c => c.BatchId == batch.BatchId && c.CrabCode == crabCode && c.InventoryStatus != "Returned")
                    .Select(c => new { c.CrabUnitId })
                    .SingleOrDefaultAsync(ct)
                    ?? throw new NotFoundException("evidence.crab_not_found", "Không tìm thấy con cua hợp lệ trong Lô này.");
                resolvedCrabId = crab.CrabUnitId;
            }

            if (request.ParentEvidenceId is { } parentId)
            {
                if (!await db.Evidences.AsNoTracking().AnyAsync(e => e.EvidenceRecordId == parentId && e.BatchId == batch.BatchId, ct))
                    throw new NotFoundException("evidence.parent_not_found", "Không tìm thấy ảnh gốc để liên kết chụp lại.");
            }

            if (string.IsNullOrWhiteSpace(request.SlotCode))
                return new(batch.BatchId, null, batch.BatchCode, null, null, resolvedReceiptId, resolvedCrabId, request.ParentEvidenceId);

            var targetSlot = await db.PhysicalSlots.AsNoTracking().SingleOrDefaultAsync(s => s.OperatorId == operatorId && s.SlotCode == request.SlotCode!.Trim(), ct)
                ?? throw new NotFoundException("evidence.slot_not_found", "Không tìm thấy hộp nuôi của bạn.");
            if (isRemoteIntake && (request.CaptureRequestId is not null || targetSlot.Status == "Maintenance"
                || await db.SlotAllocations.AnyAsync(a => a.SlotId == targetSlot.SlotId && a.ReleasedAt == null && a.BatchId != batch.BatchId, ct)
                || await db.BoxAssignments.AnyAsync(a => a.SlotId == targetSlot.SlotId && a.LeftAt == null, ct)))
                throw new BusinessRuleException("evidence.box_not_free", "Chỉ chụp ảnh xếp hộp cho hộp trống của trại, không bảo trì và không thuộc Lô khác.");
            if (request.CaptureRequestId is { } cid)
            {
                var cap = await db.CaptureRequests.AsNoTracking().SingleOrDefaultAsync(r => r.EvidenceRecordId == cid && r.BatchId == batch.BatchId && r.SlotId == targetSlot.SlotId, ct)
                    ?? throw new NotFoundException("evidence.capture_request_not_found", "Yêu cầu chụp không thuộc hộp và lô đã chọn.");
                if (cap.Status != "Open" || cap.DueAt < receivedAt || request.CapturedAt < cap.RequestedAt || request.CapturedAt > cap.DueAt)
                    throw new BusinessRuleException("evidence.capture_request_invalid", "Yêu cầu đã hết hạn, hoàn thành hoặc ảnh được chụp ngoài thời hạn yêu cầu.");
            }
            return new(batch.BatchId, targetSlot.SlotId, batch.BatchCode, targetSlot.SlotCode, null, resolvedReceiptId, resolvedCrabId, request.ParentEvidenceId);
        }
        var slot = await db.PhysicalSlots.AsNoTracking().SingleOrDefaultAsync(s => s.OperatorId == operatorId && s.SlotCode == request.SlotCode!.Trim(), ct)
            ?? throw new NotFoundException("evidence.slot_not_found", "Không tìm thấy hộp nuôi của bạn.");
        long? resolvedBoxingCrabId = null;
        long? replacedEvidenceId = null;
        var isStockingSupplement = false;
        if (boxing)
        {
            if (!batch.HasHolding || batch.Operator.Status is not ("Approved" or "Suspended"))
                throw new BusinessRuleException("evidence.batch_not_boxing", "Chỉ chụp ảnh xếp hộp khi Lô có lưu nuôi đang nhận cua hoặc đang nuôi.");
            if (!string.IsNullOrWhiteSpace(request.CrabCode))
            {
                var crabCode = request.CrabCode.Trim().ToUpperInvariant();
                var crab = await db.CrabUnits.AsNoTracking()
                    .Where(c => c.BatchId == batch.BatchId && c.CrabCode == crabCode
                        && c.InventoryStatus != "Dead" && c.InventoryStatus != "Destroyed" && c.InventoryStatus != "Lost"
                        && c.InventoryStatus != "Returned" && c.InventoryStatus != "PendingVerification")
                    .Select(c => new { c.CrabUnitId })
                    .SingleOrDefaultAsync(ct);
                if (crab is not null && await db.BoxAssignments.AsNoTracking().AnyAsync(a =>
                    a.BatchId == batch.BatchId && a.SlotId == slot.SlotId && a.CrabUnitId == crab.CrabUnitId
                    && a.LeftAt == null && a.EvidenceId == null && (a.Reason == "Stock" || a.Reason == "Restock"), ct))
                {
                    isStockingSupplement = true;
                    resolvedBoxingCrabId = crab.CrabUnitId;
                }
            }
            var allowedBatchStatus = isStockingSupplement
                ? batch.Status is ("Sourcing" or "Stocked" or "InProduction" or "Harvesting")
                : batch.Status is ("Sourcing" or "InProduction");
            if (!allowedBatchStatus)
                throw new BusinessRuleException("evidence.batch_not_boxing", "Chỉ chụp ảnh xếp hộp khi Lô có lưu nuôi đang nhận cua hoặc đang nuôi.");
            if (request.CaptureRequestId is not null || slot.Status == "Maintenance"
                || await db.SlotAllocations.AnyAsync(a => a.SlotId == slot.SlotId && a.ReleasedAt == null && a.BatchId != batch.BatchId, ct)
                || await db.BoxAssignments.AnyAsync(a => a.SlotId == slot.SlotId && a.LeftAt == null && (!isStockingSupplement || a.CrabUnitId != resolvedBoxingCrabId), ct))
                throw new BusinessRuleException("evidence.box_not_free", "Chỉ chụp ảnh xếp hộp cho hộp trống của trại, không bảo trì và không thuộc Lô khác.");
        }
        else
        {
            // Quyết định 4A: khi giao bán cua đã phân hạng vẫn nằm trong hộp nên hộp còn cua vẫn gửi được ảnh.
            var stillBoxed = batch.Status is ("Selling" or "Liquidating")
                && await db.BoxAssignments.AnyAsync(a => a.SlotId == slot.SlotId && a.BatchId == batch.BatchId && a.LeftAt == null, ct);
            if ((batch.Status is not ("Stocked" or "InProduction" or "Harvesting") && !stillBoxed)
                || batch.Operator.Status is not ("Approved" or "Suspended"))
                throw new BusinessRuleException("evidence.batch_inactive", "Chỉ gửi bằng chứng cho lô đang nuôi của hộ nuôi đã được duyệt.");
            if (request.SlotEventType == "Restocked")
            {
                var lastAllocation = await db.SlotAllocations.AsNoTracking().Where(a => a.SlotId == slot.SlotId)
                    .OrderByDescending(a => a.AllocatedAt).ThenByDescending(a => a.SlotAllocationId).FirstOrDefaultAsync(ct);
                if (request.CaptureRequestId is not null || slot.Status != "Available" || lastAllocation is null
                    || lastAllocation.BatchId != batch.BatchId || lastAllocation.ReleasedAt is null
                    || request.CapturedAt < lastAllocation.ReleasedAt
                    || !await db.CrabItems.AnyAsync(c => c.SlotAllocationId == lastAllocation.SlotAllocationId && c.BatchId == batch.BatchId
                        && c.Status == "Dead" && !db.CrabItems.Any(n => n.ReplacesCrabItemId == c.CrabItemId), ct)
                    || await db.SlotAllocations.AnyAsync(a => a.SlotId == slot.SlotId && a.ReleasedAt == null, ct))
                    throw new BusinessRuleException("evidence.restock_slot_invalid", "Chỉ chụp thả bù cho hộp trống của lô vừa ghi nhận cua chết, chưa được thả bù hoặc tái sử dụng.");
            }
            else if (slot.Status != "Occupied" || !await db.SlotAllocations.AnyAsync(a => a.BatchId == batch.BatchId && a.SlotId == slot.SlotId && a.ReleasedAt == null, ct))
                throw new BusinessRuleException("evidence.slot_not_allocated", "Hộp không còn được gán cho lô này. Vui lòng tải lại danh sách hộp.");
            else if (request.ParentEvidenceId is { } replacedId)
            {
                await RequireReplaceableAsync(replacedId, batch.BatchId, slot.SlotId, request.CapturedAt!.Value, ct);
                replacedEvidenceId = replacedId;
            }
        }
        if (request.CaptureRequestId is { } id)
        {
            var capture = await db.CaptureRequests.AsNoTracking().SingleOrDefaultAsync(r => r.EvidenceRecordId == id && r.BatchId == batch.BatchId && r.SlotId == slot.SlotId, ct)
                ?? throw new NotFoundException("evidence.capture_request_not_found", "Yêu cầu chụp không thuộc hộp và lô đã chọn.");
            if (capture.Status != "Open" || capture.DueAt < receivedAt || request.CapturedAt < capture.RequestedAt || request.CapturedAt > capture.DueAt)
                throw new BusinessRuleException("evidence.capture_request_invalid", "Yêu cầu đã hết hạn, hoàn thành hoặc ảnh được chụp ngoài thời hạn yêu cầu.");
        }
        return new(batch.BatchId, slot.SlotId, batch.BatchCode, slot.SlotCode, CrabUnitId: resolvedBoxingCrabId, ParentEvidenceId: replacedEvidenceId);
    }

    /// <summary>Ảnh thay thế phải cùng hộp với ảnh bị cờ và được chụp sau khi ảnh đó đã gửi, để không lấy lại một ảnh cũ khác.</summary>
    private async Task RequireReplaceableAsync(long evidenceId, long batchId, long slotId, DateTimeOffset capturedAt, CancellationToken ct)
    {
        var original = await db.Evidences.AsNoTracking().Where(e => e.EvidenceRecordId == evidenceId && e.BatchId == batchId && e.SlotId == slotId)
            .Select(e => new { e.ReceivedAt }).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("evidence.parent_not_found", "Không tìm thấy ảnh cần thay của hộp này.");
        if (!await EvidenceReplacements.Replaceable(db).AnyAsync(e => e.EvidenceRecordId == evidenceId, ct))
            throw new BusinessRuleException("evidence.replacement_not_allowed", "Chỉ thay được ảnh hộp hằng ngày đang bị gắn cờ hoặc không được chấp nhận.");
        // Đồng hồ điện thoại có thể chậm vài phút so với máy chủ (cùng mức với kiểm tra giờ chụp ở tương lai).
        if (capturedAt < original.ReceivedAt.AddMinutes(-5))
            throw new BusinessRuleException("evidence.replacement_too_old", "Ảnh thay thế phải chụp mới, sau khi ảnh bị gắn cờ đã gửi. Hãy chụp lại hộp rồi gửi.");
    }

    private async Task<string> DuplicateAsync(EvidenceImage image, CancellationToken ct)
    {
        if (await db.Evidences.AsNoTracking().AnyAsync(e => e.Sha256 == image.Sha256, ct)) return "Exact";
        var hashes = await db.Evidences.AsNoTracking().Where(e => e.MediaType == "Photo" && e.PerceptualHash != null)
            .Select(e => e.PerceptualHash!).ToListAsync(ct);
        return hashes.Any(hash => EvidenceImageProcessor.Distance(hash, image.PerceptualHash) <= options.Value.SimilarityDistance) ? "Similar" : "None";
    }

    private async Task<CrabDetectionResult> DetectAsync(byte[] bytes, CancellationToken ct)
    {
        try
        {
            await using var stream = new MemoryStream(bytes, writable: false);
            var result = await detector.DetectAsync(stream, ct);
            if (string.IsNullOrWhiteSpace(result.ModelVersion) || result.ModelVersion.Length > 50
                || result.Confidence is < 0 or > 1 || (result.CrabDetected is null) != (result.Confidence is null))
                throw new InvalidOperationException("Invalid detector result");
            return result with { Confidence = result.Confidence is { } value ? Math.Round(value, 4) : null };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            logger.LogWarning("Crab detection unavailable: {ErrorType}", error.GetType().Name);
            return new(null, null, "unavailable");
        }
    }

    private async Task EnsureCaptureRequestAsync(long batchId, long slotId, DateTimeOffset now, CancellationToken ct)
    {
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var previous = await AuditChain.LockAndReadTailAsync(db, ct);
            if (await db.CaptureRequests.AnyAsync(r => r.SlotId == slotId && r.Status == "Open", ct))
            {
                await transaction.CommitAsync(ct);
                return;
            }
            var capture = new CaptureRequest
            {
                BatchId = batchId, SlotId = slotId, RequestedAt = now,
                DueAt = now.AddHours(4), Status = "Open", CreatedAt = now,
            };
            db.CaptureRequests.Add(capture);
            await db.SaveChangesAsync(ct);
            AppendAudit("CaptureRequest", capture.EvidenceRecordId, "CreateCaptureRequest", null,
                AuditChain.Snapshot(new { capture.BatchId, capture.SlotId, capture.RequestedAt, capture.DueAt, capture.Status, capture.FulfilledAt }),
                previous, now);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        });
    }

    private void AppendAudit(string type, long id, string action, string? old, string next, string? previous, DateTimeOffset now)
    {
        var audit = new AuditLog { EntityType = type, EntityId = id, ActionType = action, OldValue = old, NewValue = next,
            ActorUserId = me.UserId, OccurredAt = now, PrevHash = previous };
        audit.RowHash = AuditChain.Hash(audit); db.AuditLogs.Add(audit);
    }
    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
    private static EvidenceResponse Response(Infrastructure.Persistence.Entities.Evidence e, CaptureContext context, CrabDetectionResult detection, string match)
        => new(e.EvidenceRecordId, context.BatchCode, context.SlotCode, e.CapturedAt!.Value, e.ReceivedAt, e.Latitude!.Value, e.Longitude!.Value,
            e.Sha256, e.PerceptualHash!, e.RiskScore!.Value, e.ReviewStatus, match,
            new(detection.CrabDetected, detection.Confidence, detection.ModelVersion), e.CaptureRequestId, e.CaptureRequest?.Status);
    private static void Validate(UploadEvidenceRequest request)
    {
        var hasLocationTarget = !string.IsNullOrWhiteSpace(request.TagCode)
            || (!string.IsNullOrWhiteSpace(request.BatchCode)
                && (request.SlotEventType is ("RemoteIntake" or "Mortality" or "Retake") || !string.IsNullOrWhiteSpace(request.SlotCode)));
        if (!hasLocationTarget || request.Image is null
            || request.CapturedAt is null || request.Latitude is null || request.Longitude is null
            || request.Latitude is < -90 or > 90 || request.Longitude is < -180 or > 180)
            throw new AppException(400, "evidence.metadata_required", "Cần có lô, hộp, ảnh, thời gian chụp và vị trí hợp lệ.");
    }
}
