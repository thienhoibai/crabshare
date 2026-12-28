using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed class BuyerReceiptRequest
{
    [Required] public ReceiptRequest Receipt { get; set; } = new();
    public bool RefuseTranche { get; set; }
}
public sealed class ShipmentReplyRequest
{
    public bool Agree { get; set; }
    /// <summary>Không đồng ý và huỷ luôn đợt giao: khách được hoàn cọc của đợt. Chỉ dùng khi trại trả lời số cân nhận hàng.</summary>
    public bool Cancel { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    [Required] public DateTimeOffset? SubmittedAt { get; set; }
}
public sealed record ShipmentReviewDto(string Stage, string Status, DateTimeOffset SubmittedAt, DateTimeOffset? ReplyAt,
    string? ReplyNote, decimal? ShortagePct, decimal SupportAmount, decimal RefundDeposit, BuyerReceiptRequest? Receipt, DispatchRequest? Dispatch,
    DateTimeOffset? ReplyDueAt = null, bool AutoReplied = false, bool RepliedByAdmin = false);
/// <summary>Yêu cầu trả cả chuyến vì lỗi của trại mà trại quá hạn trả lời, chờ Quản trị viên quyết.</summary>
public sealed record EscalatedReturnResponse(string ShipmentNo, string OrderNo, string BatchCode, string FarmName, string CustomerName, string CustomerPhone,
    string? Reason, int Crabs, decimal Kg, long DepositAmount, DateTimeOffset SubmittedAt);
public sealed class ReturnDecisionRequest
{
    /// <summary>Đúng là lỗi của trại: huỷ chuyến và hoàn cọc của đợt. Không: khách phải nhận hàng, hoặc bỏ và mất cọc.</summary>
    public bool Accept { get; set; }
    [Required, StringLength(300, MinimumLength = 3)] public string Decision { get; set; } = "";
}

public sealed partial class DeliveryService
{
    private static ShipmentReviewDto Describe(ShipmentAgreement a) => new(a.Stage, a.Status, a.SubmittedAt, a.ReplyAt,
        a.ReplyNote, a.ShortagePct, a.SupportAmount, a.RefundDeposit,
        a.Stage == "Receipt" ? JsonSerializer.Deserialize<BuyerReceiptRequest>(a.RequestJson) : null,
        a.Stage == "Dispatch" ? JsonSerializer.Deserialize<DispatchRequest>(a.RequestJson) : null,
        AutoReplied: a.Stage == "Receipt" && a.Status == "Agreed" && a.ReplyBy == null);

    private async Task<List<OrderedPortion>> PortionsAsync(long trancheId, CancellationToken ct) =>
        await (from t in db.DeliveryTrancheLines
               join l in db.SalesOrderLines on t.LineId equals l.SalesRecordId
               where t.TrancheId == trancheId
               select new OrderedPortion(l.SalesRecordId, t.QtyKg, t.QtyCrabs, l.PricePerKg, l.ConversionWeightG)).ToListAsync(ct);

    internal sealed record OrderedPortion(long LineId, decimal? Kg, int? Crabs, decimal Price, int ConversionG);
    internal sealed record Shortfall(decimal? Percent, decimal MissingValue, bool CanRefuse);
    // Mixed-unit tranches keep a separate denominator for each unit. Never add crabs to kg.
    internal static Shortfall Compare(IEnumerable<OrderedPortion> portions, IReadOnlyDictionary<long,(int Crabs,decimal Kg)> actual)
    {
        decimal totalKg = 0, missingKg = 0, totalCount = 0, missingCount = 0, value = 0;
        foreach (var p in portions)
        {
            var a = actual.GetValueOrDefault(p.LineId);
            if (p.Kg is decimal kg)
            {
                var missing = Math.Max(0, kg - a.Kg);
                totalKg += kg;
                missingKg += missing;
                value += missing * p.Price;
            }
            else if (p.Crabs is int count)
            {
                var missing = Math.Max(0, count - a.Crabs);
                totalCount += count;
                missingCount += missing;
                value += missing * p.ConversionG / 1000m * p.Price;
            }
        }
        var ratios = new List<decimal>();
        if (totalKg > 0) ratios.Add(missingKg / totalKg);
        if (totalCount > 0) ratios.Add(missingCount / totalCount);
        return new(ratios.Count == 1 ? ratios[0] * 100 : null, value,
            ratios.Count > 0 && ratios.All(x => x >= CancelShortageRatio));
    }

