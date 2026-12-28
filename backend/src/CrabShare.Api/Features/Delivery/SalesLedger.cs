using System.Text.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>
/// Ghi sổ bán hàng dùng chung cho giao hàng, khiếu nại và đơn có hoá đơn: hoá đơn (BR-170, BR-171), dòng doanh thu (BR-184, BR-185),
/// mất cọc (BR-169), chốt đơn đặt trước sau đợt giao cuối (BR-160, BR-167). Gọi bên trong transaction của bên gọi.
/// </summary>
public sealed class SalesLedger(AppDbContext db, TimeProvider clock, IAuditLog audit, RefundService refunds, PartyDirectory parties,
    AllocationService allocations, PlatformParameters parameters, ICurrentUser me)
{
    public static long Money(decimal value) => (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);

    /// <summary>BR-170: bên bán pháp lý theo chế độ lô là đơn vị thực hiện của Lô (người nuôi ở lô P, CrabShare ở lô T, nhà cung cấp ở lô A).</summary>
    public async Task<long> SellerPartyAsync(Batch batch, CancellationToken ct)
        => batch.ExecutorPartyId ?? await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);

    public async Task<Invoice> IssueInvoiceAsync(SalesOrder order, Batch batch, long? trancheId, decimal amount, long? buyerPartyId, string buyerName,
        DateTimeOffset now, CancellationToken ct, decimal? deliveryFee = null)
    {
        var invoice = new Invoice
        {
            InvoiceNo = Codes.New("HD", 12), OrderId = order.OrderId, TrancheId = trancheId, BatchId = batch.BatchId,
            SellerPartyId = await SellerPartyAsync(batch, ct), BuyerPartyId = buyerPartyId, BuyerName = buyerName.Length > 200 ? buyerName[..200] : buyerName,
            Amount = Money(amount), DeliveryFee = deliveryFee is > 0 ? Money(deliveryFee.Value) : null, Status = "Active", IssuedAt = now,
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("invoice", invoice.DeliveryRecordId, "issue", null,
            new { invoice.InvoiceNo, order.OrderNo, trancheId, amount = (long)invoice.Amount, deliveryFee = invoice.DeliveryFee is { } df ? (long)df : 0 }, now, ct);
        return invoice;
    }

    public async Task CancelInvoicesAsync(long orderId, long? trancheId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var active = await db.Invoices.Where(i => i.OrderId == orderId && i.Status == "Active" && (trancheId == null || i.TrancheId == trancheId)).ToListAsync(ct);
        foreach (var i in active)
        {
            i.Status = "Cancelled";
            i.CancelledAt = now;
            i.CancelReason = reason.Length > 300 ? reason[..300] : reason;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>BR-185: mỗi khoản tính đúng một lần (khoá duy nhất theo loại dòng và đơn).</summary>
    public async Task RecognizeAsync(long batchId, string sourceType, long orderId, decimal amount, string? note, DateTimeOffset now, CancellationToken ct)
    {
        if (amount <= 0 || await db.RevenueLines.AnyAsync(r => r.SourceType == sourceType && r.OrderId == orderId, ct)) return;
        db.RevenueLines.Add(new RevenueLine
        {
            BatchId = batchId, SourceType = sourceType, OrderId = orderId, Amount = Money(amount), RecognizedAt = now,
            Note = note is { Length: > 300 } ? note[..300] : note,
        });
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("revenue_line", orderId, "recognize", null, new { batchId, sourceType, orderId, amount = Money(amount) }, now, ct);
    }

    /// <summary>Tiền cọc còn chưa trừ vào tiền hàng của các đợt đã nghiệm thu (BR-164: cọc tính trên cả đơn).</summary>
    internal async Task<decimal> TranchePrepaymentAsync(long id, CancellationToken ct)
    {
        var amounts = await (from a in db.InventoryAllocations join l in db.SalesOrderLines on a.LineId equals l.SalesRecordId
            join g in db.GradeDecisions on a.GradeDecisionId equals g.GradeDecisionId
            where a.TrancheId == id
            group g by new { l.SalesRecordId, l.PricePerKg } into rows
            select new { rows.Key.PricePerKg, Grams = rows.Sum(r => r.WeightG ?? 0) }).ToListAsync(ct);
        return amounts.Sum(v => Money(v.Grams * v.PricePerKg / 1000m));
    }

    private static decimal PaidCredit(SalesOrder order) => order.IsPrepaidResale && order.PaidAt.HasValue ? order.TotalAmount : order.DepositAmount ?? 0;

    public async Task<decimal> DepositCreditAsync(SalesOrder order, CancellationToken ct)
        => PaidCredit(order)
            - (await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId).SumAsync(t => t.ScheduleRefund, ct) ?? 0)
            - (await db.ShortageResponses.Where(s => s.OrderId == order.OrderId).SumAsync(s => (decimal?)s.RefundAmount, ct) ?? 0)
            - (await db.DeliveryAcceptances.Where(a => a.OrderId == order.OrderId && a.Status == "Confirmed")
            .SumAsync(a => (decimal?)a.DepositApplied, ct) ?? 0)
            - (await (from a in db.ShipmentAgreements join s in db.Shipments on a.ShipmentId equals s.DeliveryRecordId
                      where s.OrderId == order.OrderId select (decimal?)a.RefundDeposit).SumAsync(ct) ?? 0);

    /// <summary>Tính tiền hoàn cọc theo tỷ trọng giá trị ước tính đã khoá của phần bị huỷ trên tổng giá trị ước tính gốc toàn đơn.</summary>
    public static decimal ProportionalDepositRefund(
        decimal originalDeposit,
        decimal orderEstimatedValue,
        decimal cancelledEstimatedValue,
        decimal remainingDepositCredit,
        bool isFinalOpenPortion = false)
    {
        var available = Math.Max(0, remainingDepositCredit);
        if (available <= 0 || cancelledEstimatedValue <= 0) return 0;
        if (isFinalOpenPortion || orderEstimatedValue <= 0) return available;
        var amount = Money(originalDeposit * cancelledEstimatedValue / orderEstimatedValue);
        return Math.Min(available, Math.Max(0, amount));
    }

    /// <summary>Giá trị ước tính đã khoá của phần hàng còn trong một đợt giao.</summary>
    internal Task<decimal> TrancheEstimateAsync(long trancheId, CancellationToken ct)
        => (from tl in db.DeliveryTrancheLines
            join l in db.SalesOrderLines on tl.LineId equals l.SalesRecordId
            where tl.TrancheId == trancheId && l.ConvertedCrabs > 0
            select l.EstimatedValue * tl.ConvertedCrabs / l.ConvertedCrabs).SumAsync(ct);

    /// <summary>
    /// Hoàn cọc của một đợt không giao được vì trại. Số đã hoàn ghi trên đợt nên <see cref="DepositCreditAsync"/> trừ ra:
    /// lúc chốt đơn không hoàn lần hai, khách đổi ý ở đợt khác không mất phần cọc này.
    /// </summary>
    internal async Task RefundLateTrancheAsync(SalesOrder order, DeliveryTranche tranche, decimal value, DateTimeOffset now, CancellationToken ct,
        string cause = "trại trễ lịch")
    {
        var available = Math.Max(0, await DepositCreditAsync(order, ct));
        var estimate = order.EstimatedValue ?? order.TotalAmount;
        var hasOther = await db.DeliveryTranches.AnyAsync(t => t.OrderId == order.OrderId && t.DeliveryRecordId != tranche.DeliveryRecordId && t.Status != "Cancelled", ct);
        if (order.IsPrepaidResale) value = await TranchePrepaymentAsync(tranche.DeliveryRecordId, ct);
        tranche.ScheduleRefund = hasOther && estimate > 0
            ? Math.Min(available, Money(PaidCredit(order) * value / estimate)) : available;
        if (tranche.ScheduleRefund > 0)
        {
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
            await refunds.CreateRefundAsync(account.BatchRecordId, tranche.ScheduleRefund.Value, null, order.OrderId,
                $"Hoàn cọc đợt {tranche.Seq} do {cause} đơn {order.OrderNo}", now, ct, refundsResaleGoods: order.IsPrepaidResale);
        }
    }

    internal async Task RefundShortShipmentAsync(SalesOrder order, ShipmentAgreement review, decimal trancheValue,
        DateTimeOffset now, CancellationToken ct)
    {
        var available = Math.Max(0, await DepositCreditAsync(order, ct));
        var estimate = order.EstimatedValue ?? order.TotalAmount;
        if (order.IsPrepaidResale)
        {
            var trancheId = await db.Shipments.Where(s => s.DeliveryRecordId == review.ShipmentId).Select(s => s.TrancheId).SingleAsync(ct);
            trancheValue = await TranchePrepaymentAsync(trancheId, ct);
        }
        var proportion = estimate > 0 ? Math.Min(1, trancheValue / estimate) : 0;
        review.RefundDeposit = Math.Min(available, Money(PaidCredit(order) * proportion));
        var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
        if (review.RefundDeposit > 0)
            await refunds.CreateRefundAsync(account.BatchRecordId, review.RefundDeposit, null, order.OrderId,
                $"Hoàn cọc đợt giao thiếu của đơn {order.OrderNo}", now, ct, refundsResaleGoods: order.IsPrepaidResale);
    }

    /// <summary>Chuyến đã chốt số cân mà khách chưa trả đủ, trại còn giữ cua (chuyến vẫn Dispatched).</summary>
    public static IQueryable<DeliveryAcceptance> AwaitingPayment(AppDbContext db)
        => db.DeliveryAcceptances.Where(a => a.Status == "Confirmed" && a.BalanceDue > 0 && a.BalancePaidAt == null
            && db.Shipments.Any(s => s.DeliveryRecordId == a.ShipmentId && s.Status == "Dispatched"));

    /// <summary>
    /// Quá hạn trả tiền thêm chừng này mà trại không chọn chờ hay mang về thì coi như đã mang về; mã chuyển khoản dùng được tới lúc đó
    /// để khách trả trễ vài phút khi trại còn đứng chờ thì tiền không bị hoàn lại.
    /// </summary>
    public async Task<DateTimeOffset> HandoverClosesAtAsync(DateTimeOffset balanceDueAt, CancellationToken ct)
        => balanceDueAt.AddHours(await parameters.GetIntAsync(ParamKeys.AcceptanceConfirmHours, clock.GetUtcNow(), ct));

    /// <summary>
    /// Giao cua cho khách: chỉ gọi khi chuyến không còn khoản phải trả. Từ đây mới tính là đã giao: cua chuyển Delivered, xuất hoá đơn,
    /// bắt đầu hạn đổi trả, đợt hoàn tất và chốt đơn nếu là đợt cuối.
    /// </summary>
    public async Task HandOverAsync(SalesOrder order, DeliveryAcceptance acceptance, DateTimeOffset now, CancellationToken ct)
    {
        var shipment = await db.Shipments.SingleAsync(s => s.DeliveryRecordId == acceptance.ShipmentId, ct);
        var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == acceptance.TrancheId, ct);
        var batch = await db.Batches.SingleAsync(b => b.BatchId == order.BatchId, ct);
        acceptance.BalancePaidAt = acceptance.UpdatedAt = now;
        shipment.Status = "Accepted";
        shipment.DeliveredAt = shipment.UpdatedAt = now;
        shipment.ReturnWindowEndsAt = await ReturnWindowEndAsync(now, ct);
        tranche.Status = "Completed";
        tranche.UpdatedAt = now;
        var excluded = ExcludedCodes(acceptance);
        // Cua còn trong chuyến (không bị từ chối lúc cân lần hai) chuyển Delivered.
        foreach (var a in await db.InventoryAllocations.Where(a => a.TrancheId == tranche.DeliveryRecordId && a.Status == "Shipped").ToListAsync(ct))
        {
            var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == a.CrabUnitId, ct);
            // Chờ đối soát/thu hồi thực tế, không đưa cua lỗi hay chưa tìm thấy vào tồn bán.
            if (excluded.Contains(crab.CrabCode)) continue;
            a.Status = "Delivered";
            crab.InventoryStatus = "Delivered";
            crab.UpdatedAt = now;
            db.InventoryEvents.Add(new InventoryEvent
            {
                CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = "Delivered", OccurredAt = now, Source = me.IsAuthenticated ? "App" : "System",
                ActorId = me.IsAuthenticated ? me.UserId : null, Reason = shipment.ShipmentNo, CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
        await IssueInvoiceAsync(order, batch, tranche.DeliveryRecordId, (acceptance.DepositApplied ?? 0) + (acceptance.BalanceDue ?? 0), order.CustomerPartyId,
            order.RecipientName, now, ct, acceptance.DeliveryFee ?? 0);
        await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "hand_over", new { status = "Dispatched" }, new { shipment.Status, shipment.DeliveredAt }, now, ct);
        await FinalizeIfDoneAsync(order, now, ct);
    }

    internal static List<string> ExcludedCodes(DeliveryAcceptance acceptance) => JsonSerializer.Deserialize<List<string>>(acceptance.ExcludedCodesJson ?? "[]")!;

    /// <summary>Đơn khách đã trả trước toàn bộ: đợt giảm giá (đơn ghi tỷ lệ cọc 100%) hoặc gói mua lại cua mất cọc.</summary>
    public static bool IsFullyPrepaid(SalesOrder order) => order.IsPrepaidResale || order.DepositRatePct >= 100;

    /// <summary>
    /// Số tiền khách mất khi đổi ý, trên phần tiền đã trả mà chưa dùng cho cua đã nhận. Đơn cọc thường mất cả phần đó.
    /// Đơn trả trước 100% chỉ mất như đơn thường: tỷ lệ cọc của Lô (mặc định 20%) trên giá trị phần chưa nhận; phần còn lại được hoàn.
    /// Tỷ lệ lấy theo Lô vì đơn giảm giá ghi tỷ lệ 100%.
    /// </summary>
    public async Task<decimal> ForfeitedPartAsync(SalesOrder order, decimal credit, CancellationToken ct)
    {
        if (credit <= 0 || !IsFullyPrepaid(order)) return Math.Max(0, credit);
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == order.BatchId, ct);
        var rate = await parameters.GetAsync(ParamKeys.DepositRatePct, batch.FundingOpenAt ?? batch.ApprovedAt ?? clock.GetUtcNow(), ct);
        return Math.Min(credit, Money(credit * rate / 100m));
    }

    /// <summary>
    /// BR-169: khách từ chối nhận hoặc không trả phần còn lại thì mất cọc. Cua chưa xuất được nhả về tồn để bán lại;
    /// cua đã xuất chờ trại đối soát từng con (ExcludedCrabs.cs). Các đợt chưa giao bị huỷ.
    /// Đợt chốt số cân mà chưa trả tiền thì cua còn trong tay trại nên không thành nợ: coi như không nhận, cua chờ đối soát như trên.
    /// Đợt đã giao trước 23/12/2026 mà chưa trả phần còn lại vẫn là hàng đã giao: cua đang ở nhà hàng nên không quay về tồn, hoá đơn giữ nguyên.
    /// Cọc chưa dùng được bù trừ vào khoản nợ đó trước; phần nợ còn lại ghi trên biên bản (BalanceDue chưa trả), khách trả tiếp được trên trang đơn
    /// (<see cref="AcceptsDebtAsync"/>), và không tính vào doanh thu cho tới khi thu được. Phần cọc còn dư sau bù trừ mới là cọc bị mất.
    /// </summary>
    public async Task ForfeitAsync(SalesOrder order, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var held = await AwaitingPayment(db).Where(a => a.OrderId == order.OrderId).ToListAsync(ct);
        foreach (var a in held) { a.Status = "Refused"; a.UpdatedAt = now; }
        await db.SaveChangesAsync(ct);
        var credit = Math.Max(0, await DepositCreditAsync(order, ct));
        var unpaid = await db.DeliveryAcceptances.Where(a => a.OrderId == order.OrderId && a.Status == "Confirmed" && a.BalanceDue > 0 && a.BalancePaidAt == null)
            .OrderBy(a => a.CustomerConfirmedAt).ToListAsync(ct);
        decimal outstanding = 0, unpaidFees = 0;
        foreach (var a in unpaid)
        {
            var offset = Math.Min(credit, a.BalanceDue!.Value);
            credit -= offset;
            a.DepositApplied = (a.DepositApplied ?? 0) + offset;
            a.BalanceDue -= offset;
            a.UpdatedAt = now;
            if (a.BalanceDue == 0)
            {
                a.BalancePaidAt = now;
                var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == a.TrancheId, ct);
                tranche.Status = "Completed";
                tranche.UpdatedAt = now;
            }
            outstanding += a.BalanceDue.Value;
            // Khoản nợ gồm cả phụ phí giao xa: phần phí chưa thu không phải doanh thu Lô và không trả cho đơn vị thực hiện.
            var feeUnpaid = Math.Min(a.BalanceDue.Value, a.DeliveryFee ?? 0);
            a.UncollectedDeliveryFee = feeUnpaid > 0 ? feeUnpaid : null;
            unpaidFees += feeUnpaid;
            await audit.WriteAsync("delivery_acceptance", a.DeliveryRecordId, "overdue_balance_offset", null,
                new { offset = Money(offset), debt = Money(a.BalanceDue.Value), uncollectedDeliveryFee = Money(feeUnpaid) }, now, ct);
        }
        var open = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.ReleasedAt == null &&
            (a.Status == "Active" || a.Status == "Shipped")).ToListAsync(ct);
        // Cua đã rời trại (còn trên xe) không tự về tồn bán: người nuôi xác nhận từng con đã về và còn sống mới bán lại được.
        foreach (var allocation in open.Where(x => x.Status != "Shipped"))
            await allocations.ReleaseAsync(allocation, $"Mất cọc: {reason}", ct);
        var tranches = await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId && (t.Status == "Planned" || t.Status == "Allocated" || t.Status == "Dispatched"))
            .ToListAsync(ct);
        foreach (var t in tranches) { t.Status = "Cancelled"; t.UpdatedAt = now; }
        var shipments = await db.Shipments.Where(s => s.OrderId == order.OrderId && (s.Status == "Scheduled" || s.Status == "Dispatched")).ToListAsync(ct);
        foreach (var s in shipments) { s.Status = s.Status == "Dispatched" ? "Refused" : "Cancelled"; s.UpdatedAt = now; }
        await db.PaymentRequests.Where(r => r.OrderId == order.OrderId && r.Status == "Pending")
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "Cancelled").SetProperty(r => r.UpdatedAt, now), ct);
        var previous = order.Status;
        order.Status = PreorderStatus.Forfeited;
        order.ForfeitedAt = order.UpdatedAt = now;
        order.CancelReason = reason.Length > 300 ? reason[..300] : reason;
        await db.SaveChangesAsync(ct);
        var kept = await ForfeitedPartAsync(order, credit, ct);
        if (credit - kept > 0)
        {
            // Trả trước 100% rồi đổi ý: hoàn phần vượt mức mất như đơn cọc thường.
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
            await refunds.CreateRefundAsync(account.BatchRecordId, Money(credit - kept), null, order.OrderId,
                $"Hoàn phần đã trả trước của đơn {order.OrderNo} sau khi trừ phần mất khi đổi ý", now, ct, refundsResaleGoods: order.IsPrepaidResale);
        }
        // Gói mua lại cua mất cọc đã ghi doanh thu lúc khách trả; lệnh hoàn ở trên trừ lại, phần giữ lại vẫn nằm trong doanh thu đó.
        if (!order.IsPrepaidResale)
            await RecognizeAsync(order.BatchId, "ForfeitedDeposit", order.OrderId, kept, $"Mất cọc đơn {order.OrderNo}", now, ct);
        credit = kept;
        // Đợt đã giao là doanh thu của đơn đã giao (tách phụ phí giao xa khỏi doanh thu Lô), trừ phần tiền hàng khách còn nợ chưa thu được
        // (khoản nợ trừ vào phụ phí giao xa trước) và tiền khiếu nại đã chấp nhận (BR-175).
        var delivered = await db.Invoices.Where(i => i.OrderId == order.OrderId && i.Status == "Active")
            .SumAsync(i => (decimal?)(i.Amount - (i.DeliveryFee ?? 0)), ct) ?? 0;
        var claimed = await db.CustomerClaims.Where(c => c.OrderId == order.OrderId && c.Status == "Accepted").SumAsync(c => c.RefundAmount, ct) ?? 0;
        await RecognizeAsync(order.BatchId, "PreOrderDelivered", order.OrderId, Math.Max(0, delivered - (outstanding - unpaidFees) - claimed),
            $"Đợt đã giao của đơn {order.OrderNo} trước khi mất cọc", now, ct);
        await audit.WriteAsync("sales_order", order.OrderId, "forfeit", new { status = previous },
            new { order.Status, forfeited = Money(credit), debt = Money(outstanding), reason }, now, ct);
    }

    /// <summary>Khoản nợ còn phải thu: chuyến đã giao mà người mua chưa trả đủ, đơn đã mất cọc.</summary>
    public static IQueryable<DeliveryAcceptance> UnpaidDebts(AppDbContext db)
        => db.DeliveryAcceptances.Where(a => a.Status == "Confirmed" && a.BalanceDue > 0 && a.BalancePaidAt == null
            && db.SalesOrders.Any(o => o.OrderId == a.OrderId && o.Status == PreorderStatus.Forfeited));

    /// <summary>
    /// Lô còn nhận tiền trả nợ của đơn đã mất cọc: tài khoản Lô còn mở và bảng quyết toán chưa công bố.
    /// Công bố rồi thì số liệu không đổi nữa, tiền vào thêm sẽ làm số dư lệch tổng cần chi (BR-199, BR-205).
    /// </summary>
    public static async Task<bool> AcceptsDebtAsync(AppDbContext db, long batchId, CancellationToken ct)
        => await db.BatchAccounts.AnyAsync(a => a.BatchId == batchId && a.Status == "Open", ct)
           && !await db.Settlements.AnyAsync(s => s.BatchId == batchId && s.Status != "Draft", ct);

    /// <summary>
    /// Sau mỗi thay đổi đợt giao: mọi đợt đã xong (nghiệm thu và trả đủ, hoặc huỷ) thì chốt đơn. Cọc chưa trừ hết vào tiền hàng được hoàn
    /// (phần còn lại âm, BR-167; thiếu cua, BR-160). Có đợt đã giao thì đơn Delivered và chờ hết hạn đổi trả; không đợt nào giao thì đơn Refunded.
    /// </summary>
    public async Task FinalizeIfDoneAsync(SalesOrder order, DateTimeOffset now, CancellationToken ct)
    {
        if (order.Status is not (PreorderStatus.Confirmed or OrderStatus.Delivering)) return;
        var tranches = await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId).ToListAsync(ct);
        if (tranches.Any(t => t.Status is "Planned" or "Allocated" or "Dispatched" or "Accepted")) return;
        var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
        var credit = await DepositCreditAsync(order, ct);
        if (credit > 0)
            await refunds.CreateRefundAsync(account.BatchRecordId, Money(credit), null, order.OrderId,
                $"Hoàn phần cọc chưa trừ vào tiền hàng của đơn {order.OrderNo} (BR-160, BR-167)", now, ct, refundsResaleGoods: order.IsPrepaidResale);
        var previous = order.Status;
        if (tranches.Any(t => t.Status == "Completed"))
        {
            order.Status = OrderStatus.Delivered;
            order.DeliveredAt = now;
            order.ReturnWindowEndsAt = await db.Shipments.Where(s => s.OrderId == order.OrderId && s.Status == "Accepted").MaxAsync(s => s.ReturnWindowEndsAt, ct);
        }
        else
        {
            order.Status = PreorderStatus.Refunded;
            order.RefundedAt = now;
        }
        order.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("sales_order", order.OrderId, "finalize_delivery", new { status = previous }, new { order.Status, refunded = Money(credit) }, now, ct);
    }

    /// <summary>Hạn đổi trả (BR-172).</summary>
    public async Task<DateTimeOffset> ReturnWindowEndAsync(DateTimeOffset deliveredAt, CancellationToken ct)
        => deliveredAt.AddHours(await parameters.GetIntAsync(ParamKeys.ReturnWindowHours, deliveredAt, ct));
}
