using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Evidence;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public sealed class SiteVisitReportRequest
{
    [Required, Range(typeof(decimal), "-90", "90")] public decimal? Latitude { get; set; }
    [Required, Range(typeof(decimal), "-180", "180")] public decimal? Longitude { get; set; }
    /// <summary>Mã các hộp đã xem, cách nhau bằng dấu phẩy.</summary>
    [Required, StringLength(4000, MinimumLength = 4)] public string BoxCodes { get; set; } = "";
    [Range(0, 100000)] public int CrabsSeen { get; set; }
    /// <summary>Mã các hộp mở ra không thấy cua, cách nhau bằng dấu phẩy. Bỏ trống thì lần sau phải kiểm lại mọi hộp của biên bản có thiếu cua.</summary>
    [StringLength(4000)] public string? MissingBoxCodes { get; set; }
    [Required, StringLength(1000, MinimumLength = 3)] public string Findings { get; set; } = "";
    /// <summary>Bắt buộc khi nộp sau khi khung giờ thăm đã kết thúc.</summary>
    [StringLength(300)] public string? LateReason { get; set; }
    /// <summary>Ảnh chụp tại trại trong ứng dụng.</summary>
    [Required] public IFormFile? Photo { get; set; }
}

public sealed record SiteVisitReportResponse(string ReportNo, string BatchCode, long QcUserId, DateTimeOffset VisitedAt, decimal Latitude, decimal Longitude,
    int? DistanceToFarmM, IReadOnlyList<string> BoxCodes, int CrabsSeen, string Findings,
    string VisitPurpose = "MidCycle", string VisitOutcome = "Normal", long? GoodsReceiptId = null,
    IReadOnlyList<string>? MissingBoxCodes = null, string? LateReason = null);

