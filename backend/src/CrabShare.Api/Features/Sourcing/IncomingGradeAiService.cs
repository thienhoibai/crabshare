using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed record IncomingAssessmentResponse(string SessionNo, string CrabTag, int CrabNumber, string Status,
    decimal? WeightG, decimal? CarapaceLengthCm, decimal? CIndex, string? ProposedSize, string? ProposedGrade,
    IReadOnlyList<string> HoldReasons, bool HasWhiteImage, bool HasRedImage, bool IsDemo, DateTimeOffset? CapturedAt,
    string? ReviewAction, string? ReviewedGrade, string? RoeAssessment, string? ReviewReason);

public sealed record IncomingAssessmentsResponse(IncomingAssessmentResponse? Current, IReadOnlyList<IncomingAssessmentResponse> Reviewed);

public sealed class IncomingGradeAiService(AppDbContext db, ICurrentUser me, QcAssignmentService qc, TimeProvider clock,
    IAuditLog audit, IFileStorage files, ICarapaceAi ai, PlatformParameters parameters)
{
    internal const string SessionPrefix = "IQ";
    private static int NextCrab(GoodsReceipt receipt) => receipt.AcceptedCount + receipt.RejectedCount + 1;

    public async Task<IncomingAssessmentsResponse> ReadAsync(string receiptNo, CancellationToken ct)
    {
        var receipt = await ReadReceiptAsync(receiptNo, ct);
        var rows = await db.IncomingGradeAiAssessments.AsNoTracking()
            .Where(a => a.ReceiptId == receipt.SupplyRecordId && a.Status != "Cancelled")
            .OrderByDescending(a => a.CrabNumber).ToListAsync(ct);
        var current = receipt.Status == "Inspecting" ? rows.FirstOrDefault(a => a.CrabNumber == NextCrab(receipt) && a.InspectionId == null) : null;
        return new(current is null ? null : ToResponse(current), rows.Where(a => a.InspectionId != null).Select(ToResponse).ToList());
    }

    public Task<IncomingAssessmentResponse> OpenAsync(string receiptNo, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var receipt = await WritableReceiptAsync(receiptNo, ct);
        var lot = await db.SupplyLots.AsNoTracking().SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
        var number = NextCrab(receipt);
        if (number > lot.DeclaredCount) throw new BusinessRuleException("sourcing.receipt_full", "Đã kiểm đủ số con khai báo.");
        var now = clock.GetUtcNow();
        var current = await db.IncomingGradeAiAssessments.SingleOrDefaultAsync(
            a => a.ReceiptId == receipt.SupplyRecordId && a.CrabNumber == number && a.Status != "Cancelled", ct);
        if (current is not null)
        {
            if (current.Status != "Open" || current.ExpiresAt > now) return ToResponse(current);
            current.Status = "Cancelled";
            await db.SaveChangesAsync(ct);
        }

        var operatorId = await db.Batches.Where(b => b.BatchId == receipt.BatchId).Select(b => b.OperatorId).SingleAsync(ct);
        var stations = await db.Devices.AsNoTracking().Where(d => d.OperatorId == operatorId && d.DeviceType == "Station"
            && d.Source == "Real" && d.Status != "Removed").ToListAsync(ct);
        var atSite = stations.Where(d => receipt.SiteId is not null && d.ScopeSiteId == receipt.SiteId).ToList();
        var candidates = atSite.Count > 0 ? atSite : stations;
        if (candidates.Count != 1)
            throw new BusinessRuleException("sourcing.weight_station_unset", candidates.Count == 0
                ? "Chưa có trạm GradeAI cho phiếu này." : "Phiếu chưa xác định được một trạm. Kiểm tra địa điểm nhận hàng.");
        var station = candidates[0];
        if (station.StationStateReceivedAt is not { } lastSeen || now - lastSeen >= TimeSpan.FromSeconds(12))
            throw new BusinessRuleException("sourcing.weight_station_offline", $"Trạm {station.DeviceCode} chưa kết nối.");
        if (await db.MeasurementSessions.AnyAsync(s => s.StationDeviceId == station.DeviceId && s.Status == "Open", ct)
            || await db.IncomingGradeAiAssessments.AnyAsync(s => s.StationDeviceId == station.DeviceId && s.Status == "Open" && s.ExpiresAt > now, ct))
            throw new BusinessRuleException("sourcing.weight_station_busy", $"Trạm {station.DeviceCode} đang có lượt đo.");
        await db.IncomingGradeAiAssessments.Where(s => s.StationDeviceId == station.DeviceId && s.Status == "Open" && s.ExpiresAt <= now)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.Status, "Cancelled"), ct);

        var assessment = new IncomingGradeAiAssessment
        {
            ReceiptId = receipt.SupplyRecordId, CrabNumber = number, SessionNo = Codes.New(SessionPrefix, 10),
            CrabTag = $"{receiptNo}-{number:D3}", StationDeviceId = station.DeviceId, Status = "Open",
            OpenedAt = now, ExpiresAt = now.AddMinutes(5),
        };
        db.IncomingGradeAiAssessments.Add(assessment);
        await db.SaveChangesAsync(ct);
        return ToResponse(assessment);
    }, ct, IsolationLevel.Serializable);

    public Task CancelAsync(string receiptNo, string sessionNo, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var receipt = await WritableReceiptAsync(receiptNo, ct);
        var row = await FindAsync(receipt, sessionNo, ct);
        if (row.InspectionId is not null || row.CrabNumber != NextCrab(receipt))
            throw new ConflictException("sourcing.gradeai_reviewed", "Lượt GradeAI này đã được ghi.");
        if (row.IsDemo)
            throw new BusinessRuleException("sourcing.gradeai_demo", "Dữ liệu demo đã sẵn sàng.");
        row.Status = "Cancelled";
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    public async Task ReprocessAsync(string receiptNo, string sessionNo, CancellationToken ct)
    {
        var receipt = await WritableReceiptAsync(receiptNo, ct);
        var assessment = await FindAsync(receipt, sessionNo, ct);
        await ProcessAsync(assessment.IncomingAssessmentId, ct);
    }

    public async Task<Stream> OpenImageAsync(string receiptNo, string sessionNo, string kind, CancellationToken ct)
    {
        var receipt = await ReadReceiptAsync(receiptNo, ct);
        var row = await FindAsync(receipt, sessionNo, ct);
        var uri = kind switch { "white" => row.WhiteImageUri, "red" => row.RedImageUri, _ => null };
        if (uri is null) throw new NotFoundException("sourcing.gradeai_image_missing", "Lượt đo chưa có ảnh này.");
        return await files.OpenReadAsync(uri, ct);
    }

    public async Task ProcessAsync(long id, CancellationToken ct)
    {
        var row = await db.IncomingGradeAiAssessments.AsNoTracking().SingleOrDefaultAsync(a => a.IncomingAssessmentId == id, ct);
        if (row is not { Status: "Received", WeightG: { } weight, WhiteImageUri: { } whitePath }) return;
        var batch = await db.GoodsReceipts.Where(r => r.SupplyRecordId == row.ReceiptId).Join(db.Batches,
            r => r.BatchId, b => b.BatchId, (r, b) => b).AsNoTracking().SingleAsync(ct);
        var white = await ReadImageAsync(whitePath, ct);
        var red = row.RedImageUri is { } redPath ? await ReadImageAsync(redPath, ct) : null;
        var result = await ai.InferAsync(new(row.SessionNo, batch.CrabType, weight, row.CameraHeightMm, white, red), ct);
        var measured = result.Simulated ? null : result.White;
        var length = measured?.CarapaceLengthCm is >= 1 and <= 30 ? measured.CarapaceLengthCm : null;
        var threshold = await parameters.GetAsync(ParamKeys.AiConfidenceThreshold, clock.GetUtcNow(), ct);
        var usable = measured is { Status: "Succeeded" } && measured.ImageQuality is not ("Poor" or "Unusable")
            && (measured.Confidence is null || measured.Confidence >= threshold);
        var rules = await db.GradeRuleSets.AsNoTracking().Include(s => s.Rules)
            .SingleOrDefaultAsync(s => batch.GradeRuleSetId.HasValue ? s.GradingRuleId == batch.GradeRuleSetId.Value
                : s.CrabType == batch.CrabType && s.Status == "Active", ct);
        var proposal = rules is null ? null : GradeEngine.Propose(rules.Rules, rules.NearThresholdPct,
            new GradeInput(weight, usable ? length : null, result.Simulated ? null : result.Red?.EdgeBandMm,
                measured?.Confidence, measured?.ImageQuality, false, threshold));
        await db.IncomingGradeAiAssessments.Where(a => a.IncomingAssessmentId == id && a.Status == "Received")
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, "Ready")
                .SetProperty(a => a.CarapaceLengthCm, length)
                .SetProperty(a => a.CIndex, proposal == null ? null : proposal.CIndex)
                .SetProperty(a => a.ProposedSize, proposal == null ? null : proposal.Size)
                .SetProperty(a => a.ProposedGrade, proposal == null ? null : proposal.Grade)
                .SetProperty(a => a.HoldReasons, proposal == null ? null : HoldReasons.Join(proposal.HoldReasons)), ct);
    }

    private async Task<byte[]> ReadImageAsync(string path, CancellationToken ct)
    {
        await using var stream = await files.OpenReadAsync(path, ct);
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes, ct);
        return bytes.ToArray();
    }

    private async Task<GoodsReceipt> ReadReceiptAsync(string receiptNo, CancellationToken ct)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.ReceiptNo == receiptNo, ct)
            ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        if (receipt.QcUserId != me.UserId)
            throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công kiểm phiếu này.");
        return receipt;
    }

    private async Task<GoodsReceipt> WritableReceiptAsync(string receiptNo, CancellationToken ct)
    {
        var receipt = await ReadReceiptAsync(receiptNo, ct);
        await qc.RequireAssignedAsync(me.UserId, QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
        if (receipt.Status != "Inspecting") throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");
        return receipt;
    }

    private async Task<IncomingGradeAiAssessment> FindAsync(GoodsReceipt receipt, string sessionNo, CancellationToken ct)
        => await db.IncomingGradeAiAssessments.SingleOrDefaultAsync(a => a.ReceiptId == receipt.SupplyRecordId
            && a.SessionNo == sessionNo && a.Status != "Cancelled", ct)
            ?? throw new NotFoundException("sourcing.gradeai_not_found", "Không tìm thấy lượt GradeAI của phiếu này.");

    private IncomingAssessmentResponse ToResponse(IncomingGradeAiAssessment a) =>
        new(a.SessionNo, a.CrabTag, a.CrabNumber, a.Status == "Open" && a.ExpiresAt <= clock.GetUtcNow() ? "Expired" : a.Status,
            a.WeightG, a.CarapaceLengthCm, a.CIndex, a.ProposedSize, a.ProposedGrade, HoldReasons.Parse(a.HoldReasons),
            a.WhiteImageUri is not null, a.RedImageUri is not null, a.IsDemo, a.CapturedAt,
            a.ReviewAction, a.ReviewedGrade, a.RoeAssessment, a.ReviewReason);
}
