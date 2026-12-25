using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>Một loại cua còn mua được của Lô: khoảng cân, Đạt hay loại 2, số con còn lại và giá đã khoá.</summary>
public sealed record WholesaleItem(string SpecCode, string SpecName, string Size, bool IsGrade2, int Available, int AverageWeightG, long PricePerKg);
public sealed record WholesaleLot(string BatchCode, string Title, string CrabType, int Available, int MinOrderCrabs, decimal DepositRatePct, int HoldMinutes,
    DateTimeOffset EarliestReceiveAt, IReadOnlyList<WholesaleItem> Items, int ReceiveOpenHour, int ReceiveCloseHour, int ReceiveMinuteStep,
    DateTimeOffset? SalesCloseAt = null, DateTimeOffset? MaxReceiveAt = null, int MaxDeliveries = 1,
    DateTimeOffset? DiscountEndsAt = null, decimal? DiscountPct = null, int LastPackCrabs = 1);

public sealed record WholesaleOrderLine
{
    [Required, MaxLength(40)] public string SpecCode { get; init; } = "";
    [Range(1, 100_000)] public int Crabs { get; init; }
}

/// <summary>Một đợt giao của đơn sỉ: giờ nhận và số con từng loại giao trong đợt đó.</summary>
public sealed record WholesaleDelivery
{
    public DateTimeOffset ReceiveAt { get; init; }
    [Required, MinLength(1), MaxLength(20)] public List<WholesaleOrderLine> Lines { get; init; } = [];
}

public sealed record WholesaleOrderRequest
{
    [Required, MaxLength(40)] public string BatchCode { get; init; } = "";
    [Required, MinLength(1), MaxLength(20)] public List<WholesaleOrderLine> Lines { get; init; } = [];
    public long DeliverySiteId { get; init; }
    public DateTimeOffset ReceiveAt { get; init; }
    public bool AcceptFreshnessRisk { get; init; }
    /// <summary>Chia đợt giao ngay lúc đặt. Bỏ trống thì cả đơn giao một đợt lúc <see cref="ReceiveAt"/>.</summary>
    [MaxLength(10)] public List<WholesaleDelivery>? Deliveries { get; init; }
}

/// <summary>Quy ước chung của đơn khách sỉ mua cua dư: đơn đặt cọc như bao tiêu, phân biệt bằng lý do bán.</summary>
public static class Wholesale
{
    public const string SaleReason = "Surplus";
    public const int FallbackHoldMinutes = 120;
    public const int FallbackReceiveOpenHour = 7;
    public const int FallbackReceiveCloseHour = 20;
    public const int FallbackReceiveMinuteStep = 30;
    public const int FallbackMaxDeliveries = 2;
    public const int FallbackLastPackCrabs = 30;

    /// <summary>
    /// Giờ nhận hàng (giờ Việt Nam) phải nằm trong khung giờ nhận, rơi đúng bước phút; mốc cuối khung chỉ nhận đúng giờ tròn.
    /// Trả câu giải thích khi giờ không hợp lệ, null khi nhận được.
    /// </summary>
    public static string? ReceiveTimeProblem(DateTimeOffset receiveAt, int openHour, int closeHour, int minuteStep)
    {
        var local = receiveAt.ToOffset(TimeSpan.FromHours(7));
        var minutes = local.Hour * 60 + local.Minute;
        var inWindow = minutes >= openHour * 60 && minutes <= closeHour * 60;
        if (!inWindow || local.Second != 0 || local.Minute % minuteStep != 0)
            return $"Giờ nhận hàng chỉ từ {openHour:00}:00 đến {closeHour:00}:00, mỗi {minuteStep} phút một mốc.";
        return null;
    }

