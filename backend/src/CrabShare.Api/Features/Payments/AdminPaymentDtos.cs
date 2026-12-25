using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Payments;

// Tiền là số nguyên đồng (long).

/// <summary>Tiền vào chờ đối soát. Q tìm theo nội dung chuyển khoản, số tiền, mã giao dịch, mã khoản thu, tên Lô, tên trại, mã Lô; from/to là ngày tiền vào.</summary>
public sealed class UnmatchedTransactionQuery : DatedSearchQuery
{
    [AllowedValues(null, "Unmatched", "LatePayment")]
    public string? MatchStatus { get; set; }
}

/// <summary>
/// Bộ lọc danh sách lệnh chi; để trống là không lọc. Q tìm theo số lệnh, số tiền, tên người nhận, ghi chú, tên Lô, tên trại, mã Lô; from/to là ngày lập lệnh.
/// </summary>
public sealed class PaymentInstructionQuery : DatedSearchQuery
{
    /// <summary>Disbursement, Payout, Refund, TaxPayment.</summary>
    public string? Type { get; set; }

    /// <summary>Created, Sent, Succeeded, Failed, Disputed.</summary>
    public string? Status { get; set; }

    public string? BatchCode { get; set; }

    /// <summary>Chỉ các lệnh do bảng quyết toán này lập khi được duyệt (phí nền tảng, chi trả, hoa hồng, trả nhà cung cấp).</summary>
    public long? SettlementId { get; set; }
}

/// <param name="Beneficiary">Người nhận: nhà đầu tư (hoàn vốn, chi trả), người nhận đơn (hoàn tiền hàng), hộ nuôi (giải ngân).</param>
/// <param name="TrancheNo">Số đợt giải ngân, khi là lệnh Disbursement.</param>
public sealed record PaymentInstructionResponse(
    long InstructionId, string Type, long Amount, string Status, string BatchCode, string? Beneficiary,
    long? ContributionId, long? OrderId, long? TrancheId, byte? TrancheNo, long? SettlementLineId,
    string? Note, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, DateTimeOffset? CompletedAt);

/// <summary>Số việc còn lại của cả hàng đợi, không theo bộ lọc đang chọn: lệnh chờ gửi (Created) và lệnh bị từ chối (Failed).</summary>
public sealed record PaymentInstructionSummary(int WaitingCount, long WaitingAmount, int FailedCount);
/// <param name="Statuses">Số lệnh theo trạng thái của một bảng quyết toán, không theo các bộ lọc khác; rỗng khi không lọc theo SettlementId.</param>
public sealed record PaymentInstructionPage(
    IReadOnlyList<PaymentInstructionResponse> Items, int Page, int PageSize, int Total, PaymentInstructionSummary Summary, IReadOnlyList<StatusCount> Statuses);
