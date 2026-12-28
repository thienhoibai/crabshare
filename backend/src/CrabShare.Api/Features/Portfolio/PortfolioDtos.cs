using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Features.Portfolio;

/// <summary>Q tìm theo tên Lô, tên trại, mã Lô.</summary>
public sealed class PortfolioQuery : SearchQuery
{
    [RegularExpression("^(Funding|Stocked|InProduction|Harvesting|Settlement|Closed|Cancelled)$")]
    public string? Status { get; set; }
}
public sealed record PortfolioBatch(string Code, string Title, string OperatorName, string CrabType, string Status,
    long TargetCapital, long RaisedCapital, long MinContribution, int CycleDays, int SeedQuantity,
    DateTimeOffset? FundingDeadline, DateTimeOffset? StockedAt, DateOnly? ExpectedHarvestDate,
    int? DayOfCycle, int? AliveCount, int OpenAlerts);
public sealed record PortfolioSettlement(string Status, long CapitalReturn, long ProfitShare, long TaxWithheld,
    long NetPayout, decimal InKindQtyKg);
/// <param name="CapitalBasis"><c>Frozen</c>, <c>LiveConfirmed</c>, hoặc <c>Refunded</c>: Lô đã huỷ và vốn đã hoàn hết, khi đó ConfirmedAmount = 0 và số hoàn nằm ở RefundedAmount.</param>
public sealed record PortfolioItem(PortfolioBatch Batch, long ConfirmedAmount, decimal? CapitalRatio,
    string CapitalBasis, DateTimeOffset? LastConfirmedAt, PortfolioSettlement? Settlement, PortfolioOfftake? Offtake = null,
    long? RefundedAmount = null, DateTimeOffset? RefundedAt = null);
/// <summary>Số con đã được bao tiêu trong Lô và phần của chính người xem.</summary>
public sealed record PortfolioOfftake(int Crabs, int MyCrabs);
public sealed record PortfolioSummary(long TotalConfirmedAmount, long ActiveConfirmedAmount, int TotalBatches,
    int ActiveBatches, long ApprovedNetPayout);
public sealed record PortfolioPage(IReadOnlyList<PortfolioItem> Items, int Page, int PageSize, int Total, PortfolioSummary Summary);
public sealed record PortfolioTimelineEvent(string Type, string Label, DateTimeOffset At);
public sealed record PortfolioContribution(long Id, long Amount, string Status, DateTimeOffset ReservedAt,
    DateTimeOffset? ConfirmedAt, string? ContractNo, string? ContractStatus, DateTimeOffset? FullySignedAt);
public sealed record PortfolioProduction(DateOnly LogDate, decimal? Ph, decimal? WaterTempC, decimal? SalinityPpt,
    decimal? FeedKg, string Source, string PlausibilityFlag, DateTimeOffset? VerifiedAt);
public sealed record PortfolioProcurementSummary(
    string? WaitingFor,
    string? CaseStatus,
    DateTimeOffset? EffectiveDeliveryDueAt,
    DateOnly? ExpectedDeliveryDate,
    string PublicMessage,
    long CapitalCollected,
    long CapitalRefunded,
    long CapitalRemaining,
    string CapitalRefundStatus,
    long DepositCollected,
    long DepositRefunded,
    long DepositRemaining,
    string DepositRefundStatus);
public sealed record PortfolioDetail(PortfolioItem Position, IReadOnlyList<PortfolioContribution> Contributions,
    IReadOnlyList<PortfolioTimelineEvent> Timeline, PortfolioProduction? LatestProduction,
    PortfolioProcurementSummary? Procurement = null);
