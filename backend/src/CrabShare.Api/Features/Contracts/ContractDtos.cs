using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Contracts;

// Tiền là số nguyên đồng (long). Không có trường lợi suất kỳ vọng (TL-05 §8, BR-49).

/// <summary>Trạng thái và vai trò ký dùng chung (khớp CHECK trong CSDL).</summary>
public static class ContractStatuses
{
    public const string Draft = "Draft";
    public const string OperatorSigned = "OperatorSigned";
    /// <summary>Nhà đầu tư ký trước, còn chờ chủ hộ nuôi ký.</summary>
    public const string InvestorSigned = "InvestorSigned";
    public const string FullySigned = "FullySigned";
    public const string Void = "Void";

    public const string DigitalSignature = "DigitalSignature";
    public const string OfflineUpload = "OfflineUpload";

    public const string Operator = "Operator";
    public const string Investor = "Investor";
}

/// <param name="Order">Ô ký trên hợp đồng: 1 = Bên A người nuôi, 2 = Bên B nhà đầu tư (không phải thứ tự ký; xem SignedAt).</param>
public sealed record ContractSignatureResponse(string Role, byte Order, string SignerName, DateTimeOffset SignedAt, string SignedHash, string? ProviderReference);

/// <param name="CurrentHash">Mã băm của file hiện hành: bản nháp, bản sau chữ ký người nuôi, hoặc bản cuối.</param>
/// <param name="NextSigner">Bên còn lại phải ký khi một bên đã ký (OperatorSigned → Investor, InvestorSigned → Operator);
/// null khi chưa ai ký (bên nào ký trước cũng được), đã đủ chữ ký hoặc đã huỷ.</param>
/// <param name="CanSign">Người đang xem có được bấm ký ngay bây giờ không.</param>
/// <param name="LegalNotice">Cảnh báo bản demo: mẫu chưa rà soát pháp lý.</param>
/// <param name="CapitalConfirmation">Số liệu Phụ lục 3, có sau khi Lô đóng gọi vốn và mở.</param>
public sealed record ContractResponse(
    long ContractId, string ContractNo, string Status, string SigningMethod,
    string BatchCode, string BatchTitle, string OperatorName, string InvestorName,
    long ContributionId, long Amount, string ContributionStatus, string TemplateVersion,
    string DraftHash, string CurrentHash, string? FinalHash, DateTimeOffset? FullySignedAt, DateTimeOffset CreatedAt,
    IReadOnlyList<ContractSignatureResponse> Signatures, string? NextSigner, bool CanSign, string LegalNotice,
    CapitalConfirmationResponse? CapitalConfirmation = null);

/// <summary>Phụ lục 3 của hợp đồng: kết quả chốt vốn theo Điều 4 và Điều 5.</summary>
/// <param name="ConfirmedCapital">Vốn đã xác nhận của Lô, trước khi hoàn phần lẻ.</param>
/// <param name="SharePct">Tỷ lệ vốn của khoản góp này = số tiền góp ÷ Vốn đã xác nhận.</param>
/// <param name="FundedQuantity">Null với Lô cũ đóng gọi vốn trước khi hệ thống lưu số con được cấp vốn.</param>
/// <param name="OddRefund">Phần vốn lẻ không đủ một con hoàn cho Bên B (gộp mọi khoản góp của Bên B trong Lô).</param>
public sealed record CapitalConfirmationResponse(
    DateTimeOffset ClosedAt, long ConfirmedCapital, long Amount, decimal SharePct, int? FundedQuantity, long OddRefund);

/// <summary>Một dòng trong danh sách hợp đồng (người nuôi, nhà đầu tư, admin).</summary>
public sealed record ContractSummary(
    long ContractId, string ContractNo, string Status, string SigningMethod, string BatchCode, string BatchTitle,
    string InvestorName, long Amount, string ContributionStatus, string? NextSigner, DateTimeOffset CreatedAt, DateTimeOffset? FullySignedAt);

/// <summary>
/// Bộ lọc hợp đồng của người xem: AwaitingMe = chờ tôi ký, AwaitingOther = tôi đã ký và chờ bên kia, Done = đủ chữ ký.
/// Q tìm theo số hợp đồng, tên nhà đầu tư, tên Lô, tên trại, mã Lô.
/// </summary>
public sealed class ContractListQuery : SearchQuery
{
    [AllowedValues(null, "AwaitingMe", "AwaitingOther", "Done")]
    public string? Group { get; set; }
}

/// <param name="AwaitingMe">Số hợp đồng chờ người xem ký, tính trên mọi hợp đồng của họ.</param>
public sealed record ContractPage(IReadOnlyList<ContractSummary> Items, int Page, int PageSize, int Total, int AwaitingMe, IReadOnlyList<StatusCount> Statuses);

/// <summary>Admin xác nhận đã đối chiếu bản ký tay có đủ chữ ký của hai Bên.</summary>
public sealed record ApproveScanRequest(bool ConfirmedBothSigned);

/// <summary>Nội dung bản xem trước hợp đồng Lô P (nguyên văn mẫu + giá trị đã điền) để hiển thị giao diện A4 trên web; không lưu vào CSDL.</summary>
public sealed record ContractPreviewContentResponse(
    string BatchCode,
    string ContractNo,
    string TemplateVersion,
    DateTimeOffset GeneratedAt,
    string OperatorName,
    string InvestorPlaceholder,
    string LegalNotice,
    string TemplateMarkdown,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyList<string> InvestorPendingKeys);
