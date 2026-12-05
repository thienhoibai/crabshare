using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sales;

public sealed partial class PreorderService
{
    public async Task<DeliveryAreaResponse> CheckDeliveryAreaAsync(string batchCode, long? siteId, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode && b.ApprovedAt != null, ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        if (siteId is not { } id) return await DeliveryAreaAsync(batch, null, null, ct);
        var site = await DeliverySiteAsync(id, await parties.PartyIdOfUserAsync(me.UserId, ct), ct);
        return await DeliveryAreaAsync(batch, site, ct);
    }

    public Task<DeliveryQuoteResponse> RequestDeliveryQuoteAsync(PreorderRequest request, CancellationToken ct)
    {
        BatchService.Validate(request);
        foreach (var line in request.Lines) BatchService.Validate(line);
        ValidateTrancheRequests(request.Tranches);
        return db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var now = clock.GetUtcNow();
            var batch = await db.Batches.SingleOrDefaultAsync(b => b.BatchCode == request.BatchCode && b.ApprovedAt != null, ct)
                ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            if (!AcceptsPreorders(batch, now))
                throw new BusinessRuleException("preorder.not_open", "Lô không nhận đặt trước lúc này (BR-085, BR-086).");
            if (!await db.Customers.AnyAsync(c => c.UserId == me.UserId, ct))
                throw new ForbiddenException("preorder.customer_required", "Tài khoản chưa có hồ sơ khách hàng.");
            var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
            if (await parties.IsExecutorOrRelatedAsync(batch.BatchId, partyId, ct))
                throw new ForbiddenException("preorder.related_party", "Người nuôi của Lô và bên liên quan không được đặt trước Lô của mình (BR-094).");
            var site = await DeliverySiteAsync(request.DeliverySiteId, partyId, ct);
            var area = await DeliveryAreaAsync(batch, site, ct);
            ValidateDeliveryDestination(area);
            if (!area.RequiresDeliveryQuote)
                throw new BusinessRuleException("preorder.quote_not_needed", area.FeePerTranche > 0 ? "Điểm nhận đã có biểu phí tự động. Bạn có thể đặt trước trực tiếp." : "Điểm nhận thuộc vùng giao tiêu chuẩn, không phát sinh phụ phí giao xa.");

            var offers = await db.Offers.Include(o => o.Spec).Where(o => o.BatchId == batch.BatchId).ToListAsync(ct);
            var lines = BuildLines(batch, offers, request.Lines, now);
            var tranches = NormalizeTranches(batch, lines, request.Tranches, now);
            ValidateTranches(tranches, lines, batch, now);
            var converted = ConvertedBySpecCode(tranches, lines).Values.Sum();
            var moment = batch.FundingOpenAt ?? batch.ApprovedAt ?? now;
            var minCrabs = await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, moment, ct);
            if (converted < minCrabs)
                throw new BusinessRuleException("preorder.below_minimum", $"Đơn tối thiểu {minCrabs} con quy đổi (BR-087).");

            var normalizedReq = new PreorderRequest
            {
                CustomerType = request.CustomerType,
                BatchCode = batch.BatchCode,
                DeliverySiteId = site.PartyRecordId,
                Lines = request.Lines,
                Tranches = tranches,
            };
            var draft = JsonSerializer.Serialize(normalizedReq);
            var prior = await db.PreorderDeliveryQuotes.Include(q => q.Batch)
                .Where(q => q.BatchId == batch.BatchId && q.CustomerId == me.UserId && q.DeliverySiteId == site.PartyRecordId &&
                    (q.Status == "Requested" || (q.Status == "Offered" && q.ExpiresAt > now)))
                .OrderByDescending(q => q.SalesRecordId).ToListAsync(ct);
            var same = prior.FirstOrDefault(q => q.DeliveryAddress == site.FullAddress &&
                q.Latitude == site.Latitude && q.Longitude == site.Longitude && q.OriginLatitude == area.DispatchLatitude && q.OriginLongitude == area.DispatchLongitude &&
                QuoteMatchesDraft(q, request.Lines, tranches));
            if (same != null) return QuoteResponse(same, now);

