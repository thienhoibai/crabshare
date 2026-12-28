using CrabShare.Api.Features.Batches;
using System.Globalization;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Notifications;

/// <summary>Sự kiện do một bên bấm nút và bên khác cần biết hoặc phải làm tiếp.</summary>
public enum Notice
{
    OperatorSubmitted, BatchSubmitted, TrancheRequested, EvidenceExplained,
    ClaimCreated, ClaimCustomerReplied, OrderCancelled, TrancheCancelled,
    ScheduleReplied, ScheduleConfirmed, LateTrancheCancelled, TrancheCancelDecided, DispatchShortage, ShipmentArrived, ShortageReplied, BuyerReceipt, BuyerReceiptReplied, ReturnDecided, AcceptanceConfirmed, AcceptanceRefused, HandoverExtended, OfftakeShortageAnswered,
    SettlementFeedback, SettlementAnswered, SettlementApproved,
    SupplierPaymentReported, SupplierPayableRequested, SupplierPaymentReviewed, SupplierReportReviewed, SupplierAdjustmentReviewed, IntakeExceptionReviewed,
    SupplierAccountDeclared, SupplierAccountReviewed,
}

/// <summary>
/// Đặt trên endpoint: thao tác thành công thì báo cho bên liên quan. <c>key</c> là tên tham số đường dẫn chứa mã đối tượng.
/// Chạy sau khi nghiệp vụ đã lưu xong; báo lỗi không ảnh hưởng kết quả thao tác.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NotifiesAttribute(Notice notice, string? key = null) : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var done = await next();
        if (done.Exception is not null && !done.ExceptionHandled) return;
        var id = key is null ? "" : Convert.ToString(context.ActionArguments.TryGetValue(key, out var value) ? value : null, CultureInfo.InvariantCulture) ?? "";
        await context.HttpContext.RequestServices.GetRequiredService<WorkflowNotices>().SendAsync(notice, id, CancellationToken.None);
    }
}

