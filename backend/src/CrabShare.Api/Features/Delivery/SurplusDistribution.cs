using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.SettlementEngine;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>Lịch nhận cua được chia, lưu ở cột delivery_basis của đơn chia cua.</summary>
/// <param name="ProposeBy">Hạn trại báo giờ giao.</param>
/// <param name="HandoverAt">Giờ giao đang hẹn.</param>
/// <param name="RescheduleBy">Hạn nhà đầu tư đổi giờ (một lần).</param>
/// <param name="Values">Giá trị từng con lúc chia (mã con cua → đồng), để cua chết trước khi giao không còn được tính.</param>
/// <param name="HandedAt">Lúc trại ghi đã giao, kèm ảnh tại điểm giao.</param>
/// <param name="ReceiveBy">Hạn nhà đầu tư bấm Đã nhận hoặc báo chưa nhận; quá hạn thì tính là đã nhận.</param>
/// <param name="Misses">Các lần trại tới điểm giao mà không ai nhận, mỗi lần một ảnh.</param>
public sealed record DistributionPlan(DateTimeOffset SplitAt, DateTimeOffset ProposeBy, DateTimeOffset? HandoverAt = null, DateTimeOffset? ProposedAt = null,
    DateTimeOffset? RescheduleBy = null, DateTimeOffset? RescheduledAt = null, Dictionary<long, long>? Values = null,
    DateTimeOffset? HandedAt = null, string? HandoverPhotoUri = null, string? HandoverPhotoSha256 = null, DateTimeOffset? ReceiveBy = null,
    DateTimeOffset? ReceivedAt = null, bool AutoReceived = false, DateTimeOffset? NotReceivedAt = null, string? NotReceivedNote = null,
    List<DistributionMiss>? Misses = null, DateTimeOffset? ForfeitedAt = null, string Method = DistributionMethods.Pickup, DateTimeOffset? MethodChosenAt = null,
    DateTimeOffset? UpheldAt = null, long? Compensation = null, DateTimeOffset? TopUpBy = null, DateTimeOffset? MovedAt = null);

/// <summary>Cách nhà đầu tư nhận cua được chia.</summary>
public static class DistributionMethods
{
    /// <summary>Tự tới trại lấy.</summary>
    public const string Pickup = "Pickup";
    /// <summary>Trại giao tới địa chỉ đã ghim bản đồ, trong bán kính giao của Lô.</summary>
    public const string Delivery = "Delivery";
    /// <summary>Người được uỷ quyền tới trại lấy thay.</summary>
    public const string Authorized = "Authorized";
}

/// <summary>Một lần trại tới điểm giao đúng giờ hẹn mà không ai nhận.</summary>
public sealed record DistributionMiss(DateTimeOffset At, DateTimeOffset ScheduledAt, string PhotoUri, string PhotoSha256);

public sealed record DistributionCrab(string CrabCode, string? Size, string? Grade, int WeightG, long PricePerKg, long Value);

/// <param name="Value">Giá trị cua nhận được, tính theo giá đã giảm.</param>
/// <param name="TargetValue">Phần giá trị đúng theo tỷ lệ vốn.</param>
public sealed record DistributionResponse(string OrderNo, string BatchCode, string BatchTitle, long InvestorId, string InvestorName, string Status,
    int Crabs, decimal Kg, long Value, long TargetValue, DistributionPlan Plan, bool CanPropose, bool CanReschedule, bool CanHandOver,
    IReadOnlyList<DistributionCrab> Items, bool CanReportMissed = false, bool CanConfirmReceived = false, bool CanReportNotReceived = false,
    DistributionTopUp? TopUp = null, bool CanChooseMethod = false, string RecipientName = "", string RecipientPhone = "", string Address = "",
    long? SiteId = null, decimal? DistanceKm = null, DistributionTopUp? Compensation = null);

/// <summary>Khoản nhà đầu tư phải trả thêm trước khi nhận (nhận vượt phần theo vốn mà tiền chia ước tính không đủ bù).</summary>
public sealed record DistributionTopUp(long PaymentRequestId, long Amount, string Status, string ReferenceCode);

public sealed class DistributionTimeRequest
{
    [Required] public DateTimeOffset HandoverAt { get; set; }
}

/// <summary>Nhà đầu tư chọn cách nhận: tự tới trại, giao tới địa chỉ (cần SiteId), hoặc người khác lấy thay (cần tên và số điện thoại).</summary>
public sealed class DistributionMethodRequest
{
    [Required, RegularExpression("Pickup|Delivery|Authorized", ErrorMessage = "Cách nhận không hợp lệ.")] public string Method { get; set; } = "";
    public long? SiteId { get; set; }
    [StringLength(150)] public string? RecipientName { get; set; }
    [StringLength(20), RegularExpression(@"^[0-9+ .-]{8,20}$", ErrorMessage = "Số điện thoại không hợp lệ.")] public string? RecipientPhone { get; set; }
}

/// <summary>Ảnh trại chụp tại điểm giao (lúc giao, hoặc lúc không ai nhận).</summary>
public sealed class DistributionPhotoRequest
{
    public IFormFile? Photo { get; set; }
}

public sealed class DistributionNotReceivedRequest
{
    [Required, StringLength(500, MinimumLength = 3)] public string Note { get; set; } = "";
}

/// <summary>Một nhà đầu tư nhận được bao nhiêu và lệch bao nhiêu so với phần theo vốn.</summary>
public sealed record DistributionShare(long InvestorId, long Capital, long Received, long Target, decimal Kg);

public static class Distribution
{
    public const string OrderType = "Distribution";

    /// <summary>
    /// Chia cua theo vốn: phần giá trị mỗi người (chia phần dư lớn nhất), rồi lần lượt giao con giá trị lớn nhất cho người đang thiếu nhiều nhất.
    /// Không cắt cua nên có lệch; phần lệch bù bằng tiền khi quyết toán. Chia bổ sung thì tính cả giá trị mỗi người đã nhận ở lần trước.
    /// Con giá trị 0 (Lô không chào giá loại đó) không đổi phần thiếu nên chia đều theo số con.
    /// </summary>
    public static Dictionary<long, List<int>> Assign(IReadOnlyList<long> values, IReadOnlyList<(long InvestorId, long Capital)> shares,
        IReadOnlyDictionary<long, long>? received = null)
    {
        var got = shares.ToDictionary(s => s.InvestorId, s => received?.GetValueOrDefault(s.InvestorId) ?? 0L);
        var target = Targets(values.Sum() + got.Values.Sum(), shares);
        var result = shares.ToDictionary(s => s.InvestorId, _ => new List<int>());
        var ids = shares.Select(s => s.InvestorId).ToList();
        foreach (var i in Enumerable.Range(0, values.Count).Where(i => values[i] > 0).OrderByDescending(i => values[i]).ThenBy(i => i))
        {
            var who = ids.OrderByDescending(id => target[id] - got[id]).ThenBy(id => id).First();
            result[who].Add(i);
            got[who] += values[i];
        }
        foreach (var i in Enumerable.Range(0, values.Count).Where(i => values[i] <= 0))
        {
            var who = ids.OrderBy(id => result[id].Count(j => values[j] <= 0)).ThenByDescending(id => target[id] - got[id]).ThenBy(id => id).First();
            result[who].Add(i);
        }
        return result;
    }

    public static Dictionary<long, long> Targets(long total, IReadOnlyList<(long InvestorId, long Capital)> shares)
        => LargestRemainderAllocator.Allocate(total, shares.Select(s => (s.InvestorId, s.Capital)).ToList()).ToDictionary(s => s.Key, s => s.Amount);

    /// <summary>
    /// Tiền bù khi quyết toán: người nhận ít hơn phần theo vốn được cộng, người nhận nhiều hơn bị trừ.
    /// Người nhận vượt đã trả thêm trước khi nhận (<paramref name="paidIn"/>) thì tiền đó bù phần vượt trước, phần còn lại mới trừ vào tiền chia;
    /// trả thừa (cua chết sau khi chia làm phần vượt nhỏ đi) thì được cộng lại. Tiền trả thêm nằm trong tài khoản Lô, không phải doanh thu,
    /// nên tổng bù bằng đúng tổng tiền trả thêm (không có thì bằng 0). Không trừ quá tiền được chia; phần không trừ được thì giảm phần cộng của người khác.
    /// </summary>
    /// <returns>Số cộng (dương) hoặc trừ (âm) cho từng nhà đầu tư, và phần lệch không bù được.</returns>
    public static (Dictionary<long, long> Adjustments, long Uncovered) Adjust(IReadOnlyList<DistributionShare> shares, IReadOnlyDictionary<long, long> payable,
        IReadOnlyDictionary<long, long>? paidIn = null)
    {
        long Paid(long id) => Math.Max(0, paidIn?.GetValueOrDefault(id) ?? 0);
        long Over(DistributionShare s) => Math.Max(0, s.Received - s.Target);
        var cash = shares.ToDictionary(s => s.InvestorId, s => Math.Min(Over(s), Paid(s.InvestorId)));
        var take = shares.ToDictionary(s => s.InvestorId, s => Math.Min(Over(s) - cash[s.InvestorId], Math.Max(0, payable.GetValueOrDefault(s.InvestorId))));
        var wanted = shares.Where(s => s.Target > s.Received).Select(s => (s.InvestorId, s.Target - s.Received)).ToList();
        var pot = take.Values.Sum() + cash.Values.Sum();
        var give = wanted.Count == 0 || pot == 0 ? [] : LargestRemainderAllocator.Allocate(pot, wanted).ToDictionary(s => s.Key, s => s.Amount);
        // Tổng giá trị nhận bằng tổng phần theo vốn, nên có người vượt thì luôn có người thiếu để nhận phần bù.
        var result = shares.ToDictionary(s => s.InvestorId, s => give.GetValueOrDefault(s.InvestorId) - take[s.InvestorId] + Paid(s.InvestorId) - cash[s.InvestorId]);
        var uncovered = shares.Sum(Over) - pot;
        return (result, uncovered);
    }

