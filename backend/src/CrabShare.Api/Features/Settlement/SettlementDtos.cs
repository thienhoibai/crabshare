using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Settlement;

// Tiền là số nguyên đồng (long). Không có trường lợi suất kỳ vọng (TL-05 §8, BR-49): bảng quyết toán chỉ ghi số tiền thật.

/// <summary>Tính (hoặc tính lại) bảng quyết toán nháp.</summary>
public sealed class CalculateSettlementRequest
{
    /// <summary>Tỷ lệ khấu trừ thuế người nuôi khai thay trên phần chia dương (TL-07); 0 = người nuôi chưa khai.</summary>
    [Range(typeof(decimal), "0", "35", ErrorMessage = "Tỷ lệ khấu trừ phải từ 0 đến 35%.")]
    public decimal TaxWithholdingPct { get; set; }
}

/// <param name="DebtOffset">Tiền cua người này còn nợ ở chính Lô, đã trừ khỏi NetPayout.</param>
/// <param name="DistributionOffset">Tiền bù khi chia cua còn lại: dương là được cộng (nhận ít cua hơn phần theo vốn), âm là bị trừ.</param>
/// <param name="InKindKg">Số kg cua người này được chia.</param>
/// <param name="IsMine">Dòng của người đang xem (nhà đầu tư chỉ thấy dòng của mình).</param>
/// <param name="PayoutStatus">Trạng thái lệnh chi trả của dòng này sau khi duyệt (TH-14).</param>
public sealed record SettlementLineResponse(
    long SettlementLineId, long InvestorId, string InvestorName, long CapitalReturn, long ProfitShare, long TaxWithheld, long NetPayout,
    bool IsMine, string? PayoutStatus, long DebtOffset = 0, long DistributionOffset = 0, decimal InKindKg = 0);

/// <param name="Status">Open, Answered, Withdrawn, Unresolved.</param>
public sealed record SettlementFeedbackResponse(
    long FeedbackId, string AuthorName, string Content, string Status, string? Response, DateTimeOffset CreatedAt, DateTimeOffset? RespondedAt, bool IsMine);

/// <param name="Status">Draft, Proposed, Disputed, Approved, PaidOut, Closed.</param>
/// <param name="OrderRevenue">Nguồn doanh thu hiện tại theo v_batch_actual_revenue (đơn Completed, cọc bị mất, hoàn tiền khiếu nại).</param>
/// <param name="Distributable">Phần chia cho nhà đầu tư: Pool − thù lao (Pool dương) hoặc Pool (âm).</param>
/// <param name="UncoveredLoss">Lỗ vượt tổng vốn của mọi nhà đầu tư; không nhà đầu tư nào chịu (TL-13 §6.2).</param>
/// <param name="ReconciliationDifference">Phần chia − tổng dòng (theo v_settlement_reconciliation); khác 0 chỉ khi có lỗ vượt vốn.</param>
/// <param name="TaxNotice">Ai khai và nộp thuế (TL-07): số khấu trừ trên bảng là số tham khảo.</param>
public sealed record SettlementResponse(
    long SettlementId, string BatchCode, string BatchTitle, string OperatorName, string BatchStatus, string Status, short RevisionNo,
    long OrderRevenue, long ForfeitedDeposits, long ComplaintRefunds, long ActualRevenue, long LockedStandardCost, long RevenuePool,
    decimal OperatorSharePct, long OperatorRemuneration, long Distributable, long DepreciationAmount, long TaxTotal, long UncoveredLoss,
    long ReconciliationDifference, long TotalCapital, long TotalNetPayout, int InvestorCount,
    DateTimeOffset? ProposedAt, DateTimeOffset? FeedbackDeadline, DateTimeOffset? ApprovedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    IReadOnlyList<SettlementLineResponse> Lines, IReadOnlyList<SettlementFeedbackResponse> Feedback, string TaxNotice,
    IReadOnlyList<AuditAnchorResponse> AuditAnchors, SettlementBreakdown Breakdown);

