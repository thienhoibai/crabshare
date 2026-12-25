using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Grading;

public sealed class OpenSessionRequest
{
    [StringLength(12)] public string? CrabCode { get; set; }
    [StringLength(20)] public string? BatchCode { get; set; }
    /// <summary>Mã đầu của Lô trên trạm. Bỏ trống thì dùng mã Lô đang giữ, hoặc máy chủ cấp một mã ngắn. Không gửi mã lô vào đây: mã lô có thể dài hơn mức trạm nhận.</summary>
    [RegularExpression(MeasurementSessionService.StationPrefix)] public string? GradeAiPrefix { get; set; }
    [Range(1, 999999)] public int? CrabNumber { get; set; }
    /// <summary>Mã trạm đo. Bỏ trống khi đo bằng thước kẹp và cân tay (procedure = Manual).</summary>
    [StringLength(40)] public string? StationCode { get; set; }
    [RegularExpression("^(Station|Manual)$")] public string Procedure { get; set; } = "Station";
}

public sealed record SessionResponse(string SessionNo, string BatchCode, string CrabCode, string Procedure, string? StationCode, string Status,
    DateTimeOffset OpenedAt, DateTimeOffset? CapturedAt, DateTimeOffset? ReceivedAt, decimal? WeightG, int? TofMm, int? CameraHeightMm,
    bool HasWhiteImage, bool HasRedImage, string? FailReason, string? GradeAiTag = null, bool? RoeSign = null);

public sealed class RemeasureSessionRequest
{
    [Required, StringLength(40)] public string StationCode { get; set; } = "";
}

public sealed record GradeAiLabel(string CrabCode, int CrabNumber);
public sealed class GradeAiLabelsRequest
{
    /// <summary>Mã đầu của Lô trên trạm; bỏ trống thì máy chủ dùng hoặc cấp mã của Lô.</summary>
    [RegularExpression(MeasurementSessionService.StationPrefix)] public string? Prefix { get; set; }
    [Required, MinLength(1), MaxLength(2000)] public List<GradeAiLabel> Labels { get; set; } = [];
}
public sealed record GradeAiLabelsResponse(string Prefix, int Assigned);