    /// <summary>
    /// Chia đợt giao: không quá số đợt cho phép, mỗi đợt đủ số con tối thiểu của một đơn, hai đợt khác giờ nhận
    /// và cộng lại đúng số con đã đặt của từng loại. Trả câu giải thích khi chia chưa đúng, null khi được.
    /// </summary>
    public static string? DeliveriesProblem(IReadOnlyDictionary<string, int> ordered, IReadOnlyList<WholesaleDelivery> deliveries, int maxDeliveries, int minimum)
    {
        if (deliveries.Count > maxDeliveries)
            return maxDeliveries == 1 ? "Đơn mua sỉ chỉ giao một đợt." : $"Mỗi đơn chỉ chia tối đa {maxDeliveries} đợt giao.";
        if (deliveries.Count > 1)
            for (var i = 0; i < deliveries.Count; i++)
                if (deliveries[i].Lines.Sum(l => l.Crabs) is var crabs && crabs < minimum)
                    return $"Đợt {i + 1} có {crabs} con. Mỗi đợt cần ít nhất {minimum} con.";
        if (deliveries.Select(d => d.ReceiveAt.UtcDateTime).Distinct().Count() != deliveries.Count)
            return "Mỗi đợt cần một giờ nhận khác nhau.";
        var split = deliveries.SelectMany(d => d.Lines).GroupBy(l => l.SpecCode.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Sum(l => l.Crabs));
        return split.Count == ordered.Count && ordered.All(o => split.GetValueOrDefault(o.Key) == o.Value)
            ? null : "Tổng số con của các đợt phải bằng đúng số con đã đặt của từng loại.";
    }

    /// <summary>Mã dòng đơn: cua loại 2 dùng chung quy cách với cua Đạt cùng khoảng cân nên cần mã riêng.</summary>
    public static string LineCode(string specCode, string? grade)
        => grade == GradeLabels.Below ? specCode.Replace("-G1", "-" + GradeLabels.Below) : specCode;

    public static string LineName(string name, string? grade)
        => grade == GradeLabels.Below ? name.Replace(" chắc thịt", "").Replace(" có gạch", "") + " · Loại 2" : name;

    /// <summary>
    /// Số con được đặt: từ mức tối thiểu trở lên, để lại bao nhiêu cũng được. Lô còn từ <paramref name="lastPack"/> con trở xuống thì phần còn lại
    /// là gói cuối, bán nguyên gói. Trả câu giải thích khi số con không hợp lệ, null khi đặt được.
    /// </summary>
    public static string? QuantityProblem(int crabs, int available, int minimum, int lastPack)
    {
        if (crabs > available) return $"Lô chỉ còn {available} con.";
        if (crabs == available) return null;
        if (available <= LastPackUpTo(minimum, lastPack)) return $"Lô chỉ còn gói cuối {available} con, bán nguyên gói.";
        return crabs < minimum ? $"Mỗi đơn tối thiểu {minimum} con." : null;
    }

    /// <summary>Còn từ số con này trở xuống thì thành gói cuối; phần ít hơn mức tối thiểu của một đơn luôn là gói cuối, nếu không sẽ không ai đặt được.</summary>
    public static int LastPackUpTo(int minimum, int lastPack) => Math.Max(minimum - 1, lastPack);
}

public sealed partial class DirectSaleService
{
    private sealed record WholesaleCrab(CrabUnit Crab, GradeDecision Decision);
    private sealed record WholesaleGroup(WholesaleItem Item, ProductSpecification Spec, Offer Offer, bool Below, List<WholesaleCrab> Crabs);