/// <summary>
/// Biên bản thăm trại (BR-233): Nhân viên kiểm phẩm được phân ngẫu nhiên lập tại trại trong ứng dụng, kèm ảnh có vị trí, giờ máy chủ và số hộp;
/// là bằng chứng của mốc giải ngân giữa vụ hoặc xác minh thực địa phiếu từ xa. Vị trí phải ở trại (không quá 2 km từ địa điểm trại đã khai).
/// </summary>
public sealed class SiteVisitService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, QcAssignmentService qc, BatchAccess access,
    PartyDirectory parties, EvidenceImageProcessor images, IFileStorage files, MidCycleVisitScheduler scheduler, ILogger<SiteVisitService> log,
    IWorkflowEmailNotifier? emailNotifier = null, IAlertRaiser? alerts = null)
{
    public const int MaxDistanceM = 2000;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<QcTaskResponse> AssignAsync(string batchCode, CancellationToken ct)
    {
        if (await ScheduledAssignAsync(batchCode, ct) is { } scheduled) return scheduled;
        var assigned = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await db.Batches.SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                        ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            if (batch.BatchMode != "P" || batch.Status is not ("InProduction" or "Harvesting"))
                throw new BusinessRuleException("sitevisit.not_applicable", "Thăm trại giữa vụ áp dụng cho lô P đang nuôi (BR-233).");
            var (assignment, created) = await qc.AssignWithStatusAsync(QcAssignmentKinds.SiteVisit, batch.BatchId, "Batch", batch.BatchId, null, ct);
            if (string.IsNullOrWhiteSpace(assignment.SchedulePurpose))
            {
                assignment.SchedulePurpose = "MidCycle";
                await db.SaveChangesAsync(ct);
            }
            await audit.WriteAsync("qc_assignment", assignment.QcRecordId, "assign_site_visit", null, new { batch.BatchCode, assignment.QcUserId }, ct);
            return (assignment.QcRecordId, assignment.QcUserId, created);
        }, ct);
        if (emailNotifier is not null && assigned.created)
            await emailNotifier.NotifyQcAssignedAsync(assigned.QcUserId, QcAssignmentKinds.SiteVisit, batchCode,
                $"Thăm trại Lô {batchCode}", null, ct);
        return await TaskForAdminAsync(assigned.QcUserId, assigned.QcRecordId, ct);
    }

    /// <summary>Lô thuộc chính sách lịch tự động thì đi qua điều phối; null khi Lô vẫn giao theo cách cũ.</summary>
    private async Task<QcTaskResponse?> ScheduledAssignAsync(string batchCode, CancellationToken ct)
    {
        if (!await scheduler.IsAutoAssignOnAsync(ct)) return null;
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct);
        if (batch is not { BatchMode: "P", HasHolding: true, Status: "InProduction" or "Harvesting" } || !batch.IsCreditA1()) return null;
        var visit = await scheduler.EnsureVisitAsync(batch.BatchId, ct);
        return await TaskForAdminAsync(visit.QcUserId, visit.QcRecordId, ct);
    }

    /// <summary>Danh sách hộp chỉ QC được phân công thấy, để không lộ cho trại trước buổi thăm.</summary>
    private async Task<QcTaskResponse> TaskForAdminAsync(long qcUserId, long assignmentId, CancellationToken ct)
        => (await qc.MyTasksAsync(qcUserId, ct)).Single(t => t.AssignmentId == assignmentId) with { RequiredBoxCodes = null, RecheckBoxCodes = null, EligibleLiveBoxCount = null };

    public async Task<SiteVisitReportResponse> SubmitAsync(long assignmentId, SiteVisitReportRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var image = await images.ReadAsync(req.Photo!, ct);
        // Kiểm tra trước khi lưu ảnh để yêu cầu sai không để lại tệp; trong giao dịch vẫn kiểm tra lại trên dữ liệu đã khoá.
        await ValidateReportAsync(await FindAssignmentAsync(assignmentId, ct), req, ct);
        StoredFile photo;
        await using (var stream = new MemoryStream(image.Bytes, writable: false))
            photo = await files.SaveAsync(stream, "visit" + image.Extension, image.ContentType, $"site-visits/{clock.GetUtcNow():yyyy/MM}", ct);
        SavedReport saved;
        try { saved = await SaveReportAsync(assignmentId, req, photo, ct); }
        catch
        {
            await RemovePhotoAsync(photo);
            throw;
        }
        // Ngoài khối trên: biên bản đã lưu thì ảnh là bằng chứng, lỗi gửi cảnh báo không được xoá ảnh.
        if (alerts is not null && saved.AnomalyMessage is { } message)
            await alerts.RaiseAsync(saved.BatchId, AlertType.NoCrabDetected, AlertSeverity.High, message[..Math.Min(300, message.Length)], TimeSpan.FromHours(4), ct);
        return (await ListAsync(null, saved.ReportNo, ct)).Single();
    }

    private async Task RemovePhotoAsync(StoredFile photo)
    {
        try { await files.DeleteAsync(photo.Uri, CancellationToken.None); }
        catch (Exception ex) { log.LogWarning(ex, "Không xoá được ảnh thăm trại của biên bản nộp lỗi"); }
    }

    private async Task<QcAssignment> FindAssignmentAsync(long assignmentId, CancellationToken ct)
    {
        var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.QcRecordId == assignmentId, ct)
                         ?? throw new NotFoundException("sitevisit.assignment_not_found", "Không tìm thấy việc thăm trại.");
        if (assignment.AssignmentKind != QcAssignmentKinds.SiteVisit || assignment.QcUserId != me.UserId || assignment.Status != "Assigned")
            throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công thăm trại này (BR-017, BR-233).");
        return assignment;
    }

    private sealed record SavedReport(string ReportNo, long BatchId, string? AnomalyMessage);

    private sealed record ReportCheck(Batch Batch, bool IsRemoteVerify, List<string> Codes, int? ExpectedOccupiedCount, List<string>? MissingCodes,
        IReadOnlyList<string>? RequiredCodes, int? DistanceM, string? LateReason);

    /// <summary>Mọi điều kiện để được nộp biên bản; ném lỗi nghiệp vụ khi chưa đạt.</summary>
    private async Task<ReportCheck> ValidateReportAsync(QcAssignment assignment, SiteVisitReportRequest req, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == assignment.BatchId, ct);
        var lateReason = await ValidateScheduleAsync(assignment, batch, req, now, ct);
        var isRemoteVerify = SiteVisitSample.IsRemoteVerify(assignment.TargetType, assignment.SchedulePurpose, assignment.LinkedReceiptId);

        var rawCodes = req.BoxCodes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (rawCodes.Count != rawCodes.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            throw new BusinessRuleException("sitevisit.duplicate_box", "Danh sách hộp kiểm không được chứa mã hộp trùng lặp.");
        var codes = rawCodes;
        var operatorSlots = await db.PhysicalSlots.AsNoTracking()
            .Where(s => s.OperatorId == batch.OperatorId && codes.Contains(s.SlotCode))
            .Select(s => new { s.SlotId, s.SlotCode })
            .ToListAsync(ct);
        if (codes.Count == 0 || operatorSlots.Count != codes.Count)
            throw new BusinessRuleException("sitevisit.unknown_box", "Có mã hộp không thuộc trại của Lô.");

        int? expectedOccupiedCount = null;
        List<string>? missingCodes = null;
        IReadOnlyList<string>? requiredCodes = null;
        if (!isRemoteVerify && batch.HasHolding)
        {
            var activeSlotIds = (await BoxLinks.Culturing(db, batch.BatchId)
                .Select(a => a.SlotId)
                .Distinct()
                .ToListAsync(ct)).ToHashSet();
            if (activeSlotIds.Count == 0)
                throw new BusinessRuleException("sitevisit.no_eligible_boxes", "Không còn hộp đang nuôi đủ điều kiện kiểm.");
            var invalidBoxes = operatorSlots.Where(s => !activeSlotIds.Contains(s.SlotId)).Select(s => s.SlotCode).ToList();
            if (invalidBoxes.Count > 0)
                throw new BusinessRuleException("sitevisit.box_not_in_batch",
                    $"Hộp {string.Join(", ", invalidBoxes)} không thuộc các hộp đang nuôi của {LotNames.Call(batch.Title)}.");

            expectedOccupiedCount = operatorSlots.Count(s => activeSlotIds.Contains(s.SlotId));
            if (req.CrabsSeen > codes.Count)
                throw new BusinessRuleException("sitevisit.crabs_exceed_boxes",
                    "Số con cua nhìn thấy không được vượt quá số hộp đã kiểm (mỗi hộp tối đa 1 con).");
            missingCodes = req.MissingBoxCodes?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (missingCodes is { Count: 0 }) missingCodes = null;
            if (missingCodes is not null
                && (missingCodes.Except(codes, StringComparer.OrdinalIgnoreCase).Any() || missingCodes.Count != codes.Count - req.CrabsSeen))
                throw new BusinessRuleException("sitevisit.missing_boxes_mismatch",
                    "Các hộp không thấy cua phải nằm trong số hộp đã kiểm và khớp với số cua đã thấy.");

            if (batch.BatchMode == "P" && batch.IsCreditA1())
            {
                var due = await MidCycleDue.LoadAsync(db, batch, now, ct);
                if (due.ReceiptPending)
                    throw new BusinessRuleException("sitevisit.receipt_milestone_pending",
                        "Mốc nhận cua chưa giải ngân; chưa thể lập biên bản thăm trại mở mốc giữa vụ.");
                if ((due.EligibleAt ?? due.HalfCycleAt) is not { } eligibleFrom)
                    throw new BusinessRuleException("sitevisit.before_mid_cycle",
                        "Lô chưa có lượt thả hợp lệ để tính kỳ kiểm giữa vụ.");
                if (now < eligibleFrom)
                    throw new BusinessRuleException("sitevisit.before_mid_cycle",
                        $"Chưa đến thời điểm thăm trại giữa vụ (mở từ {eligibleFrom.ToOffset(VietnamOffset):HH:mm 'ngày' dd/MM/yyyy}).");
            }

            requiredCodes = (await SiteVisitSample.ForAssignmentAsync(db, assignment.QcRecordId, batch.BatchId, assignment.TargetType,
                assignment.SchedulePurpose, assignment.LinkedReceiptId, assignment.SampleSeed, ct))?.Required ?? [];
            var notChecked = requiredCodes.Except(codes, StringComparer.OrdinalIgnoreCase).ToList();
            if (notChecked.Count > 0)
                throw new BusinessRuleException("sitevisit.sample_incomplete",
                    $"Chưa kiểm đủ các hộp hệ thống giao. Còn {notChecked.Count} hộp: {string.Join(", ", notChecked)}.");
        }

        var farmParty = await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
        // Lịch có khung giờ: so với đúng trại đã hẹn; việc cũ chưa ghi trại thì dùng trại mặc định của hộ.
        var farm = await db.PartySites.AsNoTracking().Where(s => s.PartyId == farmParty && s.SiteType == "Farm" && s.Latitude != null && s.Longitude != null)
            .OrderByDescending(s => s.PartyRecordId == assignment.ScheduleSiteId).ThenByDescending(s => s.IsDefault)
            .Select(s => new { s.Latitude, s.Longitude }).FirstOrDefaultAsync(ct);
        int? distance = farm is null ? null : (int)Math.Round(BatchExploreService.DistanceKm(farm.Latitude!.Value, farm.Longitude!.Value,
            req.Latitude!.Value, req.Longitude!.Value) * 1000);
        if (distance > MaxDistanceM)
            throw new BusinessRuleException("sitevisit.not_at_farm", $"Vị trí chụp cách trại {distance:N0} m; biên bản phải lập tại trại (BR-233).");
        return new ReportCheck(batch, isRemoteVerify, codes, expectedOccupiedCount, missingCodes, requiredCodes, distance, lateReason);
    }

    /// <summary>Lịch có khung giờ: phải đã nhận, đã tới giờ, còn đủ điều kiện; nộp sau khung thì cần lý do. Việc giao thủ công cũ không qua bước này.</summary>
    private async Task<string?> ValidateScheduleAsync(QcAssignment assignment, Batch batch, SiteVisitReportRequest req, DateTimeOffset now, CancellationToken ct)
    {
        if (assignment.TargetType != "Batch" || !MidCycleVisitScheduler.IsScheduled(assignment)) return null;
        if (assignment.ResponseStatus != "Accepted")
            throw new BusinessRuleException("sitevisit.not_accepted", "Cần nhận lịch thăm trại trước khi lập biên bản.");
        if (batch.Status is not ("InProduction" or "Harvesting"))
            throw new BusinessRuleException("sitevisit.not_applicable", "Lô không còn nuôi nên không lập biên bản giữa vụ được nữa.");
        var start = QcScheduleSlots.StartTimeVn(assignment.ScheduledDate!.Value, assignment.ScheduledSlotCode)!.Value;
        var end = QcScheduleSlots.EndTimeVn(assignment.ScheduledDate.Value, assignment.ScheduledSlotCode)!.Value;
        if (now < start)
            throw new BusinessRuleException("sitevisit.before_slot",
                $"Chưa tới giờ thăm trại; lập được biên bản từ {start.ToOffset(VietnamOffset):HH:mm 'ngày' dd/MM/yyyy}.");
        if (!await scheduler.IsStillAllowedAsync(assignment, ct))
            throw new ForbiddenException("qc.not_assigned", "Bạn không còn đủ điều kiện kiểm Lô này (BR-017).");
        if (now < end) return null;
        return string.IsNullOrWhiteSpace(req.LateReason)
            ? throw new BusinessRuleException("sitevisit.late_reason_required", "Khung giờ thăm đã kết thúc; nêu lý do nộp muộn.")
            : req.LateReason.Trim();
    }

    private Task<SavedReport> SaveReportAsync(long assignmentId, SiteVisitReportRequest req, StoredFile photo, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var assignment = await FindAssignmentAsync(assignmentId, ct);
            var (batch, isRemoteVerify, codes, expectedOccupiedCount, missingCodes, requiredCodes, distance, lateReason) =
                await ValidateReportAsync(assignment, req, ct);
            var now = clock.GetUtcNow();

            var visitPurpose = isRemoteVerify ? "RemoteVerify" : "MidCycle";
            var missingInSample = !isRemoteVerify && batch.HasHolding && expectedOccupiedCount is { } exp && req.CrabsSeen < exp;
            var isAnomaly = req.CrabsSeen == 0 || missingInSample;
            var visitOutcome = isAnomaly ? "Anomaly" : "Normal";
            var linkedReceiptId = isRemoteVerify ? (assignment.LinkedReceiptId ?? assignment.TargetId) : (long?)null;

            var report = new SiteVisitReport
            {
                ReportNo = Codes.New("TT", 10), BatchId = batch.BatchId, QcAssignmentId = assignment.QcRecordId, QcUserId = me.UserId, VisitedAt = now,
                Latitude = decimal.Round(req.Latitude!.Value, 6), Longitude = decimal.Round(req.Longitude!.Value, 6), DistanceToFarmM = distance,
                BoxCodes = string.Join(',', codes), CrabsSeen = req.CrabsSeen, Findings = req.Findings.Trim(), PhotoUri = photo.Uri, PhotoSha256 = photo.Sha256,
                VisitPurpose = visitPurpose, VisitOutcome = visitOutcome, SiteVisitReceiptId = linkedReceiptId,
                MissingBoxCodes = missingCodes is null ? null : string.Join(',', missingCodes),
                CheckedBoxesCount = codes.Count, ExpectedOccupiedBoxesCount = expectedOccupiedCount, LateReason = lateReason,
                CreatedAt = now,
            };
            db.SiteVisitReports.Add(report);
            assignment.Status = "Completed";
            assignment.CompletedAt = now;

            if (linkedReceiptId is { } rid)
            {
                var gr = await db.GoodsReceipts.SingleOrDefaultAsync(r => r.SupplyRecordId == rid, ct);
                if (gr is not null && gr.Status == "Flagged" && gr.RemoteFlagReason == "OnSiteRequired")
                {
                    gr.Status = "PendingVerification";
                    gr.RemoteFlagReason = null;
                    gr.RemoteSubmissionVersion++;
                    gr.RemoteReviewNote = isAnomaly
                        ? "QC kiểm thực địa không thấy cua tại hộp đã kiểm; cần rà soát trước khi duyệt phiếu."
                        : $"Đã hoàn tất biên bản kiểm thực địa {report.ReportNo}, chờ QC ra quyết định cho phiếu.";
                }
            }

            string? anomalyMessage = null;
            if (isAnomaly)
                anomalyMessage = isRemoteVerify
                    ? $"Biên bản kiểm thực địa phiếu từ xa của lô {batch.BatchCode} ghi nhận 0 con cua tại các hộp {report.BoxCodes}."
                    : missingInSample
                        ? $"QC ghi nhận {report.CrabsSeen}/{expectedOccupiedCount} hộp có cua tại biên bản {report.ReportNo} (lô {batch.BatchCode}), cần xác minh {expectedOccupiedCount - report.CrabsSeen} hộp{(missingCodes is null ? "" : $": {string.Join(", ", missingCodes)}")}."
                        : $"Biên bản thăm trại giữa vụ {report.ReportNo} của lô {batch.BatchCode} ghi nhận 0 con cua; tạm khoá xét mốc giữa vụ cho tới khi khắc phục và lập biên bản hợp lệ.";

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("site_visit_report", report.QcRecordId, "submit", null,
                new { report.ReportNo, batch.BatchCode, report.BoxCodes, requiredCodes, report.MissingBoxCodes, report.CrabsSeen, report.DistanceToFarmM, visitPurpose, visitOutcome, linkedReceiptId, report.LateReason, photo.Sha256 }, ct);
            if (!isRemoteVerify) await scheduler.ReportedAsync(report, ct);
            return new SavedReport(report.ReportNo, batch.BatchId, anomalyMessage);
        }, ct);

    public async Task<IReadOnlyList<SiteVisitReportResponse>> ListAsync(string? batchCode, string? reportNo, CancellationToken ct)
    {
        var query = db.SiteVisitReports.AsNoTracking();
        if (batchCode is not null)
        {
            var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                        ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            if (!me.IsInRole(Roles.PlatformAdmin) && !await db.CapitalShares.AnyAsync(s => s.BatchId == batch.BatchId && s.InvestorId == me.UserId, ct))
                await access.RequireOperatorOrAdminReadAsync(batch, ct);
            query = query.Where(r => r.BatchId == batch.BatchId);
        }
        if (reportNo is not null) query = query.Where(r => r.ReportNo == reportNo);
        var rows = await query.OrderBy(r => r.CreatedAt).ToListAsync(ct);
        var codes = await db.Batches.Where(b => rows.Select(r => r.BatchId).Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, b => b.BatchCode, ct);
        return rows.Select(r => new SiteVisitReportResponse(r.ReportNo, codes[r.BatchId], r.QcUserId, r.VisitedAt, r.Latitude, r.Longitude, r.DistanceToFarmM,
            r.BoxCodes.Split(','), r.CrabsSeen, r.Findings, r.VisitPurpose ?? "MidCycle", r.VisitOutcome ?? (r.CrabsSeen == 0 ? "Anomaly" : "Normal"),
            r.SiteVisitReceiptId, r.MissingBoxCodes?.Split(','), r.LateReason)).ToList();
    }
}

