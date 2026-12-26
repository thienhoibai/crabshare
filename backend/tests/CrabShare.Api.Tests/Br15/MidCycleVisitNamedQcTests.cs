using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using static CrabShare.Api.Tests.Br15.MidCycleVisitScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Việc thăm trại đã chuyển cho Admin thì Admin mời đích danh được một QC, kể cả người tỉnh khác (WF3).</summary>
[Trait("Category", "Database")]
public sealed class MidCycleVisitNamedQcTests(MidCycleVisitFixture f) : IClassFixture<MidCycleVisitFixture>
{
    private static readonly DateOnly VisitDay = new(2027, 3, 16);
    private static readonly string[] AllSlots = ["S06_08", "S08_10", "S10_12", "S14_16", "S16_18"];

    [Fact(DisplayName = "Địa bàn hết QC: Admin mời đích danh QC tỉnh khác, lịch không bị thu hồi và QC đi hết buổi thăm")]
    public Task Named_qc_from_another_province_can_finish_the_visit() => WithoutLocalQcAsync(outsiders: 1, async s =>
    {
        await AssertWaitingForAdminAsync(s);
        var slot = await SlotAsync(s, VisitDay, "S10_12");
        Assert.False(slot.GetProperty("available").GetBoolean());
        var option = Assert.Single(slot.GetProperty("qcs").EnumerateArray());
        Assert.Equal((s.Qcs[0], true, true),
            (option.GetProperty("qcUserId").GetInt64(), option.GetProperty("outsideRegion").GetBoolean(), option.GetProperty("available").GetBoolean()));

        // Để hệ thống bốc thì vẫn theo địa bàn; chọn đích danh thì phải nói lý do.
        Assert.Equal("sitevisit.no_qc_for_slot", await Br15Fixture.ErrorCode(await ActAsync(s, "Arrange", null, reason: "Thử bốc lại")));
        Assert.Equal("sitevisit.reason_required", await Br15Fixture.ErrorCode(await ActAsync(s, "Arrange", s.Qcs[0])));
        await Br15Fixture.Body(await ActAsync(s, "Arrange", s.Qcs[0], reason: "Đã gọi, QC đồng ý sang Cà Mau"));

        var visit = (await s.ActiveAsync())!;
        Assert.Equal((s.Qcs[0], "Pending", "AdminManual", "Chọn đích danh: Đã gọi, QC đồng ý sang Cà Mau"),
            (visit.QcUserId, visit.ResponseStatus, visit.AssignmentSource, visit.ChangeReason));
        await s.SweepAsync(E.AddHours(-47));
        await Br15Fixture.Body(await s.RespondAsync(visit, "Accept"));
        await s.SweepAsync(E.AddHours(-20));
        Assert.Equal(visit.QcRecordId, (await s.ActiveAsync())?.QcRecordId);

        f.Clock.SetUtcNow(E.AddHours(1));
        await Br15Fixture.Body(await s.ReportAsync(visit));
        Assert.Equal("Completed", Assert.Single(await s.RoundsAsync()).State);
    });

    [Fact(DisplayName = "Chọn đích danh vẫn chặn người có quan hệ với Lô, người đã kín lịch khung đó và người không phải QC")]
    public async Task Naming_never_bypasses_conflicts_or_double_booking()
    {
        var s = await ArrangeAsync(f, qcs: 1);
        await using (var db = f.OpenDb())
        {
            db.AppUserRoles.Add(new AppUserRole { UserId = s.InvestorId, RoleCode = Roles.QcInspector, GrantedAt = StockedAt, CreatedAt = StockedAt });
            await db.SaveChangesAsync();
        }
        for (var day = 0; day <= 2; day++) await s.OccupyAsync(s.Qcs[0], VisitDay.AddDays(day), AllSlots);
        await s.SweepAsync(E.AddHours(-48));
        await AssertWaitingForAdminAsync(s);

        Assert.Equal("Đã có lịch khung này", await RefusedBecauseAsync(s, s.Qcs[0], VisitDay, "S10_12"));
        Assert.Equal("Là người nuôi hoặc có quan hệ với Lô", await RefusedBecauseAsync(s, s.InvestorId, VisitDay, "S10_12"));
        foreach (var id in new[] { s.Qcs[0], s.InvestorId, s.Lot.Farmer.UserId })
            Assert.Equal("sitevisit.qc_not_available", await Br15Fixture.ErrorCode(await ActAsync(s, "Arrange", id, reason: "Thử")));
        Assert.Empty(await s.VisitsAsync());

        await Br15Fixture.Body(await ActAsync(s, "Arrange", s.Qcs[0], VisitDay.AddDays(3), reason: "QC rảnh từ ngày này"));
        var visit = (await s.ActiveAsync())!;
        Assert.Equal((s.Qcs[0], VisitDay.AddDays(3)), (visit.QcUserId, visit.ScheduledDate!.Value));
    }

