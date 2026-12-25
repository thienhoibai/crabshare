using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>Người nuôi báo cua chết trong buổi kiểm: người kiểm đang phụ trách xem con cua rồi xác nhận hoặc bác. Admin chỉ theo dõi.</summary>
public sealed partial class HarvestVisitService
{
    public async Task<HarvestIncidentView> JudgeDeathAsync(long incidentId, DeathVerdictRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var confirmed = req.Confirmed!.Value;
        var verdict = confirmed ? "Dead" : "Refused";
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        (long BatchId, HoldingService.ConfirmedDeath Result)? death = null;
        await WriteAsync(async () =>
        {
            death = null;
            startedSelling = null;
            var report = await db.HarvestIncidents.SingleOrDefaultAsync(i => i.HarvestIncidentId == incidentId && i.Kind == HarvestIncidentKinds.DeathReport, ct)
                ?? throw new NotFoundException("harvest.incident_not_found", "Không tìm thấy báo cáo cua chết.");
            // Gửi lại vì mất mạng: đã ghi đúng kết luận này rồi, kể cả khi Lô vừa chốt xong nhờ nó.
            if (report.Status != "Open" && report.ResolvedBy == me.UserId && report.Resolution == verdict) return true;
            var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {report.BatchId}").SingleAsync(ct);
            var mine = await MineAsync(batch, ct);
            if (report.Status != "Open")
                throw new ConflictException("harvest.incident_closed", "Báo cáo này đã được kết luận. Tải lại trang.");
            var now = clock.GetUtcNow();
            await HarvestQcGate.RequireWriteAsync(db, batch, mine, now, allowPaused: false, ct);
            if (!confirmed && note is null)
                throw new BusinessRuleException("harvest.note_required", "Ghi ngắn điều bạn thấy ở hộp, ví dụ cua còn phản ứng.");

            HarvestPlanner.Close(report, verdict, me.UserId, note, null, now);
            await db.SaveChangesAsync(ct);
            var crabCode = await db.CrabUnits.Where(c => c.CrabUnitId == report.CrabUnitId).Select(c => c.CrabCode).SingleAsync(ct);
            await audit.WriteAsync("harvest_incident", report.HarvestIncidentId, confirmed ? "confirm_death" : "refuse_death", null,
                new { batch.BatchCode, crabCode, note }, ct);
            var started = false;
            if (confirmed)
            {
                var result = await holding.ConfirmDeathAsync(batch, report, now, ct);
                death = (batch.BatchId, result);
                started = result.StartedSelling;
                outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Đã xác nhận cua chết · Lô {batch.BatchCode}",
                    $"Người kiểm xác nhận cua {crabCode} đã chết. Hộp của con này đã trống.", $"harvest:death-result:{report.HarvestIncidentId}", mail: false);
            }
            else
            {
                outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Chưa xác nhận cua chết · Lô {batch.BatchCode}",
                    $"Người kiểm không xác nhận cua {crabCode} đã chết: {note}. Giữ con cua ở hộp để kiểm tiếp.",
                    $"harvest:death-result:{report.HarvestIncidentId}", EmailTone.Warning, mail: false);
                started = await holding.RefuseDeathAsync(batch, report, now, ct);
            }
            if (started) startedSelling = (batch.OperatorId, batch.BatchCode);
            return true;
        }, ct);
        if (startedSelling is { } s) await grading.NotifyStartedSellingAsync(s.OperatorId, s.BatchCode, ct);
        if (death is { } d) await holding.AfterConfirmedDeathAsync(d.BatchId, d.Result, ct);
        return await ViewOfAsync(incidentId, Viewer.Qc, ct);
    }
}
