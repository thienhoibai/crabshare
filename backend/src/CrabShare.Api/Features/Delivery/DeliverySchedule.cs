using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

public sealed record ScheduleChangeRequest(DateTimeOffset ProposedAt, [Required, StringLength(300, MinimumLength = 3)] string Reason);
/// <param name="ChosenAt">Nhà đầu tư không đồng ý giờ chốt lại sau phân hạng thì chọn giờ khác ở đây.</param>
public sealed record ScheduleReplyRequest(Guid Version, bool Accept, DateTimeOffset? ChosenAt = null);

public sealed partial class DeliveryService
{
    internal const int MinimumNoticeHours = 3;
    internal const int DefaultMaxEarlyHours = 12;
    /// <summary>Nhà đầu tư có chừng này giờ để trả lời giờ giao chốt lại sau phân hạng (như lịch giao cua được chia, chốt 19/12/2026).</summary>
    internal const int ScheduleReplyHours = 24;
    /// <summary>Nhà đầu tư chọn giờ khác thì trong khoảng này kể từ giờ trại đề nghị.</summary>
    internal const int ChooseWithinHours = 48;

    /// <summary>Giờ khách hẹn nhận; đơn cũ chưa chốt giờ thì tính 10:00 ngày giao.</summary>
    private static DateTimeOffset AppointmentOf(DeliveryTranche t) => t.PromisedAt ?? new DateTimeOffset(t.DueDate.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7));

    private async Task<TimeSpan> MaxEarlyDispatchAsync(DateTimeOffset now, CancellationToken ct)
        => TimeSpan.FromHours((double)await parameters.GetOrDefaultAsync(ParamKeys.DispatchMaxEarlyHours, DefaultMaxEarlyHours, now, ct));

    /// <summary>Không xuất hàng quá sớm so với giờ hẹn. Muốn giao sớm hơn thì đề nghị đổi lịch và khách phải đồng ý.</summary>
    private async Task RequireDepartureNotTooEarlyAsync(DateTimeOffset appointment, DateTimeOffset departure, DateTimeOffset now, CancellationToken ct)
    {
        var early = await MaxEarlyDispatchAsync(now, ct);
        if (departure >= appointment - early) return;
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
                await RequireWholesaleRescheduleAsync(order, old, request.ProposedAt, ct);
            }
            if (request.ProposedAt < old) await RequireReadyForEarlyDeliveryAsync(id, ct);
            var replyDue = await FirstTimeReplyDueAsync(t, order, batch, old, request.ProposedAt, ct);
            t.PromisedAt = old;
            t.ProposedAt = request.ProposedAt;
            t.ScheduleReplyDueAt = replyDue;
            t.ScheduleVersion = Guid.NewGuid();
            t.ScheduleReason = request.Reason.Trim();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("delivery_tranche", id, "schedule_proposed", new { old }, new { t.ProposedAt, t.ScheduleReason, t.ScheduleReplyDueAt }, ct);
            return (order.CustomerId, order.OrderNo, t.Seq);
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier != null)
            await emailNotifier.NotifyScheduleAsync(notice.CustomerId, notice.OrderNo, notice.Seq, request.ProposedAt, ct);
    }

    /// <summary>
    /// Đơn bao tiêu hẹn giờ từ lúc góp vốn, chưa biết ngày thu hoạch. Lần đầu trại chốt lại giờ sau phân hạng vì thế không phải lỗi của trại:
    /// nhà đầu tư đồng ý hoặc chọn giờ khác, không được huỷ để lấy lại cọc. Trả về hạn trả lời; null khi là đổi lịch thường (từ chối thì hoàn cọc),
    /// gồm cả khi trại để quá hạn chốt giờ rồi mới đề nghị.
    /// </summary>
    private async Task<DateTimeOffset?> FirstTimeReplyDueAsync(DeliveryTranche t, SalesOrder order, Batch batch, DateTimeOffset old, DateTimeOffset proposed, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (proposed <= old || !DeliveryLateness.IsOfftake(order) || t.ScheduleConfirmedAt != null) return null;
        if (batch.SellingStartedAt == null)
            throw new BusinessRuleException("schedule.before_grading", "Lô chưa phân hạng xong nên chưa cần đổi giờ. Phân hạng xong, bạn chốt lại giờ giao với nhà đầu tư; trước đó hệ thống không tính trễ.");
        if (DeliveryLateness.IsFirstTime(t, now))
            throw new ConflictException("schedule.waiting_reply", $"Nhà đầu tư đang có hạn trả lời tới {Vn(t.ScheduleReplyDueAt!.Value)}. Không trả lời thì tính theo giờ bạn đã đề nghị.");
        if (DeliveryLateness.LateFrom(t, order, batch, await DeliveryLateness.GraceAsync(parameters, now, ct)) <= now) return null;
        if (proposed < now.AddHours(ScheduleReplyHours + MinimumNoticeHours))
            throw new BusinessRuleException("schedule.reply_time", $"Chọn giờ từ {Vn(now.AddHours(ScheduleReplyHours + MinimumNoticeHours))} trở đi: nhà đầu tư có {ScheduleReplyHours} giờ để trả lời.");
        if (await LatestOfftakeTimeAsync(batch, ct) is { } latest && proposed > latest)
            throw new BusinessRuleException("schedule.after_sales", $"Giờ giao đơn bao tiêu muộn nhất là {Vn(latest)}, trước khi nhà đầu tư biểu quyết cua còn lại.");
        return now.AddHours(ScheduleReplyHours);
    }

    /// <summary>Đơn bao tiêu phải giao xong trước khi mở biểu quyết cua còn lại (chốt 19/12/2026).</summary>
    private async Task<DateTimeOffset?> LatestOfftakeTimeAsync(Batch batch, CancellationToken ct)
        => SellingPolicy.SalesCloseAt(batch) is { } close
            ? close.AddHours(-(double)await parameters.GetOrDefaultAsync(ParamKeys.SurplusVoteHours, 48m, close, ct)) : null;

    private static string Vn(DateTimeOffset at) => at.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Đơn sỉ nhận trong số giờ quy định kể từ lúc đặt. Trại không kịp thì được dời quá mốc đó một lần, thêm tối đa
    /// <see cref="ParamKeys.LateRescheduleExtraHours"/> so với giờ đang hẹn; khách vẫn phải đồng ý.
    /// </summary>
    private async Task RequireWholesaleRescheduleAsync(SalesOrder order, DateTimeOffset current, DateTimeOffset proposed, CancellationToken ct)
    {
        if (proposed <= current) return;
        var now = clock.GetUtcNow();
        var maxHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.WholesaleMaxReceiveHours, SellingPolicy.DefaultWholesaleMaxReceiveHours, now, ct);
        var extra = (int)await parameters.GetOrDefaultAsync(ParamKeys.LateRescheduleExtraHours, 24, now, ct);
        var cap = SellingPolicy.MaxWholesaleReceiveAt(order, maxHours);
        if (current > cap)
            throw new BusinessRuleException("wholesale.rescheduled_once",
                $"Đợt này đã dời quá {maxHours} giờ kể từ lúc đặt một lần nên không dời thêm được. Giao đúng giờ đã hẹn, hoặc xin huỷ đợt để khách nhận lại cọc.");
        var limit = current.AddHours(extra) > cap ? current.AddHours(extra) : cap;
        if (proposed > limit)
            throw new BusinessRuleException("wholesale.receive_too_late", $"Giờ mới muộn nhất là {limit.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}.");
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
            var (t, order, batch) = await LoadTrancheAsync(id, ct);
            if (order.CustomerId != me.UserId) throw new ForbiddenException("schedule.owner", "Chỉ người đặt đơn được trả lời.");
            if (t.ProposedAt is not { } proposed || t.ScheduleVersion != request.Version || t.Status is not ("Planned" or "Allocated") || !OrderStatus.Allocatable.Contains(order.Status))
                throw new ConflictException("schedule.changed", "Đề nghị đã thay đổi hoặc đợt đã đóng. Hãy tải lại lịch.");
            var now = clock.GetUtcNow();
            if (request.Accept && proposed <= now) throw new ConflictException("schedule.expired", "Giờ giao mới đã qua.");
            if (request.Accept && SellingPolicy.IsWholesaleOrder(order))
                await RequireWholesaleRescheduleAsync(order, t.PromisedAt!.Value, proposed, ct);
            var old = t.PromisedAt!.Value;
            var firstTime = t.ScheduleReplyDueAt != null;
            if (firstTime && !request.Accept)
            {
                proposed = await ChosenTimeAsync(batch, proposed, request.ChosenAt, now, ct);
                request = request with { Accept = true };
            }
            if (request.Accept)
            {
                if (proposed < old) await RequireReadyForEarlyDeliveryAsync(id, ct);
                await MoveAppointmentAsync(t, batch, proposed, now, ct);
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
            t.ScheduleReplyDueAt = null;
            t.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            if (t.Status == "Cancelled") await ledger.FinalizeIfDoneAsync(order, now, ct);
            await audit.WriteAsync("delivery_tranche", id, "schedule_replied", new { old, proposed }, new { request.Accept, request.ChosenAt, t.PromisedAt, t.Status, t.ScheduleRefund }, ct);
        }, ct, IsolationLevel.Serializable);
    }

    /// <summary>Giờ khác nhà đầu tư chọn thay cho giờ trại đề nghị: từ giờ đó tới 48 giờ sau, cua đã sẵn nên trại giao được.</summary>
    private async Task<DateTimeOffset> ChosenTimeAsync(Batch batch, DateTimeOffset proposed, DateTimeOffset? chosen, DateTimeOffset now, CancellationToken ct)
    {
        var until = proposed.AddHours(ChooseWithinHours);
        if (await LatestOfftakeTimeAsync(batch, ct) is { } latest && latest < until) until = latest > proposed ? latest : proposed;
        if (chosen is not { } at)
            throw new BusinessRuleException("schedule.choose_other", $"Đây là giờ chốt lại sau thu hoạch, không phải trại trễ hẹn. Bạn đồng ý, hoặc chọn giờ khác tới {Vn(until)}. Nếu không nhận nữa thì huỷ đơn và mất cọc.");
        if (at < proposed || at > until)
            throw new BusinessRuleException("schedule.choose_window", $"Chọn giờ nhận từ {Vn(proposed)} đến {Vn(until)}.");
        var window = await WholesaleReceiveWindowAsync(now, ct);
        if (at != proposed && Wholesale.ReceiveTimeProblem(at, window.OpenHour, window.CloseHour, window.MinuteStep) is { } problem)
            throw new BusinessRuleException("wholesale.receive_window", problem);
        return at;
    }

    /// <summary>Dời giờ hẹn sang giờ hai bên đã chốt, kéo theo giờ xuất của chuyến đã lập.</summary>
    private async Task MoveAppointmentAsync(DeliveryTranche t, Batch batch, DateTimeOffset at, DateTimeOffset now, CancellationToken ct)
    {
        var old = t.PromisedAt!.Value;
        t.ScheduleCheckAt = null;
        t.PromisedAt = at;
        if (batch.SellingStartedAt != null) t.ScheduleConfirmedAt = now;
        t.DueDate = DateOnly.FromDateTime(at.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var maxLead = await MaxEarlyDispatchAsync(now, ct);
        foreach (var shipment in await db.Shipments.Where(s => s.TrancheId == t.DeliveryRecordId && s.Status == "Scheduled").ToListAsync(ct))
        {
            var lead = old > shipment.ScheduledAt ? old - shipment.ScheduledAt : at - now;
            if (lead > maxLead) lead = maxLead;
            shipment.ScheduledAt = at - lead < now ? now : at - lead;
        }
    }

    /// <summary>Nhà đầu tư không trả lời giờ chốt lại sau phân hạng đúng hạn: theo giờ của trại. Gọi từ việc định kỳ.</summary>
    public async Task<int> SettleSilentSchedulesAsync(CancellationToken ct)
    {
        var due = clock.GetUtcNow();
        var ids = await db.DeliveryTranches.AsNoTracking().Where(t => t.ProposedAt != null && t.ScheduleReplyDueAt <= due && (t.Status == "Planned" || t.Status == "Allocated"))
            .Select(t => t.DeliveryRecordId).ToListAsync(ct);
        var count = 0;
        foreach (var id in ids)
            if (await db.InTransactionAsync(async () =>
                {
                    await audit.LockAsync(ct);
                    var (t, order, batch) = await LoadTrancheAsync(id, ct);
                    var now = clock.GetUtcNow();
                    if (t.ScheduleReplyDueAt is not { } by || by > now || DeliveryLateness.OpenProposal(t, now) is not { } proposed || !OrderStatus.Allocatable.Contains(order.Status)) return false;
                    var old = t.PromisedAt;
                    await MoveAppointmentAsync(t, batch, proposed, now, ct);
                    t.ProposedAt = null;
                    t.ScheduleVersion = null;
                    t.UpdatedAt = now; // giữ ScheduleReplyDueAt để biết là hệ thống chốt thay
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("delivery_tranche", id, "schedule_auto_accepted", new { old }, new { t.PromisedAt }, now, ct);
                    return true;
                }, ct, IsolationLevel.Serializable)) count++;
        return count;
    }
}
