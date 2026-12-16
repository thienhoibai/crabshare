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
    /// Đối soát cua bị nhà hàng trả hoặc thiếu khi nhận, sau khi chuyến đã chốt (nghiệm thu hoặc từ chối cả đợt).
    /// Không đối soát thì các con này giữ trạng thái Shipped mãi và Lô không quyết toán được.
    /// Returned: cua về lại trại còn sống, quay về tồn đã phân hạng (Nhân viên kiểm phẩm có thể đổi hạng hoặc loại sau).
    /// Lost: cua chết hoặc mất khi vận chuyển, ghi chết và tính vào hao hụt.
    /// </summary>
    public async Task<ShipmentResponse> ResolveExcludedCrabsAsync(string shipmentNo, ResolveExcludedCrabsRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        foreach (var c in req.Crabs) BatchService.Validate(c);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (shipment, _, batch) = await LoadShipmentAsync(shipmentNo, ct);
            await access.RequireOperatorAsync(batch, ct);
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
                var reason = $"Hao hụt vận chuyển chuyến {shipment.ShipmentNo}: {note}";
                if (reason.Length > 300) reason = reason[..300];
                row.Allocation.Status = "Returned";
                row.Allocation.ReleasedAt = now;
                row.Allocation.ReleaseReason = reason;
                row.Crab.InventoryStatus = "Dead";
                row.Crab.UpdatedAt = now;
                db.InventoryEvents.Add(new InventoryEvent
                {
                    CrabUnitId = row.Crab.CrabUnitId, BatchId = row.Crab.BatchId, EventType = "Died", OccurredAt = now, Source = "App",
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
