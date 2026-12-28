using CrabShare.Api.Features.Notifications;
using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed record ShortageResponseDto(
    long ShortageId,
    string BatchCode,
    string OrderNo,
    long TrancheId,
    byte TrancheSeq,
    long LineId,
    string SpecCode,
    string SpecName,
    int Version,
    int OrderedCrabs,
    int AllocatedCrabs,
    int MissingCrabs,
    long EstimatedRefundAccept,
    long EstimatedRefundCancel,
    string Status,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RespondedAt,
    string? Note,
    long RefundAmount,
    long? RefundInstructionId);

public sealed record ShortageRespondRequest
{
    [Required, RegularExpression("^(AcceptPartial|Cancel)$")] public string Action { get; init; } = "";
    public int Version { get; init; }
    [StringLength(300)] public string? Note { get; init; }
    [StringLength(120)] public string? IdempotencyKey { get; init; }
}

/// <summary>
/// Việc 3A — Xử lý thiếu size sau QC cho đơn bao tiêu (P):
/// - Thiếu toàn bộ (0 con đúng size): tự huỷ dòng bị ảnh hưởng, hoàn cọc theo tỷ trọng ngay (không tạo chuyến rỗng), vẫn gửi thông báo.
/// - Thiếu một phần (1..ordered-1 con): giữ đúng các con đúng size đã phân, không tự đổi size, phát hành yêu cầu phản hồi 24 giờ cho NĐT.
/// - NĐT đồng ý nhận phần có: giảm số lượng dòng xuống allocated (không kiểm lại min order), hoàn cọc phần thiếu.
/// - NĐT huỷ hoặc hết 24 giờ: nhả các con đang giữ một lần, huỷ dòng bị ảnh hưởng (giữ dòng đủ &amp; đợt đã giao), hoàn cọc không phạt.
/// </summary>
public sealed class OfftakeShortageService(
    AppDbContext db,
    ICurrentUser me,
    TimeProvider clock,
    IAuditLog audit,
    BatchAccess access,
    AllocationService allocations,
    SalesLedger ledger,
    RefundService refunds,
    PlatformParameters parameters,
    IAlertRaiser? alerts = null)
{
    public const int DefaultReplyHours = 24;

    public Task<int> EvaluateBatchAsync(long batchId, CancellationToken ct)
        => EvaluateBatchInTxAsync(batchId, ct);

    private async Task<int> EvaluateBatchCoreAsync(long batchId, CancellationToken ct)
    {
        var trancheLines = await (from tl in db.DeliveryTrancheLines
                                  join t in db.DeliveryTranches on tl.TrancheId equals t.DeliveryRecordId
                                  join o in db.SalesOrders on t.OrderId equals o.OrderId
                                  where o.BatchId == batchId
                                        && o.OrderType == "PreOrder"
                                        && (o.SaleReason == null || o.SaleReason != Wholesale.SaleReason)
                                        && OrderStatus.Allocatable.Contains(o.Status)
                                        && (t.Status == "Planned" || t.Status == "Allocated")
                                        && tl.ConvertedCrabs > 0
                                  orderby t.DueDate, o.DepositedAt, t.Seq, tl.LineId
                                  select new { tl.TrancheId, tl.LineId }).ToListAsync(ct);

        var count = 0;
        foreach (var item in trancheLines)
        {
            if (await EvaluateLineCoreAsync(item.TrancheId, item.LineId, ct))
                count++;
        }
        return count;
    }

    public async Task<bool> EvaluateLineAsync(long trancheId, long lineId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            return await EvaluateLineCoreAsync(trancheId, lineId, ct);
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            return await EvaluateLineCoreAsync(trancheId, lineId, ct);
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<int> EvaluateBatchInTxAsync(long batchId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            return await EvaluateBatchCoreAsync(batchId, ct);
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            return await EvaluateBatchCoreAsync(batchId, ct);
        }, ct, IsolationLevel.Serializable);
    }

    /// <summary>Giá trị ước tính của một số con thuộc dòng đơn. Chia theo số con của cả dòng, vì dòng có thể nằm ở nhiều đợt giao.</summary>
    private static decimal EstimateOf(SalesOrderLine line, int crabs)
        => line.EstimatedValue > 0 && line.ConvertedCrabs > 0 ? line.EstimatedValue * crabs / line.ConvertedCrabs
            : line.PricePerKg * crabs * line.ConversionWeightG / 1000m;

    private async Task<bool> EvaluateLineCoreAsync(long trancheId, long lineId, CancellationToken ct)
    {
        var tl = await db.DeliveryTrancheLines.SingleOrDefaultAsync(x => x.TrancheId == trancheId && x.LineId == lineId, ct);
        if (tl is null || tl.ConvertedCrabs <= 0) return false;
        var tranche = await db.DeliveryTranches.SingleOrDefaultAsync(t => t.DeliveryRecordId == trancheId, ct);
        if (tranche is null || tranche.Status is not ("Planned" or "Allocated")) return false;
        var order = await db.SalesOrders.SingleAsync(o => o.OrderId == tranche.OrderId, ct);
        if (order.OrderType != "PreOrder" || order.SaleReason == Wholesale.SaleReason || !OrderStatus.Allocatable.Contains(order.Status))
            return false;

        var allocated = await db.InventoryAllocations.CountAsync(
            a => a.TrancheId == trancheId && a.LineId == lineId && a.ReleasedAt == null && a.Status == "Active", ct);
        var ordered = tl.ConvertedCrabs;
        if (allocated >= ordered) return false;

        var now = clock.GetUtcNow();
        var line = await db.SalesOrderLines.SingleAsync(l => l.SalesRecordId == lineId, ct);
        var missing = ordered - allocated;
        var orderEst = order.EstimatedValue ?? order.TotalAmount;
        var origDeposit = order.DepositAmount ?? 0;
        var missingEstValue = EstimateOf(line, missing);
        var cancelEstValue = EstimateOf(line, ordered);
        var credit = await ledger.DepositCreditAsync(order, ct);
        var otherOpenLines = await db.DeliveryTrancheLines.AnyAsync(
            x => x.ConvertedCrabs > 0 && !(x.TrancheId == trancheId && x.LineId == lineId)
                 && db.DeliveryTranches.Any(t => t.DeliveryRecordId == x.TrancheId && t.OrderId == order.OrderId && t.Status != "Cancelled"), ct);

        // Nếu 0 con đúng size: tự huỷ dòng ngay & hoàn cọc theo tỷ trọng (không tạo chuyến rỗng), vẫn gửi cảnh báo/thông báo cho NĐT.
        if (allocated == 0)
        {
            var existingPending = await db.ShortageResponses.SingleOrDefaultAsync(
                s => s.TrancheId == trancheId && s.LineId == lineId && s.Status == "Pending", ct);
            var refundAmount = SalesLedger.ProportionalDepositRefund(origDeposit, orderEst, cancelEstValue, credit, !otherOpenLines);
            long? instId = null;
            if (refundAmount > 0)
            {
                var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
                var inst = await refunds.CreateRefundAsync(account.BatchRecordId, refundAmount, null, order.OrderId,
                    $"Hoàn cọc dòng thiếu 100% (0/{ordered} con) đơn {order.OrderNo}", now, ct);
                instId = inst.PaymentRecordId;
            }
            if (existingPending is not null)
            {
                existingPending.OrderedCrabs = ordered;
                existingPending.AllocatedCrabs = 0;
                existingPending.MissingCrabs = ordered;
                existingPending.EstimatedRefundAccept = refundAmount;
                existingPending.EstimatedRefundCancel = refundAmount;
                existingPending.Status = "AutoCancelledZero";
                existingPending.RespondedAt = now;
                existingPending.Note = "Tự huỷ do 0 con đúng size sau QC, hoàn cọc theo tỷ trọng.";
                existingPending.RefundAmount = refundAmount;
                existingPending.RefundInstructionId = instId;
                existingPending.Version++;
            }
            else
            {
                db.ShortageResponses.Add(new ShortageResponse
                {
                    BatchId = order.BatchId,
                    OrderId = order.OrderId,
                    TrancheId = trancheId,
                    LineId = lineId,
                    Version = 1,
                    OrderedCrabs = ordered,
                    AllocatedCrabs = 0,
                    MissingCrabs = ordered,
                    EstimatedRefundAccept = refundAmount,
                    EstimatedRefundCancel = refundAmount,
                    Status = "AutoCancelledZero",
                    IssuedAt = now,
                    ExpiresAt = now,
                    RespondedAt = now,
                    Note = "Tự huỷ do 0 con đúng size sau QC, hoàn cọc theo tỷ trọng.",
                    RefundAmount = refundAmount,
                    RefundInstructionId = instId,
                });
            }

            await CancelLineAndMaybeTrancheAsync(tranche, tl, order, now, "Không còn con đúng size sau QC (0 con)", ct);
            await db.SaveChangesAsync(ct);
            await ledger.FinalizeIfDoneAsync(order, now, ct);
            if (alerts is not null)
                await alerts.RaiseAsync(order.BatchId, AlertType.MilestoneDelay, AlertSeverity.Medium,
                    $"Đơn bao tiêu {order.OrderNo} đợt {tranche.Seq} thiếu toàn bộ (0/{ordered} con). Đã tự huỷ dòng và lập hoàn cọc {refundAmount:N0} đ.",
                    TimeSpan.FromHours(12), ct);
            await audit.WriteAsync("shortage_response", lineId, "auto_cancel_zero_size", null,
                new { order.OrderNo, trancheId, lineId, ordered, refundAmount }, now, ct);
            return true;
        }

        // Trường hợp 1..(ordered-1) con: tạo hoặc cập nhật yêu cầu Pending (không nhân đôi).
        var estAccept = SalesLedger.ProportionalDepositRefund(origDeposit, orderEst, missingEstValue, credit, false);
        var estCancel = SalesLedger.ProportionalDepositRefund(origDeposit, orderEst, cancelEstValue, credit, !otherOpenLines);
        var replyHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.ShortageReplyHours, DefaultReplyHours, now, ct);

        var pending = await db.ShortageResponses.SingleOrDefaultAsync(
            s => s.TrancheId == trancheId && s.LineId == lineId && s.Status == "Pending", ct);
        if (pending is not null)
        {
            if (pending.OrderedCrabs == ordered && pending.AllocatedCrabs == allocated
                && pending.EstimatedRefundAccept == estAccept && pending.EstimatedRefundCancel == estCancel)
                return false;
            pending.OrderedCrabs = ordered;
            pending.AllocatedCrabs = allocated;
            pending.MissingCrabs = missing;
            pending.EstimatedRefundAccept = estAccept;
            pending.EstimatedRefundCancel = estCancel;
            pending.Version++;
            pending.ExpiresAt = now.AddHours(replyHours);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("shortage_response", pending.ShortageId, "update_shortage_pending", null,
                new { pending.OrderedCrabs, pending.AllocatedCrabs, pending.MissingCrabs, pending.Version, pending.ExpiresAt }, now, ct);
            return true;
        }

        var row = new ShortageResponse
        {
            BatchId = order.BatchId,
            OrderId = order.OrderId,
            TrancheId = trancheId,
            LineId = lineId,
            Version = 1,
            OrderedCrabs = ordered,
            AllocatedCrabs = allocated,
            MissingCrabs = missing,
            EstimatedRefundAccept = estAccept,
            EstimatedRefundCancel = estCancel,
            Status = "Pending",
            IssuedAt = now,
            ExpiresAt = now.AddHours(replyHours),
        };
        db.ShortageResponses.Add(row);
        await db.SaveChangesAsync(ct);
        if (alerts is not null)
            await alerts.RaiseAsync(order.BatchId, AlertType.MilestoneDelay, AlertSeverity.Medium,
                $"Đơn bao tiêu {order.OrderNo} đợt {tranche.Seq} chỉ có {allocated}/{ordered} con đúng size. NĐT có {replyHours} giờ để chọn nhận phần có hoặc huỷ dòng.",
                TimeSpan.FromHours(12), ct);
        await audit.WriteAsync("shortage_response", row.ShortageId, "issue_shortage_response", null,
            new { order.OrderNo, trancheId, lineId, ordered, allocated, missing, row.ExpiresAt, estAccept, estCancel }, now, ct);
        return true;
    }

    public async Task<IReadOnlyList<ShortageResponseDto>> ListForOrderAsync(string orderNo, CancellationToken ct)
    {
        var order = await db.SalesOrders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNo == orderNo, ct)
                    ?? throw new NotFoundException("preorder.not_found", "Không tìm thấy đơn.");
        if (order.CustomerId != me.UserId && !me.IsInRole(Roles.PlatformAdmin))
        {
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == order.BatchId, ct);
            await access.RequireOperatorOrAdminReadAsync(batch, ct);
        }
        return await ProjectAsync(db.ShortageResponses.AsNoTracking().Where(s => s.OrderId == order.OrderId), ct);
    }

    public async Task<IReadOnlyList<ShortageResponseDto>> ListForBatchAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        return await ProjectAsync(db.ShortageResponses.AsNoTracking().Where(s => s.BatchId == batch.BatchId), ct);
    }

    private async Task<IReadOnlyList<ShortageResponseDto>> ProjectAsync(IQueryable<ShortageResponse> query, CancellationToken ct)
    {
        var rows = await query.OrderByDescending(s => s.IssuedAt).ThenByDescending(s => s.ShortageId).ToListAsync(ct);
        if (rows.Count == 0) return [];
        var batchIds = rows.Select(r => r.BatchId).Distinct().ToList();
        var orderIds = rows.Select(r => r.OrderId).Distinct().ToList();
        var trancheIds = rows.Select(r => r.TrancheId).Distinct().ToList();
        var lineIds = rows.Select(r => r.LineId).Distinct().ToList();

        var batches = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, b => b.BatchCode, ct);
        var orders = await db.SalesOrders.AsNoTracking().Where(o => orderIds.Contains(o.OrderId)).ToDictionaryAsync(o => o.OrderId, o => o.OrderNo, ct);
        var tranches = await db.DeliveryTranches.AsNoTracking().Where(t => trancheIds.Contains(t.DeliveryRecordId)).ToDictionaryAsync(t => t.DeliveryRecordId, t => t.Seq, ct);
        var lines = await db.SalesOrderLines.AsNoTracking().Include(l => l.Spec).Where(l => lineIds.Contains(l.SalesRecordId))
            .ToDictionaryAsync(l => l.SalesRecordId, l => (l.Spec.SpecCode, l.Spec.Name), ct);

        return rows.Select(r =>
        {
            var spec = lines.GetValueOrDefault(r.LineId, ("", ""));
            return new ShortageResponseDto(
                r.ShortageId,
                batches.GetValueOrDefault(r.BatchId, ""),
                orders.GetValueOrDefault(r.OrderId, ""),
                r.TrancheId,
                tranches.GetValueOrDefault(r.TrancheId, (byte)1),
                r.LineId,
                spec.Item1,
                spec.Item2,
                r.Version,
                r.OrderedCrabs,
                r.AllocatedCrabs,
                r.MissingCrabs,
                (long)r.EstimatedRefundAccept,
                (long)r.EstimatedRefundCancel,
                r.Status,
                r.IssuedAt,
                r.ExpiresAt,
                r.RespondedAt,
                r.Note,
                (long)r.RefundAmount,
                r.RefundInstructionId);
        }).ToList();
    }

    public async Task<ShortageResponseDto> RespondAsync(string orderNo, long shortageId, ShortageRespondRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var row = await db.ShortageResponses
                .FromSqlInterpolated($"SELECT * FROM dbo.shortage_response WITH (UPDLOCK, HOLDLOCK) WHERE shortage_id = {shortageId}")
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("shortage.not_found", "Không tìm thấy yêu cầu phản hồi thiếu size.");
            var order = await db.SalesOrders
                .FromSqlInterpolated($"SELECT * FROM dbo.sales_order WITH (UPDLOCK, HOLDLOCK) WHERE order_id = {row.OrderId}")
                .SingleAsync(ct);
            if (order.OrderNo != orderNo)
                throw new NotFoundException("shortage.not_found", "Yêu cầu không thuộc đơn hàng này.");
            if (order.CustomerId != me.UserId)
                throw new ForbiddenException("shortage.not_owner", "Chỉ người đặt đơn bao tiêu mới được phản hồi.");

            if (!string.IsNullOrWhiteSpace(req.IdempotencyKey) && string.Equals(row.IdempotencyKey, req.IdempotencyKey.Trim(), StringComparison.Ordinal))
                return;
            if (row.Status != "Pending")
                throw new ConflictException("shortage.already_closed", "Yêu cầu thiếu size đã được xử lý hoặc đã hết hạn.");
            if (row.Version != req.Version)
                throw new ConflictException("shortage.version_conflict", "Yêu cầu đã thay đổi phiên bản, vui lòng tải lại.");

            var now = clock.GetUtcNow();
            // Đúng hoặc quá hạn 24 giờ: ưu tiên hết hạn (nhả cua & hoàn cọc dòng bị thiếu, không phạt).
            if (now >= row.ExpiresAt)
            {
                await CancelOrExpireAsync(row, order, "Expired", "Hết hạn 24 giờ phản hồi thiếu size", me.UserId, now, req.IdempotencyKey, ct);
                return;
            }

            if (req.Action == "Cancel")
            {
                await CancelOrExpireAsync(row, order, "CancelledByBuyer", req.Note?.Trim() ?? "Nhà đầu tư huỷ dòng bị thiếu", me.UserId, now, req.IdempotencyKey, ct);
                return;
            }

            // AcceptPartial: chốt số lượng dòng xuống đúng số con hiện đang giữ, hoàn cọc phần thiếu, không kiểm min order.
            var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == row.TrancheId, ct);
            var tl = await db.DeliveryTrancheLines.SingleAsync(x => x.TrancheId == row.TrancheId && x.LineId == row.LineId, ct);
            var currentAllocated = await db.InventoryAllocations.CountAsync(
                a => a.TrancheId == row.TrancheId && a.LineId == row.LineId && a.ReleasedAt == null && a.Status == "Active", ct);
            if (currentAllocated <= 0)
                throw new ConflictException("shortage.stock_changed", "Số con giữ hiện đã thay đổi về 0. Vui lòng tải lại.");

            var line = await db.SalesOrderLines.SingleAsync(l => l.SalesRecordId == row.LineId, ct);
            var missingNow = Math.Max(0, tl.ConvertedCrabs - currentAllocated);
            var orderEst = order.EstimatedValue ?? order.TotalAmount;
            var origDeposit = order.DepositAmount ?? 0;
            var refundAmount = SalesLedger.ProportionalDepositRefund(origDeposit, orderEst, EstimateOf(line, missingNow), await ledger.DepositCreditAsync(order, ct), false);

            tl.ConvertedCrabs = currentAllocated;
            if (tl.QtyCrabs.HasValue) tl.QtyCrabs = currentAllocated;
            if (tl.QtyKg.HasValue) tl.QtyKg = decimal.Round(currentAllocated * line.ConversionWeightG / 1000m, 3);

            long? instId = null;
            if (refundAmount > 0)
            {
                var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
                var inst = await refunds.CreateRefundAsync(account.BatchRecordId, refundAmount, null, order.OrderId,
                    $"Hoàn cọc {missingNow} con thiếu (nhận {currentAllocated}/{row.OrderedCrabs}) đơn {order.OrderNo}", now, ct);
                instId = inst.PaymentRecordId;
            }

            row.AllocatedCrabs = currentAllocated;
            row.MissingCrabs = missingNow;
            row.Status = "AcceptedPartial";
            row.RespondedAt = now;
            row.RespondedBy = me.UserId;
            row.Note = req.Note?.Trim();
            row.RefundAmount = refundAmount;
            row.RefundInstructionId = instId;
            row.IdempotencyKey = req.IdempotencyKey?.Trim();
            row.Version++;

            // Nếu giờ hẹn cũ đã qua do chờ phản hồi 24 giờ, không quy lỗi NĐT — đẩy đề nghị đổi lịch nhẹ nhàng.
            if (tranche.PromisedAt is { } promised && promised <= now.AddHours(DeliveryService.MinimumNoticeHours))
            {
                // Chưa chốt lại giờ sau phân hạng thì đây là lần chốt đầu tiên: 10 giờ sáng gần nhất mà nhà đầu tư vẫn đủ hạn trả lời.
                var first = tranche.ScheduleConfirmedAt == null;
                var earliest = now.AddHours(DeliveryService.ScheduleReplyHours + DeliveryService.MinimumNoticeHours).ToOffset(TimeSpan.FromHours(7));
                var morning = new DateTimeOffset(earliest.Date.AddHours(10), earliest.Offset);
                tranche.ProposedAt = !first ? now.AddHours(DeliveryService.MinimumNoticeHours + 1) : morning >= earliest ? morning : morning.AddDays(1);
                tranche.ScheduleReplyDueAt = first ? now.AddHours(DeliveryService.ScheduleReplyHours) : null;
                tranche.ScheduleVersion = Guid.NewGuid();
                tranche.ScheduleReason = "Cập nhật giờ giao sau khi xác nhận nhận phần đủ size (không phạt).";
            }
            tranche.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await allocations.RefreshTrancheAsync(tranche.DeliveryRecordId, ct);
            await audit.WriteAsync("shortage_response", row.ShortageId, "accept_partial_shortage", null,
                new { order.OrderNo, accepted = currentAllocated, missing = missingNow, refundAmount, row.Version }, now, ct);
        }, ct, IsolationLevel.Serializable);

        var items = await ProjectAsync(db.ShortageResponses.AsNoTracking().Where(s => s.ShortageId == shortageId), ct);
        return items.Single();
    }

    public async Task<int> ExpireOverdueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await db.ShortageResponses.AsNoTracking()
            .Where(s => s.Status == "Pending" && s.ExpiresAt <= now)
            .Select(s => s.ShortageId).ToListAsync(ct);
        var processed = 0;
        foreach (var id in ids)
        {
            var done = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var row = await db.ShortageResponses
                    .FromSqlInterpolated($"SELECT * FROM dbo.shortage_response WITH (UPDLOCK, HOLDLOCK) WHERE shortage_id = {id}")
                    .SingleOrDefaultAsync(ct);
                if (row is null || row.Status != "Pending" || row.ExpiresAt > clock.GetUtcNow()) return false;
                var order = await db.SalesOrders
                    .FromSqlInterpolated($"SELECT * FROM dbo.sales_order WITH (UPDLOCK, HOLDLOCK) WHERE order_id = {row.OrderId}")
                    .SingleAsync(ct);
                await CancelOrExpireAsync(row, order, "Expired", "Hết hạn 24 giờ phản hồi thiếu size", null, clock.GetUtcNow(), null, ct);
                return true;
            }, ct, IsolationLevel.Serializable);
            if (done) processed++;
        }
        return processed;
    }

    private async Task CancelOrExpireAsync(
        ShortageResponse row, SalesOrder order, string status, string reason, long? actorId,
        DateTimeOffset now, string? idemKey, CancellationToken ct)
    {
        var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == row.TrancheId, ct);
        var tl = await db.DeliveryTrancheLines.SingleAsync(x => x.TrancheId == row.TrancheId && x.LineId == row.LineId, ct);
        var line = await db.SalesOrderLines.SingleAsync(l => l.SalesRecordId == row.LineId, ct);

        var otherOpenLines = await db.DeliveryTrancheLines.AnyAsync(
            x => x.ConvertedCrabs > 0 && !(x.TrancheId == row.TrancheId && x.LineId == row.LineId)
                 && db.DeliveryTranches.Any(t => t.DeliveryRecordId == x.TrancheId && t.OrderId == order.OrderId && t.Status != "Cancelled"), ct);
        var orderEst = order.EstimatedValue ?? order.TotalAmount;
        var origDeposit = order.DepositAmount ?? 0;
        var cancelEst = EstimateOf(line, tl.ConvertedCrabs);
        var refundAmount = SalesLedger.ProportionalDepositRefund(origDeposit, orderEst, cancelEst, await ledger.DepositCreditAsync(order, ct), !otherOpenLines);

        long? instId = null;
        if (refundAmount > 0)
        {
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == order.BatchId, ct);
            var inst = await refunds.CreateRefundAsync(account.BatchRecordId, refundAmount, null, order.OrderId,
                $"Hoàn cọc dòng bị huỷ do thiếu size ({reason}) đơn {order.OrderNo}", now, ct);
            instId = inst.PaymentRecordId;
        }

        await CancelLineAndMaybeTrancheAsync(tranche, tl, order, now, reason, ct);
        row.Status = status;
        row.RespondedAt = now;
        row.RespondedBy = actorId;
        row.Note = reason.Length > 300 ? reason[..300] : reason;
        row.RefundAmount = refundAmount;
        row.RefundInstructionId = instId;
        row.IdempotencyKey = idemKey?.Trim();
        row.Version++;

        await db.SaveChangesAsync(ct);
        await ledger.FinalizeIfDoneAsync(order, now, ct);
        await audit.WriteAsync("shortage_response", row.ShortageId, status == "Expired" ? "expire_shortage_response" : "cancel_shortage_line",
            null, new { order.OrderNo, row.TrancheId, row.LineId, refundAmount, row.Version }, now, ct);
    }

    private async Task CancelLineAndMaybeTrancheAsync(
        DeliveryTranche tranche, DeliveryTrancheLine tl, SalesOrder order, DateTimeOffset now, string reason, CancellationToken ct)
    {
        var held = await db.InventoryAllocations
            .Where(a => a.TrancheId == tranche.DeliveryRecordId && a.LineId == tl.LineId && a.ReleasedAt == null)
            .ToListAsync(ct);
        foreach (var alloc in held)
            await allocations.ReleaseAsync(alloc, reason, ct);

        db.DeliveryTrancheLines.Remove(tl);
        await db.SaveChangesAsync(ct);

        var remainingActive = await db.DeliveryTrancheLines
            .AnyAsync(x => x.TrancheId == tranche.DeliveryRecordId && x.ConvertedCrabs > 0, ct);
        if (!remainingActive)
        {
            await db.Shipments.Where(s => s.TrancheId == tranche.DeliveryRecordId && s.Status == "Scheduled")
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Cancelled").SetProperty(s => s.UpdatedAt, now), ct);
            tranche.Status = "Cancelled";
            tranche.UpdatedAt = now;
        }
        else
        {
            await allocations.RefreshTrancheAsync(tranche.DeliveryRecordId, ct);
        }
    }
}

