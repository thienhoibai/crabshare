using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>
/// Bán trực tiếp có hoá đơn (BR-169, BR-177, BR-178) và đơn hàng cuối (BR-179 – BR-182): người nuôi ghi bên mua và đơn giá, số kg lấy từ lần cân phân hạng; tiền vào tài khoản
/// của Lô qua VietQR; đơn PendingPayment chuyển Completed khi tiền về. Cua bị loại bỏ không bán (BR-156).
/// </summary>
public sealed partial class DirectSaleService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    SalesLedger ledger, AllocationService allocations, PaymentRequestService payments, PlatformParameters parameters, DeliveryService delivery,
    Evidence.EvidenceImageProcessor images, Infrastructure.Storage.IFileStorage files, Settlement.SettlementService settlements)
{
    public async Task<SellingPermissionSummary> SellingPermissionsAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var now = clock.GetUtcNow();
        return SellingPolicy.Describe(batch, now, await SurplusRound.DiscountAsync(db, parameters, batch, ct));
    }

    /// <summary>Cua còn trong tồn đã duyệt hạng, chưa phân bổ (kể cả cua khách trả về).</summary>
    public async Task<IReadOnlyList<SellableCrab>> SellableAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        if (batch.BatchMode == "X") return [];
        var pricing = await SubstandardPricingAsync(batch, ct);
        var rows = await (from c in db.CrabUnits.AsNoTracking()
                      join d in db.GradeDecisions on c.CrabUnitId equals d.CrabUnitId
                      where c.BatchId == batch.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned") && d.IsCurrent && d.Status == "Approved"
                            && !db.InventoryAllocations.Any(a => a.CrabUnitId == c.CrabUnitId && a.ReleasedAt == null)
                      orderby c.CrabCode
                      select new SellableCrab(c.CrabCode, d.SpecId == null ? null : db.ProductSpecifications.Where(s => s.OfferRecordId == d.SpecId).Select(s => s.SpecCode).First(),
                          d.FinalSize!, d.FinalGrade!, d.IsSubstandard, d.WeightG, c.InventoryStatus, null)).ToListAsync(ct);
        return rows.Select(r => r.IsSubstandard && pricing is not null ? r with { FixedPricePerKg = pricing(r.FinalSize, r.FinalGrade) } : r).ToList();
    }

    /// <summary>Giá bán theo giá đã khoá khi tạo Lô (cua loại 2 theo tỷ lệ giảm của Lô); Lô thanh lý sớm giảm tiếp trên giá này.</summary>
    private async Task<Func<string?, string?, long?>?> SubstandardPricingAsync(Batch batch, CancellationToken ct)
    {
        var offers = (await db.Offers.AsNoTracking().Where(o => o.BatchId == batch.BatchId).Select(o => new { o.Spec.SizeCode, o.PricePerKg }).ToListAsync(ct))
            .Select(o => (o.SizeCode, o.PricePerKg)).ToList();
        var discount = await Grade2Pricing.DiscountOfAsync(batch, parameters, ct);
        return (size, grade) => Grade2Pricing.PricePerKg(size, grade, offers, discount);
    }

    /// <summary>Admin đóng đơn bán trực tiếp cũ (lập trước khi bỏ bán ngoài web) còn chưa thu tiền, để Lô quyết toán được.</summary>
    public async Task<DirectSaleResponse> CancelAsync(string orderNo, CancelDirectSaleRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("admin.required", "Chỉ quản trị viên mới được đóng đơn bán trực tiếp cũ.");
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var order = await db.SalesOrders.SingleOrDefaultAsync(o => o.OrderNo == orderNo && (o.OrderType == "InvoicedSale" || o.OrderType == "FinalOrder"), ct)
                        ?? throw new NotFoundException("sale.not_found", "Không tìm thấy đơn.");
            if (order.Status != OrderStatus.PendingPayment || order.PaidAt != null || order.DeliveryEvidenceId != null)
                throw new BusinessRuleException("sale.not_pending", "Chỉ huỷ được đơn chưa thu tiền và chưa có bằng chứng bàn giao.");
            var now = clock.GetUtcNow();
            var crabIds = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.ReleasedAt == null).Select(a => a.CrabUnitId).ToListAsync(ct);
            foreach (var a in await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.ReleasedAt == null).ToListAsync(ct))
                await allocations.ReleaseAsync(a, $"Huỷ đơn {order.OrderNo}: {req.Reason.Trim()}", ct);
            if (order.DecisionId is { } decId && crabIds.Count > 0)
            {
                await db.DecisionCrabScopes
                    .Where(s => s.DecisionId == decId && crabIds.Contains(s.CrabUnitId) && s.ScopeStatus == "Reserved")
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.ScopeStatus, "Eligible").SetProperty(s => s.UpdatedAt, now), ct);
            }
            await ledger.CancelInvoicesAsync(order.OrderId, null, req.Reason.Trim(), now, ct);
            await db.PaymentRequests.Where(r => r.OrderId == order.OrderId && r.Status == "Pending")
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "Cancelled").SetProperty(r => r.UpdatedAt, now), ct);
            order.Status = PreorderStatus.Cancelled;
            order.CancelledAt = order.UpdatedAt = now;
            order.CancelReason = req.Reason.Trim();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "cancel_direct_sale", new { status = OrderStatus.PendingPayment }, new { order.Status, order.CancelReason }, ct);
        }, ct, IsolationLevel.Serializable);
        return await GetAsync(orderNo, ct);
    }

    public async Task<DirectSaleResponse> AdminReconcileAsync(string orderNo, AdminReconcileDirectSaleRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("admin.required", "Chỉ quản trị viên mới được đối soát hoá đơn lệch.");
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var order = await db.SalesOrders.FromSqlInterpolated($"SELECT * FROM dbo.sales_order WITH (UPDLOCK, HOLDLOCK) WHERE order_no = {orderNo}")
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("sale.not_found", "Không tìm thấy đơn bán trực tiếp.");
            if (order.ReconciliationStatus != "PendingAdminReview")
                throw new BusinessRuleException("sale.not_pending_admin_review", "Đơn không ở trạng thái chờ Admin đối soát.");
            var now = clock.GetUtcNow();
            if (req.Action == "ApproveReconciled")
            {
                await CompleteDirectSaleAndRecognizeAsync(order, order.TotalAmount, now, ct);
            }
            else
            {
                order.ReconciliationStatus = order.PaidAt != null ? "PaidPendingEvidence" : (order.DeliveryEvidenceId != null ? "DeliveredPendingPayment" : null);
                order.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "admin_reconcile_direct_sale",
                new { status = "PendingAdminReview" }, new { order.Status, order.ReconciliationStatus, req.Action, req.Note }, now, ct);
        }, ct, IsolationLevel.Serializable);
        return await GetAsync(orderNo, ct);
    }

    private async Task CompleteDirectSaleAndRecognizeAsync(SalesOrder order, decimal recognizedAmount, DateTimeOffset at, CancellationToken ct)
    {
        if (order.Status == OrderStatus.Completed && order.ReconciliationStatus == "Reconciled") return;
        order.Status = OrderStatus.Completed;
        order.PaidAt ??= at;
        order.CompletedAt ??= at;
        order.ReconciliationStatus = "Reconciled";
        order.UpdatedAt = at;
        var allocs = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.Status == "Active").ToListAsync(ct);
        if (allocs.Count == 0)
            throw new ConflictException("sale.no_allocated_crabs", "Đơn không còn con cua sống nào đang giữ để hoàn tất.");
        var crabIds = new List<long>();
        foreach (var a in allocs)
        {
            var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == a.CrabUnitId, ct);
            if (crab.InventoryStatus != "Allocated")
                throw new ConflictException("sale.crab_not_available", $"Con cua {crab.CrabCode} không còn ở trạng thái giữ cho đơn.");
            a.Status = "Delivered";
            crab.InventoryStatus = "Sold";
            crab.UpdatedAt = at;
            crabIds.Add(crab.CrabUnitId);
            db.InventoryEvents.Add(new InventoryEvent
            {
                CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = "Sold", OccurredAt = at, Source = "System", Reason = order.OrderNo, CreatedAt = at,
            });
        }
        // Quyết định 4A: đã bàn giao thì con cua mới rời hộp.
        await BoxLinks.CloseAsync(db, crabIds, "Harvested", at, ct);
        if (order.DecisionId is { } decId && crabIds.Count > 0)
        {
            await db.DecisionCrabScopes
                .Where(s => s.DecisionId == decId && crabIds.Contains(s.CrabUnitId))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.ScopeStatus, "Sold").SetProperty(s => s.UpdatedAt, at), ct);
        }
        await db.SaveChangesAsync(ct);
        await ledger.RecognizeAsync(order.BatchId, order.OrderType, order.OrderId, recognizedAmount, $"{order.OrderType} {order.OrderNo}", at, ct);
    }

    public async Task<IReadOnlyList<DirectSaleResponse>> ListAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var nos = await db.SalesOrders.Where(o => o.BatchId == batch.BatchId && (o.OrderType == "InvoicedSale" || o.OrderType == "FinalOrder"))
            .OrderBy(o => o.PlacedAt).Select(o => o.OrderNo).ToListAsync(ct);
        var list = new List<DirectSaleResponse>();
        foreach (var no in nos) list.Add(await GetAsync(no, ct));
        return list;
    }

    public async Task<DirectSaleResponse> GetAsync(string orderNo, CancellationToken ct)
    {
        var order = await db.SalesOrders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNo == orderNo && (o.OrderType == "InvoicedSale" || o.OrderType == "FinalOrder"), ct)
                    ?? throw new NotFoundException("sale.not_found", "Không tìm thấy đơn.");
        await access.RequireOperatorOrAdminReadAsync(await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == order.BatchId, ct), ct);
        var crabs = await db.InventoryAllocations.CountAsync(a => a.OrderId == order.OrderId && a.Status != "Released", ct);
        var invoice = await db.Invoices.Where(i => i.OrderId == order.OrderId && i.Status == "Active").Select(i => i.InvoiceNo).FirstOrDefaultAsync(ct);
        BalancePaymentResponse? payment = null;
        if (order.Status == OrderStatus.PendingPayment)
        {
            var request = await db.PaymentRequests.AsNoTracking().Where(r => r.OrderId == order.OrderId && r.Purpose == PaymentPurposes.OrderPayment)
                .OrderByDescending(r => r.PaymentRecordId).FirstOrDefaultAsync(ct);
            if (request is not null) payment = await delivery.PaymentAsync(request, ct);
        }
        return new DirectSaleResponse(order.OrderNo, order.OrderType, order.SaleReason, order.Status, order.BuyerName ?? order.RecipientName, crabs,
            order.SaleKg ?? 0, (long)(order.SalePricePerKg ?? 0), (long)order.TotalAmount, invoice, payment, order.PlacedAt, order.CompletedAt,
            order.DecisionId, order.ReconciliationStatus, order.DeliveryEvidenceId, order.WeighingEvidenceId, order.PriceVarianceNote, order.DeliveredRecordedAt);
    }

    private sealed record SaleCrab(CrabUnit Crab, GradeDecision Decision);

    /// <summary>Cua bán được: thuộc Lô, đã duyệt hạng, còn trong tồn và chưa phân bổ. Cua bị loại bỏ không bán (BR-156).</summary>
    private async Task<IReadOnlyList<SaleCrab>> CrabsForSaleAsync(Batch batch, IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        var wanted = codes.Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList();
        var rows = await (from c in db.CrabUnits
                          join d in db.GradeDecisions on c.CrabUnitId equals d.CrabUnitId
                          where c.BatchId == batch.BatchId && wanted.Contains(c.CrabCode) && d.IsCurrent
                          select new SaleCrab(c, d)).ToListAsync(ct);
        if (rows.Count != wanted.Count)
            throw new NotFoundException("sale.crab_not_found", "Có mã cua không thuộc Lô hoặc chưa phân hạng.");
        if (rows.Any(r => r.Decision.Status == "Rejected" || r.Decision.FoodSafety != "Pass"))
            throw new BusinessRuleException("sale.rejected_crab", "Cua bị loại bỏ hoặc không đạt an toàn thực phẩm không được bán ở bất kỳ giá nào (BR-156).");
        if (rows.Any(r => r.Decision.Status != "Approved" || r.Crab.InventoryStatus is not ("Graded" or "Returned")))
            throw new BusinessRuleException("sale.crab_not_available", "Có con cua chưa duyệt hạng, đã phân bổ hoặc đã bán.");
        var ids = rows.Select(r => r.Crab.CrabUnitId).ToList();
        if (await db.InventoryAllocations.AnyAsync(a => ids.Contains(a.CrabUnitId) && a.ReleasedAt == null, ct))
            throw new BusinessRuleException("sale.crab_not_available", "Có con cua đang phân bổ cho đơn khác.");
        return rows;
    }

    private async Task<SalesOrder> CreateOrderAsync(Batch batch, string type, string? reason, long? buyerPartyId, string buyerName, string? buyerPhone,
        IReadOnlyList<SaleCrab> crabs, decimal kg, long pricePerKg, long? sourceOrderId, CancellationToken ct, long? quotedTotal = null,
        long? goodsTotal = null, long? decisionId = null, long? weighingEvidenceId = null, long? deliveryEvidenceId = null, string? priceVarianceNote = null)
    {
        var now = clock.GetUtcNow();
        var total = quotedTotal ?? goodsTotal ?? SalesLedger.Money(decimal.Round(kg, 3) * pricePerKg);
        var order = new SalesOrder
        {
            OrderNo = OrderNumber.New(), CustomerId = me.UserId, BatchId = batch.BatchId, OrderType = type, Status = OrderStatus.PendingPayment,
            TotalAmount = total, RecipientName = buyerName.Length > 150 ? buyerName[..150] : buyerName, RecipientPhone = buyerPhone?.Trim() ?? "",
            ShippingAddress = "", PlacedAt = now, CreatedAt = now, UpdatedAt = now, SaleReason = reason, BuyerPartyId = buyerPartyId, BuyerName = buyerName,
            SaleKg = decimal.Round(kg, 3), SalePricePerKg = pricePerKg, SourceOrderId = sourceOrderId,
            DecisionId = decisionId, WeighingEvidenceId = weighingEvidenceId, DeliveryEvidenceId = deliveryEvidenceId,
            PriceVarianceNote = priceVarianceNote,
            DeliveredRecordedAt = deliveryEvidenceId.HasValue ? now : null,
            ReconciliationStatus = deliveryEvidenceId.HasValue ? "DeliveredPendingPayment" : null,
        };
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync(ct);
        foreach (var c in crabs)
        {
            db.InventoryAllocations.Add(new InventoryAllocation
            {
                CrabUnitId = c.Crab.CrabUnitId, BatchId = batch.BatchId, OrderId = order.OrderId, GradeDecisionId = c.Decision.GradeDecisionId,
                CrabSpecId = c.Decision.SpecId, Status = "Active", AllocatedAt = now, ActorId = me.UserId, CreatedAt = now,
            });
            c.Crab.InventoryStatus = "Allocated";
            c.Crab.UpdatedAt = now;
        }
        if (deliveryEvidenceId.HasValue)
            await BoxLinks.CloseAsync(db, crabs.Select(c => c.Crab.CrabUnitId).ToList(), "Harvested", now, ct);
        await db.SaveChangesAsync(ct);
        if (quotedTotal == null) await ledger.IssueInvoiceAsync(order, batch, null, total, buyerPartyId, buyerName, now, ct);
        var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId, ct);
        var hours = await parameters.GetIntAsync(ParamKeys.BalancePaymentHours, now, ct);
        order.HoldExpiresAt = quotedTotal.HasValue ? now.AddMinutes(15) : null;
        await payments.CreateAsync(PaymentPurposes.OrderPayment, total, account.BatchRecordId, account.ProviderAccountNo, order.HoldExpiresAt ?? now.AddHours(hours),
            PaymentTarget.ForOrder(order), order.OrderNo, ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("sales_order", order.OrderId, type == "FinalOrder" ? "create_final_order" : "create_invoiced_sale", null,
            new { order.OrderNo, reason, crabs = crabs.Count, kg = order.SaleKg, pricePerKg, total }, ct);
        return order;
    }
}