/// <summary>
/// Nội dung và người nhận của từng sự kiện. Quy ước để không bị ngập thông báo:
/// - Bên nhận phải làm tiếp trong hạn, hoặc liên quan tiền: báo web và gửi email.
/// - Chỉ để biết: báo web, không gửi email.
/// - Người vừa bấm nút không nhận thông báo về việc của chính mình.
/// </summary>
public sealed class WorkflowNotices(AppDbContext db, InboxWriter inbox, IEmailSender email, IOptions<EmailOptions> options, ICurrentUser me,
    TimeProvider clock, PlatformParameters parameters, ILogger<WorkflowNotices> log)
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public async Task SendAsync(Notice notice, string id, CancellationToken ct)
    {
        try { await DispatchAsync(notice, id, ct); }
        catch (Exception ex) { log.LogWarning(ex, "Không gửi được thông báo {Notice} {Id}", notice, id); }
    }

    private async Task DispatchAsync(Notice notice, string id, CancellationToken ct)
    {
        switch (notice)
        {
            case Notice.OperatorSubmitted:
            {
                var o = await db.OperatorMembers.AsNoTracking().Where(m => m.UserId == me.UserId && m.Operator.Status == "Submitted")
                    .Select(m => new { m.OperatorId, m.Operator.LegalName, m.Operator.SubmittedAt }).FirstOrDefaultAsync(ct);
                if (o is null) return;
                await SendAsync(await AdminsAsync(ct), new("Hồ sơ hộ nuôi", "Có hồ sơ hộ nuôi chờ duyệt", $"{o.LegalName} vừa gửi hồ sơ. Kiểm tra giấy tờ rồi duyệt hoặc yêu cầu sửa.",
                    $"/admin/operators/{o.OperatorId}", EmailTone.Warning, Key("operator-submit", o.OperatorId, o.SubmittedAt)), mail: true, ct);
                return;
            }
            case Notice.BatchSubmitted:
            {
                var b = await db.Batches.AsNoTracking().Where(x => x.BatchCode == id && x.Status == "PendingApproval")
                    .Select(x => new { x.BatchId, x.Title, x.UpdatedAt, x.Operator.LegalName }).FirstOrDefaultAsync(ct);
                if (b is null) return;
                await SendAsync(await AdminsAsync(ct), new("Duyệt Lô", $"Lô \"{b.Title}\" chờ duyệt", $"{b.LegalName} vừa gửi Lô {id}. Kiểm tra điều khoản và chi phí rồi duyệt.",
                    $"/admin/batches/{Uri.EscapeDataString(id)}", EmailTone.Warning, Key("batch-submit", b.BatchId, b.UpdatedAt)), mail: true, ct);
                return;
            }
            case Notice.SupplierAccountDeclared:
            {
                // Lô đang soạn thì Admin xác minh lúc duyệt Lô; chỉ báo khi hộ nuôi đổi tài khoản sau khi đã gửi duyệt.
                var a = await (from b in db.Batches.AsNoTracking()
                               join p in db.PayoutAccounts on b.SupplierPartyId equals p.OwnerPartyId
                               where b.BatchCode == id && b.Status != "Draft" && b.Status != "NeedsRevision" && p.Status == "Locked" && p.NameMatchStatus == "Pending"
                               select new { p.UserRecordId, p.UpdatedAt, b.SupplierPartyId }).FirstOrDefaultAsync(ct);
                if (a is null) return;
                await SendAsync(await AdminsAsync(ct), new("Nhà cung cấp", "Có tài khoản nhà cung cấp chờ xác minh", $"Hộ nuôi của Lô {id} vừa khai tài khoản mới. Xác minh xong mới trả được tiền cua.",
                    $"/admin/parties/{a.SupplierPartyId}", EmailTone.Warning, Key("supplier-account", a.UserRecordId, a.UpdatedAt)), mail: true, ct);
                return;
            }
            case Notice.SupplierAccountReviewed:
            {
                var party = long.Parse(id, CultureInfo.InvariantCulture);
                var a = await db.PayoutAccounts.AsNoTracking().Where(x => x.OwnerPartyId == party && x.Status != "Closed").OrderByDescending(x => x.UpdatedAt)
                    .Select(x => new { x.UserRecordId, x.Status, x.ReviewNote, x.UpdatedAt }).FirstOrDefaultAsync(ct);
                if (a is null) return;
                var ok = a.Status == "Active";
                foreach (var b in await db.Batches.AsNoTracking().Where(b => b.SupplierPartyId == party && b.SeedPayoutMode == SeedPayoutModes.Direct
                             && (b.Status == "Draft" || b.Status == "PendingApproval" || b.Status == "NeedsRevision" || b.Status == "Funding" || b.Status == "Sourcing"))
                             .Select(b => new { b.BatchCode, b.Title, b.OperatorId }).ToListAsync(ct))
                    await SendAsync(await OwnerAsync(b.OperatorId, ct), new("Nhà cung cấp", ok ? $"Tài khoản nhà cung cấp của Lô \"{b.Title}\" đã được xác minh" : $"Tài khoản nhà cung cấp của Lô \"{b.Title}\" bị từ chối",
                        ok ? "QC nhận cua xong, tiền cua sẽ chuyển thẳng vào tài khoản này." : $"Lý do: {a.ReviewNote}. Khai lại tài khoản đúng của nhà cung cấp.",
                        $"/operator/batches/{Uri.EscapeDataString(b.BatchCode)}", ok ? EmailTone.Success : EmailTone.Danger, Key($"supplier-account-reviewed:{b.BatchCode}", a.UserRecordId, a.UpdatedAt)), mail: !ok, ct);
                return;
            }
            case Notice.TrancheRequested:
            {
                var t = await db.DisbursementTranches.AsNoTracking().Where(x => x.Batch.BatchCode == id && x.Status == "Requested")
                    .Include(x => x.Batch).OrderByDescending(x => x.UpdatedAt).FirstOrDefaultAsync(ct);
                if (t is null) return;
                var again = t.ExplanationSubmittedAt is not null;
                await SendAsync(await AdminsAsync(ct), new("Giải ngân", again ? $"Lô {id} đã gửi giải trình giải ngân" : $"Lô {id} xin giải ngân đợt {t.TrancheNo}",
                    $"Đợt {t.TrancheNo}, số tiền {Vnd(await DirectSupplierPay.OperatorAmountAsync(db, t.Batch, t, ct))}. Kiểm tra điều kiện mốc rồi duyệt, yêu cầu giải trình hoặc dừng chi.",
                    "/admin/tranches", EmailTone.Warning, Key("tranche-request", t.PaymentRecordId, t.UpdatedAt)), mail: true, ct);
                return;
            }
            case Notice.EvidenceExplained:
            {
                var key = long.Parse(id, CultureInfo.InvariantCulture);
                var e = await db.Evidences.AsNoTracking().Where(x => x.EvidenceRecordId == key).Select(x => new { x.Batch.BatchCode, x.ExplainedAt }).FirstOrDefaultAsync(ct);
                if (e is null) return;
                await SendAsync(await AdminsAsync(ct), new("Giải trình", $"Lô {e.BatchCode} đã giải trình bằng chứng", "Người nuôi vừa trả lời phần cần giải trình. Mở bằng chứng để thẩm định lại.",
                    $"/admin/evidence/{key}", EmailTone.Brand, Key("evidence-explained", key, e.ExplainedAt)), mail: false, ct);
                return;
            }
            case Notice.ClaimCreated:
            {
                // Khoá là mã đơn; lấy khiếu nại mới nhất của đơn.
                var c = await ClaimAsync(q => q.Where(x => db.SalesOrders.Any(o => o.OrderId == x.OrderId && o.OrderNo == id)), ct);
                if (c is null) return;
                await SendAsync(await OwnerAsync(c.OperatorId, ct), new("Khiếu nại", $"Khách khiếu nại đơn {c.OrderNo}",
                    $"Lý do: {c.Description}. Trả lời trước {Time(c.DueAt)}, quá hạn thì Quản trị viên xử lý.", "/operator/claims", EmailTone.Danger, $"claim-new:{c.ClaimNo}"), mail: true, ct);
                return;
            }
            case Notice.ClaimCustomerReplied:
            {
                var c = await ClaimAsync(q => q.Where(x => x.ClaimNo == id), ct);
                if (c is null) return;
                if (c.Status == "Escalated")
                    await SendAsync(await AdminsAsync(ct), new("Khiếu nại", $"Khiếu nại đơn {c.OrderNo} cần Quản trị viên quyết định",
                        "Khách không đồng ý cách xử lý của người nuôi.", $"/admin/claims/{Uri.EscapeDataString(id)}", EmailTone.Danger, $"claim-escalated:{id}"), mail: true, ct);
                await SendAsync(await OwnerAsync(c.OperatorId, ct), new("Khiếu nại", c.Status == "Escalated" ? $"Khách không đồng ý, khiếu nại đơn {c.OrderNo} chuyển Quản trị viên" : $"Khách đồng ý cách xử lý khiếu nại đơn {c.OrderNo}",
                    c.Status == "Escalated" ? "Chờ quyết định cuối của Quản trị viên." : "Khiếu nại đã chốt theo phương án của bạn.", "/operator/claims", EmailTone.Brand, $"claim-replied:{id}"), mail: false, ct);
                return;
            }
            case Notice.OrderCancelled:
            {
                var o = await OrderAsync(id, ct);
                if (o is null || o.Status == "Forfeited" || o.DepositPaidAt is null) return; // mất cọc báo riêng; đơn chưa cọc thì trại chưa phải làm gì
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Đơn hàng", $"Khách huỷ đơn {id}", $"Đơn thuộc Lô {o.BatchCode}. Cua đã giữ cho đơn này được trả về để bán tiếp.",
                    $"/operator/batches/{Uri.EscapeDataString(o.BatchCode)}/deliveries", EmailTone.Warning, $"order-cancel:{id}"), mail: false, ct);
                return;
            }
            case Notice.TrancheCancelled or Notice.ScheduleReplied or Notice.ScheduleConfirmed or Notice.LateTrancheCancelled or Notice.TrancheCancelDecided:
            {
                var key = long.Parse(id, CultureInfo.InvariantCulture);
                var t = await db.DeliveryTranches.AsNoTracking().Where(x => x.DeliveryRecordId == key)
                    .Join(db.SalesOrders, x => x.OrderId, o => o.OrderId, (x, o) => new { x.Seq, x.Status, x.PromisedAt, x.UpdatedAt, x.ScheduleRefund, x.CancelRequestedAt, x.CancelRequestReason, o.OrderNo, o.CustomerId, o.Batch.OperatorId })
                    .FirstOrDefaultAsync(ct);
                if (t is null) return;
                var refund = t.ScheduleRefund is > 0 ? $" Tiền cọc hoàn lại: {Vnd(t.ScheduleRefund.Value)}." : "";
                if (notice == Notice.TrancheCancelled && t.Status != "Cancelled")
                {
                    if (t.CancelRequestedAt is null) return;
                    await SendAsync(await AdminsAsync(ct), new("Giao hàng", $"Trại xin huỷ đợt {t.Seq} đơn {t.OrderNo} khi còn đủ cua", $"Lý do của trại: {t.CancelRequestReason}. Duyệt thì khách được hoàn cọc của đợt.",
                        "/admin/claims", EmailTone.Warning, Key("tranche-cancel-request", key, t.CancelRequestedAt)), mail: true, ct);
                    return;
                }
                if (notice == Notice.TrancheCancelDecided)
                {
                    var approved = t.Status == "Cancelled";
                    await SendAsync(await OwnerAsync(t.OperatorId, ct), new("Giao hàng", approved ? $"Quản trị viên đã duyệt huỷ đợt {t.Seq} đơn {t.OrderNo}" : $"Quản trị viên không duyệt huỷ đợt {t.Seq} đơn {t.OrderNo}",
                        approved ? "Cua của đợt được trả về để bán tiếp." : $"{t.CancelRequestReason?.TrimEnd('.')}. Giao đúng giờ đã hẹn hoặc đề nghị khách giờ mới.", "/operator/deliveries",
                        approved ? EmailTone.Success : EmailTone.Danger, Key("tranche-cancel-decided", key, t.UpdatedAt)), mail: true, ct);
                    if (approved)
                        await SendAsync([t.CustomerId], new("Giao hàng", $"Trại huỷ đợt giao {t.Seq} của đơn {t.OrderNo}", $"Quản trị viên đã duyệt.{refund}",
                            $"/customer/orders/{t.OrderNo}", EmailTone.Danger, $"tranche-cancel:{key}"), mail: true, ct);
                    return;
                }
                if (notice == Notice.ScheduleConfirmed)
                {
                    await SendAsync([t.CustomerId], new("Giao hàng", $"Trại chốt giờ giao đợt {t.Seq} đơn {t.OrderNo}", $"Lô đã phân hạng xong. Trại giao lúc {Time(t.PromisedAt)} như đã hẹn.",
                        $"/customer/orders/{t.OrderNo}", EmailTone.Success, $"schedule-confirmed:{key}"), mail: true, ct);
                    return;
                }
                if (notice == Notice.LateTrancheCancelled)
                {
                    await SendAsync(await OwnerAsync(t.OperatorId, ct), new("Giao hàng", $"Khách huỷ đợt {t.Seq} đơn {t.OrderNo} vì trại trễ hẹn", $"Khách được hoàn đủ cọc của đợt.{refund} Cua đã lên xe thì mang về rồi xác nhận từng con.",
                        "/operator/deliveries", EmailTone.Danger, $"late-cancel:{key}"), mail: true, ct);
                    return;
                }
                if (notice == Notice.TrancheCancelled)
                    await SendAsync([t.CustomerId], new("Giao hàng", $"Trại huỷ đợt giao {t.Seq} của đơn {t.OrderNo}", $"Trại không đủ cua cho đợt này.{refund}",
                        $"/customer/orders/{t.OrderNo}", EmailTone.Danger, $"tranche-cancel:{key}"), mail: true, ct);
                else if (t.Status == "Cancelled")
                    await SendAsync(await OwnerAsync(t.OperatorId, ct), new("Giao hàng", $"Khách không nhận giờ mới, đợt {t.Seq} đơn {t.OrderNo} đã huỷ",
                        $"Cua của đợt này được trả về để bán tiếp.{(t.ScheduleRefund is > 0 ? $" Khách được hoàn {Vnd(t.ScheduleRefund.Value)}." : "")}", "/operator/deliveries", EmailTone.Danger, $"schedule-refused:{key}"), mail: true, ct);
                else
                    await SendAsync(await OwnerAsync(t.OperatorId, ct), new("Giao hàng", $"Khách đã trả lời giờ giao đơn {t.OrderNo}",
                        $"Đợt {t.Seq} hẹn giao lúc {Time(t.PromisedAt)}. Lập chuyến hoặc xuất hàng theo giờ này.", "/operator/deliveries", EmailTone.Success, Key("schedule-replied", key, t.UpdatedAt)), mail: false, ct);
                return;
            }
            case Notice.DispatchShortage or Notice.ShipmentArrived or Notice.ShortageReplied or Notice.BuyerReceipt or Notice.BuyerReceiptReplied or Notice.ReturnDecided or Notice.AcceptanceConfirmed or Notice.AcceptanceRefused or Notice.HandoverExtended:
                await ShipmentAsync(notice, id, ct);
                return;
            case Notice.OfftakeShortageAnswered:
            {
                var o = await OrderAsync(id, ct);
                var s = await db.ShortageResponses.AsNoTracking().Where(x => db.SalesOrders.Any(q => q.OrderId == x.OrderId && q.OrderNo == id) && x.RespondedAt != null)
                    .OrderByDescending(x => x.RespondedAt).Select(x => new { x.ShortageId, x.Status, x.AllocatedCrabs }).FirstOrDefaultAsync(ct);
                if (o is null || s is null) return;
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Đơn bao tiêu", $"Nhà đầu tư đã trả lời về phần cua thiếu, đơn {id}",
                    s.Status.StartsWith("Accept") ? $"Nhà đầu tư nhận {s.AllocatedCrabs} con đang có." : "Mở đơn để xem lựa chọn của nhà đầu tư.",
                    $"/operator/batches/{Uri.EscapeDataString(o.BatchCode)}/deliveries", EmailTone.Brand, $"shortage-answer:{s.ShortageId}"), mail: false, ct);
                return;
            }
            case Notice.SettlementFeedback or Notice.SettlementAnswered or Notice.SettlementApproved:
                await SettlementAsync(notice, long.Parse(id, CultureInfo.InvariantCulture), ct);
                return;
            default:
                await SupplierAsync(notice, id, ct);
                return;
        }
    }

    /// <summary>Trại vừa trễ hẹn, và cua khách không nhận mà trại quá hạn xác nhận. Khoá sự kiện giữ mỗi việc chỉ báo một lần.</summary>
    private async Task LateDeliverySweepAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var open = await (from t in db.DeliveryTranches.AsNoTracking()
                          join o in db.SalesOrders on t.OrderId equals o.OrderId
                          where t.PromisedAt < now && t.PromisedAt > now.AddDays(-30) && (t.Status == "Planned" || t.Status == "Allocated" || t.Status == "Dispatched")
                                && (o.Status == "Confirmed" || o.Status == "Delivering")
                          select new { t.DeliveryRecordId, t.Seq, t.PromisedAt, o.OrderId, o.OrderNo, o.CustomerId, o.Batch.OperatorId }).ToListAsync(ct);
        var late = await DeliveryLateness.ForOrdersAsync(db, parameters, open.Select(x => x.OrderId).Distinct().ToList(), now, ct);
        foreach (var x in open.Where(x => late.TryGetValue(x.DeliveryRecordId, out var s) && s.CanCancel))
        {
            var key = Key("delivery-late", x.DeliveryRecordId, x.PromisedAt);
            await SendAsync([x.CustomerId], new("Giao hàng", $"Trại trễ hẹn đợt {x.Seq} đơn {x.OrderNo}", "Bạn có thể chờ thêm, hoặc huỷ đợt này và nhận lại đủ cọc của đợt.",
                $"/customer/orders/{x.OrderNo}", EmailTone.Warning, key), mail: true, ct);
            await SendAsync(await OwnerAsync(x.OperatorId, ct), new("Giao hàng", $"Bạn đã trễ hẹn đợt {x.Seq} đơn {x.OrderNo}", "Khách được huỷ và nhận lại đủ cọc. Tới nơi thì chụp ảnh báo đã tới, chưa đi được thì đề nghị giờ mới ngay.",
                "/operator/deliveries", EmailTone.Danger, key), mail: true, ct);
        }
        // Nhà đầu tư không trả lời giờ chốt lại sau phân hạng: hệ thống đã theo giờ của trại.
        foreach (var x in await (from t in db.DeliveryTranches.AsNoTracking()
                                 join o in db.SalesOrders on t.OrderId equals o.OrderId
                                 where t.ScheduleReplyDueAt != null && t.ProposedAt == null && t.ScheduleConfirmedAt > now.AddDays(-1) && t.Status != "Cancelled"
                                 select new { t.DeliveryRecordId, t.Seq, t.PromisedAt, o.OrderNo, o.CustomerId, o.Batch.OperatorId }).ToListAsync(ct))
        {
            var key = $"schedule-auto:{x.DeliveryRecordId}";
            await SendAsync([x.CustomerId], new("Giao hàng", $"Giờ nhận đợt {x.Seq} đơn {x.OrderNo} đã chốt: {Time(x.PromisedAt)}", "Bạn không trả lời đúng hạn nên hệ thống lấy theo giờ trại đề nghị.",
                $"/customer/orders/{x.OrderNo}", EmailTone.Brand, key), mail: true, ct);
            await SendAsync(await OwnerAsync(x.OperatorId, ct), new("Giao hàng", $"Giờ giao đợt {x.Seq} đơn {x.OrderNo} đã chốt: {Time(x.PromisedAt)}", "Nhà đầu tư không trả lời đúng hạn nên tính theo giờ bạn đề nghị. Lập chuyến theo giờ này.",
                "/operator/deliveries", EmailTone.Success, key), mail: true, ct);
        }
        var before = now.AddHours(-(double)await parameters.GetOrDefaultAsync(ParamKeys.CrabReturnConfirmHours, 12m, now, ct));
        foreach (var x in await (from s in db.Shipments.AsNoTracking()
                                 join o in db.SalesOrders on s.OrderId equals o.OrderId
                                 where (s.Status == "Refused" || s.Status == "Accepted") && s.UpdatedAt < before
                                       && db.InventoryAllocations.Any(a => a.TrancheId == s.TrancheId && a.Status == "Shipped" && a.ReleasedAt == null)
                                 select new { s.ShipmentNo, o.OrderNo, o.Batch.OperatorId }).ToListAsync(ct))
        {
            await SendAsync(await AdminsAsync(ct), new("Giao hàng", $"Đơn {x.OrderNo}: trại chưa xác nhận cua về", "Cua khách không nhận đã quá hạn xác nhận. Hỏi trại rồi chốt từng con để Lô quyết toán được.",
                "/admin/claims", EmailTone.Danger, $"crab-return-overdue:{x.ShipmentNo}"), mail: true, ct);
            await SendAsync(await OwnerAsync(x.OperatorId, ct), new("Giao hàng", $"Đơn {x.OrderNo}: quá hạn xác nhận cua về trại", "Mở chuyến và ghi kết quả từng con. Chưa xác nhận thì cua chưa bán lại được.",
                $"/operator/deliveries/{Uri.EscapeDataString(x.ShipmentNo)}", EmailTone.Warning, $"crab-return-overdue:{x.ShipmentNo}"), mail: true, ct);
        }
    }

    private async Task ShipmentAsync(Notice notice, string no, CancellationToken ct)
    {
        var s = await db.Shipments.AsNoTracking().Where(x => x.ShipmentNo == no)
            .Join(db.SalesOrders, x => x.OrderId, o => o.OrderId, (x, o) => new { x.DeliveryRecordId, x.Status, o.OrderNo, o.CustomerId, o.Batch.OperatorId }).FirstOrDefaultAsync(ct);
        if (s is null) return;
        var a = await db.DeliveryAcceptances.AsNoTracking().Where(x => x.ShipmentId == s.DeliveryRecordId).FirstOrDefaultAsync(ct);
        var stage = notice is Notice.DispatchShortage or Notice.ShortageReplied ? "Dispatch" : "Receipt";
        var review = await db.ShipmentAgreements.AsNoTracking().FirstOrDefaultAsync(x => x.ShipmentId == s.DeliveryRecordId && x.Stage == stage, ct);
        var toFarm = $"/operator/deliveries/{Uri.EscapeDataString(no)}";
        var toBuyer = $"/customer/orders/{s.OrderNo}";
        // Người vừa thao tác đã xử lý chuyến này: tin cũ về cùng chuyến không hiện to lại lần đăng nhập sau.
        var now = clock.GetUtcNow();
        await db.UserNotifications.Where(n => n.UserId == me.UserId && n.ReadAt == null && (n.Link == toFarm || n.Link == toBuyer || n.Title!.Contains(s.OrderNo)))
            .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now), ct);
        switch (notice)
        {
            case Notice.DispatchShortage when review is { Status: "Pending" }:
                await SendAsync([s.CustomerId], new("Giao hàng", $"Đơn {s.OrderNo} giao thiếu, cần bạn chọn", $"Trại thiếu {review.ShortagePct:0.#}% so với đơn. Chọn nhận phần có hoặc huỷ đợt này.",
                    toBuyer, EmailTone.Warning, Key("dispatch-short", s.DeliveryRecordId, review.SubmittedAt)), mail: true, ct);
                return;
            case Notice.DispatchShortage when s.Status == "Cancelled":
                await SendAsync([s.CustomerId], new("Giao hàng", $"Đợt giao của đơn {s.OrderNo} đã huỷ vì thiếu cua", "Trại thiếu quá nhiều cua so với đơn. Tiền cọc của đợt này được hoàn lại.",
                    toBuyer, EmailTone.Danger, $"dispatch-cancel:{no}"), mail: true, ct);
                return;
            case Notice.ShipmentArrived when s.Status == "Dispatched":
                await SendAsync([s.CustomerId], new("Giao hàng", $"Xe giao đơn {s.OrderNo} đã tới điểm hẹn", "Ra nhận hàng, cùng trại đếm và cân lại cua, rồi nhập số kg vừa cân vào đơn.",
                    toBuyer, EmailTone.Warning, $"arrived:{no}"), mail: false, ct); // khách cần ra ngay nên chỉ báo trên web
                return;
            case Notice.ShortageReplied when review is not null:
                await SendAsync(await OwnerAsync(s.OperatorId, ct), new("Giao hàng", review.Status == "Agreed" ? $"Khách đồng ý nhận thiếu, đơn {s.OrderNo}" : $"Khách huỷ đợt giao thiếu, đơn {s.OrderNo}",
                    review.Status == "Agreed" ? "Bạn có thể xuất hàng ngay." : "Cua của chuyến được trả về để bán tiếp.", toFarm, review.Status == "Agreed" ? EmailTone.Success : EmailTone.Warning, $"short-reply:{no}"), mail: false, ct);
                return;
            case Notice.BuyerReceipt when review is { Status: "Pending" }:
                var returnsAll = JsonSerializer.Deserialize<BuyerReceiptRequest>(review.RequestJson)!.RefuseTranche;
                var replyBy = review.SubmittedAt.AddHours(await parameters.GetIntAsync(ParamKeys.AcceptanceConfirmHours, review.SubmittedAt, ct));
                await SendAsync(await OwnerAsync(s.OperatorId, ct), new("Nghiệm thu", $"Khách gửi số cân nhận hàng, đơn {s.OrderNo}", returnsAll ? $"Khách muốn trả cả chuyến. Trả lời khách trước {Time(replyBy)}, quá hạn thì Quản trị viên quyết." : $"Kiểm tra số cân của khách rồi đồng ý hoặc nêu chỗ cần kiểm lại trước {Time(replyBy)}. Quá hạn tính là đồng ý.",
                    toFarm, EmailTone.Warning, Key("buyer-receipt", s.DeliveryRecordId, review.SubmittedAt)), mail: true, ct);
                return;
            case Notice.BuyerReceiptReplied when review is { Status: "Disputed" }:
                await SendAsync([s.CustomerId], new("Nghiệm thu", $"Trại chưa đồng ý số cân của đơn {s.OrderNo}", $"Ghi chú của trại: {review.ReplyNote}. Kiểm tra và gửi lại số cân.",
                    toBuyer, EmailTone.Warning, Key("receipt-dispute", s.DeliveryRecordId, review.ReplyAt)), mail: true, ct);
                return;
            case Notice.BuyerReceiptReplied when review is { Status: "Cancelled" }:
                await SendAsync([s.CustomerId], new("Nghiệm thu", $"Đợt giao của đơn {s.OrderNo} đã huỷ, bạn được hoàn cọc",
                    $"Tiền cọc hoàn lại: {Vnd(review.RefundDeposit)}.{(review.ReplyNote is { Length: > 0 } why ? $" Lý do của trại: {why}." : "")}",
                    toBuyer, EmailTone.Warning, $"receipt-cancel:{no}"), mail: true, ct);
                return;
            case Notice.BuyerReceiptReplied when a is { Status: "Confirmed" }:
                await SendAsync([s.CustomerId], new("Nghiệm thu", $"Trại đã đồng ý số cân của đơn {s.OrderNo}",
                    a.BalanceDue is > 0 ? $"Trả {Vnd(a.BalanceDue.Value)} trước {Time(a.BalanceDueAt)} để nhận cua. Trại giao cua khi web báo đủ tiền." : "Đơn không còn khoản phải trả, bạn nhận cua được rồi.",
                    toBuyer, EmailTone.Success, $"receipt-agreed:{no}"), mail: true, ct);
                return;
            case Notice.ReturnDecided when review is { Status: "Cancelled" or "ReturnDenied" }:
            {
                var refunded = review.Status == "Cancelled";
                await SendAsync([s.CustomerId], new("Nghiệm thu", refunded ? $"Đơn {s.OrderNo}: bạn được trả hàng và hoàn cọc" : $"Đơn {s.OrderNo}: yêu cầu trả hàng không được chấp nhận",
                    $"Quản trị viên: {review.ReplyNote?.TrimEnd('.')}. {(refunded ? $"Tiền cọc hoàn lại: {Vnd(review.RefundDeposit)}." : "Nhập số cân để nhận hàng. Nếu không nhận thì mất cọc.")}",
                    toBuyer, refunded ? EmailTone.Success : EmailTone.Warning, $"return-decided:{no}"), mail: true, ct);
                await SendAsync(await OwnerAsync(s.OperatorId, ct), new("Nghiệm thu", refunded ? $"Đơn {s.OrderNo}: khách được trả hàng và hoàn cọc" : $"Đơn {s.OrderNo}: khách phải nhận hàng",
                    $"Quản trị viên: {review.ReplyNote?.TrimEnd('.')}. {(refunded ? "Nhận cua về rồi đối soát từng con để bán lại." : "Chờ khách nhập số cân.")}",
                    toFarm, refunded ? EmailTone.Warning : EmailTone.Success, $"return-decided:{no}"), mail: true, ct);
                return;
            }
            case Notice.AcceptanceConfirmed when a is { Status: "Confirmed" }:
                await SendAsync(await OwnerAsync(s.OperatorId, ct), new("Nghiệm thu", $"Khách đã xác nhận nhận hàng, đơn {s.OrderNo}",
                    a.BalanceDue is > 0 ? $"Khách còn phải trả {Vnd(a.BalanceDue.Value)}. Chờ web báo đủ tiền rồi mới giao cua." : "Đơn không còn khoản phải trả, bạn giao cua được rồi.", toFarm, EmailTone.Success, $"accept:{no}"), mail: false, ct);
                return;
            case Notice.HandoverExtended when a is { Status: "Confirmed", BalancePaidAt: null, BalanceDue: > 0 }:
                await SendAsync([s.CustomerId], new("Nghiệm thu", $"Trại chờ bạn trả tiền đơn {s.OrderNo} thêm một lúc", $"Trả {Vnd(a.BalanceDue.Value)} trước {Time(a.BalanceDueAt)}. Quá giờ này trại có thể mang cua về và bạn mất cọc.",
                    toBuyer, EmailTone.Warning, Key("handover-wait", s.DeliveryRecordId, a.BalanceDueAt)), mail: false, ct);
                return;
            case Notice.AcceptanceRefused:
                await SendAsync(await OwnerAsync(s.OperatorId, ct), new("Nghiệm thu", $"Khách từ chối nhận hàng, đơn {s.OrderNo}", $"Lý do: {a?.DiscrepancyReason ?? "xem trong đơn"}. Đối soát số cua đưa về trại.",
                    toFarm, EmailTone.Danger, $"refuse:{no}"), mail: true, ct);
                return;
        }
    }

    private async Task SettlementAsync(Notice notice, long id, CancellationToken ct)
    {
        if (notice == Notice.SettlementAnswered)
        {
            var f = await db.SettlementFeedbacks.AsNoTracking().Where(x => x.SettlementRecordId == id)
                .Select(x => new { x.UserId, x.SettlementId, x.Response, x.RespondedAt, x.Settlement.Batch.BatchCode }).FirstOrDefaultAsync(ct);
            if (f is null) return;
            await SendAsync([f.UserId], new("Quyết toán", $"Góp ý quyết toán Lô {f.BatchCode} đã có trả lời", f.Response ?? "Mở bảng quyết toán để xem trả lời.",
                $"/investor/settlements/{f.SettlementId}", EmailTone.Brand, Key("settle-answer", id, f.RespondedAt)), mail: true, ct);
            return;
        }
        var s = await db.Settlements.AsNoTracking().Where(x => x.SettlementRecordId == id).Select(x => new { x.BatchId, x.Batch.BatchCode, x.Batch.OperatorId }).FirstOrDefaultAsync(ct);
        if (s is null) return;
        if (notice == Notice.SettlementFeedback)
        {
            var last = await db.SettlementFeedbacks.AsNoTracking().Where(x => x.SettlementId == id && x.UserId == me.UserId).OrderByDescending(x => x.CreatedAt).Select(x => new { x.SettlementRecordId, x.Content }).FirstOrDefaultAsync(ct);
            if (last is null) return;
            await SendAsync(await AdminsAsync(ct), new("Quyết toán", $"Nhà đầu tư góp ý quyết toán Lô {s.BatchCode}", $"Nội dung: {last.Content}. Cần trả lời trước khi duyệt.",
                $"/admin/settlements/{id}", EmailTone.Warning, $"settle-feedback:{last.SettlementRecordId}"), mail: true, ct);
            return;
        }
        await SendAsync(await InvestorsAsync(s.BatchId, ct), new("Quyết toán", $"Quyết toán Lô {s.BatchCode} đã được duyệt", "Tiền của bạn sẽ được chuyển vào tài khoản nhận tiền đã đăng ký.",
            $"/investor/settlements/{id}", EmailTone.Success, $"settle-approved:{id}"), mail: false, ct); // email gửi khi tiền đã chuyển
        await SendAsync(await OwnerAsync(s.OperatorId, ct), new("Quyết toán", $"Quyết toán Lô {s.BatchCode} đã được duyệt", "Lệnh chi trả thù lao đã được lập.",
            $"/operator/batches/{Uri.EscapeDataString(s.BatchCode)}", EmailTone.Success, $"settle-approved:{id}"), mail: false, ct);
    }

    private async Task SupplierAsync(Notice notice, string id, CancellationToken ct)
    {
        if (notice is Notice.SupplierPaymentReported or Notice.SupplierPayableRequested)
        {
            var stamp = clock.GetUtcNow().ToUnixTimeSeconds() / 30; // bấm lặp trong 30 giây chỉ báo một lần
            var paid = notice == Notice.SupplierPaymentReported;
            await SendAsync(await AdminsAsync(ct), new("Công nợ nhà cung cấp", paid ? "Có chứng từ trả nhà cung cấp chờ kiểm tra" : "Có đề nghị về công nợ nhà cung cấp chờ duyệt",
                paid ? "Người nuôi vừa báo đã trả tiền mua cua. Đối chiếu chứng từ rồi duyệt hoặc từ chối." : "Người nuôi xin gia hạn hoặc báo vấn đề về khoản nợ.",
                "/admin/supplier-payments", EmailTone.Warning, $"supplier:{notice}:{id}:{stamp}"), mail: false, ct);
            return;
        }
        var key = long.Parse(id, CultureInfo.InvariantCulture);
        var row = notice switch
        {
            Notice.SupplierPaymentReviewed => await db.SupplierPayments.AsNoTracking().Where(x => x.SupplyRecordId == key).Select(x => new { x.BatchId, x.ReviewStatus, x.ReviewNote }).FirstOrDefaultAsync(ct),
            Notice.SupplierReportReviewed => await db.SupplierPaymentReports.AsNoTracking().Where(x => x.SupplyRecordId == key).Select(x => new { x.BatchId, ReviewStatus = (string?)x.ReviewStatus, x.ReviewNote }).FirstOrDefaultAsync(ct),
            Notice.SupplierAdjustmentReviewed => await db.PayableAdjustments.AsNoTracking().Where(x => x.SupplyRecordId == key).Select(x => new { x.BatchId, x.ReviewStatus, x.ReviewNote }).FirstOrDefaultAsync(ct),
            _ => await db.IntakeExceptions.AsNoTracking().Where(x => x.SupplyRecordId == key).Select(x => new { x.BatchId, x.ReviewStatus, x.ReviewNote }).FirstOrDefaultAsync(ct),
        };
        if (row is null) return;
        var batch = await db.Batches.AsNoTracking().Where(b => b.BatchId == row.BatchId).Select(b => new { b.BatchCode, b.OperatorId }).SingleAsync(ct);
        var rejected = row.ReviewStatus == "Rejected";
        var what = notice switch
        {
            Notice.SupplierAdjustmentReviewed => "Đề nghị về công nợ", Notice.IntakeExceptionReviewed => "Hồ sơ thiếu ảnh thả", _ => "Chứng từ trả nhà cung cấp",
        };
        await SendAsync(await OwnerAsync(batch.OperatorId, ct), new("Công nợ nhà cung cấp", $"{what} của Lô {batch.BatchCode} {(rejected ? "bị từ chối" : "đã được duyệt")}",
            string.IsNullOrWhiteSpace(row.ReviewNote) ? "Mở Lô để xem chi tiết." : $"Ghi chú: {row.ReviewNote}.", $"/operator/batches/{Uri.EscapeDataString(batch.BatchCode)}",
            rejected ? EmailTone.Danger : EmailTone.Success, $"supplier:{notice}:{key}:{row.ReviewStatus}"), mail: rejected, ct);
    }

    /// <summary>
    /// Sự kiện do hệ thống tự làm (hết hạn, chốt phiếu, mất cọc, đủ vốn, thiếu cua) không có ai bấm nút nên quét các bản ghi vừa đổi.
    /// Khoá sự kiện bảo đảm quét lại không báo lại.
    /// </summary>
    public async Task SweepAsync(TimeSpan window, CancellationToken ct)
    {
        var since = clock.GetUtcNow() - window;

        foreach (var o in await db.SalesOrders.AsNoTracking().Where(o => o.Status == "Forfeited" && o.ForfeitedAt >= since)
                     .Select(o => new { o.OrderId, o.OrderNo, o.CustomerId, o.CancelReason, o.Batch.OperatorId, o.Batch.BatchCode }).ToListAsync(ct))
        {
            // Người mua đã nhận cua mà chưa trả đủ: việc của họ là trả nợ, không phải đọc tin mất cọc.
            var debt = await SalesLedger.UnpaidDebts(db).Where(a => a.OrderId == o.OrderId).SumAsync(a => a.BalanceDue, ct) ?? 0;
            if (debt > 0)
            {
                var invested = await db.CapitalShares.AnyAsync(c => c.InvestorId == o.CustomerId && c.Batch.BatchCode == o.BatchCode, ct);
                await SendAsync([o.CustomerId], new("Đơn hàng", $"Đơn {o.OrderNo}: bạn còn nợ {Vnd(debt)}",
                    $"Đơn đã đóng. Lý do: {o.CancelReason}. Bạn đã nhận cua nhưng chưa trả đủ tiền. Mở đơn để lấy mã chuyển khoản mới và trả trước khi Lô công bố quyết toán.{(invested ? " Không trả thì khoản này được trừ vào tiền chia của bạn ở Lô này." : "")}",
                    $"/customer/orders/{o.OrderNo}", EmailTone.Danger, $"forfeit:{o.OrderNo}"), mail: true, ct);
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Đơn hàng", $"Đơn {o.OrderNo}: người mua còn nợ {Vnd(debt)}",
                    $"Lô {o.BatchCode}. Lý do đóng đơn: {o.CancelReason}. Người mua giữ cua đã nhận. {(invested ? "Họ không trả thì tiền nợ được trừ vào tiền chia của họ khi quyết toán." : "Tiền nợ vào doanh thu Lô khi họ trả.")}",
                    $"/operator/batches/{Uri.EscapeDataString(o.BatchCode)}/deliveries", EmailTone.Warning, $"forfeit:{o.OrderNo}"), mail: false, ct);
                continue;
            }
            await SendAsync([o.CustomerId], new("Đơn hàng", $"Đơn {o.OrderNo} đã mất cọc", $"Lý do: {o.CancelReason}.", $"/customer/orders/{o.OrderNo}", EmailTone.Danger, $"forfeit:{o.OrderNo}"), mail: true, ct);
            await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Đơn hàng", $"Đơn {o.OrderNo} mất cọc, cua được bán lại", $"Lô {o.BatchCode}. Lý do: {o.CancelReason}.",
                $"/operator/batches/{Uri.EscapeDataString(o.BatchCode)}/deliveries", EmailTone.Warning, $"forfeit:{o.OrderNo}"), mail: false, ct);
        }

        // Người mua trả xong khoản nợ của đơn đã mất cọc.
        foreach (var d in await (from a in db.DeliveryAcceptances.AsNoTracking()
                                 join s in db.Shipments on a.ShipmentId equals s.DeliveryRecordId
                                 join o in db.SalesOrders on a.OrderId equals o.OrderId
                                 where o.Status == "Forfeited" && a.BalanceDue > 0 && a.BalancePaidAt >= since && a.BalancePaidAt > o.ForfeitedAt
                                 select new { s.ShipmentNo, o.OrderNo, o.Batch.OperatorId, o.Batch.BatchCode, a.BalanceDue }).ToListAsync(ct))
            await SendAsync(await OwnerAsync(d.OperatorId, ct), new("Đơn hàng", $"Đơn {d.OrderNo}: người mua đã trả nợ {Vnd(d.BalanceDue ?? 0)}",
                $"Tiền đã vào tài khoản của Lô {d.BatchCode}.", $"/operator/deliveries/{Uri.EscapeDataString(d.ShipmentNo)}", EmailTone.Success, $"debt-paid:{d.ShipmentNo}"), mail: false, ct);

        // Trại đứng chờ ở điểm hẹn: tiền vừa về thì giao cua, quá hạn thì chọn chờ thêm hoặc mang về.
        foreach (var d in await (from a in db.DeliveryAcceptances.AsNoTracking()
                                 join s in db.Shipments on a.ShipmentId equals s.DeliveryRecordId
                                 join o in db.SalesOrders on a.OrderId equals o.OrderId
                                 where a.Status == "Confirmed" && a.BalanceDue > 0
                                     && ((a.BalancePaidAt >= since && s.DeliveredAt == a.BalancePaidAt)
                                         || (a.BalancePaidAt == null && s.Status == "Dispatched" && a.BalanceDueAt >= since && a.BalanceDueAt <= clock.GetUtcNow()))
                                 select new { a.DeliveryRecordId, a.BalancePaidAt, a.BalanceDueAt, a.BalanceDue, s.ShipmentNo, o.OrderNo, o.Batch.OperatorId }).ToListAsync(ct))
            await SendAsync(await OwnerAsync(d.OperatorId, ct), d.BalancePaidAt != null
                ? new("Nghiệm thu", $"Đã nhận đủ tiền đơn {d.OrderNo}, giao cua cho khách", $"Khách vừa trả {Vnd(d.BalanceDue!.Value)}.",
                    $"/operator/deliveries/{Uri.EscapeDataString(d.ShipmentNo)}", EmailTone.Success, $"handover-paid:{d.ShipmentNo}")
                : new("Nghiệm thu", $"Khách chưa trả tiền đơn {d.OrderNo}, đã quá hạn", $"Khách còn phải trả {Vnd(d.BalanceDue!.Value)}. Mở chuyến để chọn chờ thêm hoặc mang cua về.",
                    $"/operator/deliveries/{Uri.EscapeDataString(d.ShipmentNo)}", EmailTone.Warning, Key("handover-overdue", d.DeliveryRecordId, d.BalanceDueAt)), mail: false, ct);

        await LateDeliverySweepAsync(ct);
        await DistributionSweepAsync(since, ct);

        foreach (var s in await db.ShortageResponses.AsNoTracking().Where(s => s.Status == "Pending" && s.IssuedAt >= since)
                     .Join(db.SalesOrders, s => s.OrderId, o => o.OrderId, (s, o) => new { s.ShortageId, s.MissingCrabs, s.OrderedCrabs, s.ExpiresAt, o.OrderNo, o.CustomerId }).ToListAsync(ct))
            await SendAsync([s.CustomerId], new("Đơn bao tiêu", $"Đơn {s.OrderNo} thiếu {s.MissingCrabs} con, cần bạn chọn", $"Bạn đặt {s.OrderedCrabs} con. Chọn nhận phần có hoặc huỷ dòng thiếu trước {Time(s.ExpiresAt)}.",
                $"/customer/orders/{s.OrderNo}", EmailTone.Warning, $"shortage:{s.ShortageId}"), mail: true, ct);

        // Trại không trả lời số cân khách nhập, hệ thống đã tính là đồng ý (ReplyBy trống).
        foreach (var r in await (from r in db.ShipmentAgreements.AsNoTracking()
                                 join s in db.Shipments on r.ShipmentId equals s.DeliveryRecordId
                                 join a in db.DeliveryAcceptances on r.ShipmentId equals a.ShipmentId
                                 join o in db.SalesOrders on s.OrderId equals o.OrderId
                                 where r.Stage == "Receipt" && r.Status == "Agreed" && r.ReplyBy == null && r.ReplyAt >= since && a.Status == "Confirmed"
                                 select new { s.ShipmentNo, o.OrderNo, o.CustomerId, o.Batch.OperatorId, a.AcceptedKg, a.GoodsValue, a.BalanceDue, a.BalanceDueAt }).ToListAsync(ct))
        {
            await SendAsync([r.CustomerId], new("Nghiệm thu", $"Số cân của đơn {r.OrderNo} đã được chốt",
                $"Trại không trả lời đúng hạn nên tính là đồng ý số cân bạn nhập. {(r.BalanceDue is > 0 ? $"Trả {Vnd(r.BalanceDue.Value)} trước {Time(r.BalanceDueAt)} để nhận cua. Quá hạn thì trại có thể mang cua về và bạn mất cọc." : "Đơn không còn khoản phải trả.")}",
                $"/customer/orders/{r.OrderNo}", EmailTone.Success, $"receipt-agreed:{r.ShipmentNo}"), mail: true, ct);
            var toFarm = $"/operator/deliveries/{Uri.EscapeDataString(r.ShipmentNo)}";
            var owner = await OwnerAsync(r.OperatorId, ct);
            var now = clock.GetUtcNow();
            await db.UserNotifications.Where(n => owner.Contains(n.UserId) && n.ReadAt == null && n.Link == toFarm && n.Title!.StartsWith("Khách gửi số cân"))
                .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now), ct);
            await SendAsync(owner, new("Nghiệm thu", $"Quá hạn trả lời, số cân đơn {r.OrderNo} đã chốt theo khách",
                $"Khách nhận {r.AcceptedKg.ToString("0.###", Vi)} kg, tiền hàng {Vnd(r.GoodsValue ?? 0)}.", toFarm, EmailTone.Warning, $"receipt-auto:{r.ShipmentNo}"), mail: true, ct);
        }

        // Trại quá hạn trả lời yêu cầu trả cả chuyến: còn chờ quyết thì còn trong danh sách, khoá sự kiện giữ mỗi lần gửi chỉ báo một lượt.
        foreach (var r in await (from r in db.ShipmentAgreements.AsNoTracking()
                                 join s in db.Shipments on r.ShipmentId equals s.DeliveryRecordId
                                 join o in db.SalesOrders on s.OrderId equals o.OrderId
                                 where r.Stage == "Receipt" && r.Status == "Escalated"
                                 select new { r.ShipmentId, r.SubmittedAt, s.ShipmentNo, o.OrderNo, o.CustomerId, o.Batch.OperatorId }).ToListAsync(ct))
        {
            var key = Key("return-escalated", r.ShipmentId, r.SubmittedAt);
            await SendAsync(await AdminsAsync(ct), new("Nghiệm thu", $"Đơn {r.OrderNo}: khách trả cả chuyến, cần bạn quyết định", "Khách báo lỗi của trại, trại không trả lời đúng hạn. Hỏi hai bên rồi quyết định hoàn cọc hay không.",
                "/admin/claims", EmailTone.Danger, key), mail: true, ct);
            await SendAsync([r.CustomerId], new("Nghiệm thu", $"Đơn {r.OrderNo}: yêu cầu trả hàng đã chuyển Quản trị viên", "Trại không trả lời đúng hạn. Quản trị viên sẽ quyết định.",
                $"/customer/orders/{r.OrderNo}", EmailTone.Brand, key), mail: false, ct);
            await SendAsync(await OwnerAsync(r.OperatorId, ct), new("Nghiệm thu", $"Đơn {r.OrderNo}: quá hạn trả lời, đã chuyển Quản trị viên", "Bạn chưa trả lời yêu cầu trả hàng của khách nên Quản trị viên sẽ quyết định.",
                $"/operator/deliveries/{Uri.EscapeDataString(r.ShipmentNo)}", EmailTone.Warning, key), mail: false, ct);
        }

        foreach (var d in await db.CollectiveDecisions.AsNoTracking().Where(d => d.DecidedAt >= since && (d.Status == "Passed" || d.Status == "Rejected"))
                     .Join(db.Batches, d => d.BatchId, b => b.BatchId, (d, b) => new { d.DecisionNo, d.DecisionKind, d.Status, d.BatchId, b.BatchCode, b.OperatorId }).ToListAsync(ct))
        {
            var passed = d.Status == "Passed";
            if (d.DecisionKind == "SurplusSale")
            {
                // Cua còn lại lúc hết hạn bán: thông qua = giảm giá bán thêm, không thông qua = dừng bán và chia cua. Không còn bước Admin xử lý.
                var chosen = $"Lô {d.BatchCode}: cua còn lại sẽ {(passed ? "bán giảm giá thêm một đợt" : "chia cho nhà đầu tư")}";
                await SendAsync(await InvestorsAsync(d.BatchId, ct), new("Biểu quyết", chosen, passed
                        ? "Lô bán thêm một đợt giảm giá trên trang mua sỉ. Hết đợt mà còn cua thì chia cho nhà đầu tư theo vốn góp."
                        : "Lô dừng bán khi hết hạn bán. Cua còn lại chia cho nhà đầu tư theo vốn góp; bạn sẽ được báo khi chia xong.",
                    "/investor/decisions", EmailTone.Success, $"vote-result:{d.DecisionNo}"), mail: true, ct);
                await SendAsync(await OwnerAsync(d.OperatorId, ct), new("Biểu quyết", chosen, passed
                        ? "Giá trên trang mua sỉ tự giảm. Chi phí nuôi trong đợt này do bạn chịu."
                        : "Hệ thống tự chia cua khi hết hạn bán, sau đó bạn hẹn giờ giao cho từng nhà đầu tư.",
                    $"/operator/batches/{Uri.EscapeDataString(d.BatchCode)}", EmailTone.Success, $"vote-result:{d.DecisionNo}"), mail: true, ct);
                continue;
            }
            var title = $"Lô {d.BatchCode}: biểu quyết thanh lý sớm {(passed ? "được thông qua" : "không được thông qua")}";
            await SendAsync(await InvestorsAsync(d.BatchId, ct), new("Biểu quyết", title, passed ? "Người nuôi sẽ thực hiện theo kết quả này." : "Lô tiếp tục như kế hoạch.",
                "/investor/decisions", passed ? EmailTone.Success : EmailTone.Warning, $"vote-result:{d.DecisionNo}"), mail: true, ct);
            await SendAsync(await OwnerAsync(d.OperatorId, ct), new("Biểu quyết", title, passed ? "Mở Lô để làm bước tiếp theo." : "Mở Lô để xem hướng xử lý.",
                $"/operator/batches/{Uri.EscapeDataString(d.BatchCode)}", passed ? EmailTone.Success : EmailTone.Warning, $"vote-result:{d.DecisionNo}"), mail: true, ct);
        }

        // Trả thẳng nhà cung cấp: QC nhận xong cua thì Admin có 24 giờ để chuyển tiền, quá hạn nhắc lại một lần; chuyển xong báo hộ nuôi.
        foreach (var o in await (from p in db.ProcurementOrders.AsNoTracking()
                                 join b in db.Batches on p.BatchId equals b.BatchId
                                 where b.SeedPayoutMode == SeedPayoutModes.Direct && b.PayablePolicyVersion >= 2 && p.IntakeFinalizedAt != null
                                     && p.Status != "Cancelled" && p.ProcurementCaseStatus != "Closed"
                                     && !db.PaymentInstructions.Any(i => i.ProcurementOrderId == p.SupplyRecordId && (i.Status == "Succeeded" || i.Status == "Sent"))
                                 select b).ToListAsync(ct))
        {
            var pay = await DirectSupplierPay.EvaluateAsync(db, o, ct);
            if (pay.PlatformDue <= 0 || pay.DueAt is not { } dueAt) continue;
            var late = dueAt < clock.GetUtcNow();
            await SendAsync(await AdminsAsync(ct), new("Giải ngân", late ? $"Quá hạn trả tiền cua cho nhà cung cấp, Lô {o.BatchCode}" : $"Cần trả tiền cua cho nhà cung cấp, Lô {o.BatchCode}",
                $"QC đã nhận xong cua. Số tiền {Vnd(pay.PlatformDue)}, hạn trả {Time(dueAt)}.", "/admin/tranches", late ? EmailTone.Danger : EmailTone.Warning,
                $"supplier-payout:{pay.Order!.PoNo}:{(late ? "late" : "due")}"), mail: true, ct);
        }
        foreach (var i in await db.PaymentInstructions.AsNoTracking().Where(i => i.ProcurementOrderId != null && i.Status == "Succeeded" && i.CompletedAt >= since)
                     .Select(i => new { i.PaymentRecordId, i.Amount, i.BatchAccount.Batch.BatchCode, i.BatchAccount.Batch.OperatorId, i.PayoutAccount!.AccountHolderName }).ToListAsync(ct))
            await SendAsync(await OwnerAsync(i.OperatorId, ct), new("Giải ngân", $"Đã trả tiền cua cho nhà cung cấp, Lô {i.BatchCode}",
                $"{Vnd(i.Amount)} đã chuyển tới tài khoản {i.AccountHolderName}. Bạn không phải trả khoản này.", $"/operator/batches/{Uri.EscapeDataString(i.BatchCode)}",
                EmailTone.Success, $"supplier-paid:{i.PaymentRecordId}"), mail: true, ct);

        foreach (var b in await db.Batches.AsNoTracking().Where(b => b.Status == "Funding" && b.CapitalClosedAt == null && b.TargetCapital > 0
                         && b.Contributions.Any(c => c.Status == "Confirmed" && c.ConfirmedAt >= since)
                         && b.Contributions.Where(c => c.Status == "Confirmed").Sum(c => c.Amount) >= b.TargetCapital)
                     .Select(b => new { b.BatchId, b.BatchCode, b.OperatorId, b.TargetCapital }).ToListAsync(ct))
            await SendAsync(await OwnerAsync(b.OperatorId, ct), new("Góp vốn", $"Lô {b.BatchCode} đã góp đủ vốn", $"Đã đủ {Vnd(b.TargetCapital)}. Bạn có thể mở Lô sớm, không cần chờ hết hạn góp vốn.",
                $"/operator/batches/{Uri.EscapeDataString(b.BatchCode)}", EmailTone.Success, $"full:{b.BatchId}"), mail: true, ct);
    }

    /// <summary>
    /// Cua còn lại được chia cho nhà đầu tư: báo lúc chia (nhà đầu tư biết phần của mình, trại phải hẹn giờ), lúc trại báo giờ
    /// (nhà đầu tư còn 24 giờ để đổi một lần), lúc nhà đầu tư đổi giờ, và khi trại quá hạn hẹn giờ mà chưa báo.
    /// </summary>
    private async Task DistributionSweepAsync(DateTimeOffset since, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var orders = await db.SalesOrders.AsNoTracking()
            .Where(o => o.OrderType == Distribution.OrderType && (o.Status == "Confirmed" || o.Status == "Delivered" || o.CreatedAt >= since || o.UpdatedAt >= since))
            .Select(o => new { o.OrderId, o.OrderNo, o.CustomerId, o.Status, o.TotalAmount, o.CreatedAt, o.DeliveryBasisJson, o.ShippingAddress, o.RecipientName, o.RecipientPhone, o.Batch.OperatorId, o.Batch.BatchCode })
            .ToListAsync(ct);
        var orderIds = orders.Select(o => o.OrderId).ToList();
        var topUps = (await db.PaymentRequests.AsNoTracking().Where(r => r.OrderId != null && orderIds.Contains(r.OrderId.Value)
                && r.Purpose == Payments.PaymentPurposes.DistributionTopUp && r.Status != "Cancelled").ToListAsync(ct))
            .GroupBy(r => r.OrderId!.Value).ToDictionary(g => g.Key, g => g.MaxBy(r => r.PaymentRecordId)!);
        foreach (var o in orders)
        {
            var plan = o.DeliveryBasisJson is { } json ? JsonSerializer.Deserialize<DistributionPlan>(json) : null;
            if (plan is null) continue;
            var batch = Uri.EscapeDataString(o.BatchCode);
            var toInvestor = $"/investor/portfolio/{batch}";
            var toFarm = $"/operator/batches/{batch}/deliveries";
            if (o.CreatedAt >= since)
            {
                await SendAsync([o.CustomerId], new("Chia cua", $"Lô {o.BatchCode}: bạn được chia cua còn lại",
                    $"Lô dừng bán, phần cua của bạn trị giá {Vnd(o.TotalAmount)} theo giá đã giảm. Trại sẽ báo giờ giao trước {Time(plan.ProposeBy)}; bạn được đổi giờ một lần. Mở Lô để chọn cách nhận: tới trại lấy, giao tận nơi hoặc nhờ người khác lấy thay.",
                    toInvestor, EmailTone.Brand, $"dist-split:{o.OrderNo}"), mail: true, ct);
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Chia cua", $"Lô {o.BatchCode}: hẹn giờ giao cua đã chia",
                    $"Đơn {o.OrderNo}. Báo giờ giao cho nhà đầu tư trước {Time(plan.ProposeBy)}.", toFarm, EmailTone.Warning, $"dist-split:{o.OrderNo}"), mail: true, ct);
            }
            if (o.Status == "Confirmed" && topUps.GetValueOrDefault(o.OrderId) is { } topUp)
            {
                if (topUp.Status == "Paid" && topUp.UpdatedAt >= since)
                    await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Chia cua", $"Nhà đầu tư đã trả thêm cho đơn {o.OrderNo}",
                        $"Lô {o.BatchCode}. Tiền {Vnd(topUp.Amount)} đã về, bạn giao cua được.", toFarm, EmailTone.Success, $"dist-topup-paid:{o.OrderNo}"), mail: false, ct);
                else if (topUp.Status != "Paid" && topUp.CreatedAt >= since)
                    await SendAsync([o.CustomerId], new("Chia cua", $"Trả thêm {Vnd(topUp.Amount)} trước khi nhận cua",
                        $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Cua không cắt được nên bạn nhận nhiều hơn phần theo vốn góp, và tiền chia ước tính không đủ để trừ. Trại giao cua khi khoản này đã về, hạn {Time(topUp.ExpiresAt)}.",
                        toInvestor, EmailTone.Warning, $"dist-topup:{topUp.ReferenceCode}"), mail: true, ct);
            }
            if (plan.UpheldAt >= since && plan.Compensation is > 0)
            {
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Chia cua", $"Đền {Vnd(plan.Compensation.Value)} cho đơn chia cua {o.OrderNo}",
                    $"Lô {o.BatchCode}. Quản trị viên xác nhận nhà đầu tư chưa nhận được cua. Chuyển khoản đền trên trang giao hàng của Lô; chưa đền thì Lô chưa quyết toán được.",
                    toFarm, EmailTone.Danger, $"dist-comp:{o.OrderNo}"), mail: true, ct);
                await SendAsync([o.CustomerId], new("Chia cua", $"Bạn được đền {Vnd(plan.Compensation.Value)} cho phần cua chưa nhận",
                    $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Trại chuyển tiền vào tài khoản Lô, khoản này được cộng vào tiền chia khi quyết toán.",
                    toInvestor, EmailTone.Brand, $"dist-comp:{o.OrderNo}"), mail: true, ct);
            }
            if (plan.MovedAt >= since)
            {
                var text = o.Status == "Cancelled"
                    ? $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Quá hạn trả thêm nên con cua vượt phần đã chuyển cho nhà đầu tư khác; bạn không phải trả."
                    : $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Số cua của đơn vừa đổi vì có người quá hạn trả thêm; xem lại trên web. Trại sẽ báo giờ giao.";
                await SendAsync([o.CustomerId], new("Chia cua", "Phần cua được chia đã thay đổi", text, toInvestor, EmailTone.Warning, Key("dist-crab-moved", o.OrderId, plan.MovedAt)), mail: true, ct);
                if (o.Status == "Confirmed")
                    await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Chia cua", $"Đơn chia cua {o.OrderNo} đổi số con", text, toFarm, EmailTone.Warning, Key("dist-crab-moved", o.OrderId, plan.MovedAt)), mail: false, ct);
            }
            if (plan.MethodChosenAt >= since && o.Status == "Confirmed")
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Chia cua", $"Nhà đầu tư đã chọn cách nhận cua, đơn {o.OrderNo}",
                    plan.Method switch
                    {
                        DistributionMethods.Delivery => $"Giao tận nơi: {o.ShippingAddress}.",
                        DistributionMethods.Authorized => $"{o.RecipientName} tới trại lấy thay, số điện thoại {o.RecipientPhone}.",
                        _ => "Nhà đầu tư tự tới trại lấy.",
                    }, toFarm, EmailTone.Brand, Key("dist-method", o.OrderId, plan.MethodChosenAt)), mail: false, ct);
            if (plan.ProposedAt >= since && plan.HandoverAt is { } at)
                await SendAsync([o.CustomerId], new("Chia cua", $"Trại hẹn giao cua lúc {Time(at)}",
                    $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Giờ này không hợp thì đổi một lần trên web trước {Time(plan.RescheduleBy)}; không đổi thì giao theo giờ trại đã báo.",
                    toInvestor, EmailTone.Brand, Key("dist-time", o.OrderId, plan.ProposedAt)), mail: true, ct);
            if (plan.RescheduledAt >= since && plan.HandoverAt is { } moved)
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Chia cua", $"Nhà đầu tư đổi giờ nhận cua sang {Time(moved)}",
                    $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Đây là lần đổi duy nhất.", toFarm, EmailTone.Warning, Key("dist-moved", o.OrderId, plan.RescheduledAt)), mail: true, ct);
            if (plan.ProposedAt is null && plan.ProposeBy <= now)
            {
                var late = new InboxMessage("Chia cua", $"Đơn chia cua {o.OrderNo} quá hạn hẹn giờ",
                    $"Lô {o.BatchCode}. Trại chưa báo giờ giao cho nhà đầu tư dù đã qua hạn {Time(plan.ProposeBy)}.", toFarm, EmailTone.Danger, Key("dist-late", o.OrderId, plan.ProposeBy));
                await SendAsync(await OwnerAsync(o.OperatorId, ct), late, mail: true, ct);
                await SendAsync(await AdminsAsync(ct), late with { Link = $"/admin/batches/{batch}" }, mail: false, ct);
            }
            if (plan.HandedAt >= since && o.Status == "Delivered")
                await SendAsync([o.CustomerId], new("Chia cua", "Trại đã giao phần cua được chia",
                    $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Bấm Đã nhận trên web, hoặc báo chưa nhận trước {Time(plan.ReceiveBy)}; quá hạn thì tính là bạn đã nhận.",
                    toInvestor, EmailTone.Brand, $"dist-handed:{o.OrderNo}"), mail: true, ct);
            if (plan.Misses is { Count: 1 } one && one[0].At >= since)
            {
                await SendAsync([o.CustomerId], new("Chia cua", "Trại tới giao cua nhưng không có ai nhận",
                    $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Trại sẽ hẹn lại một lần nữa. Lần sau vẫn không ai nhận thì bạn mất phần cua này, không được bồi hoàn.",
                    toInvestor, EmailTone.Warning, $"dist-miss1:{o.OrderNo}"), mail: true, ct);
                await SendAsync(await OwnerAsync(o.OperatorId, ct), new("Chia cua", $"Đơn chia cua {o.OrderNo}: hẹn lại giờ giao",
                    $"Lô {o.BatchCode}. Không ai nhận lần đầu; báo giờ giao mới trước {Time(plan.ProposeBy)}.", toFarm, EmailTone.Warning, $"dist-miss1:{o.OrderNo}"), mail: true, ct);
            }
            if (plan.ForfeitedAt >= since)
                await SendAsync([o.CustomerId], new("Chia cua", "Bạn mất phần cua được chia vì không nhận",
                    $"Đơn {o.OrderNo}, Lô {o.BatchCode}. Trại đã tới hai lần mà không có ai nhận. Phần cua trị giá {Vnd(o.TotalAmount)} vẫn tính là bạn đã nhận khi quyết toán.",
                    toInvestor, EmailTone.Danger, $"dist-forfeit:{o.OrderNo}"), mail: true, ct);
            if (plan.NotReceivedAt >= since && o.Status == "Delivered")
            {
                var dispute = new InboxMessage("Chia cua", $"Nhà đầu tư báo chưa nhận phần cua {o.OrderNo}",
                    $"Lô {o.BatchCode}. Nhà đầu tư ghi: {plan.NotReceivedNote}. Xem ảnh lúc giao và xác nhận.", $"/admin/batches/{batch}", EmailTone.Danger, $"dist-dispute:{o.OrderNo}");
                await SendAsync(await AdminsAsync(ct), dispute, mail: true, ct);
                await SendAsync(await OwnerAsync(o.OperatorId, ct), dispute with { Link = toFarm }, mail: true, ct);
            }
        }
    }

    private async Task SendAsync(IReadOnlyList<long> userIds, InboxMessage message, bool mail, CancellationToken ct)
    {
        var fresh = await inbox.PushAsync(me.IsAuthenticated ? userIds.Where(u => u != me.UserId) : userIds, message, ct);
        if (!mail || fresh.Count == 0) return;
        // Tin lưu trong hộp thư giữ mã Lô (đổi sang tên lúc đọc); email gửi đi thì ghi tên luôn.
        var named = await LotNames.ForAsync(db, [message.Title, message.Body], ct);
        message = message with { Title = named(message.Title), Body = named(message.Body) };
        var baseUrl = (options.Value.WebBaseUrl ?? "").TrimEnd('/');
        foreach (var u in await db.AppUsers.AsNoTracking().Where(u => fresh.Contains(u.UserId) && u.Status == "Active").Select(u => new { u.Email, u.FullName }).ToListAsync(ct))
        {
            var (html, text) = EmailTemplateRenderer.Render(message.Category, message.Tone, message.Category, u.FullName, message.Title, message.Body, "Mở trên web", baseUrl + message.Link);
            await email.SendAsync(new EmailMessage(u.Email, $"[CrabShare] {message.Title}", html, text), ct);
        }
    }

    private Task<List<long>> AdminsAsync(CancellationToken ct) =>
        db.AppUserRoles.AsNoTracking().Where(r => r.RoleCode == Roles.PlatformAdmin && r.User.Status == "Active").Select(r => r.UserId).Distinct().ToListAsync(ct);

    private Task<List<long>> OwnerAsync(long operatorId, CancellationToken ct) =>
        db.OperatorMembers.AsNoTracking().Where(m => m.OperatorId == operatorId && m.MemberRole == "Owner" && m.User.Status == "Active").OrderBy(m => m.UserId).Select(m => m.UserId).Take(1).ToListAsync(ct);

    private Task<List<long>> InvestorsAsync(long batchId, CancellationToken ct) =>
        db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batchId).Select(s => s.InvestorId).Distinct().ToListAsync(ct);

    private sealed record OrderInfo(string Status, long OperatorId, string BatchCode, DateTimeOffset? DepositPaidAt);
    private Task<OrderInfo?> OrderAsync(string orderNo, CancellationToken ct) =>
        db.SalesOrders.AsNoTracking().Where(o => o.OrderNo == orderNo).Select(o => new OrderInfo(o.Status, o.Batch.OperatorId, o.Batch.BatchCode,
            db.PaymentRequests.Where(p => p.OrderId == o.OrderId && p.Status == "Paid").Select(p => (DateTimeOffset?)p.UpdatedAt).FirstOrDefault())).FirstOrDefaultAsync(ct);

    private sealed record ClaimInfo(string ClaimNo, string Status, string Description, DateTimeOffset DueAt, string OrderNo, long OperatorId);
    private Task<ClaimInfo?> ClaimAsync(Func<IQueryable<CustomerClaim>, IQueryable<CustomerClaim>> pick, CancellationToken ct) =>
        pick(db.CustomerClaims.AsNoTracking()).OrderByDescending(c => c.CreatedAt)
            .Join(db.SalesOrders, c => c.OrderId, o => o.OrderId, (c, o) => new ClaimInfo(c.ClaimNo, c.Status, c.Description, c.ResponseDueAt, o.OrderNo, o.Batch.OperatorId)).FirstOrDefaultAsync(ct);

    private static string Key(string kind, long id, DateTimeOffset? at) => $"{kind}:{id}:{at?.ToUnixTimeMilliseconds()}";
    private static string Vnd(decimal amount) => $"{amount.ToString("N0", Vi)} đ";
    private static string Time(DateTimeOffset? at) => at?.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM/yyyy", Vi) ?? "—";
}

/// <summary>Quét sự kiện hệ thống tự làm để báo cho các bên. Cửa sổ quét dài hơn nhịp chạy để không sót khi máy chủ khởi động lại.</summary>
public sealed class NoticeSweepJob(IServiceScopeFactory scopes, ILogger<NoticeSweepJob> logger, IConfiguration config) : RecurringJob(scopes, logger, config)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(20);
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<WorkflowNotices>().SweepAsync(TimeSpan.FromHours(1), ct);
}