            var quote = new PreorderDeliveryQuote
            {
                BatchId = batch.BatchId, Batch = batch, CustomerId = me.UserId, DeliverySiteId = site.PartyRecordId,
                DeliveryAddress = site.FullAddress, DistanceKm = area.DistanceKm!.Value,
                Latitude = site.Latitude!.Value, Longitude = site.Longitude!.Value,
                OriginLatitude = area.DispatchLatitude, OriginLongitude = area.DispatchLongitude, OrderJson = draft, Status = "Requested", CreatedAt = now,
            };
            db.PreorderDeliveryQuotes.Add(quote);
            await db.SaveChangesAsync(ct);
            await deliveryQuoteEmails.EnqueueAsync(quote, "Requested", null, ct);
            await audit.WriteAsync("preorder_delivery_quote", quote.SalesRecordId, "request", null,
                new { quote.BatchId, quote.DeliverySiteId, distanceKm = quote.DistanceKm }, ct);
            return QuoteResponse(quote, now);
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<IReadOnlyList<DeliveryQuoteResponse>> MyDeliveryQuotesAsync(string batchCode, CancellationToken ct)
    {
        var quotes = await db.PreorderDeliveryQuotes.AsNoTracking().Include(q => q.Batch)
            .Where(q => q.CustomerId == me.UserId && q.Batch.BatchCode == batchCode && q.Status != "Used")
            .OrderByDescending(q => q.SalesRecordId).Take(30).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var result = new List<DeliveryQuoteResponse>();
        foreach (var q in quotes)
        {
            var response = QuoteResponse(q, now);
            if (response.Status is "Requested" or "Offered")
            {
                var area = await DeliveryAreaAsync(q.Batch, q.Latitude, q.Longitude, ct);
                if (q.OriginLatitude != area.DispatchLatitude || q.OriginLongitude != area.DispatchLongitude)
                {
                    var fees = RevisedQuoteFees(q, area);
                    response = response with { NeedsNewOffer = fees is null, PreviousTotalFee = response.TotalDeliveryFee,
                        Fees = fees, TotalDeliveryFee = fees?.Sum(f => f.DeliveryFee) };
                }
            }
            result.Add(response);
        }
        return result;
    }

    public async Task<IReadOnlyList<DeliveryQuoteResponse>> OperatorDeliveryQuotesAsync(CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        var now = clock.GetUtcNow();
        var quotes = await db.PreorderDeliveryQuotes.AsNoTracking().Include(q => q.Batch)
            .Where(q => q.Batch.OperatorId == operatorId && q.DistanceKm <= DeliveryRange.MaxKm && (q.Status == "Requested" || q.Status == "Offered"))
            .OrderByDescending(q => q.SalesRecordId).Take(100).ToListAsync(ct);
        return quotes.Where(q => q.Status == "Requested" ? AcceptsPreorders(q.Batch, now) : q.ExpiresAt > now)
            .Select(q => QuoteResponse(q, now)).ToList();
    }

    public Task<DeliveryQuoteResponse> DecideDeliveryQuoteAsync(long id, DeliveryQuoteDecisionRequest request, CancellationToken ct)
    {
        BatchService.Validate(request);
        return db.InTransactionAsync(async () =>
        {
            var operatorId = me.RequireOperatorId();
            await audit.LockAsync(ct);
            var now = clock.GetUtcNow();
            var quote = await db.PreorderDeliveryQuotes.Include(q => q.Batch)
                .SingleOrDefaultAsync(q => q.SalesRecordId == id && q.Batch.OperatorId == operatorId, ct)
                ?? throw new NotFoundException("preorder.quote_not_found", "Không tìm thấy yêu cầu giao xa.");
            if (quote.Status != "Requested" || !AcceptsPreorders(quote.Batch, now))
                throw new BusinessRuleException("preorder.quote_unavailable", "Yêu cầu đã xử lý hoặc Lô đã đóng đặt trước.");
            var terms = request.Terms.Trim();
            if (terms.Length < 3)
                throw new BusinessRuleException("preorder.quote_terms", "Ghi điều kiện giao hoặc lý do từ chối.");
            quote.Terms = terms;
            quote.Status = request.Accept ? "Offered" : "Declined";
            if (request.Accept)
            {
                var area = await DeliveryAreaAsync(quote.Batch, quote.Latitude, quote.Longitude, ct);
                ValidateDeliveryDestination(area);
                if (quote.DistanceKm > DeliveryRange.MaxKm)
                    throw OverDeliveryLimit();
                if (!area.OutsideRadius)
                    throw new BusinessRuleException("preorder.quote_not_needed", "Điểm nhận hiện thuộc vùng giao tiêu chuẩn.");
                quote.OriginLatitude = area.DispatchLatitude;
                quote.OriginLongitude = area.DispatchLongitude;
                quote.DistanceKm = area.DistanceKm!.Value;
                var tranches = ReadQuoteOrder(quote).Tranches!;
                if (tranches.Any(t => t.DueDate < DefaultDueDate(quote.Batch, now)))
                    throw new BusinessRuleException("preorder.tranche_date", "Ngày giao đã qua. Khách cần chọn lịch mới để xin báo phí.");
                var seqs = tranches.Select(t => t.Seq).Order().ToList();
                if (request.Fees is null || !request.Fees.Select(f => f.Seq).Order().SequenceEqual(seqs))
                    throw new BusinessRuleException("preorder.quote_fees", "Mỗi đợt giao phải có một mức phụ phí.");
                foreach (var fee in request.Fees) BatchService.Validate(fee);
                if (!request.Fees.Any(f => f.DeliveryFee > 0))
                    throw new BusinessRuleException("preorder.quote_fees", "Tổng phụ phí giao xa phải lớn hơn 0 đ.");
                quote.FeesJson = JsonSerializer.Serialize(request.Fees.OrderBy(f => f.Seq).ToList());
                var deadline = quote.Batch.BatchMode == "P" ? quote.Batch.FundingDeadline : quote.Batch.PreorderDeadline;
                quote.ExpiresAt = deadline is { } end && end < now.AddHours(48) ? end : now.AddHours(48);
            }
            await db.SaveChangesAsync(ct);
            await deliveryQuoteEmails.EnqueueAsync(quote, quote.Status, null, ct);
            await audit.WriteAsync("preorder_delivery_quote", quote.SalesRecordId, "decide", new { status = "Requested" },
                new { quote.Status, quote.ExpiresAt, fees = request.Accept ? request.Fees : null }, ct);
            return QuoteResponse(quote, now);
        }, ct, IsolationLevel.Serializable);
    }