/// <summary>Tiền đơn có hoá đơn hoặc đơn hàng cuối về (BR-178): Completed, cua Sold, ghi dòng doanh thu (BR-184).</summary>
public sealed class DirectSalePaymentHandler(AppDbContext db, IAuditLog audit, SalesLedger ledger, RefundService refunds) : IPaymentPurposeHandler
{
    public string Purpose => PaymentPurposes.OrderPayment;

    public async Task OnPaidAsync(PaymentRequest request, DateTimeOffset paidAt, CancellationToken ct)
    {
        var order = request.OrderId is { } id ? await db.SalesOrders.SingleOrDefaultAsync(o => o.OrderId == id, ct) : null;
        if (order is null || order.OrderType is not ("InvoicedSale" or "FinalOrder")) return;
        if (order.Status == OrderStatus.Completed && order.ReconciliationStatus == "Reconciled") return;
        if (order.ReconciliationStatus == "PaidPendingEvidence") return;
        if (order.Status != OrderStatus.PendingPayment)
        {
            await refunds.CreateRefundAsync(request.BatchAccountId, request.Amount, null, order.OrderId, $"Tiền đến sau khi đơn {order.OrderNo} đã {order.Status}", paidAt, ct);
            return;
        }
        if (order.IsPrepaidResale)
        {
            order.Status = PreorderStatus.Confirmed;
            order.PaidAt = order.ConfirmedAt = order.UpdatedAt = paidAt;
            var earliest = paidAt.ToOffset(TimeSpan.FromHours(7)).AddHours(3);
            foreach (var tranche in await db.DeliveryTranches.Where(t => t.OrderId == order.OrderId).ToListAsync(ct))
            {
                if (tranche.PromisedAt == null)
                {
                    // Customer chose the earliest receiving time after payment confirmation.
                    var appointment = tranche.DueDate > DateOnly.FromDateTime(earliest.DateTime)
                        ? new DateTimeOffset(tranche.DueDate.ToDateTime(new TimeOnly(10, 0)), earliest.Offset)
                        : earliest;
                    tranche.PromisedAt = appointment;
                    tranche.DueDate = DateOnly.FromDateTime(appointment.DateTime);
                }
                else if (tranche.PromisedAt < earliest)
                {
                    // A delayed bank callback must not silently move an agreed appointment.
                    tranche.ProposedAt = earliest;
                    tranche.ScheduleVersion = Guid.NewGuid();
                    tranche.ScheduleReason = "Ngân hàng xác nhận muộn. Người mua vui lòng xác nhận giờ nhận mới.";
                }
                tranche.UpdatedAt = paidAt;
            }

            await db.SaveChangesAsync(ct);
            await ledger.RecognizeAsync(order.BatchId, order.OrderType, order.OrderId, request.Amount, $"Bán lại {order.OrderNo}", paidAt, ct);
            await audit.WriteAsync("sales_order", order.OrderId, "prepaid_for_delivery", null, new { order.Status, amount = request.Amount }, paidAt, ct);
            return;
        }
        // Lệch số tiền thực nhận so với hoá đơn -> treo chờ Admin đối soát, chưa ghi doanh thu.
        if (request.Amount != order.TotalAmount)
        {
            order.PaidAt ??= paidAt;
            order.ReconciliationStatus = "PendingAdminReview";
            order.UpdatedAt = paidAt;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "payment_mismatch_pending_admin",
                new { status = OrderStatus.PendingPayment },
                new { order.ReconciliationStatus, expected = (long)order.TotalAmount, actual = (long)request.Amount, request.ReferenceCode }, paidAt, ct);
            return;
        }
        // Hoá đơn gắn với quyết định (Liquidating / SurplusSale) chưa có bằng chứng bàn giao -> chờ bằng chứng, chưa chốt doanh thu.
        if (order.DecisionId is not null && order.DeliveryEvidenceId is null)
        {
            order.PaidAt = paidAt;
            order.ReconciliationStatus = "PaidPendingEvidence";
            order.UpdatedAt = paidAt;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "paid_pending_evidence",
                new { status = OrderStatus.PendingPayment },
                new { order.ReconciliationStatus, request.ReferenceCode, amount = (long)request.Amount }, paidAt, ct);
            return;
        }
        var activeAllocs = await db.InventoryAllocations.Where(a => a.OrderId == order.OrderId && a.Status == "Active").ToListAsync(ct);
        var activeCrabIds = activeAllocs.Select(a => a.CrabUnitId).ToList();
        var activeCrabs = activeCrabIds.Count == 0
            ? new Dictionary<long, CrabUnit>()
            : await db.CrabUnits.Where(c => activeCrabIds.Contains(c.CrabUnitId)).ToDictionaryAsync(c => c.CrabUnitId, ct);
        if (activeAllocs.Count == 0 || activeAllocs.Any(a => !activeCrabs.TryGetValue(a.CrabUnitId, out var c) || c.InventoryStatus != "Allocated"))
        {
            order.PaidAt = paidAt;
            order.ReconciliationStatus = "PendingAdminReview";
            order.UpdatedAt = paidAt;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("sales_order", order.OrderId, "paid_allocation_mismatch",
                new { status = OrderStatus.PendingPayment },
                new { order.ReconciliationStatus, request.ReferenceCode, amount = (long)request.Amount, activeCount = activeAllocs.Count }, paidAt, ct);
            return;
        }
        order.Status = OrderStatus.Completed;
        order.PaidAt = order.CompletedAt = order.UpdatedAt = paidAt;
        order.ReconciliationStatus = "Reconciled";
        var soldIds = new List<long>();
        foreach (var a in activeAllocs)
        {
            a.Status = "Delivered";
            var crab = activeCrabs[a.CrabUnitId];
            crab.InventoryStatus = "Sold";
            crab.UpdatedAt = paidAt;
            soldIds.Add(crab.CrabUnitId);
            db.InventoryEvents.Add(new InventoryEvent
            {
                CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = "Sold", OccurredAt = paidAt, Source = "System", Reason = order.OrderNo, CreatedAt = paidAt,
            });
        }
        await BoxLinks.CloseAsync(db, soldIds, "Harvested", paidAt, ct);
        if (order.DecisionId is { } decId && soldIds.Count > 0)
        {
            await db.DecisionCrabScopes
                .Where(s => s.DecisionId == decId && soldIds.Contains(s.CrabUnitId))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.ScopeStatus, "Sold").SetProperty(s => s.UpdatedAt, paidAt), ct);
        }
        await db.SaveChangesAsync(ct);
        await ledger.RecognizeAsync(order.BatchId, order.OrderType, order.OrderId, request.Amount, $"{order.OrderType} {order.OrderNo}", paidAt, ct);
        await audit.WriteAsync("sales_order", order.OrderId, "paid", new { status = OrderStatus.PendingPayment }, new { order.Status, order.ReconciliationStatus, request.ReferenceCode, amount = (long)request.Amount }, paidAt, ct);
    }
}

