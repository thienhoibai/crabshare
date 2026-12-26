using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

/// <summary>
/// Công cụ demo: bỏ qua thời gian chờ của đúng một Lô để chạy trọn luồng trong một buổi. Chỉ dùng ở máy demo, không đưa lên nhánh chung.
/// Có ở Development và ở môi trường bật công cụ demo (<see cref="DemoTools"/>); còn lại trả 404.
/// </summary>
[ApiController]
[Authorize]
public sealed class DemoTimeSkipController(AppDbContext db, TimeProvider clock, IAuditLog audit, DeliveryJobService deliveryJobs,
    SettlementReadinessService readiness, SourcingService sourcing, IHostEnvironment env, IConfiguration config) : ControllerBase
{
    /// <summary>Kết thúc hạn đổi trả của các chuyến đã giao, hoàn tất đơn và kiểm lại sáu điều kiện ngay, không chờ job. Khiếu nại đang mở vẫn chặn quyết toán.</summary>
    [HttpPost("api/dev/batches/{code}/end-return-window"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<SettlementReadinessResponse>> EndReturnWindow(string code, CancellationToken ct)
    {
        if (!DemoTools.Enabled(env, config)) return NotFound();
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => (long?)b.BatchId).SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            var now = AuditChain.Timestamp(clock.GetUtcNow());
            var shipments = await db.Shipments.Where(s => s.BatchId == batchId && s.Status == "Accepted" && s.ReturnWindowEndsAt > now).ToListAsync(ct);
            var orders = await db.SalesOrders.Where(o => o.BatchId == batchId && o.ReturnWindowEndsAt > now).ToListAsync(ct);
            foreach (var s in shipments) s.ReturnWindowEndsAt = s.UpdatedAt = now;
            foreach (var o in orders) o.ReturnWindowEndsAt = o.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("batch", batchId, "demo_end_return_window", null,
                new { shipments = shipments.Count, orders = orders.Count, reason = "Demo: kết thúc hạn đổi trả" }, now, ct);
        }, ct);
        await deliveryJobs.CompleteOrdersAsync(ct);
        await readiness.AdvanceAsync(ct);
        return Ok(await readiness.CheckAsync(code, ct));
    }

    /// <summary>Kiểm phẩm có mặt ngay, không chờ tới 30 phút trước ca. Các điều kiện khác của bước điểm danh giữ nguyên.</summary>
    [HttpPost("api/dev/qc/assignments/{assignmentId:long}/check-in-now")]
    public async Task<ActionResult<QcScheduleCheckInResponse>> CheckInNow(long assignmentId, CancellationToken ct)
        => DemoTools.Enabled(env, config) ? Ok(await sourcing.CheckInPoScheduleAsync(assignmentId, ct, skipSlotWait: true)) : NotFound();
}