    /// <summary>Tiền trả thêm đã về của mỗi nhà đầu tư cho các đơn chia cua của Lô.</summary>
    public static async Task<Dictionary<long, long>> TopUpsPaidAsync(AppDbContext db, long batchId, CancellationToken ct)
        => (await db.PaymentRequests.AsNoTracking().Where(r => r.Purpose == Payments.PaymentPurposes.DistributionTopUp && r.Status == "Paid"
                && r.Order!.BatchId == batchId && r.Order.OrderType == OrderType)
            .GroupBy(r => r.Order!.CustomerId).Select(g => new { g.Key, Amount = g.Sum(r => r.Amount) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => (long)x.Amount);

    /// <summary>Tiền trại đã đền cho mỗi nhà đầu tư vì phần cua chia không giao được.</summary>
    public static async Task<Dictionary<long, long>> CompensationsPaidAsync(AppDbContext db, long batchId, CancellationToken ct)
        => (await db.PaymentRequests.AsNoTracking().Where(r => r.Purpose == Payments.PaymentPurposes.DistributionCompensation && r.Status == "Paid"
                && r.Order!.BatchId == batchId && r.Order.OrderType == OrderType)
            .GroupBy(r => r.Order!.CustomerId).Select(g => new { g.Key, Amount = g.Sum(r => r.Amount) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => (long)x.Amount);

    public static DistributionPlan? Plan(SalesOrder o) => o.DeliveryBasisJson is { } json ? JsonSerializer.Deserialize<DistributionPlan>(json) : null;

    /// <summary>Cua còn tính cho đơn chia cua: chưa nhả và không chết, mất hoặc huỷ trước khi giao.</summary>
    private static readonly string[] Gone = ["Dead", "Lost", "Destroyed"];

    /// <summary>
    /// Con cua còn tính vào phần được chia: đã giao (kể cả cua bị huỷ vì nhà đầu tư không nhận), hoặc chưa giao mà còn sống.
    /// Cua chết, mất trước khi giao thì không tính.
    /// </summary>
    public static bool Counts(string allocationStatus, string inventoryStatus) => allocationStatus == "Delivered" || !Gone.Contains(inventoryStatus);

    /// <summary>Giá trị một con theo lúc chia; đơn không lưu giá từng con thì chia đều theo cân.</summary>
    public static long ValueOf(SalesOrder order, DistributionPlan? plan, long crabUnitId, decimal grams, decimal totalGrams)
        => plan?.Values is { } v ? v.GetValueOrDefault(crabUnitId) : totalGrams == 0 ? 0 : SalesLedger.Money(order.TotalAmount * grams / totalGrams);

    /// <summary>
    /// Giá trị và số kg cua mỗi nhà đầu tư nhận (các đơn chia cua chưa huỷ, chỉ cua còn sống). Phần theo vốn tính trên tổng giá trị đó,
    /// nên cua chết trước khi giao làm giảm phần của mọi người theo vốn.
    /// </summary>
    public static async Task<List<DistributionShare>> SharesAsync(AppDbContext db, long batchId, CancellationToken ct)
    {
        var orders = await db.SalesOrders.AsNoTracking().Where(o => o.BatchId == batchId && o.OrderType == OrderType && o.Status != "Cancelled").ToListAsync(ct);
        if (orders.Count == 0) return [];
        var ids = orders.Select(o => o.OrderId).ToList();
        var rows = await (from a in db.InventoryAllocations
                          join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                          join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
                          where ids.Contains(a.OrderId) && a.ReleasedAt == null
                          select new { a.OrderId, a.CrabUnitId, c.InventoryStatus, AllocationStatus = a.Status, Grams = d.WeightG ?? 0 }).ToListAsync(ct);
        var value = new Dictionary<long, long>();
        var kg = new Dictionary<long, decimal>();
        foreach (var o in orders)
        {
            var plan = Plan(o);
            var mine = rows.Where(r => r.OrderId == o.OrderId).ToList();
            var all = mine.Sum(r => r.Grams);
            var live = mine.Where(r => Counts(r.AllocationStatus, r.InventoryStatus)).ToList();
            value[o.CustomerId] = value.GetValueOrDefault(o.CustomerId) + live.Sum(r => ValueOf(o, plan, r.CrabUnitId, r.Grams, all));
            kg[o.CustomerId] = kg.GetValueOrDefault(o.CustomerId) + live.Sum(r => r.Grams) / 1000m;
        }
        var capital = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batchId).OrderBy(s => s.InvestorId)
            .Select(s => new { s.InvestorId, s.ConfirmedAmount }).ToListAsync(ct);
        var target = Targets(value.Values.Sum(), capital.Select(s => (s.InvestorId, (long)s.ConfirmedAmount)).ToList());
        return capital.Select(s => new DistributionShare(s.InvestorId, (long)s.ConfirmedAmount, value.GetValueOrDefault(s.InvestorId),
            target[s.InvestorId], kg.GetValueOrDefault(s.InvestorId))).ToList();
    }
}

public sealed partial class DirectSaleService
{
    /// <summary>
    /// Hết hạn bán (nhà đầu tư chọn chia cua) hoặc hết đợt giảm giá mà còn cua: chia cua còn lại cho nhà đầu tư theo tỷ lệ vốn.
    /// Chờ mọi đơn đang chờ cọc xong để không chia mất cua của khách. Cua về lại tồn sau lần chia (khách trả, đơn giữ hết giờ) được chia bổ sung.
    /// </summary>
    public async Task<int> SplitDueDistributionsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var candidates = await db.Batches.AsNoTracking().Where(b => b.BatchMode == "P" && ((b.Status == "Selling" && b.SellingStartedAt != null)
                || (b.Status == "Liquidating" && b.LiquidationDecisionId != null)))
            .ToListAsync(ct);
        var split = 0;
        foreach (var candidate in candidates)
        {
            if (candidate.Status == "Liquidating")
            {
                // Lô thanh lý: chia khi hết đợt giảm giá (đợt chỉ bắt đầu sau khi QC thanh lý xong).
                if ((await SurplusRound.DiscountAsync(db, parameters, candidate, ct))?.EndsAt is not { } ends || now < ends) continue;
                if (!await SurplusRound.LeftoverCrabs(db, candidate.BatchId).AnyAsync(ct)) continue;
                if (await SplitAsync(candidate.BatchId, now, ct)) split++;
                continue;
            }
            if (SellingPolicy.SalesCloseAt(candidate) is not { } close) continue;
            var passed = await db.CollectiveDecisions.AnyAsync(d => d.BatchId == candidate.BatchId && d.DecisionKind == SurplusRound.DecisionKind && d.Status == "Passed", ct);
            if (!passed)
            {
                // Chưa có kết quả giảm giá: chỉ chia khi nhà đầu tư đã chọn chia, hoặc cua còn quá ít để bán.
                var votes = db.CollectiveDecisions.Where(d => d.BatchId == candidate.BatchId && d.DecisionKind == SurplusRound.DecisionKind);
                if (await votes.AnyAsync(d => d.Status == "Open", ct)) continue;
                if (!await votes.AnyAsync(d => d.Status == "Rejected", ct)
                    && !await SurplusRound.TooFewToSellAsync(db, parameters, candidate.BatchId, now, ct)) continue;
            }
            var due = passed ? (await SurplusRound.DiscountAsync(db, parameters, candidate, ct))?.EndsAt ?? close : close;
            if (now < due || !await SurplusRound.LeftoverCrabs(db, candidate.BatchId).AnyAsync(ct)) continue;
            if (await SplitAsync(candidate.BatchId, now, ct)) split++;
        }
        return split;
    }

    private Task<bool> SplitAsync(long batchId, DateTimeOffset now, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {batchId}").SingleAsync(ct);
        if (batch.Status is not ("Selling" or "Liquidating")) return false;
        if (await db.SalesOrders.AnyAsync(o => o.BatchId == batchId && o.Status == "PendingDeposit", ct)) return false;
        var leftover = await SurplusRound.LeftoverCrabs(db, batchId).Select(c => c.CrabUnitId).ToListAsync(ct);
        if (leftover.Count == 0) return false;
        // Giá trị chia: giá đã chào của Lô, giảm đúng một lần theo đợt giảm giá. Cua Lô không chào giá thì giá trị 0.
        var pct = (await SurplusRound.DiscountAsync(db, parameters, batch, ct))?.Pct
                  ?? await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountPct, 20, SellingPolicy.SalesCloseAt(batch) ?? now, ct);
        var priced = (await WholesaleGroupsAsync(batch, new HashSet<string>(), ct))
            .SelectMany(g => g.Crabs.Select(c => (c.Crab.CrabUnitId, Price: SurplusRound.DiscountedPrice(g.Item.PricePerKg, pct)))).ToDictionary(x => x.CrabUnitId, x => x.Price);
        var crabs = await (from c in db.CrabUnits
                           join d in db.GradeDecisions on c.CrabUnitId equals d.CrabUnitId
                           where leftover.Contains(c.CrabUnitId) && d.IsCurrent && d.Status == "Approved"
                           orderby c.CrabUnitId
                           select new { Crab = c, Decision = d }).ToListAsync(ct);
        var values = crabs.Select(x => SalesLedger.Money(x.Decision.WeightG!.Value / 1000m * priced.GetValueOrDefault(x.Crab.CrabUnitId))).ToList();
        var shares = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batchId).OrderBy(s => s.InvestorId)
            .Select(s => new { s.InvestorId, s.ConfirmedAmount }).ToListAsync(ct);
        if (shares.Count == 0) return false;
        var received = (await Distribution.SharesAsync(db, batchId, ct)).ToDictionary(s => s.InvestorId, s => s.Received);
        var assigned = Distribution.Assign(values, shares.Select(s => (s.InvestorId, (long)s.ConfirmedAmount)).ToList(), received);
        var proposeHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionProposeHours, 48, now, ct);
        var basePlan = new DistributionPlan(now, now.AddHours(proposeHours));
        var created = new Dictionary<long, SalesOrder>();
        foreach (var (investorId, picks) in assigned.Where(a => a.Value.Count > 0))
        {
            var value = picks.Sum(i => values[i]);
            var order = await NewShareOrderAsync(batch, investorId, value,
                basePlan with { Values = picks.ToDictionary(i => crabs[i].Crab.CrabUnitId, i => values[i]) }, now, ct);
            await db.SaveChangesAsync(ct);
            await allocations.HoldForOrderAsync(picks.Select(i => (crabs[i].Crab, crabs[i].Decision)), order.OrderId, ct);
            await audit.WriteAsync("sales_order", order.OrderId, "distribution_split", null,
                new { order.OrderNo, batch.BatchCode, investorId, crabs = picks.Count, value }, now, ct);
            created[investorId] = order;
        }
        await RequestTopUpsAsync(batch, created, basePlan, now, ct);
        return true;
    }, ct, IsolationLevel.Serializable);

    private async Task<SalesOrder> NewShareOrderAsync(Batch batch, long investorId, long value, DistributionPlan basePlan, DateTimeOffset now, CancellationToken ct)
    {
        // Chưa chọn cách nhận thì giao về địa chỉ mặc định trong hồ sơ nếu địa chỉ đó giao được; không thì hẹn tới trại lấy.
        var person = await db.AppUsers.AsNoTracking().Where(u => u.UserId == investorId).Select(u => new { u.FullName, u.Phone }).SingleOrDefaultAsync(ct);
        var home = await DefaultDestinationAsync(batch, investorId, ct);
        var plan = basePlan with { Method = home is null ? DistributionMethods.Pickup : DistributionMethods.Delivery };
        var order = new SalesOrder
        {
            OrderNo = OrderNumber.New(), CustomerId = investorId, BatchId = batch.BatchId, OrderType = Distribution.OrderType, Status = "Confirmed",
            TotalAmount = value, EstimatedValue = value, DepositAmount = 0, RecipientName = home?.Site.ContactName ?? person?.FullName ?? "",
            RecipientPhone = home?.Site.ContactPhone ?? person?.Phone ?? "",
            ShippingAddress = home?.Site.FullAddress ?? await FarmAddressAsync(batch, ct), DeliverySiteId = home?.Site.PartyRecordId, DeliveryDistanceKm = home?.Km,
            DeliveryBasisJson = JsonSerializer.Serialize(plan), PlacedAt = now, ConfirmedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.SalesOrders.Add(order);
        return order;
    }

    /// <summary>
    /// Quá hạn mà người nhận vượt chưa trả thêm: chuyển con cua gây vượt sang nhà đầu tư đang nhận thiếu nhất, phần còn lại vẫn giao bình thường.
    /// Người được nhận thêm không phải trả thêm (họ không chọn nhận vượt).
    /// </summary>
    public async Task<int> MoveUnpaidTopUpCrabsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var waiting = await db.SalesOrders.AsNoTracking()
            .Where(o => o.OrderType == Distribution.OrderType && o.Status == "Confirmed"
                && db.PaymentRequests.Any(r => r.OrderId == o.OrderId && r.Purpose == PaymentPurposes.DistributionTopUp && r.Status != "Cancelled")
                && !db.PaymentRequests.Any(r => r.OrderId == o.OrderId && r.Purpose == PaymentPurposes.DistributionTopUp && r.Status == "Paid"))
            .ToListAsync(ct);
        var moved = 0;
        foreach (var o in waiting)
        {
            if (Distribution.Plan(o)?.TopUpBy is not { } by || now < by) continue;
            await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var order = await db.SalesOrders.FromSqlInterpolated($"SELECT * FROM dbo.sales_order WITH (UPDLOCK, HOLDLOCK) WHERE order_id = {o.OrderId}").SingleAsync(ct);
                if (order.Status != "Confirmed" || await db.PaymentRequests.AnyAsync(r => r.OrderId == order.OrderId
                        && r.Purpose == PaymentPurposes.DistributionTopUp && r.Status == "Paid", ct)) return;
                var batch = await db.Batches.SingleAsync(b => b.BatchId == order.BatchId, ct);
                moved += await MoveExcessCrabsAsync(batch, order, now, ct);
            }, ct, IsolationLevel.Serializable);
        }
        return moved;
    }

    private async Task<int> MoveExcessCrabsAsync(Batch batch, SalesOrder order, DateTimeOffset now, CancellationToken ct)
    {
        var moved = 0;
        while ((await TopUpsDueAsync(batch, order.OrderId, ct)).GetValueOrDefault(order.CustomerId) is > 0 and var due)
        {
            var plan = Distribution.Plan(order)!;
            var held = await (from a in db.InventoryAllocations
                              join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                              join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
                              where a.OrderId == order.OrderId && a.ReleasedAt == null && a.Status == "Active"
                              select new { Allocation = a, Crab = c, Decision = d }).ToListAsync(ct);
            var total = held.Sum(x => x.Decision.WeightG ?? 0m);
            var live = held.Where(x => Distribution.Counts(x.Allocation.Status, x.Crab.InventoryStatus))
                .Select(x => (x.Allocation, x.Crab, x.Decision, Value: Distribution.ValueOf(order, plan, x.Crab.CrabUnitId, x.Decision.WeightG ?? 0, total)))
                .OrderBy(x => x.Value).ThenBy(x => x.Crab.CrabUnitId).ToList();
            var under = (await Distribution.SharesAsync(db, batch.BatchId, ct)).Where(s => s.InvestorId != order.CustomerId && s.Target > s.Received)
                .OrderByDescending(s => s.Target - s.Received).ThenBy(s => s.InvestorId).FirstOrDefault();
            if (live.Count == 0 || under is null) break;
            // Con nhỏ nhất đủ bù phần vượt; không con nào đủ thì chuyển con lớn nhất rồi xét tiếp.
            var pick = live.Any(x => x.Value >= due) ? live.First(x => x.Value >= due) : live[^1];

            var receiver = await db.SalesOrders.Where(x => x.BatchId == batch.BatchId && x.OrderType == Distribution.OrderType && x.Status == "Confirmed"
                    && x.CustomerId == under.InvestorId).OrderByDescending(x => x.OrderId).FirstOrDefaultAsync(ct);
            if (receiver is null)
            {
                var proposeHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionProposeHours, 48, now, ct);
                receiver = await NewShareOrderAsync(batch, under.InvestorId, 0, new DistributionPlan(now, now.AddHours(proposeHours), Values: []), now, ct);
            }
            var reason = $"Người nhận quá hạn trả thêm, chuyển cua từ đơn {order.OrderNo}";
            await allocations.ReleaseAsync(pick.Allocation, reason, ct);
            await db.SaveChangesAsync(ct);
            await allocations.HoldForOrderAsync([(pick.Crab, pick.Decision)], receiver.OrderId, ct);

            var theirs = Distribution.Plan(receiver)!;
            var values = new Dictionary<long, long>(theirs.Values ?? []) { [pick.Crab.CrabUnitId] = pick.Value };
            receiver.DeliveryBasisJson = JsonSerializer.Serialize(theirs with { Values = values, MovedAt = now });
            receiver.TotalAmount += pick.Value;
            receiver.EstimatedValue = receiver.TotalAmount;
            receiver.UpdatedAt = now;
            var mine = new Dictionary<long, long>(plan.Values ?? []);
            mine.Remove(pick.Crab.CrabUnitId);
            order.DeliveryBasisJson = JsonSerializer.Serialize(plan with { Values = mine });
            order.TotalAmount = Math.Max(0, order.TotalAmount - pick.Value);
            order.EstimatedValue = order.TotalAmount;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "distribution_crab_moved", null,
                new { from = order.OrderNo, to = receiver.OrderNo, pick.Crab.CrabCode, value = pick.Value }, now, ct);
            moved++;
        }

        await CancelTopUpAsync(order, now, ct);
        var latest = Distribution.Plan(order)!;
        var left = await db.InventoryAllocations.AnyAsync(a => a.OrderId == order.OrderId && a.ReleasedAt == null && a.Status == "Active", ct);
        if (!left)
        {
            order.Status = "Cancelled";
            order.CancelledAt = now;
            order.CancelReason = "Quá hạn trả thêm nên cua được chuyển cho nhà đầu tư khác";
        }
        // Cua của đơn đã đổi: trại báo lại giờ giao, nhà đầu tư được đổi giờ lại một lần.
        var hours = (int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionProposeHours, 48, now, ct);
        order.DeliveryBasisJson = JsonSerializer.Serialize(latest with
        {
            HandoverAt = null, ProposedAt = null, RescheduleBy = null, RescheduledAt = null, ProposeBy = now.AddHours(hours), TopUpBy = null, MovedAt = now,
        });
        order.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return moved;
    }

    /// <summary>
    /// Người nhận cua vượt phần theo vốn mà tiền chia ước tính không đủ bù: lập khoản chuyển khoản phần thiếu vào tài khoản Lô,
    /// gắn vào đơn chia của lần chia này; trại chỉ giao khi tiền đã về. Trừ phần đã yêu cầu ở lần chia trước.
    /// </summary>
    private async Task RequestTopUpsAsync(Batch batch, IReadOnlyDictionary<long, SalesOrder> created, DistributionPlan plan, DateTimeOffset now, CancellationToken ct)
    {
        if (created.Count == 0) return;
        var hours = await TopUpHoursAsync(now, ct);
        foreach (var (investorId, due) in await TopUpsDueAsync(batch, null, ct))
            if (created.TryGetValue(investorId, out var order))
            {
                var by = plan.ProposeBy.AddHours(hours);
                order.DeliveryBasisJson = JsonSerializer.Serialize(Distribution.Plan(order)! with { TopUpBy = by });
                await CreateTopUpAsync(batch, order, due, by, now, ct);
            }
    }

    private async Task<int> TopUpHoursAsync(DateTimeOffset now, CancellationToken ct)
        => (int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionRescheduleHours, 24, now, ct);

    /// <summary>
    /// Mỗi nhà đầu tư còn phải trả thêm bao nhiêu: phần nhận vượt, trừ tiền chia ước tính và các khoản đã yêu cầu ở đơn khác
    /// (<paramref name="exceptOrderId"/> là đơn đang lấy mã mới nên không tính mã cũ của chính nó).
    /// </summary>
    private async Task<Dictionary<long, long>> TopUpsDueAsync(Batch batch, long? exceptOrderId, CancellationToken ct)
    {
        var over = (await Distribution.SharesAsync(db, batch.BatchId, ct)).Where(s => s.Received > s.Target).ToList();
        if (over.Count == 0) return [];
        var payouts = await settlements.EstimatedPayoutsAsync(batch, ct);
        var asked = (await db.PaymentRequests.AsNoTracking().Where(r => r.Purpose == PaymentPurposes.DistributionTopUp && r.Status != "Cancelled"
                && r.OrderId != exceptOrderId && r.Order!.BatchId == batch.BatchId).Select(r => new { r.Order!.CustomerId, r.Amount }).ToListAsync(ct))
            .GroupBy(r => r.CustomerId).ToDictionary(g => g.Key, g => (long)g.Sum(r => r.Amount));
        return over.Select(s => (s.InvestorId, Due: s.Received - s.Target - Math.Max(0, payouts.GetValueOrDefault(s.InvestorId)) - asked.GetValueOrDefault(s.InvestorId)))
            .Where(x => x.Due > 0).ToDictionary(x => x.InvestorId, x => x.Due);
    }

    private async Task CreateTopUpAsync(Batch batch, SalesOrder order, long due, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken ct)
    {
        var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId, ct);
        var request = await payments.CreateAsync(PaymentPurposes.DistributionTopUp, due, account.BatchRecordId, account.ProviderAccountNo,
            expiresAt, PaymentTarget.ForOrder(order), null, ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("sales_order", order.OrderId, "distribution_topup_requested", null,
            new { order.OrderNo, batch.BatchCode, investorId = order.CustomerId, due, request.Request.ReferenceCode, expiresAt }, now, ct);
    }

    /// <summary>
    /// Mã trả thêm hết hạn thì nhà đầu tư lấy mã mới. Tính lại số tiền: cua chết hoặc doanh thu tăng có thể làm khoản này nhỏ đi hoặc không còn.
    /// Mã còn hạn đúng số tiền thì dùng tiếp.
    /// </summary>
    public Task<DistributionResponse> RenewDistributionTopUpAsync(string orderNo, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, async (order, batch, plan, now) =>
        {
            if (order.CustomerId != me.UserId) throw new ForbiddenException("distribution.not_owner", "Đây không phải phần cua của bạn.");
            if (order.Status != "Confirmed") throw new BusinessRuleException("distribution.closed", "Đơn chia cua đã giao hoặc đã đóng.");
            var requests = await db.PaymentRequests.Where(r => r.OrderId == order.OrderId && r.Purpose == PaymentPurposes.DistributionTopUp && r.Status != "Cancelled").ToListAsync(ct);
            if (requests.Count == 0 || requests.Any(r => r.Status == "Paid"))
                throw new BusinessRuleException("distribution.no_topup", "Phần cua này không còn khoản phải trả thêm.");
            var due = (await TopUpsDueAsync(batch, order.OrderId, ct)).GetValueOrDefault(order.CustomerId);
            if (requests.Any(r => r.Status == "Pending" && r.ExpiresAt > now && (long)r.Amount == due)) return plan;
            if (plan.TopUpBy is { } deadline && now >= deadline)
                throw new BusinessRuleException("distribution.topup_late", "Đã quá hạn trả thêm; con cua vượt phần được chuyển cho nhà đầu tư khác.");
            await CancelTopUpAsync(order, now, ct);
            await db.SaveChangesAsync(ct);
            var expires = now.AddHours(await TopUpHoursAsync(now, ct));
            if (due > 0) await CreateTopUpAsync(batch, order, due, plan.TopUpBy is { } cap && cap < expires ? cap : expires, now, ct);
            return plan;
        });

    /// <summary>Điểm xuất hàng của Lô, nơi nhà đầu tư hoặc người được uỷ quyền tới lấy cua.</summary>
    private async Task<string> FarmAddressAsync(Batch batch, CancellationToken ct)
        => await db.PartySites.AsNoTracking().Where(s => s.PartyRecordId == batch.DispatchSiteId).Select(s => s.FullAddress).SingleOrDefaultAsync(ct) ?? "";

    /// <summary>Khoảng cách từ điểm xuất hàng của Lô tới địa chỉ đã ghim; null khi thiếu toạ độ hoặc chưa xác nhận ghim.</summary>
    private async Task<decimal?> DistanceAsync(Batch batch, PartySite site, CancellationToken ct)
    {
        var from = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == batch.DispatchSiteId, ct);
        return site is { DeliveryPinConfirmed: true, Latitude: { } lat, Longitude: { } lng } && from is { Latitude: { } fromLat, Longitude: { } fromLng }
            ? BatchExploreService.DistanceKm(lat, lng, fromLat, fromLng) : null;
    }

    /// <summary>Địa chỉ mặc định trong hồ sơ nếu giao được: đã ghim, có số điện thoại, trong bán kính giao của Lô.</summary>
    private async Task<(PartySite Site, decimal Km)?> DefaultDestinationAsync(Batch batch, long investorId, CancellationToken ct)
    {
        var site = await db.PartySites.AsNoTracking().Where(s => s.SiteType == "DeliveryAddress" && s.Status == "Active" && s.IsDefault
            && db.AppUsers.Any(u => u.UserId == investorId && u.PartyId == s.PartyId)).OrderBy(s => s.PartyRecordId).FirstOrDefaultAsync(ct);
        return site is not null && !string.IsNullOrWhiteSpace(site.ContactPhone) && await DistanceAsync(batch, site, ct) is { } km && km <= DeliveryRange.RadiusOf(batch)
            ? (site, decimal.Round(km, 1)) : null;
    }

    /// <summary>
    /// Nhà đầu tư chọn cách nhận (tới khi hết hạn đổi giờ). Giao tận nơi cần địa chỉ đã ghim, có số điện thoại và trong bán kính giao của Lô;
    /// ngoài bán kính thì tự tới trại lấy hoặc uỷ quyền người khác lấy thay.
    /// </summary>
    public Task<DistributionResponse> ChooseDistributionMethodAsync(string orderNo, DistributionMethodRequest req, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, async (order, batch, plan, now) =>
        {
            BatchService.Validate(req);
            if (order.CustomerId != me.UserId) throw new ForbiddenException("distribution.not_owner", "Đây không phải phần cua của bạn.");
            if (order.Status != "Confirmed") throw new BusinessRuleException("distribution.closed", "Đơn chia cua đã giao hoặc đã đóng.");
            if (plan.RescheduleBy is { } by && now > by)
                throw new BusinessRuleException("distribution.method_closed", "Đã hết hạn đổi cách nhận; cua giao theo cách đã chọn.");
            var person = await db.AppUsers.AsNoTracking().Where(u => u.UserId == order.CustomerId).Select(u => new { u.FullName, u.Phone }).SingleAsync(ct);
            order.DeliverySiteId = null;
            order.DeliveryDistanceKm = null;
            if (req.Method == DistributionMethods.Delivery)
            {
                var site = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == req.SiteId && s.SiteType == "DeliveryAddress" && s.Status == "Active"
                               && db.AppUsers.Any(u => u.UserId == order.CustomerId && u.PartyId == s.PartyId), ct)
                           ?? throw new NotFoundException("distribution.site_not_found", "Không tìm thấy địa chỉ nhận của bạn.");
                if (string.IsNullOrWhiteSpace(site.ContactPhone)) throw new BusinessRuleException("distribution.site_phone", "Thêm số điện thoại cho địa chỉ nhận.");
                if (await DistanceAsync(batch, site, ct) is not { } km)
                    throw new BusinessRuleException("distribution.site_unpinned", "Hãy ghim địa chỉ nhận trên bản đồ trước khi chọn giao tận nơi.");
                if (km > DeliveryRange.RadiusOf(batch))
                    throw new BusinessRuleException("distribution.site_too_far",
                        $"Địa chỉ cách trại {km:0.#} km, ngoài bán kính giao {DeliveryRange.RadiusOf(batch):0.#} km của Lô. Hãy tới trại lấy hoặc nhờ người khác lấy thay.");
                order.DeliverySiteId = site.PartyRecordId;
                order.DeliveryDistanceKm = decimal.Round(km, 1);
                order.ShippingAddress = site.FullAddress;
                order.RecipientName = site.ContactName ?? person.FullName;
                order.RecipientPhone = site.ContactPhone;
            }
            else
            {
                var authorized = req.Method == DistributionMethods.Authorized;
                if (authorized && (string.IsNullOrWhiteSpace(req.RecipientName) || string.IsNullOrWhiteSpace(req.RecipientPhone)))
                    throw new BusinessRuleException("distribution.recipient_required", "Nhập tên và số điện thoại của người lấy cua thay bạn.");
                order.ShippingAddress = await FarmAddressAsync(batch, ct);
                order.RecipientName = authorized ? req.RecipientName!.Trim() : person.FullName;
                order.RecipientPhone = authorized ? req.RecipientPhone!.Trim() : person.Phone ?? "";
            }
            return plan with { Method = req.Method, MethodChosenAt = now };
        });

    /// <summary>Chưa trả đủ phần nhận vượt thì trại chưa giao, cũng chưa tính là không ai nhận.</summary>
    private async Task RequireTopUpPaidAsync(SalesOrder order, CancellationToken ct)
    {
        if (await db.PaymentRequests.AnyAsync(r => r.OrderId == order.OrderId && r.Purpose == PaymentPurposes.DistributionTopUp && r.Status != "Cancelled", ct)
            && !await db.PaymentRequests.AnyAsync(r => r.OrderId == order.OrderId && r.Purpose == PaymentPurposes.DistributionTopUp && r.Status == "Paid", ct))
            throw new BusinessRuleException("distribution.topup_unpaid", "Nhà đầu tư chưa trả phần tiền thêm cho số cua nhận vượt phần, chưa giao được.");
    }

    private async Task CancelTopUpAsync(SalesOrder order, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var r in await db.PaymentRequests.Where(r => r.OrderId == order.OrderId && r.Purpose == PaymentPurposes.DistributionTopUp
                     && (r.Status == "Pending" || r.Status == "Expired")).ToListAsync(ct))
        {
            r.Status = "Cancelled";
            r.UpdatedAt = now;
        }
    }

    public async Task<IReadOnlyList<DistributionResponse>> DistributionsOfBatchAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct) ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        return await DescribeDistributionsAsync(db.SalesOrders.Where(o => o.BatchId == batch.BatchId && o.OrderType == Distribution.OrderType), operatorView: true, ct);
    }

    public async Task<IReadOnlyList<DistributionResponse>> MyDistributionsAsync(CancellationToken ct)
    {
        var userId = me.UserId;
        return await DescribeDistributionsAsync(db.SalesOrders.Where(o => o.CustomerId == userId && o.OrderType == Distribution.OrderType), operatorView: false, ct);
    }

    /// <summary>Trại báo giờ giao cua được chia (trong hạn trại báo giờ).</summary>
    public Task<DistributionResponse> ProposeDistributionAsync(string orderNo, DistributionTimeRequest req, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, async (order, batch, plan, now) =>
        {
            await access.RequireOperatorAsync(batch, ct);
            if (order.Status != "Confirmed") throw new BusinessRuleException("distribution.closed", "Đơn chia cua đã giao hoặc đã đóng.");
            if (plan.ProposedAt is not null) throw new ConflictException("distribution.proposed", "Trại đã báo giờ giao cho đơn này.");
            if (req.HandoverAt <= now) throw new BusinessRuleException("distribution.time_past", "Giờ giao phải sau thời điểm hiện tại.");
            // Giờ giao phải nằm trong hạn kể từ lúc chia (mặc định 2 ngày), để cua không nằm ở trại quá lâu.
            // Trại báo trễ thì đơn không được kẹt: vẫn báo giờ được, giờ giao tính hạn lại từ lúc báo. Admin và trại đã được nhắc lúc quá hạn.
            var latest = now < plan.ProposeBy ? plan.ProposeBy
                : now.AddHours((int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionProposeHours, 48, now, ct));
            if (req.HandoverAt > latest)
                throw new BusinessRuleException("distribution.time_late", $"Giờ giao phải trước {latest.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}.");
            var hours = (int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionRescheduleHours, 24, now, ct);
            return plan with { HandoverAt = req.HandoverAt, ProposedAt = now, RescheduleBy = now.AddHours(hours) };
        });

    /// <summary>Nhà đầu tư đổi giờ nhận một lần, trong hạn; không đổi thì theo giờ trại đã báo.</summary>
    public Task<DistributionResponse> RescheduleDistributionAsync(string orderNo, DistributionTimeRequest req, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, (order, _, plan, now) =>
        {
            if (order.CustomerId != me.UserId) throw new ForbiddenException("distribution.not_owner", "Đây không phải phần cua của bạn.");
            if (order.Status != "Confirmed") throw new BusinessRuleException("distribution.closed", "Đơn chia cua đã giao hoặc đã đóng.");
            if (plan.ProposedAt is null) throw new BusinessRuleException("distribution.not_proposed", "Trại chưa báo giờ giao.");
            if (plan.RescheduledAt is not null) throw new ConflictException("distribution.rescheduled", "Bạn đã đổi giờ nhận một lần.");
            if (plan.RescheduleBy is { } by && now > by)
                throw new BusinessRuleException("distribution.reschedule_closed", "Đã hết hạn đổi giờ nhận; cua giao theo giờ trại đã báo.");
            if (req.HandoverAt <= now) throw new BusinessRuleException("distribution.time_past", "Giờ nhận phải sau thời điểm hiện tại.");
            return Task.FromResult(plan with { HandoverAt = req.HandoverAt, RescheduledAt = now });
        });

    /// <summary>
    /// Trại giao cua được chia, chụp ảnh tại điểm giao. Cua rời trại, nhà đầu tư bấm Đã nhận; quá hạn không bấm thì tính là đã nhận.
    /// Cua chết hoặc mất trước khi giao không giao và không tính; cả phần đều chết thì đơn đóng luôn, không cần ảnh.
    /// Không lập hoá đơn nên không vào doanh thu.
    /// </summary>
    public async Task<DistributionResponse> HandOverDistributionAsync(string orderNo, DistributionPhotoRequest req, CancellationToken ct)
    {
        var photo = await SaveDistributionPhotoAsync(req.Photo, "handover", ct);
        return await ChangeDistributionAsync(orderNo, ct, async (order, batch, plan, now) =>
        {
            await access.RequireOperatorAsync(batch, ct);
            if (order.Status != "Confirmed") throw new BusinessRuleException("distribution.closed", "Đơn chia cua đã giao hoặc đã đóng.");
            if (plan.HandoverAt is null) throw new BusinessRuleException("distribution.not_proposed", "Báo giờ giao trước khi ghi đã giao.");
            var held = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.ReleasedAt == null && a.Status == "Active").ToListAsync(ct);
            var crabs = await db.CrabUnits.Where(c => held.Select(a => a.CrabUnitId).Contains(c.CrabUnitId)).ToDictionaryAsync(c => c.CrabUnitId, ct);
            var alive = held.Where(a => crabs[a.CrabUnitId].InventoryStatus is not ("Dead" or "Lost" or "Destroyed")).ToList();
            // Cả phần đều chết thì không còn cua nhận vượt nên không đòi trả thêm nữa.
            if (alive.Count > 0) await RequireTopUpPaidAsync(order, ct);
            else await CancelTopUpAsync(order, now, ct);
            if (alive.Count > 0 && photo is null)
                throw new BusinessRuleException("distribution.photo_required", "Chụp ảnh lúc giao cua tại điểm giao.");
            var grams = await db.GradeDecisions.Where(d => held.Select(a => a.GradeDecisionId).Contains(d.GradeDecisionId))
                .ToDictionaryAsync(d => d.GradeDecisionId, d => d.WeightG ?? 0, ct);
            var totalGrams = grams.Values.Sum();
            long value = 0;
            foreach (var a in held)
            {
                var crab = crabs[a.CrabUnitId];
                if (!alive.Contains(a))
                {
                    // Cua chết hoặc mất trước khi giao: không giao, không tính vào phần của nhà đầu tư.
                    a.Status = "Returned";
                    a.ReleasedAt = now;
                    a.ReleaseReason = $"Cua {crab.InventoryStatus} trước khi giao phần chia {order.OrderNo}";
                    continue;
                }
                value += Distribution.ValueOf(order, plan, a.CrabUnitId, grams.GetValueOrDefault(a.GradeDecisionId), totalGrams);
                a.Status = "Delivered";
                crab.InventoryStatus = "Delivered";
                crab.UpdatedAt = now;
                db.InventoryEvents.Add(new InventoryEvent
                {
                    CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = "Delivered", OccurredAt = now, Source = "App", ActorId = me.UserId,
                    Reason = $"Chia cua {order.OrderNo}", CreatedAt = now,
                });
            }
            // Cua rời trại thật thì hộp mới trống (quyết định 4A).
            await BoxLinks.CloseAsync(db, alive.Select(a => a.CrabUnitId).ToList(), "Harvested", now, ct);
            order.TotalAmount = value;
            order.DeliveredAt = now;
            if (alive.Count == 0)
            {
                order.Status = "Completed";
                order.CompletedAt = now;
                return plan with { HandedAt = now };
            }
            order.Status = "Delivered";
            var hours = (int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionReceiveHours, 24, now, ct);
            return plan with { HandedAt = now, HandoverPhotoUri = photo!.Uri, HandoverPhotoSha256 = photo.Sha256, ReceiveBy = now.AddHours(hours) };
        });
    }

    /// <summary>
    /// Trại tới điểm giao đúng giờ hẹn mà không ai nhận, chụp ảnh tại chỗ. Lần đầu: trại hẹn lại giờ khác.
    /// Lần thứ hai: nhà đầu tư mất phần cua, không bồi hoàn; giá trị vẫn tính là đã nhận khi bù tiền, cua ghi huỷ và trại không được bán.
    /// </summary>
    private async Task<int> MissWaitMinutesAsync(DateTimeOffset now, CancellationToken ct)
        => (int)await parameters.GetOrDefaultAsync(ParamKeys.HandoverPaymentMinutes, 30m, now, ct);

    public async Task<DistributionResponse> ReportDistributionMissedAsync(string orderNo, DistributionPhotoRequest req, CancellationToken ct)
    {
        var photo = await SaveDistributionPhotoAsync(req.Photo, "missed", ct)
                    ?? throw new BusinessRuleException("distribution.photo_required", "Chụp ảnh tại điểm giao để ghi không ai nhận.");
        return await ChangeDistributionAsync(orderNo, ct, async (order, batch, plan, now) =>
        {
            await access.RequireOperatorAsync(batch, ct);
            if (order.Status != "Confirmed") throw new BusinessRuleException("distribution.closed", "Đơn chia cua đã giao hoặc đã đóng.");
            if (plan.HandoverAt is not { } at) throw new BusinessRuleException("distribution.not_proposed", "Báo giờ giao trước.");
            // Trại chờ tại điểm hẹn đủ thời gian như đơn bán rồi mới được ghi không ai nhận.
            var waitMinutes = await MissWaitMinutesAsync(now, ct);
            if (now < at.AddMinutes(waitMinutes))
                throw new BusinessRuleException("distribution.not_yet", $"Chỉ ghi không ai nhận sau giờ hẹn {waitMinutes} phút.");
            await RequireTopUpPaidAsync(order, ct);
            var misses = (plan.Misses ?? []).Append(new DistributionMiss(now, at, photo.Uri, photo.Sha256)).ToList();
            if (misses.Count < 2)
            {
                // Hẹn lại một lần: trại báo giờ mới trong hạn như lúc chia.
                var proposeHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.DistributionProposeHours, 48, now, ct);
                return plan with { Misses = misses, HandoverAt = null, ProposedAt = null, RescheduleBy = null, ProposeBy = now.AddHours(proposeHours) };
            }
            var held = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.ReleasedAt == null && a.Status == "Active").ToListAsync(ct);
            var crabs = await db.CrabUnits.Where(c => held.Select(a => a.CrabUnitId).Contains(c.CrabUnitId)).ToDictionaryAsync(c => c.CrabUnitId, ct);
            var grams = await db.GradeDecisions.Where(d => held.Select(a => a.GradeDecisionId).Contains(d.GradeDecisionId))
                .ToDictionaryAsync(d => d.GradeDecisionId, d => d.WeightG ?? 0, ct);
            var totalGrams = grams.Values.Sum();
            long value = 0;
            var destroyed = new List<long>();
            foreach (var a in held)
            {
                var crab = crabs[a.CrabUnitId];
                if (crab.InventoryStatus is "Dead" or "Lost" or "Destroyed")
                {
                    a.Status = "Returned";
                    a.ReleasedAt = now;
                    a.ReleaseReason = $"Cua {crab.InventoryStatus} trước khi giao phần chia {order.OrderNo}";
                    continue;
                }
                // Tính là nhà đầu tư đã nhận (giữ allocation Delivered); cua huỷ để trại không bán được.
                value += Distribution.ValueOf(order, plan, a.CrabUnitId, grams.GetValueOrDefault(a.GradeDecisionId), totalGrams);
                a.Status = "Delivered";
                crab.InventoryStatus = "Destroyed";
                crab.UpdatedAt = now;
                destroyed.Add(crab.CrabUnitId);
                db.InventoryEvents.Add(new InventoryEvent
                {
                    CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = "Destroyed", OccurredAt = now, Source = "App", ActorId = me.UserId,
                    Reason = $"Nhà đầu tư không nhận phần chia {order.OrderNo} sau hai lần hẹn", CreatedAt = now,
                });
            }
            await BoxLinks.CloseAsync(db, destroyed, "Destroyed", now, ct);
            order.Status = "Forfeited";
            order.TotalAmount = value;
            order.CompletedAt = now;
            return plan with { Misses = misses, ForfeitedAt = now };
        });
    }

    /// <summary>Nhà đầu tư xác nhận đã nhận phần cua được chia.</summary>
    public Task<DistributionResponse> ConfirmDistributionReceivedAsync(string orderNo, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, (order, _, plan, now) =>
        {
            if (order.CustomerId != me.UserId) throw new ForbiddenException("distribution.not_owner", "Đây không phải phần cua của bạn.");
            if (order.Status != "Delivered") throw new BusinessRuleException("distribution.not_delivered", "Trại chưa ghi đã giao phần cua này.");
            order.Status = "Completed";
            order.CompletedAt = now;
            return Task.FromResult(plan with { ReceivedAt = now });
        });

    /// <summary>Nhà đầu tư báo chưa nhận được cua trong hạn: không còn tự tính là đã nhận, Admin xem ảnh giao và xử lý.</summary>
    public Task<DistributionResponse> ReportDistributionNotReceivedAsync(string orderNo, DistributionNotReceivedRequest req, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, (order, _, plan, now) =>
        {
            BatchService.Validate(req);
            if (order.CustomerId != me.UserId) throw new ForbiddenException("distribution.not_owner", "Đây không phải phần cua của bạn.");
            if (order.Status != "Delivered") throw new BusinessRuleException("distribution.not_delivered", "Trại chưa ghi đã giao phần cua này.");
            if (plan.NotReceivedAt is not null) throw new ConflictException("distribution.reported", "Bạn đã báo chưa nhận cho phần cua này.");
            if (plan.ReceiveBy is { } by && now > by)
                throw new BusinessRuleException("distribution.receive_closed", "Đã quá hạn báo chưa nhận; phần cua đã tính là đã nhận.");
            return Task.FromResult(plan with { NotReceivedAt = now, NotReceivedNote = req.Note.Trim() });
        });

    /// <summary>Admin xem ảnh lúc giao và xác nhận nhà đầu tư đã nhận phần cua đang bị báo chưa nhận.</summary>
    public Task<DistributionResponse> AdminConfirmDistributionReceivedAsync(string orderNo, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, (order, _, plan, now) =>
        {
            if (order.Status != "Delivered" || plan.NotReceivedAt is null)
                throw new BusinessRuleException("distribution.not_disputed", "Phần cua này không bị báo chưa nhận.");
            if (plan.UpheldAt is not null)
                throw new BusinessRuleException("distribution.upheld", "Đã kết luận nhà đầu tư chưa nhận; phần cua khép lại khi trại đền tiền.");
            order.Status = "Completed";
            order.CompletedAt = now;
            return Task.FromResult(plan with { ReceivedAt = now });
        });

    /// <summary>
    /// Admin kết luận nhà đầu tư chưa nhận được: trại đền bằng tiền đúng giá trị phần cua, chuyển vào tài khoản Lô.
    /// Đơn đóng khi tiền về; chưa về thì Lô chưa quyết toán được.
    /// </summary>
    public Task<DistributionResponse> UpholdDistributionNotReceivedAsync(string orderNo, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, async (order, batch, plan, now) =>
        {
            if (order.Status != "Delivered" || plan.NotReceivedAt is null)
                throw new BusinessRuleException("distribution.not_disputed", "Phần cua này không bị báo chưa nhận.");
            if (plan.UpheldAt is not null)
                throw new BusinessRuleException("distribution.upheld", "Đã kết luận phần cua này rồi.");
            var held = await (from a in db.InventoryAllocations
                              join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                              join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
                              where a.OrderId == order.OrderId && a.ReleasedAt == null
                              select new { a.CrabUnitId, c.InventoryStatus, AllocationStatus = a.Status, Grams = d.WeightG ?? 0 }).ToListAsync(ct);
            var total = held.Sum(x => x.Grams);
            var value = held.Where(x => Distribution.Counts(x.AllocationStatus, x.InventoryStatus))
                .Sum(x => Distribution.ValueOf(order, plan, x.CrabUnitId, x.Grams, total));
            if (value <= 0)
            {
                order.Status = "Completed";
                order.CompletedAt = now;
            }
            else await CreateCompensationAsync(batch, order, value, now, ct);
            return plan with { UpheldAt = now, Compensation = value };
        });

    /// <summary>Mã chuyển khoản đền hết hạn: trại hoặc Admin lấy mã mới.</summary>
    public Task<DistributionResponse> RenewDistributionCompensationAsync(string orderNo, CancellationToken ct)
        => ChangeDistributionAsync(orderNo, ct, async (order, batch, plan, now) =>
        {
            await access.RequireOperatorAsync(batch, ct);
            if (order.Status != "Delivered" || plan.UpheldAt is null || plan.Compensation is not > 0)
                throw new BusinessRuleException("distribution.no_compensation", "Phần cua này không có khoản đền đang chờ.");
            var open = await db.PaymentRequests.AnyAsync(r => r.OrderId == order.OrderId && r.Purpose == PaymentPurposes.DistributionCompensation
                && (r.Status == "Paid" || (r.Status == "Pending" && r.ExpiresAt > now)), ct);
            if (!open) await CreateCompensationAsync(batch, order, plan.Compensation.Value, now, ct);
            return plan;
        });

    private async Task CreateCompensationAsync(Batch batch, SalesOrder order, long value, DateTimeOffset now, CancellationToken ct)
    {
        var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId, ct);
        var hours = await parameters.GetIntAsync(ParamKeys.BalancePaymentHours, now, ct);
        var request = await payments.CreateAsync(PaymentPurposes.DistributionCompensation, value, account.BatchRecordId, account.ProviderAccountNo,
            now.AddHours(hours), PaymentTarget.ForOrder(order), null, ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("sales_order", order.OrderId, "distribution_comp_requested", null,
            new { order.OrderNo, batch.BatchCode, investorId = order.CustomerId, value, request.Request.ReferenceCode }, now, ct);
    }

    /// <summary>Quá hạn mà nhà đầu tư không bấm Đã nhận và không báo chưa nhận: tính là đã nhận.</summary>
    public async Task<int> AutoReceiveDistributionsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.SalesOrders.AsNoTracking().Where(o => o.OrderType == Distribution.OrderType && o.Status == "Delivered").ToListAsync(ct);
        var done = 0;
        foreach (var o in due)
        {
            var plan = Distribution.Plan(o);
            if (plan is null || plan.NotReceivedAt is not null || plan.ReceiveBy is not { } by || now < by) continue;
            await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var order = await db.SalesOrders.FromSqlInterpolated($"SELECT * FROM dbo.sales_order WITH (UPDLOCK, HOLDLOCK) WHERE order_id = {o.OrderId}").SingleAsync(ct);
                var current = Distribution.Plan(order)!;
                if (order.Status != "Delivered" || current.NotReceivedAt is not null) return;
                var after = current with { ReceivedAt = now, AutoReceived = true };
                order.Status = "Completed";
                order.CompletedAt = now;
                order.DeliveryBasisJson = JsonSerializer.Serialize(after);
                order.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("sales_order", order.OrderId, "distribution_auto_received", new { status = "Delivered" }, new { after, order.Status }, now, ct);
                done++;
            }, ct);
        }
        return done;
    }

    /// <summary>Ảnh giao hoặc ảnh không ai nhận: trại của Lô, nhà đầu tư nhận phần đó và Admin xem được.</summary>
    public async Task<(Stream Content, string ContentType)> DistributionPhotoAsync(string orderNo, string which, CancellationToken ct)
    {
        var order = await db.SalesOrders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNo == orderNo && o.OrderType == Distribution.OrderType, ct)
                    ?? throw new NotFoundException("distribution.not_found", "Không tìm thấy phần cua được chia.");
        if (order.CustomerId != me.UserId)
            await access.RequireOperatorOrAdminReadAsync(await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == order.BatchId, ct), ct);
        var plan = Distribution.Plan(order)!;
        var uri = which switch
        {
            "handover" => plan.HandoverPhotoUri,
            "missed-1" => plan.Misses?.ElementAtOrDefault(0)?.PhotoUri,
            "missed-2" => plan.Misses?.ElementAtOrDefault(1)?.PhotoUri,
            _ => null,
        } ?? throw new NotFoundException("distribution.photo_not_found", "Không có ảnh này.");
        var type = Path.GetExtension(uri).ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        return (await files.OpenReadAsync(uri, ct), type);
    }

    private async Task<Infrastructure.Storage.StoredFile?> SaveDistributionPhotoAsync(IFormFile? photo, string name, CancellationToken ct)
    {
        if (photo is null) return null;
        var image = await images.ReadAsync(photo, ct);
        await using var stream = new MemoryStream(image.Bytes, writable: false);
        return await files.SaveAsync(stream, name + image.Extension, image.ContentType, $"distributions/{clock.GetUtcNow():yyyy/MM}", ct);
    }

    private async Task<DistributionResponse> ChangeDistributionAsync(string orderNo, CancellationToken ct,
        Func<SalesOrder, Batch, DistributionPlan, DateTimeOffset, Task<DistributionPlan>> change)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var order = await db.SalesOrders.FromSqlInterpolated($"SELECT * FROM dbo.sales_order WITH (UPDLOCK, HOLDLOCK) WHERE order_no = {orderNo}").SingleOrDefaultAsync(ct);
            if (order is null || order.OrderType != Distribution.OrderType) throw new NotFoundException("distribution.not_found", "Không tìm thấy phần cua được chia.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == order.BatchId, ct);
            var now = clock.GetUtcNow();
            var before = Distribution.Plan(order)!;
            var statusBefore = order.Status;
            var after = await change(order, batch, before, now);
            order.DeliveryBasisJson = JsonSerializer.Serialize(after);
            order.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "distribution_update", new { before, status = statusBefore }, new { after, order.Status }, now, ct);
        }, ct);
        var o = await db.SalesOrders.AsNoTracking().SingleAsync(x => x.OrderNo == orderNo, ct);
        return (await DescribeDistributionsAsync(db.SalesOrders.Where(x => x.OrderId == o.OrderId), operatorView: o.CustomerId != me.UserId, ct)).Single();
    }

    private async Task<IReadOnlyList<DistributionResponse>> DescribeDistributionsAsync(IQueryable<SalesOrder> query, bool operatorView, CancellationToken ct)
    {
        var orders = await query.AsNoTracking().OrderBy(o => o.BatchId).ThenBy(o => o.CustomerId).ToListAsync(ct);
        if (orders.Count == 0) return [];
        var now = clock.GetUtcNow();
        var batchIds = orders.Select(o => o.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, ct);
        var ids = orders.Select(o => o.OrderId).ToList();
        var items = await (from a in db.InventoryAllocations
                           join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                           join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
                           where ids.Contains(a.OrderId) && a.ReleasedAt == null
                           orderby c.CrabCode
                           select new { a.OrderId, a.CrabUnitId, c.CrabCode, c.InventoryStatus, AllocationStatus = a.Status, d.FinalSize, d.FinalGrade, d.WeightG }).ToListAsync(ct);
        var missWait = await MissWaitMinutesAsync(now, ct);
        var targets = new Dictionary<(long, long), long>();
        foreach (var batchId in batchIds)
            foreach (var s in await Distribution.SharesAsync(db, batchId, ct)) targets[(batchId, s.InvestorId)] = s.Target;
        var names = await db.AppUsers.AsNoTracking().Where(u => orders.Select(o => o.CustomerId).Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);
        var compensations = (await db.PaymentRequests.AsNoTracking().Where(r => r.OrderId != null && ids.Contains(r.OrderId.Value)
                && r.Purpose == PaymentPurposes.DistributionCompensation && r.Status != "Cancelled").ToListAsync(ct))
            .GroupBy(r => r.OrderId!.Value).ToDictionary(g => g.Key, g => g.MaxBy(r => r.PaymentRecordId)!);
        var topUps = (await db.PaymentRequests.AsNoTracking().Where(r => r.OrderId != null && ids.Contains(r.OrderId.Value) && r.Purpose == PaymentPurposes.DistributionTopUp
                && r.Status != "Cancelled").OrderByDescending(r => r.PaymentRecordId).ToListAsync(ct))
            .GroupBy(r => r.OrderId!.Value).ToDictionary(g => g.Key, g => g.First());
        return orders.Select(o =>
        {
            var plan = Distribution.Plan(o)!;
            var held = items.Where(i => i.OrderId == o.OrderId).ToList();
            var allGrams = held.Sum(i => i.WeightG ?? 0);
            var mine = held.Where(i => Distribution.Counts(i.AllocationStatus, i.InventoryStatus))
                .Select(i => new { i.CrabCode, i.FinalSize, i.FinalGrade, Grams = i.WeightG ?? 0, Value = Distribution.ValueOf(o, plan, i.CrabUnitId, i.WeightG ?? 0, allGrams) })
                .ToList();
            var grams = mine.Sum(i => i.Grams);
            var open = o.Status == "Confirmed";
            var topUp = topUps.GetValueOrDefault(o.OrderId) is { } r
                ? new DistributionTopUp(r.PaymentRecordId, (long)r.Amount, PaymentRequestService.EffectiveStatus(r, now), r.ReferenceCode) : null;
            var unpaid = topUp is { Status: not "Paid" };
            return new DistributionResponse(o.OrderNo, batches[o.BatchId].BatchCode, batches[o.BatchId].Title, o.CustomerId, names.GetValueOrDefault(o.CustomerId) ?? "",
                o.Status, mine.Count, grams / 1000m, mine.Sum(i => i.Value), targets.GetValueOrDefault((o.BatchId, o.CustomerId)), plan,
                CanPropose: operatorView && open && plan.ProposedAt is null,
                CanReschedule: !operatorView && open && plan.ProposedAt is not null && plan.RescheduledAt is null && (plan.RescheduleBy is not { } by || now <= by),
                CanHandOver: operatorView && open && plan.HandoverAt is not null && !unpaid,
                mine.Select(i => new DistributionCrab(i.CrabCode, i.FinalSize, i.FinalGrade, (int)i.Grams, i.Grams == 0 ? 0 : (long)Math.Round(i.Value * 1000m / i.Grams), i.Value)).ToList(),
                CanReportMissed: operatorView && open && plan.HandoverAt is { } at && now >= at.AddMinutes(missWait) && !unpaid,
                CanConfirmReceived: !operatorView && o.Status == "Delivered" && plan.NotReceivedAt is null,
                CanReportNotReceived: !operatorView && o.Status == "Delivered" && plan.NotReceivedAt is null && (plan.ReceiveBy is not { } rb || now <= rb),
                TopUp: topUp, CanChooseMethod: !operatorView && open && (plan.RescheduleBy is not { } mb || now <= mb),
                RecipientName: o.RecipientName, RecipientPhone: o.RecipientPhone, Address: o.ShippingAddress, SiteId: o.DeliverySiteId, DistanceKm: o.DeliveryDistanceKm,
                Compensation: compensations.GetValueOrDefault(o.OrderId) is { } c
                    ? new DistributionTopUp(c.PaymentRecordId, (long)c.Amount, c.Status == "Pending" && c.ExpiresAt <= now ? "Expired" : c.Status, c.ReferenceCode)
                    : null);
        }).ToList();
    }
}

