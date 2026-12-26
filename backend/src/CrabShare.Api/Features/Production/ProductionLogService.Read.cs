using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Production;

public sealed partial class ProductionLogService
{
    private async Task RequireRoleAsync(string role, CancellationToken ct)
    {
        if (!me.IsInRole(role) || !await db.AppUsers.AnyAsync(u => u.UserId == me.UserId && u.Status == "Active", ct)
            || !await db.AppUserRoles.AnyAsync(r => r.UserId == me.UserId && r.RoleCode == role, ct)) throw Denied();
    }

    private async Task<bool> HasRoleAsync(string role, CancellationToken ct)
        => me.IsInRole(role) && await db.AppUserRoles.AnyAsync(r => r.UserId == me.UserId && r.RoleCode == role, ct);

    private async Task<Batch> ReadableBatchAsync(string code, CancellationToken ct)
    {
        var userId = me.UserId;
        if (!await db.AppUsers.AnyAsync(u => u.UserId == userId && u.Status == "Active", ct)) throw Denied();
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        if (await HasRoleAsync(Roles.PlatformAdmin, ct)) return batch;
        if (await HasRoleAsync(Roles.OperatorMember, ct))
        {
            var member = await MemberAsync(false, ct);
            if (member.OperatorId == batch.OperatorId) return batch;
        }
        if (await HasRoleAsync(Roles.Investor, ct) &&
            (await db.CapitalShares.AnyAsync(s => s.BatchId == batch.BatchId && s.InvestorId == userId, ct)
             || await db.Contributions.AnyAsync(c => c.BatchId == batch.BatchId && c.InvestorId == userId && c.Status == "Confirmed", ct))) return batch;
        throw Denied();
    }

    public async Task<ProductionThresholdState> ThresholdsAsync(string code, CancellationToken ct)
    {
        var batch = await ReadableBatchAsync(code, ct);
        var current = await CurrentThresholdAsync(batch.BatchId, ct);
        var canConfigure = false;
        var canRecord = false;
        if (await HasRoleAsync(Roles.OperatorMember, ct))
        {
            var member = await MemberAsync(false, ct);
            var farmStatus = member.OperatorId == batch.OperatorId
                ? await db.Operators.Where(o => o.OperatorId == member.OperatorId).Select(o => o.Status).SingleOrDefaultAsync(ct)
                : null;
            var canOperate = farmStatus is "Approved" or "Suspended";
            canConfigure = canOperate && member.MemberRole == "Owner" && IsConfigurationState(batch.Status)
                && (farmStatus == "Approved" || batch.Status is not ("Draft" or "PendingApproval"));
            canRecord = canOperate && await IsRecordingBatchAsync(batch, ct);
        }
        return new(Today(), canConfigure, canRecord, current is null ? null : ThresholdResponse(current));
    }