/// <summary>
/// Tiền trả thêm khi nhận cua chia vượt phần đã về tài khoản Lô: không phải doanh thu, không tính phí; quyết toán cộng cho người nhận thiếu.
/// Đơn chia đã huỷ (chia lại) thì hoàn lại cho người trả.
/// </summary>
public sealed class DistributionTopUpHandler(AppDbContext db, IAuditLog audit, RefundService refunds) : IPaymentPurposeHandler
{
    public string Purpose => PaymentPurposes.DistributionTopUp;

    public async Task OnPaidAsync(PaymentRequest request, DateTimeOffset paidAt, CancellationToken ct)
    {
        var order = request.OrderId is { } id ? await db.SalesOrders.SingleOrDefaultAsync(o => o.OrderId == id, ct) : null;
        if (order is null) return;
        if (order.Status == "Cancelled")
        {
            await refunds.CreateRefundAsync(request.BatchAccountId, request.Amount, null, order.OrderId,
                $"Tiền trả thêm đến sau khi đơn chia cua {order.OrderNo} đã huỷ", paidAt, ct);
            return;
        }
        await audit.WriteAsync("sales_order", order.OrderId, "distribution_topup_paid", null, new { order.OrderNo, amount = (long)request.Amount, request.ReferenceCode }, paidAt, ct);
    }
}

