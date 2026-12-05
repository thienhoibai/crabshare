using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;

using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sales;

/// <summary>Trạng thái đơn đặt trước theo BR v1.5.</summary>
public static class PreorderStatus
{
    public const string PendingDeposit = "PendingDeposit";
    public const string Deposited = "Deposited";
    public const string Confirmed = "Confirmed";
    public const string CancelRequested = "CancelRequested";
    public const string Cancelled = "Cancelled";
    public const string Forfeited = "Forfeited";
    public const string Refunded = "Refunded";
    /// <summary>Đơn đang giữ số lượng của Lô (BR-089): giữ chưa hết hạn, đã cọc, đã xác nhận.</summary>
    public static readonly string[] Committing = [PendingDeposit, Deposited, Confirmed];
}

/// <summary>
/// WF-04 đặt trước sỉ và đặt cọc (BR-084…097, BR-234). Đặt trước khoá dòng Lô (UPDLOCK, HOLDLOCK) trong transaction Serializable,
/// nên 50 lượt đặt cọc đồng thời vẫn không bán vượt số con đặt trước được (BR-055) và số lượng chào của từng quy cách (BR-089).
/// </summary>
public sealed partial class PreorderService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, PartyDirectory parties,
    PlatformParameters parameters, PaymentRequestService payments, DeliveryQuoteEmails deliveryQuoteEmails,
    Microsoft.Extensions.Options.IOptionsSnapshot<DeliveryTariff> tariffOptions)
{
    // ---------- đặt trước ----------
    public async Task<PreorderResponse> CreateAsync(PreorderRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        foreach (var line in req.Lines) BatchService.Validate(line);
        ValidateTrancheRequests(req.Tranches);
        var orderNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var userId = me.UserId;
            var customer = await db.Customers.SingleOrDefaultAsync(c => c.UserId == userId, ct)
                ?? throw new ForbiddenException("preorder.customer_required", "Tài khoản chưa có hồ sơ khách hàng.");
            var partyId = await parties.PartyIdOfUserAsync(userId, ct);
            var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {req.BatchCode}")
                            .SingleOrDefaultAsync(ct)
                        ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            var now = clock.GetUtcNow();
            if (!AcceptsPreorders(batch, now))
                throw new BusinessRuleException("preorder.not_open", "Lô không nhận đặt trước lúc này (BR-085, BR-086).");
            if (await parties.IsExecutorOrRelatedAsync(batch.BatchId, partyId, ct))
                throw new ForbiddenException("preorder.related_party", "Người nuôi của Lô và bên liên quan không được đặt trước Lô của mình (BR-094).");

            var site = await DeliverySiteAsync(req.DeliverySiteId, partyId, ct);
            var area = await DeliveryAreaAsync(batch, site, ct);
            ValidateDeliveryDestination(area);
            var distance = area.DistanceKm!.Value;
            var outsideRadius = area.OutsideRadius;

            var offers = await db.Offers.Include(o => o.Spec).Where(o => o.BatchId == batch.BatchId).ToListAsync(ct);
            var lines = BuildLines(batch, offers, req.Lines, now);
            var tranches = NormalizeTranches(batch, lines, req.Tranches, now);
            ValidateTranches(tranches, lines, batch, now);

            PreorderDeliveryQuote? quote = null;
            Dictionary<byte, long> feesBySeq = [];
            if (outsideRadius)
            {
                if (area.RequiresDeliveryQuote && req.DeliveryQuoteId is null)
                    throw new BusinessRuleException("preorder.out_of_radius",
                        $"Địa chỉ cách điểm xuất hàng {distance} km, thuộc diện giao xa từ {DeliveryRange.QuoteFromKm} km (BR-085). Cần gửi yêu cầu điều kiện và phụ phí giao xa từ người nuôi.");
                if (!req.AcceptDeliveryTerms)
                    throw new BusinessRuleException("preorder.terms_not_accepted",
                        "Bạn cần xác nhận đồng ý điều kiện giao và phụ phí giao xa của người nuôi.");
                if (!req.AcceptFreshnessRisk)
                    throw new BusinessRuleException("preorder.freshness_risk_not_accepted", "Bạn cần xác nhận đã hiểu cua có thể yếu đi khi vận chuyển xa.");
            }
            if (req.DeliveryQuoteId is { } quoteId)
            {
                quote = await db.PreorderDeliveryQuotes
                    .FromSqlInterpolated($"SELECT * FROM dbo.sales_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'DeliveryQuote' AND sales_record_id = {quoteId}")
                    .SingleOrDefaultAsync(ct)
                    ?? throw new BusinessRuleException("preorder.quote_unavailable", "Không tìm thấy báo phí giao xa.");
                if (quote.BatchId != batch.BatchId || quote.CustomerId != userId || quote.Status != "Offered" || quote.ExpiresAt is not { } quoteExpiry || quoteExpiry <= now)
                    throw new BusinessRuleException("preorder.quote_unavailable", "Báo phí giao xa chưa được duyệt, đã dùng hoặc đã hết hạn.");
                if (quote.DistanceKm > DeliveryRange.MaxKm) throw OverDeliveryLimit();
                if (quote.DeliverySiteId != site.PartyRecordId || quote.DeliveryAddress != site.FullAddress ||
                    quote.Latitude != site.Latitude || quote.Longitude != site.Longitude ||
                    !QuoteMatchesDraft(quote, req.Lines, tranches))
                    throw new BusinessRuleException("preorder.quote_changed", "Địa chỉ, dòng đơn hoặc đợt giao đã thay đổi so với báo phí đã duyệt.");
                var fees = RevisedQuoteFees(quote, area) ?? throw new BusinessRuleException("preorder.quote_origin_changed",
                    "Trại đã đổi điểm xuất. Cần báo phí mới cho tuyến này trước khi cọc.");
                feesBySeq = fees.ToDictionary(f => f.Seq, f => f.DeliveryFee);
            }
            else if (outsideRadius && area.FeePerTranche is { } fee)
            {
                feesBySeq = tranches.ToDictionary(t => t.Seq, _ => fee);
            }

            // Recalculate server-side, including if the destination moved into another band since preview.
            var deliveryFeeTotal = feesBySeq.Values.Sum();
            if ((req.ExpectedDeliveryFeeTotal.HasValue || (outsideRadius && (quote is null || quote.OriginLatitude != area.DispatchLatitude || quote.OriginLongitude != area.DispatchLongitude))) &&
                req.ExpectedDeliveryFeeTotal != deliveryFeeTotal)
                throw new BusinessRuleException("preorder.delivery_fee_changed", "Phụ phí giao hàng đã thay đổi. Hãy xem lại tổng phí trước khi đặt cọc.");

            var convertedByCode = ConvertedBySpecCode(tranches, lines);
            foreach (var line in lines) line.ConvertedCrabs = convertedByCode[line.Spec.SpecCode];

            var converted = lines.Sum(l => l.ConvertedCrabs);
            var moment = batch.FundingOpenAt ?? batch.ApprovedAt ?? now;
            var minCrabs = await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, moment, ct);
            if (converted < minCrabs)
                throw new BusinessRuleException("preorder.below_minimum", $"Đơn tối thiểu {minCrabs} con quy đổi (BR-087).");

            // BR-089: không bán vượt, tính chung và theo từng quy cách (dòng theo kg cộng số con quy đổi làm tròn lên của từng đợt).
            var committed = await CommittedAsync(batch.BatchId, now, ct);
            var sellable = await SellableAsync(batch, ct);
            if (committed.Total + converted > sellable)
                throw new BusinessRuleException("preorder.exceeds_sellable",
                    $"Lô chỉ còn đặt trước được {Math.Max(0, sellable - committed.Total)} con (BR-055, BR-089).");
            foreach (var line in lines)
            {
                var offer = offers.Single(o => o.OfferRecordId == line.OfferId);
                var used = committed.BySpec.GetValueOrDefault(line.SpecId);
                if (used + line.ConvertedCrabs > offer.OfferedQuantity)
                    throw new BusinessRuleException("preorder.exceeds_offer",
                        $"Quy cách {offer.Spec.Name} chỉ còn {Math.Max(0, offer.OfferedQuantity - used)} con (BR-089).");
            }

            var estimated = lines.Sum(l => l.EstimatedValue);
            var rate = await parameters.GetAsync(ParamKeys.DepositRatePct, moment, ct);
            var deposit = (long)decimal.Round(estimated * rate / 100m, 0, MidpointRounding.AwayFromZero);
            var holdMinutes = await parameters.GetIntAsync(ParamKeys.OrderHoldMinutes, moment, ct);
            var hold = now.AddMinutes(holdMinutes);
            var closesAt = batch.BatchMode == "P" ? batch.FundingDeadline : batch.PreorderDeadline;
            if (closesAt is { } close && close < hold) hold = close;

            var recipientName = (req.RecipientName ?? site.ContactName ?? site.Name).Trim();
            if (recipientName.Length == 0)
                throw new BusinessRuleException("preorder.recipient", "Vui lòng điền tên người nhận.");
            var phone = DeliveryPhone(req.RecipientPhone ?? site.ContactPhone);
            var backup = string.IsNullOrWhiteSpace(req.BackupRecipientPhone) ? null : DeliveryPhone(req.BackupRecipientPhone);
            var basis = new DeliveryBasis(area.DispatchSiteName, area.DispatchAddress, area.DispatchLatitude, area.DispatchLongitude,
                site.FullAddress, site.Latitude!.Value, site.Longitude!.Value, area.ExactDistanceKm!.Value,
                outsideRadius ? (quote != null ? "ManualQuote" : "Tariff") : "Standard",
                quote == null ? area.FeeBands.LastOrDefault(b => area.ExactDistanceKm >= b.FromKm) : null,
                quote?.SalesRecordId, tranches.ToDictionary(t => t.Seq, t => feesBySeq.GetValueOrDefault(t.Seq)));
            var order = new SalesOrder
            {
                OrderNo = OrderNumber.New(), CustomerId = userId, CustomerPartyId = partyId, BatchId = batch.BatchId, OrderType = "PreOrder",
                Status = PreorderStatus.PendingDeposit, TotalAmount = estimated, EstimatedValue = estimated, DepositAmount = deposit,
                DepositRatePct = rate, HoldExpiresAt = hold, DeliverySiteId = site.PartyRecordId, DeliveryDistanceKm = distance,
                RecipientName = recipientName, RecipientPhone = phone, BackupRecipientPhone = backup, DeliveryBasisJson = JsonSerializer.Serialize(basis),
                ShippingAddress = site.FullAddress, OutsideRadius = outsideRadius,
                DeliveryTerms = outsideRadius ? quote?.Terms ?? "Phụ phí theo khoảng cách cho từng đợt giao, thanh toán khi nhận." : null, DeliveryFeeTotal = outsideRadius ? deliveryFeeTotal : null,
                PlacedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.SalesOrders.Add(order);
            if (req.CustomerType is { Length: > 0 }) customer.CustomerType = req.CustomerType;
            await db.SaveChangesAsync(ct);
            foreach (var line in lines) line.OrderId = order.OrderId;
            db.SalesOrderLines.AddRange(lines);
            await db.SaveChangesAsync(ct);
            await SaveTranchesAsync(order, lines, tranches, feesBySeq, now, ct);
            if (quote is not null)
            {
                quote.Status = "Used";
                quote.OrderId = order.OrderId;
            }

            var account = await db.BatchAccounts.SingleOrDefaultAsync(a => a.BatchId == batch.BatchId && a.Status == "Open", ct)
                          ?? throw new BusinessRuleException("preorder.batch_account_unavailable", "Lô chưa có tài khoản để nhận cọc.");
            if (deposit > 0)
                await payments.CreateAsync(PaymentPurposes.PreOrderDeposit, deposit, account.BatchRecordId, account.ProviderAccountNo, hold,
                    PaymentTarget.ForOrder(order), order.OrderNo, ct);
            await db.SaveChangesAsync(ct);
            if (quote is not null) await deliveryQuoteEmails.EnqueueAsync(quote, "Accepted", order, ct);
            await audit.WriteAsync("sales_order", order.OrderId, "preorder", null, new
            {
                order.OrderNo, batch.BatchCode, estimatedValue = estimated, deposit, rate, convertedCrabs = converted, hold,
                outsideRadius, acceptedFreshnessRisk = outsideRadius && req.AcceptFreshnessRisk, deliveryFeeTotal = outsideRadius ? deliveryFeeTotal : 0,
                quoteId = quote?.SalesRecordId,
                lines = lines.Select(l => new { l.SpecId, l.OrderMode, l.QtyCrabs, l.QtyKg, l.ConvertedCrabs, price = (long)l.PricePerKg }),
            }, ct);
            return order.OrderNo;
        }, ct, IsolationLevel.Serializable);
        return await GetAsync(orderNo, ct);
    }

    private static string DeliveryPhone(string? input)
    {
        var value = Regex.Replace(input ?? "", @"[ ().-]", "");
        if (!Regex.IsMatch(value, @"^(?:0|\+84)[1-9][0-9]{8,9}$"))
            throw new BusinessRuleException("preorder.recipient_phone", "Vui lòng nhập số điện thoại liên hệ khi giao hợp lệ.");
        return value;
    }

    internal static bool AcceptsPreorders(Batch b, DateTimeOffset now)
        => b.BatchMode == "P"
            ? b.Status == "Funding" && b.CapitalClosedAt == null && b.FundingOpenAt <= now && b.FundingDeadline > now
            : b.Status == "Sourcing" && b.PreorderDeadline > now;

    private static int GradeRank(string grade) => grade == "SPECIAL" ? 2 : 1;

    /// <summary>BR-087: số con quy đổi của dòng theo kg = kg ÷ khối lượng quy đổi mỗi con, làm tròn lên. BR-092: kg ước tính, giá trị ước tính.</summary>
    internal static SalesOrderLine NewLine(long batchId, Offer offer, PreorderLineRequest l, DateTimeOffset now)
    {
        var byKg = l.Mode == "ByKg";
        var converted = byKg ? (int)Math.Ceiling(l.QtyKg!.Value * 1000m / offer.ConversionWeightG) : l.QtyCrabs!.Value;
        var estimatedKg = byKg ? l.QtyKg!.Value : decimal.Round(l.QtyCrabs!.Value * offer.ConversionWeightG / 1000m, 3);
        return new SalesOrderLine
        {
            BatchId = batchId, OfferId = offer.OfferRecordId, SpecId = offer.SpecId, Spec = offer.Spec, OrderMode = l.Mode,
            QtyCrabs = byKg ? null : l.QtyCrabs, QtyKg = byKg ? l.QtyKg : null, ConvertedCrabs = converted,
            PricePerKg = offer.PricePerKg, ConversionWeightG = offer.ConversionWeightG, MinGradeCode = l.MinGrade,
            EstimatedKg = estimatedKg, EstimatedValue = decimal.Round(estimatedKg * offer.PricePerKg, 0, MidpointRounding.AwayFromZero), CreatedAt = now,
        };
    }

    /// <summary>Số con quy đổi đang giữ và đã cọc của Lô, tính chung và theo quy cách.</summary>
    internal async Task<(int Total, Dictionary<long, int> BySpec)> CommittedAsync(long batchId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.SalesOrderLines.AsNoTracking()
            .Where(l => l.BatchId == batchId && db.SalesOrders.Any(o => o.OrderId == l.OrderId && o.OrderType == "PreOrder" &&
                (o.Status == PreorderStatus.Deposited || o.Status == PreorderStatus.Confirmed ||
                 (o.Status == PreorderStatus.PendingDeposit && o.HoldExpiresAt > now))))
            .GroupBy(l => l.SpecId).Select(g => new { g.Key, Crabs = g.Sum(l => l.ConvertedCrabs) }).ToListAsync(ct);
        var released = await (from t in db.DeliveryTranches join tl in db.DeliveryTrancheLines on t.DeliveryRecordId equals tl.TrancheId
            join l in db.SalesOrderLines on tl.LineId equals l.SalesRecordId join o in db.SalesOrders on l.OrderId equals o.OrderId
            where l.BatchId == batchId && t.Status == "Cancelled" && t.ScheduleRefund != null &&
                (o.Status == PreorderStatus.Deposited || o.Status == PreorderStatus.Confirmed)
            group tl by l.SpecId into g select new { Spec = g.Key, Count = g.Sum(x => x.ConvertedCrabs) }).ToDictionaryAsync(x => x.Spec, x => x.Count, ct);
        var totals = rows.ToDictionary(r => r.Key, r => Math.Max(0, r.Crabs - released.GetValueOrDefault(r.Key)));
        return (totals.Values.Sum(), totals);
    }

    /// <summary>BR-055: số con đặt trước được tại thời điểm đặt.</summary>
    internal async Task<int> SellableAsync(Batch batch, CancellationToken ct)
    {
        if (batch.BatchMode != "P" || batch.FundedQuantity is not null) return batch.FundedQuantity ?? batch.SeedQuantity;
        var confirmed = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed").SumAsync(c => (decimal?)c.Amount, ct) ?? 0;
        return BatchExploreService.SellableCrabs(batch, (long)confirmed);
    }

    // ---------- đợt giao (BR-234) ----------
    private static void ValidateTrancheRequests(List<TrancheRequest>? tranches)
    {
        foreach (var t in tranches ?? [])
        {
            BatchService.Validate(t);
            foreach (var tl in t.Lines) BatchService.Validate(tl);
        }
    }

    private static List<TrancheRequest> NormalizeTranches(Batch batch, IReadOnlyList<SalesOrderLine> lines, List<TrancheRequest>? requested, DateTimeOffset now)
        => requested is { Count: > 0 }
            ? requested
            : [new TrancheRequest
            {
                Seq = 1, DueDate = DefaultAppointmentDay(batch, now),
                Lines = lines.Select(l => new TrancheLineRequest { SpecCode = l.Spec.SpecCode, QtyCrabs = l.QtyCrabs, QtyKg = l.QtyKg }).ToList(),
            }];

    private static int TrancheLineConvertedCrabs(SalesOrderLine line, TrancheLineRequest tl)
        => line.OrderMode == "ByKg"
            ? (int)Math.Ceiling(tl.QtyKg!.Value * 1000m / line.ConversionWeightG)
            : tl.QtyCrabs!.Value;

    private static Dictionary<string, int> ConvertedBySpecCode(IReadOnlyList<TrancheRequest> tranches, IReadOnlyList<SalesOrderLine> lines)
    {
        var byCode = lines.ToDictionary(l => l.Spec.SpecCode);
        var totals = lines.ToDictionary(l => l.Spec.SpecCode, _ => 0);
        foreach (var tl in tranches.SelectMany(t => t.Lines))
        {
            var code = tl.SpecCode.Trim().ToUpperInvariant();
            totals[code] += TrancheLineConvertedCrabs(byCode[code], tl);
        }
        return totals;
    }

    private static List<SalesOrderLine> BuildLines(Batch batch, IReadOnlyList<Offer> offers, IReadOnlyList<PreorderLineRequest> requested,
        DateTimeOffset now)
    {
        var lines = new List<SalesOrderLine>();
        foreach (var l in requested)
        {
            var offer = offers.SingleOrDefault(o => o.Spec.SpecCode == l.SpecCode.Trim().ToUpperInvariant())
                        ?? throw new BusinessRuleException("preorder.spec_not_offered", $"Lô không chào giá quy cách {l.SpecCode}.");
            if (l.MinGrade is { } min && GradeRank(min) > offer.Spec.GradeRank)
                throw new BusinessRuleException("preorder.min_grade", "Hạng tối thiểu không được cao hơn hạng của quy cách.");
            lines.Add(NewLine(batch.BatchId, offer, l, now));
        }
        return lines;
    }

    private async Task SaveTranchesAsync(SalesOrder order, IReadOnlyList<SalesOrderLine> lines, IReadOnlyList<TrancheRequest> tranches,
        IReadOnlyDictionary<byte, long>? feesBySeq, DateTimeOffset now, CancellationToken ct)
    {
        db.DeliveryTrancheLines.RemoveRange(await db.DeliveryTrancheLines.Where(l => db.DeliveryTranches.Any(t => t.DeliveryRecordId == l.TrancheId && t.OrderId == order.OrderId)).ToListAsync(ct));
        db.DeliveryTranches.RemoveRange(await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        foreach (var t in tranches.OrderBy(t => t.Seq))
        {
            var fee = feesBySeq is not null && feesBySeq.TryGetValue(t.Seq, out var f) ? (decimal?)f : null;
            var tranche = new DeliveryTranche { OrderId = order.OrderId, Seq = t.Seq, DueDate = t.DueDate, PromisedAt = new DateTimeOffset(t.DueDate.ToDateTime(t.ReceiveTime ?? new TimeOnly(10, 0)), TimeSpan.FromHours(7)), Status = "Planned", DeliveryFee = fee, CreatedAt = now, UpdatedAt = now };
            foreach (var tl in t.Lines)
            {
                var line = lines.Single(l => l.Spec.SpecCode == tl.SpecCode.Trim().ToUpperInvariant());
                var converted = TrancheLineConvertedCrabs(line, tl);
                tranche.Lines.Add(new DeliveryTrancheLine { LineId = line.SalesRecordId, QtyCrabs = tl.QtyCrabs, QtyKg = tl.QtyKg, ConvertedCrabs = converted });
            }
            db.DeliveryTranches.Add(tranche);
        }
        await db.SaveChangesAsync(ct);
    }

    private static DateOnly DeliveryToday(DateTimeOffset now) =>
        DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);

    private static DateOnly DefaultAppointmentDay(Batch batch, DateTimeOffset now)
    {
        var day = DefaultDueDate(batch, now);
        var start = new DateTimeOffset(day.ToDateTime(new TimeOnly(10,0)), TimeSpan.FromHours(7));
        return start <= now ? day.AddDays(1) : day;
    }

    private static DateOnly DefaultDueDate(Batch batch, DateTimeOffset now)
    {
        var today = DeliveryToday(now);
        var receipt = batch.ExpectedReceiptDate ?? today.AddDays(30);
        var planned = receipt.AddDays(batch.HasHolding ? batch.CycleDays : 2);
        return planned < today ? today : planned;
    }

    /// <summary>BR-234: tổng số lượng các đợt của một dòng bằng đúng số lượng của dòng; đơn vị của đợt theo hình thức đặt của dòng.</summary>
    private static void ValidateTranches(IReadOnlyList<TrancheRequest> tranches, IReadOnlyList<SalesOrderLine> lines, Batch batch, DateTimeOffset now)
    {
        if (tranches.Select(t => t.Seq).Distinct().Count() != tranches.Count)
            throw new BusinessRuleException("preorder.tranche_seq", "Thứ tự đợt giao bị trùng.");
        var today = DeliveryToday(now);
        foreach (var t in tranches)
        {
            if (t.DueDate < today)
                throw new BusinessRuleException("preorder.tranche_date", "Ngày giao không được trước hôm nay (giờ Việt Nam).");
            if (t.DueDate < DefaultDueDate(batch, now))
                throw new BusinessRuleException("preorder.tranche_date", "Ngày giao sớm hơn thời điểm lô hoàn tất lưu nuôi hoặc chuẩn bị.");
            if (new DateTimeOffset(t.DueDate.ToDateTime(t.ReceiveTime ?? new TimeOnly(10,0)), TimeSpan.FromHours(7)) <= now)
                throw new BusinessRuleException("preorder.tranche_date", "Giờ nhận hàng đã qua. Hãy chọn một giờ nhận mới.");
            if (t.Lines.Count == 0)
                throw new BusinessRuleException("preorder.tranche_empty", "Mỗi đợt giao phải có ít nhất một dòng.");
        }
        foreach (var line in lines)
        {
            var parts = tranches.SelectMany(t => t.Lines).Where(l => l.SpecCode.Trim().ToUpperInvariant() == line.Spec.SpecCode).ToList();
            if (parts.Any(p => (line.OrderMode == "ByKg") != (p.QtyKg is not null) || (p.QtyKg is null && p.QtyCrabs is null)))
                throw new BusinessRuleException("preorder.tranche_unit", $"Đợt giao của dòng {line.Spec.SpecCode} phải dùng cùng đơn vị với dòng đơn.");
            var ok = line.OrderMode == "ByKg" ? parts.Sum(p => p.QtyKg ?? 0) == line.QtyKg : parts.Sum(p => p.QtyCrabs ?? 0) == line.QtyCrabs;
            if (!ok)
                throw new BusinessRuleException("preorder.tranche_total", $"Tổng các đợt của dòng {line.Spec.SpecCode} phải bằng đúng số lượng của dòng (BR-234).");
        }
        var known = lines.Select(l => l.Spec.SpecCode).ToHashSet();
        if (tranches.SelectMany(t => t.Lines).Any(l => !known.Contains(l.SpecCode.Trim().ToUpperInvariant())))
            throw new BusinessRuleException("preorder.tranche_spec", "Đợt giao có quy cách không thuộc đơn.");
    }

    public async Task<PreorderResponse> SplitTranchesAsync(string orderNo, SplitTranchesRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        ValidateTrancheRequests(req.Tranches);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var order = await OwnOrderAsync(orderNo, ct);
            var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {order.BatchId}")
                .SingleAsync(ct);
            var now = clock.GetUtcNow();
            if (order.OutsideRadius)
                throw new BusinessRuleException("preorder.tranche_locked_outside_radius",
                    "Đơn giao xa đã chốt điều kiện và phụ phí theo từng đợt nên không tự chia lại đợt được.");
            if (order.Status is not (PreorderStatus.PendingDeposit or PreorderStatus.Deposited or PreorderStatus.Confirmed) ||
                (order.Status == PreorderStatus.PendingDeposit && order.HoldExpiresAt <= now) ||
                batch.Status is "Selling" or "ClosingNoStock" or "Settlement" or "Closed")
                throw new BusinessRuleException("preorder.tranche_locked", "Chỉ chia đợt khi đặt hoặc trước khi Lô chuyển Selling (BR-234).");
            if (await db.DeliveryTranches.AnyAsync(t => t.OrderId == order.OrderId && (t.Status != "Planned" || t.ScheduleVersion != null), ct))
                throw new BusinessRuleException("preorder.tranche_locked", "Đã có đợt giao được phân bổ hoặc xuất hàng.");
            var lines = await db.SalesOrderLines.Include(l => l.Spec).Where(l => l.OrderId == order.OrderId).ToListAsync(ct);
            ValidateTranches(req.Tranches, lines, batch, now);
            var newByCode = ConvertedBySpecCode(req.Tranches, lines);
            var newTotal = newByCode.Values.Sum();
            var moment = batch.FundingOpenAt ?? batch.ApprovedAt ?? now;
            var minCrabs = await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, moment, ct);
            if (newTotal < minCrabs)
                throw new BusinessRuleException("preorder.below_minimum", $"Đơn tối thiểu {minCrabs} con quy đổi (BR-087).");

            // BR-089, BR-234: kiểm lại hạn mức toàn Lô và từng quy cách theo tổng số con quy đổi mới của các đợt.
            var committed = await CommittedAsync(batch.BatchId, now, ct);
            var oldTotal = lines.Sum(l => l.ConvertedCrabs);
            var otherTotal = committed.Total - oldTotal;
            var sellable = await SellableAsync(batch, ct);
            if (otherTotal + newTotal > sellable)
                throw new BusinessRuleException("preorder.exceeds_sellable",
                    $"Lô chỉ còn đặt trước được {Math.Max(0, sellable - otherTotal)} con (BR-055, BR-089).");
            var offers = await db.Offers.Include(o => o.Spec).Where(o => o.BatchId == batch.BatchId).ToListAsync(ct);
            foreach (var line in lines)
            {
                var offer = offers.Single(o => o.OfferRecordId == line.OfferId);
                var otherSpec = committed.BySpec.GetValueOrDefault(line.SpecId) - line.ConvertedCrabs;
                var newLine = newByCode[line.Spec.SpecCode];
                if (otherSpec + newLine > offer.OfferedQuantity)
                    throw new BusinessRuleException("preorder.exceeds_offer",
                        $"Quy cách {offer.Spec.Name} chỉ còn {Math.Max(0, offer.OfferedQuantity - otherSpec)} con (BR-089).");
            }

            var before = await TranchesAsync(order.OrderId, ct);
            foreach (var line in lines) line.ConvertedCrabs = newByCode[line.Spec.SpecCode];
            order.UpdatedAt = now;
            await SaveTranchesAsync(order, lines, req.Tranches, null, now, ct);
            await audit.WriteAsync("sales_order", order.OrderId, "split_tranches", before, req.Tranches, ct);
        }, ct, IsolationLevel.Serializable);
        return await GetAsync(orderNo, ct);
    }

    // ---------- huỷ (BR-096, BR-097) ----------
    public async Task<PreorderResponse> CancelAsync(string orderNo, CancelPreorderRequest req, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var order = await OwnOrderAsync(orderNo, ct);
            var now = clock.GetUtcNow();
            var before = order.Status;
            switch (order.Status)
            {
                case PreorderStatus.PendingDeposit:
                    // Chưa cọc thì không mất gì.
                    order.Status = PreorderStatus.Cancelled;
                    order.CancelledAt = now;
                    await CancelPendingPaymentsAsync(order.OrderId, now, ct);
                    break;
                case PreorderStatus.Deposited:
                    // Lô còn gọi vốn: cọc giữ tới khi đóng gọi vốn, rồi xử lý theo việc Lô có mở hay không (BR-097).
                    order.Status = PreorderStatus.CancelRequested;
                    order.CancelRequestedAt = now;
                    break;
                case PreorderStatus.Confirmed:
                    if (await db.Batches.AnyAsync(b => b.BatchId == order.BatchId && b.Status == "ClosingNoStock", ct))
                        throw new BusinessRuleException("preorder.farm_shortage", "Lô hết cua để giao. Trại xử lý huỷ đợt và hoàn phần cọc chưa dùng.");
                    // Đã cọc mà Lô đã mở: mất cọc, cọc thành doanh thu của Lô (BR-096).
                    order.Status = PreorderStatus.Forfeited;
                    order.CancelRequestedAt = order.ForfeitedAt = now;
                    break;
                default:
                    throw new BusinessRuleException("preorder.not_cancellable", "Đơn ở trạng thái này không huỷ được.");
            }
            order.CancelReason = req.Reason?.Trim() ?? "Khách huỷ đơn";
            order.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "cancel", new { status = before }, new { order.Status, order.CancelReason }, ct);
        }, ct);
        return await GetAsync(orderNo, ct);
    }

    private async Task CancelPendingPaymentsAsync(long orderId, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var r in await db.PaymentRequests.Where(r => r.OrderId == orderId && r.Status == "Pending").ToListAsync(ct))
        {
            r.Status = "Cancelled";
            r.UpdatedAt = now;
        }
    }

    // ---------- đọc ----------
    public async Task<PreorderResponse> GetAsync(string orderNo, CancellationToken ct)
    {
        var order = await db.SalesOrders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNo == orderNo && o.OrderType == "PreOrder", ct)
                    ?? throw new NotFoundException("preorder.not_found", "Không tìm thấy đơn đặt trước.");
        await RequireViewerAsync(order, ct);
        return await ResponseAsync(order, ct);
    }

    public async Task<PagedResult<PreorderResponse>> MineAsync(PageQuery paging, CancellationToken ct)
    {
        var userId = me.UserId;
        var page = await db.SalesOrders.AsNoTracking().Where(o => o.CustomerId == userId && o.OrderType == "PreOrder")
            .OrderByDescending(o => o.PlacedAt).ToPagedAsync(paging, ct);
        var items = new List<PreorderResponse>();
        foreach (var o in page.Items) items.Add(await ResponseAsync(o, ct));
        return new(items, page.Page, page.PageSize, page.Total);
    }

    /// <summary>Người nuôi xem các đơn đặt trước của Lô mình vận hành.</summary>
    public async Task<PagedResult<PreorderResponse>> ForOperatorAsync(string? batchCode, PageQuery paging, CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        var page = await db.SalesOrders.AsNoTracking()
            .Where(o => o.OrderType == "PreOrder" && o.Batch.OperatorId == operatorId && (batchCode == null || o.Batch.BatchCode == batchCode))
            .OrderByDescending(o => o.PlacedAt).ToPagedAsync(paging, ct);
        var items = new List<PreorderResponse>();
        foreach (var o in page.Items) items.Add(await ResponseAsync(o, ct));
        return new(items, page.Page, page.PageSize, page.Total);
    }

    public async Task<AvailabilityResponse> AvailabilityAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode && b.ApprovedAt != null, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        var now = clock.GetUtcNow();
        var committed = await CommittedAsync(batch.BatchId, now, ct);
        var sellable = await SellableAsync(batch, ct);
        var offers = await db.Offers.AsNoTracking().Include(o => o.Spec).Where(o => o.BatchId == batch.BatchId)
            .OrderBy(o => o.Spec.SizeRank).ThenByDescending(o => o.Spec.GradeRank).ToListAsync(ct);
        var moment = batch.FundingOpenAt ?? batch.ApprovedAt ?? now;
        return new AvailabilityResponse(batch.BatchCode, AcceptsPreorders(batch, now), sellable, committed.Total, Math.Max(0, sellable - committed.Total),
            offers.Select(o =>
            {
                var used = committed.BySpec.GetValueOrDefault(o.SpecId);
                return new SpecAvailability(o.Spec.SpecCode, o.Spec.Name, (long)o.PricePerKg, o.ConversionWeightG, o.OfferedQuantity, used,
                    Math.Max(0, Math.Min(o.OfferedQuantity - used, sellable - committed.Total)));
            }).ToList(),
            await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, moment, ct), await parameters.GetAsync(ParamKeys.DepositRatePct, moment, ct),
            await parameters.GetIntAsync(ParamKeys.OrderHoldMinutes, moment, ct), DefaultDueDate(batch, now));
    }

    /// <summary>Mã VietQR cọc còn hiệu lực của đơn; hết hạn thì không cấp mã mới vì đơn đã hết giữ.</summary>
    public async Task<DepositPaymentResponse?> DepositAsync(SalesOrder order, CancellationToken ct)
    {
        var request = await db.PaymentRequests.AsNoTracking().Where(r => r.OrderId == order.OrderId && r.Purpose == PaymentPurposes.PreOrderDeposit)
            .OrderByDescending(r => r.PaymentRecordId).FirstOrDefaultAsync(ct);
        if (request is null) return null;
        var account = await db.BatchAccounts.AsNoTracking().SingleAsync(a => a.BatchRecordId == request.BatchAccountId, ct);
        var described = await payments.DescribeAsync(request, account, "", ct);
        return new DepositPaymentResponse(request.PaymentRecordId, request.ReferenceCode, (long)request.Amount, described.QrContent ?? "",
            request.ExpiresAt, account.ProviderAccountNo, described.Status);
    }

    private async Task<SalesOrder> OwnOrderAsync(string orderNo, CancellationToken ct)
    {
        var order = await db.SalesOrders.SingleOrDefaultAsync(o => o.OrderNo == orderNo && o.OrderType == "PreOrder", ct)
                    ?? throw new NotFoundException("preorder.not_found", "Không tìm thấy đơn đặt trước.");
        if (order.CustomerId != me.UserId)
            throw new ForbiddenException("preorder.not_owner", "Đơn này không phải của bạn.");
        return order;
    }

    private async Task RequireViewerAsync(SalesOrder order, CancellationToken ct)
    {
        if (order.CustomerId == me.UserId || me.IsInRole(Roles.PlatformAdmin)) return;
        if (me.OperatorId is { } op && await db.Batches.AnyAsync(b => b.BatchId == order.BatchId && b.OperatorId == op, ct)) return;
        throw new ForbiddenException("preorder.not_owner", "Bạn không xem được đơn này.");
    }

    internal async Task<IReadOnlyList<TrancheResponse>> TranchesAsync(long orderId, CancellationToken ct)
    {
        var specs = await db.SalesOrderLines.AsNoTracking().Where(l => l.OrderId == orderId)
            .Select(l => new { LineId = l.SalesRecordId, l.Spec.SpecCode }).ToDictionaryAsync(l => l.LineId, l => l.SpecCode, ct);
        return (await db.DeliveryTranches.AsNoTracking().Include(t => t.Lines).Where(t => t.OrderId == orderId).OrderBy(t => t.Seq).ToListAsync(ct))
            .Select(t => new TrancheResponse(t.DeliveryRecordId, t.Seq, t.DueDate, t.Status,
                t.Lines.Select(l => new TrancheLineResponse(specs.GetValueOrDefault(l.LineId, ""), l.QtyCrabs, l.QtyKg, l.ConvertedCrabs)).ToList(),
                t.DeliveryFee is { } df ? (long)df : null, t.PromisedAt, t.ProposedAt, t.ScheduleReason, t.ScheduleVersion, (long?)t.ScheduleRefund))
            .ToList();
    }

    private async Task<PreorderResponse> ResponseAsync(SalesOrder o, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == o.BatchId, ct);
        var lines = await db.SalesOrderLines.AsNoTracking().Include(l => l.Spec).Where(l => l.OrderId == o.OrderId).OrderBy(l => l.SalesRecordId)
            .Select(l => new PreorderLineResponse(l.SalesRecordId, l.Spec.SpecCode, l.Spec.Name, l.OrderMode, l.QtyCrabs, l.QtyKg, l.ConvertedCrabs,
                (long)l.PricePerKg, l.ConversionWeightG, l.MinGradeCode, l.EstimatedKg, (long)l.EstimatedValue)).ToListAsync(ct);
        var deposit = o.Status == PreorderStatus.PendingDeposit ? await DepositAsync(o, ct) : null;
        return new PreorderResponse(o.OrderNo, batch.BatchCode, batch.BatchMode, o.Status, (long)(o.EstimatedValue ?? o.TotalAmount), o.DepositRatePct ?? 0,
            (long)(o.DepositAmount ?? 0), lines.Sum(l => l.ConvertedCrabs), o.PlacedAt, o.HoldExpiresAt, o.DepositedAt, o.ConfirmedAt,
            o.ShippingAddress, o.DeliveryDistanceKm, lines, await TranchesAsync(o.OrderId, ct), deposit, o.CancelReason,
            o.OutsideRadius, o.DeliveryTerms, o.DeliveryFeeTotal is { } dft ? (long)dft : null, o.RecipientName, o.RecipientPhone, o.BackupRecipientPhone,
            o.DeliveryBasisJson == null ? null : JsonSerializer.Deserialize<DeliveryBasis>(o.DeliveryBasisJson), DefaultDueDate(batch, clock.GetUtcNow()));
    }
}
