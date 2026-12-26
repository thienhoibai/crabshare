using System.Globalization;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Devices;

/// <summary>
/// Chuẩn hoá và đối chiếu lịch quét tự động hằng ngày cho camera chạy dàn (múi giờ Việt Nam UTC+7).
/// </summary>
public static partial class RailCameraSchedule
{
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    public const int MaxSlotsPerDay = 6;
    public static readonly TimeSpan TriggerWindow = TimeSpan.FromMinutes(15);

    [GeneratedRegex("^([01]\\d|2[0-3]):[0-5]\\d$")]
    private static partial Regex TimePattern();

    public static string[] NormalizeTimes(IEnumerable<string>? raw)
    {
        if (raw is null) return [];
        var unique = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var item in raw)
        {
            var t = item?.Trim() ?? "";
            if (t.Length == 0) continue;
            if (!TimePattern().IsMatch(t))
                throw new BusinessRuleException("device.schedule_time_invalid", "Khung giờ phải có dạng HH:mm (00:00 đến 23:59).");
            unique.Add(t);
        }
        if (unique.Count > MaxSlotsPerDay)
            throw new BusinessRuleException("device.schedule_too_many", $"Tối đa {MaxSlotsPerDay} khung giờ quét mỗi ngày.");
        return [.. unique];
    }

    public static IReadOnlyList<string> ParseTimes(string? csv)
        => string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public sealed record DueSlot(string Label, DateTimeOffset SlotAt);

    /// <summary>
    /// Trả về khung giờ đến hạn mới nhất chưa từng kích hoạt (trong cửa sổ 15 phút gần nhất theo giờ Việt Nam).
    /// </summary>
    public static DueSlot? FindDueSlot(string? csv, DateTimeOffset now, DateTimeOffset? lastTriggeredAt)
    {
        var times = ParseTimes(csv);
        if (times.Count == 0) return null;

        var vnNow = now.ToOffset(VietnamOffset);
        var today = DateOnly.FromDateTime(vnNow.DateTime);
        DueSlot? latest = null;

        for (var dayDelta = -1; dayDelta <= 0; dayDelta++)
        {
            var date = today.AddDays(dayDelta);
            foreach (var label in times)
            {
                if (!TimeOnly.TryParseExact(label, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                    continue;
                var slotAt = new DateTimeOffset(date.ToDateTime(time), VietnamOffset);
                if (slotAt > now || now - slotAt >= TriggerWindow) continue;
                if (lastTriggeredAt is { } prev && prev >= slotAt) continue;
                if (latest is null || slotAt > latest.SlotAt)
                    latest = new DueSlot(label, slotAt);
            }
        }
        return latest;
    }
}

/// <summary>Đẩy lệnh ScanRack tự động khi camera chạy dàn đến khung giờ đã hẹn và không có lệnh chờ (tránh dồn lệnh khi mất mạng).</summary>
public sealed class RailCameraScheduleService(AppDbContext db, TimeProvider clock, ILogger<RailCameraScheduleService> logger)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var candidates = await db.Devices
            .Where(d => d.DeviceType == "RailCamera" && d.Status == "Active" && d.AutoScanEnabled && d.AutoScanTimes != null)
            .ToListAsync(ct);

        var enqueued = 0;
        foreach (var d in candidates)
        {
            var due = RailCameraSchedule.FindDueSlot(d.AutoScanTimes, now, d.AutoScanLastTriggeredAt);
            if (due is null) continue;
            if (await db.DeviceCommands.AnyAsync(c => c.DeviceId == d.DeviceId && c.Status == "Pending", ct)) continue;
            var hasOpenBoxes = await (
                from ba in db.BoxAssignments.AsNoTracking()
                join s in db.PhysicalSlots.AsNoTracking() on ba.SlotId equals s.SlotId
                where ba.LeftAt == null
                    && s.OperatorId == d.OperatorId
                    && (d.ScopeRackCode == null || s.RowCode == d.ScopeRackCode)
                select ba.InventoryRecordId).AnyAsync(ct);
            if (!hasOpenBoxes) continue;

            db.DeviceCommands.Add(new DeviceCommand
            {
                DeviceId = d.DeviceId,
                CommandType = "ScanRack",
                BoxCode = null,
                Status = "Pending",
                Reason = $"Quét tự động theo lịch {due.Label}",
                CreatedBy = null,
                CreatedAt = now,
            });
            d.AutoScanLastTriggeredAt = now;
            d.UpdatedAt = now;
            enqueued++;
            logger.LogInformation("Lịch quét tự động đẩy lệnh ScanRack cho {DeviceCode} (khung {Slot}).", d.DeviceCode, due.Label);
        }

        if (enqueued > 0) await db.SaveChangesAsync(ct);
        return enqueued;
    }
}

public sealed class RailCameraScheduleJob(IServiceScopeFactory scopes, ILogger<RailCameraScheduleJob> logger, IConfiguration config)
    : RecurringJob(scopes, logger, config)
{
    public const string EnabledKey = "Devices:ScanScheduleJob:Enabled";
    private readonly bool enabled = config.GetValue(EnabledKey, true);
    protected override TimeSpan Interval => TimeSpan.FromSeconds(30);
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => enabled ? base.ExecuteAsync(stoppingToken) : Task.CompletedTask;
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct) => services.GetRequiredService<RailCameraScheduleService>().RunAsync(ct);
}
