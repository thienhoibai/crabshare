using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed class ShipmentPhotoRequest
{
    [Required] public IFormFile? Photo { get; set; }
}

/// <summary>Trại xin huỷ đợt giao khi còn đủ cua, chờ Quản trị viên duyệt.</summary>
public sealed record TrancheCancellationResponse(long TrancheId, string OrderNo, int Seq, string BatchCode, string FarmName, string CustomerName, string CustomerPhone,
    int Crabs, DateTimeOffset? PromisedAt, string Reason, long DepositRefund, DateTimeOffset RequestedAt,
    /// <summary>Số con đang giữ cho đợt; ít hơn Crabs là trại thiếu một phần.</summary>
    int ReadyCrabs = 0);

/// <summary>Chuyến có cua khách không nhận mà trại quá hạn xác nhận đã về.</summary>
public sealed record OverdueCrabReturnResponse(string ShipmentNo, string OrderNo, string BatchCode, string FarmName, int Crabs, bool HasPhoto, DateTimeOffset DueAt);

public sealed partial class DeliveryService
{
    /// <summary>Thiếu từ mức này của đợt thì coi như không giao được, cùng mốc với quyền trả cả chuyến của khách.</summary>
    internal const decimal CancelShortageRatio = 0.25m;
    private static readonly string[] GradedStages = ["Selling", "Liquidating", "ClosingNoStock"];