[ApiController]
[Authorize]
public sealed class SiteVisitsController(SiteVisitService visits, MidCycleVisitScheduler scheduler) : ControllerBase
{
    [HttpPost("api/admin/batches/{code}/site-visits"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Phân ngẫu nhiên Nhân viên kiểm phẩm thăm trại giữa vụ (BR-233)")]
    public async Task<ActionResult<QcTaskResponse>> Assign(string code, CancellationToken ct) => Ok(await visits.AssignAsync(code, ct));

    [HttpPost("api/qc/site-visits/{assignmentId:long}/report"), Authorize(Policy = Policies.Qc), Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [EndpointSummary("Nhân viên kiểm phẩm lập biên bản thăm trại tại trại, kèm ảnh có vị trí và số hộp (BR-233)")]
    public async Task<ActionResult<SiteVisitReportResponse>> Report(long assignmentId, [FromForm] SiteVisitReportRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await visits.SubmitAsync(assignmentId, req, ct));

    [HttpPost("api/qc/site-visits/{assignmentId:long}/response"), Authorize(Policy = Policies.Qc)]
    [EndpointSummary("Nhân viên kiểm phẩm nhận, từ chối hoặc báo bận lịch thăm trại giữa vụ (BR-017, BR-233)")]
    public async Task<ActionResult<SiteVisitDecisionResponse>> Respond(long assignmentId, SiteVisitDecisionRequest req, CancellationToken ct)
        => Ok(await scheduler.RespondAsync(assignmentId, req, ct));

    [EndpointSummary("Xem các lần kiểm tra thực địa của lô")]
    [HttpGet("api/batches/{code}/site-visits")]
    public async Task<ActionResult<IReadOnlyList<SiteVisitReportResponse>>> List(string code, CancellationToken ct) => Ok(await visits.ListAsync(code, null, ct));
}
