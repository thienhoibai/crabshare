using System.Data;
using System.Linq.Expressions;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using EvidenceEntity = CrabShare.Api.Infrastructure.Persistence.Entities.Evidence;

namespace CrabShare.Api.Features.Evidence;

public sealed class EvidenceExplanationService(AppDbContext db, EvidenceAccess access, ICurrentUser me,
    EvidenceImageReader images, TimeProvider clock)
{
    private Expression<Func<EvidenceEntity, OperatorEvidenceItem>> Projection => e => new(
        e.EvidenceRecordId, e.Batch.BatchCode, e.Slot == null ? null : e.Slot.SlotCode, e.MediaType, e.ReviewStatus,
        e.RiskScore, e.CapturedAt, e.ReceivedAt, e.Latitude, e.Longitude, e.Explanation, e.ExplainedAt,
        e.EvidenceReviews.OrderByDescending(r => r.ReviewedAt).ThenByDescending(r => r.EvidenceRecordId)
            .Select(r => new OperatorEvidenceReview(r.Verdict, r.Note, r.ReviewedAt)).FirstOrDefault(),
        e.ReviewStatus == "Flagged",
        // Chỉ chụp thay được khi hộp còn nuôi/giữ cua của Lô, cùng điều kiện với lúc nhận ảnh ở EvidenceService.
        EvidenceReplacements.Replaceable(db).Any(r => r.EvidenceRecordId == e.EvidenceRecordId)
            && ((e.Batch.Status == "Stocked" || e.Batch.Status == "InProduction" || e.Batch.Status == "Harvesting")
                || ((e.Batch.Status == "Selling" || e.Batch.Status == "Liquidating")
                    && db.BoxAssignments.Any(a => a.BatchId == e.BatchId && a.SlotId == e.SlotId && a.LeftAt == null)))
            && e.Slot!.Status == "Occupied"
            && db.SlotAllocations.Any(a => a.BatchId == e.BatchId && a.SlotId == e.SlotId && a.ReleasedAt == null),
        e.EvidenceKind == null ? e.ParentEvidenceId : null, Array.Empty<EvidenceReplacement>());

    public async Task<PagedResult<OperatorEvidenceItem>> ListAsync(OperatorEvidenceQuery filter, PageQuery paging, CancellationToken ct)
    {
        var operatorId = await access.RequireOperatorAsync(ct);
        var rows = db.Evidences.AsNoTracking().Where(e => e.Batch.OperatorId == operatorId);
        if (filter.Status is not null) rows = rows.Where(e => e.ReviewStatus == filter.Status);
        rows = rows.InDays(filter, e => e.ReceivedAt);
        foreach (var (word, code) in filter.Words())
        {
            var id = PagingExtensions.AsId(code);
            var lots = db.Batches.Matching(word);
            rows = rows.Where(e => e.EvidenceRecordId == id || lots.Any(b => b.BatchId == e.BatchId) || (e.Slot != null && e.Slot.SlotCode.Contains(word)));
        }
        return await rows.OrderByDescending(e => e.ReceivedAt).ThenByDescending(e => e.EvidenceRecordId).Select(Projection).ToPagedAsync(paging, ct);
    }
    public async Task<OperatorEvidenceItem> GetAsync(long id, CancellationToken ct)
    {
        var operatorId = await access.RequireOperatorAsync(ct);
        return await ReadAsync(id, operatorId, ct);
    }
    public async Task<EvidenceImageContent> OpenImageAsync(long id, CancellationToken ct)
    {
        var operatorId = await access.RequireOperatorAsync(ct);
        var row = await db.Evidences.AsNoTracking().Where(e => e.EvidenceRecordId == id && e.Batch.OperatorId == operatorId)
            .Select(e => new { e.FileUri, e.MediaType }).SingleOrDefaultAsync(ct) ?? throw Missing();
        return await images.OpenAsync(row.FileUri, row.MediaType, ct);
    }
    public Task<OperatorEvidenceItem> ExplainAsync(long id, EvidenceExplanationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 1000)
            throw new AppException(400, "evidence.invalid_explanation", "Giải trình cần có từ 1 đến 1000 ký tự.");
        var text = request.Text.Trim();
        return db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var previous = await AuditChain.LockAndReadTailAsync(db, ct);
            var operatorId = await access.RequireOperatorAsync(ct);
            var row = await db.Evidences.Include(e => e.EvidenceReviews)
                .SingleOrDefaultAsync(e => e.EvidenceRecordId == id && e.Batch.OperatorId == operatorId, ct) ?? throw Missing();
            if (row.ReviewStatus != "Flagged")
                throw new ConflictException("evidence.explanation_closed", "Bằng chứng không còn chờ thẩm định. Vui lòng tải lại.");
            // Retrying the same submission does not add audit rows or reopen review eligibility.
            if (row.Explanation != text)
            {
                var now = AuditChain.Timestamp(clock.GetUtcNow());
                var latest = row.EvidenceReviews.Select(r => (DateTimeOffset?)r.ReviewedAt).Append(row.ExplainedAt).Max();
                if (latest is { } at && now <= at) now = at.AddMilliseconds(1);
                var old = AuditChain.Snapshot(new { row.Explanation, row.ExplainedAt, row.ReviewStatus });
                row.Explanation = text; row.ExplainedAt = now;
                var audit = new AuditLog { EntityType = "Evidence", EntityId = id, ActionType = "ExplainEvidence", OldValue = old,
                    NewValue = AuditChain.Snapshot(new { row.Explanation, row.ExplainedAt, row.ReviewStatus }), ActorUserId = me.UserId,
                    OccurredAt = now, PrevHash = previous };
                audit.RowHash = AuditChain.Hash(audit); db.AuditLogs.Add(audit);
                await db.SaveChangesAsync(ct);
            }
            var result = await ReadAsync(id, operatorId, ct);
            await transaction.CommitAsync(ct);
            return result;
        });
    }
    /// <summary>Một ảnh kèm các ảnh đã gửi thay nó; danh sách phân trang để trống phần này.</summary>
    private async Task<OperatorEvidenceItem> ReadAsync(long id, long operatorId, CancellationToken ct)
    {
        var item = await db.Evidences.AsNoTracking().Where(e => e.EvidenceRecordId == id && e.Batch.OperatorId == operatorId).Select(Projection).SingleOrDefaultAsync(ct)
            ?? throw Missing();
        return item with { Replacements = await EvidenceReplacements.OfAsync(db, id, ct) };
    }
    private static NotFoundException Missing() => new("evidence.not_found", "Không tìm thấy bằng chứng của hộ nuôi.");
}
