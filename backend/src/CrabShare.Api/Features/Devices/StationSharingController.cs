using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Devices;

internal static class StationAccess
{
    internal static IQueryable<Device> AvailableTo(this IQueryable<Device> devices, AppDbContext db, long operatorId) =>
        devices.Where(d => d.OperatorId == operatorId || (d.DeviceType == "Station" && d.Status != "Removed" &&
            db.StationOperators.Any(g => g.DeviceId == d.DeviceId && g.OperatorId == operatorId)));
}

public sealed record StationGrantChange(bool Enabled);

[ApiController, Authorize(Policy = Policies.Admin), Route("api/admin/devices/{code}/operators")]
public sealed class StationSharingController(AppDbContext db, IAuditLog audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Read(string code, CancellationToken ct)
    {
        var grants = from grant in db.StationOperators
                     join device in db.Devices on grant.DeviceId equals device.DeviceId
                     where device.DeviceCode == code
                     select grant.OperatorId;
        return Ok(await grants.ToListAsync(ct));
    }

    [HttpPut("{operatorId:long}")]
    public async Task<IActionResult> Change(string code, long operatorId, StationGrantChange change, CancellationToken ct)
    {
        return await db.InTransactionAsync<IActionResult>(async () =>
        {
            await audit.LockAsync(ct);
            var device = await db.Devices.FromSqlInterpolated($"SELECT * FROM dbo.device WITH (UPDLOCK,HOLDLOCK) WHERE device_code = {code}")
                .SingleOrDefaultAsync(d => d.DeviceType == "Station" && d.Status != "Removed", ct)
                ?? throw new NotFoundException("device.not_found", "Không tìm thấy trạm.");
            if (device.OperatorId == operatorId)
                throw new BusinessRuleException("device.station_owner", "Hộ quản lý đã có quyền dùng trạm.");
            var grant = await db.StationOperators.FindAsync([device.DeviceId, operatorId], ct);
            if (change.Enabled == (grant is not null)) return NoContent();
            if (change.Enabled)
            {
                if (!await db.Operators.AnyAsync(o => o.OperatorId == operatorId && o.Status == "Approved", ct))
                    throw new BusinessRuleException("device.operator_invalid", "Chọn hộ nuôi đã được duyệt.");
                if (!device.RequiresSessionIdentity && (device.WorkId.HasValue ||
                    await db.MeasurementSessions.AnyAsync(s => s.StationDeviceId == device.DeviceId && s.Status == "Open", ct)))
                    throw new ConflictException("device.work_busy", "Kết thúc lượt hiện tại trước khi dùng chung trạm lần đầu.");
                db.StationOperators.Add(new() { DeviceId = device.DeviceId, OperatorId = operatorId });
                // Delayed, untagged packets must remain ineligible even after the last grant is revoked.
                device.RequiresSessionIdentity = true;
            }
            else if (grant is not null)
            {
                if (device.WorkOperatorId == operatorId && device.WorkId.HasValue)
                    throw new ConflictException("device.work_busy", "Hộ đang sử dụng trạm. Kết thúc lượt trước khi thu hồi quyền.");
                db.Remove(grant);
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("device", device.DeviceId, change.Enabled ? "grant_station_use" : "revoke_station_use",
                null, new { device.DeviceCode, operatorId }, ct);
            return NoContent();
        }, ct);
    }
}
