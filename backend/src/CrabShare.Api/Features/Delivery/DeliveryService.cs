using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>
/// Giao hàng theo đợt (BR-161 – BR-168, BR-234): đơn vị thực hiện lập chuyến giao cho từng đợt, cân lần một khi xuất, cân lần hai khi nhận;
/// khách xác nhận biên bản nghiệm thu; tiền hàng theo kg nghiệm thu × giá mỗi kg của quy cách; cọc trừ dần trên cả đơn; phần còn lại trả qua VietQR.
/// Nền tảng ghi nhận và xác nhận kết quả, không quản lý xe và tuyến.
/// </summary>
public sealed partial class DeliveryService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    AllocationService allocations, SalesLedger ledger, PaymentRequestService payments, PlatformParameters parameters,
    IWorkflowEmailNotifier? emailNotifier = null, AlertService? alerts = null)
{
    // ---------- Người nuôi: đợt giao, chuyến giao ----------

    /// <summary>Các đợt giao của Lô kèm số con đã phân bổ theo từng dòng (BR-160, BR-234).</summary>
    public async Task<IReadOnlyList<TrancheStatusResponse>> TranchesAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var orders = await db.SalesOrders.AsNoTracking().Where(o => o.BatchId == batch.BatchId && (o.OrderType == "PreOrder" || (o.OrderType == "InvoicedSale" && o.SaleReason == "ForfeitResale" && o.DeliverySiteId != null && o.HoldExpiresAt != null)) &&
            (OrderStatus.Allocatable.Contains(o.Status) || o.Status == OrderStatus.Delivered || o.Status == OrderStatus.Completed)).ToListAsync(ct);
        var orderIds = orders.Select(o => o.OrderId).ToList();
        var tranches = await db.DeliveryTranches.AsNoTracking().Include(t => t.Lines).Where(t => orderIds.Contains(t.OrderId))
            .OrderBy(t => t.DueDate).ThenBy(t => t.Seq).ToListAsync(ct);
        var lines = await db.SalesOrderLines.AsNoTracking().Include(l => l.Spec).Where(l => orderIds.Contains(l.OrderId)).ToDictionaryAsync(l => l.SalesRecordId, ct);
        var trancheIds = tranches.Select(t => t.DeliveryRecordId).ToList();
        var counts = await db.InventoryAllocations.AsNoTracking().Where(a => a.TrancheId != null && trancheIds.Contains(a.TrancheId.Value) && a.ReleasedAt == null)
            .GroupBy(a => new { a.TrancheId, a.LineId }).Select(g => new { g.Key.TrancheId, g.Key.LineId, Count = g.Count(), Subs = g.Count(a => a.IsSubstitution) })
            .ToListAsync(ct);
        var shipments = await db.Shipments.AsNoTracking().Where(s => trancheIds.Contains(s.TrancheId) && s.Status != "Cancelled")
            .ToDictionaryAsync(s => s.TrancheId, ct);
        var byOrder = orders.ToDictionary(o => o.OrderId);
        var window = await WholesaleReceiveWindowAsync(clock.GetUtcNow(), ct);
        var maxEarly = await MaxEarlyDispatchAsync(clock.GetUtcNow(), ct);
        return tranches.Select(t =>
        {
            var o = byOrder[t.OrderId];
            var ship = shipments.GetValueOrDefault(t.DeliveryRecordId);
            var wholesale = SellingPolicy.IsWholesaleOrder(o);
            return new TrancheStatusResponse(t.DeliveryRecordId, o.OrderNo, o.Status, t.Seq, t.DueDate, t.Status, o.RecipientName, o.RecipientPhone, o.ShippingAddress,
                t.Lines.Select(l =>
                {
                    var c = counts.FirstOrDefault(x => x.TrancheId == t.DeliveryRecordId && x.LineId == l.LineId);
                    return new TrancheLineStatus(l.LineId, Wholesale.LineCode(lines[l.LineId].Spec.SpecCode, lines[l.LineId].MinGradeCode), l.ConvertedCrabs, c?.Count ?? 0, c?.Subs ?? 0, lines[l.LineId].PricePerKg);
                }).ToList(), ship?.ShipmentNo, ship?.Status, o.PlacedAt, o.DeliveryDistanceKm, DeliveryRange.RadiusOf(batch),
                o.OutsideRadius, o.DeliveryTerms, (long?)t.DeliveryFee, (long?)o.DeliveryFeeTotal, (long)(o.EstimatedValue ?? o.TotalAmount), (long?)o.DepositAmount, t.PromisedAt, t.ProposedAt, t.ScheduleReason, t.ScheduleVersion, o.BackupRecipientPhone, o.DeliveryBasisJson == null ? null : System.Text.Json.JsonSerializer.Deserialize<CrabShare.Api.Features.Sales.DeliveryBasis>(o.DeliveryBasisJson),
                wholesale ? window.OpenHour : null, wholesale ? window.CloseHour : null, wholesale ? window.MinuteStep : null, ship?.ArrivedAt, AppointmentOf(t) - maxEarly);
        }).ToList();
    }

    /// <summary>
    /// Lập chuyến giao cho một đợt (BR-164): bù cua còn thiếu từ tồn đã duyệt, cho phép thay cua cùng size hạng cao hơn (BR-160);
    /// phát mã QR cho đơn ở chuyến đầu (BR-162).
    /// </summary>
    public async Task<ShipmentResponse> CreateShipmentAsync(long trancheId, CreateShipmentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var notice = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (tranche, order, batch) = await LoadTrancheAsync(trancheId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (tranche.ProposedAt != null)
                throw new ConflictException("delivery.schedule_pending", "Chờ người mua trả lời đề nghị đổi lịch.");
            if (!OrderStatus.Allocatable.Contains(order.Status))
                throw new BusinessRuleException("delivery.order_not_open", "Đơn chưa xác nhận hoặc đã kết thúc.");
            if (tranche.Status is not ("Planned" or "Allocated"))
                throw new BusinessRuleException("delivery.tranche_not_open", "Đợt giao này đã xuất hoặc đã huỷ.");
            if (await db.Shipments.AnyAsync(s => s.TrancheId == trancheId && s.Status != "Cancelled", ct))
                throw new ConflictException("delivery.shipment_exists", "Đợt giao đã có chuyến giao (BR-164).");
            var deadline = AppointmentOf(tranche);
            var planningTime = clock.GetUtcNow();
            if (req.ScheduledAt <= planningTime || req.ScheduledAt >= deadline)
                throw new BusinessRuleException("delivery.departure_window", "Giờ xuất phải sau hiện tại và trước giờ người mua hẹn nhận.");
            if (deadline < planningTime.AddHours(MinimumNoticeHours))
                throw new BusinessRuleException("delivery.notice", "Cần lập chuyến trước giờ nhận ít nhất 3 giờ. Hãy đề nghị người mua xác nhận lịch mới.");
            await RequireDepartureNotTooEarlyAsync(deadline, req.ScheduledAt!.Value, planningTime, ct);
            var tl = await db.DeliveryTrancheLines.Where(l => l.TrancheId == trancheId).ToListAsync(ct);
            foreach (var l in tl) await allocations.FillLineAsync(trancheId, l.LineId, req.AllowSubstitution, ct);
            if (!await db.InventoryAllocations.AnyAsync(a => a.TrancheId == trancheId && a.ReleasedAt == null, ct))
                throw new BusinessRuleException("delivery.nothing_allocated", "Chưa có con cua nào đã duyệt hạng được phân bổ cho đợt này.");
            var now = clock.GetUtcNow();
            var prices = await db.SalesOrderLines.Where(l => l.OrderId == order.OrderId).ToDictionaryAsync(l => l.SalesRecordId, l => l.PricePerKg, ct);
            var shipment = new Shipment
            {
                ShipmentNo = Codes.New("CG", 10), OrderId = order.OrderId, TrancheId = trancheId, BatchId = batch.BatchId,
                ScheduledAt = req.ScheduledAt!.Value.ToUniversalTime(), TransportCondition = req.TransportCondition?.Trim(), Status = "Scheduled",
                CreatedBy = me.UserId, CreatedAt = now, UpdatedAt = now,
                Lines = tl.Select(l => new ShipmentLine { LineId = l.LineId, PricePerKg = prices[l.LineId] }).ToList(),
            };
            db.Shipments.Add(shipment);
            order.TraceCode ??= Codes.New("QR", 10);
            order.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "create", null, new { shipment.ShipmentNo, order.OrderNo, tranche.Seq, order.TraceCode }, ct);
            return (shipment.ShipmentNo, order.CustomerId, order.OrderNo, tranche.Seq, deadline);
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier != null)
            await emailNotifier.NotifyShipmentPlannedAsync(notice.CustomerId, notice.OrderNo, notice.Seq, notice.deadline, ct);
        return await ShipmentAsync(notice.ShipmentNo, ct);
    }

    /// <summary>Thiếu cua cho cả đợt: huỷ đợt, nhả phân bổ; đợt cuối thì chốt đơn và hoàn phần cọc chưa dùng (BR-160).</summary>
    public async Task<OrderDeliveriesResponse> CancelTrancheAsync(long trancheId, CancelTrancheRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var orderNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (tranche, order, batch) = await LoadTrancheAsync(trancheId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (tranche.Status is not ("Planned" or "Allocated"))
                throw new BusinessRuleException("delivery.tranche_not_open", "Chỉ huỷ được đợt chưa xuất.");
            if (await db.ShortageResponses.AnyAsync(s => s.TrancheId == trancheId && s.Status == "Pending", ct))
                throw new ConflictException("delivery.shortage_response_pending", "Đợt đang chờ nhà đầu tư phản hồi thiếu size (24 giờ), không thể huỷ thủ công.");
            if (await db.Shipments.AnyAsync(s => s.TrancheId == trancheId && s.Status == "Scheduled", ct))
                await db.Shipments.Where(s => s.TrancheId == trancheId && s.Status == "Scheduled")
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Cancelled"), ct);
            foreach (var a in await db.InventoryAllocations.Where(a => a.TrancheId == trancheId && a.ReleasedAt == null).ToListAsync(ct))
                await allocations.ReleaseAsync(a, $"Huỷ đợt giao: {req.Reason.Trim()}", ct);
            var now = clock.GetUtcNow();
            tranche.Status = "Cancelled";
            tranche.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("delivery_tranche", trancheId, "cancel_shortage", null, new { order.OrderNo, tranche.Seq, reason = req.Reason.Trim() }, ct);
            await ledger.FinalizeIfDoneAsync(order, now, ct);
            return order.OrderNo;
        }, ct, IsolationLevel.Serializable);
        return await OrderDeliveriesAsync(orderNo, ct);
    }

    /// <summary>Cân lần một khi xuất (BR-164): số con xuất của từng dòng bằng số con đã phân bổ; đơn chuyển Delivering ở đợt đầu.</summary>
    public async Task<ShipmentResponse> DispatchAsync(string shipmentNo, DispatchRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        foreach (var l in req.Lines) BatchService.Validate(l);
        var dispatched = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
            await access.RequireOperatorAsync(batch, ct);
            var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == shipment.TrancheId, ct);
            if (tranche.ProposedAt != null)
                throw new ConflictException("delivery.schedule_pending", "Chờ người mua xác nhận lịch giao.");
            if (await db.ShortageResponses.AnyAsync(s => s.TrancheId == shipment.TrancheId && s.Status == "Pending", ct))
                throw new ConflictException("delivery.shortage_response_pending", "Đợt đang chờ nhà đầu tư phản hồi thiếu size (24 giờ), chưa thể xuất chuyến.");
            if (shipment.Status != "Scheduled")
                throw new BusinessRuleException("delivery.not_scheduled", "Chuyến giao đã xuất hoặc đã huỷ.");
            var deadline = AppointmentOf(tranche);
            var now = clock.GetUtcNow();
            if (now >= deadline)
                throw new ConflictException("delivery.appointment_overdue", "Đã quá giờ hẹn nhận. Hãy đề nghị giờ mới và chờ người mua đồng ý trước khi xuất chuyến.");
            await RequireDepartureNotTooEarlyAsync(deadline, now, now, ct);
            if (shipment.ScheduledAt >= deadline)
                throw new ConflictException("delivery.invalid_departure", "Giờ xuất dự kiến phải trước giờ người mua hẹn nhận. Cần điều chỉnh lịch trước khi xuất.");
            var allocated = await db.InventoryAllocations.Where(a => a.TrancheId == shipment.TrancheId && a.ReleasedAt == null && a.Status == "Active").ToListAsync(ct);
            var packed = allocated.Select(a => a.CrabUnitId).ToList();
            if (await HarvestQcGate.CrabsUnderVerification(db, batch.BatchId).AnyAsync(id => packed.Contains(id), ct))
                throw new ConflictException("delivery.crab_under_verification",
                    "Đợt giao có con cua đã báo chết, đang chờ người kiểm kết luận. Kết luận xong mới xuất được chuyến.");
            if (!shipment.Lines.Select(l => l.LineId).Order().SequenceEqual(req.Lines.Select(l => l.LineId).Order()))
                throw new BusinessRuleException("delivery.dispatch_lines", "Mỗi quy cách cần đúng một dòng cân.");
            var weightRanges = await DispatchWeightRangesAsync(shipment.TrancheId, now, ct);
            foreach (var line in shipment.Lines)
            {
                var input = req.Lines.SingleOrDefault(l => l.LineId == line.LineId)
                            ?? throw new BusinessRuleException("delivery.line_missing", "Thiếu số liệu cân lần một của một dòng giao.");
                var count = allocated.Count(a => a.LineId == line.LineId);
                if (input.DispatchedCrabs != count)
                    throw new BusinessRuleException("delivery.dispatch_count", $"Số con xuất của dòng phải bằng số con đã phân bổ ({count}).");
                if ((input.DispatchedCrabs > 0) != (input.DispatchedKg > 0))
                    throw new BusinessRuleException("delivery.dispatch_kg", "Dòng có cua phải có kg xuất và ngược lại.");
                if (input.DispatchedKg != decimal.Round(input.DispatchedKg, 3))
                    throw new BusinessRuleException("delivery.weight_precision", "Nhập kg xuất đến 3 chữ số thập phân.");
                EnsureDispatchWeight(weightRanges.GetValueOrDefault(line.LineId), input.DispatchedKg);
            }
            var review = await db.ShipmentAgreements.FindAsync([shipment.DeliveryRecordId, "Dispatch"], ct);
            if (review != null)
            {
                var proposed = JsonSerializer.Deserialize<DispatchRequest>(review.RequestJson)!.Lines;
                if (review.Status != "Agreed" || proposed.Any(l => !req.Lines.Any(x => x.LineId == l.LineId &&
                    x.DispatchedCrabs == l.DispatchedCrabs && x.DispatchedKg == l.DispatchedKg)))
                    throw new ConflictException("delivery.dispatch_not_agreed", "Lượng xuất phải khớp phương án người mua đã đồng ý.");
            }
            else if (order.SaleReason == Wholesale.SaleReason || order.OrderType != "PreOrder")
            {
                var scarcity = Compare(await PortionsAsync(shipment.TrancheId, ct),
                    req.Lines.ToDictionary(l => l.LineId, l => (l.DispatchedCrabs, l.DispatchedKg)));
                if (scarcity.MissingValue > 0)
                {
                    review = db.ShipmentAgreements.Add(new ShipmentAgreement { ShipmentId = shipment.DeliveryRecordId, Stage = "Dispatch",
                        SubmittedAt = clock.GetUtcNow(), SubmittedBy = me.UserId, RequestJson = JsonSerializer.Serialize(req),
                        ShortagePct = scarcity.Percent }).Entity;
                    if (scarcity.CanRefuse) await CancelShortShipmentAsync(shipment, order, review, ct);
                    else await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "close_available_quantity", null, new { review.Status, review.ShortagePct }, ct);
                    return (order.CustomerId, order.OrderNo, shipment.ShipmentNo, batch.BatchCode, Count: 0, totalKg: 0m);
                }
            }
            foreach (var line in shipment.Lines)
            {
                var input = req.Lines.Single(l => l.LineId == line.LineId);
                line.DispatchedCrabs = input.DispatchedCrabs;
                line.DispatchedKg = input.DispatchedKg;
            }
            foreach (var a in allocated)
            {
                a.Status = "Shipped";
                var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == a.CrabUnitId, ct);
                crab.InventoryStatus = "Shipped";
                crab.UpdatedAt = now;
                db.InventoryEvents.Add(new InventoryEvent
                {
                    CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = "Shipped", OccurredAt = now, Source = "App", ActorId = me.UserId,
                    Reason = shipment.ShipmentNo, CreatedAt = now,
                });
            }
            // Quyết định 4A: xuất thật sự mới rời hộp, không đợi khách xác nhận đã nhận.
            await BoxLinks.CloseAsync(db, allocated.Select(a => a.CrabUnitId).ToList(), "Harvested", now, ct);
            shipment.Status = "Dispatched";
            shipment.DispatchedAt = shipment.UpdatedAt = now;
            if (req.TransportCondition is { } condition) shipment.TransportCondition = condition.Trim();
            tranche.Status = "Dispatched";
            tranche.UpdatedAt = now;
            var previous = order.Status;
            if (order.Status == PreorderStatus.Confirmed)
            {
                order.Status = OrderStatus.Delivering;
                order.ShippedAt = now;
            }
            order.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            var totalKg = shipment.Lines.Sum(l => l.DispatchedKg ?? 0);
            await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "dispatch", new { orderStatus = previous },
                new { shipment.Status, crabs = allocated.Count, kg = totalKg, orderStatus = order.Status }, ct);
            return (order.CustomerId, order.OrderNo, shipment.ShipmentNo, batch.BatchCode, allocated.Count, totalKg);
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier is not null && dispatched.Count > 0)
            await emailNotifier.NotifyShipmentDispatchedAsync(dispatched.CustomerId, dispatched.OrderNo, dispatched.ShipmentNo,
                dispatched.BatchCode, dispatched.Count, dispatched.totalKg, ct);
        return await ShipmentAsync(shipmentNo, ct);
    }

    /// <summary>Trại tự giao: xe tới điểm hẹn thì người nuôi báo cho khách ra nhận, từ lúc này mới cân lần hai được. Bấm lại không đổi giờ đã ghi.</summary>
    public async Task<ShipmentResponse> ArriveAsync(string shipmentNo, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, _, batch) = await LoadShipmentAsync(shipmentNo, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (shipment.Status != "Dispatched")
                throw new BusinessRuleException("delivery.not_dispatched", "Chuyến giao chưa xuất hoặc đã nghiệm thu.");
            if (shipment.ArrivedAt is not null) return;
            shipment.ArrivedAt = shipment.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "arrive", null, new { shipment.ArrivedAt }, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    /// <summary>Cân lần hai khi nhận (BR-165): người nuôi ghi số con nhận, kg nhận, số con và kg chấp nhận; hao hụt vận chuyển chỉ ghi lại.</summary>
    public async Task<ShipmentResponse> RecordReceiptAsync(string shipmentNo, ReceiptRequest req, CancellationToken ct, ShipmentReplyRequest? reply = null)
    {
        await RecordReceiptCoreAsync(shipmentNo, req, reply, auto: false, ct);
        return await ShipmentAsync(shipmentNo, ct);
    }

    /// <param name="auto">Trại im lặng quá hạn: hệ thống trả lời thay, không có người bấm nên không kiểm quyền và để trống người trả lời.</param>
    private async Task RecordReceiptCoreAsync(string shipmentNo, ReceiptRequest req, ShipmentReplyRequest? reply, bool auto, CancellationToken ct)
    {
        var recorded = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
            if (!auto) await access.RequireOperatorAsync(batch, ct);
            if (shipment.Status != "Dispatched")
                throw new BusinessRuleException("delivery.not_dispatched", "Chuyến giao chưa xuất hoặc đã nghiệm thu.");
            var review = await db.ShipmentAgreements.FindAsync([shipment.DeliveryRecordId, "Receipt"], ct);
            if (reply != null)
            {
                review = await PendingReviewAsync(shipment, "Receipt", reply, ct);
                var submission = JsonSerializer.Deserialize<BuyerReceiptRequest>(review.RequestJson)!;
                req = submission.Receipt;
                SetReply(review, reply, "Agreed", auto);
                if (submission.RefuseTranche)
                {
                    await CancelShortShipmentAsync(shipment, order, review, ct);
                    return (order.CustomerId, order.OrderNo, shipment.ShipmentNo, batch.BatchCode, AcceptedCrabs: 0, AcceptedKg: 0m, batch.BatchId, LossAlert: (string?)null);
                }
            }
            else if (review != null)
                throw new ConflictException("delivery.customer_review", "Hãy phản hồi số liệu của người mua trên cùng biên bản.");
            else if (shipment.ArrivedAt is null)
                throw new BusinessRuleException("delivery.not_arrived", "Bấm Đã tới điểm hẹn trước, rồi cân lần hai cùng khách.");
            BatchService.Validate(req);
            ValidateReceiptLines(shipment, req);
            var acceptance = await db.DeliveryAcceptances.SingleOrDefaultAsync(a => a.ShipmentId == shipment.DeliveryRecordId, ct);
            if (acceptance is { Status: not "Pending" })
                throw new ConflictException("delivery.acceptance_closed", "Biên bản nghiệm thu đã chốt.");
            var discrepancy = false;
            foreach (var line in shipment.Lines)
            {
                var input = req.Lines.SingleOrDefault(l => l.LineId == line.LineId)
                            ?? throw new BusinessRuleException("delivery.line_missing", "Thiếu số liệu cân lần hai của một dòng giao.");
                if (input.ReceivedCrabs > (line.DispatchedCrabs ?? 0) || input.AcceptedCrabs > input.ReceivedCrabs || input.AcceptedKg > input.ReceivedKg)
                    throw new BusinessRuleException("delivery.receipt_invalid", "Số nhận không vượt số xuất; số chấp nhận không vượt số nhận.");
                if ((input.AcceptedCrabs > 0) != (input.AcceptedKg > 0))
                    throw new BusinessRuleException("delivery.receipt_kg", "Dòng có cua chấp nhận phải có kg chấp nhận và ngược lại.");
                discrepancy |= input.ReceivedCrabs != line.DispatchedCrabs || input.AcceptedCrabs != input.ReceivedCrabs;
                line.ReceivedCrabs = input.ReceivedCrabs;
                line.ReceivedKg = decimal.Round(input.ReceivedKg, 3);
                line.AcceptedCrabs = input.AcceptedCrabs;
                line.AcceptedKg = decimal.Round(input.AcceptedKg, 3);
                line.RejectedCrabs = input.ReceivedCrabs - input.AcceptedCrabs;
                line.GoodsValue = SalesLedger.Money(line.AcceptedKg.Value * line.PricePerKg);
            }
            if (discrepancy && string.IsNullOrWhiteSpace(req.DiscrepancyReason))
                throw new BusinessRuleException("delivery.reason_required", "Có chênh lệch số con giữa xuất, nhận và chấp nhận: ghi lý do (BR-165).");
            var loss = await TransportLossAsync(shipment, clock.GetUtcNow(), ct);
            // Số liệu người mua gửi mà trại đồng ý thì không bắt trại ghi thêm lý do, nhưng vẫn báo Quản trị.
            if (loss.Over && reply == null && string.IsNullOrWhiteSpace(req.DiscrepancyReason))
                throw new BusinessRuleException("delivery.transport_loss_reason_required",
                    $"Cân lần hai hụt {Pct(loss.WorstPct)}% so với cân lần một, vượt ngưỡng {Pct(loss.LimitPct)}%: ghi lý do hao hụt (BR-165).");
            var rejectedCodes = NormalizeCodes(req.RejectedCrabCodes);
            var missingCodes = NormalizeCodes(req.MissingCrabCodes);
            if (rejectedCodes.Intersect(missingCodes).Any()) throw new BusinessRuleException("delivery.duplicate_crab", "Một mã cua chỉ có một tình trạng.");
            var excluded = rejectedCodes.Concat(missingCodes).ToList();
            var shipped = await (from a in db.InventoryAllocations join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                                 where a.TrancheId == shipment.TrancheId && a.Status == "Shipped" && excluded.Contains(c.CrabCode)
                                 select new { a.LineId, c.CrabCode }).ToListAsync(ct);
            if (shipped.Count != excluded.Count)
                throw new BusinessRuleException("delivery.rejected_not_shipped", "Mã cua bị từ chối hoặc thiếu phải thuộc chuyến giao này.");
            foreach (var l in shipment.Lines)
            {
                var codes = shipped.Where(x => x.LineId == l.LineId).Select(x => x.CrabCode).ToList();
                if (codes.Count(rejectedCodes.Contains) != l.RejectedCrabs ||
                    codes.Count(missingCodes.Contains) != l.DispatchedCrabs - l.ReceivedCrabs)
                    throw new BusinessRuleException("delivery.codes_unresolved", "Cần đối chiếu mã của cua thiếu và cua trả theo đúng quy cách trước khi chốt số liệu.");
            }
            var now = clock.GetUtcNow();
            acceptance ??= db.DeliveryAcceptances.Add(new DeliveryAcceptance
            {
                ShipmentId = shipment.DeliveryRecordId, OrderId = order.OrderId, TrancheId = shipment.TrancheId, CreatedAt = now,
            }).Entity;
            var tranche = await db.DeliveryTranches.AsNoTracking().SingleAsync(t => t.DeliveryRecordId == shipment.TrancheId, ct);
            acceptance.ExcludedCodesJson = JsonSerializer.Serialize(excluded);
            acceptance.AcceptedCrabs = shipment.Lines.Sum(l => l.AcceptedCrabs ?? 0);
            acceptance.AcceptedKg = shipment.Lines.Sum(l => l.AcceptedKg ?? 0);
            acceptance.RejectedCrabs = shipment.Lines.Sum(l => l.RejectedCrabs ?? 0);
            acceptance.DeliveryFee = acceptance.AcceptedCrabs > 0 && tranche.DeliveryFee is > 0 ? tranche.DeliveryFee : null;
            var note = req.DiscrepancyReason?.Trim();
            if (rejectedCodes.Count > 0) note = $"{note} (từ chối: {string.Join(", ", rejectedCodes)})".Trim();
            acceptance.DiscrepancyReason = string.IsNullOrEmpty(note) ? null : note.Length > 300 ? note[..300] : note;
            acceptance.Status = "Pending";
            // Cột bắt buộc có người ghi: hệ thống chốt thay thì đứng tên chủ trại, còn review.ReplyBy để trống để biết là tự động.
            acceptance.OperatorRecordedBy = auto
                ? await db.OperatorMembers.Where(m => m.OperatorId == batch.OperatorId).OrderBy(m => m.MemberRole == "Owner" ? 0 : 1).ThenBy(m => m.UserId).Select(m => m.UserId).FirstAsync(ct)
                : me.UserId;
            acceptance.OperatorRecordedAt = acceptance.UpdatedAt = now;
            shipment.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "record_receipt", null,
                new { acceptance.AcceptedCrabs, acceptance.AcceptedKg, acceptance.RejectedCrabs, rejected = rejectedCodes }, ct);
            var lossAlert = loss.Over
                ? $"Chuyến {shipment.ShipmentNo} (đơn {order.OrderNo}): cân lần hai hụt {Pct(loss.WorstPct)}% so với cân lần một, vượt ngưỡng {Pct(loss.LimitPct)}%. Lý do: {acceptance.DiscrepancyReason ?? "theo số liệu người mua"}"
                : null;
            // Khách tự nhập số cân, trại vừa đồng ý: hai bên đã thống nhất nên chốt luôn và sang bước trả phần còn lại.
            if (reply is not null) await ConfirmCoreAsync(shipmentNo, agreedBy: review!.SubmittedBy, auto: false, ct, farmSilent: auto);
            return (order.CustomerId, order.OrderNo, shipment.ShipmentNo, batch.BatchCode, acceptance.AcceptedCrabs, acceptance.AcceptedKg, batch.BatchId,
                LossAlert: lossAlert is { Length: > 300 } ? lossAlert[..300] : lossAlert);
        }, ct, IsolationLevel.Serializable);
        if (alerts is not null && recorded.LossAlert is { } message)
            await alerts.RaiseAsync(recorded.BatchId, AlertType.TransportLoss, AlertSeverity.High, message, TimeSpan.FromHours(24), ct);
        if (emailNotifier is not null && reply is null && recorded.AcceptedCrabs > 0)
            await emailNotifier.NotifyReceiptRecordedForAcceptanceAsync(recorded.CustomerId, recorded.OrderNo, recorded.ShipmentNo,
                recorded.BatchCode, recorded.AcceptedCrabs, recorded.AcceptedKg, ct);
    }

    // ---------- Khách: nghiệm thu ----------

    /// <summary>
    /// Khách xác nhận biên bản nghiệm thu (BR-165, BR-166): tiền hàng = Σ kg nghiệm thu × giá mỗi kg; trừ cọc còn lại; phần còn lại trả qua VietQR
    /// trong hạn (BR-168). Mỗi đợt có một hoá đơn (BR-170, BR-171).
    /// </summary>
    public async Task<ShipmentResponse> ConfirmAcceptanceAsync(string shipmentNo, CancellationToken ct)
    {
        await db.InTransactionAsync(() => ConfirmCoreAsync(shipmentNo, agreedBy: null, auto: false, ct), ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    /// <summary>
    /// Khách không xác nhận biên bản trại đã ghi trong hạn <see cref="ParamKeys.AcceptanceConfirmHours"/> và không gửi biên bản riêng:
    /// hệ thống xác nhận theo biên bản đang chờ để chuyến, đơn và quyết toán Lô không bị treo. Gọi từ việc định kỳ.
    /// </summary>
    public async Task<int> AutoConfirmOverdueAcceptancesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hours = await parameters.GetIntAsync(ParamKeys.AcceptanceConfirmHours, now, ct);
        var due = await (from a in db.DeliveryAcceptances
                         join s in db.Shipments on a.ShipmentId equals s.DeliveryRecordId
                         where a.Status == "Pending" && s.Status == "Dispatched" && a.OperatorRecordedAt < now.AddHours(-hours)
                               && !db.ShipmentAgreements.Any(r => r.ShipmentId == s.DeliveryRecordId && r.Stage == "Receipt" && r.Status != "Agreed")
                         select s.ShipmentNo).Take(100).ToListAsync(ct);
        var count = 0;
        foreach (var no in due)
        {
            try
            {
                await db.InTransactionAsync(() => ConfirmCoreAsync(no, agreedBy: null, auto: true, ct), ct, IsolationLevel.Serializable);
                count++;
            }
            catch (Exception e) when (e is BusinessRuleException or ConflictException)
            {
                // Trạng thái đã đổi giữa lúc đọc và lúc khoá (khách vừa xác nhận, từ chối, gửi biên bản): bỏ qua, lượt sau xét lại.
                db.ChangeTracker.Clear();
            }
        }
        return count;
    }

    /// <summary>
    /// Khách đã nhập số cân mà trại không trả lời trong hạn <see cref="ParamKeys.AcceptanceConfirmHours"/>: tính là trại đồng ý (chốt 23/12/2026),
    /// tính tiền theo số khách nhập và mở hạn trả phần còn lại. Yêu cầu trả cả chuyến kéo theo hoàn cọc nên chuyển Quản trị viên quyết. Gọi từ việc định kỳ.
    /// </summary>
    public async Task<int> SettleOverdueReceiptsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var pending = await (from r in db.ShipmentAgreements.AsNoTracking()
                             join s in db.Shipments on r.ShipmentId equals s.DeliveryRecordId
                             where r.Stage == "Receipt" && r.Status == "Pending" && s.Status == "Dispatched"
                             orderby r.SubmittedAt
                             select new { s.ShipmentNo, Review = r }).ToListAsync(ct);
        var count = 0;
        foreach (var x in pending)
        {
            if (await ReplyDueAtAsync(x.Review, ct) is not { } due || due > now) continue;
            try
            {
                if (ReturnsAll(x.Review))
                {
                    await EscalateReturnAsync(x.ShipmentNo, x.Review.SubmittedAt, ct);
                    count++;
                    continue;
                }
                await RecordReceiptCoreAsync(x.ShipmentNo, new ReceiptRequest(), new ShipmentReplyRequest { Agree = true, SubmittedAt = x.Review.SubmittedAt }, auto: true, ct);
                count++;
            }
            catch (Exception e) when (e is BusinessRuleException or ConflictException)
            {
                // Trại vừa trả lời giữa lúc đọc và lúc khoá: bỏ qua.
                db.ChangeTracker.Clear();
            }
        }
        return count;
    }

    private static bool ReturnsAll(ShipmentAgreement r) => r.Stage == "Receipt" && JsonSerializer.Deserialize<BuyerReceiptRequest>(r.RequestJson)!.RefuseTranche;

    /// <summary>Hạn trại trả lời khách; null khi không chờ trại.</summary>
    private async Task<DateTimeOffset?> ReplyDueAtAsync(ShipmentAgreement r, CancellationToken ct) =>
        r is { Stage: "Receipt", Status: "Pending" }
            ? r.SubmittedAt.AddHours(await parameters.GetIntAsync(ParamKeys.AcceptanceConfirmHours, r.SubmittedAt, ct)) : null;

    private async Task ConfirmCoreAsync(string shipmentNo, long? agreedBy, bool auto, CancellationToken ct, bool farmSilent = false)
    {
        {
            await audit.LockAsync(ct);
            var (shipment, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
            if (!auto && agreedBy is null && order.CustomerId != me.UserId)
                throw new ForbiddenException("delivery.not_customer", "Chỉ khách của đơn xác nhận nghiệm thu.");
            if (await db.ShipmentAgreements.AnyAsync(r => r.ShipmentId == shipment.DeliveryRecordId && r.Stage == "Receipt" && r.Status != "Agreed", ct))
                throw new ConflictException("delivery.pending_review", "Biên bản đang chờ trại phản hồi hoặc đối soát.");
            var acceptance = await db.DeliveryAcceptances.SingleOrDefaultAsync(a => a.ShipmentId == shipment.DeliveryRecordId, ct);
            if (shipment.Status != "Dispatched" || acceptance is not { Status: "Pending" })
                throw new BusinessRuleException("delivery.acceptance_not_ready", "Chưa có biên bản nghiệm thu chờ xác nhận.");
            var now = clock.GetUtcNow();
            var goods = shipment.Lines.Sum(l => l.GoodsValue ?? 0);
            var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == shipment.TrancheId, ct);
            var deliveryFee = acceptance.AcceptedCrabs > 0 ? tranche.DeliveryFee.GetValueOrDefault() : 0;
            var prior = await db.ShipmentAgreements.FindAsync([shipment.DeliveryRecordId, "Dispatch"], ct);
            // Khoản hỗ trợ giao thiếu đã bỏ (20/12/2026): chỉ phương án cũ đã đồng ý trước đó mới còn số tiền này.
            if (prior?.Status == "Agreed") goods -= Math.Min(goods, prior.SupportAmount);
            var totalPayable = goods + deliveryFee;
            var credit = await ledger.DepositCreditAsync(order, ct);
            if (order.IsPrepaidResale) totalPayable = Math.Min(totalPayable, await ledger.TranchePrepaymentAsync(tranche.DeliveryRecordId, ct));
            // Đơn chia đợt: mỗi đợt chỉ trừ phần cọc của mình, để đợt sau vẫn còn cọc nếu khách đổi ý. Đợt cuối trừ hết phần còn lại.
            if (!order.IsPrepaidResale) credit = await TrancheDepositShareAsync(order, tranche.DeliveryRecordId, credit, ct);
            var applied = Math.Min(Math.Max(credit, 0), totalPayable);
            acceptance.Status = "Confirmed";
            acceptance.CustomerConfirmedBy = auto ? null : agreedBy ?? me.UserId;
            acceptance.CustomerConfirmedAt = acceptance.UpdatedAt = now;
            acceptance.GoodsValue = goods;
            acceptance.DeliveryFee = deliveryFee > 0 ? deliveryFee : null;
            acceptance.DepositApplied = applied;
            acceptance.BalanceDue = totalPayable - applied;
            shipment.UpdatedAt = tranche.UpdatedAt = now;
            // Còn phải trả thì chưa tính là đã giao: trại giữ cua cho tới khi tiền về (chốt 23/12/2026).
            // Hệ thống tự chốt thay một bên im lặng thì hai bên không còn đứng cạnh nhau, nên hạn trả tính bằng giờ.
            if (acceptance.BalanceDue > 0)
            {
                acceptance.BalanceDueAt = auto || farmSilent
                    ? now.AddHours(await parameters.GetIntAsync(ParamKeys.BalancePaymentHours, now, ct))
                    : now.AddMinutes(await HandoverMinutesAsync(now, ct));
                var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId, ct);
                var created = await payments.CreateAsync(PaymentPurposes.PreOrderBalance, acceptance.BalanceDue.Value, account.BatchRecordId,
                    account.ProviderAccountNo, await ledger.HandoverClosesAtAsync(acceptance.BalanceDueAt.Value, ct), PaymentTarget.ForOrder(order), null, ct);
                created.Request.TrancheId = tranche.DeliveryRecordId;
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("delivery_acceptance", acceptance.DeliveryRecordId, auto ? "auto_confirm_overdue" : "confirm", new { status = "Pending" },
                new { goods = (long)goods, deliveryFee = (long)deliveryFee, applied = (long)applied, balance = (long)acceptance.BalanceDue!.Value, acceptance.BalanceDueAt }, ct);
            if (acceptance.BalanceDue == 0) await ledger.HandOverAsync(order, acceptance, now, ct);
        }
    }

    private async Task<int> HandoverMinutesAsync(DateTimeOffset now, CancellationToken ct)
        => (int)await parameters.GetOrDefaultAsync(ParamKeys.HandoverPaymentMinutes, 30m, now, ct);

    /// <summary>Hết hạn trả tiền tại điểm hẹn mà khách chưa trả: người nuôi chờ thêm một lượt, mã chuyển khoản cũ dùng tiếp.</summary>
    public async Task<ShipmentResponse> WaitForPaymentAsync(string shipmentNo, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (_, acceptance, _) = await HeldShipmentAsync(shipmentNo, ct);
            var now = clock.GetUtcNow();
            var before = acceptance.BalanceDueAt!.Value;
            var due = now.AddMinutes(await HandoverMinutesAsync(now, ct));
            if (due <= before) return;
            acceptance.BalanceDueAt = due;
            acceptance.UpdatedAt = now;
            var closes = await ledger.HandoverClosesAtAsync(due, ct);
            foreach (var r in await db.PaymentRequests.Where(r => r.TrancheId == acceptance.TrancheId && r.Purpose == PaymentPurposes.PreOrderBalance && r.Status == "Pending").ToListAsync(ct))
            {
                r.ExpiresAt = closes;
                r.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("delivery_acceptance", acceptance.DeliveryRecordId, "handover_wait", new { balanceDueAt = before }, new { acceptance.BalanceDueAt }, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    /// <summary>Quá hạn trả tiền tại điểm hẹn: người nuôi mang cua về, khách mất cọc và không nợ gì vì chưa nhận cua.</summary>
    public async Task<ShipmentResponse> TakeBackUnpaidAsync(string shipmentNo, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, acceptance, order) = await HeldShipmentAsync(shipmentNo, ct);
            var now = clock.GetUtcNow();
            if (acceptance.BalanceDueAt > now)
                throw new BusinessRuleException("delivery.payment_not_due", "Khách còn hạn trả tiền. Hết hạn mà chưa trả thì bạn mới mang cua về được.");
            await ledger.ForfeitAsync(order, $"Khách không trả tiền khi nhận chuyến {shipment.ShipmentNo}, trại mang cua về", now, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    /// <summary>Chuyến đã chốt số cân, trại còn giữ cua chờ khách trả tiền.</summary>
    private async Task<(Shipment Shipment, DeliveryAcceptance Acceptance, SalesOrder Order)> HeldShipmentAsync(string shipmentNo, CancellationToken ct)
    {
        var (shipment, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
        await access.RequireOperatorAsync(batch, ct);
        var acceptance = await SalesLedger.AwaitingPayment(db).SingleOrDefaultAsync(a => a.ShipmentId == shipment.DeliveryRecordId, ct)
            ?? throw new ConflictException("delivery.not_awaiting_payment", "Chuyến này không còn chờ khách trả tiền. Vui lòng tải lại.");
        return (shipment, acceptance, order);
    }

    /// <summary>Phần cọc trừ vào một đợt, theo tỷ trọng giá trị ước tính của đợt. Không còn đợt nào chờ giao thì trừ hết cọc còn lại.</summary>
    private async Task<decimal> TrancheDepositShareAsync(SalesOrder order, long trancheId, decimal credit, CancellationToken ct)
    {
        var othersOpen = await db.DeliveryTranches.AnyAsync(t => t.OrderId == order.OrderId && t.DeliveryRecordId != trancheId
            && (t.Status == "Planned" || t.Status == "Allocated" || t.Status == "Dispatched")
            && !db.DeliveryAcceptances.Any(a => a.TrancheId == t.DeliveryRecordId && a.Status == "Confirmed"), ct);
        if (!othersOpen) return credit;
        var portion = await (from tl in db.DeliveryTrancheLines
                             join l in db.SalesOrderLines on tl.LineId equals l.SalesRecordId
                             where tl.TrancheId == trancheId && l.ConvertedCrabs > 0
                             select l.EstimatedValue * tl.ConvertedCrabs / l.ConvertedCrabs).SumAsync(ct);
        return SalesLedger.ProportionalDepositRefund(order.DepositAmount ?? 0, order.EstimatedValue ?? order.TotalAmount, portion, credit);
    }

    /// <summary>
    /// Đơn đã mất cọc mà chuyến đã nhận chưa trả đủ: cấp mã chuyển khoản mới cho số còn nợ, hạn của mã là <see cref="ParamKeys.BalancePaymentHours"/>.
    /// Mã đang chờ còn hạn thì dùng lại. Nhận tới khi Lô công bố quyết toán (<see cref="SalesLedger.AcceptsDebtAsync"/>).
    /// </summary>
    public async Task<ShipmentResponse> RequestDebtPaymentAsync(string shipmentNo, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
            if (order.CustomerId != me.UserId)
                throw new ForbiddenException("delivery.not_customer", "Chỉ người mua của đơn trả khoản nợ này.");
            var debt = await SalesLedger.UnpaidDebts(db).SingleOrDefaultAsync(a => a.ShipmentId == shipment.DeliveryRecordId, ct)
                       ?? throw new BusinessRuleException("delivery.no_debt", "Chuyến này không có khoản nợ quá hạn.");
            if (!await SalesLedger.AcceptsDebtAsync(db, batch.BatchId, ct))
                throw new BusinessRuleException("delivery.debt_closed", "Lô đã công bố quyết toán nên không nhận trả nợ trên web nữa.");
            var now = clock.GetUtcNow();
            var amount = debt.BalanceDue!.Value;
            var codes = await db.PaymentRequests.Where(r => r.TrancheId == debt.TrancheId && r.Purpose == PaymentPurposes.PreOrderBalance && r.Status == "Pending")
                .ToListAsync(ct);
            if (codes.Any(r => r.ExpiresAt > now && r.Amount == amount)) return;
            foreach (var r in codes) { r.Status = r.ExpiresAt > now ? "Cancelled" : "Expired"; r.UpdatedAt = now; }
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId, ct);
            var expiresAt = now.AddHours(await parameters.GetIntAsync(ParamKeys.BalancePaymentHours, now, ct));
            var created = await payments.CreateAsync(PaymentPurposes.PreOrderBalance, amount, account.BatchRecordId, account.ProviderAccountNo, expiresAt,
                PaymentTarget.ForOrder(order), null, ct);
            created.Request.TrancheId = debt.TrancheId;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("delivery_acceptance", debt.DeliveryRecordId, "debt_payment_code", null,
                new { created.Request.ReferenceCode, amount = (long)amount, expiresAt }, now, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    /// <summary>Khách từ chối nhận hàng (BR-169): mất cọc, cua quay về tồn để bán lại qua đơn có hoá đơn.</summary>
    public async Task<ShipmentResponse> RefuseAsync(string shipmentNo, RefuseDeliveryRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, order, _) = await LoadShipmentAsync(shipmentNo, ct);
            if (order.CustomerId != me.UserId)
                throw new ForbiddenException("delivery.not_customer", "Chỉ khách của đơn từ chối nhận.");
            if (order.IsPrepaidResale)
                throw new BusinessRuleException("resale.change_of_mind", "Gói bán lại đã thanh toán. Hãy báo vấn đề khi nhận nếu trại giao sai cam kết.");
            if (shipment.Status != "Dispatched")
                throw new BusinessRuleException("delivery.not_dispatched", "Chỉ từ chối được chuyến đang giao.");
            // Quản trị viên đã kết luận trại không có lỗi thì khách vẫn được bỏ hàng, nhưng mất cọc.
            if (await db.ShipmentAgreements.AnyAsync(r => r.ShipmentId == shipment.DeliveryRecordId && r.Stage == "Receipt" && r.Status != "ReturnDenied", ct))
                throw new ConflictException("delivery.has_review", "Đợt này có biên bản nhận hàng; xử lý trong biên bản để bảo toàn cọc.");
            var now = clock.GetUtcNow();
            var acceptance = await db.DeliveryAcceptances.SingleOrDefaultAsync(a => a.ShipmentId == shipment.DeliveryRecordId, ct);
            if (acceptance is not null) { acceptance.Status = "Refused"; acceptance.UpdatedAt = now; }
            await ledger.ForfeitAsync(order, $"Khách từ chối nhận chuyến {shipment.ShipmentNo}: {req.Reason.Trim()}", now, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    // ---------- Đọc ----------

    public async Task<ShipmentResponse> ShipmentAsync(string shipmentNo, CancellationToken ct)
    {
        var shipment = await db.Shipments.AsNoTracking().Include(s => s.Lines).SingleOrDefaultAsync(s => s.ShipmentNo == shipmentNo, ct)
                       ?? throw new NotFoundException("delivery.shipment_not_found", "Không tìm thấy chuyến giao.");
        var order = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderId == shipment.OrderId, ct);
        await RequireOrderViewerAsync(order, ct);
        return await ShipmentResponseAsync(shipment, order, ct);
    }

    public async Task<OrderDeliveriesResponse> OrderDeliveriesAsync(string orderNo, CancellationToken ct)
    {
        var order = await db.SalesOrders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNo == orderNo, ct)
                    ?? throw new NotFoundException("preorder.not_found", "Không tìm thấy đơn.");
        await RequireOrderViewerAsync(order, ct);
        var shipments = await db.Shipments.AsNoTracking().Include(s => s.Lines).Where(s => s.OrderId == order.OrderId).OrderBy(s => s.CreatedAt).ToListAsync(ct);
        var list = new List<ShipmentResponse>();
        foreach (var s in shipments) list.Add(await ShipmentResponseAsync(s, order, ct));
        var seqs = await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId).ToDictionaryAsync(t => t.DeliveryRecordId, t => (int)t.Seq, ct);
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == order.BatchId, ct);
        var invoices = await InvoicesAsync(order.OrderId, seqs, ct);
        var applied = await db.DeliveryAcceptances.Where(a => a.OrderId == order.OrderId && a.Status == "Confirmed").SumAsync(a => (decimal?)a.DepositApplied, ct) ?? 0;
        var refunds = await db.PaymentInstructions.Where(i => i.OrderId == order.OrderId && i.InstructionType == "Refund")
            .Select(i => new { i.Amount, i.Status }).ToListAsync(ct);
        return new OrderDeliveriesResponse(order.OrderNo, order.Status, (long)(order.DepositAmount ?? 0), (long)applied, order.TraceCode, list, invoices,
            order.ReturnWindowEndsAt, order.OutsideRadius, order.DeliveryTerms,
            order.DeliveryFeeTotal is { } dft ? (long)dft : null, batch.Status == "ClosingNoStock",
            (long)refunds.Where(i => i.Status != "Succeeded").Sum(i => i.Amount),
            (long)refunds.Where(i => i.Status == "Succeeded").Sum(i => i.Amount),
            await payments.ReturnedTransfersAsync(order.OrderId, ct));
    }

    public async Task<IReadOnlyList<AllocationResponse>> AllocationsAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        return await (from a in db.InventoryAllocations.AsNoTracking()
                      join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                      join o in db.SalesOrders on a.OrderId equals o.OrderId
                      where a.BatchId == batch.BatchId
                      orderby a.AllocatedAt
                      select new AllocationResponse(c.CrabCode, o.OrderNo, o.OrderType,
                          a.TrancheId == null ? null : (int?)db.DeliveryTranches.Where(t => t.DeliveryRecordId == a.TrancheId).Select(t => (int)t.Seq).First(),
                          a.LineId == null ? null : db.SalesOrderLines.Where(l => l.SalesRecordId == a.LineId).Select(l => l.MinGradeCode == GradeLabels.Below ? l.Spec.SpecCode.Replace("-G1", "-BELOW") : l.Spec.SpecCode).First(),
                          a.CrabSpecId == null ? null : db.ProductSpecifications.Where(s => s.OfferRecordId == a.CrabSpecId).Select(s => s.SpecCode).First(),
                          a.IsSubstitution, a.Status, a.AllocatedAt, a.ReleasedAt, a.ReleaseReason,
                          db.GradeDecisions.Where(d => d.CrabUnitId == c.CrabUnitId && d.IsCurrent).Select(d => d.WeightG).FirstOrDefault(),
                          // Hộp gần nhất của con cua để người nuôi lấy đúng con; InBox = false nghĩa là cua đã rời hộp (dữ liệu cũ hoặc bị trả về).
                          db.BoxAssignments.Where(x => x.CrabUnitId == c.CrabUnitId).OrderByDescending(x => x.AssignedAt)
                              .Select(x => db.PhysicalSlots.Where(p => p.SlotId == x.SlotId).Select(p => p.SlotCode).FirstOrDefault()).FirstOrDefault(),
                          db.BoxAssignments.Any(x => x.CrabUnitId == c.CrabUnitId && x.LeftAt == null)))
                      .Take(2000).ToListAsync(ct);
    }

    private async Task<ShipmentResponse> ShipmentResponseAsync(Shipment s, SalesOrder order, CancellationToken ct)
    {
        var specs = await db.SalesOrderLines.Where(l => l.OrderId == order.OrderId).Select(l => new { LineId = l.SalesRecordId, SpecCode = Wholesale.LineCode(l.Spec.SpecCode, l.MinGradeCode) })
            .ToDictionaryAsync(l => l.LineId, l => l.SpecCode, ct);
        var seq = await db.DeliveryTranches.Where(t => t.DeliveryRecordId == s.TrancheId).Select(t => (int)t.Seq).SingleAsync(ct);
        var a = await db.DeliveryAcceptances.AsNoTracking().SingleOrDefaultAsync(x => x.ShipmentId == s.DeliveryRecordId, ct);
        BalancePaymentResponse? balance = null;
        if (a is { Status: "Confirmed", BalanceDue: > 0 })
        {
            var request = await db.PaymentRequests.AsNoTracking().Where(r => r.TrancheId == s.TrancheId && r.Purpose == PaymentPurposes.PreOrderBalance)
                .OrderByDescending(r => r.PaymentRecordId).FirstOrDefaultAsync(ct);
            if (request is not null) balance = await PaymentAsync(request, ct);
        }
        var reviews = await db.ShipmentAgreements.AsNoTracking().Where(r => r.ShipmentId == s.DeliveryRecordId).ToListAsync(ct);
        var portions = (await PortionsAsync(s.TrancheId, ct)).ToDictionary(p => p.LineId);
        var agreed = reviews.FirstOrDefault(r => r.Stage == "Dispatch" && r.Status == "Agreed");
        if (agreed != null)
        {
            foreach (var line in JsonSerializer.Deserialize<DispatchRequest>(agreed.RequestJson)!.Lines)
            {
                var p = portions[line.LineId];
                portions[line.LineId] = p.Kg.HasValue ? p with { Kg = Math.Min(p.Kg.Value, line.DispatchedKg) }
                    : p with { Crabs = Math.Min(p.Crabs!.Value, line.DispatchedCrabs) };
            }
        }
        var described = new List<ShipmentReviewDto>();
        foreach (var r in reviews)
            described.Add(Describe(r) with
            {
                ReplyDueAt = s.Status == "Dispatched" ? await ReplyDueAtAsync(r, ct) : null,
                RepliedByAdmin = r.ReplyBy is { } by && await db.AppUserRoles.AnyAsync(x => x.UserId == by && x.RoleCode == Roles.PlatformAdmin, ct),
            });
        // Cua trả hoặc thiếu của chuyến đã chốt còn chờ người nuôi đối soát (Features/Delivery/ExcludedCrabs.cs).
        var weightRanges = s.Status == "Scheduled" ? await DispatchWeightRangesAsync(s.TrancheId, clock.GetUtcNow(), ct) : [];
        var unresolved = s.Status is "Accepted" or "Refused"
            ? await (from x in db.InventoryAllocations join c in db.CrabUnits on x.CrabUnitId equals c.CrabUnitId
                     where x.TrancheId == s.TrancheId && x.Status == "Shipped" && x.ReleasedAt == null
                     orderby c.CrabCode select c.CrabCode).ToListAsync(ct)
            : [];
        long? depositShare = s.Status is "Scheduled" or "Dispatched" && a?.Status != "Confirmed" && !order.IsPrepaidResale
            ? (long)await TrancheDepositShareAsync(order, s.TrancheId, Math.Max(0, await ledger.DepositCreditAsync(order, ct)), ct) : null;
        return new ShipmentResponse(s.ShipmentNo, order.OrderNo, seq, s.Status, s.ScheduledAt, s.DispatchedAt, s.DeliveredAt, s.ReturnWindowEndsAt,
            s.TransportCondition,
            s.Lines.OrderBy(l => l.LineId).Select(l => new ShipmentLineResponse(l.LineId, specs.GetValueOrDefault(l.LineId, ""), l.PricePerKg, l.DispatchedCrabs,
                l.DispatchedKg, l.ReceivedCrabs, l.ReceivedKg, l.AcceptedCrabs, l.AcceptedKg, l.RejectedCrabs,
                l.DispatchedKg is { } d && l.ReceivedKg is { } r ? d - r : null, l.GoodsValue is { } g ? (long)g : null,
                portions.GetValueOrDefault(l.LineId)?.Kg, portions.GetValueOrDefault(l.LineId)?.Crabs, weightRanges.GetValueOrDefault(l.LineId))).ToList(),
            a is null ? null : new AcceptanceResponse(a.Status, a.AcceptedCrabs, a.AcceptedKg, a.RejectedCrabs, a.DiscrepancyReason, a.OperatorRecordedAt,
                a.CustomerConfirmedAt, a.GoodsValue is { } gv ? (long)gv : null, a.DepositApplied is { } da ? (long)da : null,
                a.BalanceDue is { } bd ? (long)bd : null, a.BalanceDueAt, a.BalancePaidAt, a.DeliveryFee is { } df ? (long)df : null,
                a.Status == "Pending" && s.Status == "Dispatched" && !reviews.Any(r => r.Stage == "Receipt" && r.Status != "Agreed")
                    ? a.OperatorRecordedAt.AddHours(await parameters.GetIntAsync(ParamKeys.AcceptanceConfirmHours, a.OperatorRecordedAt, ct)) : null,
                a.Status == "Confirmed" && a.CustomerConfirmedAt != null && a.CustomerConfirmedBy == null,
                order.Status == PreorderStatus.Forfeited && a is { Status: "Confirmed", BalanceDue: > 0, BalancePaidAt: null }
                    ? await SalesLedger.AcceptsDebtAsync(db, order.BatchId, ct) : null,
                await Settlement.SettlementService.OffsetOfAsync(db, a, order, ct)),
            balance, order.TraceCode, described, unresolved,
            await parameters.GetOrDefaultAsync(ParamKeys.TransportLossAlertPct, 5m, clock.GetUtcNow(), ct), s.ArrivedAt, depositShare);
    }

    internal async Task<BalancePaymentResponse> PaymentAsync(PaymentRequest request, CancellationToken ct)
    {
        var account = await db.BatchAccounts.AsNoTracking().SingleAsync(x => x.BatchRecordId == request.BatchAccountId, ct);
        var described = await payments.DescribeAsync(request, account, "", ct);
        return new BalancePaymentResponse(request.PaymentRecordId, request.ReferenceCode, (long)request.Amount, described.QrContent ?? "", request.ExpiresAt,
            account.ProviderAccountNo, described.Status);
    }

    private async Task<IReadOnlyList<InvoiceResponse>> InvoicesAsync(long orderId, IReadOnlyDictionary<long, int> seqs, CancellationToken ct)
    {
        var rows = await db.Invoices.AsNoTracking().Where(i => i.OrderId == orderId).OrderBy(i => i.IssuedAt).ToListAsync(ct);
        var partyIds = rows.Select(r => r.SellerPartyId).Distinct().ToList();
        var names = await db.Parties.Where(p => partyIds.Contains(p.PartyId)).ToDictionaryAsync(p => p.PartyId, p => p.LegalName, ct);
        return rows.Select(i => new InvoiceResponse(i.InvoiceNo, i.TrancheId is { } t ? seqs.GetValueOrDefault(t) : null, (long)i.Amount,
            names.GetValueOrDefault(i.SellerPartyId, ""), i.BuyerName, i.Status, i.IssuedAt,
            i.DeliveryFee is { } df ? (long)df : null)).ToList();
    }

    /// <summary>Khách của đơn, người nuôi của Lô, Admin.</summary>
    private async Task RequireOrderViewerAsync(SalesOrder order, CancellationToken ct)
    {
        if (order.CustomerId == me.UserId || me.IsInRole(Roles.PlatformAdmin)) return;
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == order.BatchId, ct);
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
    }

    private async Task<(DeliveryTranche Tranche, SalesOrder Order, Batch Batch)> LoadTrancheAsync(long trancheId, CancellationToken ct)
    {
        var tranche = await db.DeliveryTranches.FromSqlInterpolated($"SELECT * FROM dbo.delivery_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'Tranche' AND delivery_record_id = {trancheId}")
                          .SingleOrDefaultAsync(ct)
                      ?? throw new NotFoundException("delivery.tranche_not_found", "Không tìm thấy đợt giao.");
        var order = await db.SalesOrders.SingleAsync(o => o.OrderId == tranche.OrderId, ct);
        var batch = await db.Batches.SingleAsync(b => b.BatchId == order.BatchId, ct);
        return (tranche, order, batch);
    }

    private async Task<(Shipment Shipment, SalesOrder Order, Batch Batch)> LoadShipmentAsync(string shipmentNo, CancellationToken ct)
    {
        var shipment = await db.Shipments.FromSqlInterpolated($"SELECT * FROM dbo.delivery_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'Shipment' AND shipment_no = {shipmentNo}")
                           .Include(s => s.Lines).SingleOrDefaultAsync(ct)
                       ?? throw new NotFoundException("delivery.shipment_not_found", "Không tìm thấy chuyến giao.");
        var order = await db.SalesOrders.SingleAsync(o => o.OrderId == shipment.OrderId, ct);
        var batch = await db.Batches.SingleAsync(b => b.BatchId == order.BatchId, ct);
        return (shipment, order, batch);
    }
}