    public async Task<ProductionLogPreviewResponse> PreviewAsync(string code, DateOnly? logDate, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        if (batch.OperatorId != member.OperatorId) throw Denied();
        var farmStatus = await db.Operators.AsNoTracking().Where(o => o.OperatorId == member.OperatorId).Select(o => o.Status).SingleOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.ToOffset(VietnamOffset).DateTime);
        var day = logDate ?? today;
        if (day > today)
            throw new BusinessRuleException("production.invalid_log_date", "Không ghi nhật ký cho ngày trong tương lai.");
        var existing = await db.ProductionLogs.AsNoTracking()
            .Include(l => l.Batch).Include(l => l.ThresholdVersion)
            .SingleOrDefaultAsync(l => l.BatchId == batch.BatchId && l.LogDate == day && l.Source == "Manual", ct);
        var canOperate = farmStatus is "Approved" or "Suspended";
        var canRecord = canOperate && await IsRecordingBatchAsync(batch, ct) && existing is null;
        if (canRecord && day < today)
        {
            var dayStart = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), VietnamOffset);
            var dayEnd = dayStart.AddDays(1);
            canRecord = await db.Alerts.AnyAsync(a => a.BatchId == batch.BatchId && a.AlertType == "DataSilence"
                && a.Status != "Resolved" && a.RaisedAt >= dayStart && a.RaisedAt < dayEnd, ct);
        }
        var ctx = await ResolveDayContextAsync(batch, day, now, ct);
        return new(batch.BatchCode, day, canRecord, existing is not null, existing is null ? null : LogResponse(existing),
            ctx.PlannedFeedKg, ctx.FeedPhase, ctx.FeedPlanNote, ctx.Ph, ctx.WaterTempC, ctx.SalinityPpt);
    }

    private sealed record DayContext(decimal? PlannedFeedKg, string? FeedPhase, string? FeedPlanNote,
        WaterMetricPreview Ph, WaterMetricPreview WaterTempC, WaterMetricPreview SalinityPpt);

    private async Task<DayContext> ResolveDayContextAsync(Batch batch, DateOnly day, DateTimeOffset now, CancellationToken ct)
    {
        var dayStart = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), VietnamOffset);
        var dayEnd = dayStart.AddDays(1);
        var effectiveEnd = dayEnd < now ? dayEnd : now;
        var holdingId = await db.HoldingOperations.AsNoTracking()
            .Where(h => h.BatchId == batch.BatchId)
            .OrderByDescending(h => h.BatchRecordId)
            .Select(h => (long?)h.BatchRecordId)
            .FirstOrDefaultAsync(ct);

        var dayReadings = await db.WaterReadings.AsNoTracking()
            .Where(w => w.BatchId == batch.BatchId
                && (holdingId == null || w.HoldingId == holdingId)
                && w.MeasuredAt >= dayStart && w.MeasuredAt < dayEnd && w.MeasuredAt <= effectiveEnd)
            .OrderByDescending(w => w.MeasuredAt).ThenByDescending(w => w.DeviceRecordId)
            .Join(db.Devices.AsNoTracking(), w => w.DeviceId, d => d.DeviceId,
                (w, d) => new { w.DeviceRecordId, w.MeasuredAt, w.Ph, w.TemperatureC, w.SalinityPpt, w.Quality, d.DeviceCode, d.Source })
            .Take(500)
            .ToListAsync(ct);

        WaterMetricPreview Metric(Func<int, decimal?> pick, decimal min, decimal max)
        {
            for (var i = 0; i < dayReadings.Count; i++)
            {
                var r = dayReadings[i];
                if (r.Quality != "Calibrated") continue;
                var raw = pick(i);
                if (raw is not { } v) continue;
                var rounded = Math.Round(v, 1, MidpointRounding.AwayFromZero);
                if (rounded < min || rounded > max) continue;
                return new(rounded, true, r.DeviceRecordId, r.MeasuredAt, r.DeviceCode, r.Source, r.Quality, null);
            }
            var bad = false;
            for (var i = 0; i < dayReadings.Count; i++)
            {
                if (dayReadings[i].Quality != "Calibrated" && pick(i) is not null) { bad = true; break; }
            }
            return new(null, false, null, null, null, null, null,
                bad ? "Cảm biến chưa hiệu chuẩn hoặc dữ liệu nghi ngờ — cần đo thủ công." : "Chưa có số đo cảm biến hợp lệ trong ngày — cần đo thủ công.");
        }

        var ph = Metric(i => dayReadings[i].Ph, 0m, 14m);
        var temp = Metric(i => dayReadings[i].TemperatureC, -273.1m, 999.9m);
        var salinity = Metric(i => dayReadings[i].SalinityPpt, 0m, 999.9m);

        var (plannedFeedKg, feedPhase, feedPlanNote) = await ResolvePlannedFeedAsync(batch, day, ct);
        return new(plannedFeedKg, feedPhase, feedPlanNote, ph, temp, salinity);
    }

    private async Task<(decimal? Kg, string? Phase, string? Note)> ResolvePlannedFeedAsync(Batch batch, DateOnly day, CancellationToken ct)
    {
        if (batch.SeedQuantity <= 0 || batch.CycleDays <= 0)
            return (null, null, "Chưa có định mức — nhập lượng thức ăn thực tế.");
        var costVersion = await db.StandardCostVersions.AsNoTracking()
            .Include(v => v.StandardCostItems)
            .Where(v => v.BatchId == batch.BatchId && v.Status != "Superseded")
            .OrderByDescending(v => v.Status == "Locked")
            .ThenByDescending(v => v.VersionNo)
            .FirstOrDefaultAsync(ct);
        if (costVersion is null)
            return (null, null, "Chưa có định mức — nhập lượng thức ăn thực tế.");
        var feedItems = costVersion.StandardCostItems
            .Where(i => (i.CostBearer is null or "Batch") && i.Category == "Feed")
            .ToList();
        if (feedItems.Count != 1 || !CostNormEvaluator.IsKg(feedItems[0].Unit) || feedItems[0].Quantity <= 0)
            return (null, null, "Chưa có định mức theo kg — nhập lượng thức ăn thực tế.");
        var stockedAt = await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: false, ct) ?? batch.StockedAt;
        if (stockedAt is not { } t0)
            return (null, null, "Lô chưa có ngày thả để xác định giai đoạn ăn — nhập lượng thức ăn thực tế.");
        var dayOfCycle = day.DayNumber - HoldingStartPolicy.ToVnDate(t0).DayNumber + 1;
        if (dayOfCycle <= 0)
            return (null, null, "Ngày ghi trước ngày thả cua — nhập lượng thức ăn thực tế.");

        var norms = await CostNormEvaluator.LoadAsync(parameters, batch.FundingOpenAt ?? batch.ApprovedAt, ct);
        var effectiveFeedDays = CostNormEvaluator.EffectiveFeedDays(batch, norms);
        var baseDailyKg = feedItems[0].Quantity / effectiveFeedDays;
        var scale = batch.FundedQuantity is { } funded && funded > 0 && funded != batch.SeedQuantity
            ? (decimal)funded / batch.SeedQuantity
            : 1m;
        var isMaintenance = batch.Status is "Selling" or "Liquidating"
            || (batch.HarvestStartedAt is { } hs && day >= HoldingStartPolicy.ToVnDate(hs))
            || dayOfCycle > batch.CycleDays;
        var factor = isMaintenance ? 0.5m : 1m;
        var kg = Math.Round(baseDailyKg * scale * factor, 3, MidpointRounding.AwayFromZero);
        var phase = isMaintenance ? "Maintenance" : "Growing";
        var note = isMaintenance
            ? $"Giai đoạn duy trì (50% định mức, tính từ kế hoạch {feedItems[0].Quantity:0.###} kg / {effectiveFeedDays:0.#} ngày quy đổi)."
            : $"Giai đoạn nuôi (100% định mức, tính từ kế hoạch {feedItems[0].Quantity:0.###} kg / {effectiveFeedDays:0.#} ngày quy đổi).";
        return (kg, phase, note);
    }

    public async Task<PagedResult<ProductionLogResponse>> ListAsync(string code, ProductionLogFilter filter, PageQuery paging, CancellationToken ct)
    {
        var batch = await ReadableBatchAsync(code, ct);
        return await ReadLogsAsync(db.ProductionLogs.Where(l => l.BatchId == batch.BatchId), filter, paging, ct);
    }

    public async Task<PagedResult<ProductionLogResponse>> ListMineAsync(ProductionLogFilter filter, PageQuery paging, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        return await ReadLogsAsync(db.ProductionLogs.Where(l => l.Batch.OperatorId == member.OperatorId), filter, paging, ct);
    }

    private static IQueryable<ProductionLog> FilterLogs(IQueryable<ProductionLog> query, ProductionLogFilter filter)
    {
        if (filter.From is { } from) query = query.Where(l => l.LogDate >= from);
        if (filter.To is { } to) query = query.Where(l => l.LogDate <= to);
        return query;
    }

    private static async Task<PagedResult<ProductionLogResponse>> ReadLogsAsync(IQueryable<ProductionLog> query, ProductionLogFilter filter, PageQuery paging, CancellationToken ct)
    {
        BatchService.Validate(filter); BatchService.Validate(paging);
        var page = await FilterLogs(query, filter).AsNoTracking().Include(l => l.Batch).Include(l => l.ThresholdVersion)
            .OrderByDescending(l => l.LogDate).ThenByDescending(l => l.CareRecordId).ToPagedAsync(paging, ct);
        return new(page.Items.Select(LogResponse).ToList(), page.Page, page.PageSize, page.Total);
    }

    public async Task<PagedResult<ProductionBatchResponse>> BatchesAsync(PageQuery paging, CancellationToken ct)
    {
        BatchService.Validate(paging);
        var member = await MemberAsync(false, ct);
        var eligibleQuery = db.Batches.AsNoTracking().Where(b => b.OperatorId == member.OperatorId &&
            (b.Status == "Stocked" || b.Status == "InProduction" || b.Status == "Harvesting"
                || ((b.Status == "Selling" || b.Status == "Liquidating") && b.HasHolding
                    && db.BoxAssignments.Any(a => a.BatchId == b.BatchId && a.LeftAt == null
                        && db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && c.BatchId == b.BatchId
                            && (c.InventoryStatus == "Holding" || c.InventoryStatus == "Graded" || c.InventoryStatus == "Allocated"))))));
        var batches = await eligibleQuery
            .OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.BatchId).ToPagedAsync(paging, ct);
        var ids = batches.Items.Select(b => b.BatchId).ToArray();
        var today = Today();
        if (ids.Length == 0) return new([], batches.Page, batches.PageSize, batches.Total);
        var latest = await db.ProductionLogs.AsNoTracking().Where(l => ids.Contains(l.BatchId) &&
            !db.ProductionLogs.Any(other => other.BatchId == l.BatchId && (other.LogDate > l.LogDate || (other.LogDate == l.LogDate && other.CareRecordId > l.CareRecordId))))
            .Include(l => l.Batch).Include(l => l.ThresholdVersion).ToDictionaryAsync(l => l.BatchId, ct);
        var logged = await db.ProductionLogs.Where(l => ids.Contains(l.BatchId) && l.LogDate == today && l.Source == "Manual").Select(l => l.BatchId).ToListAsync(ct);
        var hasUnits = (await db.CrabUnits.AsNoTracking().Where(c => ids.Contains(c.BatchId)).Select(c => c.BatchId).Distinct().ToListAsync(ct)).ToHashSet();
        var boxedAlive = await db.BoxAssignments.AsNoTracking()
            .Where(a => ids.Contains(a.BatchId) && a.LeftAt == null
                && db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && c.BatchId == a.BatchId
                    && (c.InventoryStatus == "Holding" || c.InventoryStatus == "Graded" || c.InventoryStatus == "Allocated")))
            .GroupBy(a => a.BatchId).Select(g => new { BatchId = g.Key, Count = g.Select(x => x.CrabUnitId).Distinct().Count() })
            .ToDictionaryAsync(g => g.BatchId, g => g.Count, ct);
        var legacyAlive = await db.CrabItems.Where(c => ids.Contains(c.BatchId) && c.Status == "Growing").GroupBy(c => c.BatchId).Select(g => new { BatchId = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.BatchId, g => g.Count, ct);
        var canOperate = await db.Operators.AnyAsync(o => o.OperatorId == member.OperatorId && (o.Status == "Approved" || o.Status == "Suspended"), ct);
        var result = batches.Items.Select(b => new ProductionBatchResponse(b.BatchCode, b.Title, b.CrabType, b.Status, b.CycleDays, b.SeedQuantity,
            hasUnits.Contains(b.BatchId) ? boxedAlive.GetValueOrDefault(b.BatchId) : legacyAlive.GetValueOrDefault(b.BatchId),
            b.StockedAt is { } stocked ? today.DayNumber - DateOnly.FromDateTime(stocked.ToOffset(VietnamOffset).DateTime).DayNumber + 1 : null,
            latest.TryGetValue(b.BatchId, out var log) ? LogResponse(log) : null, logged.Contains(b.BatchId),
            canOperate && (b.Status is "InProduction" or "Harvesting" || (b.Status is "Selling" or "Liquidating" && b.HasHolding && boxedAlive.GetValueOrDefault(b.BatchId) > 0)),
            today)).ToList();
        return new(result, batches.Page, batches.PageSize, batches.Total);
    }
}
