using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests;

public partial class ProductionLogTests
{
    private static string PreviewPath(Farm farm, DateOnly? day = null)
        => $"/api/batches/{farm.Code}/production-logs/preview" + (day is { } d ? $"?logDate={d:yyyy-MM-dd}" : "");

    private async Task<(long HoldingId, long DeviceId, long ReadingId)> SeedWaterAsync(
        Farm farm, decimal? ph, decimal? temp, decimal? salinity, string quality = "Calibrated",
        DateTimeOffset? measuredAt = null, long? targetBatchId = null, long? targetHoldingId = null)
    {
        return await Db(async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var batchId = targetBatchId ?? farm.BatchId;
            var holdingId = targetHoldingId ?? await db.HoldingOperations
                .Where(h => h.BatchId == batchId)
                .OrderByDescending(h => h.BatchRecordId)
                .Select(h => (long?)h.BatchRecordId)
                .FirstOrDefaultAsync() ?? 0;
            if (holdingId == 0)
            {
                var holding = new HoldingOperation
                {
                    HoldingCode = "H" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                    BatchId = batchId,
                    Method = "RAS",
                    StockedAt = now.AddDays(-5),
                    ExpectedEndDate = DateOnly.FromDateTime(now.AddDays(30).DateTime),
                    ResponsibleUserId = farm.UserId,
                    Status = "Active",
                    CreatedAt = now,
                };
                db.HoldingOperations.Add(holding);
                await db.SaveChangesAsync();
                holdingId = holding.BatchRecordId;
            }
            var device = new Device
            {
                DeviceCode = "WS-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
                DeviceType = "WaterSensor",
                OperatorId = farm.OperatorId,
                ScopeType = "Holding",
                ScopeHoldingId = holdingId,
                KeyHash = new string('a', 64),
                KeyPrefix = "TEST1234",
                Source = "Real",
                Status = "Active",
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Devices.Add(device);
            await db.SaveChangesAsync();
            var reading = new WaterReading
            {
                DeviceId = device.DeviceId,
                HoldingId = holdingId,
                BatchId = batchId,
                MessageId = Guid.NewGuid(),
                MeasuredAt = measuredAt ?? now.AddMinutes(-5),
                ReceivedAt = now,
                Ph = ph,
                TemperatureC = temp,
                SalinityPpt = salinity,
                Quality = quality,
            };
            db.WaterReadings.Add(reading);
            await db.SaveChangesAsync();
            return (holdingId, device.DeviceId, reading.DeviceRecordId);
        });
    }