[ApiController, Authorize]
public sealed class DistributionsController(DirectSaleService sales) : ControllerBase
{
    [HttpGet("api/batches/{batchCode}/distributions")]
    [EndpointSummary("Cua còn lại đã chia cho nhà đầu tư của Lô (trại, Admin)")]
    public async Task<ActionResult<IReadOnlyList<DistributionResponse>>> OfBatch(string batchCode, CancellationToken ct) => Ok(await sales.DistributionsOfBatchAsync(batchCode, ct));

    [HttpGet("api/me/distributions")]
    [EndpointSummary("Phần cua được chia của nhà đầu tư đang đăng nhập")]
    public async Task<ActionResult<IReadOnlyList<DistributionResponse>>> Mine(CancellationToken ct) => Ok(await sales.MyDistributionsAsync(ct));

    [HttpPost("api/distributions/{orderNo}/propose")]
    [EndpointSummary("Trại báo giờ giao phần cua được chia")]
    public async Task<ActionResult<DistributionResponse>> Propose(string orderNo, DistributionTimeRequest req, CancellationToken ct) => Ok(await sales.ProposeDistributionAsync(orderNo, req, ct));

    [HttpPost("api/distributions/{orderNo}/reschedule")]
    [EndpointSummary("Nhà đầu tư đổi giờ nhận cua được chia (một lần)")]
    public async Task<ActionResult<DistributionResponse>> Reschedule(string orderNo, DistributionTimeRequest req, CancellationToken ct) => Ok(await sales.RescheduleDistributionAsync(orderNo, req, ct));

