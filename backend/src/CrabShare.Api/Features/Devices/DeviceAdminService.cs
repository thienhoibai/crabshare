using System.Text.RegularExpressions;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Boxes;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Devices;

/// <summary>Admin đăng ký thiết bị, gắn phạm vi, đổi khoá, gỡ (BR-116, BR-230); người nuôi và Admin ghi hiệu chuẩn tay, ra lệnh cho camera chạy dàn.</summary>
public sealed class DeviceAdminService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, PartyDirectory parties,
    PlatformParameters parameters, BatchAccess access, PairingAttemptLimiter pairingLimiter)
{
    private static readonly TimeSpan PairingCodeTtl = TimeSpan.FromDays(7);

    public async Task<DeviceRegisteredResponse> RegisterAsync(RegisterDeviceRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var key = DeviceKeys.New();
        string? pairingCode = null;
        DateTimeOffset? pairingExpiresAt = null;

        var device = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            if (await db.Devices.AnyAsync(d => d.DeviceCode == req.DeviceCode, ct))
                throw new ConflictException("device.code_taken", "Mã thiết bị đã đăng ký.");

            var now = clock.GetUtcNow();
            var calibrationDays = req.CalibrationPeriodDays ?? (short)await parameters.GetIntAsync(ParamKeys.CalibrationPeriodDays, null, ct);

            // Camera chạy dàn cấp mã mở: chưa gán hộ nuôi và dàn, chờ hộ nuôi tự gắn khi đã dựng đúng dàn hộp.
            if (req.DeviceType == "RailCamera" && req.OperatorId is null)
            {
                if (req.HardwareTiers is not (>= 1 and <= 20) || req.HardwareColumns is not (>= 1 and <= 50))
                    throw new BusinessRuleException("device.hardware_dims_required", "Camera chạy dàn cần nhập số tầng (1–20) và số cột (1–50) thực tế của dàn.");
                if (!string.IsNullOrWhiteSpace(req.RackCode))
                    throw new BusinessRuleException("device.rack_requires_operator", "Chỉ nhập mã dàn khi gắn trực tiếp cho một hộ nuôi; ở chế độ cấp mã mở hãy để hộ nuôi tự chọn dàn.");

                pairingCode = DeviceKeys.NewPairingCode();
                pairingExpiresAt = now.Add(PairingCodeTtl);
                var openDevice = new Device
                {
                    DeviceCode = req.DeviceCode,
                    DeviceType = "RailCamera",
                    OperatorId = null,
                    ScopeType = "Rack",
                    ScopeRackCode = null,
                    HardwareTiers = req.HardwareTiers,
                    HardwareColumns = req.HardwareColumns,
                    PairingCodeHash = DeviceKeys.HashPairingCode(DeviceKeys.NormalizePairingCode(pairingCode)),
                    PairingCodeExpiresAt = pairingExpiresAt,
                    KeyHash = DeviceKeys.Hash(key),
                    KeyPrefix = key[..8],
                    Source = req.Source,
                    Status = "PendingPairing",
                    CalibrationPeriodDays = calibrationDays,
                    CameraHeightMm = req.CameraHeightMm,
                    RegisteredBy = me.UserId,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.Devices.Add(openDevice);
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("device", openDevice.DeviceId, "register", null,
                    new { openDevice.DeviceCode, openDevice.DeviceType, openDevice.ScopeType, openDevice.HardwareTiers, openDevice.HardwareColumns, openDevice.Status, openDevice.Source }, ct);
                return openDevice;
            }

            if (req.OperatorId is not { } operatorId)
                throw new BusinessRuleException("device.operator_required", "Vui lòng chọn hộ nuôi cho thiết bị này.");

            var farm = await db.Operators.SingleOrDefaultAsync(o => o.OperatorId == operatorId, ct)
                       ?? throw new NotFoundException("operator.not_found", "Không tìm thấy hộ nuôi.");
            var device = new Device
            {
                DeviceCode = req.DeviceCode, DeviceType = req.DeviceType, OperatorId = farm.OperatorId, KeyHash = DeviceKeys.Hash(key), KeyPrefix = key[..8],
                Source = req.Source, Status = "Active", CalibrationPeriodDays = calibrationDays,
                CameraHeightMm = req.CameraHeightMm, RegisteredBy = me.UserId, CreatedAt = now, UpdatedAt = now,
            };
            await ApplyScopeAsync(device, req, now, ct);
            db.Devices.Add(device);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("device", device.DeviceId, "register", null,
                new { device.DeviceCode, device.DeviceType, device.OperatorId, device.ScopeType, device.ScopeSlotId, device.ScopeRackCode, device.ScopeHoldingId, device.ScopeSiteId, device.HardwareTiers, device.HardwareColumns, device.Source }, ct);
            return device;
        }, ct);

        return new DeviceRegisteredResponse(await ResponseAsync(device, ct), key, pairingCode, pairingExpiresAt);
    }

    private async Task ApplyScopeAsync(Device device, RegisterDeviceRequest req, DateTimeOffset now, CancellationToken ct)
    {
        var opId = device.OperatorId ?? throw new BusinessRuleException("device.operator_required", "Vui lòng chọn hộ nuôi cho thiết bị này.");
        switch (req.DeviceType)
        {
            case "Camera":
                device.ScopeType = "Box";
                device.ScopeSlotId = await db.PhysicalSlots.Where(s => s.OperatorId == opId && s.SlotCode == req.SlotCode)
                                         .Select(s => (long?)s.SlotId).SingleOrDefaultAsync(ct)
                                     ?? throw new NotFoundException("device.slot_not_found", "Không tìm thấy hộp của hộ nuôi.");
                break;
            case "RailCamera":
                var rack = req.RackCode?.Trim().ToUpperInvariant();
                if (rack is null || !Regex.IsMatch(rack, "^R[0-9]{2}$"))
                    throw new BusinessRuleException("device.rack_code", "Mã dàn có dạng R01 (kệ số 1).");
                var rackNo = short.Parse(rack[1..]);
                if (await db.Devices.AnyAsync(d => d.OperatorId == opId && d.DeviceType == "RailCamera" && d.Status != "Removed" && d.ScopeRackCode == rack, ct))
                    throw new ConflictException("device.rack_already_bound", $"Dàn {rack} đã gắn camera chạy dàn khác.");

                if (req.HardwareTiers.HasValue || req.HardwareColumns.HasValue)
                {
                    if (req.HardwareTiers is not (>= 1 and <= 20) || req.HardwareColumns is not (>= 1 and <= 50))
                        throw new BusinessRuleException("device.hardware_dims_required", "Cần nhập đủ số tầng (1–20) và số cột (1–50) của camera chạy dàn.");
                    await ValidateRackMatchesHardwareAsync(opId, rackNo, rack, req.HardwareTiers.Value, req.HardwareColumns.Value, ct);
                    device.HardwareTiers = req.HardwareTiers.Value;
                    device.HardwareColumns = req.HardwareColumns.Value;
                }
                else
                {
                    var rackSlots = await db.PhysicalSlots.AsNoTracking()
                        .Where(s => s.OperatorId == opId && s.RackNo == rackNo)
                        .Select(s => new { s.TierNo, s.ColumnNo })
                        .ToListAsync(ct);
                    if (rackSlots.Count == 0)
                        throw new NotFoundException("device.rack_not_found", "Hộ nuôi không có dàn này.");
                    var maxTier = rackSlots.Max(s => s.TierNo ?? 0);
                    var maxCol = rackSlots.Max(s => s.ColumnNo ?? 0);
                    if (maxTier is >= 1 and <= 20 && maxCol is >= 1 and <= 50)
                    {
                        device.HardwareTiers = maxTier;
                        device.HardwareColumns = maxCol;
                    }
                }
                device.ScopeType = "Rack";
                device.ScopeRackCode = rack;
                device.PairedAt = now;
                device.PairedBy = me.UserId;
                break;
            case "WaterSensor":
                var holdingBatchId = await db.Batches.Where(b => b.BatchCode == req.BatchCode && b.OperatorId == opId)
                    .Select(b => (long?)b.BatchId).SingleOrDefaultAsync(ct);
                var holding = await db.HoldingOperations.Where(h => h.BatchId == holdingBatchId).SingleOrDefaultAsync(ct);
                device.ScopeType = "Holding";
                device.ScopeHoldingId = holding?.BatchRecordId
                                        ?? throw new NotFoundException("device.holding_not_found", "Lô chưa có đợt lưu nuôi để gắn cụm cảm biến nước (BR-229).");
                break;
            default:
                if (req.SiteId is not { } siteId) throw new BusinessRuleException("device.site_required", "Trạm đo phải gắn một địa điểm trạm kiểm phẩm.");
                var partyId = await parties.PartyIdOfOperatorAsync(opId, ct);
                if (!await db.PartySites.AnyAsync(s => s.PartyRecordId == siteId && s.PartyId == partyId && (s.SiteType == "QcStation" || s.SiteType == "Farm"), ct))
                    throw new NotFoundException("device.site_not_found", "Địa điểm không phải trạm kiểm phẩm hay trại của hộ nuôi.");
                device.ScopeType = "QcStation";
                device.ScopeSiteId = siteId;
                break;
        }
    }

    private async Task ValidateRackMatchesHardwareAsync(long operatorId, short rackNo, string rackCode, short expectedTiers, short expectedCols, CancellationToken ct)
    {
        var slots = await db.PhysicalSlots.AsNoTracking()
            .Where(s => s.OperatorId == operatorId && s.RackNo == rackNo)
            .Select(s => new { s.SlotId, s.SlotCode, s.RowCode, s.TierNo, s.ColumnNo })
            .ToListAsync(ct);
        if (slots.Count == 0)
            throw new NotFoundException("device.rack_not_found", $"Hộ nuôi chưa có dàn {rackCode}.");

        var distinctRows = slots
            .Select(s => s.RowCode?.Trim().ToUpperInvariant() ?? "")
            .Where(r => r.Length > 0)
            .Distinct()
            .Count();
        if (distinctRows > 1)
            throw new BusinessRuleException("device.rack_ambiguous",
                $"Mã dàn {rackCode} (kệ số {rackNo}) đang trùng giữa nhiều dãy. Mỗi dàn gắn camera phải dùng một số kệ riêng.");

        var unnumbered = slots.Count(s => BoxService.IsUnnumbered(s.SlotCode));
        var expectedCount = expectedTiers * expectedCols;
        if (unnumbered > 0)
            throw new BusinessRuleException("device.rack_unnumbered_slots",
                $"Dàn {rackCode} còn {unnumbered} ô chưa đánh số hộp. Vui lòng đánh số đủ {expectedCount} hộp ({expectedTiers} tầng × {expectedCols} cột) trước khi gắn camera.");

        var coords = new HashSet<(short Tier, short Col)>();
        var allHaveValidCoords = true;
        foreach (var s in slots)
        {
            if (s.TierNo is not { } t || t < 1 || s.ColumnNo is not { } c || c < 1)
            {
                allHaveValidCoords = false;
                break;
            }
            coords.Add((t, c));
        }

        var fullGridMatch = allHaveValidCoords && slots.Count == expectedCount && coords.Count == expectedCount;
        if (fullGridMatch)
        {
            for (short t = 1; t <= expectedTiers && fullGridMatch; t++)
            for (short c = 1; c <= expectedCols; c++)
                if (!coords.Contains((t, c)))
                {
                    fullGridMatch = false;
                    break;
                }
        }

        if (!fullGridMatch)
        {
            var actualTiers = slots.Max(s => s.TierNo ?? 0);
            var actualCols = slots.Max(s => s.ColumnNo ?? 0);
            throw new BusinessRuleException("device.rack_geometry_mismatch",
                $"Cấu trúc dàn {rackCode} không khớp camera chạy dàn: camera yêu cầu đúng {expectedTiers} tầng × {expectedCols} cột ({expectedCount} hộp đủ ô), nhưng dàn {rackCode} hiện có {actualTiers} tầng × {actualCols} cột ({slots.Count} hộp).");
        }
    }

    public async Task<DeviceResponse> PairRailCameraAsync(PairRailCameraRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var operatorId = me.RequireOperatorId();
        var member = await db.OperatorMembers.AsNoTracking()
            .Include(m => m.Operator)
            .SingleOrDefaultAsync(m => m.UserId == me.UserId && m.OperatorId == operatorId, ct);
        if (member is null || member.MemberRole != "Owner")
            throw new ForbiddenException("device.owner_required", "Chỉ chủ hộ nuôi mới được gắn camera chạy dàn.");
        if (member.Operator.Status != "Approved")
            throw new BusinessRuleException("device.operator_not_approved", "Hộ nuôi cần được duyệt trước khi gắn camera chạy dàn.");

        pairingLimiter.EnsureAllowed(operatorId);

        var normalized = DeviceKeys.NormalizePairingCode(req.PairingCode);
        if (normalized.Length != 8)
        {
            pairingLimiter.RecordFailure(operatorId);
            throw new BusinessRuleException("device.pairing_code_invalid", "Mã ghép nối không đúng hoặc đã hết hạn.");
        }

        var hash = DeviceKeys.HashPairingCode(normalized);
        var rack = req.RackCode.Trim().ToUpperInvariant();
        var rackNo = short.Parse(rack[1..]);
        var now = clock.GetUtcNow();

        try
        {
            var device = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var d = await db.Devices.FromSqlInterpolated(
                        $"SELECT * FROM dbo.device WITH (UPDLOCK, HOLDLOCK) WHERE pairing_code_hash = {hash} AND status = 'PendingPairing'")
                    .SingleOrDefaultAsync(ct);
                if (d is null)
                {
                    pairingLimiter.RecordFailure(operatorId);
                    throw new BusinessRuleException("device.pairing_code_invalid", "Mã ghép nối không đúng hoặc đã hết hạn.");
                }
                if (d.DeviceType != "RailCamera")
                    throw new BusinessRuleException("device.not_railcam", "Chỉ hỗ trợ ghép nối camera chạy dàn.");
                if (d.PairingCodeExpiresAt is null || d.PairingCodeExpiresAt < now)
                    throw new BusinessRuleException("device.pairing_code_expired", "Mã ghép nối đã hết hạn. Vui lòng liên hệ Admin cấp lại mã mới.");
                if (d.HardwareTiers is not { } tiers || d.HardwareColumns is not { } cols)
                    throw new BusinessRuleException("device.hardware_dims_required", "Thiết bị chưa cấu hình kích thước dàn. Vui lòng liên hệ Admin.");

                if (await db.Devices.AnyAsync(x => x.OperatorId == operatorId && x.DeviceType == "RailCamera" && x.Status != "Removed" && x.ScopeRackCode == rack, ct))
                    throw new ConflictException("device.rack_already_bound", $"Dàn {rack} đã được gắn camera chạy dàn khác.");

                await ValidateRackMatchesHardwareAsync(operatorId, rackNo, rack, tiers, cols, ct);

                d.OperatorId = operatorId;
                d.ScopeRackCode = rack;
                d.Status = "Active";
                d.PairingCodeHash = null;
                d.PairingCodeExpiresAt = null;
                d.PairedAt = now;
                d.PairedBy = me.UserId;
                d.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("device", d.DeviceId, "pair_rail_camera", null,
                    new { d.DeviceCode, operatorId, rack, tiers, cols }, ct);
                return d;
            }, ct);

            pairingLimiter.Reset(operatorId);
            return await ResponseAsync(device, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql &&
                                           sql.Message.Contains("ux_device_railcam_rack", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("device.rack_already_bound", $"Dàn {rack} đã được gắn camera chạy dàn khác.");
        }
    }

    public async Task<PairingCodeIssuedResponse> ReissuePairingCodeAsync(string code, CancellationToken ct)
    {
        var pairingCode = DeviceKeys.NewPairingCode();
        var expiresAt = clock.GetUtcNow().Add(PairingCodeTtl);
        var device = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var d = await DeviceAsync(code, ct);
            if (d.DeviceType != "RailCamera" || d.Status != "PendingPairing")
                throw new BusinessRuleException("device.not_pending_pairing", "Chỉ cấp lại mã ghép nối khi camera chạy dàn đang ở trạng thái chờ gắn dàn.");
            d.PairingCodeHash = DeviceKeys.HashPairingCode(DeviceKeys.NormalizePairingCode(pairingCode));
            d.PairingCodeExpiresAt = expiresAt;
            d.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("device", d.DeviceId, "reissue_pairing_code", null, new { d.DeviceCode, expiresAt }, ct);
            return d;
        }, ct);
        return new PairingCodeIssuedResponse(await ResponseAsync(device, ct), pairingCode, expiresAt);
    }

    public async Task<PairingCodeIssuedResponse> UnpairAsync(string code, UnpairRailCameraRequest? req, CancellationToken ct)
    {
        if (req is not null) BatchService.Validate(req);
        var pairingCode = DeviceKeys.NewPairingCode();
        var now = clock.GetUtcNow();
        var expiresAt = now.Add(PairingCodeTtl);
        var device = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var d = await DeviceAsync(code, ct);
            if (d.DeviceType != "RailCamera")
                throw new BusinessRuleException("device.not_railcam", "Chỉ camera chạy dàn mới gỡ khỏi dàn được.");
            if (d.Status is not ("Active" or "Offline"))
                throw new BusinessRuleException("device.not_paired", "Camera chạy dàn này chưa gắn vào dàn nào hoặc đã bị gỡ.");

            var tiers = req?.HardwareTiers ?? d.HardwareTiers;
            var cols = req?.HardwareColumns ?? d.HardwareColumns;
            if ((tiers is null || cols is null) && d.OperatorId is { } prevOp && d.ScopeRackCode is { Length: > 1 } prevRack && short.TryParse(prevRack[1..], out var rackNo))
            {
                var rackSlots = await db.PhysicalSlots.AsNoTracking()
                    .Where(s => s.OperatorId == prevOp && s.RackNo == rackNo)
                    .Select(s => new { s.TierNo, s.ColumnNo })
                    .ToListAsync(ct);
                var maxT = rackSlots.Count > 0 ? rackSlots.Max(s => s.TierNo ?? 0) : (short)0;
                var maxC = rackSlots.Count > 0 ? rackSlots.Max(s => s.ColumnNo ?? 0) : (short)0;
                if (maxT is >= 1 and <= 20 && maxC is >= 1 and <= 50)
                {
                    tiers ??= maxT;
                    cols ??= maxC;
                }
            }
            if (tiers is not (>= 1 and <= 20) || cols is not (>= 1 and <= 50))
                throw new BusinessRuleException("device.hardware_dims_required", "Cần nhập số tầng (1–20) và số cột (1–50) thực tế của camera trước khi gỡ khỏi dàn.");

            var pendingCmds = await db.DeviceCommands
                .Where(c => c.DeviceId == d.DeviceId && c.Status == "Pending")
                .ToListAsync(ct);
            foreach (var cmd in pendingCmds)
                cmd.Status = "Cancelled";

            var oldState = new { d.OperatorId, d.ScopeRackCode, d.Status };
            d.OperatorId = null;
            d.ScopeRackCode = null;
            d.Status = "PendingPairing";
            d.HardwareTiers = tiers;
            d.HardwareColumns = cols;
            d.AutoScanEnabled = false;
            d.AutoScanTimes = null;
            d.PairingCodeHash = DeviceKeys.HashPairingCode(DeviceKeys.NormalizePairingCode(pairingCode));
            d.PairingCodeExpiresAt = expiresAt;
            d.PairedAt = null;
            d.PairedBy = null;
            d.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("device", d.DeviceId, "unpair_rail_camera", oldState,
                new { d.DeviceCode, tiers, cols, expiresAt }, ct);
            return d;
        }, ct);
        return new PairingCodeIssuedResponse(await ResponseAsync(device, ct), pairingCode, expiresAt);
    }

    public async Task<string> RotateKeyAsync(string code, CancellationToken ct)
    {
        var key = DeviceKeys.New();
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var device = await DeviceAsync(code, ct);
            device.KeyHash = DeviceKeys.Hash(key);
            device.KeyPrefix = key[..8];
            device.UpdatedAt = clock.GetUtcNow();
            await audit.WriteAsync("device", device.DeviceId, "rotate_key", null, new { device.DeviceCode, device.KeyPrefix }, ct);
        }, ct);
        return key;
    }

    public async Task<DeviceResponse> RemoveAsync(string code, CancellationToken ct)
    {
        var device = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var device = await DeviceAsync(code, ct);
            device.Status = "Removed";
            device.PairingCodeHash = null;
            device.PairingCodeExpiresAt = null;
            device.RemovedAt = device.UpdatedAt = clock.GetUtcNow();
            var pendingCmds = await db.DeviceCommands
                .Where(c => c.DeviceId == device.DeviceId && c.Status == "Pending")
                .ToListAsync(ct);
            foreach (var cmd in pendingCmds)
                cmd.Status = "Cancelled";
            await audit.WriteAsync("device", device.DeviceId, "remove", null, new { device.DeviceCode }, ct);
            return device;
        }, ct);
        return await ResponseAsync(device, ct);
    }

    /// <summary>Thiết bị của Admin theo trang, kèm số thiết bị theo tình trạng.</summary>
    public async Task<DevicePage> PageAsync(DeviceListQuery filter, PageQuery paging, CancellationToken ct)
    {
        var scope = db.Devices.AsNoTracking();
        if (filter.OperatorId is { } operatorId) scope = scope.Where(d => d.OperatorId == operatorId);
        var query = scope;
        if (!string.IsNullOrWhiteSpace(filter.Type)) query = query.Where(d => d.DeviceType == filter.Type);
        if (!string.IsNullOrWhiteSpace(filter.Status)) query = query.Where(d => d.Status == filter.Status);
        foreach (var (word, _) in filter.Words())
            query = query.Where(d => d.DeviceCode.Contains(word)
                || db.Operators.Any(o => o.OperatorId == d.OperatorId && EF.Functions.Collate(o.LegalName, PagingExtensions.NoAccent).Contains(word)));
        var page = await query.OrderBy(d => d.DeviceCode).ToPagedAsync(paging, ct);

        var now = clock.GetUtcNow();
        var latest = now.AddDays(-await parameters.GetIntAsync(ParamKeys.CalibrationPeriodDays, null, ct));
        var counts = await scope.Where(d => d.Status != "Removed")
            .GroupBy(d => new
            {
                d.Status,
                Due = d.LastCalibratedAt == null || d.LastCalibratedAt < latest || d.LastCalibratedAt.Value.AddDays(d.CalibrationPeriodDays) < now,
            })
            .Select(g => new { g.Key.Status, g.Key.Due, Count = g.Count() }).ToListAsync(ct);
        int Of(string status) => counts.Where(c => c.Status == status).Sum(c => c.Count);
        return new DevicePage(await ResponsesAsync(page.Items, ct), page.Page, page.PageSize, page.Total, new DeviceSummary(
            counts.Sum(c => c.Count), Of("Active"), Of("PendingPairing"), Of("Offline"),
            counts.Where(c => c.Due && c.Status != "PendingPairing").Sum(c => c.Count)));
    }

    /// <summary>Thiết bị hộ nuôi đang đăng nhập được dùng, gồm cả máy mượn của trại khác (không kèm khoá).</summary>
    public async Task<IReadOnlyList<DeviceResponse>> ListMineAsync(CancellationToken ct)
    {
        var own = me.RequireOperatorId();
        var devices = await db.Devices.AsNoTracking().AvailableTo(db, own).OrderBy(d => d.DeviceCode).ToListAsync(ct);
        return (await ResponsesAsync(devices, ct)).Select(r => r.OperatorId == own ? r : r with { Borrowed = true, KeyPrefix = "" }).ToList();
    }

    /// <summary>Trạm cân mà hộ nuôi được dùng, cho Nhân viên kiểm phẩm tới cân phân hạng: không kèm khoá, không có quyền quản lý.</summary>
    public async Task<IReadOnlyList<DeviceResponse>> StationsOfAsync(long operatorId, CancellationToken ct)
    {
        var stations = await db.Devices.AsNoTracking().AvailableTo(db, operatorId)
            .Where(d => d.DeviceType == "Station" && d.Status != "Removed").OrderBy(d => d.DeviceCode).ToListAsync(ct);
        return (await ResponsesAsync(stations, ct)).Select(r => r with { Borrowed = true, KeyPrefix = "", PairingCodeExpiresAt = null }).ToList();
    }

    /// <summary>Hiệu chuẩn tay ghi trong ứng dụng (ví dụ cân bằng quả cân chuẩn khi trạm mất mạng); ghi nhật ký kiểm toán (BR-225).</summary>
    public async Task<DeviceResponse> RecordCalibrationAsync(string code, ManualCalibrationRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var device = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var device = await DeviceAsync(code, ct);
            await RequireOwnerAsync(device, ct);
            var now = clock.GetUtcNow();
            var performed = req.PerformedAt is { } p && p <= now ? p : now;
            var passed = req.Kind != "scale" || req.ErrorG is null || req.ErrorG <= 0.5m;
            var row = new DeviceCalibration
            {
                DeviceId = device.DeviceId, Kind = req.Kind, PerformedAt = performed, DetailsJson = req.Note, ErrorG = req.ErrorG, Passed = passed,
                RecordedBy = me.UserId, ReceivedAt = now,
            };
            db.DeviceCalibrations.Add(row);
            if (passed && DeviceIngestService.RelevantKind(device.DeviceType, req.Kind))
                device.LastCalibratedAt = device.LastCalibratedAt is { } last && last > performed ? last : performed;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("device_calibration", row.DeviceRecordId, "record_manual", null, new { device.DeviceCode, req.Kind, performed, req.ErrorG, passed }, ct);
            return device;
        }, ct);
        return await ResponseAsync(device, ct);
    }

    public async Task<DeviceCommandResponse> CommandAsync(string code, DeviceCommandRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var device = await DeviceAsync(code, ct);
        await RequireOwnerAsync(device, ct);
        if (device.DeviceType != "RailCamera")
            throw new BusinessRuleException("device.not_railcam", "Chỉ camera chạy dàn nhận lệnh.");
        if (device.Status == "PendingPairing")
            throw new BusinessRuleException("device.not_paired", "Camera chạy dàn chưa được gắn vào dàn.");
        if (device.Status == "Removed")
            throw new BusinessRuleException("device.removed", "Thiết bị đã gỡ không nhận lệnh.");
        if (req.CommandType == "ScanBox" && !await db.PhysicalSlots.AnyAsync(s => s.OperatorId == device.OperatorId && s.SlotCode == req.BoxCode, ct))
            throw new NotFoundException("device.slot_not_found", "Không tìm thấy hộp.");
        var command = new DeviceCommand
        {
            DeviceId = device.DeviceId, CommandType = req.CommandType, BoxCode = req.BoxCode, Status = "Pending", Reason = req.Reason,
            CreatedBy = me.UserId, CreatedAt = clock.GetUtcNow(),
        };
        db.DeviceCommands.Add(command);
        await db.SaveChangesAsync(ct);
        return new DeviceCommandResponse(command.DeviceRecordId, command.CommandType, command.BoxCode, command.CreatedAt);
    }

    public async Task<DeviceResponse> UpdateScheduleAsync(string code, UpdateDeviceScheduleRequest req, CancellationToken ct)
    {
        var times = RailCameraSchedule.NormalizeTimes(req.Times);
        if (req.Enabled && times.Length == 0)
            throw new BusinessRuleException("device.schedule_times_required", "Chọn ít nhất một khung giờ quét khi bật tự động.");

        var device = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var d = await DeviceAsync(code, ct);
            await RequireOwnerAsync(d, ct);
            if (d.DeviceType != "RailCamera")
                throw new BusinessRuleException("device.not_railcam", "Chỉ camera chạy dàn hỗ trợ lịch quét tự động.");
            if (d.Status == "PendingPairing")
                throw new BusinessRuleException("device.not_paired", "Camera chạy dàn chưa được gắn vào dàn.");
            if (d.Status == "Removed")
                throw new BusinessRuleException("device.removed", "Thiết bị đã gỡ không thể đặt lịch.");

            var now = clock.GetUtcNow();
            var oldState = new { enabled = d.AutoScanEnabled, times = d.AutoScanTimes };
            d.AutoScanEnabled = req.Enabled;
            d.AutoScanTimes = times.Length > 0 ? string.Join(',', times) : null;
            if (req.Enabled)
                d.AutoScanLastTriggeredAt = now;
            d.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("device", d.DeviceId, "update_schedule", oldState, new { enabled = d.AutoScanEnabled, times = d.AutoScanTimes }, ct);
            return d;
        }, ct);

        return await ResponseAsync(device, ct);
    }

    private async Task<Device> DeviceAsync(string code, CancellationToken ct)
        => await db.Devices.SingleOrDefaultAsync(d => d.DeviceCode == code, ct)
           ?? throw new NotFoundException("device.not_found", "Không tìm thấy thiết bị.");

    private async Task RequireOwnerAsync(Device device, CancellationToken ct)
    {
        if (me.IsInRole(Roles.PlatformAdmin)) return;
        if (device.OperatorId is null ||
            !await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == device.OperatorId && m.MemberRole == "Owner", ct))
            throw new ForbiddenException("device.not_owner", "Thiết bị không thuộc hộ nuôi của bạn.");
    }

    public async Task<DeviceResponse> ResponseAsync(Device d, CancellationToken ct) => (await ResponsesAsync([d], ct)).Single();

    /// <summary>Mô tả nhiều thiết bị; tên phạm vi và tham số hiệu chuẩn chỉ nạp một lần cho cả danh sách.</summary>
    private async Task<IReadOnlyList<DeviceResponse>> ResponsesAsync(IReadOnlyList<Device> devices, CancellationToken ct)
    {
        if (devices.Count == 0) return [];
        var slotIds = devices.Where(d => d.ScopeType == "Box").Select(d => d.ScopeSlotId).Distinct().ToList();
        var holdingIds = devices.Where(d => d.ScopeType == "Holding").Select(d => d.ScopeHoldingId).Distinct().ToList();
        var siteIds = devices.Where(d => d.ScopeType is not ("Box" or "Rack" or "Holding")).Select(d => d.ScopeSiteId).Distinct().ToList();
        var operatorIds = devices.Select(d => d.OperatorId).Distinct().ToList();
        var slots = slotIds.Count == 0 ? [] : await db.PhysicalSlots.Where(s => slotIds.Contains(s.SlotId)).ToDictionaryAsync(s => s.SlotId, s => s.SlotCode, ct);
        var holdings = holdingIds.Count == 0 ? [] : await db.HoldingOperations.Where(h => holdingIds.Contains(h.BatchRecordId)).ToDictionaryAsync(h => h.BatchRecordId, h => h.HoldingCode, ct);
        var sites = siteIds.Count == 0 ? [] : await db.PartySites.Where(s => siteIds.Contains(s.PartyRecordId)).ToDictionaryAsync(s => s.PartyRecordId, s => s.SiteCode, ct);
        var operators = await db.Operators.Where(o => operatorIds.Contains(o.OperatorId)).ToDictionaryAsync(o => o.OperatorId, o => o.LegalName, ct);
        var maxPeriod = await parameters.GetIntAsync(ParamKeys.CalibrationPeriodDays, null, ct);
        var now = clock.GetUtcNow();
        return devices.Select(d =>
        {
            var scope = d.ScopeType switch
            {
                "Box" => slots.GetValueOrDefault(d.ScopeSlotId ?? 0, ""),
                "Rack" => d.ScopeRackCode ?? "",
                "Holding" => holdings.GetValueOrDefault(d.ScopeHoldingId ?? 0, ""),
                _ => sites.GetValueOrDefault(d.ScopeSiteId ?? 0, ""),
            };
            var due = d.LastCalibratedAt is not { } at || now - at > TimeSpan.FromDays(Math.Min(d.CalibrationPeriodDays, maxPeriod));
            return new DeviceResponse(d.DeviceCode, d.DeviceType, d.OperatorId, d.ScopeType, scope, d.Source, d.Status, d.FirmwareVersion, d.LastSeenAt,
                d.LastCalibratedAt, d.CalibrationPeriodDays, due, d.QueueLength, d.KeyPrefix, d.AutoScanEnabled, RailCameraSchedule.ParseTimes(d.AutoScanTimes),
                d.AutoScanLastTriggeredAt, UsesSharedSessions: d.RequiresSessionIdentity,
                HardwareTiers: d.HardwareTiers, HardwareColumns: d.HardwareColumns,
                PairingCodeExpiresAt: d.PairingCodeExpiresAt, PairedAt: d.PairedAt, OperatorName: operators.GetValueOrDefault(d.OperatorId ?? 0));
        }).ToList();
    }
}