    private static PreorderRequest ReadQuoteOrder(PreorderDeliveryQuote quote)
        => JsonSerializer.Deserialize<PreorderRequest>(quote.OrderJson)!;

    private static IReadOnlyList<DeliveryQuoteFee> ReadQuoteFees(PreorderDeliveryQuote quote)
        => quote.FeesJson is null ? [] : JsonSerializer.Deserialize<List<DeliveryQuoteFee>>(quote.FeesJson) ?? [];

    private IReadOnlyList<DeliveryQuoteFee>? RevisedQuoteFees(PreorderDeliveryQuote quote, DeliveryAreaResponse area)
    {
        if (area.ExceedsDeliveryLimit || quote.Status != "Offered" || quote.OriginLatitude == null || quote.OriginLongitude == null) return null;
        var fees = ReadQuoteFees(quote);
        if (quote.OriginLatitude == area.DispatchLatitude && quote.OriginLongitude == area.DispatchLongitude) return fees;
        var previousKm = BatchExploreService.DistanceKm(quote.Latitude, quote.Longitude, quote.OriginLatitude.Value, quote.OriginLongitude.Value);
        var bands = tariffOptions.Value.Bands();
        var previousBand = bands.Last(b => previousKm >= b.FromKm);
        var nextBand = bands.Last(b => area.ExactDistanceKm >= b.FromKm);
        if (nextBand.FromKm > previousBand.FromKm) return null;
        if (nextBand.FromKm == previousBand.FromKm) return fees;
        if (nextBand.FromKm > 0 && nextBand.FeePerTranche is <= 0 or > 100_000_000) return null;
        return fees.Select(f => new DeliveryQuoteFee { Seq = f.Seq, DeliveryFee = Math.Min(f.DeliveryFee, nextBand.FeePerTranche) }).ToList();
    }

    private static bool QuoteMatchesDraft(PreorderDeliveryQuote quote, IReadOnlyList<PreorderLineRequest> lines, IReadOnlyList<TrancheRequest> tranches)
    {
        var draft = ReadQuoteOrder(quote);
        var qLines = draft.Lines.OrderBy(l => l.SpecCode.Trim().ToUpperInvariant()).ToList();
        var rLines = lines.OrderBy(l => l.SpecCode.Trim().ToUpperInvariant()).ToList();
        if (qLines.Count != rLines.Count) return false;
        for (var i = 0; i < qLines.Count; i++)
        {
            if (qLines[i].SpecCode.Trim().ToUpperInvariant() != rLines[i].SpecCode.Trim().ToUpperInvariant() ||
                qLines[i].Mode != rLines[i].Mode ||
                qLines[i].QtyCrabs != rLines[i].QtyCrabs ||
                qLines[i].QtyKg != rLines[i].QtyKg ||
                qLines[i].MinGrade != rLines[i].MinGrade)
                return false;
        }
        var qTranches = (draft.Tranches ?? []).OrderBy(t => t.Seq).ToList();
        var rTranches = tranches.OrderBy(t => t.Seq).ToList();
        if (qTranches.Count != rTranches.Count) return false;
        for (var i = 0; i < qTranches.Count; i++)
        {
            if (qTranches[i].Seq != rTranches[i].Seq || qTranches[i].DueDate != rTranches[i].DueDate || qTranches[i].ReceiveTime.GetValueOrDefault(new TimeOnly(10,0)) != rTranches[i].ReceiveTime.GetValueOrDefault(new TimeOnly(10,0))) return false;
            var qt = qTranches[i].Lines.OrderBy(l => l.SpecCode.Trim().ToUpperInvariant()).ToList();
            var rt = rTranches[i].Lines.OrderBy(l => l.SpecCode.Trim().ToUpperInvariant()).ToList();
            if (qt.Count != rt.Count) return false;
            for (var j = 0; j < qt.Count; j++)
            {
                if (qt[j].SpecCode.Trim().ToUpperInvariant() != rt[j].SpecCode.Trim().ToUpperInvariant() ||
                    qt[j].QtyCrabs != rt[j].QtyCrabs ||
                    qt[j].QtyKg != rt[j].QtyKg)
                    return false;
            }
        }
        return true;
    }

