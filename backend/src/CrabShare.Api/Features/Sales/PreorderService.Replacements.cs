using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sales;

public sealed record ReplacementBatch(string BatchCode, string Title, decimal DistanceKm, long SiteId);

public sealed partial class PreorderService
{
    public async Task<IReadOnlyList<ReplacementBatch>> ReplacementsAsync(string orderNo, long trancheId, CancellationToken ct)
    {
        var order = await OwnOrderAsync(orderNo, ct);
        var tranche = await db.DeliveryTranches.Include(t => t.Lines).SingleOrDefaultAsync(t => t.OrderId == order.OrderId && t.DeliveryRecordId == trancheId, ct)
            ?? throw new NotFoundException("schedule.missing", "Không tìm thấy đợt giao.");
        if (tranche.ScheduleRefund == null && tranche.ProposedAt == null || order.DeliverySiteId == null) return [];
        var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
        var site = await DeliverySiteAsync(order.DeliverySiteId.Value, partyId, ct);
        if (!site.DeliveryPinConfirmed || site.Latitude == null || site.Longitude == null) return [];
        var specs = await db.SalesOrderLines.Where(l => l.OrderId == order.OrderId)
            .Select(l => new { l.SalesRecordId, l.Spec.SpecCode }).ToDictionaryAsync(x => x.SalesRecordId, x => x.SpecCode, ct);
        var now = clock.GetUtcNow();
        var candidates = await db.Batches.AsNoTracking().Where(b => b.BatchId != order.BatchId && b.DispatchSiteId != null &&
            ((b.Status == "Sourcing" && b.PreorderDeadline > now) || (b.Status == "Funding" && b.FundingDeadline > now && b.CapitalClosedAt == null)))
            .OrderBy(b => b.ExpectedReceiptDate).ToListAsync(ct);
        var result = new List<ReplacementBatch>();
        foreach (var b in candidates)
        {
            if (!AcceptsPreorders(b, now) || DefaultDueDate(b, now) > tranche.DueDate || await parties.IsExecutorOrRelatedAsync(b.BatchId, partyId, ct)) continue;
            if (!await db.PartySites.AnyAsync(s => s.PartyRecordId == b.DispatchSiteId && s.Latitude != null && s.Longitude != null, ct)) continue;
            var area = await DeliveryAreaAsync(b, site, ct);
            if (area.ExceedsDeliveryLimit) continue;
            var available = await AvailabilityAsync(b.BatchCode, ct);
            var total = 0;
            var fits = true;
            decimal value = 0;
            foreach (var line in tranche.Lines)
            {
                var spec = available.Specs.FirstOrDefault(s => s.SpecCode == specs[line.LineId]);
                if (spec == null) { fits = false; break; }
                var count = line.QtyKg is { } kg ? (int)Math.Ceiling(kg * 1000 / spec.ConversionWeightG) : line.QtyCrabs!.Value;
                if (count > spec.Remaining) { fits = false; break; }
                total += count;
                var weight = line.QtyKg ?? count * (decimal)spec.ConversionWeightG / 1000m;
                value += decimal.Round(weight * spec.PricePerKg, 0, MidpointRounding.AwayFromZero);
            }
            var remaining = Math.Min(available.RemainingCrabs, available.Specs.Sum(s => s.Remaining));
            var tail = IsLocalRemainder(available.AllowLocalRemainder, area.LongDistance, total, remaining, available.MinOrderCrabs);
            if (fits && total <= remaining && (total >= available.MinOrderCrabs || tail) &&
                (!area.LongDistance || value >= available.FarTrancheMinVnd))
                result.Add(new(b.BatchCode, b.Title, area.DistanceKm!.Value, site.PartyRecordId));
        }
        return result;
    }
}
