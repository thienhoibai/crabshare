using System.Net;
using System.Text.Json;
using CrabShare.Api.Features.Quality;
using Microsoft.EntityFrameworkCore;
using static CrabShare.Api.Tests.Br15.MidCycleVisitScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Admin can thiệp lịch thăm trại: thử lại, bố trí, đổi, thu hồi và yêu cầu kiểm lại (WF3).</summary>
[Trait("Category", "Database")]
public sealed class MidCycleVisitAdminTests(MidCycleVisitFixture f) : IClassFixture<MidCycleVisitFixture>
{
    private static readonly DateOnly VisitDay = new(2027, 3, 16);

    [Fact(DisplayName = "QC17: đổi lịch thất bại giữ lịch cũ; thành công thì báo hủy, chặn QC cũ, chủ hộ chờ QC mới nhận")]
    public async Task Reschedule_keeps_the_old_visit_until_the_new_one_exists()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        foreach (var qc in s.Qcs) await s.OccupyAsync(qc, VisitDay.AddDays(1), "S08_10");

        var failed = await ActAsync(s, "Reschedule", VisitDay.AddDays(1), "S08_10", "Chủ hộ xin đổi ngày");
        Assert.Equal("sitevisit.no_qc_for_slot", await Br15Fixture.ErrorCode(failed));
        Assert.Equal((visit.QcRecordId, "Accepted"), ((await s.ActiveAsync())!.QcRecordId, (await s.ActiveAsync())!.ResponseStatus));
        Assert.Equal("sitevisit.reason_required", await Br15Fixture.ErrorCode(await ActAsync(s, "Reschedule", VisitDay.AddDays(1), "S14_16")));

        var state = await Br15Fixture.Body(await ActAsync(s, "Reschedule", VisitDay.AddDays(1), "S14_16", "Chủ hộ xin đổi ngày"));

        var visits = await s.VisitsAsync();
        Assert.Equal(("Cancelled", "Chủ hộ xin đổi ngày"), (visits[0].Status, visits[0].ChangeReason));
        Assert.Equal(("Assigned", "Pending", "S14_16", "AdminManual"),
            (visits[1].Status, visits[1].ResponseStatus, visits[1].ScheduledSlotCode, visits[1].AssignmentSource));
        Assert.Equal(visits[1].QcRecordId, state.GetProperty("current").GetProperty("assignmentId").GetInt64());
        Assert.Equal(["accepted", "cancelled"], (await s.BellAsync(s.Lot.Farmer.UserId)).Select(EventOf));
        Assert.Contains(await s.MailAsync(visit.QcUserId), n => n.Kind == "VisitCancelled" && n.AssignmentId == visit.QcRecordId);
        Assert.Equal("qc.schedule_changed", await Br15Fixture.ErrorCode(await s.RespondAsync(visit, "Accept")));

