using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace CrabShare.Api.Features.Portfolio;

/// <summary>Phần vốn của từng người góp: chỉ có tỷ lệ, không có tên hay số tiền của người khác.</summary>
public sealed record OverviewShare(decimal Ratio, bool Mine);
public sealed record OverviewFunding(DateTimeOffset? OpenedAt, DateTimeOffset? ClosedAt, long Target, long Raised, IReadOnlyList<OverviewShare> Shares);
public sealed record OverviewSourcing(DateOnly OrderedOn, DateTimeOffset? ReceivedAt, string? Origin, int OrderedCrabs, int AcceptedCrabs,
    int RejectedCrabs, decimal AcceptedKg);
public sealed record OverviewRaising(DateTimeOffset? StockedAt, DateTimeOffset? HarvestedAt, int Crabs, int Alive, int Dead, int LogDays,
    decimal FeedKg, int? AvgInG, int? AvgOutG, int Lost = 0);
public sealed record OverviewGrade(string Name, bool Below, int Crabs, decimal Kg);
/// <summary>Kind: Offtake, Wholesale, Direct. OrderNo chỉ có ở đơn của người xem; đơn của người khác không kèm tên.</summary>
public sealed record OverviewSale(string Kind, bool Mine, string? OrderNo, string Status, int Crabs, decimal Kg, long Amount, bool Delivered,
    DateTimeOffset PlacedAt, DateTimeOffset? DeliveredAt);
public sealed record OverviewCost(string Category, long Planned, long Actual);
public sealed record OverviewRevenue(string Source, long Amount);
public sealed record PortfolioOverview(OverviewFunding Funding, OverviewSourcing? Sourcing, OverviewRaising Raising,
    IReadOnlyList<OverviewGrade> Grades, int Ungraded, IReadOnlyList<OverviewSale> Sales, IReadOnlyList<OverviewCost> Costs,
    IReadOnlyList<OverviewRevenue> Revenue);

public sealed partial class PortfolioService
{
    /// <summary>Đơn còn hiệu lực hoặc đã giao; đơn chưa cọc, đã huỷ, mất cọc không tính là bao tiêu hay đã mua.</summary>
    private static readonly string[] InactiveOrders = ["PendingDeposit", "PendingPayment", "CancelRequested", "Cancelled", "Forfeited", "Refunded", "Returned"];

    private async Task<Dictionary<long, PortfolioOfftake>> OfftakesAsync(List<long> batchIds, CancellationToken ct)
    {
        var rows = await (from l in db.SalesOrderLines
                          join o in db.SalesOrders on l.OrderId equals o.OrderId
                          where batchIds.Contains(o.BatchId) && o.OrderType == "PreOrder" && (o.SaleReason == null || o.SaleReason != Wholesale.SaleReason)
                                && !InactiveOrders.Contains(o.Status)
                          group new { l.ConvertedCrabs, Mine = o.CustomerId == me.UserId } by o.BatchId into g
                          select new { g.Key, Crabs = g.Sum(x => x.ConvertedCrabs), Mine = g.Sum(x => x.Mine ? x.ConvertedCrabs : 0) }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Key, r => new PortfolioOfftake(r.Crabs, r.Mine));
    }