    [Fact(DisplayName = "Lịch đang chạy bình thường thì QC vẫn do hệ thống bốc, Admin không chọn đích danh được")]
    public async Task Naming_is_only_for_visits_handed_to_the_admin()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        var other = s.Qcs.Single(id => id != visit.QcUserId);

        var slot = await SlotAsync(s, VisitDay.AddDays(1), "S08_10");
        Assert.True(slot.GetProperty("available").GetBoolean());
        Assert.Empty(slot.GetProperty("qcs").EnumerateArray());
        Assert.Equal("sitevisit.qc_choice_not_allowed",
            await Br15Fixture.ErrorCode(await ActAsync(s, "Reschedule", other, VisitDay.AddDays(1), "S08_10", "Muốn đổi người")));

        var current = (await s.ActiveAsync())!;
        Assert.Equal((visit.QcRecordId, "Accepted"), (current.QcRecordId, current.ResponseStatus));
    }

    [Fact(DisplayName = "QC đã nhận mà lỡ buổi thăm: Admin chọn đích danh người thay, không chọn lại đúng người đó")]
    public async Task Missed_visit_can_go_to_a_named_qc()
    {
        var s = await ArrangeAsync(f, qcs: 6);
        var visit = await s.AcceptedVisitAsync();
        await s.SweepAsync(E.AddHours(4));
        var next = s.Qcs.Last(id => id != visit.QcUserId);

        Assert.Equal("Đã nhận lịch mà chưa nộp biên bản", await RefusedBecauseAsync(s, visit.QcUserId, VisitDay.AddDays(1), "S08_10"));
        Assert.Equal("sitevisit.qc_not_available",
            await Br15Fixture.ErrorCode(await ActAsync(s, "Reschedule", visit.QcUserId, VisitDay.AddDays(1), "S08_10", "Cho đi lại")));
        await Br15Fixture.Body(await ActAsync(s, "Reschedule", next, VisitDay.AddDays(1), "S08_10", "Không liên lạc được QC cũ"));

        var visits = await s.VisitsAsync();
        Assert.Equal(("Cancelled", "Không liên lạc được QC cũ"), (visits[0].Status, visits[0].ChangeReason));
        Assert.Equal(("Assigned", next), (visits[1].Status, visits[1].QcUserId));
    }

    [Fact(DisplayName = "Người được mời đích danh từ chối: hệ thống không tự mời người tỉnh khác, việc quay về Admin")]
    public Task Declined_named_invitation_returns_to_the_admin() => WithoutLocalQcAsync(outsiders: 2, async s =>
    {
        await Br15Fixture.Body(await ActAsync(s, "Arrange", s.Qcs[0], reason: "Đã gọi trước"));

        var manual = (await s.ActiveAsync())!;
        Assert.Equal("sitevisit.decline_not_allowed", await Br15Fixture.ErrorCode(await s.RespondAsync(manual, "Decline", "Có việc gấp")));
        using var admin = f.Admin();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit/actions",
            new { action = "Revoke", version = (await s.RoundsAsync()).Last().Version, reason = "Có việc gấp" }));

        Assert.Null(await s.ActiveAsync());
        Assert.Equal(("NeedsAdmin", "Revoked"), (await s.RoundsAsync()).Select(r => (r.State, r.Reason)).Single());
        Assert.Single(await s.AlertsAsync(), a => a.ClosedAt is null);
        await Br15Fixture.Body(await ActAsync(s, "Arrange", s.Qcs[1], reason: "Người thứ hai đồng ý"));
        Assert.Equal(s.Qcs[1], (await s.ActiveAsync())!.QcUserId);
    });

    [Fact(DisplayName = "Người được mời đích danh mà mất quyền QC thì lịch vẫn bị thu hồi")]
    public Task Named_qc_who_loses_access_is_still_withdrawn() => WithoutLocalQcAsync(outsiders: 1, async s =>
    {
        await Br15Fixture.Body(await ActAsync(s, "Arrange", s.Qcs[0], reason: "Đã gọi trước"));
        await using (var db = f.OpenDb())
            await db.AppUsers.Where(u => u.UserId == s.Qcs[0]).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Locked"));

        await s.SweepAsync(E.AddHours(-47));

        Assert.Equal("Cancelled", Assert.Single(await s.VisitsAsync()).Status);
        await AssertWaitingForAdminAsync(s);
    });

    [Fact(DisplayName = "Cảnh báo chỉ hứa tự tìm người thay khi đang bật tự phân; tắt thì nói rõ Admin phải bố trí lại")]
    public async Task Alert_only_promises_a_substitute_while_the_switch_is_on()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-20));
        Assert.EndsWith("hệ thống vẫn tự tìm người thay.", await OpenAlertAsync(s));

        await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 0);
        try
        {
            var first = (await s.ActiveAsync())!;
            await s.AddAutoBatchSameDayAsync(first.QcUserId, first.ScheduledDate!.Value);
            await Br15Fixture.Body(await s.RespondAsync(first, "Decline", "Có việc gấp"));
            var next = s.Qcs.Single(id => id != first.QcUserId);
            await Br15Fixture.Body(await ActAsync(s, "Arrange", next, reason: "Đã gọi trước"));
            Assert.EndsWith("quá hạn mà chưa trả lời thì Admin bố trí lại.", await OpenAlertAsync(s));

            await s.SweepAsync((await s.ActiveAsync())!.ResponseDueAt!.Value.AddMinutes(1));
            Assert.Null(await s.ActiveAsync());
            Assert.Equal(("NeedsAdmin", "AutoAssignOff"), (await s.RoundsAsync()).Select(r => (r.State, r.Reason)).Single());
        }
        finally { await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 1); }
    }

    /// <summary>Bật lọc theo tỉnh khi không QC nào đăng ký Cà Mau, rồi để hệ thống tìm một lượt lúc E − 48 giờ.</summary>
    private async Task WithoutLocalQcAsync(int outsiders, Func<MidCycleVisitScenario, Task> check)
    {
        var s = await ArrangeAsync(f, outsiders);
        await f.SetParameterAsync("QcOnSiteRegionFilterEnabled", 1);
        try
        {
            await s.SweepAsync(E.AddHours(-48));
            await check(s);
        }
        finally { await f.SetParameterAsync("QcOnSiteRegionFilterEnabled", 0); }
    }

    private static async Task AssertWaitingForAdminAsync(MidCycleVisitScenario s)
    {
        Assert.Null(await s.ActiveAsync());
        Assert.Equal(("NeedsAdmin", "NoEligibleQc"), (await s.RoundsAsync()).Select(r => (r.State, r.Reason)).Single());
    }

    private static async Task<string> OpenAlertAsync(MidCycleVisitScenario s)
        => Assert.Single(await s.AlertsAsync(), a => a.ClosedAt is null).Message;

    private async Task<JsonElement> SlotAsync(MidCycleVisitScenario s, DateOnly day, string code)
    {
        using var admin = f.Admin();
        var slots = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit/slots?date={day:yyyy-MM-dd}"));
        return slots.EnumerateArray().Single(o => o.GetProperty("slotCode").GetString() == code);
    }

    /// <summary>Lý do màn hình Admin ghi cạnh người không chọn được.</summary>
    private async Task<string?> RefusedBecauseAsync(MidCycleVisitScenario s, long qcUserId, DateOnly day, string code)
    {
        var option = (await SlotAsync(s, day, code)).GetProperty("qcs").EnumerateArray().Single(q => q.GetProperty("qcUserId").GetInt64() == qcUserId);
        Assert.False(option.GetProperty("available").GetBoolean());
        return option.GetProperty("reason").GetString();
    }

    private async Task<HttpResponseMessage> ActAsync(MidCycleVisitScenario s, string action, long? qcUserId, DateOnly? date = null, string slot = "S10_12", string? reason = null)
    {
        using var admin = f.Admin();
        var version = (await s.RoundsAsync()).Last().Version;
        return await Br15Fixture.PostJson(admin, $"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit/actions",
            new { action, version, scheduledDate = date ?? VisitDay, scheduledSlotCode = slot, reason, qcUserId });
    }
}
