using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// Mốc giữa vụ của Lô P có lưu nuôi (quyết định 1A): nhật ký tính tới mốc nửa chu kỳ, ảnh trong 168 giờ trước lần gửi hợp lệ đầu tiên,
/// bộ đó được chốt lại; lúc duyệt đọc đúng bộ đã chốt và chỉ xét lại hiệu lực.
/// </summary>
public sealed partial class DisbursementService
{
    private static readonly TimeSpan PhotoWindow = TimeSpan.FromDays(7);

    /// <summary>Hồ sơ cần lưu cùng thao tác đang làm: lần gửi mới, gửi lại, hoặc dựng lại cho yêu cầu cũ.</summary>
    private sealed record DossierPlan(MidCycleSnapshot Snapshot, DateTimeOffset FirstSubmittedAt, int PreviousVersion);

    private sealed record MidCycleCheck(GateResult? Blocked, DossierPlan? Plan);

    private static MidCycleCheck Blocked(string code, string reason, string? owner) => new(new GateResult(code, reason, owner), null);

    private async Task<MidCycleCheck> CheckMidCycleEvidenceAsync(Batch batch, DisbursementTranche tranche, DateTimeOffset t0, DateTimeOffset now, CancellationToken ct)
    {
        var current = await db.TrancheDossiers.AsNoTracking().Where(d => d.PaymentRecordId == tranche.PaymentRecordId)
            .OrderByDescending(d => d.VersionNo).FirstOrDefaultAsync(ct);
        if (current is not null)
            return await VerifyDossierAsync(batch, MidCycleSnapshot.Parse(current.SnapshotJson), current.FirstSubmittedAt, current.VersionNo, ct);

        if (tranche.Status is not ("Requested" or "NeedsExplanation"))
            return await CollectEvidenceAsync(batch, t0, now, live: true, ct);

        // Yêu cầu gửi trước khi có hồ sơ: dựng lại theo giờ gửi gốc trong nhật ký hệ thống, không lấy giờ duyệt.
        var requestedAt = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "disbursement_tranche" && a.EntityId == tranche.PaymentRecordId && a.ActionType == "request")
            .OrderBy(a => a.AuditId).Select(a => (DateTimeOffset?)a.OccurredAt).FirstOrDefaultAsync(ct);
        return requestedAt is { } at
            ? await CollectEvidenceAsync(batch, t0, at, live: false, ct)
            : Blocked("tranche.dossier_reconciliation", "Không còn giờ gửi gốc để dựng hồ sơ mốc 2; Admin cần đối soát.", "Admin");
    }

    /// <summary>Gom bằng chứng tại thời điểm <paramref name="asOf"/>. <paramref name="live"/>: đang gửi ngay lúc này nên đối chiếu được tồn với hộp.</summary>
    private async Task<MidCycleCheck> CollectEvidenceAsync(Batch batch, DateTimeOffset t0, DateTimeOffset asOf, bool live, CancellationToken ct)
    {
        var mid = HoldingStartPolicy.ComputeMidCycleEligibleAt(t0, batch.CycleDays);
        var from = VietnamDate(t0);
        // Ngày đã hoàn tất theo giờ Việt Nam, dừng trước ngày của mốc nửa chu kỳ.
        var until = VietnamDate(mid is { } m && m < asOf ? m : asOf).AddDays(-1);
        var logs = until < from
            ? []
            : (await db.ProductionLogs.AsNoTracking()
                    .Where(l => l.BatchId == batch.BatchId && l.Source == "Manual" && l.LogDate >= from && l.LogDate <= until)
                    .Select(l => new { l.LogDate, l.CareRecordId }).ToListAsync(ct))
                .GroupBy(l => l.LogDate).Select(g => new DossierLogDay(g.Key, g.Min(x => x.CareRecordId))).OrderBy(l => l.Date).ToList();
        var logged = logs.Select(l => l.Date).ToHashSet();
        var missing = new List<DateOnly>();
        for (var day = from; day <= until; day = day.AddDays(1))
            if (!logged.Contains(day))
                missing.Add(day);
        if (missing.Count > 0)
            return Blocked("tranche.missing_logs",
                $"Thiếu {missing.Count} ngày nhật ký chăm sóc tới mốc (BR-145): {FirstFew([.. missing.Select(d => d.ToString("dd/MM"))])}.", "Operator");

        // "Hộp đang nuôi" tại giờ gửi: cua đã được kiểm phẩm cân tận tay trước đó thì không tính, dù còn chờ giao trong hộp (BR-145).
        var open = await db.BoxAssignments.AsNoTracking()
            .Where(a => a.BatchId == batch.BatchId && a.AssignedAt <= asOf && (a.LeftAt == null || a.LeftAt > asOf)
                && !db.InventoryEvents.Any(e => e.CrabUnitId == a.CrabUnitId && e.EventType == "Graded" && e.OccurredAt <= asOf))
            .Join(db.PhysicalSlots, a => a.SlotId, s => s.SlotId, (a, s) => new { a.InventoryRecordId, a.CrabUnitId, a.SlotId, a.AssignedAt, s.SlotCode })
            .ToListAsync(ct);
        var crabs = await db.CrabUnits.AsNoTracking().Where(c => c.BatchId == batch.BatchId)
            .Select(c => new { c.CrabUnitId, c.CrabCode, c.InventoryStatus }).ToListAsync(ct);
        var alive = crabs.Count(c => c.InventoryStatus is not ("PendingVerification" or "Dead" or "Destroyed" or "Returned" or "Lost"));
        if (live)
        {
            var boxed = open.Select(a => a.CrabUnitId).ToHashSet();
            var unboxed = crabs.Where(c => c.InventoryStatus is "Received" or "Holding" && !boxed.Contains(c.CrabUnitId)).Select(c => c.CrabCode).Order().ToList();
            if (unboxed.Count > 0)
                return Blocked("tranche.crab_without_box", $"Còn {unboxed.Count} con đang nuôi chưa gắn hộp: {FirstFew(unboxed)}.", "Operator");
        }
        if (open.Count == 0 && alive > 0)
            return Blocked("tranche.dossier_reconciliation",
                "Không còn hộp đang nuôi khi gửi mốc 2 nên không chốt được ảnh theo hộp; Admin cần đối soát hồ sơ gốc.", "Admin");

        var photosFrom = asOf - PhotoWindow;
        var slotIds = open.Select(a => a.SlotId).Distinct().ToList();
        var photos = await LoadBoxPhotosAsync(batch.BatchId, slotIds, ct);
        var boxes = open.Select(a => new DossierBox(a.SlotCode, a.SlotId, a.InventoryRecordId, a.CrabUnitId,
                [.. photos.Where(p => p.SlotId == a.SlotId && p.Usable
                        && (p.AssignmentId == null || p.AssignmentId == a.InventoryRecordId)
                        && p.Photo.CapturedAt >= a.AssignedAt && p.Photo.CapturedAt >= photosFrom && p.Photo.CapturedAt <= asOf)
                    .Select(p => p.Photo)]))
            .OrderBy(b => b.SlotCode).ToList();
        var bare = boxes.Where(b => b.Photos.Count == 0).Select(b => b.SlotCode).ToList();
        if (bare.Count > 0)
        {
            var noCrabHint = photos.Any(p => p.NoCrab && p.Photo.CapturedAt >= photosFrom)
                ? " Ảnh mà AI không thấy cua không được tính; hãy kiểm tra hộp và chụp lại."
                : "";
            return Blocked("tranche.missing_box_photos",
                $"Còn {bare.Count} hộp chưa có ảnh thiết bị hoặc ảnh bằng chứng hợp lệ trong 7 ngày qua (BR-145): {FirstFew(bare)}.{noCrabHint}", "Operator");
        }

        var snapshot = new MidCycleSnapshot(t0, mid, from, until, photosFrom, asOf, batch.CycleDays, alive,
            batch.FundedQuantity ?? batch.SeedQuantity, logs, boxes, []);
        return new(null, new DossierPlan(snapshot, asOf, 0));
    }

    /// <summary>Đọc đúng bộ đã chốt: không đòi thêm ngày, không trượt khoảng ảnh, nhưng ảnh bị bác hay nhật ký bị mất vẫn chặn.</summary>
    private async Task<MidCycleCheck> VerifyDossierAsync(Batch batch, MidCycleSnapshot snapshot, DateTimeOffset firstSubmittedAt, int version, CancellationToken ct)
    {
        var logIds = snapshot.Logs.Select(l => l.LogId).ToList();
        var stillThere = await db.ProductionLogs.CountAsync(l => l.BatchId == batch.BatchId && l.Source == "Manual" && logIds.Contains(l.CareRecordId), ct);
        if (stillThere < logIds.Count)
            return Blocked("tranche.missing_logs", $"{logIds.Count - stillThere} nhật ký đã chốt lúc gửi không còn; Admin cần đối soát.", "Admin");

        var photos = await LoadBoxPhotosAsync(batch.BatchId, [.. snapshot.Boxes.Select(b => b.SlotId).Distinct()], ct);
        var supplements = new List<long>();
        var lost = new List<string>();
        foreach (var box in snapshot.Boxes)
        {
            if (box.Photos.Any(stored => photos.Any(p => p.Usable && p.Photo.Source == stored.Source && p.Photo.Id == stored.Id))) continue;
            // Ảnh gốc bị bác: chỉ nhận ảnh được gửi thay đúng ảnh đó (ghi vào hồ sơ là bổ sung, không giả làm ảnh của kỳ gốc).
            var submitted = box.Photos.Where(p => p.Source == "Evidence").Select(p => p.Id).ToHashSet();
            var replacement = photos.FirstOrDefault(p => p.Usable && p.SlotId == box.SlotId && p.ParentEvidenceId is { } parent && submitted.Contains(parent)
                && (p.AssignmentId == null || p.AssignmentId == box.AssignmentId));
            if (replacement is null) lost.Add(box.SlotCode);
            else supplements.Add(replacement.Photo.Id);
        }
        if (lost.Count > 0)
            return Blocked("tranche.dossier_evidence_rejected",
                $"Ảnh đã chốt lúc gửi của {lost.Count} hộp không còn hợp lệ: {FirstFew(lost)}. Hộ nuôi gửi ảnh thay cho đúng ảnh đó.", "Operator");

        return new(null, new DossierPlan(snapshot with { SupplementEvidenceIds = supplements }, firstSubmittedAt, version));
    }

    private sealed record BoxPhoto(long SlotId, long? AssignmentId, long? ParentEvidenceId, bool Usable, bool NoCrab, DossierPhoto Photo);

    /// <summary>Ảnh thiết bị và ảnh bằng chứng của các hộp, đã đánh dấu tấm nào dùng được (chưa lọc theo thời gian).</summary>
    private async Task<List<BoxPhoto>> LoadBoxPhotosAsync(long batchId, List<long> slotIds, CancellationToken ct)
    {
        var evidences = await db.Evidences.AsNoTracking()
            .Where(e => e.BatchId == batchId && e.SlotId != null && slotIds.Contains(e.SlotId.Value))
            .Select(e => new
            {
                e.EvidenceRecordId, SlotId = e.SlotId!.Value, e.ReviewStatus, e.EvidenceKind, e.BoxAssignmentId, e.CapturedAt, e.FileUri, e.Sha256,
                e.SourceDeviceImageId, e.ParentEvidenceId,
                // Ảnh AI kết luận không có cua không chứng minh được con cua trong hộp, trừ khi người thẩm định đã xem và cho đạt.
                NoCrab = e.EvidenceDetections.OrderByDescending(d => d.DetectedAt).Select(d => d.CrabDetected).FirstOrDefault() == false
                    && !e.EvidenceReviews.Any(r => r.Verdict == "Pass"),
            })
            .ToListAsync(ct);
        var bad = evidences.Where(e => e.ReviewStatus is "Rejected" or "Flagged").ToList();
        var badDeviceIds = bad.Where(e => e.SourceDeviceImageId != null).Select(e => e.SourceDeviceImageId!.Value).ToHashSet();
        var badUris = bad.Where(e => !string.IsNullOrEmpty(e.FileUri)).Select(e => (e.SlotId, e.FileUri)).ToHashSet();
        var badHashes = bad.Where(e => !string.IsNullOrEmpty(e.Sha256)).Select(e => (e.SlotId, e.Sha256)).ToHashSet();

        var images = await db.DeviceImages.AsNoTracking()
            .Where(i => slotIds.Contains(i.SlotId) && (i.BatchId == null || i.BatchId == batchId) && i.CrabDetected != false)
            .Select(i => new { i.DeviceRecordId, i.SlotId, i.CapturedAt, i.FileUri, i.Sha256 })
            .ToListAsync(ct);
        var fromDevices = images.Select(i => new BoxPhoto(i.SlotId, null, null,
            !badDeviceIds.Contains(i.DeviceRecordId) && !badUris.Contains((i.SlotId, i.FileUri)) && !badHashes.Contains((i.SlotId, i.Sha256)),
            false, new DossierPhoto("DeviceImage", i.DeviceRecordId, i.CapturedAt, i.Sha256)));
        var fromEvidence = evidences.Where(e => e.CapturedAt != null).Select(e => new BoxPhoto(e.SlotId, e.BoxAssignmentId, e.ParentEvidenceId,
            e.ReviewStatus is "Accepted" or "Watch" && !e.NoCrab && e.EvidenceKind != "ScaleTicket" && e.EvidenceKind != "Mortality",
            e.NoCrab, new DossierPhoto("Evidence", e.EvidenceRecordId, e.CapturedAt!.Value, e.Sha256)));
        return [.. fromDevices, .. fromEvidence];
    }

    private void StoreDossier(Batch batch, DisbursementTranche tranche, DossierPlan plan, string source, DateTimeOffset submittedAt)
        => db.TrancheDossiers.Add(new TrancheDossier
        {
            PaymentRecordId = tranche.PaymentRecordId, BatchId = batch.BatchId, VersionNo = plan.PreviousVersion + 1, SubmittedBy = me.UserId,
            SubmittedAt = submittedAt, FirstSubmittedAt = plan.FirstSubmittedAt, Source = source, SnapshotJson = plan.Snapshot.ToJson(),
        });

    private static DateOnly VietnamDate(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(Vietnam).DateTime);
}
