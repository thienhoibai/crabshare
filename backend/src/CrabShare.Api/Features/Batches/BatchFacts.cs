using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

/// <summary>
/// Dữ liệu đi kèm của một nhóm Lô (giá chào, khoảng cân, đối tác, điểm xuất hàng), nạp một lần cho cả nhóm
/// để danh sách nhiều Lô không phải truy vấn lại cho từng Lô.
/// </summary>
internal sealed class BatchFacts
{
    private readonly Dictionary<long, Dictionary<string, GradeRule>> sizeRules = [];
    private ILookup<long, Offer> offers = null!;
    private Dictionary<long, Party> parties = null!;
    private Dictionary<long, PartySite> sites = null!;
    private IReadOnlyList<(DateTimeOffset From, decimal Value)> grade2Defaults = [];
    private DateTimeOffset now;
    private ILookup<long, RemunerationTier>? tiers;
    private Dictionary<long, SupplierRefResponse>? plannedSuppliers;
    private HashSet<long>? activeSuppliers;

    /// <summary>Quy cách chào bán của Lô, cỡ nhỏ trước, hạng cao trước.</summary>
    public IEnumerable<Offer> OffersOf(Batch b) => offers[b.BatchId];
    public Dictionary<string, GradeRule> SizeRulesOf(Batch b) => sizeRules[b.BatchId];
    public Party? PartyOf(long? partyId) => partyId is { } id ? parties.GetValueOrDefault(id) : null;
    public PartySite? SiteOf(Batch b) => b.DispatchSiteId is { } id ? sites.GetValueOrDefault(id) : null;

    /// <summary>Như <see cref="Grade2Pricing.DiscountOfAsync"/>.</summary>
    public decimal Grade2DiscountOf(Batch b)
        => b.Grade2DiscountPct ?? PlatformParameters.ValueAt(grade2Defaults, b.FundingOpenAt ?? b.ApprovedAt ?? now) ?? Grade2Pricing.FallbackDefaultPct;

    // Ba mục dưới chỉ có sau LoadTermsAsync.
    public IEnumerable<RemunerationTier> TiersOf(Batch b) => tiers![b.BatchId];
    public SupplierRefResponse? PlannedSupplierOf(Batch b) => plannedSuppliers!.GetValueOrDefault(b.BatchId);
    public bool SupplierIsActive(Batch b) => b.SupplierPartyId is { } id && activeSuppliers!.Contains(id);

    /// <summary>Nạp thêm phần chỉ hộ nuôi và Admin xem: bậc thù lao, nơi cung cấp dự kiến, vai trò của vựa.</summary>
    public async Task LoadTermsAsync(AppDbContext db, IReadOnlyCollection<Batch> batches, CancellationToken ct)
    {
        var batchIds = batches.Select(b => b.BatchId).ToList();
        tiers = (await db.RemunerationTiers.AsNoTracking().Where(t => batchIds.Contains(t.BatchId)).OrderBy(t => t.TierNo).ToListAsync(ct)).ToLookup(t => t.BatchId);
        plannedSuppliers = (await (
                from bp in db.BatchParticipants.AsNoTracking()
                join p in db.Parties.AsNoTracking() on bp.PartyId equals p.PartyId
                where batchIds.Contains(bp.BatchId) && bp.ParticipantRole == ParticipantRoles.Supplier
                orderby bp.BatchRecordId descending
                select new { bp.BatchId, Supplier = new SupplierRefResponse(p.PartyId, p.PartyCode, p.LegalName, p.Phone, p.VerificationStatus) }
            ).ToListAsync(ct)).GroupBy(x => x.BatchId).ToDictionary(g => g.Key, g => g.First().Supplier);
        var supplierIds = batches.Select(b => b.SupplierPartyId).OfType<long>().Distinct().ToList();
        activeSuppliers = supplierIds.Count == 0 ? [] : (await db.PartnerRoles.AsNoTracking()
            .Where(r => supplierIds.Contains(r.PartyId) && r.RoleType == PartnerRoleTypes.Supplier && r.Status == "Active" && r.ValidTo == null)
            .Select(r => r.PartyId).ToListAsync(ct)).ToHashSet();
    }

    public static async Task<BatchFacts> LoadAsync(AppDbContext db, PlatformParameters parameters, IReadOnlyCollection<Batch> batches, DateTimeOffset now, CancellationToken ct)
    {
        var batchIds = batches.Select(b => b.BatchId).ToList();
        var partyIds = batches.SelectMany(b => new[] { b.ExecutorPartyId, b.OfftakeBuyerPartyId, b.SupplierPartyId }).OfType<long>().Distinct().ToList();
        var siteIds = batches.Select(b => b.DispatchSiteId).OfType<long>().Distinct().ToList();
        var facts = new BatchFacts
        {
            now = now,
            grade2Defaults = batches.All(b => b.Grade2DiscountPct != null) ? [] : await parameters.HistoryAsync(ParamKeys.Grade2DiscountDefaultPct, ct),
            offers = (await db.Offers.AsNoTracking().Where(o => batchIds.Contains(o.BatchId)).Include(o => o.Spec)
                .OrderBy(o => o.Spec.SizeRank).ThenByDescending(o => o.Spec.GradeRank).ToListAsync(ct)).ToLookup(o => o.BatchId),
            parties = partyIds.Count == 0 ? [] : await db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.PartyId)).ToDictionaryAsync(p => p.PartyId, ct),
            sites = siteIds.Count == 0 ? [] : await db.PartySites.AsNoTracking().Where(s => siteIds.Contains(s.PartyRecordId)).ToDictionaryAsync(s => s.PartyRecordId, ct),
        };

        // Bộ quy tắc của Lô; Lô chưa gắn bộ nào thì dùng bộ đang áp dụng cho loại cua của Lô.
        var setIds = batches.Select(b => b.GradeRuleSetId).OfType<long>().Distinct().ToList();
        var bySet = setIds.Count == 0 ? null : (await db.GradeRules.AsNoTracking()
            .Where(r => setIds.Contains(r.RuleSetId) && r.RuleKind == "Size" && r.Metric == "WeightG").ToListAsync(ct)).ToLookup(r => r.RuleSetId);
        bool HasOwnRules(Batch b) => b.GradeRuleSetId is { } id && bySet![id].Any();
        var crabTypes = batches.Where(b => !HasOwnRules(b)).Select(b => b.CrabType).Distinct().ToList();
        var byType = crabTypes.Count == 0 ? null : (await db.GradeRuleSets.AsNoTracking()
            .Where(s => crabTypes.Contains(s.CrabType) && s.Status == "Active")
            .SelectMany(s => s.Rules.Where(r => r.RuleKind == "Size" && r.Metric == "WeightG"), (s, r) => new { s.CrabType, Rule = r })
            .ToListAsync(ct)).ToLookup(x => x.CrabType, x => x.Rule, StringComparer.OrdinalIgnoreCase);
        foreach (var b in batches)
            facts.sizeRules[b.BatchId] = SpecWeightLabels.BySize(HasOwnRules(b) ? bySet![b.GradeRuleSetId!.Value] : byType![b.CrabType]);
        return facts;
    }
}