    /// <summary>
    /// Trại huỷ đợt chưa xuất. Thiếu từ 25% số cua của đợt thì huỷ và hoàn cọc của đợt ngay (BR-160). Thiếu ít hơn, còn đủ cua, hoặc Lô chưa phân hạng xong nên chưa biết
    /// thiếu hay đủ, thì gửi Quản trị viên duyệt: trại không tự huỷ giúp khách tránh mất cọc, cũng không tự bỏ đơn đã nhận.
    /// </summary>
    public async Task<OrderDeliveriesResponse> CancelTrancheAsync(long trancheId, CancelTrancheRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var (orderNo, requested) = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (tranche, order, batch) = await LoadTrancheAsync(trancheId, ct);
            await access.RequireOperatorAsync(batch, ct);
            await RequireCancellableAsync(tranche, order, ct);
            int missing = 0, ordered = 0;
            foreach (var line in await db.DeliveryTrancheLines.Where(l => l.TrancheId == trancheId).Select(l => new { l.LineId, l.ConvertedCrabs }).ToListAsync(ct))
            {
                missing += await allocations.FillLineAsync(trancheId, line.LineId, allowSubstitution: true, ct);
                ordered += line.ConvertedCrabs;
            }
            if (missing > 0 && missing >= ordered * CancelShortageRatio && GradedStages.Contains(batch.Status))
            {
                await CancelByFarmAsync(tranche, order, req.Reason.Trim(), "trại thiếu cua", ct);
                return (order.OrderNo, false);
            }
            if (tranche.CancelRequestedAt is not null)
                throw new ConflictException("delivery.cancel_pending", "Yêu cầu huỷ đợt này đang chờ Quản trị viên duyệt.");
            tranche.CancelRequestedAt = tranche.UpdatedAt = clock.GetUtcNow();
            tranche.CancelRequestReason = req.Reason.Trim();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("delivery_tranche", trancheId, "request_cancel", null, new { order.OrderNo, tranche.Seq, reason = tranche.CancelRequestReason, missing }, ct);
            return (order.OrderNo, true);
        }, ct, IsolationLevel.Serializable);
        return await OrderDeliveriesAsync(orderNo, ct) with { CancelRequested = requested };
    }

    private async Task RequireCancellableAsync(DeliveryTranche tranche, SalesOrder order, CancellationToken ct)
    {
        // Đơn chưa cọc hoặc đã đóng thì không có cọc để hoàn.
        if (!OrderStatus.Allocatable.Contains(order.Status))
            throw new BusinessRuleException("delivery.order_not_open", "Đơn chưa xác nhận hoặc đã kết thúc.");
        if (tranche.Status is not ("Planned" or "Allocated"))
            throw new BusinessRuleException("delivery.tranche_not_open", "Chỉ huỷ được đợt chưa xuất.");
        if (await db.ShortageResponses.AnyAsync(s => s.TrancheId == tranche.DeliveryRecordId && s.Status == "Pending", ct))
            throw new ConflictException("delivery.shortage_response_pending", "Đợt đang chờ nhà đầu tư phản hồi thiếu size (24 giờ), không thể huỷ thủ công.");
    }

    private async Task CancelByFarmAsync(DeliveryTranche tranche, SalesOrder order, string reason, string cause, CancellationToken ct)
    {
        await CloseUnshippedAsync(tranche, order, $"Huỷ đợt giao: {reason}", cause, ct);
        await audit.WriteAsync("delivery_tranche", tranche.DeliveryRecordId, "cancel_shortage", null,
            new { order.OrderNo, tranche.Seq, reason, refund = tranche.ScheduleRefund }, ct);
        await ledger.FinalizeIfDoneAsync(order, clock.GetUtcNow(), ct);
    }

    /// <summary>Đóng đợt chưa xuất: huỷ chuyến, trả cua về tồn và hoàn ngay phần cọc của đợt.</summary>
    private async Task CloseUnshippedAsync(DeliveryTranche tranche, SalesOrder order, string releaseReason, string cause, CancellationToken ct)
    {
        var id = tranche.DeliveryRecordId;
        var now = clock.GetUtcNow();
        await db.Shipments.Where(s => s.TrancheId == id && s.Status == "Scheduled")
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Cancelled").SetProperty(s => s.UpdatedAt, now), ct);
        foreach (var a in await db.InventoryAllocations.Where(a => a.TrancheId == id && a.ReleasedAt == null).ToListAsync(ct))
            await allocations.ReleaseAsync(a, releaseReason, ct);
        await CloseTrancheAsync(tranche, order, cause, now, ct);
    }

    private async Task CloseTrancheAsync(DeliveryTranche tranche, SalesOrder order, string cause, DateTimeOffset now, CancellationToken ct)
    {
        tranche.Status = "Cancelled";
        tranche.ProposedAt = tranche.CancelRequestedAt = null;
        tranche.ScheduleVersion = null;
        tranche.ScheduleReplyDueAt = null;
        tranche.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await ledger.RefundLateTrancheAsync(order, tranche, await ledger.TrancheEstimateAsync(tranche.DeliveryRecordId, ct), now, ct, cause);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<TrancheCancellationResponse>> TrancheCancellationsAsync(CancellationToken ct)
    {
        var rows = await (from t in db.DeliveryTranches.AsNoTracking()
                          join o in db.SalesOrders.AsNoTracking() on t.OrderId equals o.OrderId
                          where t.CancelRequestedAt != null && (t.Status == "Planned" || t.Status == "Allocated") && OrderStatus.Allocatable.Contains(o.Status)
                          orderby t.CancelRequestedAt
                          select new { Tranche = t, Order = o, o.Batch.BatchCode, o.Batch.Operator.LegalName,
                              Crabs = db.DeliveryTrancheLines.Where(l => l.TrancheId == t.DeliveryRecordId).Sum(l => l.ConvertedCrabs),
                              Ready = db.InventoryAllocations.Count(a => a.TrancheId == t.DeliveryRecordId && a.ReleasedAt == null),
                              Others = db.DeliveryTranches.Any(x => x.OrderId == t.OrderId && x.DeliveryRecordId != t.DeliveryRecordId && x.Status != "Cancelled") }).ToListAsync(ct);
        var result = new List<TrancheCancellationResponse>();
        foreach (var r in rows)
        {
            var credit = Math.Max(0, await ledger.DepositCreditAsync(r.Order, ct));
            var refund = SalesLedger.ProportionalDepositRefund(r.Order.IsPrepaidResale ? r.Order.TotalAmount : r.Order.DepositAmount ?? 0, r.Order.EstimatedValue ?? r.Order.TotalAmount,
                await ledger.TrancheEstimateAsync(r.Tranche.DeliveryRecordId, ct), credit, !r.Others);
            result.Add(new(r.Tranche.DeliveryRecordId, r.Order.OrderNo, r.Tranche.Seq, r.BatchCode, r.LegalName, r.Order.RecipientName ?? "", r.Order.RecipientPhone ?? "",
                r.Crabs, r.Tranche.PromisedAt, r.Tranche.CancelRequestReason ?? "", (long)refund, r.Tranche.CancelRequestedAt!.Value, r.Ready));
        }
        return result;
    }

    public async Task<OrderDeliveriesResponse> DecideTrancheCancelAsync(long trancheId, ReturnDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var orderNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (tranche, order, _) = await LoadTrancheAsync(trancheId, ct);
            if (tranche.CancelRequestedAt is null)
                throw new ConflictException("delivery.cancel_not_pending", "Yêu cầu huỷ này không còn chờ duyệt. Vui lòng tải lại.");
            await RequireCancellableAsync(tranche, order, ct);
            await audit.WriteAsync("delivery_tranche", trancheId, "decide_cancel", null, new { req.Accept, decision = req.Decision.Trim(), tranche.CancelRequestReason }, ct);
            if (req.Accept) await CancelByFarmAsync(tranche, order, tranche.CancelRequestReason ?? req.Decision.Trim(), "trại huỷ đợt", ct);
            else
            {
                tranche.CancelRequestedAt = null;
                tranche.CancelRequestReason = req.Decision.Trim();
                tranche.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
            }
            return order.OrderNo;
        }, ct, IsolationLevel.Serializable);
        return await OrderDeliveriesAsync(orderNo, ct);
    }

    /// <summary>Khách huỷ đợt vì trại trễ (xem <see cref="DeliveryLateness"/>): hoàn đủ cọc của đợt. Cua đã lên xe thì chờ trại xác nhận về.</summary>
    public async Task<OrderDeliveriesResponse> CancelLateTrancheAsync(long trancheId, CancellationToken ct)
    {
        var orderNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (tranche, order, _) = await LoadTrancheAsync(trancheId, ct);
            if (order.CustomerId != me.UserId) throw new ForbiddenException("delivery.not_customer", "Chỉ người đặt đơn được huỷ đợt.");
            var now = clock.GetUtcNow();
            var late = await DeliveryLateness.ForOrdersAsync(db, parameters, [order.OrderId], now, ct);
            if (!late.TryGetValue(trancheId, out var state) || !state.CanCancel)
                throw new BusinessRuleException("delivery.not_late", "Đợt này chưa tính là trễ, trại đã tới, hoặc đang chờ bạn trả lời. Vui lòng tải lại.");
            var onTheWay = await db.Shipments.SingleOrDefaultAsync(s => s.TrancheId == trancheId && s.Status == "Dispatched", ct);
            if (onTheWay is null) await CloseUnshippedAsync(tranche, order, "Khách huỷ vì trại trễ hẹn", "trại trễ hẹn", ct);
            else
            {
                onTheWay.Status = "Refused";
                onTheWay.UpdatedAt = now;
                await CloseTrancheAsync(tranche, order, "trại trễ hẹn", now, ct);
            }
            await audit.WriteAsync("delivery_tranche", trancheId, "cancel_late", null,
                new { order.OrderNo, tranche.Seq, state.From, refund = tranche.ScheduleRefund, onTheWay = onTheWay?.ShipmentNo }, ct);
            await ledger.FinalizeIfDoneAsync(order, now, ct);
            return order.OrderNo;
        }, ct, IsolationLevel.Serializable);
        return await OrderDeliveriesAsync(orderNo, ct);
    }

    /// <summary>Trại chốt lại giờ giao đơn bao tiêu sau phân hạng, giữ đúng giờ khách đã hẹn. Muốn giờ khác thì đề nghị đổi lịch.</summary>
    public async Task ConfirmScheduleAsync(long trancheId, CancellationToken ct) => await db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var (tranche, order, batch) = await LoadTrancheAsync(trancheId, ct);
        await access.RequireOperatorAsync(batch, ct);
        if (!DeliveryLateness.NeedsConfirmation(tranche, order, batch))
            throw new ConflictException("schedule.closed", "Đợt này không cần chốt lại giờ giao.");
        var now = clock.GetUtcNow();
        if (DeliveryLateness.OpenProposal(tranche, now) != null)
            throw new ConflictException("delivery.schedule_pending", "Chờ người mua trả lời đề nghị đổi lịch.");
        if (AppointmentOf(tranche) < now.AddHours(MinimumNoticeHours))
            throw new BusinessRuleException("delivery.notice", "Giờ đang hẹn đã qua hoặc còn dưới 3 giờ. Hãy đề nghị người mua giờ mới.");
        tranche.PromisedAt = AppointmentOf(tranche);
        tranche.ScheduleConfirmedAt = tranche.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("delivery_tranche", trancheId, "schedule_confirmed", null, new { tranche.PromisedAt }, ct);
    }, ct, IsolationLevel.Serializable);

    /// <summary>Đang chờ khách trả lời giờ muộn hơn thì chưa giao được. Đề nghị giao sớm mà khách chưa trả lời thì rút lại, giao theo giờ cũ.</summary>
    private void KeepAppointment(DeliveryTranche tranche, string waiting)
    {
        if (DeliveryLateness.WaitsForBuyer(tranche, clock.GetUtcNow())) throw new ConflictException("delivery.schedule_pending", waiting);
        tranche.ProposedAt = null;
        tranche.ScheduleVersion = null;
    }

    public async Task<IReadOnlyList<OverdueCrabReturnResponse>> OverdueCrabReturnsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hours = (double)await parameters.GetOrDefaultAsync(ParamKeys.CrabReturnConfirmHours, 12m, now, ct);
        var before = now.AddHours(-hours);
        return (await (from s in db.Shipments.AsNoTracking()
                       join o in db.SalesOrders on s.OrderId equals o.OrderId
                       let waiting = db.InventoryAllocations.Count(a => a.TrancheId == s.TrancheId && a.Status == "Shipped" && a.ReleasedAt == null)
                       where (s.Status == "Refused" || s.Status == "Accepted") && s.UpdatedAt < before && waiting > 0
                       orderby s.UpdatedAt
                       select new { s.ShipmentNo, o.OrderNo, o.Batch.BatchCode, o.Batch.Operator.LegalName, waiting, Photo = s.ReturnPhotoUri != null, s.UpdatedAt }).ToListAsync(ct))
            .Select(x => new OverdueCrabReturnResponse(x.ShipmentNo, x.OrderNo, x.BatchCode, x.LegalName, x.waiting, x.Photo, x.UpdatedAt.AddHours(hours))).ToList();
    }

    // ---------- Ảnh của chuyến ----------

    private async Task<string> SaveShipmentPhotoAsync(string shipmentNo, IFormFile photo, string name, CancellationToken ct)
    {
        // Kiểm quyền trước khi ghi tệp để người ngoài không đẩy ảnh vào kho.
        var batch = await (from s in db.Shipments.AsNoTracking() join b in db.Batches on s.BatchId equals b.BatchId where s.ShipmentNo == shipmentNo select b)
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("delivery.shipment_not_found", "Không tìm thấy chuyến giao.");
        await access.RequireOperatorAsync(batch, ct);
        var image = await images.ReadAsync(photo, ct);
        await using var stream = new MemoryStream(image.Bytes, writable: false);
        return (await files.SaveAsync(stream, name + image.Extension, image.ContentType, $"shipments/{clock.GetUtcNow():yyyy/MM}", ct)).Uri;
    }

    public async Task<ShipmentResponse> SaveReturnPhotoAsync(string shipmentNo, IFormFile photo, CancellationToken ct)
    {
        var uri = await SaveShipmentPhotoAsync(shipmentNo, photo, "return", ct);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, _, _) = await LoadShipmentAsync(shipmentNo, ct);
            if (shipment.Status is not ("Accepted" or "Refused"))
                throw new BusinessRuleException("delivery.excluded_not_closed", "Chỉ đối soát cua trả hoặc thiếu sau khi chuyến đã nghiệm thu hoặc bị từ chối.");
            shipment.ReturnPhotoUri = uri; // không đổi UpdatedAt: hạn xác nhận cua về tính từ lúc chuyến đóng
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "return_photo", null, new { uri }, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    public async Task<(Stream Content, string ContentType)> ShipmentPhotoAsync(string shipmentNo, string which, CancellationToken ct)
    {
        var shipment = await db.Shipments.AsNoTracking().SingleOrDefaultAsync(s => s.ShipmentNo == shipmentNo, ct)
                       ?? throw new NotFoundException("delivery.shipment_not_found", "Không tìm thấy chuyến giao.");
        await RequireOrderViewerAsync(await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderId == shipment.OrderId, ct), ct);
        var uri = which switch { "arrival" => shipment.ArrivalPhotoUri, "return" => shipment.ReturnPhotoUri, _ => null }
                  ?? throw new NotFoundException("delivery.photo_not_found", "Không có ảnh này.");
        var type = Path.GetExtension(uri).ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        return (await files.OpenReadAsync(uri, ct), type);
    }
}