/// <summary>
/// Tiền trại đền phần cua chia về tài khoản Lô: phần cua đó khép lại, quyết toán cộng đúng số tiền cho nhà đầu tư. Không phải doanh thu, không tính phí.
/// </summary>
public sealed class DistributionCompensationHandler(AppDbContext db, IAuditLog audit) : IPaymentPurposeHandler
{
    public string Purpose => PaymentPurposes.DistributionCompensation;

    public async Task OnPaidAsync(PaymentRequest request, DateTimeOffset paidAt, CancellationToken ct)
    {
        var order = request.OrderId is { } id ? await db.SalesOrders.SingleOrDefaultAsync(o => o.OrderId == id, ct) : null;
        if (order is null) return;
        if (order.Status == OrderStatus.Delivered)
        {
            order.Status = "Completed";
            order.CompletedAt = order.UpdatedAt = paidAt;
            await db.SaveChangesAsync(ct);
        }
        await audit.WriteAsync("sales_order", order.OrderId, "distribution_comp_paid", null,
            new { order.OrderNo, amount = (long)request.Amount, request.ReferenceCode }, paidAt, ct);
    }
}

/// <summary>
/// Tiền phần còn lại của một đợt giao về (BR-168): trại giao cua, đợt Completed; mọi đợt xong thì chốt đơn.
/// Đơn đã mất cọc vì quá hạn vẫn nhận tiền trả nợ của chuyến đã giao, tới khi Lô công bố quyết toán. Đơn giữ trạng thái mất cọc.
/// </summary>
public sealed class PreorderBalanceHandler(AppDbContext db, IAuditLog audit, SalesLedger ledger, RefundService refunds) : IPaymentPurposeHandler
{
    public string Purpose => PaymentPurposes.PreOrderBalance;

