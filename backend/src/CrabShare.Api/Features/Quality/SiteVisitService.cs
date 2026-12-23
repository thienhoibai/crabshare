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
    /// <summary>Ảnh chụp tại trại trong ứng dụng.</summary>
    [Required] public IFormFile? Photo { get; set; }
}

public sealed record SiteVisitReportResponse(string ReportNo, string BatchCode, long QcUserId, DateTimeOffset VisitedAt, decimal Latitude, decimal Longitude,
    int? DistanceToFarmM, IReadOnlyList<string> BoxCodes, int CrabsSeen, string Findings,
    string VisitPurpose = "MidCycle", string VisitOutcome = "Normal", long? GoodsReceiptId = null,
    IReadOnlyList<string>? MissingBoxCodes = null);

/// <summary>
/// Biên bản thăm trại (BR-233): Nhân viên kiểm phẩm được phân ngẫu nhiên lập tại trại trong ứng dụng, kèm ảnh có vị trí, giờ máy chủ và số hộp;
/// là bằng chứng của mốc giải ngân giữa vụ hoặc xác minh thực địa phiếu từ xa. Vị trí phải ở trại (không quá 2 km từ địa điểm trại đã khai).
/// </summary>
public sealed class SiteVisitService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, QcAssignmentService qc, BatchAccess access,
    PartyDirectory parties, EvidenceImageProcessor images, IFileStorage files, IWorkflowEmailNotifier? emailNotifier = null, IAlertRaiser? alerts = null)
{
    public const int MaxDistanceM = 2000;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<QcTaskResponse> AssignAsync(string batchCode, CancellationToken ct)
    {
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
        // Danh sách hộp chỉ QC được phân công thấy, để không lộ cho trại trước buổi thăm.
        return (await qc.MyTasksAsync(assigned.QcUserId, ct))
            .Single(t => t.AssignmentId == assigned.QcRecordId) with { RequiredBoxCodes = null, RecheckBoxCodes = null };
    }

    public async Task<SiteVisitReportResponse> SubmitAsync(long assignmentId, SiteVisitReportRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var image = await images.ReadAsync(req.Photo!, ct);
        StoredFile photo;
        await using (var stream = new MemoryStream(image.Bytes, writable: false))
            photo = await files.SaveAsync(stream, "visit" + image.Extension, image.ContentType, $"site-visits/{clock.GetUtcNow():yyyy/MM}", ct);
        long? anomalyAlertBatchId = null;
        string? anomalyAlertMessage = null;
        var no = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.QcRecordId == assignmentId, ct)
                             ?? throw new NotFoundException("sitevisit.assignment_not_found", "Không tìm thấy việc thăm trại.");
            if (assignment.AssignmentKind != QcAssignmentKinds.SiteVisit || assignment.QcUserId != me.UserId || assignment.Status != "Assigned")
                throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công thăm trại này (BR-017, BR-233).");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == assignment.BatchId, ct);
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

            var now = clock.GetUtcNow();
            int? expectedOccupiedCount = null;
            List<string>? missingCodes = null;
            IReadOnlyList<string>? requiredCodes = null;
            if (!isRemoteVerify && batch.HasHolding)
            {
                var activeSlotIds = (await db.BoxAssignments.AsNoTracking()
                    .Where(a => a.BatchId == batch.BatchId && a.LeftAt == null)
                    .Select(a => a.SlotId)
                    .Distinct()
                    .ToListAsync(ct)).ToHashSet();
                var invalidBoxes = operatorSlots.Where(s => !activeSlotIds.Contains(s.SlotId)).Select(s => s.SlotCode).ToList();
                if (invalidBoxes.Count > 0)
                    throw new BusinessRuleException("sitevisit.box_not_in_batch",
                        $"Hộp {string.Join(", ", invalidBoxes)} không thuộc các hộp đang nuôi của Lô {batch.BatchCode}.");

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
                    var receiptTranche = await db.DisbursementTranches.AsNoTracking()
                        .FirstOrDefaultAsync(t => t.BatchId == batch.BatchId && t.MilestoneKind == "Receipt", ct);
                    if (receiptTranche is not null && receiptTranche.Status != "Released")
                        throw new BusinessRuleException("sitevisit.receipt_milestone_pending",
                            "Mốc nhận cua chưa giải ngân; chưa thể lập biên bản thăm trại mở mốc giữa vụ.");
                    var t0 = await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: true, ct);
                    var eligibleAt = HoldingStartPolicy.ComputeMidCycleEligibleAt(t0, batch.CycleDays);
                    if (t0 is null || eligibleAt is null)
                        throw new BusinessRuleException("sitevisit.before_mid_cycle",
                            "Lô chưa có lượt thả hợp lệ để tính kỳ kiểm giữa vụ.");
                    var eligibleFrom = receiptTranche?.ReleasedAt is { } rAt && rAt > eligibleAt.Value ? rAt : eligibleAt.Value;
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
            var farm = await db.PartySites.AsNoTracking().Where(s => s.PartyId == farmParty && s.SiteType == "Farm" && s.Latitude != null && s.Longitude != null)
                .OrderByDescending(s => s.IsDefault).Select(s => new { s.Latitude, s.Longitude }).FirstOrDefaultAsync(ct);
            int? distance = farm is null ? null : (int)Math.Round(BatchExploreService.DistanceKm(farm.Latitude!.Value, farm.Longitude!.Value,
                req.Latitude!.Value, req.Longitude!.Value) * 1000);
            if (distance > MaxDistanceM)
                throw new BusinessRuleException("sitevisit.not_at_farm", $"Vị trí chụp cách trại {distance:N0} m; biên bản phải lập tại trại (BR-233).");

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
                CheckedBoxesCount = codes.Count, ExpectedOccupiedBoxesCount = expectedOccupiedCount,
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

            if (isAnomaly)
            {
                anomalyAlertBatchId = batch.BatchId;
                anomalyAlertMessage = isRemoteVerify
                    ? $"Biên bản kiểm thực địa phiếu từ xa của lô {batch.BatchCode} ghi nhận 0 con cua tại các hộp {report.BoxCodes}."
                    : missingInSample
                        ? $"QC ghi nhận {report.CrabsSeen}/{expectedOccupiedCount} hộp có cua tại biên bản {report.ReportNo} (lô {batch.BatchCode}), cần xác minh {expectedOccupiedCount - report.CrabsSeen} hộp{(missingCodes is null ? "" : $": {string.Join(", ", missingCodes)}")}."
                        : $"Biên bản thăm trại giữa vụ {report.ReportNo} của lô {batch.BatchCode} ghi nhận 0 con cua; tạm khoá xét mốc giữa vụ cho tới khi khắc phục và lập biên bản hợp lệ.";
            }

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("site_visit_report", report.QcRecordId, "submit", null,
                new { report.ReportNo, batch.BatchCode, report.BoxCodes, requiredCodes, report.MissingBoxCodes, report.CrabsSeen, report.DistanceToFarmM, visitPurpose, visitOutcome, linkedReceiptId, photo.Sha256 }, ct);
            return report.ReportNo;
        }, ct);

        if (alerts is not null && anomalyAlertBatchId is { } abid && !string.IsNullOrWhiteSpace(anomalyAlertMessage))
            await alerts.RaiseAsync(abid, AlertType.NoCrabDetected, AlertSeverity.High,
                anomalyAlertMessage[..Math.Min(300, anomalyAlertMessage.Length)], TimeSpan.FromHours(4), ct);

        return (await ListAsync(null, no, ct)).Single();
    }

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
            r.SiteVisitReceiptId, r.MissingBoxCodes?.Split(','))).ToList();
    }
}

[ApiController]
[Authorize]
public sealed class SiteVisitsController(SiteVisitService visits) : ControllerBase
{
    [HttpPost("api/admin/batches/{code}/site-visits"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Phân ngẫu nhiên Nhân viên kiểm phẩm thăm trại giữa vụ (BR-233)")]
    public async Task<ActionResult<QcTaskResponse>> Assign(string code, CancellationToken ct) => Ok(await visits.AssignAsync(code, ct));

    [HttpPost("api/qc/site-visits/{assignmentId:long}/report"), Authorize(Policy = Policies.Qc), Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [EndpointSummary("Nhân viên kiểm phẩm lập biên bản thăm trại tại trại, kèm ảnh có vị trí và số hộp (BR-233)")]
    public async Task<ActionResult<SiteVisitReportResponse>> Report(long assignmentId, [FromForm] SiteVisitReportRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await visits.SubmitAsync(assignmentId, req, ct));

    [EndpointSummary("Xem các lần kiểm tra thực địa của lô")]
    [HttpGet("api/batches/{code}/site-visits")]
    public async Task<ActionResult<IReadOnlyList<SiteVisitReportResponse>>> List(string code, CancellationToken ct) => Ok(await visits.ListAsync(code, null, ct));
}
