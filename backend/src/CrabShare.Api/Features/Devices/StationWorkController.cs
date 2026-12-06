using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Devices;

public sealed record StationReceiptOption(string ReceiptNo, string BatchCode);

public sealed record StationWorkChange(Guid? ExpectedId, [RegularExpression("^(Intake|Grading)$")] string? Mode,
    [StringLength(64)] string? Reference);

[ApiController, Authorize(Policy = Policies.Operator), Route("api/operators/me/devices/{code}/work")]
public sealed class StationWorkController(AppDbContext db, ICurrentUser me) : ControllerBase
{
    private IQueryable<Device> Stations(string code)
    {
        var owner = me.RequireOperatorId();
        return db.Devices.AvailableTo(db, owner).Where(d => d.DeviceCode == code && d.DeviceType == "Station" && d.Status != "Removed");
    }

    private async Task<Device> Station(string code, CancellationToken ct) =>
        await Stations(code).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("device.not_found", "Không tìm thấy trạm.");

    private IQueryable<GoodsReceipt> Receipts(Device device, long operatorId) =>
        from receipt in db.GoodsReceipts
        join batch in db.Batches on receipt.BatchId equals batch.BatchId
        where batch.OperatorId == operatorId && (receipt.Status == "Inspecting" || receipt.Status == "Flagged") &&
            (device.OperatorId != operatorId || device.ScopeSiteId == null || receipt.SiteId == null || receipt.SiteId == device.ScopeSiteId)
        select receipt;

    [HttpGet]
    public async Task<IActionResult> Read(string code, CancellationToken ct)
    {
        var device = await Station(code, ct);
        if (device.WorkId.HasValue && (device.WorkOperatorId ?? device.OperatorId) != me.RequireOperatorId())
            return Ok(new { busy = true });
        return Ok(new { id = device.WorkId, mode = device.WorkMode, reference = device.WorkReference });
    }

    [HttpGet("receipts")]
    public async Task<IActionResult> Options(string code, CancellationToken ct, [FromQuery] bool includeBatch = false)
    {
        var device = await Station(code, ct);
        var options = Receipts(device, me.RequireOperatorId()).OrderBy(r => r.ReceiptNo);
        if (!includeBatch) return Ok(await options.Select(r => r.ReceiptNo).ToListAsync(ct));
        var lots = from receipt in options
                   join batch in db.Batches on receipt.BatchId equals batch.BatchId
                   orderby receipt.ReceiptNo
                   select new StationReceiptOption(receipt.ReceiptNo, batch.BatchCode);
        return Ok(await lots.ToListAsync(ct));
    }

    [HttpPut]
    public async Task<IActionResult> Change(string code, StationWorkChange req, CancellationToken ct)
    {
        try
        {
            return await db.InTransactionAsync(async () =>
            {
                var owner = me.RequireOperatorId();
                var device = await db.Devices.FromSqlInterpolated($"SELECT * FROM dbo.device WITH (UPDLOCK,HOLDLOCK) WHERE device_code = {code}")
                    .AvailableTo(db, owner).SingleOrDefaultAsync(d => d.DeviceType == "Station" && d.Status != "Removed", ct)
                    ?? throw new NotFoundException("device.not_found", "Không tìm thấy trạm.");
                if (device.WorkId.HasValue && (device.WorkOperatorId ?? device.OperatorId) != owner || req.ExpectedId != device.WorkId || device.WorkId.HasValue && req.Mode != null)
                    throw new ConflictException("device.work_changed", "Tải lại trạng thái và kết thúc lượt hiện tại trước.");
                if (req.Mode is null && req.Reference is not null)
                    throw new BusinessRuleException("device.work_invalid", "Chọn chế độ trước khi chọn phiếu hoặc lô.");
                var state = device.StationStateJson is null ? null : JsonSerializer.Deserialize<StationRuntimeState>(device.StationStateJson, DeviceIngestService.Json);
                if (state?.Busy == true || (device.WorkId != null && state?.WorkId == device.WorkId && (state.IntakeLoadPresent || state.FinalIntakeReadingId != null)) ||
                    await db.MeasurementSessions.AnyAsync(s => s.StationDeviceId == device.DeviceId && s.Status == "Open", ct))
                    throw new ConflictException("device.work_busy", "Hoàn tất con hiện tại và nhấc cua khỏi cân trước khi đổi lượt.");
                if (req.Mode == "Intake" && (device.Source != "Real" || !await Receipts(device, owner).Select(r => r.ReceiptNo).ContainsAsync(req.Reference!, ct)))
                    throw new BusinessRuleException("device.invalid_receipt", "Chọn phiếu đang kiểm đầu vào trên trạm thật của trại.");
                if (req.Mode == "Grading" && !await db.Batches.AnyAsync(b => b.OperatorId == owner && b.BatchCode == req.Reference &&
                    (b.HasHolding ? b.Status == "Harvesting" : b.Status == "Sourcing" || b.Status == "Selling" || b.Status == "GradingTest"), ct))
                    throw new BusinessRuleException("device.invalid_batch", "Lô chưa sẵn sàng để phân hạng.");
                device.WorkId = req.Mode is null ? null : Guid.NewGuid();
                device.WorkOperatorId = req.Mode is null ? null : owner;
                device.WorkMode = req.Mode;
                device.WorkReference = req.Reference;
                await db.SaveChangesAsync(ct);
                return Ok(new { id = device.WorkId, mode = device.WorkMode, reference = device.WorkReference });
            }, ct, IsolationLevel.Serializable);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ConflictException("device.receipt_busy", "Một trạm khác đang cân cho phiếu nhập này.");
        }
    }
}