        await Br15Fixture.Body(await s.RespondAsync(visits[1], "Accept"));
        Assert.Equal(3, (await s.BellAsync(s.Lot.Farmer.UserId)).Count);
    }

    [Fact(DisplayName = "QC19: quá hạn tự tìm, Admin đặt muộn phải có lý do và job không thu hồi lịch đó")]
    public async Task Late_arrangement_survives_the_job()
    {
        var s = await ArrangeAsync(f, qcs: 0);
        await s.SweepAsync(E.AddHours(49));
        await f.CreateUserAsync("QC mới", Common.Auth.Roles.QcInspector);
        var day = VisitDay.AddDays(3);

        Assert.Equal("sitevisit.reason_required", await Br15Fixture.ErrorCode(await ActAsync(s, "Arrange", day, "S08_10")));
        await Br15Fixture.Body(await ActAsync(s, "Arrange", day, "S08_10", "Bổ sung QC sau khi hết hạn tự tìm"));
        await Br15Fixture.Body(await s.RespondAsync((await s.ActiveAsync())!, "Accept"));
        await s.SweepAsync(E.AddHours(60));

        var visit = Assert.Single(await s.VisitsAsync());
        Assert.Equal(("Assigned", "AdminManual", "Bổ sung QC sau khi hết hạn tự tìm"), (visit.Status, visit.AssignmentSource, visit.ChangeReason));
        await using var db = f.OpenDb();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "qc_visit_dispatch" && a.ActionType == "admin_arrange"));
        Assert.Equal(f.AdminId, (await s.RoundsAsync()).Single().HandledBy);
    }

    [Theory(DisplayName = "Admin không đặt được khung trước mốc giữa vụ hoặc đã bắt đầu")]
    [InlineData(-1, "S14_16")]
    [InlineData(0, "S08_10")]
    public async Task Slots_outside_the_policy_are_rejected(int dayOffset, string slot)
    {
        var s = await ArrangeAsync(f, qcs: 0);
        await s.SweepAsync(E.AddHours(-48));

        Assert.Equal("sitevisit.slot_unavailable", await Br15Fixture.ErrorCode(await ActAsync(s, "Arrange", VisitDay.AddDays(dayOffset), slot, "Thử")));
        Assert.Empty(await s.VisitsAsync());
    }

    [Fact(DisplayName = "Admin phân khẩn khi còn dưới 2 giờ: hạn trả lời ngắn và không vượt đầu khung")]
    public async Task Urgent_arrangement_has_a_short_deadline()
    {
        var s = await ArrangeAsync(f);
        await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 0);
        try
        {
            await s.SweepAsync(E.AddMinutes(50));

            await Br15Fixture.Body(await ActAsync(s, "Arrange", VisitDay, "S10_12", "Cần đi ngay"));

            var visit = Assert.Single(await s.VisitsAsync());
            Assert.Equal(("AdminUrgent", E.AddMinutes(60)), (visit.AssignmentSource, visit.ResponseDueAt));
        }
        finally { await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 1); }
    }

    [Fact(DisplayName = "Thử lại xoá danh sách loại trừ nên QC từng từ chối được mời lại; màn hình cũ bị từ chối")]
    public async Task Retry_clears_exclusions_and_checks_the_version()
    {
        var s = await ArrangeAsync(f, qcs: 1);
        await s.SweepAsync(E.AddHours(-48));
        var first = (await s.ActiveAsync())!;
        await s.AddAutoBatchSameDayAsync(first.QcUserId, first.ScheduledDate!.Value);
        await Br15Fixture.Body(await s.RespondAsync(first, "Decline", "Đi công tác", "Visit"));
        Assert.Null(await s.ActiveAsync());
        f.Clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal("qc.schedule_changed", await Br15Fixture.ErrorCode(await ActAsync(s, "Retry", version: 0)));
        await Br15Fixture.Body(await ActAsync(s, "Retry"));

        Assert.Equal(s.Qcs[0], (await s.ActiveAsync())!.QcUserId);
        Assert.Equal("qc.action_not_allowed", await Br15Fixture.ErrorCode(await ActAsync(s, "Retry")));
    }

    [Fact(DisplayName = "Thu hồi: job không tự mời lại cho tới khi Admin thử lại")]
    public async Task Revoked_visit_waits_for_admin()
    {
        var s = await ArrangeAsync(f);
        await s.AcceptedVisitAsync();

        Assert.Equal("sitevisit.reason_required", await Br15Fixture.ErrorCode(await ActAsync(s, "Revoke")));
        var state = await Br15Fixture.Body(await ActAsync(s, "Revoke", reason: "Trại đang ngập"));
        await s.SweepAsync(E.AddHours(-40));

        Assert.Equal(("NeedsAdmin", "Revoked"), (state.GetProperty("state").GetString(), state.GetProperty("reason").GetString()));
        Assert.Equal(["Arrange", "Retry"], state.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()));
        Assert.Null(await s.ActiveAsync());
        await Br15Fixture.Body(await ActAsync(s, "Retry"));
        Assert.NotNull(await s.ActiveAsync());
    }

    [Fact(DisplayName = "QC23: bất thường chặn mốc; Admin yêu cầu kiểm lại, chỉ biên bản đạt mới hơn mới gỡ")]
    public async Task Recheck_opens_a_new_round()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        Assert.Equal("qc.action_not_allowed", await Br15Fixture.ErrorCode(await ActAsync(s, "Recheck", reason: "Thử")));
        f.Clock.SetUtcNow(E.AddHours(1));
        var boxes = await s.RequiredBoxesAsync(visit);
        await Br15Fixture.Body(await s.ReportAsync(visit, boxes, seen: boxes.Length - 1));

        await Br15Fixture.Body(await ActAsync(s, "Recheck", reason: "Xác minh hộp thiếu cua"));

        var rounds = await s.RoundsAsync();
        Assert.Equal([$"MC-{s.Lot.BatchId}-1", $"MC-{s.Lot.BatchId}-2"], rounds.Select(r => r.RoundKey));
        Assert.Equal(("Completed", "Xác minh hộp thiếu cua", (long?)f.AdminId), (rounds[0].State, rounds[1].RequestReason, rounds[1].RequestedBy));
        Assert.Equal("Recheck", Assert.Single(await s.AlertsAsync("Anomaly")).CloseReason);
        Assert.False(await SatisfiedAsync(s));

        var second = (await s.ActiveAsync())!;
        await Br15Fixture.Body(await s.RespondAsync(second, "Accept"));
        f.Clock.SetUtcNow(QcScheduleSlots.StartTimeVn(second.ScheduledDate!.Value, second.ScheduledSlotCode)!.Value);
        await Br15Fixture.Body(await s.ReportAsync(second));

        Assert.True(await SatisfiedAsync(s));
        Assert.Equal("Completed", (await s.RoundsAsync()).Last().State);
        await using var db = f.OpenDb();
        Assert.Equal(2, await db.SiteVisitReports.CountAsync(r => r.BatchId == s.Lot.BatchId));
    }

    [Fact(DisplayName = "Tự phân đang tắt: Admin vẫn bố trí được, từ chối xong thì quay về chờ Admin")]
    public async Task Arranging_works_while_auto_assign_is_off()
    {
        var s = await ArrangeAsync(f);
        await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 0);
        try
        {
            await s.SweepAsync(E.AddHours(-48));
            Assert.Null(await s.ActiveAsync());

            await Br15Fixture.Body(await ActAsync(s, "Arrange", VisitDay, "S10_12"));
            var manual = (await s.ActiveAsync())!;
            Assert.Equal("sitevisit.decline_not_allowed", await Br15Fixture.ErrorCode(await s.RespondAsync(manual, "Decline", "Bận")));
            await Br15Fixture.Body(await ActAsync(s, "Revoke", reason: "Bận"));

            Assert.Null(await s.ActiveAsync());
            Assert.Equal(("NeedsAdmin", "Revoked"), (await s.RoundsAsync()).Select(r => (r.State, r.Reason)).Single());
        }
        finally { await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 1); }
    }

    [Fact(DisplayName = "QC đã nhận mà quá giờ chưa có biên bản: Admin thay người thì QC cũ không nộp được nữa")]
    public async Task Replacing_an_overdue_qc_blocks_the_old_one()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        await s.SweepAsync(E.AddHours(4));

        await Br15Fixture.Body(await ActAsync(s, "Reschedule", VisitDay.AddDays(1), "S08_10", "Không liên lạc được QC"));

        var next = (await s.ActiveAsync())!;
        Assert.NotEqual(visit.QcUserId, next.QcUserId);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.ReportAsync(visit, ["0001"], lateReason: "Tới muộn")).StatusCode);
        Assert.Equal("Reassigned", Assert.Single(await s.AlertsAsync("ReportMissing")).CloseReason);
    }

    [Fact(DisplayName = "Danh sách khung cho Admin chọn nói rõ khung nào hết QC, khung nào phải có lý do")]
    public async Task Slot_options_explain_themselves()
    {
        var s = await ArrangeAsync(f, qcs: 1);
        await s.SweepAsync(E.AddHours(-48));
        await s.OccupyAsync(s.Qcs[0], VisitDay.AddDays(1), "S08_10");
        using var admin = f.Admin();

        async Task<JsonElement[]> Slots(DateOnly day) =>
            [.. (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit/slots?date={day:yyyy-MM-dd}"))).EnumerateArray()];

        var first = await Slots(VisitDay);
        Assert.Equal((false, "Trước mốc giữa vụ"), (first[0].GetProperty("available").GetBoolean(), first[0].GetProperty("reason").GetString()));
        var busy = (await Slots(VisitDay.AddDays(1))).Single(o => o.GetProperty("slotCode").GetString() == "S08_10");
        Assert.Equal((false, "Hết QC trống lịch"), (busy.GetProperty("available").GetBoolean(), busy.GetProperty("reason").GetString()));
        var late = await Slots(VisitDay.AddDays(4));
        Assert.All(late, o => Assert.True(o.GetProperty("available").GetBoolean() && o.GetProperty("needsReason").GetBoolean()));
    }

    private async Task<HttpResponseMessage> ActAsync(MidCycleVisitScenario s, string action, DateOnly? date = null, string? slot = null, string? reason = null, int? version = null)
    {
        using var admin = f.Admin();
        var current = (await s.RoundsAsync()).LastOrDefault();
        return await Br15Fixture.PostJson(admin, $"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit/actions",
            new { action, version = version ?? current?.Version ?? 0, scheduledDate = date, scheduledSlotCode = slot, reason });
    }

    private async Task<bool> SatisfiedAsync(MidCycleVisitScenario s)
    {
        await using var db = f.OpenDb();
        return MidCycleReportRule.Evaluate(await MidCycleReportRule.LoadAsync(db, s.Lot.BatchId, default), E).Satisfied;
    }
}