    private async Task SeedFeedPlanAsync(Farm farm, decimal totalFeedKg = 13.4m, short cycleDays = 35, string status = "InProduction")
    {
        await Db(async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var batch = await db.Batches.SingleAsync(b => b.BatchId == farm.BatchId);
            batch.CycleDays = cycleDays;
            batch.Status = status;
            batch.HasHolding = true;
            batch.FundingOpenAt = now.AddDays(-10);
            batch.ApprovedAt = now.AddDays(-12);
            batch.StockedAt = now.AddDays(-5);
            var cost = new StandardCostVersion
            {
                BatchId = farm.BatchId,
                VersionNo = 1,
                Status = "Draft",
                CreatedAt = now.AddDays(-12),
                UpdatedAt = now.AddDays(-12),
            };
            cost.StandardCostItems.Add(new StandardCostItem
            {
                Category = "Feed",
                Description = "Thức ăn RAS",
                Quantity = totalFeedKg,
                Unit = "kg",
                UnitPrice = 30_000m,
                CostBearer = "Batch",
                CreatedAt = now.AddDays(-12),
            });
            db.StandardCostVersions.Add(cost);
            await db.SaveChangesAsync();
            cost.Status = "Locked";
            cost.ApprovedAt = now.AddDays(-11);
            cost.LockedAt = now.AddDays(-10);
            cost.UpdatedAt = now.AddDays(-10);
            await db.SaveChangesAsync();
            return true;
        });
    }

    [Fact]
    public async Task Preview_and_record_lock_calibrated_iot_water_and_confirm_feed_plan()
    {
        var farm = await Setup();
        await SeedFeedPlanAsync(farm, totalFeedKg: 13.4m, cycleDays: 30, status: "InProduction");
        var (_, _, readingId) = await SeedWaterAsync(farm, ph: 8.04m, temp: 28.64m, salinity: 20.26m, quality: "Calibrated");
        using var client = Client(farm.UserId);

        var preview = await client.GetFromJsonAsync<JsonElement>(PreviewPath(farm));
        Assert.True(preview.GetProperty("canRecord").GetBoolean());
        Assert.True(preview.GetProperty("ph").GetProperty("locked").GetBoolean());
        Assert.Equal(8.0m, preview.GetProperty("ph").GetProperty("value").GetDecimal());
        Assert.Equal(28.6m, preview.GetProperty("waterTempC").GetProperty("value").GetDecimal());
        Assert.Equal(20.3m, preview.GetProperty("salinityPpt").GetProperty("value").GetDecimal());
        Assert.Equal("Growing", preview.GetProperty("feedPhase").GetString());
        Assert.Equal(0.447m, preview.GetProperty("plannedFeedKg").GetDecimal());

        // Cố ghi đè số đo cảm biến -> 422.
        await Error(await client.PostAsJsonAsync(Path(farm), new
        {
            feedMode = "Plan",
            ph = 7.1m,
            phReadingId = readingId,
            waterTempReadingId = readingId,
            salinityReadingId = readingId,
        }), HttpStatusCode.UnprocessableEntity, "production.iot_water_locked");

        // readingId cũ/sai -> 409.
        await Error(await client.PostAsJsonAsync(Path(farm), new
        {
            feedMode = "Plan",
            phReadingId = readingId + 99999,
            waterTempReadingId = readingId,
            salinityReadingId = readingId,
        }), HttpStatusCode.Conflict, "production.water_reading_changed");

        // Xác nhận hợp lệ không cần gửi số đo nước hay thức ăn; Source vẫn là Manual cho M2.
        using var ok = await client.PostAsJsonAsync(Path(farm), new
        {
            feedMode = "Plan",
            phReadingId = readingId,
            waterTempReadingId = readingId,
            salinityReadingId = readingId,
            note = "Xác nhận theo định mức",
        });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var saved = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Manual", saved.GetProperty("source").GetString());
        Assert.Equal(8.0m, saved.GetProperty("ph").GetDecimal());
        Assert.Equal(28.6m, saved.GetProperty("waterTempC").GetDecimal());
        Assert.Equal(20.3m, saved.GetProperty("salinityPpt").GetDecimal());
        Assert.Equal(0.447m, saved.GetProperty("feedKg").GetDecimal());
    }

    [Fact]
    public async Task Suspect_uncalibrated_and_future_readings_are_ignored_and_actual_zero_kg_is_allowed()
    {
        var farm = await Setup();
        var other = await Setup();
        var now = DateTimeOffset.UtcNow;
        await SeedWaterAsync(farm, ph: 7.5m, temp: 27.0m, salinity: 18.0m, quality: "Suspect", measuredAt: now.AddMinutes(-2));
        await SeedWaterAsync(farm, ph: 7.6m, temp: 27.1m, salinity: 18.1m, quality: "Uncalibrated", measuredAt: now.AddMinutes(-1));
        await SeedWaterAsync(farm, ph: 7.7m, temp: 27.2m, salinity: 18.2m, quality: "Calibrated", measuredAt: now.AddHours(2));
        await SeedWaterAsync(farm, ph: 7.8m, temp: 27.3m, salinity: 18.3m, quality: "Calibrated", targetBatchId: other.BatchId);
        using var client = Client(farm.UserId);

        var preview = await client.GetFromJsonAsync<JsonElement>(PreviewPath(farm));
        Assert.False(preview.GetProperty("ph").GetProperty("locked").GetBoolean());
        Assert.False(preview.GetProperty("waterTempC").GetProperty("locked").GetBoolean());
        Assert.False(preview.GetProperty("salinityPpt").GetProperty("locked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("plannedFeedKg").ValueKind);

        // Không có định mức mà gửi Plan -> 422.
        await Error(await client.PostAsJsonAsync(Path(farm), new
        {
            feedMode = "Plan", ph = 8.0m, waterTempC = 28.0m, salinityPpt = 20.0m,
        }), HttpStatusCode.UnprocessableEntity, "production.feed_plan_missing");

        // Nhập tay đầy đủ với Actual 0 kg -> 201.
        using var ok = await client.PostAsJsonAsync(Path(farm), new
        {
            feedMode = "Actual", feedKg = 0m, ph = 8.0m, waterTempC = 28.0m, salinityPpt = 20.0m,
        });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var saved = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Manual", saved.GetProperty("source").GetString());
        Assert.Equal(0m, saved.GetProperty("feedKg").GetDecimal());
    }

    [Fact]
    public async Task Selling_batch_uses_maintenance_half_feed_plan()
    {
        var farm = await Setup(configure: false, status: "Selling");
        await SeedFeedPlanAsync(farm, totalFeedKg: 13.4m, cycleDays: 30, status: "Selling");
        using var client = Client(farm.UserId);

        var preview = await client.GetFromJsonAsync<JsonElement>(PreviewPath(farm));
        Assert.Equal("Maintenance", preview.GetProperty("feedPhase").GetString());
        Assert.Equal(0.223m, preview.GetProperty("plannedFeedKg").GetDecimal());
    }
}
