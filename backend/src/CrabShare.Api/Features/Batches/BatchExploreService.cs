using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

/// <summary>Q tìm theo mã Lô, tên Lô, tên trại đã công khai.</summary>
public sealed class ExploreBatchQuery : SearchQuery
{
    /// <summary>open = đang gọi vốn hoặc nhận đặt trước (mặc định); funding = chỉ Lô còn nhận vốn góp; all = mọi Lô đã công bố.</summary>
    [RegularExpression("^(open|funding|all)$")] public string Scope { get; set; } = "open";
    [RegularExpression("^(FatteningMudCrab|RoeCrab|YoungFemaleCrab|OilRoeCrab)$")] public string? CrabType { get; set; }
    [RegularExpression("^(P|T|A)$")] public string? BatchMode { get; set; }
    /// <summary>Toạ độ địa chỉ giao của khách: chỉ hiện Lô có bán kính giao phủ địa chỉ này (BR-084).</summary>
    [Range(-90, 90)] public decimal? Latitude { get; set; }
    [Range(-180, 180)] public decimal? Longitude { get; set; }
}

public sealed record ExploreOffer(string SpecCode, string SpecName, string SizeCode, string GradeCode, long PricePerKg, int ConversionWeightG,
    int OfferedQuantity);
public sealed record ExploreCostCategory(string Category, long Amount);
public sealed record ExploreCostNote(string Category, string Description, string Level, decimal? DeviationPct, string? Basis, string? Message);
public sealed record ExploreBatchResponse(
    string BatchCode, string BatchMode, string Status, string Title, string CrabType, string ExecutorName,
    int PlannedQuantity, int? FundedQuantity, bool HasHolding, short? HoldingDays, short? SaleDays, int? ExpectedAvgWeightG, string? ExpectedGrade,
    DateOnly? ExpectedReceiptDate, decimal? DeliveryRadiusKm, decimal? DistanceKm,
    long StandardCostTotal, long? StandardCostPerCrab, IReadOnlyList<ExploreOffer> Offers, long? FloorPricePerKg, string? OfftakeBuyerName,
    decimal? PlatformFeeRatePct, string SettlementBasis,
    long TargetCapital, long ConfirmedCapital, long ReservedCapital, long RemainingCapital, int InvestorCount, long MinContribution,
    int SellableCrabs, int DepositedPreorderCrabs, decimal PreorderRatioPct,
    DateTimeOffset? FundingOpenAt, DateTimeOffset? FundingDeadline, DateTimeOffset? PreorderDeadline,
    IReadOnlyList<ExploreCostCategory>? CostByCategory, PublicFarmProfile? PublicFarm = null,
    int? MinOrderCrabs = null, decimal? DepositPct = null,
    long? MinViableCapital = null, decimal? SurvivalThresholdPct = null, decimal? BaseRemunerationPct = null,
    long? PeerMedianCostPerCrab = null, int PeerBatchCount = 0, IReadOnlyList<ExploreCostNote>? CostNotes = null,
    CapitalPlanSummaryResponse? CapitalPlanSummary = null, decimal? Grade2DiscountPct = null);

