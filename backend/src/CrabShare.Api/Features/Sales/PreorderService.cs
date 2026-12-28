using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Grading;

using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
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
    PlatformParameters parameters, PaymentRequestService payments, SalesLedger salesLedger, RefundService refunds, AllocationService allocations)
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
            if (batch.BatchMode == "X") throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            if (!AcceptsPreorders(batch, now))
                throw new BusinessRuleException("preorder.not_open", batch.BatchMode == "P"
                    ? "Lô chỉ nhận bao tiêu khi đang gọi vốn. Lô đã mở thì bạn mua ở mục mua sỉ sau thu hoạch."
                    : "Lô T và A không còn nhận đặt trước cũ. Khách chỉ mua hàng có sẵn sau thu hoạch hoặc theo hợp đồng thu mua.");
            if (await parties.IsExecutorOrRelatedAsync(batch.BatchId, partyId, ct))
                throw new ForbiddenException("preorder.related_party", "Người nuôi của Lô và bên liên quan không được đặt trước Lô của mình (BR-094).");
            if (!await CanOfftakeAsync(batch, userId, ct))
                throw new ForbiddenException("preorder.investor_only", "Chỉ nhà đầu tư đã góp vốn vào Lô này mới được đặt mua bao tiêu.");

            var site = await DeliverySiteAsync(req.DeliverySiteId, partyId, ct);
            var area = await DeliveryAreaAsync(batch, site, ct);
            ValidateDeliveryDestination(area);
            var distance = area.DistanceKm!.Value;
            // Trong bán kính nhưng xa hơn 50 km: khách phải xác nhận cam kết giao xa, không có phụ phí giao (quyết định 05/12/2026).
            var longDistance = area.LongDistance;
            if (longDistance && !req.AcceptFreshnessRisk)
                throw new BusinessRuleException("preorder.freshness_risk_not_accepted",
                    $"Điểm nhận cách điểm xuất hàng {distance:0.#} km. Bạn cần xác nhận cam kết giao xa trước khi đặt.");

            var offers = await db.Offers.Include(o => o.Spec).Where(o => o.BatchId == batch.BatchId).ToListAsync(ct);
            var lines = BuildLines(batch, offers, req.Lines, now);
            var tranches = NormalizeTranches(batch, lines, req.Tranches, now);
            ValidateTranches(tranches, lines, batch, now);

            var convertedByCode = ConvertedBySpecCode(tranches, lines);
            foreach (var line in lines) line.ConvertedCrabs = convertedByCode[line.Spec.SpecCode];

            var converted = lines.Sum(l => l.ConvertedCrabs);
            var moment = batch.FundingOpenAt ?? batch.ApprovedAt ?? now;
            var minCrabs = await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, moment, ct);

            // BR-089: không bán vượt, tính chung và theo từng quy cách (dòng theo kg cộng số con quy đổi làm tròn lên của từng đợt).
            var committed = await CommittedAsync(batch.BatchId, now, ct);
            var sellable = await SellableAsync(batch, ct);
            var maxPct = await MaxOfftakePctAsync(batch, moment, ct);
            var limit = OfftakeLimit(batch, sellable, maxPct);
            var minimum = await MinimumOrderAsync(batch, offers, committed, sellable, maxPct, minCrabs, now, ct);
            if (converted < minimum)
                throw new BusinessRuleException("preorder.below_minimum", minimum < minCrabs
                    ? $"Lô chỉ còn {minimum} con, bạn cần mua hết phần còn lại."
                    : $"Đơn tối thiểu {minimum} con quy đổi (BR-087).");
            if (committed.Total + converted > limit)
                throw ExceedsSellable(batch, limit - committed.Total, maxPct);
            foreach (var line in lines)
            {
                var offer = offers.Single(o => o.OfferRecordId == line.OfferId);
                var used = committed.BySpec.GetValueOrDefault(line.SpecId);
                var offered = Cap(offer.OfferedQuantity, maxPct);
                if (used + line.ConvertedCrabs > offered)
                    throw new BusinessRuleException("preorder.exceeds_offer",
                        $"Quy cách {offer.Spec.Name} chỉ còn đặt được {Math.Max(0, offered - used)} con.");
            }

            var estimated = lines.Sum(l => l.EstimatedValue);
            var rate = await parameters.GetAsync(ParamKeys.DepositRatePct, moment, ct);
            var deposit = (long)decimal.Round(estimated * rate / 100m, 0, MidpointRounding.AwayFromZero);
            var holdMinutes = await parameters.GetIntAsync(ParamKeys.OrderHoldMinutes, moment, ct);
            var hold = now.AddMinutes(holdMinutes);
            var closesAt = batch.BatchMode == "P" ? null : batch.PreorderDeadline;
            if (closesAt is { } close && close < hold) hold = close;

            var recipientName = (req.RecipientName ?? site.ContactName ?? site.Name).Trim();
            if (recipientName.Length == 0)
                throw new BusinessRuleException("preorder.recipient", "Vui lòng điền tên người nhận.");
            var phone = DeliveryPhone(req.RecipientPhone ?? site.ContactPhone);
            var backup = string.IsNullOrWhiteSpace(req.BackupRecipientPhone) ? null : DeliveryPhone(req.BackupRecipientPhone);
            var basis = new DeliveryBasis(area.DispatchSiteName, area.DispatchAddress, area.DispatchLatitude, area.DispatchLongitude,
                site.FullAddress, site.Latitude!.Value, site.Longitude!.Value, area.ExactDistanceKm ?? distance,
                longDistance ? "LongDistanceCommitment" : "Standard", FarTrancheMinVnd: 0, LocalRemainderOrder: false);
            var order = new SalesOrder
            {
                OrderNo = OrderNumber.New(), CustomerId = userId, CustomerPartyId = partyId, BatchId = batch.BatchId, OrderType = "PreOrder",
                Status = PreorderStatus.PendingDeposit, TotalAmount = estimated, EstimatedValue = estimated, DepositAmount = deposit,
                DepositRatePct = rate, HoldExpiresAt = hold, DeliverySiteId = site.PartyRecordId, DeliveryDistanceKm = distance,
                RecipientName = recipientName, RecipientPhone = phone, BackupRecipientPhone = backup, DeliveryBasisJson = JsonSerializer.Serialize(basis),
                ShippingAddress = site.FullAddress, OutsideRadius = longDistance,
                DeliveryTerms = longDistance ? LongDistanceCommitment : null,
                PlacedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.SalesOrders.Add(order);
            if (req.CustomerType is { Length: > 0 }) customer.CustomerType = req.CustomerType;
            await db.SaveChangesAsync(ct);
            foreach (var line in lines) line.OrderId = order.OrderId;
            db.SalesOrderLines.AddRange(lines);
            await db.SaveChangesAsync(ct);
            await SaveTranchesAsync(order, lines, tranches, now, ct);

            var account = await db.BatchAccounts.SingleOrDefaultAsync(a => a.BatchId == batch.BatchId && a.Status == "Open", ct)
                          ?? throw new BusinessRuleException("preorder.batch_account_unavailable", "Lô chưa có tài khoản để nhận cọc.");
            if (deposit > 0)
                await payments.CreateAsync(PaymentPurposes.PreOrderDeposit, deposit, account.BatchRecordId, account.ProviderAccountNo, hold,
                    PaymentTarget.ForOrder(order), order.OrderNo, ct);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "preorder", null, new
            {
                order.OrderNo, batch.BatchCode, estimatedValue = estimated, deposit, rate, convertedCrabs = converted, hold,
                distanceKm = distance, longDistanceCommitment = longDistance ? LongDistanceCommitment : null,
                lines = lines.Select(l => new { l.SpecId, l.OrderMode, l.QtyCrabs, l.QtyKg, l.ConvertedCrabs, price = (long)l.PricePerKg }),
            }, ct);
            return order.OrderNo;
        }, ct, IsolationLevel.Serializable);
        return await GetAsync(orderNo, ct);
    }

    /// <summary>Chỉ lô P đang gọi vốn và nhà đầu tư có khoản góp đã xác nhận ở chính Lô đó mới được bao tiêu. Đã đóng đặt trước cũ trên T/A.</summary>
    private async Task<bool> CanOfftakeAsync(Batch batch, long userId, CancellationToken ct)
        => batch.BatchMode == "P" &&
           await db.Contributions.AnyAsync(c => c.BatchId == batch.BatchId && c.InvestorId == userId && c.Status == "Confirmed", ct);

    internal static string DeliveryPhone(string? input)
    {
        var value = Regex.Replace(input ?? "", @"[ ().-]", "");
        if (!Regex.IsMatch(value, @"^(?:0|\+84)[1-9][0-9]{8,9}$"))
            throw new BusinessRuleException("preorder.recipient_phone", "Vui lòng nhập số điện thoại liên hệ khi giao hợp lệ.");
        return value;
    }

    internal static bool AcceptsPreorders(Batch b, DateTimeOffset now)
        => Delivery.SellingPolicy.IsOfftakeOpen(b, now);

    private static int GradeRank(string grade) => GradeLabels.GradeRank(grade);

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

    /// <summary>BR-055: số con đặt trước được tại thời điểm đặt (khi đang nuôi trừ đi số con đã chết không thả bù).</summary>
    internal async Task<int> SellableAsync(Batch batch, CancellationToken ct)
    {
        if (batch.BatchMode == "P" && batch.FundedQuantity is { } funded)
        {
            // Cua thất thoát cũng không còn để bán; không tính vào tỷ lệ chết.
            var dead = await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId && (c.InventoryStatus == "Dead" || c.InventoryStatus == "Lost"), ct);
            var restocked = await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.Reason == "Restock", ct);
            return Math.Max(0, funded - Math.Max(0, dead - restocked));
        }
        if (batch.BatchMode != "P") return batch.FundedQuantity ?? batch.SeedQuantity;
        var confirmed = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed").SumAsync(c => (decimal?)c.Amount, ct) ?? 0;
        return BatchExploreService.SellableCrabs(batch, (long)confirmed);
    }

    /// <summary>Trần bao tiêu của Lô gọi vốn (%), đọc theo lúc mở gọi vốn. Lô T và A không có trần.</summary>
    private async Task<decimal> MaxOfftakePctAsync(Batch batch, DateTimeOffset moment, CancellationToken ct)
        => batch.BatchMode == "P" ? await parameters.GetOrDefaultAsync(ParamKeys.MaxOfftakePct, 50m, moment, ct) : 100m;

    private static int Cap(int crabs, decimal maxPct) => (int)Math.Floor(crabs * maxPct / 100m);

    /// <summary>Số con nhận bao tiêu tối đa của cả Lô, tính trên số con có vốn; phần còn lại bù cho cua chết và lệch khoảng cân.</summary>
    private static int OfftakeLimit(Batch batch, int sellable, decimal maxPct) => Math.Min(sellable, Cap(batch.FundedQuantity ?? sellable, maxPct));

    private static BusinessRuleException ExceedsSellable(Batch batch, int left, decimal maxPct) => new("preorder.exceeds_sellable",
        batch.BatchMode == "P"
            ? $"Lô chỉ còn nhận bao tiêu {Math.Max(0, left)} con. Tổng bao tiêu tối đa {maxPct:0.##}% số con có vốn, phần còn lại bù cho cua chết và lệch khoảng cân."
            : $"Lô chỉ còn đặt trước được {Math.Max(0, left)} con.");

    /// <summary>
    /// Số con tối thiểu của một đơn lúc này. Lô chỉ còn ít hơn mức tối thiểu và không thể có thêm (không chờ thêm vốn, không có đơn
    /// đang giữ chỗ có thể nhả ra) thì cho mua, nhưng phải mua hết phần lẻ đó để không còn con nào kẹt lại.
    /// </summary>
    private async Task<int> MinimumOrderAsync(Batch batch, IReadOnlyCollection<Offer> offers, (int Total, Dictionary<long, int> BySpec) committed,
        int sellable, decimal maxPct, int minCrabs, DateTimeOffset now, CancellationToken ct)
    {
        var offered = offers.Sum(o => Math.Max(0, Cap(o.OfferedQuantity, maxPct) - committed.BySpec.GetValueOrDefault(o.SpecId)));
        var remaining = Math.Min(Math.Max(0, OfftakeLimit(batch, sellable, maxPct) - committed.Total), offered);
        if (remaining <= 0 || remaining >= minCrabs) return minCrabs;
        var most = OfftakeLimit(batch, batch.BatchMode == "P" && batch.FundedQuantity is null ? Math.Max(sellable, batch.SeedQuantity) : sellable, maxPct);
        if (Math.Min(most - committed.Total, offered) > remaining) return minCrabs;
        var held = await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId && o.OrderType == "PreOrder" &&
            o.Status == PreorderStatus.PendingDeposit && o.HoldExpiresAt > now, ct);
        return held ? minCrabs : remaining;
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
        DateTimeOffset now, CancellationToken ct)
    {
        db.DeliveryTrancheLines.RemoveRange(await db.DeliveryTrancheLines.Where(l => db.DeliveryTranches.Any(t => t.DeliveryRecordId == l.TrancheId && t.OrderId == order.OrderId)).ToListAsync(ct));
        db.DeliveryTranches.RemoveRange(await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        foreach (var t in tranches.OrderBy(t => t.Seq))
        {
            var tranche = new DeliveryTranche { OrderId = order.OrderId, Seq = t.Seq, DueDate = t.DueDate, PromisedAt = new DateTimeOffset(t.DueDate.ToDateTime(t.ReceiveTime ?? new TimeOnly(10, 0)), TimeSpan.FromHours(7)), Status = "Planned", CreatedAt = now, UpdatedAt = now };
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
        var planned = receipt.AddDays(batch.HasHolding ? batch.CycleDays + 2 : 2);
        return planned < today ? today : planned;
    }

    private static DateOnly MinimumDueDate(Batch batch, DateTimeOffset now)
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
            if (t.DueDate < MinimumDueDate(batch, now))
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
            // Đơn cũ đã chốt phụ phí theo từng đợt thì giữ nguyên các đợt; đơn mới không còn phụ phí.
            if (order.DeliveryFeeTotal > 0)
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
            // Đơn mua hết phần lẻ cuối Lô vốn đã dưới mức tối thiểu: chia lại đợt thì chỉ cần không giảm số con.
            var oldTotal = lines.Sum(l => l.ConvertedCrabs);
            if (newTotal < Math.Min(minCrabs, oldTotal))
                throw new BusinessRuleException("preorder.below_minimum", $"Đơn tối thiểu {Math.Min(minCrabs, oldTotal)} con quy đổi (BR-087).");

            // BR-089, BR-234: kiểm lại hạn mức toàn Lô và từng quy cách theo tổng số con quy đổi mới của các đợt.
            var committed = await CommittedAsync(batch.BatchId, now, ct);
            var otherTotal = committed.Total - oldTotal;
            var sellable = await SellableAsync(batch, ct);
            // Trần bao tiêu chỉ chặn khi chia lại làm tăng số con: đơn đặt trước khi có trần vẫn chia lại được.
            var maxPct = await MaxOfftakePctAsync(batch, moment, ct);
            var limit = newTotal > oldTotal ? OfftakeLimit(batch, sellable, maxPct) : sellable;
            if (otherTotal + newTotal > limit)
                throw ExceedsSellable(batch, limit - otherTotal, maxPct);
            var offers = await db.Offers.Include(o => o.Spec).Where(o => o.BatchId == batch.BatchId).ToListAsync(ct);
            foreach (var line in lines)
            {
                var offer = offers.Single(o => o.OfferRecordId == line.OfferId);
                var otherSpec = committed.BySpec.GetValueOrDefault(line.SpecId) - line.ConvertedCrabs;
                var newLine = newByCode[line.Spec.SpecCode];
                var offered = newLine > line.ConvertedCrabs ? Cap(offer.OfferedQuantity, maxPct) : offer.OfferedQuantity;
                if (otherSpec + newLine > offered)
                    throw new BusinessRuleException("preorder.exceeds_offer",
                        $"Quy cách {offer.Spec.Name} chỉ còn đặt được {Math.Max(0, offered - otherSpec)} con.");
            }

            var before = await TranchesAsync(order.OrderId, ct);
            foreach (var line in lines) line.ConvertedCrabs = newByCode[line.Spec.SpecCode];
            order.UpdatedAt = now;
            await SaveTranchesAsync(order, lines, req.Tranches, now, ct);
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
                    await allocations.ReleaseOrderAsync(order.OrderId, "Khách huỷ đơn trước khi cọc", ct);
                    break;
                case PreorderStatus.Deposited:
                    // Lô chưa mở: hoàn đủ tiền cọc (quyết định 19/12/2026, thay cách giữ cọc tới khi đóng gọi vốn của BR-097).
                    var closesAt = await RatioCancellationClosesAtAsync(order, ct);
                    if (closesAt <= now)
                        throw new BusinessRuleException("preorder.cancellation_closed",
                            "Đã hết hạn huỷ đơn. Lô sắp đóng gọi vốn và cần đơn của bạn để đủ tỷ lệ đặt trước tối thiểu.");
                    var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
                    await refunds.CreateRefundAsync(account.BatchRecordId, order.DepositAmount!.Value, null, order.OrderId,
                        $"Hoàn cọc đơn {order.OrderNo}: khách huỷ trước khi Lô mở", now, ct);
                    order.Status = PreorderStatus.Refunded;
                    order.CancelRequestedAt = order.CancelledAt = order.RefundedAt = now;
                    break;
                case PreorderStatus.Confirmed:
                    if (await db.Batches.AnyAsync(b => b.BatchId == order.BatchId && b.Status == "ClosingNoStock", ct))
                        throw new BusinessRuleException("preorder.farm_shortage", "Lô hết cua để giao. Trại xử lý huỷ đợt và hoàn phần cọc chưa dùng.");
                    await Delivery.DeliveryLateness.RequireNotLateAsync(db, parameters, order, null, now, ct);
                    // Chính trại đang xin không giao: để Quản trị viên quyết trước, không thu cọc của khách trong lúc chờ.
                    if (await db.DeliveryTranches.AnyAsync(t => t.OrderId == order.OrderId && t.CancelRequestedAt != null && (t.Status == "Planned" || t.Status == "Allocated"), ct))
                        throw new ConflictException("delivery.farm_cancel_pending",
                            "Trại đang xin huỷ đợt giao và chờ Quản trị viên duyệt. Nếu được duyệt, bạn nhận lại đủ cọc của đợt. Bạn chưa cần huỷ đơn.");
                    var cutoff = await CancellationClosesAtAsync(order.OrderId, ct);
                    if (cutoff.HasValue && clock.GetUtcNow() >= cutoff.Value)
                        throw new BusinessRuleException("preorder.cancellation_closed", "Đã hết hạn huỷ đơn. Bạn chỉ được huỷ khi còn hơn 12 giờ trước chuyến xuất sớm nhất.");
                    // Đã cọc mà Lô đã mở: mất cọc, cọc thành doanh thu của Lô (BR-096).
                    await salesLedger.ForfeitAsync(order, req.Reason?.Trim() ?? "Khách huỷ đơn", now, ct);
                    order.CancelRequestedAt = now;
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

    private static readonly TimeSpan BuyerCancellationNotice = TimeSpan.FromHours(12);

    private async Task<DateTimeOffset?> CancellationClosesAtAsync(long orderId, CancellationToken ct)
    {
        var firstDeparture = await db.Shipments.Where(s => s.OrderId == orderId && s.Status == "Scheduled")
            .MinAsync(s => (DateTimeOffset?)s.ScheduledAt, ct);
        return firstDeparture - BuyerCancellationNotice;
    }

    /// <summary>
    /// Lô đặt tỷ lệ đặt trước tối thiểu: trong 12 giờ cuối trước khi đóng gọi vốn, không huỷ được đơn mà thiếu nó Lô tụt dưới tỷ lệ,
    /// vì không còn kịp có đơn khác bù vào và cả Lô sẽ bị huỷ. Trả null khi huỷ đơn không ảnh hưởng tới việc mở Lô.
    /// </summary>
    private async Task<DateTimeOffset?> RatioCancellationClosesAtAsync(SalesOrder order, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == order.BatchId, ct);
        if (batch is not { Status: "Funding", FundingDeadline: { } deadline }) return null;
        var minRatio = batch.MinPreorderRatioPct ?? await parameters.GetAsync(ParamKeys.MinPreorderRatioPct, batch.FundingOpenAt, ct);
        if (minRatio <= 0) return null;
        var funded = await SellableAsync(batch, ct);
        if (funded <= 0) return null;
        var deposited = await db.SalesOrderLines.Where(l => l.BatchId == batch.BatchId && db.SalesOrders.Any(o => o.OrderId == l.OrderId &&
                o.OrderType == "PreOrder" && (o.Status == PreorderStatus.Deposited || o.Status == PreorderStatus.Confirmed)))
            .GroupBy(l => l.OrderId == order.OrderId).Select(g => new { Mine = g.Key, Crabs = g.Sum(l => l.ConvertedCrabs) }).ToListAsync(ct);
        var total = deposited.Sum(d => d.Crabs);
        var others = deposited.Where(d => !d.Mine).Sum(d => d.Crabs);
        return total * 100m / funded >= minRatio && others * 100m / funded < minRatio ? deadline - BuyerCancellationNotice : null;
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
    private IQueryable<SalesOrder> CustomerOrders() => db.SalesOrders.AsNoTracking()
        .Where(o => o.OrderType == "PreOrder" || (o.OrderType == "InvoicedSale" &&
            o.SaleReason == "ForfeitResale" && o.DeliverySiteId != null));
    public async Task<PreorderResponse> GetAsync(string orderNo, CancellationToken ct)
    {
        var order = await CustomerOrders().SingleOrDefaultAsync(o => o.OrderNo == orderNo, ct)
                    ?? throw new NotFoundException("preorder.not_found", "Không tìm thấy đơn đặt trước.");
        await RequireViewerAsync(order, ct);
        return await ResponseAsync(order, ct, includeCancellation: true);
    }

    private static readonly string[] OpenStatuses =
        ["PendingPayment", "Paid", PreorderStatus.PendingDeposit, PreorderStatus.Deposited, PreorderStatus.Confirmed, "Delivering", "Delivered", PreorderStatus.CancelRequested];
    private static readonly string[] HoldingStatuses = [PreorderStatus.Deposited, PreorderStatus.Confirmed, "Delivering"];

    public async Task<CustomerOrderPage> MineAsync(CustomerOrderQuery filter, PageQuery paging, CancellationToken ct)
    {
        var userId = me.UserId;
        var now = clock.GetUtcNow();
        var kind = filter.Kind;
        var scope = CustomerOrders()
            .Where(o => o.CustomerId == userId && (kind == null || (kind == "Offtake") == (o.OrderType == "PreOrder" && o.SaleReason != Wholesale.SaleReason)));
        if (!string.IsNullOrWhiteSpace(filter.BatchCode)) scope = scope.Where(o => o.Batch.BatchCode == filter.BatchCode);
        // Đơn đã mất cọc nhưng còn nợ tiền hàng vẫn là đơn phải xử lý; gói mua trực tiếp hết giờ giữ chỗ thì không.
        var debts = SalesLedger.UnpaidDebts(db);
        var open = scope.Where(o => debts.Any(a => a.OrderId == o.OrderId)
            || (OpenStatuses.Contains(o.Status) && !(o.OrderType == "InvoicedSale" && o.Status == "PendingPayment" && o.HoldExpiresAt <= now)));
        var openCount = await open.CountAsync(ct);
        var closedCount = await scope.CountAsync(ct) - openCount;

        var query = filter.State switch
        {
            "Open" => open,
            "Closed" => scope.Where(o => !open.Any(x => x.OrderId == o.OrderId)),
            _ => scope,
        };
        foreach (var (word, code) in filter.Words())
        {
            var lots = db.Batches.Matching(word);
            query = query.Where(o => o.OrderNo.Contains(code) || lots.Any(b => b.BatchId == o.BatchId));
        }
        var page = await query.InDays(filter, o => o.PlacedAt).OrderByDescending(o => o.PlacedAt).ThenByDescending(o => o.OrderId).ToPagedAsync(paging, ct);
        return new CustomerOrderPage(await ResponsesAsync(page.Items, ct), page.Page, page.PageSize, page.Total, openCount, closedCount);
    }

    /// <summary>Người nuôi xem các đơn đặt trước của Lô mình vận hành.</summary>
    public async Task<OperatorOrderPage> ForOperatorAsync(OperatorOrderQuery filter, PageQuery paging, CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        var scope = db.SalesOrders.AsNoTracking().Where(o => o.OrderType == "PreOrder" && o.Batch.OperatorId == operatorId);
        if (!string.IsNullOrWhiteSpace(filter.BatchCode)) scope = scope.Where(o => o.Batch.BatchCode == filter.BatchCode);
        var query = scope;
        if (!string.IsNullOrWhiteSpace(filter.Status)) query = query.Where(o => o.Status == filter.Status);
        foreach (var (word, code) in filter.Words())
        {
            var lots = db.Batches.Matching(word);
            query = query.Where(o => o.OrderNo.Contains(code) || o.RecipientPhone.Contains(code) || lots.Any(b => b.BatchId == o.BatchId)
                || EF.Functions.Collate(o.RecipientName, PagingExtensions.NoAccent).Contains(word));
        }
        var page = await query.InDays(filter, o => o.PlacedAt).OrderByDescending(o => o.PlacedAt).ThenByDescending(o => o.OrderId).ToPagedAsync(paging, ct);

        var holding = scope.Where(o => HoldingStatuses.Contains(o.Status));
        var totals = await holding.GroupBy(_ => 1).Select(g => new { Count = g.Count(), Value = g.Sum(o => o.EstimatedValue ?? o.TotalAmount) }).SingleOrDefaultAsync(ct);
        var crabs = await db.SalesOrderLines.Where(l => holding.Any(o => o.OrderId == l.OrderId)).SumAsync(l => (int?)l.ConvertedCrabs, ct) ?? 0;
        return new OperatorOrderPage(await ResponsesAsync(page.Items, ct), page.Page, page.PageSize, page.Total,
            new OperatorOrderSummary(await scope.CountAsync(ct), totals?.Count ?? 0, crabs, (long)(totals?.Value ?? 0)));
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
        var maxPct = await MaxOfftakePctAsync(batch, moment, ct);
        var specCaps = offers.Select(o =>
        {
            var used = committed.BySpec.GetValueOrDefault(o.SpecId);
            return (Offer: o, Used: used, Left: Math.Max(0, Cap(o.OfferedQuantity, maxPct) - used));
        }).ToList();
        var sizeRules = await SpecWeightLabels.LoadSizeRulesAsync(db, batch.GradeRuleSetId, batch.CrabType, ct);
        var batchRemaining = Math.Min(Math.Max(0, OfftakeLimit(batch, sellable, maxPct) - committed.Total), specCaps.Sum(x => x.Left));
        return new AvailabilityResponse(batch.BatchCode, AcceptsPreorders(batch, now), sellable, committed.Total, batchRemaining,
            specCaps.Select(x => new SpecAvailability(x.Offer.Spec.SpecCode,
                SpecWeightLabels.FormatRange(x.Offer.Spec.SizeCode, sizeRules.GetValueOrDefault(x.Offer.Spec.SizeCode), x.Offer.Spec.Name),
                (long)x.Offer.PricePerKg, x.Offer.ConversionWeightG,
                x.Offer.OfferedQuantity, x.Used, Math.Max(0, Math.Min(x.Left, batchRemaining)))).ToList(),
            await MinimumOrderAsync(batch, offers, committed, sellable, maxPct, await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, moment, ct), now, ct),
            await parameters.GetAsync(ParamKeys.DepositRatePct, moment, ct),
            await parameters.GetIntAsync(ParamKeys.OrderHoldMinutes, moment, ct), DefaultDueDate(batch, now), 0, false, maxPct);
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

    internal async Task<IReadOnlyList<TrancheResponse>> TranchesAsync(long orderId, CancellationToken ct) => (await TranchesAsync([orderId], ct))[orderId].ToList();

    private async Task<ILookup<long, TrancheResponse>> TranchesAsync(IReadOnlyCollection<long> orderIds, CancellationToken ct)
    {
        var specs = await db.SalesOrderLines.AsNoTracking().Where(l => orderIds.Contains(l.OrderId))
            .Select(l => new { LineId = l.SalesRecordId, SpecCode = Wholesale.LineCode(l.Spec.SpecCode, l.MinGradeCode) }).ToDictionaryAsync(l => l.LineId, l => l.SpecCode, ct);
        var now = clock.GetUtcNow();
        var late = await Delivery.DeliveryLateness.ForOrdersAsync(db, parameters, orderIds, now, ct);
        return (await db.DeliveryTranches.AsNoTracking().Include(t => t.Lines).Where(t => orderIds.Contains(t.OrderId)).OrderBy(t => t.Seq).ToListAsync(ct))
            .ToLookup(t => t.OrderId, t => new TrancheResponse(t.DeliveryRecordId, t.Seq, t.DueDate, t.Status,
                t.Lines.Select(l => new TrancheLineResponse(specs.GetValueOrDefault(l.LineId, ""), l.QtyCrabs, l.QtyKg, l.ConvertedCrabs)).ToList(),
                t.DeliveryFee is { } df ? (long)df : null, t.PromisedAt, Delivery.DeliveryLateness.OpenProposal(t, now), t.ScheduleReason, t.ScheduleVersion, (long?)t.ScheduleRefund,
                late.TryGetValue(t.DeliveryRecordId, out var l8) ? l8.From : null, late.TryGetValue(t.DeliveryRecordId, out var l9) && l9.CanCancel,
                Delivery.DeliveryLateness.IsFirstTime(t, now) ? t.ScheduleReplyDueAt : null,
                t.Status is "Planned" or "Allocated" ? t.CancelRequestedAt : null));
    }

    private async Task<PreorderResponse> ResponseAsync(SalesOrder o, CancellationToken ct, bool includeCancellation = false)
        => (await ResponsesAsync([o], ct, includeCancellation)).Single();

    /// <summary>Mô tả nhiều đơn; Lô, dòng hàng, đợt giao, trạng thái thanh toán và nợ chỉ nạp một lần cho cả trang.</summary>
    private async Task<IReadOnlyList<PreorderResponse>> ResponsesAsync(IReadOnlyList<SalesOrder> orders, CancellationToken ct, bool includeCancellation = false)
    {
        if (orders.Count == 0) return [];
        var orderIds = orders.Select(o => o.OrderId).ToList();
        var batchIds = orders.Select(o => o.BatchId).Distinct().ToList();
        var batches = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, ct);
        var linesOf = (await db.SalesOrderLines.AsNoTracking().Where(l => orderIds.Contains(l.OrderId)).OrderBy(l => l.SalesRecordId)
            .Select(l => new { l.OrderId, Line = new PreorderLineResponse(l.SalesRecordId, Wholesale.LineCode(l.Spec.SpecCode, l.MinGradeCode), Wholesale.LineName(l.Spec.Name, l.MinGradeCode), l.OrderMode, l.QtyCrabs, l.QtyKg, l.ConvertedCrabs,
                (long)l.PricePerKg, l.ConversionWeightG, l.MinGradeCode, l.EstimatedKg, (long)l.EstimatedValue) }).ToListAsync(ct)).ToLookup(l => l.OrderId, l => l.Line);
        var tranchesOf = await TranchesAsync(orderIds, ct);

        var directIds = orders.Where(IsDirectPurchase).Select(o => o.OrderId).ToList();
        var paymentStatusOf = directIds.Count == 0 ? [] : (await db.PaymentRequests.AsNoTracking()
                .Where(p => p.OrderId != null && directIds.Contains(p.OrderId.Value) && p.Purpose == PaymentPurposes.OrderPayment)
                .Select(p => new { OrderId = p.OrderId!.Value, p.PaymentRecordId, p.Status }).ToListAsync(ct))
            .GroupBy(p => p.OrderId).ToDictionary(g => g.Key, g => g.MaxBy(p => p.PaymentRecordId)!.Status);
        // Early direct purchases tracked individual crabs before tranche lines were introduced.
        var lineless = directIds.Where(id => !linesOf[id].Any()).ToList();
        var crabsOf = lineless.Count == 0 ? [] : await db.InventoryAllocations.Where(a => lineless.Contains(a.OrderId))
            .GroupBy(a => a.OrderId).Select(g => new { OrderId = g.Key, Crabs = g.Select(a => a.CrabUnitId).Distinct().Count() })
            .ToDictionaryAsync(x => x.OrderId, x => x.Crabs, ct);
        var forfeitedIds = orders.Where(o => o.Status == PreorderStatus.Forfeited).Select(o => o.OrderId).ToList();
        var debtOf = forfeitedIds.Count == 0 ? [] : await SalesLedger.UnpaidDebts(db).Where(a => forfeitedIds.Contains(a.OrderId))
            .GroupBy(a => a.OrderId).Select(g => new { OrderId = g.Key, Debt = g.Sum(a => a.BalanceDue) }).ToDictionaryAsync(x => x.OrderId, x => x.Debt ?? 0, ct);

        var responses = new List<PreorderResponse>();
        foreach (var o in orders)
            responses.Add(await ResponseAsync(o, batches[o.BatchId], linesOf[o.OrderId].ToList(), tranchesOf[o.OrderId].ToList(), paymentStatusOf.GetValueOrDefault(o.OrderId),
                crabsOf.GetValueOrDefault(o.OrderId), debtOf.GetValueOrDefault(o.OrderId), includeCancellation, ct));
        return responses;
    }

    private static bool IsDirectPurchase(SalesOrder o) => o.OrderType == "InvoicedSale" && o.SaleReason == "ForfeitResale" && o.DeliverySiteId != null;

    private async Task<PreorderResponse> ResponseAsync(SalesOrder o, Batch batch, IReadOnlyList<PreorderLineResponse> lines, IReadOnlyList<TrancheResponse> tranches,
        string? paymentStatus, int linelessCrabs, decimal unpaidDebt, bool includeCancellation, CancellationToken ct)
    {
        var deposit = o.Status == PreorderStatus.PendingDeposit ? await DepositAsync(o, ct) : null;
        DateTimeOffset? cancellationClosesAt = null;
        long? cancellationDepositLoss = null;
        var returnedDeposit = includeCancellation ? await payments.ReturnedTransfersAsync(o.OrderId, ct) : 0;
        var directPurchase = IsDirectPurchase(o);
        var crabCount = lines.Count == 0 ? linelessCrabs : lines.Sum(l => l.ConvertedCrabs);
        if (includeCancellation && !directPurchase)
        {
            if (o.Status == PreorderStatus.Confirmed)
            {
                cancellationClosesAt = await CancellationClosesAtAsync(o.OrderId, ct);
                cancellationDepositLoss = (long)await salesLedger.ForfeitedPartAsync(o, await salesLedger.DepositCreditAsync(o, ct), ct);
            }
            else if (o.Status == PreorderStatus.Deposited)
                cancellationClosesAt = await RatioCancellationClosesAtAsync(o, ct);
        }
        if (o.Status == PreorderStatus.Forfeited && !directPurchase)
            cancellationDepositLoss = await db.RevenueLines
                .Where(r => r.OrderId == o.OrderId && r.SourceType == "ForfeitedDeposit")
                .Select(r => (long?)r.Amount).SingleOrDefaultAsync(ct)
                ?? (long)Math.Max(0m, await salesLedger.DepositCreditAsync(o, ct));
        return new PreorderResponse(o.OrderNo, batch.BatchCode, batch.BatchMode, o.Status, (long)(o.EstimatedValue ?? o.TotalAmount), o.DepositRatePct ?? 0,
            (long)(o.DepositAmount ?? 0), crabCount, o.PlacedAt, o.HoldExpiresAt, o.DepositedAt, o.ConfirmedAt,
            o.ShippingAddress, o.DeliveryDistanceKm, lines, tranches, deposit, o.CancelReason,
            o.OutsideRadius, o.DeliveryTerms, o.DeliveryFeeTotal is { } dft ? (long)dft : null, o.RecipientName, o.RecipientPhone, o.BackupRecipientPhone,
            o.DeliveryBasisJson == null ? null : JsonSerializer.Deserialize<DeliveryBasis>(o.DeliveryBasisJson), DefaultDueDate(batch, clock.GetUtcNow()),
            batch.Title, directPurchase, cancellationClosesAt, cancellationDepositLoss, paymentStatus, returnedDeposit > 0 ? returnedDeposit : null,
            o.SaleReason == Wholesale.SaleReason && o.OrderType == "PreOrder", unpaidDebt > 0 ? (long)unpaidDebt : null);
    }
}
