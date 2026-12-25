using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed record ResalePack(string Code, long TrancheId, int Seq, string BatchCode, string Title, int Count,
    decimal Kg, long Original, long Total, DateOnly? EarliestDispatchDate);
public sealed record ResaleSelection(long TrancheId, DateTimeOffset? ReceiveAt);
public sealed record ResalePurchase(long SiteId, bool AcceptFreshnessRisk, long ExpectedTotal, List<ResaleSelection>? Packages);
public sealed record ResaleReceipt(string OrderNo, string Status, decimal Total, string Address, decimal PendingRefund,
    decimal PaidRefund, PaymentRequestResponse Payment, bool HasTranches, string? SourceCode);
internal sealed record ReleasedCrab(string Code, long LineId, decimal Weight);
internal sealed record PackContents(ResalePack Offer, List<ReleasedCrab> Crabs);

public sealed partial class DirectSaleService
{
    private async Task<List<PackContents>> PacksAsync(string? source, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var sources = from o in db.SalesOrders join b in db.Batches on o.BatchId equals b.BatchId
            join t in db.DeliveryTranches on o.OrderId equals t.OrderId
            where o.OrderType == "PreOrder" && o.Status == "Forfeited" && t.Status == "Cancelled" &&
                b.Status == "Selling" && b.SellingStartedAt != null &&
                (source == null || o.OrderNo == source)
            select new { o.OrderNo, b.BatchCode, b.Title, b.ExpectedReceiptDate, b.HasHolding, b.CycleDays, b.SellingStartedAt, b.SaleDays, b.Status, b.BatchMode, b.OfftakeBuyerPartyId, t.Seq, t.DeliveryRecordId };
        var lines = await (from t in sources join p in db.DeliveryTrancheLines on t.DeliveryRecordId equals p.TrancheId
            join l in db.SalesOrderLines on p.LineId equals l.SalesRecordId
            select new { t, p.LineId, p.ConvertedCrabs, l.PricePerKg }).ToListAsync(ct);
        var eligible = await (from t in sources join a in db.InventoryAllocations on t.DeliveryRecordId equals a.TrancheId
            join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId join g in db.GradeDecisions on c.CrabUnitId equals g.CrabUnitId
            where a.Status == "Released" && a.LineId != null && a.GradeDecisionId == g.GradeDecisionId && g.IsCurrent && g.Status == "Approved" &&
                !g.IsSubstandard && g.WeightG > 0 && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned") &&
                !db.InventoryAllocations.Any(x => x.CrabUnitId == c.CrabUnitId && x.ReleasedAt == null)
            select new { t.DeliveryRecordId, a.LineId, c.CrabCode, Weight = g.WeightG!.Value }).Distinct().ToListAsync(ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        var packs = new List<PackContents>();
        var byLine = eligible.ToLookup(x => (x.DeliveryRecordId, x.LineId));
        foreach (var group in lines.GroupBy(l => l.t))
        {
            var t = group.Key;
            var closeAt = t.SellingStartedAt?.AddDays(t.SaleDays is > 0 ? t.SaleDays.Value : SellingPolicy.DefaultSaleDays);
            if (closeAt is { } c && now >= c) continue;
            var crabs = new List<ReleasedCrab>();
            decimal original = 0;
            long total = 0;
            foreach (var line in group)
            {
                var rows = byLine[(t.DeliveryRecordId, line.LineId)].ToList();
                if (rows.Count != line.ConvertedCrabs) break;
                var kg = rows.Sum(c => (decimal)c.Weight) / 1000m;
                original += kg * line.PricePerKg;
                total += SalesLedger.Money(kg * SalesLedger.Money(line.PricePerKg * 0.8m));
                crabs.AddRange(rows.Select(c => new ReleasedCrab(c.CrabCode, line.LineId, c.Weight)));
            }
            if (crabs.Count == 0 || crabs.Select(c => c.Code).Distinct().Count() != group.Sum(l => l.ConvertedCrabs)) continue;
            var planned = t.ExpectedReceiptDate?.AddDays(t.HasHolding ? t.CycleDays : 2);
            var offer = new ResalePack(t.OrderNo, t.DeliveryRecordId, t.Seq, t.BatchCode, t.Title, crabs.Count,
                crabs.Sum(c => c.Weight) / 1000m, SalesLedger.Money(original), total, planned < today ? today : planned);
            packs.Add(new(offer, crabs));
        }
        return packs;
    }

    public async Task<List<ResalePack>> AvailablePacksAsync(CancellationToken ct)
    {
        await ExpireResalesAsync(ct);
        return (await PacksAsync(null, ct)).Select(p => p.Offer).OrderBy(p => p.Code).ThenBy(p => p.Seq).ToList();
    }

    public async Task<List<ResaleReceipt>> MyResalesAsync(CancellationToken ct)
    {
        await ExpireResalesAsync(ct);
        var rows = await (from o in db.SalesOrders join r in db.PaymentRequests on o.OrderId equals r.OrderId
            join source in db.SalesOrders on o.SourceOrderId equals source.OrderId
            where o.CustomerId == me.UserId && o.SaleReason == "ForfeitResale" && o.DeliverySiteId != null && r.Purpose == "OrderPayment"
            orderby o.PlacedAt descending
            select new { o.OrderNo, o.Status, o.TotalAmount, o.ShippingAddress, r, r.BatchAccount, r.BatchAccount.Batch.BatchCode, Source = source.OrderNo,
                HasTranches = db.DeliveryTranches.Any(t => t.OrderId == o.OrderId),
                Pending = db.PaymentInstructions.Where(f => f.InstructionType == "Refund" && f.OrderId == o.OrderId && f.Status != "Succeeded" && f.Status != "Cancelled").Sum(f => (decimal?)f.Amount) ?? 0,
                Paid = db.PaymentInstructions.Where(f => f.InstructionType == "Refund" && f.OrderId == o.OrderId && f.Status == "Succeeded").Sum(f => (decimal?)f.Amount) ?? 0 }).ToListAsync(ct);
        var result = new List<ResaleReceipt>();
        foreach (var row in rows) result.Add(new(row.OrderNo, row.Status, row.TotalAmount, row.ShippingAddress, row.Pending, row.Paid,
            await payments.DescribeAsync(row.r, row.BatchAccount, row.BatchCode, ct), row.HasTranches, row.Source));
        return result;
    }

    public async Task ExpireResalesAsync(CancellationToken ct)
    {
        var current = clock.GetUtcNow();
        if (!await db.SalesOrders.AnyAsync(o => o.OrderType == "InvoicedSale" && o.SaleReason == "ForfeitResale" &&
            o.DeliverySiteId != null && o.Status == "PendingPayment" && o.HoldExpiresAt <= current, ct)) return;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var now = clock.GetUtcNow();
            var due = await db.SalesOrders.Where(o => o.OrderType == "InvoicedSale" && o.SaleReason == "ForfeitResale" &&
                o.DeliverySiteId != null && o.Status == "PendingPayment" && o.HoldExpiresAt <= now).ToListAsync(ct);
            foreach (var o in due)
            {
                const string reason = "Hết thời gian giữ gói mua lại";
                foreach (var a in await db.InventoryAllocations.Where(a => a.OrderId == o.OrderId && a.ReleasedAt == null).ToListAsync(ct))
                    await allocations.ReleaseAsync(a, reason, ct);
                await db.DeliveryTranches.Where(t => t.OrderId == o.OrderId).ExecuteUpdateAsync(x => x.SetProperty(t => t.Status, "Cancelled"), ct);
                await db.PaymentRequests.Where(r => r.OrderId == o.OrderId && r.Status == "Pending").ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, "Expired"), ct);
                o.Status = "Cancelled";
                o.CancelReason = reason;
                o.CancelledAt = o.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("sales_order", o.OrderId, "resale_expired", null, new { o.Status }, ct);
            }
        }, ct);
    }

    public async Task<string> BuyPackAsync(string code, ResalePurchase request, PartyDirectory directory, PreorderService preorders, CancellationToken ct)
    {
        await ExpireResalesAsync(ct);
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            await directory.RequireCanBuyAsync(me.UserId, ct);
            if (request.Packages is not { Count: > 0 } selected || selected.Select(s => s.TrancheId).Distinct().Count() != selected.Count)
                throw new BusinessRuleException("resale.package", "Chọn gói cua và giờ nhận cho từng gói.");
            var available = (await PacksAsync(code, ct)).ToDictionary(p => p.Offer.TrancheId);
            if (selected.Any(s => !available.ContainsKey(s.TrancheId))) throw new ConflictException("resale.unavailable", "Gói cua vừa được giữ hoặc đã bán.");
            var packs = selected.Select(s => available[s.TrancheId]).ToList();
            var codes = packs.SelectMany(p => p.Crabs.Select(c => c.Code)).ToHashSet();
            if (codes.Count != packs.Sum(p => p.Offer.Count)) throw new ConflictException("resale.overlap", "Các gói đang trùng mã cua.");
            var total = packs.Sum(p => p.Offer.Total);
            if (total != request.ExpectedTotal) throw new ConflictException("resale.price", "Giá vừa thay đổi. Hãy kiểm tra lại.");
            var now = clock.GetUtcNow();
            foreach (var choice in selected)
                if (choice.ReceiveAt is { } appointment && (appointment < now.AddHours(3).AddMinutes(15) || DateOnly.FromDateTime(appointment.ToOffset(TimeSpan.FromHours(7)).DateTime) < available[choice.TrancheId].Offer.EarliestDispatchDate))
                    throw new BusinessRuleException("resale.time", "Chọn giờ nhận sau thời gian chuẩn bị và trong lịch xuất của lô.");
            var customer = await directory.PartyIdOfUserAsync(me.UserId, ct);
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == packs[0].Offer.BatchCode, ct);
            if (await directory.IsExecutorOrRelatedAsync(batch.BatchId, customer, ct)) throw new ForbiddenException("resale.related", "Hộ nuôi không thể mua lại cua của chính mình.");
            var area = await preorders.CheckDeliveryAreaAsync(batch.BatchCode, request.SiteId, ct);
            if (!area.HasCoordinates || area.ExceedsDeliveryLimit || (area.LongDistance && !request.AcceptFreshnessRisk))
                throw new BusinessRuleException("resale.destination", "Kiểm tra vị trí, bán kính giao và cam kết giao xa trước khi mua.");
            var site = await db.PartySites.SingleAsync(s => s.PartyRecordId == request.SiteId && s.PartyId == customer, ct);
            if (string.IsNullOrWhiteSpace(site.ContactPhone)) throw new BusinessRuleException("resale.phone", "Thêm số điện thoại cho địa điểm nhận.");
            var source = await db.SalesOrders.SingleAsync(o => o.OrderNo == code, ct);
            var crabs = await CrabsForSaleAsync(batch, codes, ct);
            var kg = packs.Sum(p => p.Offer.Kg);
            var order = await CreateOrderAsync(batch, "InvoicedSale", "ForfeitResale", customer, site.ContactName ?? site.Name,
                site.ContactPhone, crabs, kg, SalesLedger.Money(total / kg), source.OrderId, ct, total);
            order.DeliverySiteId = request.SiteId;
            order.CustomerPartyId = customer;
            order.ShippingAddress = site.FullAddress;
            order.DeliveryDistanceKm = area.DistanceKm;
            order.OutsideRadius = area.LongDistance;
            order.DeliveryTerms = area.LongDistance ? PreorderService.LongDistanceCommitment : null;
            order.DeliveryBasisJson = JsonSerializer.Serialize(new DeliveryBasis(area.DispatchSiteName, area.DispatchAddress, area.DispatchLatitude,
                area.DispatchLongitude, site.FullAddress, site.Latitude!.Value, site.Longitude!.Value, area.DistanceKm!.Value, "Free"));
            var held = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId).ToDictionaryAsync(a => a.CrabUnitId, ct);
            var ids = crabs.ToDictionary(c => c.Crab.CrabCode, c => c.Crab.CrabUnitId);
            var originalLines = await db.SalesOrderLines.AsNoTracking().Where(l => l.OrderId == source.OrderId).ToDictionaryAsync(l => l.SalesRecordId, ct);
            var newLines = new Dictionary<long, SalesOrderLine>();
            byte seq = 0;
            foreach (var choice in selected.OrderBy(x => x.ReceiveAt))
            {
                var tranche = new DeliveryTranche { OrderId = order.OrderId, Seq = ++seq, PromisedAt = choice.ReceiveAt,
                    DueDate = choice.ReceiveAt is { } fixedTime ? DateOnly.FromDateTime(fixedTime.ToOffset(TimeSpan.FromHours(7)).DateTime)
                        : available[choice.TrancheId].Offer.EarliestDispatchDate ?? DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime), Status = "Allocated", CreatedAt = now, UpdatedAt = now };
                db.DeliveryTranches.Add(tranche);
                await db.SaveChangesAsync(ct);
                foreach (var group in available[choice.TrancheId].Crabs.GroupBy(c => c.LineId))
                {
                    var original = originalLines[group.Key];
                    var weight = group.Sum(c => c.Weight) / 1000m;
                    var price = SalesLedger.Money(original.PricePerKg * 0.8m);
                    if (!newLines.TryGetValue(group.Key, out var line))
                    {
                        line = new SalesOrderLine { OrderId = order.OrderId, BatchId = batch.BatchId, OfferId = original.OfferId, SpecId = original.SpecId,
                        OrderMode = "ByCount", QtyCrabs = group.Count(), ConvertedCrabs = group.Count(), ConversionWeightG = original.ConversionWeightG,
                        PricePerKg = price, EstimatedKg = weight, EstimatedValue = SalesLedger.Money(weight * price), CreatedAt = now };
                        db.SalesOrderLines.Add(line);
                        newLines.Add(group.Key, line);
                    }
                    else
                    {
                        line.QtyCrabs += group.Count();
                        line.ConvertedCrabs += group.Count();
                        line.EstimatedKg += weight;
                        line.EstimatedValue += SalesLedger.Money(weight * price);
                    }
                    await db.SaveChangesAsync(ct);
                    db.DeliveryTrancheLines.Add(new DeliveryTrancheLine { TrancheId = tranche.DeliveryRecordId, LineId = line.SalesRecordId, QtyCrabs = group.Count(), ConvertedCrabs = group.Count() });
                    foreach (var c in group) { held[ids[c.Code]].LineId = line.SalesRecordId; held[ids[c.Code]].TrancheId = tranche.DeliveryRecordId; }
                }
            }
            await db.SaveChangesAsync(ct);
            return order.OrderNo;
        }, ct, IsolationLevel.Serializable);
    }
}

[ApiController, Authorize(Policy = Policies.Customer), Route("api/customer/resales")]
public sealed class CustomerResalesController(DirectSaleService sales, PartyDirectory directory, PreorderService preorders) : ControllerBase
{
    [HttpGet] public Task<List<ResalePack>> List(CancellationToken ct) => sales.AvailablePacksAsync(ct);
    [HttpGet("mine")] public Task<List<ResaleReceipt>> Mine(CancellationToken ct) => sales.MyResalesAsync(ct);
    [HttpPost("{code}")] public async Task<IActionResult> Buy(string code, ResalePurchase request, CancellationToken ct) =>
        Ok(new { orderNo = await sales.BuyPackAsync(code, request, directory, preorders, ct) });
}
