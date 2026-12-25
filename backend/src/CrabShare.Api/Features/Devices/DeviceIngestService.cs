using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Boxes;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Detection;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Devices;

/// <summary>Xử lý lượt đo sau khi trạm gửi bản tin (AI tìm mốc, tính C, đề xuất hạng). Nhóm G5 cài đặt; mặc định không làm gì.</summary>
public interface IStationMeasurementProcessor
{
    Task ProcessAsync(long measurementSessionId, CancellationToken ct);
}

public sealed class NoStationMeasurementProcessor : IStationMeasurementProcessor
{
    public Task ProcessAsync(long measurementSessionId, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Khoá thiết bị: chỉ lưu mã băm SHA-256, cấp một lần khi đăng ký hoặc đổi khoá.</summary>
public static class DeviceKeys
{
    private const string PairingAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string New() => "dk_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    public static bool Matches(string key, string hash)
        => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(key)), Encoding.ASCII.GetBytes(hash));

    public static string NewPairingCode()
    {
        Span<char> raw = stackalloc char[8];
        Span<byte> rnd = stackalloc byte[8];
        RandomNumberGenerator.Fill(rnd);
        for (var i = 0; i < 8; i++)
            raw[i] = PairingAlphabet[rnd[i] % PairingAlphabet.Length];
        return $"{new string(raw[..4])}-{new string(raw[4..])}";
    }

    public static string NormalizePairingCode(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var chars = input.Trim().ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray();
        return new string(chars);
    }

    public static string HashPairingCode(string normalized) => Hash("pair:" + normalized);
}