/// <summary>
/// Trang gọi vốn và trang đặt trước (BR-056, BR-084, BR-220). Chỉ số đã phát sinh, giá và rủi ro; không có lợi nhuận hay lợi suất kỳ vọng
/// (BR-219). Số liệu công khai chỉ gồm số tổng, không có thông tin cá nhân.
/// </summary>
public sealed class BatchExploreService(AppDbContext db, TimeProvider clock, IBatchLifecycleHooks hooks, PlatformParameters parameters,
    PublicFarmProfileService? publicFarms = null, CapitalPolicyService? capitalPolicies = null)
{
    private static readonly string[] PublishedStatuses = ["Funding", "Sourcing", "InProduction", "Harvesting", "Selling", "Settlement", "Closed"];

    public async Task<PagedResult<ExploreBatchResponse>> ListAsync(ExploreBatchQuery query, PageQuery paging, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var batches = db.Batches.AsNoTracking().Where(b => b.ApprovedAt != null && PublishedStatuses.Contains(b.Status) &&
            (query.CrabType == null || b.CrabType == query.CrabType) && (query.BatchMode == null || b.BatchMode == query.BatchMode));
        if (query.Scope != "all")
        {
            var fundingOnly = query.Scope == "funding";
            batches = batches.Where(b => b.BatchMode == "P" &&
                ((b.Status == "Funding" && b.CapitalClosedAt == null && b.FundingOpenAt <= now && b.FundingDeadline > now) ||
                 (!fundingOnly && (b.Status == "Sourcing" || b.Status == "InProduction"))));
        }
        // Không dùng Matching: trang công khai chỉ tìm theo tên bên thực hiện đang hiện trên thẻ Lô.
        foreach (var (word, _) in query.Words())
        {
            if (PagingExtensions.IsShortNumber(word))
            {
                var number = BatchSearch.WholeNumber(word);
                batches = batches.Where(b => EF.Functions.Like(" " + b.BatchCode + " " + b.Title + " ", number)
                    || db.Parties.Any(p => p.PartyId == b.ExecutorPartyId && EF.Functions.Like(" " + p.LegalName + " ", number)));
                continue;
            }
            batches = batches.Where(b => b.BatchCode.Contains(word) || EF.Functions.Collate(b.Title, PagingExtensions.NoAccent).Contains(word)
                || db.Parties.Any(p => p.PartyId == b.ExecutorPartyId && EF.Functions.Collate(p.LegalName, PagingExtensions.NoAccent).Contains(word)));
        }
        var ordered = batches.OrderBy(b => b.FundingDeadline ?? b.PreorderDeadline).ThenByDescending(b => b.BatchId);

        // Chọn xong các Lô của trang rồi mới nạp vốn, giá chào, chi phí của đúng các Lô đó.
        PagedResult<Batch> page;
        if (query.Latitude is { } lat && query.Longitude is { } lng)
        {
            // Lọc theo bán kính giao tính trong bộ nhớ, chỉ cần toạ độ điểm xuất hàng của từng Lô.
            var inRange = (await ordered.Select(b => new
                {
                    Batch = b,
                    Site = db.PartySites.Where(s => s.PartyRecordId == b.DispatchSiteId).Select(s => new { s.Latitude, s.Longitude }).FirstOrDefault(),
                }).ToListAsync(ct))
                .Where(x => x.Site is { Latitude: { } sLat, Longitude: { } sLng } && DistanceKm(lat, lng, sLat, sLng) <= DeliveryRange.RadiusOf(x.Batch))
                .Select(x => x.Batch).ToList();
            page = new PagedResult<Batch>(inRange.Skip((int)Math.Min(int.MaxValue, (long)(paging.Page - 1) * paging.PageSize)).Take(paging.PageSize).ToList(),
                paging.Page, paging.PageSize, inRange.Count);
        }
        else if (query.Latitude is not null) return new PagedResult<ExploreBatchResponse>([], paging.Page, paging.PageSize, 0);
        else page = await ordered.ToPagedAsync(paging, ct);

        return page.With(await ResponsesAsync(page.Items, query, false, ct));
    }

    public async Task<ExploreBatchResponse> GetAsync(string code, CancellationToken ct)
    {
        var b = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code && b.ApprovedAt != null && PublishedStatuses.Contains(b.Status), ct)
                ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô đã công bố.");
        return (await ResponsesAsync([b], new ExploreBatchQuery { Scope = "all" }, true, ct)).Single();
    }

    private sealed record Capital(long BatchId, string Status, decimal Amount, long InvestorId);

    private sealed record ExploreFacts(DateTimeOffset Now, BatchFacts Batch, ILookup<long, Capital> Contributions, Dictionary<long, StandardCostVersion> Costs,
        Dictionary<long, int> Dead, Dictionary<long, int> Restocked, IReadOnlyDictionary<long, int> Deposited,
        IReadOnlyList<(DateTimeOffset From, decimal Value)> MinOrderCrabs, IReadOnlyList<(DateTimeOffset From, decimal Value)> DepositRates);

    /// <summary>Mô tả nhiều Lô; số truy vấn của danh sách (detail = false) không đổi theo số Lô.</summary>
    private async Task<IReadOnlyList<ExploreBatchResponse>> ResponsesAsync(IReadOnlyList<Batch> page, ExploreBatchQuery query, bool detail, CancellationToken ct)
    {
        if (page.Count == 0) return [];
        var now = clock.GetUtcNow();
        var ids = page.Select(b => b.BatchId).ToList();
        var producing = page.Where(b => b.BatchMode == "P" && b.FundedQuantity != null).Select(b => b.BatchId).ToList();
        var facts = new ExploreFacts(now, await BatchFacts.LoadAsync(db, parameters, page, now, ct),
            (await db.Contributions.AsNoTracking().Where(c => ids.Contains(c.BatchId) && (c.Status == "Confirmed" || (c.Status == "Reserved" && c.ExpiresAt > now)))
                .Select(c => new Capital(c.BatchId, c.Status, c.Amount, c.InvestorId)).ToListAsync(ct)).ToLookup(c => c.BatchId),
            await db.StandardCostVersions.AsNoTracking().Include(v => v.StandardCostItems)
                .Where(v => ids.Contains(v.BatchId) && v.Status == "Locked").ToDictionaryAsync(v => v.BatchId, ct),
            producing.Count == 0 ? [] : await db.CrabUnits.Where(c => producing.Contains(c.BatchId) && (c.InventoryStatus == "Dead" || c.InventoryStatus == "Lost"))
                .GroupBy(c => c.BatchId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct),
            producing.Count == 0 ? [] : await db.BoxAssignments.Where(a => producing.Contains(a.BatchId) && a.Reason == "Restock")
                .GroupBy(a => a.BatchId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct),
            await hooks.DepositedPreorderCrabsAsync(ids, ct),
            await parameters.HistoryAsync(ParamKeys.MinOrderCrabs, ct), await parameters.HistoryAsync(ParamKeys.DepositRatePct, ct));
        var result = new List<ExploreBatchResponse>(page.Count);
        foreach (var b in page) result.Add(await ResponseAsync(b, facts, query, detail, ct));
        return result;
    }

    private async Task<ExploreBatchResponse> ResponseAsync(Batch b, ExploreFacts facts, ExploreBatchQuery query, bool detail, CancellationToken ct)
    {
        var site = facts.Batch.SiteOf(b);
        decimal? distance = query.Latitude is { } lat && query.Longitude is { } lng && site?.Latitude is { } sLat && site.Longitude is { } sLng
            ? DistanceKm(lat, lng, sLat, sLng) : null;
        var contributions = facts.Contributions[b.BatchId].ToList();
        var confirmed = (long)contributions.Where(c => c.Status == "Confirmed").Sum(c => c.Amount);
        var reserved = (long)contributions.Where(c => c.Status == "Reserved").Sum(c => c.Amount);
        var cost = facts.Costs.GetValueOrDefault(b.BatchId);
        var total = cost is null ? 0 : BatchService.CostTotal(cost.StandardCostItems);
        var perCrab = b.StandardCostPerCrab is { } locked ? (long)locked : (long?)null;
        int sellable;
        if (b.BatchMode == "P" && b.FundedQuantity is { } fq)
        {
            sellable = Math.Max(0, fq - Math.Max(0, facts.Dead.GetValueOrDefault(b.BatchId) - facts.Restocked.GetValueOrDefault(b.BatchId)));
        }
        else
        {
            sellable = SellableCrabs(b, confirmed);
        }
        var deposited = facts.Deposited.GetValueOrDefault(b.BatchId);
        var funded = b.BatchMode == "P" ? (b.FundedQuantity ?? sellable) : b.SeedQuantity;
        var sizeRules = facts.Batch.SizeRulesOf(b);
        var offers = facts.Batch.OffersOf(b)
            .Select(o => new ExploreOffer(o.Spec.SpecCode,
                SpecWeightLabels.FormatRange(o.Spec.SizeCode, sizeRules.GetValueOrDefault(o.Spec.SizeCode), o.Spec.Name),
                o.Spec.SizeCode, o.Spec.GradeCode, (long)o.PricePerKg, o.ConversionWeightG, o.OfferedQuantity))
            .ToList();
        var categories = detail && cost is not null
            ? cost.StandardCostItems.Where(i => i.CostBearer is null or "Batch").GroupBy(i => i.Category).OrderBy(g => g.Key)
                .Select(g => new ExploreCostCategory(g.Key, g.Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice)))).ToList()
            : null;
        var moment = b.FundingOpenAt ?? b.ApprovedAt ?? facts.Now;
        var minOrderCrabs = (int?)PlatformParameters.ValueAt(facts.MinOrderCrabs, moment);
        var paramDepositRatePct = PlatformParameters.ValueAt(facts.DepositRates, moment);

        long? peerMedianCostPerCrab = null;
        var peerBatchCount = 0;
        IReadOnlyList<ExploreCostNote>? costNotes = null;
        var normCfg = detail && b.BatchMode == "P"
            ? await CostNormEvaluator.LoadAsync(parameters, moment, ct)
            : CostNormEvaluator.DefaultConfig;
        var feedPeers = detail && b.BatchMode == "P" && b.HasHolding ? await FeedPricePeers.LoadAsync(db, b.BatchId, ct) : null;
        if (detail && b.BatchMode == "P")
        {
            var peerCosts = await db.Batches.AsNoTracking()
                .Where(p => p.BatchId != b.BatchId && p.BatchMode == "P" && p.CrabType == b.CrabType &&
                            p.ApprovedAt != null && PublishedStatuses.Contains(p.Status) && p.StandardCostPerCrab != null && p.StandardCostPerCrab > 0)
                .Select(p => (long)p.StandardCostPerCrab!.Value)
                .OrderBy(x => x)
                .ToListAsync(ct);
            peerBatchCount = peerCosts.Count;
            if (peerCosts.Count > 0)
            {
                var mid = peerCosts.Count / 2;
                peerMedianCostPerCrab = peerCosts.Count % 2 == 1
                    ? peerCosts[mid]
                    : (peerCosts[mid - 1] + peerCosts[mid]) / 2;
            }
            if (cost is not null && b.HasHolding)
            {
                var (itemAssessments, _) = CostNormEvaluator.EvaluateSaved(b, cost.StandardCostItems.ToList(), normCfg, feedPeers);
                var notes = cost.StandardCostItems
                    .OrderBy(i => i.CostRecordId)
                    .Select(i => (Item: i, Eval: itemAssessments.GetValueOrDefault(i.CostRecordId)))
                    .Where(x => x.Eval is not null && x.Eval.Level != "Ok")
                    .Select(x => new ExploreCostNote(x.Item.Category, x.Item.Description, x.Eval!.Level, x.Eval.DeviationPct, x.Item.Basis, x.Eval.Message))
                    .ToList();
                if (notes.Count > 0) costNotes = notes;
            }
        }

        CapitalPlanSummaryResponse? capitalPlanSummary = null;
        if (detail && b.BatchMode == "P" && b.HasHolding && cost is not null)
        {
            var policy = capitalPolicies is not null
                ? await capitalPolicies.GetEffectiveAsync(b.CrabType, b.FundingOpenAt ?? b.ApprovedAt, ct)
                : CapitalPolicyService.FallbackFor(b.CrabType);
            var sourcingPlans = await db.BatchSourcingPlans.AsNoTracking()
                .Where(sp => sp.CostVersionId == cost.CostRecordId)
                .OrderBy(sp => sp.SequenceNo)
                .ToListAsync(ct);
            capitalPlanSummary = CapitalDisbursementRuleBuilder.Build(
                b, cost.StandardCostItems.ToList(), sourcingPlans, policy, maskSupplierContact: true, normCfg, feedPeers, cost.SeedWeightTolerancePct);
        }
        var target = (long)b.TargetCapital;
        return new ExploreBatchResponse(b.BatchCode, b.BatchMode, b.Status, b.Title, b.CrabType,
            facts.Batch.PartyOf(b.ExecutorPartyId)?.LegalName ?? "", b.SeedQuantity, b.FundedQuantity, b.HasHolding,
            b.HasHolding ? b.CycleDays : null, b.SaleDays, b.ExpectedAvgWeightG, b.ExpectedGrade, b.ExpectedReceiptDate, DeliveryRange.RadiusOf(b),
            distance is null ? null : decimal.Round(distance.Value, 1), total, perCrab, offers,
            b.FloorPricePerKg is { } floor ? (long)floor : null,
            facts.Batch.PartyOf(b.OfftakeBuyerPartyId)?.LegalName, b.PlatformFeeRatePct, b.SettlementBasis,
            b.BatchMode == "P" ? target : 0, confirmed, reserved, b.BatchMode == "P" ? Math.Max(0, target - confirmed - reserved) : 0,
            contributions.Where(c => c.Status == "Confirmed").Select(c => c.InvestorId).Distinct().Count(), (long)b.MinContribution,
            sellable, deposited, funded > 0 ? decimal.Round(deposited * 100m / funded, 2) : 0,
            b.FundingOpenAt, b.FundingDeadline, b.PreorderDeadline, categories,
            publicFarms is null ? null : await publicFarms.GetAsync(b.OperatorId, ct),
            minOrderCrabs, paramDepositRatePct,
            b.BatchMode == "P" ? (long)b.MinViableCapital : null,
            b.BatchMode == "P" ? b.SurvivalThresholdPct : null,
            b.BatchMode == "P" ? b.BaseRemunerationPct : null,
            peerMedianCostPerCrab, peerBatchCount, costNotes, capitalPlanSummary,
            facts.Batch.Grade2DiscountOf(b));
    }

    /// <summary>BR-055: lô P bán trước được số con đã có vốn (phần nguyên của vốn đã xác nhận ÷ Chi phí chuẩn mỗi con);
    /// lô T, A bằng sản lượng kế hoạch; không vượt sản lượng kế hoạch.</summary>
    public static int SellableCrabs(Batch b, long confirmedCapital)
    {
        if (b.BatchMode != "P") return b.SeedQuantity;
        if (b.FundedQuantity is { } funded) return funded;
        if (b.StandardCostPerCrab is not { } perCrab || perCrab <= 0) return 0;
        return (int)Math.Min(b.SeedQuantity, confirmedCapital / (long)perCrab);
    }

    /// <summary>Khoảng cách theo đường tròn lớn (km).</summary>
    public static decimal DistanceKm(decimal lat1, decimal lng1, decimal lat2, decimal lng2)
    {
        const double r = 6371.0088;
        double Rad(decimal d) => (double)d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLng = Rad(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return (decimal)(2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a))));
    }
}
