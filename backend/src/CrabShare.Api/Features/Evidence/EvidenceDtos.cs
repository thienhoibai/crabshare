using System.ComponentModel.DataAnnotations;

namespace CrabShare.Api.Features.Evidence;

public static class EvidenceUploadLimits
{
    public const int MaxImageBytes = 5 * 1024 * 1024;
    public const int MaxRequestBytes = MaxImageBytes + 64 * 1024;
    public const long MaxPixels = 20_000_000;
}

public sealed class UploadEvidenceRequest
{
    [StringLength(30), RegularExpression(@"[\s\S]*\S[\s\S]*")]
    public string? BatchCode { get; set; }
    [StringLength(30), RegularExpression(@"[\s\S]*\S[\s\S]*")]
    public string? SlotCode { get; set; }
    [StringLength(30), RegularExpression(@"[\s\S]*\S[\s\S]*")]
    public string? TagCode { get; set; }
    // Restocked: ảnh hộp trống trước khi thả bù theo mô hình cũ. Boxed: ảnh hộp trống trước khi xếp một con cua vào (BR v1.5). RemoteIntake: ảnh cân + cua tại trại cho phiếu kiểm từ xa. Mortality: ảnh cua chết. Retake: ảnh chụp lại theo yêu cầu QC.
    [RegularExpression("^(Restocked|Boxed|RemoteIntake|Mortality|Retake)$")] public string? SlotEventType { get; set; }
    [StringLength(20)] public string? GoodsReceiptNo { get; set; }
    [StringLength(12)] public string? CrabCode { get; set; }
    [Range(1, long.MaxValue)] public long? ParentEvidenceId { get; set; }
    [Required] public DateTimeOffset? CapturedAt { get; set; }
    [Required, Range(typeof(decimal), "-90", "90")] public decimal? Latitude { get; set; }
    [Required, Range(typeof(decimal), "-180", "180")] public decimal? Longitude { get; set; }
    [Range(1, long.MaxValue)] public long? CaptureRequestId { get; set; }
    [Required, EvidenceImageFile] public IFormFile? Image { get; set; }
}

public sealed class EvidenceImageFileAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is IFormFile file && file.Length is > 0 and <= EvidenceUploadLimits.MaxImageBytes
        && file.ContentType.ToLowerInvariant() is "image/jpeg" or "image/png" or "image/webp";
    public override string FormatErrorMessage(string name) => "Ảnh cần là JPEG, PNG hoặc WebP, dung lượng tối đa 5 MB.";
}

public sealed record EvidenceDetectionResponse(bool? CrabDetected, decimal? Confidence, string ModelVersion);
public sealed record EvidenceResponse(long Id, string BatchCode, string? SlotCode, DateTimeOffset CapturedAt,
    DateTimeOffset ReceivedAt, decimal Latitude, decimal Longitude, string Sha256, string PerceptualHash,
    decimal RiskScore, string ReviewStatus, string DuplicateMatch, EvidenceDetectionResponse Detection,
    long? CaptureRequestId, string? CaptureRequestStatus);

public sealed class EvidenceOptions
{
    public int SimilarityDistance { get; set; } = 4;
    public int StaleCaptureHours { get; set; } = 24;
}