/// <summary>
/// API nhận dữ liệu chung cho thiết bị thật và tool giả lập (BR-112, BR-113, BR-230): kiểm khoá và trạng thái thiết bị, kiểm trùng mã bản tin,
/// lưu tệp ảnh kèm SHA-256, gắn vào lượt đo đang mở (trạm đo), tạo ảnh thiết bị và chạy nhận diện (camera), ghi chỉ số nước có cờ hiệu chuẩn.
/// Bản tin bị từ chối được ghi nhật ký.
/// </summary>
public sealed class DeviceIngestService(AppDbContext db, IFileStorage files, ICrabDetector detector, TimeProvider clock, IAuditLog audit,
    PlatformParameters parameters, IAlertRaiser alerts, IStationMeasurementProcessor processor, IServiceScopeFactory scopes,
    GradeAiImageStorage stationImages, ILogger<DeviceIngestService> log)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const long MaxImageBytes = 15 * 1024 * 1024;

    // ---------- khung xử lý chung ----------
    private async Task<T> HandleAsync<T>(string kind, string deviceCode, string? key, Guid messageId, string? idempotencyKey, DateTimeOffset? capturedAt,
        string? payloadHash, Func<Device, DateTimeOffset, Task<T>> work, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        Device? device = null;
        try
        {
            if (messageId == Guid.Empty)
                throw new BusinessRuleException("device.message_id_required", "Thiếu mã bản tin (messageId).");
            if (idempotencyKey is not null && (!Guid.TryParse(idempotencyKey, out var idem) || idem != messageId))
                throw new BusinessRuleException("device.idempotency_mismatch", "Idempotency-Key phải bằng mã bản tin.");
            device = await AuthenticateAsync(deviceCode, key, ct);
            if (await db.DeviceMessages.AnyAsync(m => m.MessageId == messageId && m.Status == "Accepted", ct))
                throw new ConflictException("device.duplicate_message", "Bản tin này đã được ghi (BR-113).");
            var deviceId = device.DeviceId;
            T result;
            try
            {
                result = await db.InTransactionAsync(async () =>
                {
                    var tracked = kind == "Measurement"
                        ? await db.Devices.FromSqlInterpolated($"SELECT * FROM dbo.device WITH (UPDLOCK,HOLDLOCK) WHERE device_id = {deviceId}").SingleAsync(ct)
                        : await db.Devices.SingleAsync(d => d.DeviceId == deviceId, ct);
                    if (kind != "Heartbeat" && tracked.Status == "PendingPairing")
                        throw new ForbiddenException("device.not_paired", "Thiết bị chưa được gắn vào dàn nuôi.");
                    var value = await work(tracked, now);
                    var recovered = tracked.Status == "Offline";
                    tracked.LastSeenAt = now;
                    if (tracked.Status != "PendingPairing")
                        tracked.Status = "Active";
                    tracked.UpdatedAt = now;
                    db.DeviceMessages.Add(new DeviceMessage
                    {
                        MessageId = messageId, DeviceId = tracked.DeviceId, DeviceCode = tracked.DeviceCode, Kind = kind, CapturedAt = capturedAt,
                        ReceivedAt = now, Status = "Accepted", PayloadSha256 = payloadHash,
                    });
                    await db.SaveChangesAsync(ct);
                    if (recovered) await ResolveOfflineAlertsAsync(tracked, now, ct);
                    return value;
                }, ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql &&
                                               (sql.Message.Contains("ux_device_message_accepted") || sql.Message.Contains("ux_measurement_session_message") ||
                                                sql.Message.Contains("ux_device_image_message") || sql.Message.Contains("ux_water_reading_message")))
            {
                throw new ConflictException("device.duplicate_message", "Bản tin này đã được ghi (BR-113).");
            }
            return result;
        }
        catch (AppException ex) when (ex is not ConflictException)
        {
            await LogRejectedAsync(kind, deviceCode, device?.DeviceId, messageId, capturedAt, now, ex.Message, payloadHash);
            throw;
        }
    }

    /// <summary>BR-230: bản tin từ mã thiết bị chưa đăng ký, đã gỡ hoặc sai khoá bị từ chối và ghi nhật ký.</summary>
    private async Task<Device> AuthenticateAsync(string deviceCode, string? key, CancellationToken ct)
    {
        var device = await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.DeviceCode == deviceCode, ct);
        if (device is null || string.IsNullOrEmpty(key) || !DeviceKeys.Matches(key, device.KeyHash))
            throw new ForbiddenException("device.unauthorized", "Thiết bị chưa đăng ký hoặc khoá thiết bị không đúng.");
        if (device.Status == "Removed")
            throw new ForbiddenException("device.removed", "Thiết bị đã bị gỡ.");
        return device;
    }

    private async Task LogRejectedAsync(string kind, string deviceCode, long? deviceId, Guid messageId, DateTimeOffset? capturedAt, DateTimeOffset now,
        string reason, string? payloadHash)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var other = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            other.DeviceMessages.Add(new DeviceMessage
            {
                MessageId = messageId, DeviceId = deviceId, DeviceCode = deviceCode.Length > 40 ? deviceCode[..40] : deviceCode, Kind = kind,
                CapturedAt = capturedAt, ReceivedAt = now, Status = "Rejected", RejectReason = reason.Length > 300 ? reason[..300] : reason,
                PayloadSha256 = payloadHash,
            });
            await other.SaveChangesAsync();
        }
        catch (Exception e)
        {
            log.LogWarning(e, "Không ghi được nhật ký bản tin bị từ chối của {DeviceCode}", deviceCode);
        }
    }

    // ---------- heartbeat (BR-231) ----------
    public Task<HeartbeatResponse> HeartbeatAsync(HeartbeatMessage msg, string? key, CancellationToken ct)
    {
        BatchService.Validate(msg);
        // Heartbeat không có mã bản tin riêng trong đặc tả: dùng mã mới mỗi lần, không kiểm trùng.
        return HandleAsync("Heartbeat", msg.DeviceCode, key, Guid.NewGuid(), null, null, null, async (device, now) =>
        {
            device.FirmwareVersion = msg.FirmwareVersion ?? device.FirmwareVersion;
            device.QueueLength = msg.QueueLength;
            var status = device.Status == "PendingPairing" ? "PendingPairing" : "Active";
            var layout = await BuildRailCameraLayoutAsync(device, ct);
            return new HeartbeatResponse(now, status, device.LastCalibratedAt, await CalibrationDueAsync(device, ct), layout);
        }, ct);
    }

    private async Task<RailCameraLayoutDto?> BuildRailCameraLayoutAsync(Device device, CancellationToken ct)
    {
        if (device.DeviceType != "RailCamera" || device.Status == "PendingPairing" ||
            device.OperatorId is not { } opId ||
            device.ScopeRackCode is not { Length: > 1 } rackCode ||
            !short.TryParse(rackCode[1..], out var rackNo))
            return null;

        var slots = await db.PhysicalSlots.AsNoTracking()
            .Where(s => s.OperatorId == opId && s.RackNo == rackNo && s.TierNo != null && s.ColumnNo != null)
            .OrderBy(s => s.TierNo)
            .ThenBy(s => s.ColumnNo)
            .Select(s => new { s.TierNo, s.ColumnNo, s.SlotCode })
            .ToListAsync(ct);

        var numbered = slots.Where(s => !BoxService.IsUnnumbered(s.SlotCode)).ToList();
        if (numbered.Count == 0) return null;

        var tiers = device.HardwareTiers ?? numbered.Max(s => s.TierNo!.Value);
        var cols = device.HardwareColumns ?? numbered.Max(s => s.ColumnNo!.Value);
        if (tiers <= 0 || cols <= 0) return null;

        var grid = new string[tiers][];
        for (var t = 0; t < tiers; t++)
        {
            grid[t] = new string[cols];
            Array.Fill(grid[t], "");
        }

        foreach (var s in numbered)
        {
            var t = s.TierNo!.Value - 1;
            var c = s.ColumnNo!.Value - 1;
            if (t >= 0 && t < tiers && c >= 0 && c < cols)
                grid[t][c] = s.SlotCode;
        }

        return new RailCameraLayoutDto(rackCode.ToUpperInvariant(), tiers, cols, grid);
    }

    // ---------- trạm đo ----------
    /// <summary>GET open-session: trạm hỏi lượt đo đang mở của chính nó (BR-224).</summary>
    public async Task<OpenSessionResponse> OpenSessionAsync(string deviceCode, string? key, CancellationToken ct)
    {
        var device = await AuthenticateAsync(deviceCode, key, ct);
        if (device.DeviceType != "Station") throw new ForbiddenException("device.not_station", "Thiết bị không phải trạm đo.");
        var session = await db.MeasurementSessions.AsNoTracking().Where(s => s.StationDeviceId == device.DeviceId && s.Status == "Open")
                          .Join(db.CrabUnits, s => s.CrabUnitId, c => c.CrabUnitId, (s, c) => new { s.SessionNo, c.CrabCode, c.GradeAiTag, s.OpenedAt, s.BatchId })
                          .Join(db.Batches, s => s.BatchId, b => b.BatchId, (s, b) => new { s.SessionNo, s.CrabCode, s.GradeAiTag, s.OpenedAt, b.BatchCode })
                          .SingleOrDefaultAsync(ct);
        if (session is not null)
            return new(session.SessionNo, session.GradeAiTag ?? session.CrabCode, session.OpenedAt, session.BatchCode);
        throw new NotFoundException("measurement.no_open_session", "Chưa mở lượt đo cho trạm này (BR-224).");
    }

    public async Task<IngestAccepted> MeasurementAsync(string metaJson, IFormFile? white, IFormFile? red, string? key, string? idempotencyKey, CancellationToken ct)
    {
        var meta = Parse<StationMeta>(metaJson);
        var hash = Sha(metaJson);
        long sessionId = 0;
        Task<IngestAccepted> SaveMeasurementAsync() => HandleAsync("Measurement", meta.DeviceCode, key, meta.MessageId, idempotencyKey, meta.CapturedAt, hash, async (device, now) =>
        {
            if (device.DeviceType != "Station") throw new ForbiddenException("device.not_station", "Thiết bị không phải trạm đo.");
            if (meta.WeightG is null || meta.CapturedAt is null || white is null || red is null)
                throw new BusinessRuleException("device.missing_fields", "Bản tin trạm đo thiếu khối lượng, thời điểm chụp hoặc một trong hai ảnh.");
            // BR-225: cửa chưa đóng hoặc quá kỳ hiệu chuẩn thì trạm từ chối đo; máy chủ kiểm lại.
            if (meta.DoorClosed != true)
                throw new BusinessRuleException("device.door_open", "Cửa trạm chưa đóng; không nhận số đo (BR-225).");
            var calibratedAt = Max(device.LastCalibratedAt, meta.LastCalibratedAt);
            var period = await PeriodDaysAsync(device, ct);
            if (calibratedAt is null || now - calibratedAt > TimeSpan.FromDays(period))
                throw new BusinessRuleException("device.calibration_expired", $"Cân quá {period} ngày chưa hiệu chuẩn; không nhận số đo (BR-225).");
            // BR-231: 10 lần đọc lệch quá 0,2 g là cân không ổn định.
            if (meta.WeightRangeG is > 0.2m)
                throw new BusinessRuleException("device.scale_unstable", "Cân không ổn định (dao động quá 0,2 g); trạm phải đo lại (BR-231).");
            var session = await db.MeasurementSessions.FromSqlInterpolated(
                                  $"SELECT * FROM dbo.measurement_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'Session' AND station_device_id = {device.DeviceId} AND status = 'Open'")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("measurement.no_open_session", "Chưa mở lượt đo cho trạm này (BR-224).");
            var crab = await db.CrabUnits.AsNoTracking().SingleAsync(c => c.CrabUnitId == session.CrabUnitId, ct);
            if ((device.RequiresSessionIdentity || crab.GradeAiTag is not null || meta.SessionNo is not null || meta.CrabTag is not null) &&
                (meta.SessionNo != session.SessionNo || meta.CrabTag != (crab.GradeAiTag ?? crab.CrabCode)))
                throw new ConflictException("device.session_mismatch", "Bản tin không khớp phiên và mã cua đang mở trên trạm.");
            var whiteFile = await StageStationImageAsync(white, $"stations/{device.DeviceCode}/{now:yyyy/MM}", ct);
            var redFile = await StageStationImageAsync(red, $"stations/{device.DeviceCode}/{now:yyyy/MM}", ct);
            session.Status = "Received";
            session.MessageId = meta.MessageId;
            session.CapturedAt = meta.CapturedAt;
            session.ReceivedAt = now;
            session.FirmwareVersion = meta.FirmwareVersion;
            session.WeightG = meta.WeightG;
            session.WeightSamples = (short?)meta.WeightSamples;
            session.WeightRangeG = meta.WeightRangeG;
            session.TofMm = meta.TofMm;
            session.CameraHeightMm = meta.CameraHeightMm ?? device.CameraHeightMm;
            session.DoorClosed = true;
            session.ScaleCalibratedAt = calibratedAt;
            session.ScaleCalibrationOk = true;
            session.WhiteImageUri = whiteFile.Uri;
            session.WhiteSha256 = whiteFile.Sha256;
            session.RedImageUri = redFile.Uri;
            session.RedSha256 = redFile.Sha256;
            session.RoeSign = meta.RoeSign;
            session.PresetsJson = meta.Presets is null ? null : JsonSerializer.Serialize(meta.Presets, Json);
            session.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            sessionId = session.MeasurementRecordId;
            return new IngestAccepted("Received", session.SessionNo, session.MeasurementRecordId);
        }, ct);
        IngestAccepted result;
        try { result = await SaveMeasurementAsync(); }
        catch (AppException exc) when (meta.SessionNo is not null && meta.CrabTag is not null &&
            exc.Code is "device.duplicate_message" or "measurement.no_open_session" or "device.session_mismatch")
        {
            var device = await AuthenticateAsync(meta.DeviceCode, key, ct);
            var prior = await db.MeasurementSessions.AsNoTracking()
                .Where(s => s.StationDeviceId == device.DeviceId && s.SessionNo == meta.SessionNo && s.MessageId == meta.MessageId)
                .Join(db.CrabUnits, s => s.CrabUnitId, c => c.CrabUnitId,
                    (s, c) => new { Session = s, CrabTag = c.GradeAiTag ?? c.CrabCode })
                .SingleOrDefaultAsync(ct);
            if (prior is null || prior.CrabTag != meta.CrabTag || !await db.DeviceMessages.AnyAsync(m =>
                m.DeviceId == device.DeviceId && m.MessageId == meta.MessageId && m.Kind == "Measurement" &&
                m.Status == "Accepted" && m.PayloadSha256 == hash, ct))
                throw;
            if (white is null || red is null ||
                !await SameImageAsync(white, prior.Session.WhiteSha256, ct) ||
                !await SameImageAsync(red, prior.Session.RedSha256, ct))
                throw new ConflictException("device.duplicate_message", "Bản tin dùng lại mã nhưng ảnh khác lượt đã nhận.");
            return new IngestAccepted("Received", prior.Session.SessionNo, prior.Session.MeasurementRecordId);
        }
        // Xử lý ảnh (G5) chạy sau khi bản tin đã ghi; lỗi xử lý không làm mất bản tin.
        try
        {
            await processor.ProcessAsync(sessionId, ct);
        }
        catch (Exception e) { log.LogError(e, "Xử lý lượt đo {SessionId} lỗi; bản tin vẫn được giữ", sessionId); }
        return result;
    }

    // ---------- ảnh hộp (BR-114, BR-117, BR-119, BR-228) ----------
    public async Task<IngestAccepted> BoxImageAsync(string metaJson, IFormFile? image, string? key, string? idempotencyKey, CancellationToken ct)
    {
        var meta = Parse<BoxImageMeta>(metaJson);
        var hash = Sha(metaJson);
        long? alertBatch = null;
        string? alertBox = null;
        long? alertSlot = null;
        var result = await HandleAsync("BoxImage", meta.DeviceCode, key, meta.MessageId, idempotencyKey, meta.CapturedAt, hash, async (device, now) =>
        {
            if (device.DeviceType is not ("Camera" or "RailCamera")) throw new ForbiddenException("device.not_camera", "Thiết bị không phải camera hộp.");
            if (image is null || meta.CapturedAt is null)
                throw new BusinessRuleException("device.missing_fields", "Bản tin ảnh hộp thiếu ảnh hoặc thời điểm chụp.");
            var capturedAt = meta.CapturedAt.Value;
            if (capturedAt > now.AddMinutes(5))
                throw new BusinessRuleException("device.captured_at_future", "Thời điểm chụp ảnh không hợp lệ (nằm trong tương lai).");
            var slot = await db.PhysicalSlots.SingleOrDefaultAsync(s => s.OperatorId == device.OperatorId && s.SlotCode == meta.BoxCode, ct);
            // Mã hộp phải thuộc phạm vi của thiết bị: đúng hộp với camera cố định, đúng dàn với camera chạy dàn.
            var inScope = slot is not null && (device.DeviceType == "Camera"
                ? slot.SlotId == device.ScopeSlotId
                : string.Equals(meta.RackCode ?? device.ScopeRackCode, device.ScopeRackCode, StringComparison.OrdinalIgnoreCase) &&
                  RackCodeOf(slot) == device.ScopeRackCode?.ToUpperInvariant());
            if (!inScope) throw new ForbiddenException("device.box_out_of_scope", $"Hộp {meta.BoxCode} không thuộc phạm vi của thiết bị (BR-230).");
            if (device.DeviceType == "RailCamera" && ((meta.Tier is { } tier && slot!.TierNo is { } t && tier != t) ||
                                                      (meta.Column is { } col && slot!.ColumnNo is { } c && col != c)))
                throw new BusinessRuleException("device.box_position_mismatch", "Tầng, cột trong bản tin không khớp bản đồ hộp của dàn (BR-228).");

            // Đối chiếu đúng lượt ở hộp theo thời điểm chụp CapturedAt (không lấy nhầm con sau đó nếu ảnh tới trễ).
            var matchedAssignment = await db.BoxAssignments
                .Where(a => a.SlotId == slot!.SlotId
                    && a.AssignedAt <= capturedAt
                    && (a.LeftAt == null || capturedAt < a.LeftAt)
                    && a.LeaveReason != "Returned")
                .OrderByDescending(a => a.AssignedAt)
                .FirstOrDefaultAsync(ct);
            var batchAtCapture = matchedAssignment?.BatchId ?? await db.SlotAllocations.AsNoTracking()
                .Where(a => a.SlotId == slot!.SlotId
                    && a.AllocatedAt <= capturedAt
                    && (a.ReleasedAt == null || capturedAt < a.ReleasedAt))
                .OrderByDescending(a => a.AllocatedAt)
                .Select(a => (long?)a.BatchId)
                .FirstOrDefaultAsync(ct);
            var crab = matchedAssignment?.CrabUnitId;

            await using var buffer = new MemoryStream();
            await image.CopyToAsync(buffer, ct);
            RequireJpeg(buffer, image);
            buffer.Position = 0;
            CrabDetectionResult detection;
            try
            {
                detection = await detector.DetectAsync(buffer, ct);
                if (string.IsNullOrWhiteSpace(detection.ModelVersion) || detection.ModelVersion.Length > 50
                    || detection.Confidence is < 0 or > 1 || (detection.CrabDetected is null) != (detection.Confidence is null))
                    detection = new CrabDetectionResult(null, null, "unavailable");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch
            {
                detection = new CrabDetectionResult(null, null, "unavailable");
            }

            buffer.Position = 0;
            var stored = await files.SaveAsync(buffer, $"{meta.MessageId:N}.jpg", "image/jpeg", $"devices/{device.DeviceCode}/{now:yyyy/MM}", ct);
            var row = new DeviceImage
            {
                DeviceId = device.DeviceId, BatchId = batchAtCapture, SlotId = slot!.SlotId, CrabUnitId = crab, MessageId = meta.MessageId,
                CapturedAt = capturedAt, ReceivedAt = now, FileUri = stored.Uri, Sha256 = stored.Sha256, RunId = meta.RunId,
                TofMm = meta.TofMm, Illumination = meta.Illumination, CrabDetected = detection.CrabDetected,
                DetectionConfidence = detection.Confidence is { } conf ? (decimal)conf : null, DetectionModel = detection.ModelVersion, CreatedAt = now,
            };
            db.DeviceImages.Add(row);
            var confirmsBox = false;
            Infrastructure.Persistence.Entities.Evidence? createdEvidence = null;
            if (batchAtCapture is { } evidenceBatchId)
            {
                await db.SaveChangesAsync(ct);
                // Chỉ tự xác nhận ảnh thả hộp khi khớp đúng lượt ở hộp tại CapturedAt và AI xác nhận có cua (hoặc môi trường dùng NoopCrabDetector).
                var detectorOk = detection.CrabDetected == true
                    || (detection.CrabDetected is null && detection.ModelVersion == "none");
                confirmsBox = matchedAssignment is not null
                    && matchedAssignment.BatchId == evidenceBatchId
                    && matchedAssignment.EvidenceId is null
                    && matchedAssignment.Reason is ("Stock" or "Restock")
                    && detectorOk;
                var evidenceRisk = detection.CrabDetected == false ? Math.Max(70m, Math.Round((detection.Confidence ?? 1m) * 100m, 2)) : 0m;
                var evidenceStatus = evidenceRisk >= 70 ? "Flagged" : evidenceRisk >= 20 ? "Watch" : "Accepted";
                var hasPendingRemoteRetake = await db.GoodsReceipts.AsNoTracking().AnyAsync(r =>
                    r.BatchId == evidenceBatchId && r.Status == "Flagged" && r.RemoteFlagReason == "RetakeRequired", ct);
                var openCapture = detectorOk && !hasPendingRemoteRetake
                    ? await db.CaptureRequests
                        .Where(r => r.BatchId == evidenceBatchId
                            && r.SlotId == slot.SlotId
                            && r.Status == "Open"
                            && r.DueAt >= now
                            && r.RequestedAt <= capturedAt
                            && capturedAt <= r.DueAt)
                        .OrderBy(r => r.DueAt)
                        .FirstOrDefaultAsync(ct)
                    : null;
                var evidence = new Infrastructure.Persistence.Entities.Evidence
                {
                    BatchId = evidenceBatchId,
                    SlotId = slot.SlotId,
                    CrabUnitId = crab,
                    BoxAssignmentId = matchedAssignment?.InventoryRecordId,
                    SourceDeviceImageId = row.DeviceRecordId,
                    CaptureRequestId = openCapture?.EvidenceRecordId,
                    MediaType = "Photo",
                    Source = "FarmApi",
                    EvidenceKind = confirmsBox ? (matchedAssignment!.Reason == "Restock" ? "Restock" : "Stocking") : null,
                    FileUri = stored.Uri,
                    Sha256 = stored.Sha256,
                    CapturedAt = capturedAt,
                    ReceivedAt = now,
                    RiskScore = evidenceRisk,
                    ReviewStatus = evidenceStatus,
                    CreatedAt = now,
                };
                evidence.EvidenceDetections.Add(new EvidenceDetection
                {
                    CrabDetected = detection.CrabDetected,
                    Confidence = detection.Confidence,
                    ModelVersion = detection.ModelVersion,
                    DetectedAt = now,
                });
                if (openCapture is not null)
                {
                    openCapture.Status = "Fulfilled";
                    openCapture.FulfilledAt = now;
                }
                createdEvidence = evidence;
                db.Evidences.Add(evidence);
            }
            await db.SaveChangesAsync(ct);
            if (confirmsBox && createdEvidence is not null)
            {
                matchedAssignment!.EvidenceId = createdEvidence.EvidenceRecordId;
                await db.SaveChangesAsync(ct);
            }
            if (detection.CrabDetected == false && matchedAssignment is { LeftAt: null } && crab is not null && batchAtCapture is { } batchId)
            {
                alertBatch = batchId;
                alertBox = slot.SlotCode;
                alertSlot = slot.SlotId;
            }
            return new IngestAccepted("Received", Id: row.DeviceRecordId);
        }, ct);
        // BR-119, BR-134: ảnh không thấy cua trong khi hộp đang có cua sống → cảnh báo và yêu cầu chụp hộp đó.
        if (alertBatch is { } b)
        {
            await alerts.RaiseAsync(b, AlertType.NoCrabDetected, AlertSeverity.High,
                $"Ảnh camera hộp {alertBox} không thấy cua trong khi hộp đang có cua sống; hãy tới kiểm tra.", TimeSpan.FromHours(4), ct);
            await CreateCaptureRequestAsync(b, alertSlot!.Value, ct);
        }
        return result;
    }

    private async Task CreateCaptureRequestAsync(long batchId, long slotId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (await db.CaptureRequests.AnyAsync(r => r.SlotId == slotId && r.Status == "Open", ct)) return;
        var hours = await parameters.GetIntAsync(ParamKeys.CaptureRequestHours, null, ct);
        db.CaptureRequests.Add(new CaptureRequest { BatchId = batchId, SlotId = slotId, RequestedAt = now, DueAt = now.AddHours(hours), Status = "Open", CreatedAt = now });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Mã dàn của hộp: "R" + số kệ hai chữ số (kệ 1 → R01).</summary>
    public static string? RackCodeOf(PhysicalSlot slot) => slot.RackNo is { } rack ? $"R{rack:D2}" : null;

    // ---------- chỉ số nước (BR-115, BR-229) ----------
    public Task<IngestAccepted> WaterReadingAsync(WaterReadingMessage msg, string? key, string? idempotencyKey, CancellationToken ct)
    {
        BatchService.Validate(msg);
        return HandleAsync("WaterReading", msg.DeviceCode, key, msg.MessageId, idempotencyKey, msg.MeasuredAt, null, async (device, now) =>
        {
            if (device.DeviceType != "WaterSensor") throw new ForbiddenException("device.not_water_sensor", "Thiết bị không phải cụm cảm biến nước.");
            if (msg.MeasuredAt is null || (msg.TemperatureC is null && msg.Ph is null && msg.SalinityPpt is null))
                throw new BusinessRuleException("device.missing_fields", "Bản tin chỉ số nước thiếu thời điểm đo hoặc mọi chỉ số.");
            var holding = await db.HoldingOperations.AsNoTracking().SingleOrDefaultAsync(h => h.BatchRecordId == device.ScopeHoldingId, ct)
                          ?? throw new ForbiddenException("device.scope_missing", "Cụm cảm biến chưa gắn đợt lưu nuôi.");
            var calibratedAt = Max(device.LastCalibratedAt, msg.LastCalibratedAt);
            var period = await PeriodDaysAsync(device, ct);
            var quality = msg.QualityFlag is { } flag && !flag.Equals("ok", StringComparison.OrdinalIgnoreCase) && !flag.Equals("Calibrated", StringComparison.OrdinalIgnoreCase)
                ? "Suspect"
                : calibratedAt is null || now - calibratedAt > TimeSpan.FromDays(period) ? "Uncalibrated" : "Calibrated";
            var row = new WaterReading
            {
                DeviceId = device.DeviceId, HoldingId = holding.BatchRecordId, BatchId = holding.BatchId, MessageId = msg.MessageId,
                MeasuredAt = msg.MeasuredAt.Value, ReceivedAt = now, TemperatureC = msg.TemperatureC, SalinityPpt = msg.SalinityPpt, Ph = msg.Ph,
                DeviceQualityFlag = msg.QualityFlag, Quality = quality,
            };
            db.WaterReadings.Add(row);
            await db.SaveChangesAsync(ct);
            return new IngestAccepted("Received", Id: row.DeviceRecordId);
        }, ct);
    }

    // ---------- hiệu chuẩn (BR-225) ----------
    public Task<IngestAccepted> CalibrationAsync(CalibrationMessage msg, string? key, string? idempotencyKey, CancellationToken ct)
    {
        BatchService.Validate(msg);
        return HandleAsync("Calibration", msg.DeviceCode, key, msg.MessageId, idempotencyKey, msg.PerformedAt, null, async (device, now) =>
        {
            var performed = msg.PerformedAt is { } p && p <= now.AddMinutes(5) ? p : now;
            var details = msg.Details?.GetRawText();
            decimal? error = null;
            if (msg.Details is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("errorG", out var e) && e.TryGetDecimal(out var v)) error = v;
            // Cân sai quá 0,5 g sau hiệu chuẩn thì không tính là đã hiệu chuẩn (BR-225).
            var passed = msg.Kind != "scale" || error is null || error <= 0.5m;
            var row = new DeviceCalibration
            {
                DeviceId = device.DeviceId, MessageId = msg.MessageId, Kind = msg.Kind, PerformedAt = performed,
                DetailsJson = details is { Length: > 2000 } ? details[..2000] : details, ErrorG = error, Passed = passed, ReceivedAt = now,
            };
            db.DeviceCalibrations.Add(row);
            if (passed && RelevantKind(device.DeviceType, msg.Kind)) device.LastCalibratedAt = Max(device.LastCalibratedAt, performed);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("device_calibration", row.DeviceRecordId, "record", null,
                new { device.DeviceCode, msg.Kind, performed, errorG = error, passed }, ct);
            return new IngestAccepted(passed ? "Received" : "Rejected", Id: row.DeviceRecordId);
        }, ct);
    }

    internal static bool RelevantKind(string deviceType, string kind) => deviceType switch
    {
        "Station" => kind == "scale",
        "WaterSensor" => kind is "ph" or "ec",
        "RailCamera" => kind is "position" or "camera",
        _ => kind == "camera",
    };

    // ---------- lệnh cho camera chạy dàn ----------
    public async Task<IReadOnlyList<DeviceCommandResponse>> CommandsAsync(string deviceCode, string? key, CancellationToken ct)
    {
        var device = await AuthenticateAsync(deviceCode, key, ct);
        if (device.Status == "PendingPairing") return [];
        return await db.DeviceCommands.AsNoTracking().Where(c => c.DeviceId == device.DeviceId && c.Status == "Pending" && c.CommandType != "StartMeasurement" && c.CommandType != "ConfigureWifi").OrderBy(c => c.DeviceRecordId)
            .Select(c => new DeviceCommandResponse(c.DeviceRecordId, c.CommandType, c.BoxCode, c.CreatedAt)).ToListAsync(ct);
    }

    public async Task AckCommandAsync(long commandId, string? deviceCode, string? key, CancellationToken ct)
    {
        var command = await db.DeviceCommands.SingleOrDefaultAsync(c => c.DeviceRecordId == commandId, ct)
                      ?? throw new NotFoundException("device.command_not_found", "Không tìm thấy lệnh.");
        var device = await db.Devices.AsNoTracking().SingleAsync(d => d.DeviceId == command.DeviceId, ct);
        await AuthenticateAsync(deviceCode ?? device.DeviceCode, key, ct);
        if (deviceCode is not null && deviceCode != device.DeviceCode)
            throw new ForbiddenException("device.command_other_device", "Lệnh không thuộc thiết bị này.");
        if (command.CommandType is "StartMeasurement" or "ConfigureWifi")
            throw new BusinessRuleException("device.station_command_protocol", "Lệnh cân được xác nhận qua trạng thái trạm.");
        if (command.Status != "Pending") return;
        command.Status = "Acked";
        command.AckedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    // ---------- tiện ích ----------
    private async Task<int> PeriodDaysAsync(Device device, CancellationToken ct)
    {
        var platform = await parameters.GetIntAsync(ParamKeys.CalibrationPeriodDays, null, ct);
        return Math.Min(platform, device.CalibrationPeriodDays);
    }

    private async Task<bool> CalibrationDueAsync(Device device, CancellationToken ct)
        => device.LastCalibratedAt is not { } at || clock.GetUtcNow() - at > TimeSpan.FromDays(await PeriodDaysAsync(device, ct));

    /// <summary>Khi thiết bị gửi lại, cảnh báo mất kết nối của Lô tự đóng nếu không còn thiết bị nào khác của Lô mất kết nối.</summary>
    private async Task ResolveOfflineAlertsAsync(Device device, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var batchId in await DeviceScope.BatchIdsAsync(db, device, ct))
        {
            var stillOffline = false;
            foreach (var other in await db.Devices.Where(d => d.OperatorId == device.OperatorId && d.Status == "Offline" && d.DeviceId != device.DeviceId).ToListAsync(ct))
                if ((await DeviceScope.BatchIdsAsync(db, other, ct)).Contains(batchId)) stillOffline = true;
            if (stillOffline) continue;
            foreach (var alert in await db.Alerts.Where(a => a.BatchId == batchId && a.AlertType == "DeviceOffline" && a.Status != "Resolved").ToListAsync(ct))
            {
                alert.Status = "Resolved";
                alert.ResponseNote ??= "Thiết bị đã gửi lại dữ liệu; cảnh báo tự đóng.";
                alert.UpdatedAt = now;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static T Parse<T>(string json) where T : class
    {
        try
        {
            var value = JsonSerializer.Deserialize<T>(json, Json) ?? throw new BusinessRuleException("device.missing_fields", "Phần meta trống.");
            BatchService.Validate(value);
            return value;
        }
        catch (JsonException)
        {
            throw new BusinessRuleException("device.invalid_meta", "Phần meta không phải JSON hợp lệ.");
        }
    }

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static async Task<bool> SameImageAsync(IFormFile file, string? expected, CancellationToken ct)
    {
        if (expected is null || file.Length > MaxImageBytes) return false;
        await using var stream = file.OpenReadStream();
        var hash = await SHA256.HashDataAsync(stream, ct);
        return string.Equals(expected, Convert.ToHexStringLower(hash), StringComparison.OrdinalIgnoreCase);
    }

    private static DateTimeOffset? Max(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;

    private async Task<StoredFile> StageStationImageAsync(IFormFile file, string folder, CancellationToken ct)
    {
        RequireImageSize(file);
        await using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        RequireJpeg(buffer, file);
        return stationImages.AddJpeg(buffer.ToArray(), folder);
    }

    private static void RequireImageSize(IFormFile file)
    {
        if (file.Length == 0 || file.Length > MaxImageBytes)
            throw new BusinessRuleException("device.image_size", "Ảnh rỗng hoặc lớn hơn 15 MB.");
    }

    private static void RequireJpeg(MemoryStream buffer, IFormFile file)
    {
        RequireImageSize(file);
        var bytes = buffer.GetBuffer();
        if (buffer.Length < 3 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF)
            throw new BusinessRuleException("device.image_not_jpeg", "Ảnh phải là JPEG.");
    }
}

/// <summary>Lô mà một thiết bị đang phục vụ, suy từ phạm vi của thiết bị.</summary>
public static class DeviceScope
{
    public static async Task<IReadOnlyList<long>> BatchIdsAsync(AppDbContext db, Device device, CancellationToken ct)
        => (await BatchIdsAsync(db, [device], ct))[device.DeviceId].ToList();

    /// <summary>Lô mà từng máy đang phục vụ, theo mã máy; mỗi loại máy một truy vấn.</summary>
    public static async Task<ILookup<long, long>> BatchIdsAsync(AppDbContext db, IReadOnlyCollection<Device> devices, CancellationToken ct)
    {
        var pairs = new List<(long DeviceId, long BatchId)>();
        var cameras = devices.Where(d => d.DeviceType == "Camera" && d.ScopeSlotId != null).ToList();
        if (cameras.Count > 0)
        {
            var slotIds = cameras.Select(d => d.ScopeSlotId!.Value).Distinct().ToList();
            var bySlot = (await db.SlotAllocations.Where(a => slotIds.Contains(a.SlotId) && a.ReleasedAt == null).Select(a => new { a.SlotId, a.BatchId }).ToListAsync(ct))
                .ToLookup(a => a.SlotId, a => a.BatchId);
            pairs.AddRange(cameras.SelectMany(d => bySlot[d.ScopeSlotId!.Value].Select(b => (d.DeviceId, b))));
        }
        var rails = devices.Where(d => d.DeviceType == "RailCamera" && d.OperatorId != null && RackOf(d) != null).ToList();
        if (rails.Count > 0)
        {
            var operatorIds = rails.Select(d => d.OperatorId!.Value).Distinct().ToList();
            var racks = rails.Select(d => RackOf(d)!.Value).Distinct().ToList();
            var byRack = (await db.SlotAllocations.Where(a => a.ReleasedAt == null && operatorIds.Contains(a.Slot.OperatorId) && a.Slot.RackNo != null && racks.Contains(a.Slot.RackNo.Value))
                .Select(a => new { a.Slot.OperatorId, RackNo = a.Slot.RackNo!.Value, a.BatchId }).Distinct().ToListAsync(ct))
                .ToLookup(a => (a.OperatorId, a.RackNo), a => a.BatchId);
            pairs.AddRange(rails.SelectMany(d => byRack[(d.OperatorId!.Value, RackOf(d)!.Value)].Select(b => (d.DeviceId, b))));
        }
        var sensors = devices.Where(d => d.DeviceType == "WaterSensor" && d.ScopeHoldingId != null).ToList();
        if (sensors.Count > 0)
        {
            var holdingIds = sensors.Select(d => d.ScopeHoldingId!.Value).Distinct().ToList();
            var byHolding = await db.HoldingOperations.Where(h => holdingIds.Contains(h.BatchRecordId)).ToDictionaryAsync(h => h.BatchRecordId, h => h.BatchId, ct);
            pairs.AddRange(sensors.Where(d => byHolding.ContainsKey(d.ScopeHoldingId!.Value)).Select(d => (d.DeviceId, byHolding[d.ScopeHoldingId!.Value])));
        }
        return pairs.ToLookup(p => p.DeviceId, p => p.BatchId);
    }

    /// <summary>Mã kệ của camera ray có dạng một chữ rồi tới số kệ, ví dụ K3.</summary>
    private static short? RackOf(Device d) => d.ScopeRackCode is { Length: > 1 } code && short.TryParse(code[1..], out var rack) ? rack : null;
}
