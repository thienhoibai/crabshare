using System.Linq.Expressions;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using EvidenceEntity = CrabShare.Api.Infrastructure.Persistence.Entities.Evidence;

namespace CrabShare.Api.Features.Evidence;

/// <summary>
/// Ảnh hộp chụp thay một ảnh hộp bị gắn cờ hoặc bị bác: ảnh thường (không có loại) trỏ về ảnh gốc qua parent_evidence_id.
/// Gửi ảnh thay thế không gỡ cờ ảnh gốc; chỉ phán quyết của Kiểm định viên mới đổi trạng thái ảnh gốc.
/// </summary>
public static class EvidenceReplacements
{
    private static readonly Expression<Func<EvidenceEntity, EvidenceReplacement>> Item = e => new(
        e.EvidenceRecordId, e.ReviewStatus, e.RiskScore, e.CapturedAt, e.ReceivedAt,
        e.EvidenceDetections.OrderByDescending(d => d.DetectedAt).Select(d => d.CrabDetected).FirstOrDefault());

    /// <summary>
    /// Ảnh hộp hằng ngày mới thay được. Ảnh cân, ảnh cua chết và ảnh thả cua đã gắn vào hồ sơ khác nên chỉ giải trình được.
    /// </summary>
    public static IQueryable<EvidenceEntity> Replaceable(AppDbContext db) => db.Evidences.AsNoTracking().Where(e =>
        (e.ReviewStatus == "Flagged" || e.ReviewStatus == "Rejected") && e.MediaType == "Photo" && e.SlotId != null
        && (e.EvidenceKind == null || e.EvidenceKind == "CaptureResponse")
        && !db.BoxAssignments.Any(a => a.EvidenceId == e.EvidenceRecordId));

    /// <summary>Các ảnh đã gửi để thay một ảnh, mới nhất trước.</summary>
    public static Task<List<EvidenceReplacement>> OfAsync(AppDbContext db, long evidenceId, CancellationToken ct) => db.Evidences.AsNoTracking()
        .Where(e => e.ParentEvidenceId == evidenceId && e.EvidenceKind == null)
        .OrderByDescending(e => e.ReceivedAt).ThenByDescending(e => e.EvidenceRecordId)
        .Select(Item).ToListAsync(ct);
}