    public async Task<ShipmentResponse> SubmitBuyerReceiptAsync(string shipmentNo, BuyerReceiptRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        BatchService.Validate(req.Receipt);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (s, order, _) = await LoadShipmentAsync(shipmentNo, ct);
            if (order.CustomerId != me.UserId) throw new ForbiddenException("delivery.not_customer", "Chỉ khách của đơn ghi nhận hàng.");
            if (s.Status != "Dispatched") throw new ConflictException("delivery.closed", "Chuyến chưa xuất hoặc đã kết thúc.");
            var existing = await db.ShipmentAgreements.FindAsync([s.DeliveryRecordId, "Receipt"], ct);
            if (existing != null && existing.Status is not ("Disputed" or "ReturnDenied"))
                throw new ConflictException("delivery.review_exists", "Biên bản đã được gửi. Vui lòng tải lại.");
            if (await SalesLedger.AwaitingPayment(db).AnyAsync(a => a.ShipmentId == s.DeliveryRecordId, ct))
                throw new ConflictException("delivery.acceptance_closed", "Số cân đã chốt. Trả phần còn lại để nhận cua.");
            if (existing?.Status == "ReturnDenied" && req.RefuseTranche)
                throw new BusinessRuleException("delivery.return_denied", "Quản trị viên đã kết luận trại không có lỗi. Hãy nhập số cân để nhận hàng, hoặc từ chối nhận và mất cọc.");
            ValidateReceiptLines(s, req.Receipt);
            var portions = await PortionsAsync(s.TrancheId, ct);
            var dispatch = await db.ShipmentAgreements.FindAsync([s.DeliveryRecordId, "Dispatch"], ct);
            if (dispatch?.Status == "Agreed")
            {
                var baseline = JsonSerializer.Deserialize<DispatchRequest>(dispatch.RequestJson)!.Lines.ToDictionary(l => l.LineId);
                portions = portions.Select(p => p.Kg.HasValue
                    ? p with { Kg = Math.Min(p.Kg.Value, baseline[p.LineId].DispatchedKg) }
                    : p with { Crabs = Math.Min(p.Crabs!.Value, baseline[p.LineId].DispatchedCrabs) }).ToList();
            }
            // Từ chối cả đợt được hoàn cọc nên phải nói rõ trại sai chỗ nào; trại đồng ý thì hệ thống mới hoàn.
            if (req.RefuseTranche && string.IsNullOrWhiteSpace(req.Receipt.DiscrepancyReason))
                throw new BusinessRuleException("delivery.reason_required", "Ghi rõ lý do trả hàng để trại đối chiếu.");
            var shortage = Compare(portions, req.Receipt.Lines.ToDictionary(l => l.LineId, l => (l.AcceptedCrabs,l.AcceptedKg)));
            if (req.RefuseTranche && !shortage.CanRefuse)
                throw new BusinessRuleException("delivery.shortage_threshold", "Chỉ từ chối cả đợt do giao thiếu khi thiếu từ 25% lượng cam kết.");
            var row = existing ?? db.ShipmentAgreements.Add(new ShipmentAgreement { ShipmentId = s.DeliveryRecordId, Stage = "Receipt" }).Entity;
            // Khách đã cân được cua thì xe đã tới, dù trại quên bấm nút.
            s.ArrivedAt ??= clock.GetUtcNow();
            row.SubmittedBy = me.UserId;
            row.SubmittedAt = clock.GetUtcNow();
            row.Status = "Pending";
            row.RequestJson = JsonSerializer.Serialize(req);
            row.ShortagePct = shortage.Percent;
            row.ReplyBy = null;
            row.ReplyAt = null;
            row.ReplyNote = null;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", s.DeliveryRecordId, "buyer_receipt", null, req, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    private static List<string> NormalizeCodes(IEnumerable<string>? codes)
    {
        var list = (codes ?? []).Select(c => c?.Trim().ToUpperInvariant() ?? "").ToList();
        if (list.Any(string.IsNullOrEmpty) || list.Distinct().Count() != list.Count)
            throw new BusinessRuleException("delivery.duplicate_crab", "Mã cua phải có giá trị và không được lặp.");
        return list;
    }

    private static void ValidateReceiptLines(Shipment shipment, ReceiptRequest req)
    {
        if (!shipment.Lines.Select(l => l.LineId).Order().SequenceEqual(req.Lines.Select(l => l.LineId).Order()))
            throw new BusinessRuleException("delivery.receipt_lines", "Mỗi quy cách của chuyến phải có đúng một dòng cân.");
        var byId = shipment.Lines.ToDictionary(l => l.LineId);
        foreach (var v in req.Lines)
        {
            BatchService.Validate(v);
            if ((v.GrossKg.HasValue || v.TareKg.HasValue) &&
                (v.GrossKg == null || v.TareKg == null || v.GrossKg - v.TareKg != v.ReceivedKg))
                throw new BusinessRuleException("delivery.tare", "Kg tịnh phải bằng cân cả rổ trừ cân bì.");
            if (v.ReceivedKg > (byId[v.LineId].DispatchedKg ?? 0m))
                throw new BusinessRuleException("delivery.received_weight_exceeds_dispatch", "Khối lượng cua sau khi trừ bì vượt số kg trại đã xuất cho quy cách này. Hãy kiểm tra lại số cân.");
            if (v.ReceivedCrabs > byId[v.LineId].DispatchedCrabs || v.AcceptedCrabs > v.ReceivedCrabs ||
                v.AcceptedKg > v.ReceivedKg || (v.AcceptedKg > 0) != (v.AcceptedCrabs > 0) ||
                (v.ReceivedKg > 0) != (v.ReceivedCrabs > 0) || v.ReceivedKg != decimal.Round(v.ReceivedKg, 3) ||
                v.AcceptedKg != decimal.Round(v.AcceptedKg, 3))
                throw new BusinessRuleException("delivery.receipt_values", "Kiểm tra số con, khối lượng tịnh và phần chấp nhận của từng quy cách.");
        }
    }

    public async Task<ShipmentResponse> ReplyShortageAsync(string shipmentNo, ShipmentReplyRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (s, order, _) = await LoadShipmentAsync(shipmentNo, ct);
            if (order.CustomerId != me.UserId) throw new ForbiddenException("delivery.not_customer", "Chỉ người đặt đơn được chọn phương án.");
            if (s.Status != "Scheduled") throw new ConflictException("delivery.closed", "Chuyến đã xuất hoặc đã huỷ.");
            var review = await PendingReviewAsync(s, "Dispatch", req, ct);
            SetReply(review, req, req.Agree ? "Agreed" : "Cancelled");
            if (!req.Agree) await CancelShortShipmentAsync(s, order, review, ct);
            else await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", s.DeliveryRecordId, "buyer_shortage_reply", null, new { req.Agree }, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    private async Task CancelShortShipmentAsync(Shipment s, SalesOrder order, ShipmentAgreement review, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var portions = await PortionsAsync(s.TrancheId, ct);
        var trancheValue = portions.Sum(p => (p.Kg ?? (p.Crabs.GetValueOrDefault() * p.ConversionG / 1000m)) * p.Price);
        var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == s.TrancheId, ct);
        if (s.Status == "Scheduled")
        {
            var rows = await db.InventoryAllocations.Where(a => a.TrancheId == s.TrancheId && a.Status == "Active" && a.ReleasedAt == null).ToListAsync(ct);
            foreach (var a in rows) await allocations.ReleaseAsync(a, "Huỷ đợt do trại thiếu hàng trước xuất", ct);
        }
        s.Status = s.DispatchedAt == null ? "Cancelled" : "Refused";
        s.UpdatedAt = now;
        tranche.Status = "Cancelled";
        tranche.UpdatedAt = now;
        review.Status = "Cancelled";
        var old = await db.DeliveryAcceptances.SingleOrDefaultAsync(x => x.ShipmentId == s.DeliveryRecordId, ct);
        if (old is { Status: "Pending" }) { old.Status = "Refused"; old.UpdatedAt = now; }
        await ledger.RefundShortShipmentAsync(order, review, trancheValue, now, ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("shipment", s.DeliveryRecordId, "cancel_confirmed_shortage", null,
            new { review.Stage, review.ShortagePct, review.RefundDeposit }, ct);
        await ledger.FinalizeIfDoneAsync(order, now, ct);
    }

    public async Task<ShipmentResponse> ReplyReceiptAsync(string shipmentNo, ShipmentReplyRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (req.Agree)
            return await RecordReceiptAsync(shipmentNo, new ReceiptRequest(), ct, req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (s, order, batch) = await LoadShipmentAsync(shipmentNo, ct);
            await access.RequireOperatorAsync(batch, ct);
            var review = await PendingReviewAsync(s, "Receipt", req, ct);
            if (string.IsNullOrWhiteSpace(req.Note)) throw new BusinessRuleException("delivery.reply_note", req.Cancel ? "Ghi lý do huỷ đợt giao." : "Ghi rõ số liệu cần kiểm tra.");
            SetReply(review, req, req.Cancel ? "Cancelled" : "Disputed");
            // Trại không chấp nhận số cân và mang cua về: không phải lỗi khách nên hoàn cọc của đợt.
            if (req.Cancel) await CancelShortShipmentAsync(s, order, review, ct);
            else await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", s.DeliveryRecordId, req.Cancel ? "farm_cancel_receipt" : "dispute_receipt", null, req, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    private Task EscalateReturnAsync(string shipmentNo, DateTimeOffset submittedAt, CancellationToken ct) =>
        db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (s, _, _) = await LoadShipmentAsync(shipmentNo, ct);
            var review = await PendingReviewAsync(s, "Receipt", new ShipmentReplyRequest { SubmittedAt = submittedAt }, ct);
            review.Status = "Escalated";
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", s.DeliveryRecordId, "escalate_return", new { status = "Pending" }, new { review.Status }, ct);
        }, ct, IsolationLevel.Serializable);

    public async Task<IReadOnlyList<EscalatedReturnResponse>> EscalatedReturnsAsync(CancellationToken ct)
    {
        var rows = await (from r in db.ShipmentAgreements.AsNoTracking()
                          join s in db.Shipments on r.ShipmentId equals s.DeliveryRecordId
                          join o in db.SalesOrders on s.OrderId equals o.OrderId
                          where r.Stage == "Receipt" && r.Status == "Escalated"
                          orderby r.SubmittedAt
                          select new { s.ShipmentNo, o.OrderNo, o.Batch.BatchCode, o.Batch.Operator.LegalName, o.RecipientName, o.RecipientPhone, r.RequestJson, r.SubmittedAt, o.DepositAmount,
                              Crabs = s.Lines.Sum(l => l.DispatchedCrabs ?? 0), Kg = s.Lines.Sum(l => l.DispatchedKg ?? 0) }).ToListAsync(ct);
        return rows.Select(x => new EscalatedReturnResponse(x.ShipmentNo, x.OrderNo, x.BatchCode, x.LegalName, x.RecipientName ?? "", x.RecipientPhone ?? "",
            JsonSerializer.Deserialize<BuyerReceiptRequest>(x.RequestJson)!.Receipt.DiscrepancyReason, x.Crabs, x.Kg, (long)x.DepositAmount, x.SubmittedAt)).ToList();
    }

    /// <summary>Quản trị viên quyết thay trại (chốt 23/12/2026): chấp nhận thì hoàn cọc như khi trại đồng ý; không thì khách nhập số cân để nhận hàng.</summary>
    public async Task<ShipmentResponse> DecideReturnAsync(string shipmentNo, ReturnDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (s, order, _) = await LoadShipmentAsync(shipmentNo, ct);
            var review = await db.ShipmentAgreements.FindAsync([s.DeliveryRecordId, "Receipt"], ct);
            if (review is not { Status: "Escalated" })
                throw new ConflictException("delivery.return_not_escalated", "Yêu cầu trả hàng này không còn chờ quyết định. Vui lòng tải lại.");
            SetReply(review, new ShipmentReplyRequest { Agree = req.Accept, Note = req.Decision }, req.Accept ? "Cancelled" : "ReturnDenied");
            if (req.Accept) await CancelShortShipmentAsync(s, order, review, ct);
            else await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shipment", s.DeliveryRecordId, "admin_decide_return", new { status = "Escalated" }, new { review.Status, review.ReplyNote, review.RefundDeposit }, ct);
        }, ct, IsolationLevel.Serializable);
        return await ShipmentAsync(shipmentNo, ct);
    }

    private async Task<ShipmentAgreement> PendingReviewAsync(Shipment s, string stage, ShipmentReplyRequest req, CancellationToken ct)
    {
        var item = await db.ShipmentAgreements.FindAsync([s.DeliveryRecordId, stage], ct);
        if (item?.Status != "Pending" || item.SubmittedAt != req.SubmittedAt)
            throw new ConflictException("delivery.stale_review", "Biên bản đã thay đổi. Vui lòng tải lại trước khi phản hồi.");
        return item;
    }
    private void SetReply(ShipmentAgreement review, ShipmentReplyRequest req, string status, bool auto = false)
    {
        review.Status = status;
        review.ReplyAt = clock.GetUtcNow();
        review.ReplyBy = auto ? null : me.UserId;
        review.ReplyNote = req.Note?.Trim();
    }
}