    [HttpPost("api/distributions/{orderNo}/method")]
    [EndpointSummary("Nhà đầu tư chọn cách nhận cua được chia: tới trại, giao tận nơi hoặc người khác lấy thay")]
    public async Task<ActionResult<DistributionResponse>> Method(string orderNo, DistributionMethodRequest req, CancellationToken ct)
        => Ok(await sales.ChooseDistributionMethodAsync(orderNo, req, ct));

    [HttpPost("api/distributions/{orderNo}/top-up")]
    [EndpointSummary("Nhà đầu tư lấy mã mới cho khoản trả thêm đã hết hạn")]
    public async Task<ActionResult<DistributionResponse>> TopUp(string orderNo, CancellationToken ct) => Ok(await sales.RenewDistributionTopUpAsync(orderNo, ct));

    [HttpPost("api/distributions/{orderNo}/hand-over")]
    [EndpointSummary("Trại ghi đã giao phần cua được chia, kèm ảnh tại điểm giao")]
    public async Task<ActionResult<DistributionResponse>> HandOver(string orderNo, [FromForm] DistributionPhotoRequest req, CancellationToken ct)
        => Ok(await sales.HandOverDistributionAsync(orderNo, req, ct));

    [HttpPost("api/distributions/{orderNo}/missed")]
    [EndpointSummary("Trại tới điểm giao mà không ai nhận, kèm ảnh tại chỗ")]
    public async Task<ActionResult<DistributionResponse>> Missed(string orderNo, [FromForm] DistributionPhotoRequest req, CancellationToken ct)
        => Ok(await sales.ReportDistributionMissedAsync(orderNo, req, ct));