    /// <summary>Lô nào có cua dư đang rao: đã phân hạng xong; mọi cua chỉ bán qua web, kể cả Lô có bên thu mua cuối Lô.</summary>
    private IQueryable<Batch> WholesaleBatches() => db.Batches.Where(b => (b.Status == "Selling" || (b.Status == "Liquidating" && b.BatchMode == "P")) && b.BatchMode != "X"
        && db.CrabUnits.Any(c => c.BatchId == b.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")));

    /// <summary>Cua còn mua được, gom theo khoảng cân và loại, giá lấy từ giá đã khoá khi tạo Lô.</summary>
    private async Task<List<WholesaleGroup>> WholesaleGroupsAsync(Batch batch, IReadOnlySet<string> packed, CancellationToken ct, DiscountRound? discount = null)
    {
        var now = clock.GetUtcNow();
        var cut = discount?.IsActive(now) == true ? discount.Pct : (decimal?)null;
        if (await SubstandardPricingAsync(batch, ct) is not { } pricing) return [];
        var offers = await db.Offers.AsNoTracking().Include(o => o.Spec).Where(o => o.BatchId == batch.BatchId).ToListAsync(ct);
        var rows = await (from c in db.CrabUnits
                          join d in db.GradeDecisions on c.CrabUnitId equals d.CrabUnitId
                          where c.BatchId == batch.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")
                                && d.IsCurrent && d.Status == "Approved" && d.FoodSafety == "Pass" && d.WeightG > 0 && d.FinalSize != null && d.FinalGrade != null
                                && !db.InventoryAllocations.Any(a => a.CrabUnitId == c.CrabUnitId && a.ReleasedAt == null)
                          orderby d.DecidedAt, c.CrabUnitId
                          select new { Crab = c, Decision = d }).ToListAsync(ct);
        var specs = await db.ProductSpecifications.AsNoTracking().Where(s => s.CrabType == batch.CrabType).ToDictionaryAsync(s => s.SpecCode, ct);
        var groups = new List<WholesaleGroup>();
        foreach (var g in rows.Where(r => !packed.Contains(r.Crab.CrabCode))
                     .GroupBy(r => (Size: r.Decision.FinalSize!, Below: r.Decision.FinalGrade == GradeLabels.Below))
                     .OrderBy(g => g.Key.Below).ThenByDescending(g => GradeLabels.SizeRank(g.Key.Size)))
        {
            var grade = g.Key.Below ? GradeLabels.Below : GradeLabels.Grade1;
            var offer = Grade2Pricing.OfferFor(g.Key.Size, offers, o => o.Spec.SizeCode, o => o.PricePerKg);
            if (offer is null || pricing(g.Key.Size, grade) is not { } listed) continue; // Lô không chào giá cua ngoài quy cách thì không bán
            var price = cut is { } pct ? SurplusRound.DiscountedPrice(listed, pct) : listed;
            if (GradeLabels.SpecCode(batch.CrabType, g.Key.Size, GradeLabels.Grade1) is not { } code || !specs.TryGetValue(code, out var spec)) continue;
            var crabs = g.Select(r => new WholesaleCrab(r.Crab, r.Decision)).ToList();
            var average = (int)Math.Round(crabs.Average(c => (double)c.Decision.WeightG!.Value));
            groups.Add(new(new WholesaleItem(Wholesale.LineCode(code, grade), Wholesale.LineName(spec.Name, grade), g.Key.Size, g.Key.Below,
                crabs.Count, average, price), spec, offer, g.Key.Below, crabs));
        }
        return groups;
    }

    /// <summary>Cua đang nằm trong gói bán lại của đơn mất cọc thì không rao thêm lần nữa.</summary>
    private async Task<HashSet<string>> PackedCrabsAsync(CancellationToken ct)
        => (await PacksAsync(null, ct)).SelectMany(p => p.Crabs.Select(c => c.Code)).ToHashSet();

    private async Task<(int OpenHour, int CloseHour, int MinuteStep)> ReceiveWindowAsync(DateTimeOffset now, CancellationToken ct)
        => ((int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleReceiveOpenHour, Wholesale.FallbackReceiveOpenHour, now, ct),
            (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleReceiveCloseHour, Wholesale.FallbackReceiveCloseHour, now, ct),
            (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleReceiveMinuteStep, Wholesale.FallbackReceiveMinuteStep, now, ct));

    /// <summary>Đợt giảm giá: trả trước 100% và mỗi đơn từ số con của đợt; ngoài đợt theo tham số của Lô.</summary>
    private async Task<(int MinCrabs, decimal DepositRate, int HoldMinutes)> WholesaleTermsAsync(Batch batch, DateTimeOffset now, CancellationToken ct,
        DiscountRound? discount = null)
    {
        var moment = batch.FundingOpenAt ?? batch.ApprovedAt ?? now;
        var hold = (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleHoldMinutes, Wholesale.FallbackHoldMinutes, now, ct);
        if (discount?.IsActive(now) == true) return (discount.MinCrabs, 100m, hold);
        return (await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, moment, ct), await parameters.GetAsync(ParamKeys.DepositRatePct, moment, ct), hold);
    }

    private async Task<int> MaxDeliveriesAsync(DateTimeOffset now, CancellationToken ct)
        => (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleMaxDeliveries, Wholesale.FallbackMaxDeliveries, now, ct);

    /// <summary>Mức thành gói cuối lấy theo lúc này (không khoá theo lúc mở Lô) để Admin chỉnh là áp dụng ngay cho Lô đang bán.</summary>
    private async Task<int> LastPackAsync(DateTimeOffset now, CancellationToken ct)
        => (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleLastPackCrabs, Wholesale.FallbackLastPackCrabs, now, ct);

    /// <summary>Giờ nhận sớm nhất: hết thời gian chờ cọc rồi trại vẫn đủ thời gian báo trước để lập chuyến.</summary>
    private static DateTimeOffset EarliestReceiveAt(DateTimeOffset now, int holdMinutes)
        => now.AddMinutes(holdMinutes).AddHours(DeliveryService.MinimumNoticeHours);

    public async Task<IReadOnlyList<WholesaleLot>> WholesaleLotsAsync(CancellationToken ct)
    {
        var batches = await WholesaleBatches().AsNoTracking().OrderBy(b => b.SellingStartedAt).ToListAsync(ct);
        if (batches.Count == 0) return [];
        var packed = await PackedCrabsAsync(ct);
        var now = clock.GetUtcNow();
        var window = await ReceiveWindowAsync(now, ct);
        var maxReceiveHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleMaxReceiveHours, SellingPolicy.DefaultWholesaleMaxReceiveHours, now, ct);
        var maxDeliveries = await MaxDeliveriesAsync(now, ct);
        var lastPack = await LastPackAsync(now, ct);
        var lots = new List<WholesaleLot>();
        foreach (var batch in batches)
        {
            var discount = await SurplusRound.DiscountAsync(db, parameters, batch, ct);
            if (!SellingPolicy.IsWholesaleOpen(batch, now, discount)) continue;
            var items = (await WholesaleGroupsAsync(batch, packed, ct, discount)).Select(g => g.Item).ToList();
            if (items.Count == 0) continue;
            var (min, rate, hold) = await WholesaleTermsAsync(batch, now, ct, discount);
            var inDiscount = discount?.IsActive(now) == true;
            // Trong đợt giảm giá trang Lô chỉ hiện ngày kết thúc bán (của đợt), không báo trước việc giảm giá ở hạn bán gốc.
            lots.Add(new(batch.BatchCode, batch.Title, batch.CrabType, items.Sum(i => i.Available), min, rate, hold, EarliestReceiveAt(now, hold), items,
                window.OpenHour, window.CloseHour, window.MinuteStep, SellingPolicy.OrderDeadline(batch, now, discount),
                SellingPolicy.MaxWholesaleReceiveAtFrom(now, maxReceiveHours), maxDeliveries,
                inDiscount ? discount!.EndsAt : null, inDiscount ? discount!.Pct : null,
                Wholesale.LastPackUpTo(min, lastPack)));
        }
        return lots;
    }

