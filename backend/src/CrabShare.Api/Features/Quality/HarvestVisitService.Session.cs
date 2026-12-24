using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>Tạm dừng và tiếp tục buổi kiểm đang diễn ra. Bàn giao là tạm dừng kèm sự cố để Admin đổi người.</summary>
public sealed partial class HarvestVisitService
{
    /// <summary>Người vừa xin bàn giao, hoặc bị Admin khoá buổi, chưa được tự tiếp tục.</summary>
    private Task<bool> HandoverPendingAsync(long batchId, long assignmentId, CancellationToken ct)
        => db.HarvestIncidents.AnyAsync(i => i.BatchId == batchId && i.Kind == HarvestIncidentKinds.Handover && i.Status == "Open" &&
            i.AssignmentId == assignmentId, ct);

    public async Task<HarvestVisitView> PauseAsync(string batchCode, HarvestPauseRequest req, bool byAdmin, CancellationToken ct)
    {
        BatchService.Validate(req);
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if (note is null && (byAdmin || req.Reason == "Other"))
            throw new BusinessRuleException("harvest.note_required", "Ghi ngắn lý do tạm dừng.");
        await WriteAsync(async () =>
        {
            var batch = await BatchAsync(batchCode, ct);
            // Xét quyền trước trạng thái: người không được phân không được biết buổi đang ra sao.
            var mine = byAdmin ? null : await MineAsync(batch, ct);
            var now = clock.GetUtcNow();
            var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
            if (!HarvestQcGate.Applies(batch) || batch.Status is not ("Harvesting" or "Liquidating") || visit?.StartedAt is null)
                throw new BusinessRuleException("harvest.not_running", "Buổi kiểm chưa diễn ra.");
            if (mine is not null && !HarvestQcGate.ArrivedToday(mine, now))
                throw new BusinessRuleException("grading.checkin_required", "Điểm danh có mặt tại trại trước khi tạm dừng buổi kiểm.");
            // Đang nghỉ vẫn chuyển được sang xin bàn giao; Admin khoá đè lên mọi kiểu nghỉ.
            var handover = byAdmin || req.Reason == "Handover";
            if (visit.PausedAt is not null && !handover)
                throw new ConflictException("harvest.already_paused", "Buổi kiểm đang tạm dừng.");

            visit.PausedAt ??= now;
            visit.PauseReason = req.Reason;
            visit.PauseNote = note;
            visit.PausedBy = me.UserId;
            visit.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            if (handover)
                await planner.OpenAsync(batch, visit, HarvestIncidentKinds.Handover, urgent: true, note ?? "Người kiểm cần bàn giao buổi kiểm.", ct,
                    me.UserId, byAdmin ? "Admin" : "Qc");
            outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Buổi kiểm tạm dừng · Lô {batch.BatchCode}",
                handover ? "Đang chờ Quản trị viên điều phối." : "Người kiểm tạm dừng, sẽ tiếp tục ngay khi xong việc.",
                $"harvest:paused:{visit.HarvestVisitId}:{now.ToUnixTimeSeconds()}", mail: false);
            await audit.WriteAsync("harvest_visit", visit.HarvestVisitId, "pause", null, new { batch.BatchCode, req.Reason, note, byAdmin }, ct);
            return true;
        }, ct);
        return await ViewAsync(batchCode, ct);
    }

    public async Task<HarvestVisitView> ResumeAsync(string batchCode, CancellationToken ct)
    {
        await WriteAsync(async () =>
        {
            var batch = await BatchAsync(batchCode, ct);
            var mine = await MineAsync(batch, ct);
            var now = clock.GetUtcNow();
            var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
            if (visit?.PausedAt is null) return true;
            if (!HarvestQcGate.ArrivedToday(mine, now))
                throw new BusinessRuleException("grading.checkin_required", "Điểm danh có mặt tại trại trước khi tiếp tục.");
            if (await HandoverPendingAsync(batch.BatchId, mine.QcRecordId, ct))
                throw new BusinessRuleException("harvest.handover_pending", "Đang chờ Quản trị viên điều phối. Bạn chưa tiếp tục được buổi này.");
            visit.PausedAt = null;
            visit.PauseReason = null;
            visit.PauseNote = null;
            visit.PausedBy = null;
            visit.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await planner.ResolveOpenAsync(batch.BatchId, [HarvestIncidentKinds.Interruption], "Resumed", me.UserId, null, null, ct);
            outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Buổi kiểm tiếp tục · Lô {batch.BatchCode}", "Người kiểm đã tiếp tục cân.",
                $"harvest:resumed:{visit.HarvestVisitId}:{now.ToUnixTimeSeconds()}", mail: false);
            await audit.WriteAsync("harvest_visit", visit.HarvestVisitId, "resume", null, new { batch.BatchCode }, ct);
            return true;
        }, ct);
        return await ViewAsync(batchCode, ct);
    }

    /// <summary>Lượt cân tay chưa lưu không chuyển sang người mới; lượt ở trạm giữ nguyên vì thiết bị có thể còn đang chạy.</summary>
    private async Task CancelManualSessionsAsync(long batchId, DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.MeasurementSessions.Where(s => s.BatchId == batchId && s.Status == "Open" && s.Procedure == "Manual").ToListAsync(ct);
        foreach (var session in open)
        {
            session.Status = "Cancelled";
            session.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        foreach (var session in open)
            await audit.WriteAsync("measurement_session", session.MeasurementRecordId, "cancel_handover", new { status = "Open" },
                new { session.SessionNo, session.OpenedBy }, ct);
    }
}
