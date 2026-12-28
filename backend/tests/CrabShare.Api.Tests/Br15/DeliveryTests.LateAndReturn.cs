using System.Net.Http.Headers;
using System.Text.Json;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Trại trễ hẹn, trại xin huỷ đợt, và cua khách không nhận phải về trại rồi mới bán lại (chốt 28/12/2026).</summary>
public sealed partial class DeliveryTests
{
    private static MultipartFormDataContent PhotoForm()
    {
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("proof"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        return new MultipartFormDataContent { { photo, "Photo", "proof.jpg" } };
    }

    /// <summary>Đơn 10 con đã phân hạng đủ, Lô đang bán; chia hai đợt 5 con khi <paramref name="split"/>.</summary>
    private async Task<(Setup S, long[] Tranches, IReadOnlyList<string> Crabs)> GradedOrderAsync(bool split = false)
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        if (split) await SplitForDeliveryAsync(s, 5, cancelRest: false);
        var codes = await ReceiveAsync(s.Batch, 10);
        foreach (var c in codes) await GradeAsync(s, c, LSpecial);
        await using var db = f.OpenDb();
        Assert.Equal("Selling", await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).Select(b => b.Status).SingleAsync());
        var ids = await db.DeliveryTranches.Where(t => db.SalesOrders.Any(o => o.OrderId == t.OrderId && o.OrderNo == s.OrderNo)).OrderBy(t => t.Seq).Select(t => t.DeliveryRecordId).ToArrayAsync();
        return (s, ids, codes);
    }

    private async Task SetAppointmentAsync(long tranche, DateTimeOffset at, bool confirmed = true)
    {
        await using var db = f.OpenDb();
        await db.DeliveryTranches.Where(t => t.DeliveryRecordId == tranche).ExecuteUpdateAsync(u => u.SetProperty(t => t.PromisedAt, at)
            .SetProperty(t => t.ScheduleConfirmedAt, confirmed ? DateTimeOffset.UtcNow.AddDays(-1) : (DateTimeOffset?)null));
    }

    private async Task<string> DispatchAllAsync(Setup s, long tranche)
    {
        var no = (await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(2) }))).GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(await TrancheAsync(s), (3.2m, null)) }));
        return no;
    }

    private async Task<List<decimal>> RefundsAsync(string orderNo)
    {
        await using var db = f.OpenDb();
        return await db.PaymentInstructions.Where(i => i.InstructionType == "Refund" && db.SalesOrders.Any(o => o.OrderId == i.OrderId && o.OrderNo == orderNo)).Select(i => i.Amount).ToListAsync();
    }

    private async Task<JsonElement> BuyerTrancheAsync(Setup s, int index = 0)
        => (await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}"))).GetProperty("tranches")[index];

    [Fact]
    public async Task Farm_with_enough_crabs_needs_the_admin_to_cancel_and_the_buyer_gets_that_deposit_back_once()
    {
        var (s, ids, _) = await GradedOrderAsync(split: true);
        using var admin = f.Admin();
        var cancel = $"/api/delivery-tranches/{ids[0]}/cancel";
        var decide = $"/api/admin/delivery-tranches/{ids[0]}/cancel-decision";
        var asked = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, cancel, new { reason = "Khách nhờ huỷ giúp" }));
        Assert.True(asked.GetProperty("cancelRequested").GetBoolean());
        Assert.Equal("Allocated", (await BuyerTrancheAsync(s)).GetProperty("status").GetString());
        Assert.Empty(await RefundsAsync(s.OrderNo));
        Assert.Equal("delivery.cancel_pending", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, cancel, new { reason = "Bấm lại" })));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(s.Farmer, decide, new { accept = true, decision = "Tự duyệt" })).StatusCode);
        async Task<JsonElement[]> Waiting() => (await Br15Fixture.Body(await admin.GetAsync("/api/admin/tranche-cancellations"))).EnumerateArray()
            .Where(x => x.GetProperty("trancheId").GetInt64() == ids[0]).ToArray();
        Assert.Equal(202_500, Assert.Single(await Waiting()).GetProperty("depositRefund").GetInt64());

        // Trại đang xin huỷ: khách thấy yêu cầu này và không bị mất cọc vì bấm huỷ trong lúc chờ.
        Assert.NotEqual(JsonValueKind.Null, (await BuyerTrancheAsync(s)).GetProperty("farmCancelRequestedAt").ValueKind);
        Assert.Equal("delivery.farm_cancel_pending", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, $"/api/preorders/{s.OrderNo}/cancel", new { reason = "Khỏi chờ" })));
        Assert.Empty(await RefundsAsync(s.OrderNo));

        // Không duyệt: đợt vẫn giao như cũ, trại xin lại được.
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, decide, new { accept = false, decision = "Còn đủ cua, giao đúng hẹn" }));
        Assert.Empty(await Waiting());
        Assert.Equal(JsonValueKind.Null, (await BuyerTrancheAsync(s)).GetProperty("farmCancelRequestedAt").ValueKind);
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, cancel, new { reason = "Trại mất điện" }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, decide, new { accept = true, decision = "Đã gọi xác minh" }));
        Assert.Equal("Cancelled", (await BuyerTrancheAsync(s)).GetProperty("status").GetString());
        Assert.Equal([202_500m], await RefundsAsync(s.OrderNo));

        // Khách đổi ý ở đợt còn lại: chỉ mất cọc của đợt đó, phần đã hoàn không bị lấy lại và không hoàn lần hai.
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/preorders/{s.OrderNo}/cancel", new { reason = "Đổi ý" }));
        await using var db = f.OpenDb();
        Assert.Equal(202_500, await db.RevenueLines.Where(r => r.BatchId == s.Batch.BatchId && r.SourceType == "ForfeitedDeposit").SumAsync(r => r.Amount));
        Assert.Equal([202_500m], await RefundsAsync(s.OrderNo));
    }

    [Fact]
    public async Task Offtake_time_set_at_funding_is_not_late_until_the_farm_confirms_it_after_grading()
    {
        var (s, ids, _) = await GradedOrderAsync();
        var late = $"/api/delivery-tranches/{ids[0]}/late-cancel";
        // Thu hoạch lệch ngày: giờ hẹn lúc góp vốn đã qua nhưng chưa phải lỗi trễ hẹn.
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddDays(-2), confirmed: false);
        Assert.True((await TrancheAsync(s)).GetProperty("needsScheduleConfirmation").GetBoolean());
        Assert.False((await BuyerTrancheAsync(s)).GetProperty("canCancelLate").GetBoolean());
        Assert.Equal("delivery.not_late", await Br15Fixture.ErrorCode(await s.Buyer.PostAsync(late, null)));
        Assert.Equal("delivery.notice", await Br15Fixture.ErrorCode(await s.Farmer.PostAsync($"/api/delivery-tranches/{ids[0]}/schedule/confirm", null)));
        // Trại bỏ quên quá 24 giờ sau khi mở bán thì vẫn tính trễ, khách không bị treo.
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddHours(-26)));
        Assert.True((await BuyerTrancheAsync(s)).GetProperty("canCancelLate").GetBoolean());
        // Còn kịp thì trại giữ giờ đã hẹn bằng một nút.
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddHours(5), confirmed: false);
        Assert.True((await s.Farmer.PostAsync($"/api/delivery-tranches/{ids[0]}/schedule/confirm", null)).IsSuccessStatusCode);
        Assert.False((await TrancheAsync(s)).GetProperty("needsScheduleConfirmation").GetBoolean());
    }

    [Fact]
    public async Task Buyer_leaves_a_late_farm_with_the_whole_deposit_but_not_while_a_reply_is_awaited()
    {
        var (s, ids, _) = await GradedOrderAsync();
        var late = $"/api/delivery-tranches/{ids[0]}/late-cancel";
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddMinutes(-55));
        Assert.Equal("delivery.not_late", await Br15Fixture.ErrorCode(await s.Buyer.PostAsync(late, null))); // còn trong 60 phút
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddMinutes(-61));

        // Trại đề nghị giờ muộn hơn: đang chờ chính khách trả lời nên chưa huỷ vì trễ được; khách im lặng tới giờ đó thì đề nghị hết hiệu lực.
        Assert.True((await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{ids[0]}/schedule", new { proposedAt = DateTimeOffset.UtcNow.AddHours(5), reason = "Xe hỏng" })).IsSuccessStatusCode);
        Assert.Equal("delivery.not_late", await Br15Fixture.ErrorCode(await s.Buyer.PostAsync(late, null)));
        await using (var db = f.OpenDb())
            await db.DeliveryTranches.Where(t => t.DeliveryRecordId == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(t => t.ProposedAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.True((await BuyerTrancheAsync(s)).GetProperty("canCancelLate").GetBoolean());

        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<WorkflowNotices>().SweepAsync(TimeSpan.FromHours(1), CancellationToken.None);
        await using (var db = f.OpenDb())
            Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == s.Customer.UserId && n.Title!.StartsWith("Trại trễ hẹn")));

        Assert.Equal("delivery.farm_late", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, $"/api/preorders/{s.OrderNo}/cancel", new { reason = "Chờ lâu quá" })));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await s.Farmer.PostAsync(late, null)).StatusCode);
        var closed = await Br15Fixture.Body(await s.Buyer.PostAsync(late, null));
        Assert.Equal("Refunded", closed.GetProperty("status").GetString());
        Assert.Equal([405_000m], await RefundsAsync(s.OrderNo));
        Assert.Equal("delivery.not_late", await Br15Fixture.ErrorCode(await s.Buyer.PostAsync(late, null)));
        Assert.Single(await RefundsAsync(s.OrderNo));
        await using var after = f.OpenDb();
        Assert.Equal(10, await after.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Graded")); // chưa rời trại nên bán lại ngay
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task On_the_way_only_a_photo_at_the_meeting_point_stops_the_late_cancellation(bool photo)
    {
        var (s, ids, codes) = await GradedOrderAsync();
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddHours(5));
        var no = await DispatchAllAsync(s, ids[0]);
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddMinutes(-90));
        var url = $"/api/shipments/{no}";
        Assert.Equal("delivery.farm_late", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, $"{url}/acceptance/refuse", new { reason = "Trễ quá" })));
        await Br15Fixture.Body(photo ? await s.Farmer.PostAsync($"{url}/arrival-photo", PhotoForm()) : await Br15Fixture.PostJson(s.Farmer, $"{url}/arrive", new { }));
        var late = await s.Buyer.PostAsync($"/api/delivery-tranches/{ids[0]}/late-cancel", null);
        if (photo)
        {
            Assert.Equal("delivery.not_late", await Br15Fixture.ErrorCode(late));
            Assert.True((await s.Buyer.GetAsync($"{url}/photos/arrival")).IsSuccessStatusCode);
            return;
        }
        await Br15Fixture.Body(late);
        Assert.Equal([405_000m], await RefundsAsync(s.OrderNo));
        var shipment = await Br15Fixture.Body(await s.Farmer.GetAsync(url));
        Assert.Equal("Refused", shipment.GetProperty("status").GetString());
        Assert.False(shipment.GetProperty("buyerForfeited").GetBoolean());
        Assert.Equal(10, shipment.GetProperty("unresolvedCrabCodes").GetArrayLength());

        // Lỗi của trại: con chết trên xe vẫn là cua chết của trại, và phải có ảnh.
        var lost = new { crabs = new[] { new { crabCode = codes[0], outcome = "Lost", note = "Chết trên xe" } } };
        Assert.Equal("delivery.loss_photo_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, $"{url}/excluded-crabs/resolve", lost)));
        await Br15Fixture.Body(await s.Farmer.PostAsync($"{url}/return-photo", PhotoForm()));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"{url}/excluded-crabs/resolve", lost));
        await using var db = f.OpenDb();
        Assert.Equal("Dead", await db.CrabUnits.Where(c => c.CrabCode == codes[0]).Select(c => c.InventoryStatus).SingleAsync());
    }

    [Fact]
    public async Task Refused_crabs_are_not_resold_until_the_farm_confirms_them_and_the_admin_sees_overdue_ones()
    {
        var (s, ids, codes) = await GradedOrderAsync();
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddHours(5));
        var no = await DispatchAllAsync(s, ids[0]);
        var url = $"/api/shipments/{no}";
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"{url}/acceptance/refuse", new { reason = "Nhà hàng đóng cửa" }));
        await using (var db = f.OpenDb())
        {
            Assert.Equal(10, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Shipped"));
            Assert.Empty(await SurplusRound.LeftoverCrabs(db, s.Batch.BatchId).ToListAsync());
        }
        var resolve = $"{url}/excluded-crabs/resolve";
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, resolve, new { crabs = new[] { new { crabCode = codes[0], outcome = "Returned" } } }));

        // Quá 12 giờ còn 9 con chưa xác nhận: vào danh sách của Quản trị viên, người này chốt được khi trại không có ảnh.
        using var admin = f.Admin();
        async Task<int?> Overdue() => (await Br15Fixture.Body(await admin.GetAsync("/api/admin/crab-returns"))).EnumerateArray()
            .Where(x => x.GetProperty("shipmentNo").GetString() == no).Select(x => (int?)x.GetProperty("crabs").GetInt32()).SingleOrDefault();
        Assert.Null(await Overdue());
        await using (var db = f.OpenDb())
            await db.Shipments.Where(x => x.ShipmentNo == no).ExecuteUpdateAsync(u => u.SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow.AddHours(-13)));
        Assert.Equal(9, await Overdue());
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, resolve, new { crabs = codes.Skip(1).Select((c, i) => i == 0
            ? new { crabCode = c, outcome = "Lost", note = (string?)"Chết trên đường về" } : new { crabCode = c, outcome = "Returned", note = (string?)null }).ToArray() }));
        Assert.Null(await Overdue());
        await using (var db = f.OpenDb())
        {
            // Khách bỏ hàng: con chết ghi thất thoát, không phải cua chết của trại nên không hạ tỷ lệ sống.
            Assert.Equal("Lost", await db.CrabUnits.Where(c => c.CrabCode == codes[1]).Select(c => c.InventoryStatus).SingleAsync());
            Assert.False(await db.InventoryEvents.AnyAsync(e => e.BatchId == s.Batch.BatchId && e.EventType == "Died"));
            Assert.Equal(9, await SurplusRound.LeftoverCrabs(db, s.Batch.BatchId).CountAsync());
        }
    }

    [Fact]
    public async Task Wholesale_delivery_moves_past_the_limit_once_by_at_most_a_day_and_a_silent_early_offer_keeps_the_time()
    {
        var (s, ids, _) = await GradedOrderAsync();
        var schedule = $"/api/delivery-tranches/{ids[0]}/schedule";
        // Mai 10:00 giờ Việt Nam đúng là mốc 48 giờ của đơn.
        var due = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(1).AddHours(10), TimeSpan.FromHours(7));
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).ExecuteUpdateAsync(u => u.SetProperty(o => o.SaleReason, "Surplus").SetProperty(o => o.PlacedAt, due.AddHours(-48)));
        await SetAppointmentAsync(ids[0], due);
        Assert.Equal("wholesale.receive_too_late", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, schedule, new { proposedAt = due.AddHours(24.5), reason = "Xe hỏng" })));
        Assert.True((await Br15Fixture.PostJson(s.Farmer, schedule, new { proposedAt = due.AddHours(24), reason = "Xe hỏng" })).IsSuccessStatusCode);
        var version = (await BuyerTrancheAsync(s)).GetProperty("scheduleVersion").GetGuid();
        Assert.True((await Br15Fixture.PostJson(s.Buyer, schedule + "/reply", new { version, accept = true })).IsSuccessStatusCode);
        Assert.Equal("wholesale.rescheduled_once", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, schedule, new { proposedAt = due.AddHours(26), reason = "Lại hỏng" })));

        // Đề nghị giao sớm mà khách im lặng: trại vẫn lập chuyến theo giờ cũ, đề nghị tự rút.
        Assert.True((await Br15Fixture.PostJson(s.Farmer, schedule, new { proposedAt = due.AddHours(5), reason = "Giao sớm" })).IsSuccessStatusCode);
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{ids[0]}/shipments", new { scheduledAt = due.AddHours(20) }));
        var kept = await BuyerTrancheAsync(s);
        Assert.Equal(due.AddHours(24), kept.GetProperty("promisedAt").GetDateTimeOffset());
        Assert.False(kept.TryGetProperty("proposedAt", out var proposed) && proposed.ValueKind != JsonValueKind.Null);
    }

    /// <summary>Lô vừa phân hạng xong, giờ hẹn lúc góp vốn đã qua; trại đề nghị giờ mới lần đầu.</summary>
    private async Task<(Setup S, long Tranche, DateTimeOffset Proposed)> FirstTimeAsync()
    {
        var (s, ids, _) = await GradedOrderAsync();
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddDays(-2), confirmed: false);
        // 10 giờ sáng ba ngày nữa, giờ Việt Nam.
        var at = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(3).AddHours(10), TimeSpan.FromHours(7));
        var url = $"/api/delivery-tranches/{ids[0]}/schedule";
        Assert.Equal("schedule.reply_time", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, url, new { proposedAt = DateTimeOffset.UtcNow.AddHours(26), reason = "Thu hoạch muộn" })));
        Assert.Equal("schedule.after_sales", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, url, new { proposedAt = DateTimeOffset.UtcNow.AddDays(12.5), reason = "Thu hoạch muộn" })));
        Assert.True((await Br15Fixture.PostJson(s.Farmer, url, new { proposedAt = at, reason = "Thu hoạch muộn" })).IsSuccessStatusCode);
        Assert.Equal("schedule.waiting_reply", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, url, new { proposedAt = at.AddDays(1), reason = "Đổi tiếp" })));
        return (s, ids[0], at);
    }

    [Fact]
    public async Task Investor_cannot_use_the_time_set_after_harvest_to_get_the_deposit_back_but_may_pick_another_time()
    {
        var (s, id, at) = await FirstTimeAsync();
        var tranche = await BuyerTrancheAsync(s);
        Assert.NotNull(Value(tranche, "scheduleReplyDueAt"));
        Assert.False(tranche.GetProperty("canCancelLate").GetBoolean());
        var version = tranche.GetProperty("scheduleVersion").GetGuid();
        var reply = $"/api/delivery-tranches/{id}/schedule/reply";
        Assert.Equal("schedule.choose_other", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, reply, new { version, accept = false })));
        Assert.Equal("schedule.choose_window", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, reply, new { version, accept = false, chosenAt = at.AddHours(-1) })));
        Assert.Equal("schedule.choose_window", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, reply, new { version, accept = false, chosenAt = at.AddHours(48.5) })));
        Assert.Equal("wholesale.receive_window", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, reply, new { version, accept = false, chosenAt = at.AddHours(13) })));
        Assert.True((await Br15Fixture.PostJson(s.Buyer, reply, new { version, accept = false, chosenAt = at.AddHours(29) })).IsSuccessStatusCode);
        tranche = await BuyerTrancheAsync(s);
        Assert.Equal(at.AddHours(29), tranche.GetProperty("promisedAt").GetDateTimeOffset());
        Assert.Null(Value(tranche, "proposedAt"));
        Assert.Empty(await RefundsAsync(s.OrderNo));

        // Đã chốt rồi mà trại lại dời muộn hơn thì là lỗi của trại: từ chối được hoàn đủ cọc.
        Assert.True((await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{id}/schedule", new { proposedAt = at.AddHours(53), reason = "Xe hỏng" })).IsSuccessStatusCode);
        tranche = await BuyerTrancheAsync(s);
        Assert.Null(Value(tranche, "scheduleReplyDueAt"));
        Assert.True((await Br15Fixture.PostJson(s.Buyer, reply, new { version = tranche.GetProperty("scheduleVersion").GetGuid(), accept = false })).IsSuccessStatusCode);
        Assert.Equal([405_000m], await RefundsAsync(s.OrderNo));
    }

    [Fact]
    public async Task Silent_investor_gets_the_farms_time_after_a_day_and_still_loses_the_deposit_when_leaving()
    {
        var (s, id, at) = await FirstTimeAsync();
        async Task<int> RunAsync()
        {
            await using var scope = f.Factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<DeliveryService>().SettleSilentSchedulesAsync(CancellationToken.None);
        }
        Assert.Equal(0, await RunAsync());
        await using (var db = f.OpenDb())
            await db.DeliveryTranches.Where(t => t.DeliveryRecordId == id).ExecuteUpdateAsync(u => u.SetProperty(t => t.ScheduleReplyDueAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(1, await RunAsync());
        Assert.Equal(0, await RunAsync());
        var tranche = await BuyerTrancheAsync(s);
        Assert.Equal(at, tranche.GetProperty("promisedAt").GetDateTimeOffset());
        Assert.Null(Value(tranche, "proposedAt"));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<WorkflowNotices>().SweepAsync(TimeSpan.FromHours(1), CancellationToken.None);
        await using (var db = f.OpenDb())
            Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == s.Customer.UserId && n.Title!.StartsWith("Giờ nhận đợt 1")));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/preorders/{s.OrderNo}/cancel", new { reason = "Không nhận nữa" }));
        Assert.Empty(await RefundsAsync(s.OrderNo));
    }

    [Fact]
    public async Task Farm_that_forgot_to_set_the_time_is_late_so_the_investor_may_refuse_with_a_refund()
    {
        var (s, ids, _) = await GradedOrderAsync();
        await SetAppointmentAsync(ids[0], DateTimeOffset.UtcNow.AddDays(-2), confirmed: false);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddHours(-26)));
        Assert.True((await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{ids[0]}/schedule", new { proposedAt = DateTimeOffset.UtcNow.AddHours(5), reason = "Quên" })).IsSuccessStatusCode);
        var tranche = await BuyerTrancheAsync(s);
        Assert.Null(Value(tranche, "scheduleReplyDueAt"));
        Assert.True((await Br15Fixture.PostJson(s.Buyer, $"/api/delivery-tranches/{ids[0]}/schedule/reply", new { version = tranche.GetProperty("scheduleVersion").GetGuid(), accept = false })).IsSuccessStatusCode);
        Assert.Equal([405_000m], await RefundsAsync(s.OrderNo));
    }

    [Theory]
    [InlineData(2, false)] // thiếu 20%: Quản trị viên xem
    [InlineData(3, true)]  // thiếu 30%: huỷ ngay
    public async Task Farm_cancels_on_its_own_only_when_a_quarter_of_the_delivery_is_missing(int dead, bool cancelled)
    {
        var (s, ids, codes) = await GradedOrderAsync();
        await using (var db = f.OpenDb())
        {
            await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).ExecuteUpdateAsync(u => u.SetProperty(o => o.SaleReason, "Surplus"));
            var gone = codes.Take(dead).ToList();
            await db.CrabUnits.Where(c => gone.Contains(c.CrabCode)).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Dead"));
            await db.InventoryAllocations.Where(a => db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && gone.Contains(c.CrabCode)))
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, "Released").SetProperty(a => a.ReleasedAt, DateTimeOffset.UtcNow));
        }
        var asked = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{ids[0]}/cancel", new { reason = "Cua chết" }));
        Assert.Equal(!cancelled, asked.GetProperty("cancelRequested").GetBoolean());
        Assert.Equal(cancelled ? 1 : 0, (await RefundsAsync(s.OrderNo)).Count);
        if (cancelled) return;
        using var admin = f.Admin();
        var row = (await Br15Fixture.Body(await admin.GetAsync("/api/admin/tranche-cancellations"))).EnumerateArray().Single(x => x.GetProperty("trancheId").GetInt64() == ids[0]);
        Assert.Equal((8, 10), (row.GetProperty("readyCrabs").GetInt32(), row.GetProperty("crabs").GetInt32()));
    }
}