    [HttpPost("api/distributions/{orderNo}/received")]
    [EndpointSummary("Nhà đầu tư xác nhận đã nhận phần cua được chia")]
    public async Task<ActionResult<DistributionResponse>> Received(string orderNo, CancellationToken ct) => Ok(await sales.ConfirmDistributionReceivedAsync(orderNo, ct));

    [HttpPost("api/distributions/{orderNo}/not-received")]
    [EndpointSummary("Nhà đầu tư báo chưa nhận được phần cua (trong hạn)")]
    public async Task<ActionResult<DistributionResponse>> NotReceived(string orderNo, DistributionNotReceivedRequest req, CancellationToken ct)
        => Ok(await sales.ReportDistributionNotReceivedAsync(orderNo, req, ct));

    [HttpPost("api/admin/distributions/{orderNo}/confirm-received"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin xác nhận nhà đầu tư đã nhận phần cua đang bị báo chưa nhận")]
    public async Task<ActionResult<DistributionResponse>> AdminConfirm(string orderNo, CancellationToken ct) => Ok(await sales.AdminConfirmDistributionReceivedAsync(orderNo, ct));

    [HttpPost("api/admin/distributions/{orderNo}/uphold-not-received"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin kết luận nhà đầu tư chưa nhận được: trại đền bằng tiền")]
    public async Task<ActionResult<DistributionResponse>> Uphold(string orderNo, CancellationToken ct) => Ok(await sales.UpholdDistributionNotReceivedAsync(orderNo, ct));

    [HttpPost("api/distributions/{orderNo}/compensation")]
    [EndpointSummary("Trại lấy mã chuyển khoản đền mới khi mã cũ hết hạn")]
    public async Task<ActionResult<DistributionResponse>> Compensation(string orderNo, CancellationToken ct) => Ok(await sales.RenewDistributionCompensationAsync(orderNo, ct));

    [HttpGet("api/distributions/{orderNo}/photos/{which}")]
    [EndpointSummary("Ảnh tại điểm giao: handover, missed-1, missed-2")]
    public async Task<IActionResult> Photo(string orderNo, string which, CancellationToken ct)
    {
        var (content, type) = await sales.DistributionPhotoAsync(orderNo, which, ct);
        return File(content, type);
    }
}
