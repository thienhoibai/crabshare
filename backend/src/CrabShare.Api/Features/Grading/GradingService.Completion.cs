using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Grading;

/// <summary>Đánh giá hoàn tất dùng chung cho các đường không đi qua duyệt hoặc loại: kết luận hộp trống và kết luận báo cáo cua chết.</summary>
public sealed partial class GradingService
{
    /// <summary>Gọi trong giao dịch đã khoá kiểm toán. Trả true khi Lô vừa chuyển sang mở bán.</summary>
    public async Task<bool> EvaluateCompletionAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (batch.Status == "Liquidating")
        {
            await TryFinalizeLiquidatingQcAsync(batch, now, ct);
            return false;
        }
        if (await noStock.TryCloseAsync(batch, now, ct)) return false;
        return await TryStartSellingAsync(batch, now, ct);
    }

    /// <summary>
    /// Người kiểm xác nhận con cua đã chết: kết quả phân hạng đang có thành loại vì chết (bản đã duyệt giữ làm lịch sử), việc kiểm lần hai và
    /// lượt đo dở được huỷ. Con chưa có kết quả thì không tạo quyết định giả. Gọi trong giao dịch đã khoá kiểm toán.
    /// </summary>
    internal async Task CloseForDeathAsync(Batch batch, CrabUnit crab, HarvestIncident report, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.GradeDecisions.SingleOrDefaultAsync(d => d.CrabUnitId == crab.CrabUnitId && d.IsCurrent && d.Status != "Rejected", ct) is { } current)
        {
            var reason = report.Note ?? "Người nuôi báo cua chết, người kiểm đã xác nhận";
            var inspection = Inspection(batch, crab, current, "Rejected", null, reason, now);
            inspection.Alive = inspection.Healthy = false;
            db.QcInspections.Add(inspection);
            await db.SaveChangesAsync(ct);
            var before = new { current.DecisionNo, current.Status, current.FinalSize, current.FinalGrade };
            var target = current.Status == "Approved" ? await NewVersionAsync(current, now, ct) : current;
            target.Status = "Rejected";
            target.LiveStatus = "Dead";
            target.Reason = reason;
            target.PhotoUri = report.PhotoUri;
            target.PhotoSha256 = await db.Evidences.Where(e => e.EvidenceRecordId == report.EvidenceId).Select(e => e.Sha256).SingleAsync(ct);
            target.DecidedBy = me.UserId;
            target.DecidedAt = target.UpdatedAt = now;
            target.QcInspectionId = inspection.QcRecordId;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("grade_decision", target.GradeDecisionId, "reject_dead", before,
                new { target.DecisionNo, target.Status, target.LiveStatus, target.Reason, report.HarvestIncidentId }, ct);
        }
        await qc.CancelAsync(QcAssignmentKinds.SecondReview, "CrabUnit", crab.CrabUnitId, ct);
        var open = await db.MeasurementSessions.Where(s => s.CrabUnitId == crab.CrabUnitId && s.Status == "Open").ToListAsync(ct);
        foreach (var session in open)
        {
            session.Status = "Cancelled";
            session.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        foreach (var session in open)
            await audit.WriteAsync("measurement_session", session.MeasurementRecordId, "cancel_dead", new { status = "Open" },
                new { session.SessionNo, crab.CrabCode }, ct);
    }

    public Task NotifyStartedSellingAsync(long operatorId, string batchCode, CancellationToken ct)
        => emailNotifier?.NotifyBatchStartedSellingAsync(operatorId, batchCode, ct) ?? Task.CompletedTask;
}
