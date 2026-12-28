using System.Data;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed partial class DeliveryService
{
    /// <summary>
    /// Đối soát cua khách trả, thiếu khi nhận, hoặc cả chuyến khách không nhận, sau khi chuyến đã chốt.
    /// Không đối soát thì các con này giữ trạng thái Shipped mãi và Lô không quyết toán được.
    /// Returned: cua về lại trại còn sống, quay về tồn đã phân hạng (Nhân viên kiểm phẩm có thể đổi hạng hoặc loại sau).
    /// Lost: cua chết hoặc mất khi vận chuyển, phải có ảnh. Khách tự bỏ chuyến thì ghi thất thoát, không tính vào tỷ lệ chết của trại.
    /// </summary>
    public async Task<ShipmentResponse> ResolveExcludedCrabsAsync(string shipmentNo, ResolveExcludedCrabsRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        foreach (var c in req.Crabs) BatchService.Validate(c);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
            // Trại mất giấy tờ hoặc không có ảnh thì Quản trị viên xem rồi chốt thay.
            var byAdmin = me.IsInRole(CrabShare.Api.Common.Auth.Roles.PlatformAdmin);
            if (!byAdmin) await access.RequireOperatorAsync(batch, ct);
            if (shipment.Status is not ("Accepted" or "Refused"))
                throw new BusinessRuleException("delivery.excluded_not_closed", "Chỉ đối soát cua trả hoặc thiếu sau khi chuyến đã nghiệm thu hoặc bị từ chối.");
            var codes = req.Crabs.Select(c => c.CrabCode.Trim().ToUpperInvariant()).ToList();
            if (codes.Distinct().Count() != codes.Count)
                throw new BusinessRuleException("delivery.duplicate_crab", "Mỗi mã cua chỉ có một kết quả đối soát.");
            var open = await (from a in db.InventoryAllocations
                              join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                              where a.TrancheId == shipment.TrancheId && a.Status == "Shipped" && a.ReleasedAt == null && codes.Contains(c.CrabCode)
                              select new { Allocation = a, Crab = c }).ToListAsync(ct);
            if (open.Count != codes.Count)
                throw new BusinessRuleException("delivery.excluded_unknown", "Mã cua không thuộc chuyến này hoặc đã được đối soát.");
            var now = clock.GetUtcNow();
            // Khách bỏ chuyến (đơn mất cọc): con chết trên đường về không do trại nuôi, ghi thất thoát để không hạ tỷ lệ sống của trại.
            // Con khách đã loại lúc cân hai thì chết trên đường đi, vẫn tính là cua chết của trại.
            var acceptance = await db.DeliveryAcceptances.AsNoTracking().SingleOrDefaultAsync(a => a.ShipmentId == shipment.DeliveryRecordId, ct);
            var rejected = acceptance is null ? [] : SalesLedger.ExcludedCodes(acceptance);
            var buyerFault = shipment.Status == "Refused" && order.Status == Sales.PreorderStatus.Forfeited;
            foreach (var input in req.Crabs)
            {
                var row = open.Single(x => x.Crab.CrabCode == input.CrabCode.Trim().ToUpperInvariant());
                var note = input.Note?.Trim();
                if (input.Outcome == "Returned")
                {
                    await allocations.ReleaseAsync(row.Allocation, $"Cua về lại trại sau chuyến {shipment.ShipmentNo}{(string.IsNullOrEmpty(note) ? "" : $": {note}")}", ct);
                    continue;
                }
                if (string.IsNullOrEmpty(note))
                    throw new BusinessRuleException("delivery.loss_reason", "Ghi lý do cua chết hoặc mất khi vận chuyển.");
                if (!byAdmin && shipment.ReturnPhotoUri is null)
                    throw new BusinessRuleException("delivery.loss_photo_required", "Chụp ảnh cua chết hoặc thùng hàng trước khi báo chết, mất. Không có ảnh thì chờ Quản trị viên xem.");
                var notFarm = buyerFault && !rejected.Contains(row.Crab.CrabCode);
                var reason = $"Hao hụt vận chuyển chuyến {shipment.ShipmentNo}: {note}";
                if (reason.Length > 300) reason = reason[..300];
                row.Allocation.Status = "Returned";
                row.Allocation.ReleasedAt = now;
                row.Allocation.ReleaseReason = reason;
                row.Crab.InventoryStatus = notFarm ? "Lost" : "Dead";
                row.Crab.UpdatedAt = now;
                db.InventoryEvents.Add(new InventoryEvent
                {
                    CrabUnitId = row.Crab.CrabUnitId, BatchId = row.Crab.BatchId, EventType = notFarm ? "Lost" : "Died", OccurredAt = now, Source = "App",
                    ActorId = me.UserId, Reason = reason, CreatedAt = now,
                });
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", shipment.DeliveryRecordId, "resolve_excluded_crabs", null,
                new { crabs = req.Crabs.Select(c => new { c.CrabCode, c.Outcome, c.Note }) }, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }
}