    public async Task OnPaidAsync(PaymentRequest request, DateTimeOffset paidAt, CancellationToken ct)
    {
        var order = request.OrderId is { } id ? await db.SalesOrders.SingleOrDefaultAsync(o => o.OrderId == id, ct) : null;
        var acceptance = request.TrancheId is { } t ? await db.DeliveryAcceptances.SingleOrDefaultAsync(a => a.TrancheId == t && a.Status == "Confirmed", ct) : null;
        var debt = order is { Status: PreorderStatus.Forfeited } && acceptance is { BalancePaidAt: null, BalanceDue: > 0 }
            && await SalesLedger.AcceptsDebtAsync(db, order.BatchId, ct);
        if (order is null || acceptance is null || acceptance.BalancePaidAt is not null
            || !(debt || order.Status is OrderStatus.Delivering or PreorderStatus.Confirmed))
        {
            if (order is not null)
                await refunds.CreateRefundAsync(request.BatchAccountId, request.Amount, null, order.OrderId,
                    $"Phần còn lại đến sau khi đơn {order.OrderNo} đã {order.Status}", paidAt, ct);
            return;
        }
        // Trại còn giữ cua chờ tiền: tiền về là lúc giao cua.
        if (!debt && await SalesLedger.AwaitingPayment(db).AnyAsync(a => a.DeliveryRecordId == acceptance.DeliveryRecordId, ct))
        {
            await audit.WriteAsync("delivery_acceptance", acceptance.DeliveryRecordId, "balance_paid", null, new { request.ReferenceCode, amount = (long)request.Amount }, paidAt, ct);
            await ledger.HandOverAsync(order, acceptance, paidAt, ct);
            return;
        }
        acceptance.BalancePaidAt = acceptance.UpdatedAt = paidAt;
        // Phụ phí giao xa nằm trong khoản nợ nay đã thu: trả cho đơn vị thực hiện lúc quyết toán.
        if (debt) acceptance.UncollectedDeliveryFee = null;
        var tranche = await db.DeliveryTranches.SingleAsync(x => x.DeliveryRecordId == acceptance.TrancheId, ct);
        tranche.Status = "Completed";
        tranche.UpdatedAt = paidAt;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("delivery_acceptance", acceptance.DeliveryRecordId, debt ? "debt_paid" : "balance_paid", null, new { request.ReferenceCode, amount = (long)request.Amount }, paidAt, ct);
        await ledger.FinalizeIfDoneAsync(order, paidAt, ct);
    }
}