/// <summary>
/// BR-118, BR-231: thiết bị không gửi bản tin quá thời gian mất kết nối thì chuyển Offline và phát cảnh báo cho người nuôi;
/// nhiều thiết bị của một Lô cùng mất kết nối (ví dụ cúp điện) thì cảnh báo khẩn.
/// </summary>
public sealed class DeviceOfflineService(AppDbContext db, TimeProvider clock, PlatformParameters parameters, IAlertRaiser alerts, IAuditLog audit)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var minutes = await parameters.GetIntAsync(ParamKeys.DeviceOfflineMinutes, null, ct);
        var cutoff = now.AddMinutes(-minutes);
        var stale = await db.Devices.Where(d => d.Status == "Active" && ((d.LastSeenAt != null && d.LastSeenAt < cutoff) ||
                                                                         (d.LastSeenAt == null && d.CreatedAt < cutoff))).ToListAsync(ct);
        foreach (var d in stale)
        {
            d.Status = "Offline";
            d.UpdatedAt = now;
        }
        if (stale.Count == 0) return 0;
        await db.SaveChangesAsync(ct);

        // Job chạy mỗi phút: tra Lô của mọi máy đang mất kết nối đúng một lần, rồi đếm theo Lô trong bộ nhớ.
        var offline = await db.Devices.Where(x => x.Status == "Offline").ToListAsync(ct);
        var batchesOf = await DeviceScope.BatchIdsAsync(db, offline, ct);
        var offlineByBatch = offline.SelectMany(d => batchesOf[d.DeviceId].Select(batchId => (batchId, d))).ToLookup(x => x.batchId, x => x.d);
        var staleIds = stale.Select(d => d.DeviceId).ToHashSet();
        foreach (var batchId in stale.SelectMany(d => batchesOf[d.DeviceId]).Distinct())
        {
            var devices = offlineByBatch[batchId].Where(d => staleIds.Contains(d.DeviceId)).ToList();
            var offlineNow = offlineByBatch[batchId].Count();
            var critical = offlineNow >= 3;
            await alerts.RaiseAsync(batchId, AlertType.DeviceOffline, critical ? AlertSeverity.Critical : AlertSeverity.High,
                critical
                    ? $"Khẩn: {offlineNow} thiết bị của Lô cùng mất kết nối (có thể cúp điện)."
                    : $"Thiết bị {string.Join(", ", devices.Select(x => x.DeviceCode))} không gửi dữ liệu quá {minutes} phút.",
                critical ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(2), ct);
        }
        return stale.Count;
    }
}

