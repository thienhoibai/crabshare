using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>Hộp trống: người kiểm báo kèm ảnh, người nuôi giải trình, Admin kết luận. Người báo không tự kết luận.</summary>
public sealed partial class HarvestVisitService
{
    private (long OperatorId, string BatchCode)? startedSelling;

    private Task<HarvestIncident?> OpenMissingAsync(long crabUnitId, CancellationToken ct)
        => db.HarvestIncidents.SingleOrDefaultAsync(i => i.CrabUnitId == crabUnitId && i.Kind == HarvestIncidentKinds.MissingCrab &&
            (i.Status == "Open" || i.Status == "AwaitingDeathRecord"), ct);

    public async Task<HarvestIncidentView> ReportMissingAsync(string batchCode, MissingCrabRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (req.Photo is null)
            throw new BusinessRuleException("harvest.photo_required", "Chụp ảnh hộp trống, thấy rõ mã hộp.");
        var image = await images.ReadAsync(req.Photo, ct);
        var code = req.CrabCode.Trim().ToUpperInvariant();
        var seenSlot = req.SlotCode.Trim();
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        var id = await WriteAsync(async () =>
        {
            var batch = await BatchAsync(batchCode, ct);
            var mine = await MineAsync(batch, ct);
            var now = clock.GetUtcNow();
            if (!HarvestQcGate.Applies(batch) || batch.Status is not ("Harvesting" or "Liquidating"))
                throw new BusinessRuleException("harvest.not_running", "Chỉ báo hộp trống trong buổi kiểm thu hoạch đang diễn ra.");
            await HarvestQcGate.RequireWriteAsync(db, batch, mine, now, allowPaused: false, ct);

            var notReportable = new BusinessRuleException("harvest.crab_not_reportable",
                "Con cua này không còn ở trạng thái chờ cân trong hộp. Đối chiếu lại mã cua và hộp.");
            var crab = await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == code && c.BatchId == batch.BatchId, ct);
            if (crab is null || crab.InventoryStatus != "Holding") throw notReportable;
            // Gửi lại vì mất mạng: trả đúng sự cố đã ghi.
            if (await OpenMissingAsync(crab.CrabUnitId, ct) is { } existing) return existing.HarvestIncidentId;
            // Mỗi con chỉ có một việc chờ kết luận: người nuôi đã báo chết thì kết luận báo cáo đó trước.
            if (await HarvestQcGate.UnderVerification(db).AnyAsync(i => i.CrabUnitId == crab.CrabUnitId, ct))
                throw new BusinessRuleException("harvest.crab_not_reportable",
                    "Người nuôi đã báo con cua này chết. Nếu hộp trống, chọn Không xác nhận ở báo cáo đó rồi báo không thấy cua.");
            var box = await db.BoxAssignments.SingleOrDefaultAsync(a => a.CrabUnitId == crab.CrabUnitId && a.BatchId == batch.BatchId && a.LeftAt == null, ct);
            if (box is null || !await db.PhysicalSlots.AnyAsync(s => s.SlotId == box.SlotId && s.SlotCode == seenSlot, ct) ||
                await db.MeasurementSessions.AnyAsync(s => s.CrabUnitId == crab.CrabUnitId && (s.Status == "Open" || s.Status == "Received"), ct) ||
                await db.GradeDecisions.AnyAsync(d => d.CrabUnitId == crab.CrabUnitId && d.IsCurrent, ct))
                throw notReportable;

            await using var stream = new MemoryStream(image.Bytes, writable: false);
            var photo = await files.SaveAsync(stream, "missing" + image.Extension, image.ContentType, $"harvest/{now:yyyy/MM}", ct);
            var visit = await db.HarvestVisits.SingleAsync(v => v.BatchId == batch.BatchId, ct);
            var incident = new HarvestIncident
            {
                BatchId = batch.BatchId, Kind = HarvestIncidentKinds.MissingCrab, Status = "Open", Severity = "Urgent", OpenedAt = now,
                AssignmentId = mine.QcRecordId, ScheduleVersion = visit.ScheduleVersion, CrabUnitId = crab.CrabUnitId,
                BoxAssignmentId = box.InventoryRecordId, ReportedBy = me.UserId, ReporterRole = "Qc", Note = note,
                PhotoUri = photo.Uri, PhotoType = photo.ContentType, ExplanationDueAt = now + HarvestQcRules.ExplanationWindow,
                DueAt = now + HarvestQcRules.ExplanationWindow + HarvestQcRules.AdminDecisionWindow, LastRemindedAt = now, UpdatedAt = now,
            };
            db.HarvestIncidents.Add(incident);
            await db.SaveChangesAsync(ct);
            outbox.ToAdmins($"Không tìm thấy cua {crab.CrabCode} · Lô {batch.BatchCode}", "Người kiểm báo hộp trống, kèm ảnh. Cần xác minh.",
                $"harvest:missing:{incident.HarvestIncidentId}", EmailTone.Danger);
            outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Cần giải trình hộp trống · Lô {batch.BatchCode}",
                $"Người kiểm không thấy cua {crab.CrabCode} trong hộp. Trả lời trên trang Lô trong 24 giờ.",
                $"harvest:missing:{incident.HarvestIncidentId}", EmailTone.Warning);
            await audit.WriteAsync("harvest_incident", incident.HarvestIncidentId, "report_missing", null, new { batch.BatchCode, crab.CrabCode }, ct);
            return incident.HarvestIncidentId;
        }, ct);
        return await ViewOfAsync(id, Viewer.Qc, ct);
    }

    private async Task<HarvestIncidentView> ViewOfAsync(long incidentId, Viewer viewer, CancellationToken ct)
    {
        var row = await db.HarvestIncidents.AsNoTracking().SingleAsync(i => i.HarvestIncidentId == incidentId, ct);
        return (await ViewsAsync([row], viewer, ct))[0];
    }

    public async Task<HarvestIncidentView> ExplainAsync(long incidentId, HarvestExplanationRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        var image = req.Photo is null ? null : await images.ReadAsync(req.Photo, ct);
        await WriteAsync(async () =>
        {
            var incident = await db.HarvestIncidents.SingleOrDefaultAsync(i => i.HarvestIncidentId == incidentId, ct)
                ?? throw new NotFoundException("harvest.incident_not_found", "Không tìm thấy sự cố.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == incident.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (incident.Kind != HarvestIncidentKinds.MissingCrab || incident.Status != "Open")
                throw new ConflictException("harvest.incident_closed", "Sự cố đã được xử lý hoặc không cần giải trình.");
            if (req.Choice == "Other" && note is null)
                throw new BusinessRuleException("harvest.note_required", "Mô tả ngắn điều đã xảy ra.");
            var now = clock.GetUtcNow();
            if (image is not null)
            {
                await using var stream = new MemoryStream(image.Bytes, writable: false);
                var photo = await files.SaveAsync(stream, "explain" + image.Extension, image.ContentType, $"harvest/{now:yyyy/MM}", ct);
                incident.ExplanationPhotoUri = photo.Uri;
                incident.ExplanationPhotoType = photo.ContentType;
            }
            incident.ExplanationChoice = req.Choice;
            incident.ExplanationNote = note;
            incident.ExplainedBy = me.UserId;
            incident.ExplainedAt = now;
            // Hạn của Admin tính từ lúc nhận giải trình hoặc lúc hết hạn giải trình, tuỳ thời điểm nào đến trước.
            var from = incident.ExplanationDueAt is { } limit && limit < now ? limit : now;
            incident.DueAt = from + HarvestQcRules.AdminDecisionWindow;
            incident.OverdueAt = null;
            incident.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            outbox.ToAdmins($"Người nuôi đã giải trình hộp trống · Lô {batch.BatchCode}", note ?? "Xem giải trình và kết luận.",
                $"harvest:explained:{incident.HarvestIncidentId}:{now.ToUnixTimeSeconds()}");
            await audit.WriteAsync("harvest_incident", incident.HarvestIncidentId, "explain", null, new { req.Choice, note }, ct);
            return true;
        }, ct);
        return await ViewOfAsync(incidentId, Viewer.Farmer, ct);
    }

    /// <summary>Ảnh hộp trống hoặc ảnh giải trình: chỉ Admin, người kiểm của Lô và hộ nuôi của Lô.</summary>
    public async Task<(Stream Content, string ContentType)> PhotoAsync(long incidentId, string? which, CancellationToken ct)
    {
        var incident = await db.HarvestIncidents.AsNoTracking().SingleOrDefaultAsync(i => i.HarvestIncidentId == incidentId, ct)
            ?? throw new NotFoundException("harvest.incident_not_found", "Không tìm thấy sự cố.");
        await ViewerAsync(await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == incident.BatchId, ct), ct);
        var (uri, type) = which == "explanation"
            ? (incident.ExplanationPhotoUri, incident.ExplanationPhotoType)
            : (incident.PhotoUri, incident.PhotoType);
        if (uri is null) throw new NotFoundException("harvest.photo_not_found", "Sự cố này chưa có ảnh.");
        return (await files.OpenReadAsync(uri, ct), type ?? "image/jpeg");
    }

    private void RequireStillVerifying(HarvestIncident incident)
    {
        if (incident.Status is not ("Open" or "AwaitingDeathRecord"))
            throw new ConflictException("harvest.incident_closed", "Sự cố đã được xử lý. Tải lại danh sách.");
    }

    /// <summary>Kết luận của Admin cho hộp trống.</summary>
    private async Task ConcludeAsync(Batch batch, HarvestIncident incident, HarvestResolveRequest req, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (req.Action == "FoundAfterLost")
        {
            if (incident.Resolution != "Lost")
                throw new ConflictException("harvest.incident_closed", "Chỉ dùng cho con đã kết luận thất thoát.");
            var found = RequireNote(req.Note);
            // Không tự đưa lại vào tồn bán: đã có nghĩa vụ tài chính nên chuyển đối soát có truy vết.
            incident.Resolution = "FoundAfterLost";
            incident.ResolutionNote = found is { Length: > 500 } ? found[..500] : found;
            incident.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            outbox.ToAdmins($"Cần đối soát: tìm thấy cua đã báo mất · Lô {batch.BatchCode}", found,
                $"harvest:reconcile:{incident.HarvestIncidentId}", EmailTone.Warning);
            return;
        }
        if (req.Action == "Found") RequireStillVerifying(incident);
        else RequireOpen(incident);
        var note = RequireNote(req.Note);
        switch (req.Action)
        {
            case "Found":
                HarvestPlanner.Close(incident, "Found", me.UserId, note, req.Cause, now);
                await db.SaveChangesAsync(ct);
                if (await HarvestQcGate.CurrentAsync(db, batch.BatchId, ct) is { } current)
                    outbox.ToQc(current.QcUserId, batch.BatchCode, $"Đã tìm thấy cua · Lô {batch.BatchCode}", "Con cua trở lại danh sách chờ cân.",
                        $"harvest:found:{incident.HarvestIncidentId}");
                break;
            case "RequestInfo":
                if (req.FollowUpAt is not { } follow || follow <= now)
                    throw new BusinessRuleException("harvest.invalid_time", "Nhập hạn bổ sung sau thời điểm hiện tại.");
                incident.DueAt = follow;
                incident.ExplanationDueAt = follow;
                incident.ExplanationOverdueAt = null;
                incident.OverdueAt = null;
                incident.ExplainedAt = null;
                incident.AcknowledgedAt = now;
                incident.AcknowledgedBy = me.UserId;
                incident.ResolutionNote = note;
                incident.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Cần bổ sung giải trình · Lô {batch.BatchCode}", note,
                    $"harvest:more-info:{incident.HarvestIncidentId}:{follow.ToUnixTimeSeconds()}", EmailTone.Warning);
                break;
            case "RecordDeath":
                incident.Status = "AwaitingDeathRecord";
                incident.ResolutionNote = note;
                incident.DueAt = now + HarvestQcRules.AdminDecisionWindow;
                incident.OverdueAt = null;
                incident.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Ghi nhận cua chết · Lô {batch.BatchCode}",
                    "Quản trị viên xác định cua đã chết. Ghi nhận chết kèm ảnh trên trang Lô.", $"harvest:record-death:{incident.HarvestIncidentId}");
                break;
            default:
                await ConfirmLostAsync(batch, incident, note, req.Cause, now, ct);
                break;
        }
    }

    /// <summary>Trạng thái tồn cuối riêng: không phải cua chết, không tạo quyết định phân hạng giả.</summary>
    private async Task ConfirmLostAsync(Batch batch, HarvestIncident incident, string note, string? cause, DateTimeOffset now, CancellationToken ct)
    {
        var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == incident.CrabUnitId, ct);
        if (crab.InventoryStatus != "Holding")
            throw new ConflictException("harvest.crab_changed", "Trạng thái con cua đã đổi. Đối chiếu lại trước khi kết luận.");
        crab.InventoryStatus = "Lost";
        crab.UpdatedAt = now;
        var box = await db.BoxAssignments.SingleOrDefaultAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null, ct);
        if (box is not null)
        {
            box.LeftAt = now;
            box.LeaveReason = "Lost";
        }
        db.InventoryEvents.Add(new InventoryEvent
        {
            CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = "Lost", OccurredAt = now, Source = "App", SlotId = box?.SlotId,
            Reason = note is { Length: > 300 } ? note[..300] : note, ActorId = me.UserId, CreatedAt = now,
        });
        HarvestPlanner.Close(incident, "Lost", me.UserId, note, cause, now);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("crab_unit", crab.CrabUnitId, "lost", new { status = "Holding" }, new { crab.CrabCode, note, incident.HarvestIncidentId }, ct);
        outbox.ToFarmer(batch.OperatorId, batch.BatchCode, $"Đã kết luận thất thoát · Lô {batch.BatchCode}",
            $"Cua {crab.CrabCode} được ghi nhận thất thoát. {note}", $"harvest:lost:{incident.HarvestIncidentId}", EmailTone.Warning);
        // Có thể là con cuối đang chờ: đánh giá hoàn tất ngay, không đợi thêm lần duyệt nào.
        if (await grading.EvaluateCompletionAsync(batch, now, ct)) startedSelling = (batch.OperatorId, batch.BatchCode);
    }
}
