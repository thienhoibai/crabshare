using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed record ScheduleChangeRequest(DateTimeOffset ProposedAt, [Required, StringLength(300, MinimumLength = 3)] string Reason);
public sealed record ScheduleReplyRequest(Guid Version, bool Accept);

public sealed partial class DeliveryService
{
    internal const int MinimumNoticeHours = 3;
    internal const int DefaultMaxEarlyHours = 12;

    /// <summary>Giờ khách hẹn nhận; đơn cũ chưa chốt giờ thì tính 10:00 ngày giao.</summary>
    private static DateTimeOffset AppointmentOf(DeliveryTranche t) => t.PromisedAt ?? new DateTimeOffset(t.DueDate.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7));

    private async Task<TimeSpan> MaxEarlyDispatchAsync(DateTimeOffset now, CancellationToken ct)
        => TimeSpan.FromHours((double)await parameters.GetOrDefaultAsync(ParamKeys.DispatchMaxEarlyHours, DefaultMaxEarlyHours, now, ct));

    /// <summary>Không xuất hàng quá sớm so với giờ hẹn. Muốn giao sớm hơn thì đề nghị đổi lịch và khách phải đồng ý.</summary>
    private async Task RequireDepartureNotTooEarlyAsync(DateTimeOffset appointment, DateTimeOffset departure, DateTimeOffset now, CancellationToken ct)
    {
        var early = await MaxEarlyDispatchAsync(now, ct);
        if (departure >= appointment - early) return;
        static string Vn(DateTimeOffset at) => at.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        throw new BusinessRuleException("delivery.too_early",
            $"Khách hẹn nhận lúc {Vn(appointment)}. Chỉ được xuất hàng trong {early.TotalHours:0} giờ trước giờ hẹn, sớm nhất là {Vn(appointment - early)}. Muốn giao sớm hơn, hãy đề nghị đổi lịch và chờ khách đồng ý.");
    }

    public async Task ProposeScheduleAsync(long id, ScheduleChangeRequest request, CancellationToken ct)
    {
        var notice = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (t, order, batch) = await LoadTrancheAsync(id, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (!OrderStatus.Allocatable.Contains(order.Status) || t.Status is not ("Planned" or "Allocated") ||
                await db.Shipments.AnyAsync(s => s.TrancheId == id && s.Status == "Dispatched", ct))
                throw new ConflictException("schedule.closed", "Đợt này không còn mở để đổi lịch.");
            var old = AppointmentOf(t);
            if (request.ProposedAt < clock.GetUtcNow().AddHours(MinimumNoticeHours) || request.ProposedAt == old || string.IsNullOrWhiteSpace(request.Reason))
                throw new BusinessRuleException("schedule.time", "Chọn giờ giao mới cách hiện tại ít nhất 3 giờ và ghi lý do.");
            if (SellingPolicy.IsWholesaleOrder(order))
            {
                var window = await WholesaleReceiveWindowAsync(clock.GetUtcNow(), ct);
                if (Wholesale.ReceiveTimeProblem(request.ProposedAt, window.OpenHour, window.CloseHour, window.MinuteStep) is { } timeProblem)
                    throw new BusinessRuleException("wholesale.receive_window", timeProblem);
                var maxHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleMaxReceiveHours, SellingPolicy.DefaultWholesaleMaxReceiveHours, clock.GetUtcNow(), ct);
                var maxReceiveAt = SellingPolicy.MaxWholesaleReceiveAt(order, maxHours);
                if (request.ProposedAt > maxReceiveAt)
                    throw new BusinessRuleException("wholesale.receive_too_late",
                        $"Đổi lịch đơn sỉ không được vượt quá {maxHours} giờ kể từ lúc tạo đơn gốc ({maxReceiveAt.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}).");
            }
            if (request.ProposedAt < old) await RequireReadyForEarlyDeliveryAsync(id, ct);
            t.PromisedAt = old;
            t.ProposedAt = request.ProposedAt;
            t.ScheduleVersion = Guid.NewGuid();
            t.ScheduleReason = request.Reason.Trim();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("delivery_tranche", id, "schedule_proposed", new { old }, new { t.ProposedAt, t.ScheduleReason }, ct);
            return (order.CustomerId, order.OrderNo, t.Seq);
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier != null)
            await emailNotifier.NotifyScheduleAsync(notice.CustomerId, notice.OrderNo, notice.Seq, request.ProposedAt, ct);
    }

    private async Task<(int OpenHour, int CloseHour, int MinuteStep)> WholesaleReceiveWindowAsync(DateTimeOffset now, CancellationToken ct)
        => ((int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleReceiveOpenHour, Wholesale.FallbackReceiveOpenHour, now, ct),
            (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleReceiveCloseHour, Wholesale.FallbackReceiveCloseHour, now, ct),
            (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleReceiveMinuteStep, Wholesale.FallbackReceiveMinuteStep, now, ct));

    private async Task RequireReadyForEarlyDeliveryAsync(long id, CancellationToken ct)
    {
        var weighed = await (from a in db.InventoryAllocations join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
            where a.TrancheId == id && a.Status == "Active" && a.ReleasedAt == null && d.IsCurrent && d.Status == "Approved"
            group d by a.LineId into g select new { LineId = g.Key, Count = g.Count(), Kg = g.Sum(x => x.WeightG ?? 0) / 1000m }).ToListAsync(ct);
        foreach (var ordered in await PortionsAsync(id, ct))
        {
            var ready = weighed.FirstOrDefault(x => x.LineId == ordered.LineId);
            if (ready == null || ordered.Crabs > ready.Count || ordered.Kg > ready.Kg)
                throw new ConflictException("schedule.not_ready", "Chỉ đề nghị giao sớm khi đã phân bổ đủ cua đạt cho đợt này.");
        }
    }

    public async Task ReplyScheduleAsync(long id, ScheduleReplyRequest request, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (t, order, _) = await LoadTrancheAsync(id, ct);
            if (order.CustomerId != me.UserId) throw new ForbiddenException("schedule.owner", "Chỉ người đặt đơn được trả lời.");
            if (t.ProposedAt is not { } proposed || t.ScheduleVersion != request.Version || t.Status is not ("Planned" or "Allocated") || !OrderStatus.Allocatable.Contains(order.Status))
                throw new ConflictException("schedule.changed", "Đề nghị đã thay đổi hoặc đợt đã đóng. Hãy tải lại lịch.");
            var now = clock.GetUtcNow();
            if (request.Accept && proposed <= now) throw new ConflictException("schedule.expired", "Giờ giao mới đã qua.");
            if (request.Accept && SellingPolicy.IsWholesaleOrder(order))
            {
                var maxHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleMaxReceiveHours, SellingPolicy.DefaultWholesaleMaxReceiveHours, now, ct);
                var maxReceiveAt = SellingPolicy.MaxWholesaleReceiveAt(order, maxHours);
                if (proposed > maxReceiveAt)
                    throw new BusinessRuleException("wholesale.receive_too_late",
                        $"Lịch giao đơn sỉ vượt quá {maxHours} giờ kể từ lúc tạo đơn gốc ({maxReceiveAt.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}).");
            }
            var old = t.PromisedAt!.Value;
            if (request.Accept)
            {
                if (proposed < old) await RequireReadyForEarlyDeliveryAsync(id, ct);
                t.ScheduleCheckAt = null;
                t.PromisedAt = proposed;
                t.DueDate = DateOnly.FromDateTime(proposed.ToOffset(TimeSpan.FromHours(7)).DateTime);
                var maxLead = await MaxEarlyDispatchAsync(now, ct);
                foreach (var shipment in await db.Shipments.Where(s => s.TrancheId == id && s.Status == "Scheduled").ToListAsync(ct))
                {
                    var lead = old > shipment.ScheduledAt ? old - shipment.ScheduledAt : proposed - now;
                    if (lead > maxLead) lead = maxLead;
                    shipment.ScheduledAt = proposed - lead < now ? now : proposed - lead;
                }
            }
            else if (proposed > old)
            {
                t.Status = "Cancelled";
                await db.Shipments.Where(s => s.TrancheId == id && s.Status == "Scheduled")
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, "Cancelled"), ct);
                var held = await db.InventoryAllocations.Where(a => a.TrancheId == id && a.ReleasedAt == null).ToListAsync(ct);
                foreach (var allocation in held)
                    await allocations.ReleaseAsync(allocation, "Trại không kịp lịch đã xác nhận", ct);
                t.Status = "Cancelled";
                await db.SaveChangesAsync(ct);
                var releasedIds = held.Select(a => a.CrabUnitId).ToList();
                var decisions = await db.GradeDecisions.Where(d => releasedIds.Contains(d.CrabUnitId) && d.IsCurrent && d.Status == "Approved" &&
                    db.CrabUnits.Any(c => c.CrabUnitId == d.CrabUnitId && c.InventoryStatus == "Graded")).ToListAsync(ct);
                foreach (var decision in decisions) await allocations.OnApprovedAsync(decision, ct);
                var portions = await PortionsAsync(id, ct);
                var value = portions.Sum(p => (p.Kg ?? (p.Crabs.GetValueOrDefault() * p.ConversionG / 1000m)) * p.Price);
                await ledger.RefundLateTrancheAsync(order, t, value, now, ct);
            }
            t.ProposedAt = null;
            t.ScheduleVersion = null;
            t.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            if (t.Status == "Cancelled") await ledger.FinalizeIfDoneAsync(order, now, ct);
            await audit.WriteAsync("delivery_tranche", id, "schedule_replied", new { old, proposed }, new { request.Accept, t.Status, t.ScheduleRefund }, ct);
        }, ct, IsolationLevel.Serializable);
    }
}