    /// <summary>
    /// Khách sỉ đặt cua dư: giữ đúng các con cua ngay lúc đặt, chờ cọc; có cọc thì đơn đi tiếp luồng giao hàng và nghiệm thu của đơn bao tiêu.
    /// </summary>
    public async Task<PreorderResponse> OrderWholesaleAsync(WholesaleOrderRequest req, PartyDirectory directory, PreorderService preorders, CancellationToken ct)
    {
        BatchService.Validate(req);
        foreach (var l in req.Lines) BatchService.Validate(l);
        foreach (var d in req.Deliveries ?? [])
        {
            BatchService.Validate(d);
            foreach (var l in d.Lines) BatchService.Validate(l);
        }
        if (req.Lines.Select(l => l.SpecCode).Distinct().Count() != req.Lines.Count)
            throw new BusinessRuleException("wholesale.duplicate_line", "Mỗi loại cua chỉ chọn một lần.");
        var orderNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var userId = me.UserId;
            if (!await db.Customers.AnyAsync(c => c.UserId == userId, ct))
                throw new ForbiddenException("preorder.customer_required", "Tài khoản chưa có hồ sơ khách hàng.");
            var partyId = await directory.PartyIdOfUserAsync(userId, ct);
            await directory.RequireCanBuyAsync(userId, ct);
            var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {req.BatchCode}")
                            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            if (!await WholesaleBatches().AnyAsync(b => b.BatchId == batch.BatchId, ct))
                throw new BusinessRuleException("wholesale.not_open", "Lô này hiện không còn cua bán sỉ.");
            if (await directory.IsExecutorOrRelatedAsync(batch.BatchId, partyId, ct))
                throw new ForbiddenException("preorder.related_party", "Người nuôi của Lô và bên liên quan không được mua cua của Lô mình.");
            var now = clock.GetUtcNow();
            var discount = await SurplusRound.DiscountAsync(db, parameters, batch, ct);
            if (!SellingPolicy.IsWholesaleOpen(batch, now, discount))
                throw new BusinessRuleException("wholesale.sales_window_closed", "Lô đã hết thời hạn bán sỉ hoặc chưa hoàn tất kiểm phẩm cuối cùng.");
            if (discount?.IsActive(now) == true)
            {
                if (await db.CapitalShares.AnyAsync(s => s.BatchId == batch.BatchId && s.InvestorId == userId, ct))
                    throw new ForbiddenException("wholesale.discount_investor", "Nhà đầu tư của Lô không mua cua trong đợt giảm giá của chính Lô mình.");
                if (await SurplusRound.OverdueDepositsAsync(db, batch.BatchId, userId, ct) >= 2)
                    throw new ForbiddenException("wholesale.discount_overdue", "Bạn đã để quá hạn cọc 2 đơn ở Lô này nên không mua được trong đợt giảm giá.");
            }
            if (await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId && o.CustomerId == userId && o.OrderType == "PreOrder"
                    && o.SaleReason == Wholesale.SaleReason && o.Status == PreorderStatus.PendingDeposit && o.HoldExpiresAt > now, ct))
                throw new ConflictException("wholesale.pending_exists", "Bạn đang có một đơn chờ cọc ở Lô này. Hãy chuyển cọc hoặc huỷ đơn đó trước.");