    private static DeliveryQuoteResponse QuoteResponse(PreorderDeliveryQuote quote, DateTimeOffset now)
    {
        var draft = ReadQuoteOrder(quote);
        var fees = quote.FeesJson is null ? null : ReadQuoteFees(quote);
        var status = quote.Status is "Requested" or "Offered" &&
            (quote.DistanceKm > DeliveryRange.MaxKm || !AcceptsPreorders(quote.Batch, now) || (quote.ExpiresAt is { } exp && exp <= now)) ? "Expired" : quote.Status;
        return new(quote.SalesRecordId, quote.Batch.BatchCode, quote.DeliveryAddress, quote.DistanceKm, status, quote.ExpiresAt, quote.Terms,
            fees, fees?.Sum(f => f.DeliveryFee), quote.OrderId, draft.Lines, draft.Tranches!, quote.DeliverySiteId, quote.Latitude, quote.Longitude, quote.OriginLatitude, quote.OriginLongitude);
    }

    private async Task<PartySite> DeliverySiteAsync(long siteId, long partyId, CancellationToken ct)
        => await db.PartySites.SingleOrDefaultAsync(s => s.PartyRecordId == siteId && s.PartyId == partyId &&
                s.SiteType == "DeliveryAddress" && s.Status == "Active", ct)
            ?? throw new NotFoundException("preorder.site_not_found", "Không tìm thấy địa chỉ giao của bạn.");

    private static BusinessRuleException OverDeliveryLimit()
        => new("preorder.delivery_limit", $"Điểm nhận cách điểm xuất hàng hơn {DeliveryRange.MaxKm} km. Hãy chọn địa chỉ gần hơn để đặt hàng.");

    private static void ValidateDeliveryDestination(DeliveryAreaResponse area)
    {
        if (!area.HasCoordinates)
            throw new BusinessRuleException("preorder.missing_coordinates", "Hãy xác nhận ghim điểm nhận trên bản đồ trước khi đặt trước (BR-084).");
        if (area.ExceedsDeliveryLimit)
            throw OverDeliveryLimit();
        if (area.TariffUnavailable)
            throw new BusinessRuleException("preorder.tariff_unavailable", "Tuyến giao xa chưa có mức phí hợp lệ. Vui lòng xem lại trước khi đặt cọc.");
    }

    private Task<DeliveryAreaResponse> DeliveryAreaAsync(Batch batch, PartySite site, CancellationToken ct)
        => DeliveryAreaAsync(batch, site.DeliveryPinConfirmed ? site.Latitude : null, site.Longitude, ct);

    private async Task<DeliveryAreaResponse> DeliveryAreaAsync(Batch batch, decimal? latitude, decimal? longitude, CancellationToken ct)
    {
        var dispatch = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == batch.DispatchSiteId, ct);
        if (dispatch?.Latitude is null || dispatch.Longitude is null)
            throw new BusinessRuleException("preorder.no_dispatch_site", "Lô chưa khai điểm xuất hàng có toạ độ nên chưa nhận đặt trước (BR-084).");
        decimal? distance = latitude is { } lat && longitude is { } lng
            ? BatchExploreService.DistanceKm(lat, lng, dispatch.Latitude.Value, dispatch.Longitude.Value)
            : null;
        decimal? displayKm = distance is { } km ? decimal.Round(km, 1) : null;
        var exceedsLimit = distance > DeliveryRange.MaxKm;
        var tariff = tariffOptions.Value;
        var fee = tariff.FeeFor(distance);
        return new(displayKm, DeliveryRange.MaxKm, distance.HasValue, DeliveryRange.RequiresQuote(distance) && !tariff.Enabled, exceedsLimit,
            dispatch.Name, dispatch.FullAddress, dispatch.Latitude.Value, dispatch.Longitude.Value,
            fee, tariff.Enabled ? tariff.Bands() : [], distance, tariff.Enabled && DeliveryRange.RequiresQuote(distance) && fee is not > 0);
    }
}
