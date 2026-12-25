using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>
/// Hồ sơ ngoại lệ thiếu ảnh thả ban đầu khi cua đã nghiệm thu chính thức nhưng chết trước khi có ảnh thả.
/// Chỉ thay điều kiện ảnh thả cho đúng một mã cua sau khi Admin độc lập phê duyệt (mục 4 Hướng dẫn WF-04).
/// </summary>
public sealed class IntakeExceptionService(
    AppDbContext db,
    ICurrentUser me,
    TimeProvider clock,
    IAuditLog audit,
    BatchAccess access)
{
    public async Task<IntakeExceptionResponse> SubmitAsync(string crabCode, CreateIntakeExceptionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var normalizedCode = crabCode.Trim().ToUpperInvariant();

        var created = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var crab = await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == normalizedCode, ct)
                       ?? throw new NotFoundException("holding.crab_not_found", "Không tìm thấy mã cua.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == crab.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);

            if (crab.ReplacesCrabUnitId is not null)
                throw new BusinessRuleException("intake_exception.replacement_not_applicable", "Không áp dụng ngoại lệ cho con thả bù.");
            if (crab.InventoryStatus == "PendingVerification")
                throw new BusinessRuleException("intake_exception.pending_verification", "Cua kiểm từ xa đang chờ QC duyệt, không dùng hồ sơ ngoại lệ.");
            if (crab.InventoryStatus == "Returned" || crab.GoodsReceiptId is not { } receiptId)
                throw new BusinessRuleException("intake_exception.crab_not_accepted", "Cua chưa được nghiệm thu chính thức.");

            var receipt = await db.GoodsReceipts.SingleAsync(r => r.SupplyRecordId == receiptId, ct);
            if (receipt.Status != "Completed")
                throw new BusinessRuleException("intake_exception.receipt_not_completed", "Phiếu nhận hàng chứa mã cua này chưa hoàn tất nghiệm thu.");
            if (crab.InventoryStatus != "Dead")
                throw new BusinessRuleException("intake_exception.crab_not_dead", "Chỉ lập hồ sơ ngoại lệ cho con cua đã ghi chết sau tiếp nhận.");

            var deathEvent = await db.InventoryEvents
                .Where(e => e.CrabUnitId == crab.CrabUnitId && e.EventType == "Died" && e.OccurredAt >= crab.ReceivedAt)
                .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.InventoryRecordId)
                .FirstOrDefaultAsync(ct)
                ?? throw new BusinessRuleException("intake_exception.mortality_event_missing", "Chưa có sự kiện chết hợp lệ sau thời điểm tiếp nhận.");

            var hasStockPhoto = await db.BoxAssignments.AnyAsync(a =>
                a.CrabUnitId == crab.CrabUnitId &&
                a.Reason == "Stock" &&
                a.EvidenceId != null &&
                db.Evidences.Any(e => e.EvidenceRecordId == a.EvidenceId && e.ReviewStatus != "Rejected" && e.EvidenceKind != "ScaleTicket"), ct);
            if (hasStockPhoto)
                throw new BusinessRuleException("intake_exception.stock_photo_already_present", "Mã cua này đã có ảnh thả hợp lệ, không cần ngoại lệ.");

            if (await db.IntakeExceptions.AnyAsync(e => e.CrabUnitId == crab.CrabUnitId && (e.ReviewStatus == "PendingReview" || e.ReviewStatus == "Approved"), ct))
                throw new ConflictException("intake_exception.already_exists", "Mã cua này đã có hồ sơ ngoại lệ đang chờ duyệt hoặc đã được duyệt.");

            var evidenceId = req.EvidenceId ?? deathEvent.EvidenceId
                ?? throw new BusinessRuleException("intake_exception.evidence_required", "Cần gắn bằng chứng ảnh hợp lệ cho sự kiện chết.");
            await RequireValidExceptionEvidenceAsync(evidenceId, crab, ct);

            var now = clock.GetUtcNow();
            var entity = new IntakeException
            {
                ExceptionNo = Codes.New("NL", 10),
                ParentSupplyRecordId = receipt.SupplyRecordId,
                BatchId = batch.BatchId,
                CrabUnitId = crab.CrabUnitId,
                MortalityEventId = deathEvent.InventoryRecordId,
                EvidenceId = evidenceId,
                Reason = req.Reason.Trim(),
                ReviewStatus = "PendingReview",
                SubmittedBy = me.UserId,
                RowVersion = 1,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.IntakeExceptions.Add(entity);
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("intake_exception", entity.SupplyRecordId, "submit", null,
                new { entity.ExceptionNo, batch.BatchCode, crab.CrabCode, receipt.ReceiptNo, entity.EvidenceId, entity.Reason }, ct);
            return entity;
        }, ct, IsolationLevel.Serializable);

        return (await MapListAsync([created], ct)).Single();
    }

    public async Task<IReadOnlyList<IntakeExceptionResponse>> ListByBatchAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);

        var rows = await db.IntakeExceptions.AsNoTracking()
            .Where(e => e.BatchId == batch.BatchId)
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.SupplyRecordId)
            .ToListAsync(ct);
        return await MapListAsync(rows, ct);
    }

    public async Task<PagedResult<IntakeExceptionResponse>> ListAdminAsync(ReviewQueueQuery filter, PageQuery paging, CancellationToken ct)
    {
        if (!await IsConfirmedAdminAsync(ct))
            throw new ForbiddenException("intake_exception.admin_only", "Chỉ Admin độc lập mới xem hàng chờ duyệt ngoại lệ.");
        var status = filter.StatusOrPending;
        var query = db.IntakeExceptions.AsNoTracking();
        if (status != "All") query = query.Where(e => e.ReviewStatus == status);
        query = query.InDays(filter, e => e.CreatedAt);
        foreach (var (word, code) in filter.Words())
        {
            var lots = db.Batches.Matching(word);
            query = query.Where(e => e.ExceptionNo.Contains(code)
                || lots.Any(b => b.BatchId == e.BatchId)
                || db.CrabUnits.Any(c => c.CrabUnitId == e.CrabUnitId && c.CrabCode.Contains(code))
                || db.GoodsReceipts.Any(r => r.SupplyRecordId == e.ParentSupplyRecordId && r.ReceiptNo.Contains(code)));
        }
        var page = await query.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.SupplyRecordId).ToPagedAsync(paging, ct);
        return page.With(await MapListAsync(page.Items, ct));
    }

    public async Task<IntakeExceptionResponse> ReviewAsync(long exceptionId, ReviewIntakeExceptionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!await IsConfirmedAdminAsync(ct))
            throw new ForbiddenException("intake_exception.admin_only", "Chỉ Admin độc lập mới được duyệt hồ sơ ngoại lệ.");
        var approve = req.Decision == "Approve";
        if (!approve && string.IsNullOrWhiteSpace(req.Note))
            throw new BusinessRuleException("intake_exception.review_note_required", "Cần nhập lý do khi từ chối hồ sơ ngoại lệ.");

        var updated = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var entity = await db.IntakeExceptions
                             .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'IntakeException' AND supply_record_id = {exceptionId}")
                             .SingleOrDefaultAsync(ct)
                         ?? throw new NotFoundException("intake_exception.not_found", "Không tìm thấy hồ sơ ngoại lệ.");

            if (entity.SubmittedBy == me.UserId)
                throw new ForbiddenException("intake_exception.self_review_forbidden", "Admin không được tự duyệt hồ sơ ngoại lệ do chính mình nộp.");
            if (req.RowVersion is { } rv && rv != entity.RowVersion)
                throw new ConflictException("intake_exception.version_conflict", "Hồ sơ ngoại lệ vừa được cập nhật; vui lòng tải lại.");
            if (entity.ReviewStatus != "PendingReview")
                throw new ConflictException("intake_exception.already_reviewed", "Hồ sơ ngoại lệ này đã được xử lý.");

            var prev = entity.ReviewStatus;
            var now = clock.GetUtcNow();
            if (approve)
            {
                var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == entity.CrabUnitId, ct);
                if (crab.InventoryStatus != "Dead")
                    throw new BusinessRuleException("intake_exception.crab_not_dead", "Con cua không còn ở trạng thái chết.");
                var receipt = await db.GoodsReceipts.SingleAsync(r => r.SupplyRecordId == entity.ParentSupplyRecordId, ct);
                if (receipt.Status != "Completed")
                    throw new BusinessRuleException("intake_exception.receipt_not_completed", "Phiếu nhận hàng chưa ở trạng thái Completed.");
                await RequireValidExceptionEvidenceAsync(entity.EvidenceId, crab, ct, currentExceptionId: entity.SupplyRecordId);
                entity.ReviewStatus = "Approved";
            }
            else
            {
                entity.ReviewStatus = "Rejected";
            }

            entity.ReviewedBy = me.UserId;
            entity.ReviewedAt = now;
            entity.ReviewNote = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
            entity.RowVersion++;
            entity.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("intake_exception", entity.SupplyRecordId, approve ? "approve" : "reject",
                new { status = prev },
                new { entity.ExceptionNo, status = entity.ReviewStatus, entity.CrabUnitId, entity.EvidenceId, entity.ReviewNote }, ct);

            return entity;
        }, ct, IsolationLevel.Serializable);

        return (await MapListAsync([updated], ct)).Single();
    }

    private async Task RequireValidExceptionEvidenceAsync(long evidenceId, CrabUnit crab, CancellationToken ct, long? currentExceptionId = null)
    {
        var ev = await db.Evidences.AsNoTracking().SingleOrDefaultAsync(e => e.EvidenceRecordId == evidenceId, ct)
                 ?? throw new NotFoundException("holding.photo_not_found", "Không tìm thấy ảnh bằng chứng.");
        if (ev.BatchId != crab.BatchId)
            throw new BusinessRuleException("intake_exception.wrong_batch", "Bằng chứng ảnh không thuộc Lô này.");
        if (ev.Source is not ("InAppCapture" or "FarmApi"))
            throw new BusinessRuleException("holding.photo_not_in_app", "Chỉ dùng ảnh chụp trực tiếp trong ứng dụng hoặc camera trại.");
        if (ev.ReviewStatus == "Rejected")
            throw new BusinessRuleException("holding.photo_rejected", "Ảnh bằng chứng đã bị bác bỏ.");
        if (ev.ReviewStatus == "Flagged")
            throw new BusinessRuleException("holding.photo_flagged", "Ảnh bằng chứng đang bị gắn cờ chờ thẩm định.");
        if (ev.EvidenceKind == "ScaleTicket")
            throw new BusinessRuleException("intake_exception.scale_ticket_forbidden", "Không dùng ảnh cân như bằng chứng ngoại lệ thay ảnh thả.");
        if (ev.EvidenceKind is "Stocking" or "Restock")
            throw new BusinessRuleException("intake_exception.purpose_mismatch", "Không dùng ảnh thả làm bằng chứng ngoại lệ cua chết trước ảnh thả.");
        if (ev.CapturedAt is { } capturedAt && capturedAt < crab.ReceivedAt)
            throw new BusinessRuleException("intake_exception.captured_before_received", "Thời điểm chụp bằng chứng không được trước lúc nhận cua.");
        if (ev.CrabUnitId is { } taggedCrabId && taggedCrabId != crab.CrabUnitId)
            throw new BusinessRuleException("intake_exception.evidence_other_crab", "Ảnh bằng chứng này đã gắn cho một con cua khác.");
        if (await db.BoxAssignments.AsNoTracking().AnyAsync(a => a.EvidenceId == evidenceId && a.CrabUnitId != crab.CrabUnitId, ct))
            throw new BusinessRuleException("intake_exception.evidence_other_crab", "Ảnh hộp này đã gắn cho một con cua khác.");
        if (await db.IntakeExceptions.AsNoTracking().AnyAsync(x =>
                x.EvidenceId == evidenceId &&
                x.CrabUnitId != crab.CrabUnitId &&
                x.SupplyRecordId != (currentExceptionId ?? 0) &&
                (x.ReviewStatus == "Approved" || x.ReviewStatus == "PendingReview"), ct))
        {
            throw new ConflictException("intake_exception.evidence_reused", "Bằng chứng này đã dùng cho hồ sơ ngoại lệ của một mã cua khác.");
        }
    }

    private async Task<bool> IsConfirmedAdminAsync(CancellationToken ct)
        => me.IsInRole(Roles.PlatformAdmin) && await db.AppUserRoles.AnyAsync(r => r.UserId == me.UserId && r.RoleCode == Roles.PlatformAdmin, ct);

    private async Task<IReadOnlyList<IntakeExceptionResponse>> MapListAsync(IReadOnlyList<IntakeException> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var batchIds = rows.Select(r => r.BatchId).Distinct().ToList();
        var crabIds = rows.Select(r => r.CrabUnitId).Distinct().ToList();
        var receiptIds = rows.Select(r => r.ParentSupplyRecordId).Distinct().ToList();
        var evIds = rows.Select(r => r.MortalityEventId).Distinct().ToList();
        var userIds = rows.Select(r => r.SubmittedBy).Concat(rows.Where(r => r.ReviewedBy != null).Select(r => r.ReviewedBy!.Value)).Distinct().ToList();

        var batches = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, b => b.BatchCode, ct);
        var crabs = await db.CrabUnits.AsNoTracking().Where(c => crabIds.Contains(c.CrabUnitId))
            .ToDictionaryAsync(c => c.CrabUnitId, c => new { c.CrabCode, c.ReceivedAt }, ct);
        var receipts = await db.GoodsReceipts.AsNoTracking().Where(r => receiptIds.Contains(r.SupplyRecordId))
            .ToDictionaryAsync(r => r.SupplyRecordId, r => r.ReceiptNo, ct);
        var diedEvents = await db.InventoryEvents.AsNoTracking().Where(e => evIds.Contains(e.InventoryRecordId))
            .ToDictionaryAsync(e => e.InventoryRecordId, e => e.OccurredAt, ct);
        var users = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId))
            .ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);

        return rows.Select(r =>
        {
            var crab = crabs[r.CrabUnitId];
            return new IntakeExceptionResponse(
                r.SupplyRecordId,
                r.ExceptionNo,
                batches.GetValueOrDefault(r.BatchId, ""),
                crab.CrabCode,
                receipts.GetValueOrDefault(r.ParentSupplyRecordId, ""),
                crab.ReceivedAt,
                diedEvents.GetValueOrDefault(r.MortalityEventId, r.CreatedAt),
                r.EvidenceId,
                r.Reason ?? "",
                r.ReviewStatus ?? "PendingReview",
                r.ReviewNote,
                r.SubmittedBy,
                users.GetValueOrDefault(r.SubmittedBy, $"#{r.SubmittedBy}"),
                r.ReviewedBy,
                r.ReviewedBy is { } rb ? users.GetValueOrDefault(rb, $"#{rb}") : null,
                r.ReviewedAt,
                r.RowVersion,
                r.CreatedAt);
        }).ToList();
    }
}