            var groups = await WholesaleGroupsAsync(batch, await PackedCrabsAsync(ct), ct, discount);
            var picks = new List<(WholesaleGroup Group, List<WholesaleCrab> Crabs)>();
            foreach (var l in req.Lines)
            {
                var code = l.SpecCode.Trim().ToUpperInvariant();
                var group = groups.SingleOrDefault(g => g.Item.SpecCode == code)
                    ?? throw new ConflictException("wholesale.item_unavailable", "Loại cua bạn chọn vừa hết. Hãy tải lại trang.");
                if (l.Crabs > group.Crabs.Count)
                    throw new ConflictException("wholesale.exceeds_stock", $"{group.Item.SpecName} chỉ còn {group.Crabs.Count} con.");
                picks.Add((group, group.Crabs.Take(l.Crabs).ToList()));
            }
            var (minCrabs, rate, holdMinutes) = await WholesaleTermsAsync(batch, now, ct, discount);
            var count = picks.Sum(p => p.Crabs.Count);
            if (Wholesale.QuantityProblem(count, groups.Sum(g => g.Crabs.Count), minCrabs, await LastPackAsync(now, ct)) is { } problem)
                throw new BusinessRuleException("wholesale.quantity", problem);
            var deliveries = req.Deliveries is { Count: > 0 } wanted ? wanted.OrderBy(d => d.ReceiveAt).ToList()
                : [new WholesaleDelivery { ReceiveAt = req.ReceiveAt, Lines = req.Lines }];
            if (Wholesale.DeliveriesProblem(picks.ToDictionary(p => p.Group.Item.SpecCode, p => p.Crabs.Count), deliveries, await MaxDeliveriesAsync(now, ct), minCrabs) is { } splitProblem)
                throw new BusinessRuleException("wholesale.deliveries", splitProblem);
            if (deliveries[0].ReceiveAt < EarliestReceiveAt(now, holdMinutes))
                throw new BusinessRuleException("wholesale.receive_time",
                    $"Giờ nhận phải từ {EarliestReceiveAt(now, holdMinutes).ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy} trở đi để trại kịp chuẩn bị.");
            var maxReceiveHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleMaxReceiveHours, SellingPolicy.DefaultWholesaleMaxReceiveHours, now, ct);
            var maxReceiveAt = SellingPolicy.MaxWholesaleReceiveAtFrom(now, maxReceiveHours);
            if (deliveries[^1].ReceiveAt > maxReceiveAt)
                throw new BusinessRuleException("wholesale.receive_too_late",
                    $"Giờ nhận hàng sỉ tối đa trong {maxReceiveHours} giờ kể từ lúc đặt (trước hoặc đúng {maxReceiveAt.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}).");
            var (openHour, closeHour, minuteStep) = await ReceiveWindowAsync(now, ct);
            foreach (var d in deliveries)
                if (Wholesale.ReceiveTimeProblem(d.ReceiveAt, openHour, closeHour, minuteStep) is { } timeProblem)
                    throw new BusinessRuleException("wholesale.receive_window", timeProblem);
            var (site, area) = await preorders.DestinationAsync(batch, req.DeliverySiteId, partyId, req.AcceptFreshnessRisk, ct);

            var lines = picks.Select(p =>
            {
                var kg = p.Crabs.Sum(c => (decimal)c.Decision.WeightG!.Value) / 1000m;
                return new SalesOrderLine
                {
                    BatchId = batch.BatchId, OfferId = p.Group.Offer.OfferRecordId, SpecId = p.Group.Spec.OfferRecordId, OrderMode = "ByCount",
                    QtyCrabs = p.Crabs.Count, ConvertedCrabs = p.Crabs.Count, PricePerKg = p.Group.Item.PricePerKg,
                    ConversionWeightG = p.Group.Item.AverageWeightG, MinGradeCode = p.Group.Below ? GradeLabels.Below : null,
                    EstimatedKg = kg, EstimatedValue = SalesLedger.Money(kg * p.Group.Item.PricePerKg), CreatedAt = now,
                };
            }).ToList();
            var estimated = lines.Sum(l => l.EstimatedValue);
            var deposit = SalesLedger.Money(estimated * rate / 100m);
            var hold = now.AddMinutes(holdMinutes);
            if (SellingPolicy.OrderDeadline(batch, now, discount) is { } closeAt && closeAt < hold) hold = closeAt;
            if (hold <= now)
                throw new BusinessRuleException("wholesale.sales_window_closed", "Lô đã sát hoặc quá hạn đóng bán nên không thể giữ cọc đơn mới.");
            var order = new SalesOrder
            {
                OrderNo = OrderNumber.New(), CustomerId = userId, CustomerPartyId = partyId, BatchId = batch.BatchId, OrderType = "PreOrder",
                SaleReason = Wholesale.SaleReason, Status = PreorderStatus.PendingDeposit, TotalAmount = estimated, EstimatedValue = estimated,
                DepositAmount = deposit, DepositRatePct = rate, HoldExpiresAt = hold, DeliverySiteId = site.PartyRecordId, DeliveryDistanceKm = area.DistanceKm,
                RecipientName = (site.ContactName ?? site.Name).Trim(), RecipientPhone = PreorderService.DeliveryPhone(site.ContactPhone),
                DeliveryBasisJson = JsonSerializer.Serialize(new DeliveryBasis(area.DispatchSiteName, area.DispatchAddress, area.DispatchLatitude,
                    area.DispatchLongitude, site.FullAddress, site.Latitude!.Value, site.Longitude!.Value, area.ExactDistanceKm ?? area.DistanceKm!.Value,
                    area.LongDistance ? "LongDistanceCommitment" : "Standard")),
                ShippingAddress = site.FullAddress, OutsideRadius = area.LongDistance,
                DeliveryTerms = area.LongDistance ? PreorderService.LongDistanceCommitment : null, PlacedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.SalesOrders.Add(order);
            await db.SaveChangesAsync(ct);
            foreach (var line in lines) line.OrderId = order.OrderId;
            db.SalesOrderLines.AddRange(lines);
            await db.SaveChangesAsync(ct);
            var held = new int[lines.Count];
            for (var seq = 1; seq <= deliveries.Count; seq++)
            {
                var delivery = deliveries[seq - 1];
                var portion = delivery.Lines.GroupBy(l => l.SpecCode.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Sum(l => l.Crabs));
                var counts = picks.Select(p => portion.GetValueOrDefault(p.Group.Item.SpecCode)).ToArray();
                var tranche = new DeliveryTranche
                {
                    OrderId = order.OrderId, Seq = (byte)seq, DueDate = DateOnly.FromDateTime(delivery.ReceiveAt.ToOffset(TimeSpan.FromHours(7)).DateTime),
                    PromisedAt = delivery.ReceiveAt, Status = "Allocated", CreatedAt = now, UpdatedAt = now,
                };
                for (var i = 0; i < lines.Count; i++)
                    if (counts[i] > 0)
                        tranche.Lines.Add(new DeliveryTrancheLine { LineId = lines[i].SalesRecordId, QtyCrabs = counts[i], ConvertedCrabs = counts[i] });
                db.DeliveryTranches.Add(tranche);
                await db.SaveChangesAsync(ct);
                for (var i = 0; i < lines.Count; i++)
                {
                    await allocations.HoldAsync(picks[i].Crabs.Skip(held[i]).Take(counts[i]).Select(c => (c.Crab, c.Decision)), order.OrderId,
                        lines[i].SalesRecordId, tranche.DeliveryRecordId, ct);
                    held[i] += counts[i];
                }
            }

            var account = await db.BatchAccounts.SingleOrDefaultAsync(a => a.BatchId == batch.BatchId && a.Status == "Open", ct)
                          ?? throw new BusinessRuleException("preorder.batch_account_unavailable", "Lô chưa có tài khoản để nhận cọc.");
            await payments.CreateAsync(PaymentPurposes.PreOrderDeposit, (long)deposit, account.BatchRecordId, account.ProviderAccountNo, hold,
                PaymentTarget.ForOrder(order), order.OrderNo, ct);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "wholesale_order", null, new
            {
                order.OrderNo, batch.BatchCode, estimatedValue = (long)estimated, deposit = (long)deposit, rate, crabs = count, hold,
                deliveries = deliveries.Select(d => new { d.ReceiveAt, crabs = d.Lines.Sum(l => l.Crabs) }),
                lines = lines.Select(l => new { l.SpecId, l.MinGradeCode, l.QtyCrabs, price = (long)l.PricePerKg }),
            }, ct);
            return order.OrderNo;
        }, ct, IsolationLevel.Serializable);
        return await preorders.GetAsync(orderNo, ct);
    }
}

/// <summary>Trang mua sỉ: cua dư của các Lô đã phân hạng xong, khách tự đặt và cọc.</summary>
[ApiController, Authorize(Policy = Policies.Customer), Route("api/wholesale")]
public sealed class WholesaleController(DirectSaleService sales, PartyDirectory directory, PreorderService preorders) : ControllerBase
{
    [HttpGet] public Task<IReadOnlyList<WholesaleLot>> List(CancellationToken ct) => sales.WholesaleLotsAsync(ct);

    [HttpPost("orders")]
    public async Task<ActionResult<PreorderResponse>> Order(WholesaleOrderRequest request, CancellationToken ct)
        => Ok(await sales.OrderWholesaleAsync(request, directory, preorders, ct));
}