public sealed class DeviceOfflineJob(IServiceScopeFactory scopes, ILogger<DeviceOfflineJob> logger, IConfiguration config) : RecurringJob(scopes, logger, config)
{
    public const string EnabledKey = "Devices:OfflineJob:Enabled";
    private readonly bool enabled = config.GetValue(EnabledKey, true);
    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => enabled ? base.ExecuteAsync(stoppingToken) : Task.CompletedTask;
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct) => services.GetRequiredService<DeviceOfflineService>().RunAsync(ct);
}

/// <summary>Biểu đồ chỉ số nước (BR-115: chỉ biểu đồ, không ngưỡng) và ảnh thiết bị của hộp (BR-114, BR-142). Ảnh thiết bị không phải bằng chứng.</summary>
public sealed class DeviceDataService(AppDbContext db, ICurrentUser me, IFileStorage files)
{
    public async Task<IReadOnlyList<WaterReadingResponse>> WaterAsync(string code, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var batch = await ViewableBatchAsync(code, ct);
        var start = from ?? DateTimeOffset.UtcNow.AddDays(-7);
        var end = to ?? DateTimeOffset.UtcNow.AddMinutes(5);
        return await db.WaterReadings.AsNoTracking().Where(w => w.BatchId == batch.BatchId && w.MeasuredAt >= start && w.MeasuredAt <= end)
            .OrderBy(w => w.MeasuredAt).Take(5000)
            .Join(db.Devices, w => w.DeviceId, d => d.DeviceId, (w, d) => new WaterReadingResponse(w.MeasuredAt, w.TemperatureC, w.SalinityPpt, w.Ph, w.Quality, d.DeviceCode, d.Source))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<DeviceImageResponse>> BoxImagesAsync(string code, string? slotCode, CancellationToken ct)
    {
        var batch = await ViewableBatchAsync(code, ct);
        return await BoxImagesQuery(batch.BatchId, slotCode).Take(200).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<DeviceImageResponse>> OperatorSlotImagesAsync(string slotCode, DateTimeOffset? since, CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        var trimmed = slotCode.Trim();
        var slotId = await db.PhysicalSlots.AsNoTracking()
            .Where(s => s.OperatorId == operatorId && s.SlotCode == trimmed)
            .Select(s => (long?)s.SlotId)
            .SingleOrDefaultAsync(ct);
        if (slotId is null) return [];

        var query = db.DeviceImages.AsNoTracking().Where(i => i.SlotId == slotId);
        if (since is { } s)
            query = query.Where(i => i.ReceivedAt >= s);

        return await query
            .OrderByDescending(i => i.ReceivedAt)
            .ThenByDescending(i => i.DeviceRecordId)
            .Take(10)
            .Select(i => new DeviceImageResponse(
                i.DeviceRecordId,
                trimmed,
                db.CrabUnits.Where(c => c.CrabUnitId == i.CrabUnitId).Select(c => c.CrabCode).FirstOrDefault(),
                i.CapturedAt,
                i.ReceivedAt,
                i.CrabDetected,
                i.DetectionConfidence,
                db.Devices.Where(d => d.DeviceId == i.DeviceId).Select(d => d.DeviceCode).First(),
                i.RunId))
            .ToListAsync(ct);
    }

    public async Task<PagedResult<DeviceImageResponse>> BoxImagesPagedAsync(string code, string? slotCode, PageQuery paging, CancellationToken ct)
    {
        var batch = await ViewableBatchAsync(code, ct);
        return await BoxImagesQuery(batch.BatchId, slotCode).ToPagedAsync(paging, ct);
    }

    private IQueryable<DeviceImageResponse> BoxImagesQuery(long batchId, string? slotCode)
    {
        var query = db.DeviceImages.AsNoTracking().Where(i => i.BatchId == batchId);
        if (!string.IsNullOrWhiteSpace(slotCode))
        {
            var trimmed = slotCode.Trim();
            query = query.Where(i => db.PhysicalSlots.Any(s => s.SlotId == i.SlotId && s.SlotCode == trimmed));
        }
        return query.OrderByDescending(i => i.CapturedAt).ThenByDescending(i => i.DeviceRecordId)
            .Select(i => new DeviceImageResponse(i.DeviceRecordId, db.PhysicalSlots.Where(s => s.SlotId == i.SlotId).Select(s => s.SlotCode).First(),
                db.CrabUnits.Where(c => c.CrabUnitId == i.CrabUnitId).Select(c => c.CrabCode).FirstOrDefault(), i.CapturedAt, i.ReceivedAt, i.CrabDetected,
                i.DetectionConfidence, db.Devices.Where(d => d.DeviceId == i.DeviceId).Select(d => d.DeviceCode).First(), i.RunId));
    }

    public async Task<(Stream Content, string ContentType)> BoxImageFileAsync(long imageId, CancellationToken ct)
    {
        var image = await db.DeviceImages.AsNoTracking().SingleOrDefaultAsync(i => i.DeviceRecordId == imageId, ct)
                    ?? throw new NotFoundException("device.image_not_found", "Không tìm thấy ảnh.");
        if (image.BatchId is { } batchId)
        {
            var code = await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.BatchCode).SingleAsync(ct);
            await ViewableBatchAsync(code, ct);
        }
        else
        {
            var ownerOperatorId = await db.PhysicalSlots.AsNoTracking()
                .Where(s => s.SlotId == image.SlotId)
                .Select(s => (long?)s.OperatorId)
                .SingleOrDefaultAsync(ct);
            var canViewUnallocated = me.IsInRole(Roles.PlatformAdmin)
                || me.IsInRole(Roles.QcInspector)
                || (ownerOperatorId is { } opId && (me.OperatorId == opId
                    || await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == opId, ct)));
            if (!canViewUnallocated)
                throw new ForbiddenException("device.image_hidden", "Ảnh không thuộc Lô nào.");
        }
        return (await files.OpenReadAsync(image.FileUri, ct), "image/jpeg");
    }

    /// <summary>BR-142, BR-143: nhà đầu tư của Lô, người nuôi và Admin xem chi tiết hộp; người khác chỉ thấy số liệu cấp Lô.</summary>
    private async Task<Batch> ViewableBatchAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        if (me.IsInRole(Roles.PlatformAdmin) || me.IsInRole(Roles.QcInspector) || me.OperatorId == batch.OperatorId) return batch;
        if (await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId, ct)) return batch;
        if (await db.CapitalShares.AnyAsync(s => s.BatchId == batch.BatchId && s.InvestorId == me.UserId, ct)) return batch;
        if (await db.Contributions.AnyAsync(c => c.BatchId == batch.BatchId && c.InvestorId == me.UserId && c.Status == "Confirmed", ct)) return batch;
        throw new ForbiddenException("batch.participants_only", "Chỉ người tham gia Lô xem được chi tiết hộp (BR-142, BR-143).");
    }
}
