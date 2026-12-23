using ClosedXML.Excel;
using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Common.Errors;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed record WeighedCrab(string CrabCode, long LineId, string? Size, string? Grade, decimal? WeightG,
    DateTimeOffset? MeasuredAt, string Source);
public sealed record ReweighResult(string CrabCode, decimal NetG, DateTimeOffset MeasuredAt, string Source);
public sealed class ReweighRequest
{
    [Required, StringLength(30)] public string CrabCode { get; set; } = "";
    [Range(typeof(decimal),"0.1","5000")] public decimal NetG { get; set; }
    [Required, StringLength(100)] public string Source { get; set; } = "";
    public Guid RequestId { get; set; }
}
public sealed record ShipmentWeightReport(string ShipmentNo, string OrderNo, DateTimeOffset? DispatchedAt,
    DateTimeOffset? ReceiptAt, IReadOnlyList<ShipmentLineResponse> Lines, IReadOnlyList<WeighedCrab> Crabs, IReadOnlyList<ReweighResult> Reweighs)
{
    public byte[] Export()
    {
        using var book = new XLWorkbook();
        var summary = book.AddWorksheet("Giao nhận");
        summary.Cell(1, 1).Value = $"Phiếu cân chuyến {ShipmentNo} · Đơn {OrderNo}";
        summary.Cell(2, 1).Value = $"Xuất {LocalTime(DispatchedAt)} · Ghi nhận {LocalTime(ReceiptAt)} (giờ Việt Nam)";
        string[] headings = ["Quy cách", "Xuất (kg)", "Nhận (kg)", "Nhận − xuất (kg)", "Tỷ lệ lệch", "Chấp nhận (kg)"];
        for (int i = 0; i < headings.Length; i++) summary.Cell(4, i + 1).Value = headings[i];
        var row = 5;
        foreach (var l in Lines)
        {
            summary.Cell(row, 1).Value = l.SpecCode;
            if (l.DispatchedKg is decimal sent) summary.Cell(row, 2).Value = sent;
            if (l.ReceivedKg is decimal received) summary.Cell(row, 3).Value = received;
            if (l.TransportLossKg is decimal loss)
            {
                summary.Cell(row, 4).Value = -loss;
                if (l.DispatchedKg > 0) summary.Cell(row, 5).Value = Math.Abs(loss) / l.DispatchedKg.Value;
            }
            if (l.AcceptedKg is decimal accepted) summary.Cell(row, 6).Value = accepted;
            row++;
        }
        summary.Column(5).Style.NumberFormat.Format = "0.00%";
        var crabs = book.AddWorksheet("Cân phân hạng");
        string[] columns = ["Mã cua", "Size QC", "Hạng QC", "Giờ cân (VN)", "Nguồn cân", "Khối lượng (g)"];
        for (int i = 0; i < columns.Length; i++) crabs.Cell(1, i + 1).Value = columns[i];
        row = 2;
        foreach (var c in Crabs)
        {
            crabs.Cell(row, 1).Value = c.CrabCode;
            crabs.Cell(row, 2).Value = c.Size;
            crabs.Cell(row, 3).Value = c.Grade;
            crabs.Cell(row, 4).Value = LocalTime(c.MeasuredAt);
            crabs.Cell(row, 5).Value = c.Source == "Station" ? "Trạm cân" : "Cân thủ công";
            if (c.WeightG is decimal grams) crabs.Cell(row, 6).Value = grams;
            row++;
        }
        crabs.Cell(row, 1).Value = "Tổng khối lượng đã ghi (g)";
        crabs.Cell(row, 6).Value = Crabs.Sum(c => c.WeightG ?? 0);
        foreach (var (sheet, header) in new[] { (summary, 4), (crabs, 1) })
        {
            var band = sheet.Range(header, 1, header, 6);
            band.Style.Font.Bold = true;
            band.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF0DF");
            sheet.Columns(1, 6).Width = 24;
            sheet.SheetView.FreezeRows(header);
        }
        if (Reweighs.Count > 0)
        {
            var sheet = book.AddWorksheet("Cân lại");
            sheet.Cell(1,1).Value = "Mã cua";
            sheet.Cell(1,2).Value = "Giờ ghi (VN)";
            sheet.Cell(1,3).Value = "Cân tịnh (g)";
            sheet.Cell(1,4).Value = "Nguồn";
            row = 2;
            foreach (var v in Reweighs)
            {
                sheet.Cell(row,1).Value = v.CrabCode;
                sheet.Cell(row,2).Value = LocalTime(v.MeasuredAt);
                sheet.Cell(row,3).Value = v.NetG;
                sheet.Cell(row,4).Value = v.Source;
                row++;
            }
            sheet.Columns(1,4).Width = 24;
            sheet.SheetView.FreezeRows(1);
        }
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static string LocalTime(DateTimeOffset? value) =>
        value?.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm") ?? "Chưa ghi nhận";
}

public sealed partial class DeliveryService
{
    public async Task ReweighAsync(string shipmentNo, ReweighRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (req.RequestId == Guid.Empty || req.NetG != decimal.Round(req.NetG, 1) || string.IsNullOrWhiteSpace(req.Source))
            throw new BusinessRuleException("delivery.reweigh_invalid", "Ghi nguồn cân và số gam tịnh đến một chữ số thập phân.");
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (s, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
            if (order.CustomerId != me.UserId) await access.RequireOperatorAsync(batch, ct);
            if (await db.ShipmentReweighs.AnyAsync(r => r.ShipmentId == s.DeliveryRecordId && r.ActorId == me.UserId && r.RequestId == req.RequestId, ct)) return;
            if (s.Status != "Dispatched" || await SalesLedger.AwaitingPayment(db).AnyAsync(a => a.ShipmentId == s.DeliveryRecordId, ct))
                throw new ConflictException("delivery.closed", "Chỉ cân lại khi đợt đang giao nhận và chưa chốt số cân.");
            var crab = await (from a in db.InventoryAllocations join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                              where a.TrancheId == s.TrancheId && a.Status == "Shipped" && c.CrabCode == req.CrabCode.Trim()
                              select c.CrabUnitId).SingleOrDefaultAsync(ct);
            if (crab == 0) throw new BusinessRuleException("delivery.wrong_crab", "Mã cua chưa được xuất trong chuyến này.");
            db.ShipmentReweighs.Add(new ShipmentReweigh { ShipmentId = s.DeliveryRecordId, CrabUnitId = crab, ActorId = me.UserId,
                MeasuredAt = clock.GetUtcNow(), Source = req.Source.Trim(), NetG = req.NetG, RequestId = req.RequestId });
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", s.DeliveryRecordId, "reweigh", null, req, ct);
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<ShipmentWeightReport> WeightReportAsync(string shipmentNo, CancellationToken ct)
    {
        var shipment = await ShipmentAsync(shipmentNo, ct); // Verifies the current user's access to this order.
        if (shipment.DispatchedAt is null)
            throw new BusinessRuleException("delivery.not_dispatched", "Phiếu cân có sau khi xuất hàng.");
        var crabs = await (from a in db.InventoryAllocations.AsNoTracking()
                           join s in db.Shipments on a.TrancheId equals (long?)s.TrancheId
                           join crab in db.CrabUnits on a.CrabUnitId equals crab.CrabUnitId
                           join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
                           join m in db.MeasurementSessions on d.MeasurementSessionId equals m.MeasurementRecordId
                           where s.ShipmentNo == shipmentNo && a.AllocatedAt <= s.DispatchedAt &&
                               (a.ReleasedAt == null || a.ReleasedAt >= s.DispatchedAt) && a.LineId != null &&
                               (a.Status == "Shipped" || a.Status == "Delivered" || a.Status == "Returned" || a.Status == "Released")
                           orderby a.LineId, crab.CrabCode
                           select new WeighedCrab(crab.CrabCode, a.LineId.GetValueOrDefault(), d.FinalSize, d.FinalGrade, d.WeightG,
                               m.CapturedAt ?? m.ReceivedAt, m.Procedure)).ToListAsync(ct);
        var reweighs = await (from r in db.ShipmentReweighs.AsNoTracking()
                              join s in db.Shipments on r.ShipmentId equals s.DeliveryRecordId
                              join c in db.CrabUnits on r.CrabUnitId equals c.CrabUnitId
                              where s.ShipmentNo == shipmentNo orderby r.MeasuredAt, r.Id
                              select new ReweighResult(c.CrabCode, r.NetG, r.MeasuredAt, r.Source)).ToListAsync(ct);
        return new ShipmentWeightReport(shipmentNo, shipment.OrderNo, shipment.DispatchedAt, shipment.Acceptance?.OperatorRecordedAt,
            shipment.Lines, crabs, reweighs);
    }
}