/// <summary>
/// Lượt đo (BR-150, BR-151, BR-224): người nuôi bắt đầu thu hoạch và bắt cua; Nhân viên kiểm phẩm được phân mở lượt đo với mã cua
/// nội bộ trước khi đặt cua vào trạm;
/// trạm gắn bản tin vào lượt đo đang mở của chính nó; mỗi lượt đo nhận đúng một bản tin.
/// </summary>
public sealed class MeasurementSessionService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    PartyDirectory parties, GradingWeigherAccess weigher, QcAssignmentService qc,
    CrabShare.Api.Features.Holding.HarvestScheduleService? schedule = null, IWorkflowEmailNotifier? emailNotifier = null)
{
    /// <summary>Khuôn mã đầu mà trạm nhận.</summary>
    internal const string StationPrefix = "^[A-Za-z][A-Za-z0-9-]{0,15}$";

    /// <summary>Con cua đang chờ kết luận hộp trống hoặc báo cáo chết: không cân, không duyệt, không sửa.</summary>
    internal const string UnderVerification = "grading.crab_under_verification";

    public async Task<PagedResult<SessionResponse>> HistoryAsync(string batchCode, PageQuery paging, string? search, string? status,
        string? stationCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var query = from session in db.MeasurementSessions.AsNoTracking()
                    join crab in db.CrabUnits on session.CrabUnitId equals crab.CrabUnitId
                    join device in db.Devices on session.StationDeviceId equals (long?)device.DeviceId into stations
                    from station in stations.DefaultIfEmpty()
                    where session.BatchId == batch.BatchId
                    select new { session, crab, stationCode = station == null ? null : station.DeviceCode };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().TrimStart('#'); // màn hình hiện mã rút gọn dạng #7K2M
            query = query.Where(x => x.crab.CrabCode.Contains(term) || x.session.SessionNo.Contains(term) ||
                x.crab.GradeAiTag != null && x.crab.GradeAiTag.Contains(term));
        }
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.session.Status == status);
        if (!string.IsNullOrWhiteSpace(stationCode)) query = query.Where(x => x.stationCode == stationCode);
        return await query
            .OrderByDescending(x => x.session.OpenedAt)
            .ThenByDescending(x => x.session.SessionNo)
            .Select(x => new SessionResponse(x.session.SessionNo, batch.BatchCode, x.crab.CrabCode, x.session.Procedure,
                x.stationCode, x.session.Status, x.session.OpenedAt, x.session.CapturedAt, x.session.ReceivedAt,
                x.session.WeightG, x.session.TofMm, x.session.CameraHeightMm,
                x.session.WhiteImageUri != null, x.session.RedImageUri != null, x.session.FailReason, x.crab.GradeAiTag, x.session.RoeSign))
            .ToPagedAsync(paging, ct);
    }

    public Task<GradeAiLabelsResponse> AssignLabelsAsync(string batchCode, GradeAiLabelsRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (req.Labels.Any(l => l is null || string.IsNullOrWhiteSpace(l.CrabCode) || l.CrabCode.Length > 12 ||
                l.CrabNumber is < 1 or > 999999) ||
            req.Labels.Select(l => l.CrabNumber).Distinct().Count() != req.Labels.Count ||
            req.Labels.Select(l => l.CrabCode).Distinct(StringComparer.OrdinalIgnoreCase).Count() != req.Labels.Count)
            throw new BusinessRuleException("grading.gradeai_invalid_labels", "Danh sách phải có mã kiểm kê và số khác nhau cho từng con cua.");
        return db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {batchCode}")
                            .SingleOrDefaultAsync(ct)
                        ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            await weigher.RequireAsync(batch, ct);
            var prefix = await StationPrefixAsync(batch, req.Prefix, ct);
            var labels = req.Labels.ToDictionary(l => l.CrabCode.ToUpperInvariant(), l => TagOf(prefix, l.CrabNumber));
            var codes = labels.Keys.ToArray();
            var units = await db.CrabUnits.Where(c => c.BatchId == batch.BatchId && codes.Contains(c.CrabCode)).ToListAsync(ct);
            if (units.Count != labels.Count)
                throw new BusinessRuleException("grading.crab_other_batch", "Có mã kiểm kê không thuộc lô này.");
            var tags = labels.Values.ToArray();
            var existing = await db.CrabUnits.Where(c => c.GradeAiTag != null && tags.Contains(c.GradeAiTag))
                .ToDictionaryAsync(c => c.GradeAiTag!, c => c.CrabUnitId, ct);
            foreach (var unit in units)
            {
                var tag = labels[unit.CrabCode.ToUpperInvariant()];
                if (unit.GradeAiTag is not null && unit.GradeAiTag != tag ||
                    existing.TryGetValue(tag, out var owner) && owner != unit.CrabUnitId)
                    throw new ConflictException("grading.gradeai_duplicate_tag", $"Mã {tag} đã được dùng hoặc con cua đã có mã khác.");
                unit.GradeAiTag = tag;
            }
            if (await db.MeasurementSessions.AnyAsync(s => s.BatchId == batch.BatchId && s.Status == "Open" &&
                db.CrabUnits.Any(c => c.CrabUnitId == s.CrabUnitId && codes.Contains(c.CrabCode)), ct))
                throw new ConflictException("grading.crab_session_open", "Đóng các lượt đang mở của cua trong danh sách trước khi gắn mã.");
            batch.GradeAiPrefix = prefix;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("batch", batch.BatchId, "gradeai_label", null, new { prefix, labels }, ct);
            return new GradeAiLabelsResponse(prefix, units.Count);
        }, ct, IsolationLevel.Serializable);
    }

    private static string TagOf(string prefix, int crabNumber) => $"{prefix}-{crabNumber:D3}";

    /// <summary>
    /// Mã đầu của Lô trên trạm, đứng trước số thứ tự của từng con. Lô giữ một mã suốt đời; chưa có thì dùng chính mã Lô (P-2612-01).
    /// Lô cũ có mã dài hơn mức trạm nhận thì cấp một mã ngắn theo số của Lô, không cắt mã Lô vì cắt ra có thể trùng. Người gọi đang giữ
    /// khoá ghi nên hai lượt gửi cùng lúc nhận cùng một mã; <c>ux_batch_gradeai_prefix</c> chặn trùng giữa các Lô.
    /// </summary>
    private async Task<string> StationPrefixAsync(Batch batch, string? requested, CancellationToken ct)
    {
        Task<bool> UsedElsewhereAsync(string code) => db.Batches.AnyAsync(b => b.GradeAiPrefix == code && b.BatchId != batch.BatchId, ct);
        if (requested is null)
        {
            if (batch.GradeAiPrefix is not null) return batch.GradeAiPrefix;
            var own = Regex.IsMatch(batch.BatchCode, StationPrefix) ? batch.BatchCode.ToUpperInvariant() : $"L{batch.BatchId}";
            return await UsedElsewhereAsync(own) ? Codes.New("L", 10) : own;
        }
        var prefix = requested.ToUpperInvariant();
        if (batch.GradeAiPrefix is not null && batch.GradeAiPrefix != prefix)
            throw new ConflictException("grading.gradeai_prefix_fixed", $"Lô đã dùng mã đầu {batch.GradeAiPrefix}.");
        if (await UsedElsewhereAsync(prefix))
            throw new ConflictException("grading.gradeai_prefix_used", "Mã đầu đã thuộc lô khác.");
        return prefix;
    }

    /// <summary>BR-150: Lô có lưu nuôi chuyển Harvesting khi người nuôi bắt đầu thu hoạch; từ lúc này Lô có Nhân viên kiểm phẩm được phân tới cân từng con.</summary>
    /// <remarks>Chưa đủ số ngày nuôi tối thiểu thì bị chặn; sớm hơn ngưỡng cho phép thì phải có lý do và ảnh (xem <see cref="CrabShare.Api.Features.Holding.HarvestScheduleService"/>).</remarks>
    public async Task<string> StartHarvestAsync(string code, CancellationToken ct, CrabShare.Api.Features.Holding.StartHarvestRequest? req = null)
    {
        if (req is not null) BatchService.Validate(req);
        Batch? started = null;
        CrabShare.Api.Infrastructure.Persistence.Entities.HoldingScheduleChange? early = null;
        var status = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await access.OperateAsync(code, ct, lockRow: true);
            var isLiquidating = batch.Status == "Liquidating";
            if (!batch.HasHolding || (batch.Status != "InProduction" && !isLiquidating))
                throw new BusinessRuleException("grading.harvest_not_allowed", "Chỉ Lô có lưu nuôi đang nuôi (hoặc đang thanh lý sớm) mới bắt đầu thu hoạch.");
            // WF3: đang biểu quyết thanh lý sớm thì chưa bắt đầu thu hoạch thương phẩm thông thường.
            if (!isLiquidating && await CrabShare.Api.Features.Settlement.LiquidationHold.CheckAsync(db, batch, ct) is { } hold)
                throw new BusinessRuleException("grading.harvest_vote_pending", $"{hold} Trường hợp buộc phải thu hoạch sớm, liên hệ Quản trị viên.");
            var now = clock.GetUtcNow();
            if (!isLiquidating && schedule is not null) early = await schedule.CheckEarlyHarvestAsync(batch, req, now, ct);
            // Người kiểm phải được phân, nhận lịch và điểm danh tại trại trước; bắt đầu thu hoạch không phân người thêm.
            await CrabShare.Api.Features.Quality.HarvestQcGate.RequireStartAsync(db, batch, now, ct);
            started = batch;
            var beforeStatus = batch.Status;
            if (!isLiquidating) batch.Status = "Harvesting";
            batch.HarvestStartedAt ??= now;
            batch.UpdatedAt = now;
            var holding = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);
            if (holding is not null && holding.Status != "Closed") holding.Status = "Harvesting";
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("batch", batch.BatchId, "start_harvest", new { status = beforeStatus },
                new { batch.Status, harvestStartedAt = now, daysEarly = early?.Days, early?.ReasonCode, early?.ReasonNote, early?.EvidenceId }, ct);
            return batch.Status;
        }, ct);
        if (schedule is not null && early is not null && started is not null)
            await schedule.NotifyEarlyHarvestAsync(started, early, ct);
        return status;
    }

    public Task<SessionResponse> OpenAsync(OpenSessionRequest req, CancellationToken ct)
        => OpenCoreAsync(req, null, ct);

    public Task<SessionResponse> RemeasureAsync(string sourceSessionNo, RemeasureSessionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        return OpenCoreAsync(new OpenSessionRequest { StationCode = req.StationCode }, sourceSessionNo, ct);
    }

    private async Task<SessionResponse> OpenCoreAsync(OpenSessionRequest req, string? sourceSessionNo, CancellationToken ct)
    {
        BatchService.Validate(req);
        var numbered = req.GradeAiPrefix is not null || req.CrabNumber is not null;
        if (numbered && (req.Procedure != "Station" || req.CrabNumber is null || string.IsNullOrWhiteSpace(req.BatchCode)))
            throw new BusinessRuleException("grading.gradeai_identity_required", "Chọn lô và số cua để đo tại trạm.");
        var code = req.CrabCode?.Trim().ToUpperInvariant();
        string sessionNo;
        try
        {
            sessionNo = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var source = sourceSessionNo is null ? null :
                    await db.MeasurementSessions.SingleOrDefaultAsync(s => s.SessionNo == sourceSessionNo, ct)
                    ?? throw new NotFoundException("grading.session_not_found", "Không tìm thấy lượt đo cũ.");
                var crab = source is not null
                    ? await db.CrabUnits.SingleAsync(c => c.CrabUnitId == source.CrabUnitId, ct)
                    : code is not null
                    ? await db.CrabUnits.SingleOrDefaultAsync(c => c.CrabCode == code, ct)
                    : numbered
                        ? await ByNumberAsync(req, ct)
                        : null;
                if (crab is null)
                    throw new NotFoundException("grading.crab_not_found", "Mã chưa gắn với cua. Chọn mã kiểm kê của đúng con cua để gắn lần đầu.");
                var batch = await db.Batches.SingleAsync(b => b.BatchId == crab.BatchId, ct);
                await weigher.RequireAsync(batch, ct);
                if (source is not null)
                {
                    if (source.Procedure != "Station" || source.Status != "Measured" || source.MessageId is null)
                        throw new BusinessRuleException("grading.remeasure_not_ready", "Chỉ cân lại lượt trạm đã xử lý xong. Chờ lượt hiện tại hoàn tất.");
                    if (await db.GradeDecisions.AnyAsync(d => d.CrabUnitId == crab.CrabUnitId && d.IsCurrent &&
                        (d.Status == "Approved" || d.Status == "Rejected"), ct))
                        throw new ConflictException("grading.already_decided", "Cua đã được QC chốt hạng. Liên hệ QC để xử lý trước khi cân lại.");
                }
                if (numbered && !string.Equals(batch.BatchCode, req.BatchCode, StringComparison.OrdinalIgnoreCase))
                    throw new BusinessRuleException("grading.crab_other_batch", "Mã cua thuộc lô khác.");
                RequireReadyToWeigh(batch, crab);
                Device? station = null;
                if (req.Procedure == "Station")
                {
                    station = await db.Devices.FromSqlInterpolated($"SELECT * FROM dbo.device WITH (UPDLOCK,HOLDLOCK) WHERE device_code = {req.StationCode}").SingleOrDefaultAsync(d => d.DeviceCode == req.StationCode && d.DeviceType == "Station" && d.Status != "Removed", ct)
                              ?? throw new NotFoundException("grading.station_not_found", "Không tìm thấy trạm đo.");
                    var partyOfFarm = await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
                    if (station.OperatorId != batch.OperatorId &&
                        !await db.StationOperators.AnyAsync(g => g.DeviceId == station.DeviceId && g.OperatorId == batch.OperatorId, ct) &&
                        !await db.PartySites.AnyAsync(s => s.PartyRecordId == station.ScopeSiteId && (s.PartyId == partyOfFarm || s.PartyId == batch.ExecutorPartyId), ct))
                        throw new ForbiddenException("grading.station_other_farm", "Trạm đo không thuộc đơn vị thực hiện của Lô.");
                    if ((station.Source == "Real" || station.RequiresSessionIdentity) && ((station.WorkOperatorId ?? station.OperatorId) != batch.OperatorId || station.WorkMode != "Grading" || station.WorkReference != batch.BatchCode))
                        throw new BusinessRuleException("grading.select_work", "Trạm chưa được chọn cho lô này. Chọn trạm để cân đúng lô rồi mở lượt.");
                }
                await CrabShare.Api.Features.Quality.HarvestQcGate.RequireSettledAsync(db, crab.CrabUnitId, UnderVerification, ct);
                if (await db.MeasurementSessions.AnyAsync(s => s.CrabUnitId == crab.CrabUnitId && s.Status == "Open", ct))
                    throw new ConflictException("grading.crab_session_open", "Con cua này đang có lượt đo mở.");
                if (source is null && req.Procedure == "Station" && (numbered || crab.GradeAiTag is not null) &&
                    await db.MeasurementSessions.AnyAsync(s => s.CrabUnitId == crab.CrabUnitId && s.MessageId != null, ct))
                    throw new ConflictException("grading.gradeai_already_measured", "Mã cua đã có kết quả trạm.");
                if (numbered)
                {
                    var prefix = await StationPrefixAsync(batch, req.GradeAiPrefix, ct);
                    var tag = TagOf(prefix, req.CrabNumber!.Value);
                    if (crab.GradeAiTag is not null && crab.GradeAiTag != tag ||
                        await db.CrabUnits.AnyAsync(c => c.GradeAiTag == tag && c.CrabUnitId != crab.CrabUnitId, ct))
                        throw new ConflictException("grading.gradeai_duplicate_tag", "Mã đã gắn với con cua khác hoặc cua đã có mã khác.");
                    batch.GradeAiPrefix = prefix;
                    crab.GradeAiTag = tag;
                }
                var now = clock.GetUtcNow();
                var session = new MeasurementSession
                {
                    SessionNo = Codes.New("MS", 10), BatchId = batch.BatchId, CrabUnitId = crab.CrabUnitId, StationDeviceId = station?.DeviceId,
                    Procedure = req.Procedure, OpenedBy = me.UserId, OpenedAt = now, Status = "Open", CreatedAt = now, UpdatedAt = now,
                };
                db.MeasurementSessions.Add(session);
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("measurement_session", session.MeasurementRecordId, "open", null,
                    new { session.SessionNo, crab.CrabCode, crab.GradeAiTag, req.StationCode, req.Procedure, RemeasureOf = sourceSessionNo }, ct);
                return session.SessionNo;
            }, ct, IsolationLevel.Serializable);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains("ux_measurement_session_open_station"))
        {
            throw new ConflictException("grading.station_busy", "Trạm đo đang có lượt đo khác mở; đo xong hoặc huỷ lượt đó trước (BR-224).");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql &&
            (sql.Message.Contains("ux_batch_gradeai_prefix") || sql.Message.Contains("ux_crab_unit_gradeai_tag")))
        {
            throw new ConflictException("grading.gradeai_duplicate_tag", "Mã đầu lô hoặc mã cua đã được dùng.");
        }
        return await GetAsync(sessionNo, ct);
    }

    /// <summary>Con cua đã gắn số này trong Lô; không gửi mã đầu thì tra theo mã Lô đang giữ.</summary>
    private async Task<CrabUnit?> ByNumberAsync(OpenSessionRequest req, CancellationToken ct)
    {
        var prefix = req.GradeAiPrefix?.ToUpperInvariant()
            ?? await db.Batches.Where(b => b.BatchCode == req.BatchCode).Select(b => b.GradeAiPrefix).SingleOrDefaultAsync(ct);
        if (prefix is null) return null;
        var tag = TagOf(prefix, req.CrabNumber!.Value);
        return await db.CrabUnits.SingleOrDefaultAsync(c => c.GradeAiTag == tag, ct);
    }

    public async Task<SessionResponse> CancelAsync(string sessionNo, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var session = await db.MeasurementSessions.SingleOrDefaultAsync(s => s.SessionNo == sessionNo, ct)
                          ?? throw new NotFoundException("grading.session_not_found", "Không tìm thấy lượt đo.");
            await weigher.RequireAsync(await db.Batches.SingleAsync(b => b.BatchId == session.BatchId, ct), ct, allowPaused: true);
            if (session.Status != "Open") throw new BusinessRuleException("grading.session_not_open", "Chỉ huỷ được lượt đo đang mở.");
            session.Status = "Cancelled";
            session.UpdatedAt = clock.GetUtcNow();
        }, ct);
        return await GetAsync(sessionNo, ct);
    }

    public async Task<SessionResponse> GetAsync(string sessionNo, CancellationToken ct)
    {
        var s = await db.MeasurementSessions.AsNoTracking().SingleOrDefaultAsync(x => x.SessionNo == sessionNo, ct)
                ?? throw new NotFoundException("grading.session_not_found", "Không tìm thấy lượt đo.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == s.BatchId, ct);
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var crab = await db.CrabUnits.Where(c => c.CrabUnitId == s.CrabUnitId).Select(c => new { c.CrabCode, c.GradeAiTag }).SingleAsync(ct);
        var station = s.StationDeviceId is { } id ? await db.Devices.Where(d => d.DeviceId == id).Select(d => d.DeviceCode).SingleAsync(ct) : null;
        return new SessionResponse(s.SessionNo, batch.BatchCode, crab.CrabCode, s.Procedure, station, s.Status, s.OpenedAt, s.CapturedAt, s.ReceivedAt, s.WeightG,
            s.TofMm, s.CameraHeightMm, s.WhiteImageUri is not null, s.RedImageUri is not null, s.FailReason, crab.GradeAiTag, s.RoeSign);
    }

    /// <summary>
    /// Trạng thái tồn của cua đang chờ cân theo trạng thái Lô; rỗng là Lô không mở lượt cân (BR-151). Lô có lưu nuôi đo khi thu hoạch,
    /// lô không lưu nuôi đo sau khi nhận. Lô lưu nuôi đang thanh lý sớm cân thẳng cả cua chưa xếp hộp: từ đó không xếp hộp được nữa.
    /// </summary>
    internal static string[] WaitingStock(Batch batch) => batch.HasHolding
        ? batch.Status switch { "Harvesting" => ["Holding"], "Liquidating" => ["Holding", "Received"], _ => [] }
        : batch.Status is "Sourcing" or "Selling" or "GradingTest" or "Liquidating" ? ["Received"] : [];

    internal static void RequireReadyToWeigh(Batch batch, CrabUnit crab)
    {
        if (!WaitingStock(batch).Contains(crab.InventoryStatus))
            throw new BusinessRuleException("grading.crab_not_ready", batch.HasHolding
                ? "Lô phải đang thu hoạch và con cua phải đang ở hộp."
                : "Con cua phải vừa nhận, chưa phân hạng.");
    }
}
