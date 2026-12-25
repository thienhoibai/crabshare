using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence;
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

    /// <summary>Hồ sơ cần lưu cùng thao tác đang làm: lần gửi mới, gửi lại, kết luận của Admin, hoặc dựng lại cho yêu cầu cũ.</summary>
    private sealed record DossierPlan(MidCycleSnapshot Snapshot, DateTimeOffset FirstSubmittedAt, int PreviousVersion, string? Source = null);

    /// <summary>Một chỗ vướng của hồ sơ. Items là ngày nhật ký, mã hộp hoặc mã bằng chứng, để kết luận của Admin chỉ gỡ đúng phần đã xét.</summary>
    private sealed record DossierIssue(string Code, IReadOnlyList<string> Items, string Reason, string Owner);

    private sealed record MidCycleCheck(IReadOnlyList<DossierIssue> Issues, DossierPlan Plan);

    private const string DossierReconciliation = "tranche.dossier_reconciliation";

    /// <summary>Ghi một chỗ vướng, trừ những mục Admin đã kết luận là đủ căn cứ. Hết mục thì không còn vướng.</summary>
    private static void AddIssue(List<DossierIssue> issues, DossierConclusion? conclusion, string code, IEnumerable<string> items, string owner,
        Func<IReadOnlyList<string>, string> reason)
    {
        var accepted = conclusion?.Accepted.Where(a => a.Code == code).SelectMany(a => a.Items).ToHashSet() ?? [];
        var left = items.Where(i => !accepted.Contains(i)).ToList();
        if (left.Count > 0) issues.Add(new DossierIssue(code, left, reason(left), owner));
    }

    private static IEnumerable<string> Keys(IEnumerable<DateOnly> days) => days.Select(d => d.ToString("yyyy-MM-dd"));

    private static string Days(IReadOnlyList<string> keys) => FirstFew([.. keys.Select(d => DateOnly.ParseExact(d, "yyyy-MM-dd").ToString("dd/MM"))]);

    /// <param name="concluding">Admin đang kết luận: mốc chưa từng gửi được xét tại lúc bắt đầu thu hoạch, lần cuối cua còn trong hộp.</param>
    private async Task<MidCycleCheck> CheckMidCycleEvidenceAsync(Batch batch, DisbursementTranche tranche, DateTimeOffset t0, DateTimeOffset now, bool concluding,
        CancellationToken ct)
    {
        var stored = await db.TrancheDossiers.AsNoTracking().Where(d => d.PaymentRecordId == tranche.PaymentRecordId)
            .OrderByDescending(d => d.VersionNo).FirstOrDefaultAsync(ct);
        if (stored is not null) return await VerifyDossierAsync(batch, stored, ct);

        if (tranche.Status == "Planned")
            return await CollectEvidenceAsync(batch, t0, concluding ? batch.HarvestStartedAt ?? now : now, live: !concluding, ct);

        // Yêu cầu gửi trước khi có hồ sơ: dựng lại theo giờ gửi gốc trong nhật ký hệ thống, không lấy giờ duyệt.
        var requestedAt = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "disbursement_tranche" && a.EntityId == tranche.PaymentRecordId && a.ActionType == "request")
            .OrderBy(a => a.AuditId).Select(a => (DateTimeOffset?)a.OccurredAt).FirstOrDefaultAsync(ct);
        var check = await CollectEvidenceAsync(batch, t0, requestedAt ?? tranche.RequestedAt ?? now, live: false, ct);
        return requestedAt is not null ? check : check with
        {
            Issues = [new DossierIssue(DossierReconciliation, ["submitted_at"], "Không còn giờ gửi gốc để dựng hồ sơ mốc 2; Admin cần đối soát.", "Admin"), .. check.Issues],
        };
    }

    /// <summary>Gom bằng chứng tại thời điểm <paramref name="asOf"/>. <paramref name="live"/>: đang gửi ngay lúc này nên đối chiếu được tồn với hộp.</summary>
    private async Task<MidCycleCheck> CollectEvidenceAsync(Batch batch, DateTimeOffset t0, DateTimeOffset asOf, bool live, CancellationToken ct)
    {
        var mid = HoldingStartPolicy.ComputeMidCycleEligibleAt(t0, batch.CycleDays);
        var from = VietnamDate(t0);
        // Ngày đã hoàn tất theo giờ Việt Nam, dừng trước ngày của mốc nửa chu kỳ.
        var until = MidCycleJournal.LastDay(t0, batch.CycleDays, asOf);
        var logs = until < from
            ? []
            : (await db.ProductionLogs.AsNoTracking()
                    .Where(l => l.BatchId == batch.BatchId && l.Source == "Manual" && l.LogDate >= from && l.LogDate <= until)
                    .Select(l => new { l.LogDate, l.CareRecordId }).ToListAsync(ct))
                .GroupBy(l => l.LogDate).Select(g => new DossierLogDay(g.Key, g.Min(x => x.CareRecordId))).OrderBy(l => l.Date).ToList();
        var issues = new List<DossierIssue>();
        AddIssue(issues, null, "tranche.missing_logs", Keys(MidCycleJournal.Missing(from, until, logs.Select(l => l.Date).ToHashSet())), "Operator",
            days => $"Thiếu {days.Count} ngày nhật ký chăm sóc tới mốc (BR-145): {Days(days)}.");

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
            AddIssue(issues, null, "tranche.crab_without_box",
                crabs.Where(c => c.InventoryStatus is "Received" or "Holding" && !boxed.Contains(c.CrabUnitId)).Select(c => c.CrabCode).Order(), "Operator",
                codes => $"Còn {codes.Count} con đang nuôi chưa gắn hộp: {FirstFew(codes)}.");
        }
        AddNoBoxIssue(issues, null, open.Count);

        var photosFrom = asOf - PhotoWindow;
        var slotIds = open.Select(a => a.SlotId).Distinct().ToList();
        var photos = await LoadBoxPhotosAsync(batch.BatchId, slotIds, ct);
        var boxes = open.Select(a => new DossierBox(a.SlotCode, a.SlotId, a.InventoryRecordId, a.CrabUnitId,
                [.. photos.Where(p => p.SlotId == a.SlotId && p.Usable
                        && (p.AssignmentId == null || p.AssignmentId == a.InventoryRecordId)
                        && p.Photo.CapturedAt >= a.AssignedAt && p.Photo.CapturedAt >= photosFrom && p.Photo.CapturedAt <= asOf)
                    .Select(p => p.Photo)]))
            .OrderBy(b => b.SlotCode).ToList();
        var noCrabHint = photos.Any(p => p.NoCrab && p.Photo.CapturedAt >= photosFrom)
            ? $" Ảnh mà AI không thấy cua không được tính{(live ? "; hãy kiểm tra hộp và chụp lại" : "")}."
            : "";
        AddBareBoxIssue(issues, null, boxes, live ? "trong 7 ngày qua" : $"trong 7 ngày trước {asOf.ToOffset(Vietnam):HH:mm dd/MM/yyyy}", noCrabHint);

        var snapshot = new MidCycleSnapshot(t0, mid, from, until, photosFrom, asOf, batch.CycleDays, alive,
            batch.FundedQuantity ?? batch.SeedQuantity, logs, boxes, []);
        return new(issues, new DossierPlan(snapshot, asOf, 0));
    }

    private static void AddNoBoxIssue(List<DossierIssue> issues, DossierConclusion? conclusion, int boxes)
        => AddIssue(issues, conclusion, DossierReconciliation, boxes == 0 ? ["boxes"] : [], "Admin",
            _ => "Không còn hộp đang nuôi khi gửi mốc 2 nên không chốt được ảnh theo hộp; Admin cần đối soát hồ sơ gốc.");

    private static void AddBareBoxIssue(List<DossierIssue> issues, DossierConclusion? conclusion, IEnumerable<DossierBox> boxes, string window, string hint = "")
        => AddIssue(issues, conclusion, "tranche.missing_box_photos", boxes.Where(b => b.Photos.Count == 0).Select(b => b.SlotCode), "Operator",
            slots => $"Còn {slots.Count} hộp chưa có ảnh thiết bị hoặc ảnh bằng chứng hợp lệ {window} (BR-145): {FirstFew(slots)}.{hint}");

    /// <summary>Đọc đúng bộ đã chốt: không đòi thêm ngày, không trượt khoảng ảnh, nhưng ảnh bị bác hay nhật ký bị mất vẫn chặn.</summary>
    private async Task<MidCycleCheck> VerifyDossierAsync(Batch batch, TrancheDossier stored, CancellationToken ct)
    {
        var snapshot = MidCycleSnapshot.Parse(stored.SnapshotJson);
        var issues = new List<DossierIssue>();
        var logIds = snapshot.Logs.Select(l => l.LogId).ToList();
        var stillThere = await db.ProductionLogs.Where(l => l.BatchId == batch.BatchId && l.Source == "Manual" && logIds.Contains(l.CareRecordId))
            .Select(l => l.CareRecordId).ToListAsync(ct);
        AddIssue(issues, snapshot.Conclusion, "tranche.missing_logs",
            Keys(MidCycleJournal.Missing(snapshot.JournalFrom, snapshot.JournalTo, snapshot.Logs.Where(l => stillThere.Contains(l.LogId)).Select(l => l.Date).ToHashSet())),
            "Admin", days => $"Hồ sơ đã chốt lúc gửi thiếu {days.Count} ngày nhật ký: {Days(days)}. Admin cần đối soát.");
        AddNoBoxIssue(issues, snapshot.Conclusion, snapshot.Boxes.Count);
        AddBareBoxIssue(issues, snapshot.Conclusion, snapshot.Boxes, "trong 7 ngày trước lúc gửi");

        var photos = await LoadBoxPhotosAsync(batch.BatchId, [.. snapshot.Boxes.Select(b => b.SlotId).Distinct()], ct);
        var stayIds = snapshot.Boxes.Select(b => b.AssignmentId).ToList();
        var stays = await db.BoxAssignments.AsNoTracking().Where(a => stayIds.Contains(a.InventoryRecordId))
            .ToDictionaryAsync(a => a.InventoryRecordId, a => new { a.AssignedAt, a.LeftAt }, ct);
        var supplements = new List<long>();
        var lost = new List<string>();
        foreach (var box in snapshot.Boxes.Where(b => b.Photos.Count > 0))
        {
            if (box.Photos.Any(kept => photos.Any(p => p.Usable && p.Photo.Source == kept.Source && p.Photo.Id == kept.Id))) continue;
            // Ảnh gốc bị bác: chỉ nhận ảnh được gửi thay đúng ảnh đó (ghi vào hồ sơ là bổ sung, không giả làm ảnh của kỳ gốc) và chụp khi con cua
            // còn trong hộp. Ảnh hộp trống chụp sau khi xuất cua không chứng minh được gì cho kỳ giữa vụ.
            var submitted = box.Photos.Where(p => p.Source == "Evidence").Select(p => p.Id).ToHashSet();
            var stay = stays.GetValueOrDefault(box.AssignmentId);
            var replacement = photos.FirstOrDefault(p => p.Usable && p.SlotId == box.SlotId && p.ParentEvidenceId is { } parent && submitted.Contains(parent)
                && (p.AssignmentId == null || p.AssignmentId == box.AssignmentId)
                && stay is not null && p.Photo.CapturedAt >= stay.AssignedAt && (stay.LeftAt == null || p.Photo.CapturedAt < stay.LeftAt));
            if (replacement is null) lost.Add(box.SlotCode);
            else supplements.Add(replacement.Photo.Id);
        }
        AddIssue(issues, snapshot.Conclusion, "tranche.dossier_evidence_rejected", lost, "Operator", slots =>
            $"Ảnh đã chốt lúc gửi của {slots.Count} hộp không còn hợp lệ: {FirstFew(slots)}. Hộ nuôi gửi ảnh thay cho đúng ảnh đó khi cua còn trong hộp; cua đã rời hộp thì Admin kết luận.");

        return new(issues, new DossierPlan(snapshot with { SupplementEvidenceIds = supplements }, stored.FirstSubmittedAt, stored.VersionNo, stored.Source));
    }

    /// <summary>
    /// Ảnh thả đã dùng để duyệt mốc 1 mà về sau bị bác hoặc gắn cờ (GN13), chung cho xét mốc 2 và gửi lệnh mốc 2. Ảnh bị bác mà Admin đã
    /// kết luận trong hồ sơ mốc 2 thì không tính nữa; ảnh đang gắn cờ luôn phải chờ người thẩm định.
    /// </summary>
    internal static async Task<List<(long Id, bool Flagged)>> BadM1EvidenceAsync(AppDbContext db, long batchId, long? receiptTrancheId, long midCycleTrancheId,
        CancellationToken ct)
    {
        var stocking = db.BoxAssignments.Where(a => a.BatchId == batchId && a.Reason == "Stock" && a.LeaveReason != "Returned" && a.EvidenceId != null)
            .Select(a => a.EvidenceId!.Value);
        var bad = await db.Evidences.AsNoTracking()
            .Where(e => e.BatchId == batchId && (e.ReviewStatus == "Rejected" || e.ReviewStatus == "Flagged")
                && ((receiptTrancheId != null && e.ReleasedForTrancheId == receiptTrancheId) || stocking.Contains(e.EvidenceRecordId)))
            .OrderBy(e => e.EvidenceRecordId).Select(e => new { e.EvidenceRecordId, Flagged = e.ReviewStatus == "Flagged" }).ToListAsync(ct);
        if (bad.Count == 0) return [];
        var accepted = (await LastConclusionAsync(db, midCycleTrancheId, ct))?.Accepted.Where(a => a.Code == M1EvidenceRejected).SelectMany(a => a.Items).ToHashSet() ?? [];
        return [.. bad.Where(e => e.Flagged || !accepted.Contains($"{e.EvidenceRecordId}")).Select(e => (e.EvidenceRecordId, e.Flagged))];
    }

    private const string M1EvidenceRejected = "tranche.m1_evidence_rejected";

    private static async Task<DossierConclusion?> LastConclusionAsync(AppDbContext db, long trancheId, CancellationToken ct)
        => await db.TrancheDossiers.AsNoTracking().Where(d => d.PaymentRecordId == trancheId).OrderByDescending(d => d.VersionNo).Select(d => d.SnapshotJson)
            .FirstOrDefaultAsync(ct) is { } json ? MidCycleSnapshot.Parse(json).Conclusion : null;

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