    /// <summary>Toàn cảnh một Lô từ gọi vốn tới bán xong, chỉ từ số đã ghi nhận. Chỉ người có vốn trong Lô xem được.</summary>
    public Task<PortfolioOverview> OverviewAsync(string code, CancellationToken ct) => ReadAsync(async () =>
    {
        var id = (await PositionsAsync(code, ct)).Values.SingleOrDefault()?.BatchId ?? throw Missing();
        var b = await db.Batches.AsNoTracking().SingleAsync(x => x.BatchId == id, ct);

        var shares = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == id).Select(s => new { s.InvestorId, Amount = s.ConfirmedAmount }).ToListAsync(ct);
        if (shares.Count == 0)
            shares = await db.Contributions.AsNoTracking().Where(c => c.BatchId == id && c.Status == "Confirmed").GroupBy(c => c.InvestorId)
                .Select(g => new { InvestorId = g.Key, Amount = g.Sum(c => c.Amount) }).ToListAsync(ct);
        var raised = shares.Sum(s => s.Amount);
        var funding = new OverviewFunding(b.FundingOpenAt, b.CapitalClosedAt, Money(b.TargetCapital), Money(raised),
            shares.OrderByDescending(s => s.InvestorId == me.UserId).ThenByDescending(s => s.Amount)
                .Select(s => new OverviewShare(raised <= 0 ? 0 : decimal.Round(s.Amount / raised, 4), s.InvestorId == me.UserId)).ToList());

        var purchase = await db.ProcurementOrders.AsNoTracking().Where(p => p.BatchId == id && p.Status != "Cancelled")
            .OrderBy(p => p.SupplyRecordId).Select(p => new { p.OrderedOn, p.Quantity }).ToListAsync(ct);
        var receipts = await db.GoodsReceipts.AsNoTracking().Where(r => r.BatchId == id && r.Status == "Completed")
            .Select(r => new { r.ReceivedAt, r.AcceptedCount, r.RejectedCount, r.AcceptedWeightG }).ToListAsync(ct);
        var origin = await db.SupplyLots.AsNoTracking().Where(l => l.BatchId == id).OrderBy(l => l.SupplyRecordId).Select(l => l.OriginRegion).FirstOrDefaultAsync(ct);
        var sourcing = purchase.Count == 0 ? null : new OverviewSourcing(purchase[0].OrderedOn, receipts.Count == 0 ? null : receipts.Min(r => r.ReceivedAt),
            origin, purchase.Sum(p => p.Quantity), receipts.Sum(r => r.AcceptedCount), receipts.Sum(r => r.RejectedCount), receipts.Sum(r => r.AcceptedWeightG) / 1000m);

        var crabs = await db.CrabUnits.AsNoTracking().Where(c => c.BatchId == id && c.InventoryStatus != "PendingVerification")
            .GroupBy(c => c.InventoryStatus).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var avgIn = await db.CrabUnits.Where(c => c.BatchId == id).AverageAsync(c => c.ReceivedWeightG, ct);
        var logs = await db.ProductionLogs.AsNoTracking().Where(l => l.BatchId == id).GroupBy(_ => 1)
            .Select(g => new { Days = g.Select(l => l.LogDate).Distinct().Count(), Feed = g.Sum(l => l.FeedKg) }).SingleOrDefaultAsync(ct);
        var graded = await (from d in db.GradeDecisions
                            join c in db.CrabUnits on d.CrabUnitId equals c.CrabUnitId
                            where d.BatchId == id && d.IsCurrent && d.Status == "Approved" && d.WeightG != null
                            group d by new { d.FinalSize, d.FinalGrade } into g
                            select new { g.Key.FinalSize, g.Key.FinalGrade, Crabs = g.Count(), WeightG = g.Sum(d => d.WeightG!.Value) }).ToListAsync(ct);
        var gradedCrabs = graded.Sum(g => g.Crabs);
        var sizeRules = await SpecWeightLabels.LoadSizeRulesAsync(db, b.GradeRuleSetId, b.CrabType, ct);
        var grades = graded.OrderBy(g => g.FinalGrade == GradeLabels.Below).ThenByDescending(g => GradeLabels.SizeRank(g.FinalSize ?? ""))
            .Select(g => new OverviewGrade(g.FinalSize is { } size ? SpecWeightLabels.FormatRange(size, sizeRules.GetValueOrDefault(size), size) : "Chưa rõ khoảng cân",
                g.FinalGrade == GradeLabels.Below, g.Crabs, g.WeightG / 1000m)).ToList();
        var atFarmUngraded = crabs.GetValueOrDefault("Received") + crabs.GetValueOrDefault("Holding");
        var raising = new OverviewRaising(b.StockedAt, b.HarvestStartedAt, crabs.Values.Sum() - crabs.GetValueOrDefault("Returned"),
            atFarmUngraded + crabs.GetValueOrDefault("Graded") + crabs.GetValueOrDefault("Allocated"),
            crabs.GetValueOrDefault("Dead") + crabs.GetValueOrDefault("Destroyed"), logs?.Days ?? 0, logs?.Feed ?? 0,
            avgIn is { } g1 ? (int)Math.Round(g1) : null, gradedCrabs == 0 ? null : (int)Math.Round(graded.Sum(g => g.WeightG) / gradedCrabs),
            crabs.GetValueOrDefault("Lost"));

        // Cua chia cho nhà đầu tư không phải đơn bán nên không hiện như tiền bán được.
        var orders = await db.SalesOrders.AsNoTracking().Where(o => o.BatchId == id && !InactiveOrders.Contains(o.Status) && o.OrderType != Distribution.OrderType).OrderBy(o => o.PlacedAt)
            .Select(o => new
            {
                o.OrderId, o.OrderNo, o.OrderType, o.SaleReason, o.Status, o.CustomerId, o.PlacedAt, o.TotalAmount,
                Crabs = db.SalesOrderLines.Where(l => l.OrderId == o.OrderId).Sum(l => (int?)l.ConvertedCrabs) ?? 0,
                Kg = db.SalesOrderLines.Where(l => l.OrderId == o.OrderId).Sum(l => (decimal?)l.EstimatedKg) ?? 0,
            }).ToListAsync(ct);
        var orderIds = orders.Select(o => o.OrderId).ToList();
        var accepted = (await db.DeliveryAcceptances.AsNoTracking().Where(a => orderIds.Contains(a.OrderId) && a.Status == "Confirmed" && db.Shipments.Any(s => s.DeliveryRecordId == a.ShipmentId && s.Status == "Accepted"))
            .Select(a => new { a.OrderId, a.AcceptedCrabs, a.AcceptedKg, a.GoodsValue, a.CustomerConfirmedAt }).ToListAsync(ct)).ToLookup(a => a.OrderId);
        var sales = orders.Select(o =>
        {
            var got = accepted[o.OrderId].ToList();
            var done = o.Status is "Delivered" or "Completed" or "Paid";
            // Đơn giao xong lấy số cân và tiền hàng thật; đơn chưa giao xong lấy số lúc đặt.
            var real = got.Count > 0 && done;
            return new OverviewSale(o.OrderType != "PreOrder" ? "Direct" : o.SaleReason == Wholesale.SaleReason ? "Wholesale" : "Offtake",
                o.CustomerId == me.UserId, o.CustomerId == me.UserId ? o.OrderNo : null, o.Status,
                real ? got.Sum(a => a.AcceptedCrabs) : o.Crabs, real ? got.Sum(a => a.AcceptedKg) : o.Kg,
                Money(real ? got.Sum(a => a.GoodsValue ?? 0) : o.TotalAmount), done, o.PlacedAt, got.Max(a => a.CustomerConfirmedAt));
        }).ToList();

        var items = await db.StandardCostItems.AsNoTracking()
            .Where(i => i.CostVersion.BatchId == id && i.CostVersion.Status == "Locked" && (i.CostBearer == null || i.CostBearer == "Batch"))
            .Select(i => new { i.CostRecordId, i.Category, i.Quantity, i.UnitPrice }).ToListAsync(ct);
        var actual = await db.CostActuals.AsNoTracking().Where(c => c.BatchId == id).GroupBy(c => c.CostItemId)
            .Select(g => new { g.Key, Amount = g.Sum(c => c.Amount) }).ToDictionaryAsync(g => g.Key, g => g.Amount, ct);
        var costs = items.GroupBy(i => i.Category).Select(g => new OverviewCost(g.Key, g.Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice)),
            Money(g.Sum(i => actual.GetValueOrDefault(i.CostRecordId))))).OrderByDescending(c => c.Planned).ToList();
        var revenue = (await SettlementService.RevenueByTypeAsync(db, id, ct)).Select(r => new OverviewRevenue(r.Key, r.Value)).OrderByDescending(r => r.Amount).ToList();
        return new PortfolioOverview(funding, sourcing, raising, grades, atFarmUngraded, sales, costs, revenue);
    }, ct);
}

[ApiController, Authorize(Policy = Policies.Investor)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PortfolioOverviewController(PortfolioService portfolio) : ControllerBase
{
    [EndpointSummary("Toàn cảnh một Lô tôi đã góp: gọi vốn, mua cua, nuôi, phân hạng, bán, thu và chi")]
    [HttpGet("api/investor/portfolio/{batchCode}/overview")]
    public async Task<ActionResult<PortfolioOverview>> Get([StringLength(20)] string batchCode, CancellationToken ct)
        => Ok(await portfolio.OverviewAsync(batchCode, ct));
}
