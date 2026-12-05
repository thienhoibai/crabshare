using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Devices;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed partial class SourcingService
{
    private sealed record IncomingWeightTicket(long ReceiptId, long InspectorId, int CrabNumber, decimal WeightG,
        string? StationCode, DateTimeOffset CapturedAt, bool IsDemo, Guid? ReadingId = null);

    private const string IncomingWeightPurpose = "CrabShare.Sourcing.IncomingWeight.v1";

    public async Task<IncomingWeightResponse> CaptureWeightAsync(string receiptNo, CancellationToken ct)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.ReceiptNo == receiptNo, ct)
            ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        await qc.RequireAssignedAsync(me.UserId, QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
        if (receipt.Status != "Inspecting")
            throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");

        var lot = await db.SupplyLots.AsNoTracking().SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
        var crabNumber = receipt.AcceptedCount + receipt.RejectedCount + 1;
        if (crabNumber > lot.DeclaredCount)
            throw new BusinessRuleException("sourcing.receipt_full", "Đã kiểm đủ số con khai báo của lô nguồn.");

        var now = clock.GetUtcNow();
        var demoEntry = environment.IsDevelopment() && lot.LotCode == config["Demo:IncomingWeightLot"]
            ? config.GetSection("Demo:IncomingWeightGrams")[(crabNumber - 1).ToString(CultureInfo.InvariantCulture)]
            : null;
        if (decimal.TryParse(demoEntry, NumberStyles.Number, CultureInfo.InvariantCulture, out var demoWeight)
            && demoWeight is >= 1 and <= 5000)
            return ProtectWeight(new(receipt.SupplyRecordId, me.UserId, crabNumber, demoWeight, null, now, true));

        var operatorId = await db.Batches.Where(b => b.BatchId == receipt.BatchId).Select(b => b.OperatorId).SingleAsync(ct);
        var stations = await db.Devices.AsNoTracking().Where(d => d.OperatorId == operatorId && d.DeviceType == "Station"
            && d.Source == "Real" && d.Status != "Removed").ToListAsync(ct);
        var atSite = stations.Where(d => receipt.SiteId is not null && d.ScopeSiteId == receipt.SiteId).ToList();
        var candidates = atSite.Count > 0 ? atSite : stations;
        if (candidates.Count != 1)
            throw new BusinessRuleException("sourcing.weight_station_unset", candidates.Count == 0
                ? "Chưa có trạm cân GradeAI cho phiếu này." : "Phiếu chưa xác định được một trạm. Kiểm tra địa điểm nhận hàng.");

        var station = candidates[0];
        if (station.StationStateJson is null || station.StationStateReceivedAt is not { } capturedAt
            || now - capturedAt >= TimeSpan.FromSeconds(12))
            throw new BusinessRuleException("sourcing.weight_station_offline", $"Trạm {station.DeviceCode} chưa gửi số cân mới.");

        var state = JsonSerializer.Deserialize<StationRuntimeState>(station.StationStateJson, DeviceIngestService.Json);
        if (state is null || !state.HardwareOnline || !state.CalibrationValid)
            throw new BusinessRuleException("sourcing.weight_not_calibrated", $"Kiểm tra kết nối cân và hiệu chuẩn của trạm {station.DeviceCode}.");
        if (state.Busy || await db.MeasurementSessions.AnyAsync(s => s.StationDeviceId == station.DeviceId && s.Status == "Open", ct))
            throw new BusinessRuleException("sourcing.weight_station_busy", $"Trạm {station.DeviceCode} đang có lượt đo. Chờ lượt đó kết thúc.");
        if (state.FinalIntakeReadingId is not { } readingId || readingId == Guid.Empty || state.DoorClosed != false || state.FinalIntakeWeightG is not (>= 1 and <= 5000))
            throw new BusinessRuleException("sourcing.weight_unstable", "Đặt cua lên cân, chờ số ổn định rồi lấy lại.");
        if (await db.QcInspections.AnyAsync(i => i.IntakeReadingId == readingId, ct))
            throw new BusinessRuleException("sourcing.weight_previous_crab", "Thay con cua trên cân và chờ trạm gửi số mới.");

        var weight = decimal.Round(state.FinalIntakeWeightG.Value, 1, MidpointRounding.AwayFromZero);
        return ProtectWeight(new(receipt.SupplyRecordId, me.UserId, crabNumber, weight, station.DeviceCode, capturedAt, false, readingId));
    }

    private IncomingWeightResponse ProtectWeight(IncomingWeightTicket reading)
        => new(reading.WeightG, reading.StationCode, reading.CapturedAt, reading.IsDemo, reading.CrabNumber,
            protection.CreateProtector(IncomingWeightPurpose).Protect(JsonSerializer.Serialize(reading)));

    private IncomingWeightTicket ReadWeightTicket(string token, GoodsReceipt receipt, DateTimeOffset now)
    {
        IncomingWeightTicket? reading;
        try
        {
            reading = JsonSerializer.Deserialize<IncomingWeightTicket>(protection.CreateProtector(IncomingWeightPurpose).Unprotect(token));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            reading = null;
        }
        if (reading is null || reading.ReceiptId != receipt.SupplyRecordId || reading.InspectorId != me.UserId
            || reading.CrabNumber != receipt.AcceptedCount + receipt.RejectedCount + 1
            || now - reading.CapturedAt >= TimeSpan.FromMinutes(2))
            throw new BusinessRuleException("sourcing.weight_reading_invalid", "Số cân đã hết hạn hoặc thuộc con khác. Lấy lại số cân.");
        return reading;
    }
}