[ApiController]
[Authorize]
public sealed class OfftakeShortageController(OfftakeShortageService shortages) : ControllerBase
{
    [HttpGet("api/preorders/{orderNo}/shortages")]
    [EndpointSummary("Danh sách yêu cầu phản hồi thiếu size 24 giờ của đơn bao tiêu (Việc 3A)")]
    public Task<IReadOnlyList<ShortageResponseDto>> ForOrder(string orderNo, CancellationToken ct)
        => shortages.ListForOrderAsync(orderNo, ct);

    [HttpPost("api/preorders/{orderNo}/shortages/{shortageId:long}/respond"), Authorize(Policy = Policies.Customer)]
    [Notifies(Notice.OfftakeShortageAnswered, "orderNo")]
    [EndpointSummary("Nhà đầu tư chọn nhận phần có hoặc huỷ dòng bị thiếu (Việc 3A)")]
    public Task<ShortageResponseDto> Respond(string orderNo, long shortageId, ShortageRespondRequest req, CancellationToken ct)
        => shortages.RespondAsync(orderNo, shortageId, req, ct);

    [HttpGet("api/batches/{batchCode}/shortages")]
    [EndpointSummary("Danh sách yêu cầu phản hồi thiếu size của một Lô")]
    public Task<IReadOnlyList<ShortageResponseDto>> ForBatch(string batchCode, CancellationToken ct)
        => shortages.ListForBatchAsync(batchCode, ct);
}
