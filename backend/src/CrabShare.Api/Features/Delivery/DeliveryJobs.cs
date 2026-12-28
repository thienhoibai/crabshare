using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>
/// Việc định kỳ sau giao hàng: nhà hàng quá hạn xác nhận biên bản thì hệ thống tự xác nhận; trại quá hạn trả lời số cân khách nhập thì tính là đồng ý, quá hạn trả lời yêu cầu trả cả chuyến thì chuyển Admin; quá hạn trả phần còn lại thì mất cọc (BR-168, BR-169); khiếu nại quá hạn phản hồi chuyển Admin (BR-172);
/// hết hạn đổi trả không còn khiếu nại mở thì đơn hoàn tất và ghi dòng doanh thu (BR-175, BR-184).
/// </summary>
public sealed class DeliveryJobService(AppDbContext db, TimeProvider clock, IAuditLog audit, SalesLedger ledger, ClaimService claims, DeliveryService delivery, CrabShare.Api.Infrastructure.Email.IWorkflowEmailNotifier? mail = null)
{
    public async Task<(int Forfeited, int Escalated, int Completed)> RunAsync(CancellationToken ct)
    {
        await RemindSchedulesAsync(ct);
        await delivery.SettleSilentSchedulesAsync(ct);
        await delivery.AutoConfirmOverdueAcceptancesAsync(ct);
        await delivery.SettleOverdueReceiptsAsync(ct);
        var forfeited = await ForfeitOverdueBalancesAsync(ct);
        var escalated = await claims.EscalateOverdueAsync(ct);
        var completed = await CompleteOrdersAsync(ct);
        return (forfeited, escalated, completed);
    }

    private async Task RemindSchedulesAsync(CancellationToken ct)
    {
        if (mail == null) return;
        var now = clock.GetUtcNow();
        var due = await (from t in db.DeliveryTranches join o in db.SalesOrders on t.OrderId equals o.OrderId
            join b in db.Batches on o.BatchId equals b.BatchId
            where t.ScheduleCheckAt == null && t.ProposedAt == null && t.PromisedAt > now && t.PromisedAt <= now.AddHours(48) &&
                (t.Status == "Planned" || t.Status == "Allocated") && (o.Status == "Confirmed" || o.Status == "Delivering")
            select new { t.DeliveryRecordId, t.PromisedAt, t.Seq, o.OrderNo, b.OperatorId }).Take(100).ToListAsync(ct);
        foreach (var row in due)
        {
            var claimed = await db.DeliveryTranches.Where(t => t.DeliveryRecordId == row.DeliveryRecordId &&
                t.ScheduleCheckAt == null && t.ProposedAt == null && t.PromisedAt == row.PromisedAt)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.ScheduleCheckAt, now), ct);
            if (claimed == 1) await mail.RemindScheduleAsync(row.OperatorId, row.OrderNo, row.Seq, row.PromisedAt!.Value, ct);
        }
    }

    public async Task<int> ForfeitOverdueBalancesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // Chuyến trại còn giữ cua: người nuôi tự chọn chờ thêm hay mang về, chỉ đóng thay khi bỏ quên quá lâu.
        var forgotten = now - (await ledger.HandoverClosesAtAsync(now, ct) - now);
        var orderIds = await db.DeliveryAcceptances.Where(a => a.Status == "Confirmed" && a.BalanceDue > 0 && a.BalancePaidAt == null
                && a.BalanceDueAt < (db.Shipments.Any(s => s.DeliveryRecordId == a.ShipmentId && s.Status == "Dispatched") ? forgotten : now))
            .Select(a => a.OrderId).Distinct().ToListAsync(ct);
        var count = 0;
        foreach (var id in orderIds)
        {
            var done = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var order = await db.SalesOrders.SingleAsync(o => o.OrderId == id, ct);
                if (order.Status is not (OrderStatus.Delivering or Sales.PreorderStatus.Confirmed)) return false;
                await ledger.ForfeitAsync(order, "Quá hạn trả phần còn lại", clock.GetUtcNow(), ct);
                return true;
            }, ct);
            if (done) count++;
        }
        return count;
    }

    /// <summary>BR-175: chỉ khi hết hạn đổi trả và không còn khiếu nại mở thì tiền hàng mới vào doanh thu (đã trừ tiền hoàn khiếu nại).</summary>
    public async Task<int> CompleteOrdersAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.SalesOrders.Where(o => (o.OrderType == "PreOrder" || (o.OrderType == "InvoicedSale" && o.SaleReason == "ForfeitResale" && o.DeliverySiteId != null && o.HoldExpiresAt != null)) && o.Status == OrderStatus.Delivered && o.ReturnWindowEndsAt <= now
                && !db.CustomerClaims.Any(c => c.OrderId == o.OrderId && (c.Status == "Open" || c.Status == "OperatorAccepted" || c.Status == "OperatorRejected" || c.Status == "Escalated")))
            .Select(o => o.OrderId).ToListAsync(ct);
        foreach (var id in due)
        {
            await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var order = await db.SalesOrders.SingleAsync(o => o.OrderId == id, ct);
                if (order.Status != OrderStatus.Delivered) return;
                var at = clock.GetUtcNow();
                var invoiced = await db.Invoices.Where(i => i.OrderId == id && i.Status == "Active")
                    .SumAsync(i => (decimal?)(i.Amount - (i.DeliveryFee ?? 0)), ct) ?? 0;
                var refunded = await db.CustomerClaims.Where(c => c.OrderId == id && c.Status == "Accepted").SumAsync(c => (decimal?)c.RefundAmount, ct) ?? 0;
                order.Status = OrderStatus.Completed;
                order.CompletedAt = order.UpdatedAt = at;
                await db.SaveChangesAsync(ct);
                if (!order.IsPrepaidResale) await ledger.RecognizeAsync(order.BatchId, "PreOrderDelivered", id, Math.Max(0, invoiced - refunded), $"Đơn đặt trước {order.OrderNo}", at, ct);
                await audit.WriteAsync("sales_order", id, "complete", new { status = OrderStatus.Delivered }, new { order.Status, invoiced = (long)invoiced, refunded = (long)refunded }, at, ct);
            }, ct);
        }
        return due.Count;
    }
}

public sealed class DeliveryJob(IServiceScopeFactory scopes, ILogger<DeliveryJob> logger, IConfiguration config) : RecurringJob(scopes, logger, config)
{
    public const string EnabledKey = "Delivery:Jobs:Enabled";
    private readonly bool enabled = config.GetValue(EnabledKey, true);
    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => enabled ? base.ExecuteAsync(stoppingToken) : Task.CompletedTask;

    protected override Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<DeliveryJobService>().RunAsync(ct);
}
