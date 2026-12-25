using System.Data;
using System.Globalization;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Production;

public sealed partial class ProductionLogService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit)
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static DateOnly VietnamDate(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(VietnamOffset).DateTime);
    private DateOnly Today() => VietnamDate(clock.GetUtcNow());
    private static bool IsRecordingState(string status) => status is "InProduction" or "Harvesting";
    private static bool IsConfigurationState(string status) => status is "Draft" or "PendingApproval" or "Funding" or "Stocked" or "InProduction" or "Harvesting";
    private static ConflictException Duplicate(DateOnly? day) => new("production.log_exists",
        $"Lô này đã có nhật ký thủ công cho {(day is { } d ? $"ngày {d:dd/MM/yyyy}" : "hôm nay")}.");
    private static ForbiddenException Denied() => new("production.access_denied", "Bạn không có quyền truy cập dữ liệu nuôi của lô này.");

    public Task<ProductionThresholdResponse> ConfigureAsync(string code, ProductionThresholdRequest request, CancellationToken ct)
    {
        BatchService.Validate(request);
        return WriteAsync(async () =>
        {
            var member = await MemberAsync(true, ct);
            var (batch, farm) = await LockBatchAsync(code, member.OperatorId, ct);
            if (farm.Status != "Approved" && batch.Status is "Draft" or "PendingApproval")
                throw new BusinessRuleException("production.operator_not_approved", "Operator cần ở trạng thái Approved để cấu hình ngưỡng cho lô chưa mở.");
            if (!IsConfigurationState(batch.Status))
                throw new BusinessRuleException("production.invalid_state", "Trạng thái lô hiện tại không cho phép thay đổi ngưỡng.");
            var current = await CurrentThresholdAsync(batch.BatchId, ct);
            if ((current?.VersionNo ?? 0) != request.ExpectedVersionNo)
                throw new ConflictException("production.thresholds_changed", "Ngưỡng của lô vừa được thay đổi. Vui lòng tải lại trước khi lưu.");
            if (current is not null && current.PhMin == request.PhMin && current.PhMax == request.PhMax
                && current.WaterTempMinC == request.WaterTempMinC && current.WaterTempMaxC == request.WaterTempMaxC
                && current.SalinityMinPpt == request.SalinityMinPpt && current.SalinityMaxPpt == request.SalinityMaxPpt)
                return ThresholdResponse(current);
            var version = new ProductionThresholdVersion
            {
                BatchId = batch.BatchId,
                VersionNo = checked((current?.VersionNo ?? 0) + 1),
                PhMin = request.PhMin!.Value,
                PhMax = request.PhMax!.Value,
                WaterTempMinC = request.WaterTempMinC!.Value,
                WaterTempMaxC = request.WaterTempMaxC!.Value,
                SalinityMinPpt = request.SalinityMinPpt!.Value,
                SalinityMaxPpt = request.SalinityMaxPpt!.Value,
                CreatedBy = me.UserId,
                CreatedAt = clock.GetUtcNow(),
            };
            db.ProductionThresholdVersions.Add(version);
            await db.SaveChangesAsync(ct);
            var result = ThresholdResponse(version);
            await audit.WriteAsync("production_threshold", version.BatchRecordId, "configure",
                current is null ? null : ThresholdResponse(current), result, version.CreatedAt, ct);
            return result;
        }, ct);
    }

    public async Task<ProductionLogResponse> RecordAsync(string code, ProductionLogRequest request, CancellationToken ct)
    {
        BatchService.Validate(request);
        try
        {
            return await WriteAsync(async () =>
            {
                var member = await MemberAsync(false, ct);
                var (batch, _) = await LockBatchAsync(code, member.OperatorId, ct);
                var now = clock.GetUtcNow();
                var today = VietnamDate(now);
                var day = request.LogDate ?? today;
                if (!IsRecordingState(batch.Status))
                    throw new BusinessRuleException("production.invalid_state", day < today
                        ? "Lô không còn ở giai đoạn ghi nhật ký nên không ghi bù được. Hồ sơ còn thiếu ngày thì giải trình ở mốc giữa vụ."
                        : "Chỉ ghi nhật ký cho lô đang nuôi hoặc đang thu hoạch.");
                if (day > today)
                    throw new BusinessRuleException("production.invalid_log_date", "Không ghi nhật ký cho ngày trong tương lai.");
                if (await db.ProductionLogs.AnyAsync(l => l.BatchId == batch.BatchId && l.LogDate == day && l.Source == "Manual", ct))
                    throw Duplicate(request.LogDate);
                if (day < today) await RequireBackfillableAsync(batch, day, ct);
                var dayStart = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), VietnamOffset);
                var dayEnd = dayStart.AddDays(1);
                // BR-115 (v1.5): chỉ số nước chỉ vẽ biểu đồ, chưa đặt ngưỡng và không cảnh báo theo ngưỡng.
                // Ngưỡng cũ (nếu lô đã cấu hình) chỉ còn dùng để gắn cờ OutOfRange cho dễ đọc, không tạo cảnh báo.
                var threshold = await CurrentThresholdAsync(batch.BatchId, ct);
                var violations = threshold is null ? [] : Violations(request, threshold);
                var log = new ProductionLog
                {
                    Batch = batch,
                    BatchId = batch.BatchId,
                    LogDate = day,
                    Source = "Manual",
                    Ph = request.Ph,
                    WaterTempC = request.WaterTempC,
                    SalinityPpt = request.SalinityPpt,
                    FeedKg = request.FeedKg,
                    Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                    PlausibilityFlag = violations.Count == 0 ? "Ok" : "OutOfRange",
                    ThresholdVersion = threshold,
                    ThresholdVersionId = threshold?.BatchRecordId,
                    RecordedBy = me.UserId,
                    ReceivedAt = now,
                    CreatedAt = now,
                };
                db.ProductionLogs.Add(log);
                // DB chặn nhật ký trùng ngày; chỉ tạo cảnh báo sau khi lưu nhật ký thành công.
                await db.SaveChangesAsync(ct);
                var result = LogResponse(log);
                await audit.WriteAsync("production_log", log.CareRecordId, result.Backfilled ? "backfill" : "record", null, result, now, ct);
                // Ghi nhật ký cho ngày D thì cảnh báo thiếu nhật ký của ngày D tự đóng (không cần Admin).
                var silent = await db.Alerts.Where(a => a.BatchId == batch.BatchId && a.AlertType == "DataSilence"
                    && a.Status != "Resolved" && a.RaisedAt >= dayStart && a.RaisedAt < dayEnd).ToListAsync(ct);
                foreach (var alert in silent)
                {
                    var old = AlertState(alert, null);
                    alert.Status = "Resolved"; alert.UpdatedAt = now;
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("Alert", alert.CareRecordId, "ResolveAlert", old,
                        AlertState(alert, $"Tự đóng: đã ghi nhật ký ngày {day:dd/MM/yyyy}."), now, ct);
                }
                return result;
            }, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql
            && sql.Message.Contains("ux_production_log_day", StringComparison.OrdinalIgnoreCase))
        {
            throw Duplicate(request.LogDate);
        }
    }

    /// <summary>
    /// Ghi bù theo thời gian nuôi thật của Lô: từ ngày thả cua, trừ kỳ đã chốt trong hồ sơ mốc giữa vụ. Không xét cảnh báo thiếu nhật ký,
    /// vì cảnh báo có thể đã đóng, bị gộp vào ngày trước hoặc không được tạo.
    /// </summary>
    private async Task RequireBackfillableAsync(Batch batch, DateOnly day, CancellationToken ct)
    {
        if (batch.StockedAt is not { } stockedAt)
            throw new BusinessRuleException("production.backfill_not_allowed", "Lô chưa ghi nhận ngày thả cua nên chưa ghi bù được.");
        if (day < VietnamDate(stockedAt))
            throw new BusinessRuleException("production.backfill_not_allowed", $"Lô thả cua ngày {VietnamDate(stockedAt):dd/MM/yyyy}; không ghi nhật ký cho ngày trước đó.");
        if ((await MidCycleJournal.ClosedThroughAsync(db, [batch.BatchId], ct)).TryGetValue(batch.BatchId, out var closed) && day <= closed)
            throw new BusinessRuleException("production.backfill_not_allowed",
                $"Nhật ký tới ngày {closed:dd/MM/yyyy} đã chốt trong hồ sơ mốc giữa vụ nên không ghi thêm được. Hồ sơ còn thiếu thì giải trình ở mốc giữa vụ.");
    }

    /// <summary>Các ngày còn thiếu và còn ghi bù được của từng Lô, cùng quy tắc với <see cref="RequireBackfillableAsync"/>.</summary>
    private async Task<Dictionary<long, List<DateOnly>>> BackfillDaysAsync(IEnumerable<Batch> batches, DateOnly today, CancellationToken ct)
    {
        var open = batches.Where(b => IsRecordingState(b.Status) && b.StockedAt is not null).ToList();
        if (open.Count == 0) return [];
        var ids = open.Select(b => b.BatchId).ToList();
        var logged = (await db.ProductionLogs.AsNoTracking().Where(l => ids.Contains(l.BatchId) && l.Source == "Manual")
            .Select(l => new { l.BatchId, l.LogDate }).ToListAsync(ct)).ToLookup(l => l.BatchId, l => l.LogDate);
        var closed = await MidCycleJournal.ClosedThroughAsync(db, ids, ct);
        return open.ToDictionary(b => b.BatchId, b =>
        {
            var from = VietnamDate(b.StockedAt!.Value);
            if (closed.TryGetValue(b.BatchId, out var last) && last >= from) from = last.AddDays(1);
            return MidCycleJournal.Missing(from, today.AddDays(-1), logged[b.BatchId].ToHashSet());
        });
    }

    private static object AlertState(Alert a, string? resolutionNote) => new { a.BatchId, a.AlertType, a.Severity, a.Message, a.Status,
        a.RaisedAt, a.AckDeadline, a.AcknowledgedAt, a.AcknowledgedBy, a.ResponseNote, a.EscalatedAt, ResolutionNote = resolutionNote };

    private async Task<T> WriteAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        try
        {
            return await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                return await work();
            }, ct, IsolationLevel.Serializable);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<OperatorMember> MemberAsync(bool owner, CancellationToken ct)
    {
        await RequireRoleAsync(Roles.OperatorMember, ct);
        var member = await db.OperatorMembers.AsNoTracking().Include(m => m.User).SingleOrDefaultAsync(m => m.UserId == me.UserId, ct);
        if (member is null || member.MemberRole is not ("Owner" or "Staff") || (me.OperatorId is { } claim && claim != member.OperatorId))
            throw Denied();
        if (owner && member.MemberRole != "Owner")
            throw new ForbiddenException("production.owner_required", "Chỉ Owner của Operator được cấu hình ngưỡng.");
        return member;
    }

    private async Task<(Batch Batch, Operator Farm)> LockBatchAsync(string code, long operatorId, CancellationToken ct)
    {
        var farm = await db.Operators.FromSqlInterpolated($"SELECT * FROM dbo.operator WITH (UPDLOCK, HOLDLOCK) WHERE operator_id = {operatorId}")
            .AsNoTracking().SingleAsync(ct);
        // BR-006: hộ nuôi bị Suspended chỉ bị chặn tạo Lô mới; Lô đang chạy vẫn ghi dữ liệu tới quyết toán.
        if (farm.Status is not ("Approved" or "Suspended"))
            throw new BusinessRuleException("production.operator_not_approved", "Operator cần ở trạng thái Approved để ghi dữ liệu nuôi.");
        var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {code}").SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        if (batch.OperatorId != operatorId)
            throw Denied();
        return (batch, farm);
    }

    private Task<ProductionThresholdVersion?> CurrentThresholdAsync(long batchId, CancellationToken ct)
        => db.ProductionThresholdVersions.Where(v => v.BatchId == batchId).OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(ct);

    private static List<string> Violations(ProductionLogRequest request, ProductionThresholdVersion thresholds)
    {
        var messages = new List<string>();
        Check("pH", request.Ph!.Value, thresholds.PhMin, thresholds.PhMax, "");
        Check("Nhiệt độ", request.WaterTempC!.Value, thresholds.WaterTempMinC, thresholds.WaterTempMaxC, " °C");
        Check("Độ mặn", request.SalinityPpt!.Value, thresholds.SalinityMinPpt, thresholds.SalinityMaxPpt, " ppt");
        return messages;

        void Check(string label, decimal value, decimal min, decimal max, string unit)
        {
            if (value < min || value > max)
                messages.Add($"{label} {FormatReading(value)}{unit} (ngưỡng {FormatReading(min)}–{FormatReading(max)}{unit})");
        }

        static string FormatReading(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private static ProductionThresholdResponse ThresholdResponse(ProductionThresholdVersion v)
        => new(v.BatchRecordId, v.VersionNo, v.PhMin, v.PhMax, v.WaterTempMinC, v.WaterTempMaxC, v.SalinityMinPpt, v.SalinityMaxPpt, v.CreatedBy, v.CreatedAt);
    private static ProductionLogResponse LogResponse(ProductionLog l)
        => new(l.CareRecordId, l.Batch.BatchCode, l.LogDate, l.Ph, l.WaterTempC, l.SalinityPpt, l.FeedKg, l.Note, l.Source,
            l.PlausibilityFlag, l.RecordedBy, l.CreatedAt, l.ThresholdVersion?.VersionNo,
            l.ThresholdVersion is null ? null : ThresholdResponse(l.ThresholdVersion),
            l.Source == "Manual" && VietnamDate(l.CreatedAt) > l.LogDate);
}
