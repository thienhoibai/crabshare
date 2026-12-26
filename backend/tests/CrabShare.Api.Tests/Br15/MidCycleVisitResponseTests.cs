using System.Net;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Quality;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static CrabShare.Api.Tests.Br15.MidCycleVisitScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>QC nhận, từ chối, báo bận và lập biên bản thăm trại theo lịch (WF3).</summary>
[Trait("Category", "Database")]
public sealed class MidCycleVisitResponseTests(MidCycleVisitFixture f) : IClassFixture<MidCycleVisitFixture>
{
    [Fact(DisplayName = "QC13: nhận đúng hạn rồi bấm lại chỉ có một xác nhận và một thông báo mỗi kênh cho chủ hộ")]
    public async Task Accepting_twice_confirms_once()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;
        f.Clock.SetUtcNow(visit.ResponseDueAt!.Value.AddMilliseconds(-1));

        var first = await Br15Fixture.Body(await s.RespondAsync(visit, "Accept"));
        var second = await Br15Fixture.Body(await s.RespondAsync(visit, "Accept"));

        Assert.Equal("Accepted", first.GetProperty("responseStatus").GetString());
        Assert.Equal(first.GetProperty("respondedAt").GetDateTimeOffset(), second.GetProperty("respondedAt").GetDateTimeOffset());
        var accepted = (await s.ActiveAsync())!;
        Assert.Equal(("Assigned", "Accepted", (long?)visit.QcUserId), (accepted.Status, accepted.ResponseStatus, accepted.RespondedBy));
        var web = Assert.Single(await s.BellAsync(s.Lot.Farmer.UserId));
        Assert.Contains("10:00–12:00 ngày 16/03/2027", web.Body);
        Assert.NotNull(Assert.Single(await s.MailAsync(s.Lot.Farmer.UserId)).SentAt);
        Assert.Single(await s.BellAsync(f.AdminId), n => EventOf(n) == "accepted");
    }

    [Fact(DisplayName = "QC14: từ chối khi có ≥2 lô tự phân cùng ngày phải có lý do; khung được nhả cho QC khác, chủ hộ không nhận gì")]
    public async Task Declining_passes_the_slot_to_another_qc()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;
        Assert.Equal("sitevisit.decline_not_allowed", await Br15Fixture.ErrorCode(await s.RespondAsync(visit, "Decline", "Chỉ có 1 lô")));

        await s.AddAutoBatchSameDayAsync(visit.QcUserId, visit.ScheduledDate!.Value, slot: "S16_18");
        Assert.Equal("sitevisit.reason_required", await Br15Fixture.ErrorCode(await s.RespondAsync(visit, "Decline")));
        await Br15Fixture.Body(await s.RespondAsync(visit, "Decline", "Trùng lịch khám bệnh"));

        var visits = await s.VisitsAsync();
        Assert.Equal(("Reassigned", "Declined", "Slot", "Trùng lịch khám bệnh"),
            (visits[0].Status, visits[0].ResponseStatus, visits[0].DeclineScope, visits[0].ChangeReason));
        Assert.Equal(("Assigned", "Pending", "S10_12", 2), (visits[1].Status, visits[1].ResponseStatus, visits[1].ScheduledSlotCode, visits[1].AttemptNo));
        Assert.NotEqual(visit.QcUserId, visits[1].QcUserId);
        Assert.Empty(await s.BellAsync(s.Lot.Farmer.UserId));
    }

    [Theory(DisplayName = "QC14: bận khung thì còn được mời khung khác; không nhận cả chuyến thì thôi")]
    [InlineData("Slot", "S14_16")]
    [InlineData("Visit", null)]
    public async Task Decline_scope_decides_whether_the_qc_is_asked_again(string scope, string? nextSlot)
    {
        var s = await ArrangeAsync(f, qcs: 1);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;
        await s.AddAutoBatchSameDayAsync(visit.QcUserId, visit.ScheduledDate!.Value, slot: "S16_18");

        await Br15Fixture.Body(await s.RespondAsync(visit, "Decline", "Có việc bận", scope));

        Assert.Equal(nextSlot, (await s.ActiveAsync())?.ScheduledSlotCode);
        Assert.Equal(nextSlot is null ? "NeedsAdmin" : "Open", (await s.RoundsAsync()).Single().State);
    }

    [Fact(DisplayName = "QC15: đúng thời điểm hết hạn thì không nhận được và QC khác được mời ngay")]
    public async Task Accepting_at_the_deadline_is_too_late()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;
        f.Clock.SetUtcNow(visit.ResponseDueAt!.Value);

        var response = await s.RespondAsync(visit, "Accept");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("qc.response_expired", await Br15Fixture.ErrorCode(response));
        var visits = await s.VisitsAsync();
        Assert.Equal("TimedOut", visits[0].ResponseStatus);
        Assert.Equal("Assigned", visits[1].Status);
    }

    [Fact(DisplayName = "QC15: nhận lịch tranh với tác vụ quét đúng hạn chỉ có một kết quả cuối")]
    public async Task Accept_racing_the_sweep_ends_in_one_state()
    {
        var s = await ArrangeAsync(f, qcs: 1);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;
        f.Clock.SetUtcNow(visit.ResponseDueAt!.Value.AddMilliseconds(-1));

        var accept = s.RespondAsync(visit, "Accept");
        await Task.WhenAll(accept, s.SweepAsync(), s.SweepAsync());

        Assert.True((await accept).IsSuccessStatusCode);
        Assert.Equal("Accepted", Assert.Single(await s.VisitsAsync()).ResponseStatus);
    }

    [Fact(DisplayName = "QC15: nhắc đúng một lần giữa hạn, quá hạn thì không nhắc")]
    public async Task Reminder_is_sent_once()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;

        await s.SweepAsync(E.AddHours(-47).AddSeconds(-1));
        Assert.DoesNotContain(await s.MailAsync(visit.QcUserId), n => n.Kind == "VisitReminder");
        await s.SweepAsync(E.AddHours(-47));
        await s.SweepAsync(E.AddHours(-47).AddMinutes(5));

        Assert.Single(await s.MailAsync(visit.QcUserId), n => n.Kind == "VisitReminder");
    }

    [Fact(DisplayName = "Phản hồi trái ngược, sai phiên bản hoặc của người khác bị từ chối")]
    public async Task Conflicting_answers_are_rejected()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        var other = s.Qcs.First(q => q != visit.QcUserId);

        Assert.Equal("qc.already_responded", await Br15Fixture.ErrorCode(await s.RespondAsync(visit, "Decline", "Đổi ý")));
        Assert.Equal("qc.schedule_changed", await Br15Fixture.ErrorCode(await s.RespondAsync(visit, "Accept", version: 99)));
        Assert.Equal(HttpStatusCode.Forbidden, (await s.RespondAsync(visit, "Accept", asUser: other)).StatusCode);
        Assert.Equal("Accepted", (await s.ActiveAsync())!.ResponseStatus);
    }

    [Fact(DisplayName = "QC đã nhận không thể tự rút (Withdraw bị chặn); lịch giữ nguyên")]
    public async Task Withdrawing_an_accepted_visit_is_rejected()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();

        var res = await s.RespondAsync(visit, "Withdraw", "Xe hỏng", "Visit");
        Assert.Equal("sitevisit.withdraw_not_allowed", await Br15Fixture.ErrorCode(res));

        var current = Assert.Single(await s.VisitsAsync());
        Assert.Equal(("Assigned", "Accepted"), (current.Status, current.ResponseStatus));
        Assert.Equal(["accepted"], (await s.BellAsync(s.Lot.Farmer.UserId)).Select(EventOf));
    }

    [Fact(DisplayName = "Danh sách việc của QC nói rõ được làm gì và vì sao bị khoá")]
    public async Task Task_list_exposes_allowed_actions()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;

        var pending = await TaskAsync(visit.QcUserId, visit.QcRecordId);
        Assert.True(pending.GetProperty("canRespond").GetBoolean());
        Assert.False(pending.GetProperty("canDecline").GetBoolean());
        Assert.False(pending.GetProperty("canWithdraw").GetBoolean());
        Assert.False(pending.GetProperty("canSubmit").GetBoolean());
        Assert.Equal(visit.ResponseDueAt, pending.GetProperty("responseDueAt").GetDateTimeOffset());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, pending.GetProperty("requiredBoxCodes").ValueKind);

        await Br15Fixture.Body(await s.RespondAsync(visit, "Accept"));
        var early = await TaskAsync(visit.QcUserId, visit.QcRecordId);
        Assert.False(early.GetProperty("canRespond").GetBoolean());
        Assert.False(early.GetProperty("canDecline").GetBoolean());
        Assert.False(early.GetProperty("canWithdraw").GetBoolean());
        Assert.False(early.GetProperty("canSubmit").GetBoolean());
        Assert.Contains("10:00", early.GetProperty("blockedReason").GetString());

        f.Clock.SetUtcNow(E.AddHours(1));
        var ready = await TaskAsync(visit.QcUserId, visit.QcRecordId);
        Assert.True(ready.GetProperty("canSubmit").GetBoolean());
        Assert.False(ready.GetProperty("canWithdraw").GetBoolean());
        Assert.NotEmpty(ready.GetProperty("requiredBoxCodes").EnumerateArray());
    }

    [Fact(DisplayName = "Hai yêu cầu Decline đồng thời trên 2 lô cùng ngày: chỉ tối đa 1 yêu cầu thành công")]
    public async Task Concurrent_declines_on_two_same_day_batches_serialize()
    {
        var s = await ArrangeAsync(f, qcs: 2);
        await s.SweepAsync(E.AddHours(-48));
        var first = (await s.ActiveAsync())!;
        var second = await s.AddAutoBatchSameDayAsync(first.QcUserId, first.ScheduledDate!.Value);

        var r1 = s.RespondAsync(first, "Decline", "Bận lô 1");
        var r2 = s.RespondAsync(second, "Decline", "Bận lô 2");
        var results = await Task.WhenAll(r1, r2);

        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        var refused = results.Single(r => !r.IsSuccessStatusCode);
        Assert.Equal("sitevisit.decline_not_allowed", await Br15Fixture.ErrorCode(refused));
    }

    [Fact(DisplayName = "§3: Lô 32 hộp sống, 3 cua chết -> eligibleLiveBoxCount = 29, mẫu 6 hộp không chứa hộp đã chết")]
    public async Task Sample_counts_only_live_boxes_and_excludes_dead_ones()
    {
        f.Clock.SetUtcNow(StockedAt);
        var (lot, _, _) = await SurvivalVoteScenario.StockedAsync(f, 32);
        await using (var db = f.OpenDb())
        {
            await db.AppUserRoles.Where(r => r.RoleCode == Roles.QcInspector).ExecuteDeleteAsync();
            await db.DisbursementTranches.Where(t => t.BatchId == lot.BatchId && t.MilestoneKind == "Receipt")
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "Released").SetProperty(t => t.ReleasedAt, StockedAt.AddHours(1)));
        }
        var qcId = await f.CreateUserAsync("QC mẫu 29", Roles.QcInspector);
        List<string> deadSlots;
        await using (var db = f.OpenDb())
        {
            var deadCrabs = await db.CrabUnits.Where(c => c.BatchId == lot.BatchId).OrderBy(c => c.CrabUnitId).Take(3).ToListAsync();
            var deadIds = deadCrabs.Select(c => c.CrabUnitId).ToList();
            deadSlots = await (from a in db.BoxAssignments
                               join p in db.PhysicalSlots on a.SlotId equals p.SlotId
                               where deadIds.Contains(a.CrabUnitId) && a.LeftAt == null
                               select p.SlotCode).ToListAsync();
            foreach (var c in deadCrabs) c.InventoryStatus = "Dead";
            await db.BoxAssignments.Where(a => deadIds.Contains(a.CrabUnitId) && a.LeftAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.LeftAt, StockedAt.AddDays(5)).SetProperty(a => a.LeaveReason, "Died"));
            await db.SaveChangesAsync();
        }
        Assert.Equal(3, deadSlots.Count);

        f.Clock.SetUtcNow(E.AddHours(-48));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<MidCycleVisitScheduler>().SweepBatchAsync(lot.BatchId, default);
        CrabShare.Api.Infrastructure.Persistence.Entities.QcAssignment visit;
        await using (var db = f.OpenDb())
            visit = await db.QcAssignments.AsNoTracking().SingleAsync(a => a.BatchId == lot.BatchId && a.AssignmentKind == QcAssignmentKinds.SiteVisit);
        using var qc = f.Client(qcId, Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/site-visits/{visit.QcRecordId}/response",
            new { decision = "Accept", scheduleVersion = visit.ScheduleVersion }));

        var task = await TaskAsync(qcId, visit.QcRecordId);
        Assert.Equal(29, task.GetProperty("eligibleLiveBoxCount").GetInt32());
        var required = task.GetProperty("requiredBoxCodes").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(6, required.Count);
        Assert.Empty(required.Intersect(deadSlots));
    }

    [Fact(DisplayName = "§3: Không còn hộp đang nuôi đủ điều kiện (N = 0) thì chặn lập biên bản")]
    public async Task Report_is_rejected_when_no_eligible_live_boxes_remain()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        await using (var db = f.OpenDb())
        {
            await db.BoxAssignments.Where(a => a.BatchId == s.Lot.BatchId && a.LeftAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.LeftAt, E).SetProperty(a => a.LeaveReason, "Died"));
            await db.CrabUnits.Where(c => c.BatchId == s.Lot.BatchId)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Dead"));
        }
        f.Clock.SetUtcNow(E.AddHours(1));

        var task = await TaskAsync(visit.QcUserId, visit.QcRecordId);
        Assert.Equal(0, task.GetProperty("eligibleLiveBoxCount").GetInt32());
        Assert.Empty(task.GetProperty("requiredBoxCodes").EnumerateArray());
        Assert.Equal("sitevisit.no_eligible_boxes", await Br15Fixture.ErrorCode(await s.ReportAsync(visit, ["0001"])));
    }

    [Fact(DisplayName = "QC21: chưa nhận, đi sớm, sai người, ngoài phạm vi, sai hộp đều bị chặn và không để lại ảnh")]
    public async Task Invalid_reports_are_rejected_without_leaving_files()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;
        var files = PhotoCount();

        Assert.Equal("sitevisit.not_accepted", await Br15Fixture.ErrorCode(await s.ReportAsync(visit, ["0001"])));
        await Br15Fixture.Body(await s.RespondAsync(visit, "Accept"));
        f.Clock.SetUtcNow(E.AddMinutes(59));
        Assert.Equal("sitevisit.before_slot", await Br15Fixture.ErrorCode(await s.ReportAsync(visit)));
        f.Clock.SetUtcNow(E.AddMinutes(60));
        var other = s.Qcs.First(q => q != visit.QcUserId);
        Assert.Equal("qc.not_assigned", await Br15Fixture.ErrorCode(await s.ReportAsync(visit, ["0001"], asUser: other)));
        Assert.Equal("sitevisit.not_at_farm", await Br15Fixture.ErrorCode(await s.ReportAsync(visit, latitude: "8.7900")));
        Assert.Equal("sitevisit.unknown_box", await Br15Fixture.ErrorCode(await s.ReportAsync(visit, ["9999"])));

        Assert.Equal(files, PhotoCount());
        await using var db = f.OpenDb();
        Assert.False(await db.SiteVisitReports.AnyAsync(r => r.BatchId == s.Lot.BatchId));
    }

    [Fact(DisplayName = "Biên bản đạt: lịch hoàn tất, Admin được báo, nộp lần hai bị từ chối, mốc giữa vụ không tự mở")]
    public async Task Normal_report_completes_the_round_only()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        f.Clock.SetUtcNow(E.AddHours(1));
        var boxes = await s.RequiredBoxesAsync(visit);

        await Br15Fixture.Body(await s.ReportAsync(visit, boxes));
        var again = await s.ReportAsync(visit, boxes);

        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.Equal("Completed", (await s.RoundsAsync()).Single().State);
        Assert.Single(await s.BellAsync(f.AdminId), n => EventOf(n) == "reported");
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.SiteVisitReports.CountAsync(r => r.BatchId == s.Lot.BatchId));
        Assert.Equal("Planned", await db.DisbursementTranches.Where(t => t.BatchId == s.Lot.BatchId && t.MilestoneKind == "MidCycle")
            .Select(t => t.Status).SingleAsync());
    }

    [Fact(DisplayName = "Nộp biên bản hai lần cùng lúc chỉ lưu một biên bản và một ảnh")]
    public async Task Simultaneous_reports_keep_one_photo()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        f.Clock.SetUtcNow(E.AddHours(1));
        var boxes = await s.RequiredBoxesAsync(visit);
        var files = PhotoCount();

        var responses = await Task.WhenAll(s.ReportAsync(visit, boxes), s.ReportAsync(visit, boxes));

        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Equal(files + 1, PhotoCount());
    }

    [Fact(DisplayName = "QC18: nộp sau khung phải có lý do, ghi đúng giờ nộp thật và đóng cảnh báo quá giờ")]
    public async Task Late_report_needs_a_reason()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        await s.SweepAsync(E.AddHours(4));

        Assert.Equal("sitevisit.late_reason_required", await Br15Fixture.ErrorCode(await s.ReportAsync(visit)));
        await Br15Fixture.Body(await s.ReportAsync(visit, lateReason: "Mất sóng tại trại"));

        await using var db = f.OpenDb();
        var report = await db.SiteVisitReports.SingleAsync(r => r.BatchId == s.Lot.BatchId);
        Assert.Equal((E.AddHours(4), "Mất sóng tại trại"), (report.VisitedAt, report.LateReason));
        Assert.Equal("Reported", Assert.Single(await s.AlertsAsync("ReportMissing")).CloseReason);
    }

    [Fact(DisplayName = "Biên bản bất thường chuyển Admin xem xét, không tự xếp chuyến kiểm lại")]
    public async Task Anomaly_waits_for_admin()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        f.Clock.SetUtcNow(E.AddHours(1));
        var boxes = await s.RequiredBoxesAsync(visit);

        await Br15Fixture.Body(await s.ReportAsync(visit, boxes, seen: boxes.Length - 1));
        await s.SweepAsync(E.AddHours(2));

        Assert.Equal(("NeedsAdmin", "Anomaly"), (await s.RoundsAsync()).Select(r => (r.State, r.Reason)).Single());
        Assert.Single(await s.VisitsAsync());
        Assert.Single(await s.AlertsAsync("Anomaly"));
        Assert.Single(await s.AdminIncidentsAsync());
    }

    [Fact(DisplayName = "QC26: việc giao thủ công trước đây vẫn nộp biên bản được mà không cần bước nhận lịch")]
    public async Task Legacy_visit_can_still_be_reported()
    {
        var s = await ArrangeAsync(f);
        await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 0);
        try
        {
            using var admin = f.Admin();
            await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{s.Lot.Code}/site-visits", null));
        }
        finally { await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 1); }
        var visit = (await s.ActiveAsync())!;
        Assert.Null(visit.ResponseStatus);
        f.Clock.SetUtcNow(E.AddMinutes(5));

        await Br15Fixture.Body(await s.ReportAsync(visit));
        await s.SweepAsync();

        Assert.Single(await s.VisitsAsync());
    }

    [Fact(DisplayName = "QC24: đang biểu quyết thanh lý vẫn cử QC thu bằng chứng")]
    public async Task Open_liquidation_vote_does_not_stop_the_visit()
    {
        var s = await ArrangeAsync(f);
        f.Clock.SetUtcNow(E.AddHours(-49));
        await using (var db = f.OpenDb())
        {
            var dead = await db.CrabUnits.Where(c => c.BatchId == s.Lot.BatchId).Select(c => c.CrabCode).Take(8).ToListAsync();
            await SurvivalVoteScenario.KillAsync(f, s.Lot, dead);
        }
        await SurvivalVoteScenario.EvaluateAsync(f, s.Lot);
        Assert.Contains(await SurvivalVoteScenario.DecisionsAsync(f, s.Lot), d => d.Status == "Open");

        await s.SweepAsync(E.AddHours(-48));

        Assert.NotNull(await s.ActiveAsync());
    }

    [Fact(DisplayName = "Endpoint giao việc cũ đi qua điều phối khi bật tự động: trả đúng lịch hiện tại, không tạo lịch thứ hai")]
    public async Task Legacy_endpoint_uses_the_schedule_when_auto_assign_is_on()
    {
        var s = await ArrangeAsync(f);
        using var admin = f.Admin();
        f.Clock.SetUtcNow(E.AddHours(-60));
        Assert.Equal("sitevisit.no_schedule", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/batches/{s.Lot.Code}/site-visits", null)));
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;

        var task = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{s.Lot.Code}/site-visits", null));

        Assert.Equal(visit.QcRecordId, task.GetProperty("assignmentId").GetInt64());
        Assert.Single(await s.VisitsAsync());
    }

    private async Task<System.Text.Json.JsonElement> TaskAsync(long qcUserId, long assignmentId)
    {
        using var qc = f.Client(qcUserId, Roles.QcInspector);
        var tasks = await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"));
        return tasks.EnumerateArray().Single(t => t.GetProperty("assignmentId").GetInt64() == assignmentId);
    }

    private int PhotoCount()
    {
        var folder = Path.Combine(f.Factory.Services.GetRequiredService<IConfiguration>()["Storage:RootPath"]!, "site-visits");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length : 0;
    }
}
