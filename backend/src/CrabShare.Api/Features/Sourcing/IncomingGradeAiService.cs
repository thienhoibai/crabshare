using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed record IncomingAssessmentResponse(string SessionNo, string CrabTag, int CrabNumber, string Status,
    decimal? WeightG, decimal? CarapaceLengthCm, decimal? CIndex, string? ProposedSize, string? ProposedGrade,
    IReadOnlyList<string> HoldReasons, bool HasWhiteImage, bool HasRedImage, bool IsDemo, DateTimeOffset? CapturedAt,
    string? ReviewAction, string? ReviewedGrade, string? RoeAssessment, string? ReviewReason, bool? RoeSign = null);

public sealed record IncomingAssessmentsResponse(IncomingAssessmentResponse? Current, IReadOnlyList<IncomingAssessmentResponse> Reviewed);

public sealed class IncomingGradeAiService(AppDbContext db, ICurrentUser me, TimeProvider clock, GradeAiImageStorage stationImages)
{
    public async Task<IncomingAssessmentsResponse> ReadAsync(string receiptNo, CancellationToken ct)
    {
        var receipt = await ReadReceiptAsync(receiptNo, ct);
        var rows = await db.IncomingGradeAiAssessments.AsNoTracking()
            .Where(a => a.ReceiptId == receipt.SupplyRecordId && a.InspectionId != null && a.Status != "Cancelled")
            .OrderByDescending(a => a.CrabNumber).ToListAsync(ct);
        return new(null, rows.Select(ToResponse).ToList());
    }

    public async Task<Stream> OpenImageAsync(string receiptNo, string sessionNo, string kind, CancellationToken ct)
    {
        var receipt = await ReadReceiptAsync(receiptNo, ct);
        var row = await FindAsync(receipt, sessionNo, ct);
        var uri = kind switch { "white" => row.WhiteImageUri, "red" => row.RedImageUri, _ => null };
        if (uri is null) throw new NotFoundException("sourcing.gradeai_image_missing", "Lượt đo chưa có ảnh này.");
        return await stationImages.OpenReadAsync(uri, ct);
    }

    private async Task<GoodsReceipt> ReadReceiptAsync(string receiptNo, CancellationToken ct)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.ReceiptNo == receiptNo, ct)
            ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        if (receipt.QcUserId != me.UserId)
            throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công kiểm phiếu này.");
        return receipt;
    }

    private async Task<IncomingGradeAiAssessment> FindAsync(GoodsReceipt receipt, string sessionNo, CancellationToken ct)
        => await db.IncomingGradeAiAssessments.SingleOrDefaultAsync(a => a.ReceiptId == receipt.SupplyRecordId
            && a.SessionNo == sessionNo && a.InspectionId != null && a.Status != "Cancelled", ct)
            ?? throw new NotFoundException("sourcing.gradeai_not_found", "Không tìm thấy lượt GradeAI của phiếu này.");

    private IncomingAssessmentResponse ToResponse(IncomingGradeAiAssessment a) =>
        new(a.SessionNo, a.CrabTag, a.CrabNumber, a.Status == "Open" && a.ExpiresAt <= clock.GetUtcNow() ? "Expired" : a.Status,
            a.WeightG, a.CarapaceLengthCm, a.CIndex, a.ProposedSize, a.ProposedGrade, HoldReasons.Parse(a.HoldReasons),
            a.WhiteImageUri is not null, a.RedImageUri is not null, a.IsDemo, a.CapturedAt,
            a.ReviewAction, a.ReviewedGrade, a.RoeAssessment, a.ReviewReason, a.RoeSign);
}