/// <summary>
/// Chi tiết quyết toán theo Business Rule v1.5: chế độ lô, cơ sở quyết toán, bốn loại dòng doanh thu (BR-185), phí nền tảng (BR-188),
/// chi phí trừ (BR-187, BR-189), phần Chi phí chuẩn đã và chưa giải ngân (BR-207), tỷ lệ sống (BR-191), hoa hồng lô A (BR-201), thanh lý sớm.
/// </summary>
public sealed record SettlementBreakdown(string Mode, string Basis, long PreOrderRevenue, long InvoicedSaleRevenue, long ForfeitedDeposits,
    long FinalOrderRevenue, decimal PlatformFeeRatePct, long PlatformFee, long StandardCostDeductible, long ActualCostTotal, long ExcludedFaultCost,
    long DisbursedTotal, long UndisbursedCost, long CustomerRefunds, int ReceivedCount, int DeadCount, decimal? SurvivalRatePct,
    decimal? CommissionPct, long CommissionAmount, long SupplierPayout, bool IsLiquidation, long CollectedDeliveryFees = 0,
    long? SeedBudgetVnd = null, long? ActualSeedObligationVnd = null, long SeedSavingsVnd = 0, long SeedOverageVnd = 0,
    long? BaseStandardCostDeductible = null, long SeedRecoveryRequiredVnd = 0, long SeedRecoveryOffsetVnd = 0,
    long SeedRecoveryPaidVnd = 0, long SeedRecoveryOutstandingVnd = 0, string? ReconciliationStatus = null,
    int LostCount = 0, int LostFoundCount = 0);

/// <summary>Gắn giao dịch tiền hoàn thật (ProviderTransaction Direction='In') hoặc cấn trừ được phép để đối soát khoản tiết kiệm mua cua (4B).</summary>
public sealed class ReconcileSeedRecoveryRequest
{
    public long? ProviderTransactionId { get; set; }
    [Range(0, 999_999_999_999)]
    public long? AuthorizedOffsetVnd { get; set; }
    [StringLength(300)]
    public string? Note { get; set; }
}

/// <summary>
/// Mã neo nhật ký kiểm toán tại một mốc bắt buộc (TL-08 §6.4: chốt vốn, duyệt quyết toán, đóng lô): <c>row_hash</c> của dòng audit ghi mốc đó,
/// bao trùm toàn bộ chuỗi trước nó. Các bên lưu lại để sau này đối chiếu với chuỗi tính lại từ dữ liệu.
/// </summary>
public sealed record AuditAnchorResponse(string Milestone, DateTimeOffset OccurredAt, long AuditId, string RowHash);

/// <summary>Một lô ở giai đoạn thu hoạch / quyết toán cho AdminFinance, kèm bảng quyết toán nếu đã tính.</summary>
public sealed record AdminSettlementSummary(
    string BatchCode, string BatchTitle, string OperatorName, string BatchStatus, long? SettlementId, string? Status, short? RevisionNo,
    long? ActualRevenue, long? RevenuePool, DateTimeOffset? FeedbackDeadline, int OpenFeedback, DateTimeOffset? UpdatedAt);

/// <summary>Bộ lọc: Settling = chờ và đang quyết toán, Selling = đang bán hoặc thanh lý, Closed = đã đóng. Q tìm theo mã Lô, tên Lô, tên trại.</summary>
public sealed class AdminSettlementQuery : SearchQuery
{
    [AllowedValues(null, "Settling", "Selling", "Closed")]
    public string? Group { get; set; }
}

/// <summary>Bộ lọc bảng quyết toán đã công bố. Q tìm theo tên Lô, tên trại, mã Lô.</summary>
public sealed class SettlementListQuery : SearchQuery
{
    [StringLength(20)] public string? BatchCode { get; set; }
}

/// <param name="Settling">Số Lô chờ và đang quyết toán, tính trên mọi Lô.</param>
public sealed record AdminSettlementPage(IReadOnlyList<AdminSettlementSummary> Items, int Page, int PageSize, int Total, int Settling);

/// <param name="DebtCollected">Khoản nợ người mua trả sau khi đơn đã mất cọc.</param>
/// <param name="DebtOffset">Khoản nợ trừ vào tiền chia của người mua, không có tiền chuyển vào.</param>
public sealed record SettlementRevenueSource(string SourceType, string OrderNo, long Amount, DateTimeOffset RecordedAt, bool DebtCollected = false, bool DebtOffset = false);
public sealed record SettlementPlannedCost(string Description, string Category, long Amount);
public sealed record SettlementCostDocument(string Description, string Category, string Reference, DateOnly IncurredOn, long Amount);
public sealed record SettlementPurchaseSource(string PoNo, long AcceptedWeightG, decimal UnitPrice)
{
    public long Amount => SettlementService.Money(AcceptedWeightG * UnitPrice / 1000m);
}
public sealed record SettlementSourcesResponse(int PlannedQuantity, int FundedQuantity, long? UnitCost,
    IReadOnlyList<SettlementPlannedCost> PlannedCosts, IReadOnlyList<SettlementCostDocument> DocumentedCosts,
    IReadOnlyList<SettlementRevenueSource> Revenue, IReadOnlyList<SettlementPurchaseSource> Purchases);
