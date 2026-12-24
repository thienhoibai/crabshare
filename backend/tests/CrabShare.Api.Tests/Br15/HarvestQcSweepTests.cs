using System.Net;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T02–T06: mời lại người kiểm, cảnh báo theo mốc và không tự thay người đã nhận lịch.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcSweepTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    private async Task<List<HarvestIncident>> IncidentsAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await db.HarvestIncidents.AsNoTracking().Where(i => i.BatchId == batchId).OrderBy(i => i.HarvestIncidentId).ToListAsync();
    }

    private async Task<int> NoticesAsync(long userId, string keyPrefix)
    {
        await using var db = f.OpenDb();
        return await db.UserNotifications.CountAsync(n => n.UserId == userId && n.DedupeKey!.StartsWith(keyPrefix));
    }

    [Fact]
    public async Task A_declined_invitation_moves_to_someone_not_yet_asked_then_goes_to_the_admin_when_nobody_is_left()
    {
        var p = await f.PlanAsync(inspectors: 2, accept: false);
        await ExpectAsync(await f.RespondAsync(p.Qc, p.AssignmentId, "Decline"), HttpStatusCode.UnprocessableEntity, "harvest.reason_required");
        await Br15Fixture.Body(await f.RespondAsync(p.Qc, p.AssignmentId, "Decline", "Trùng việc"));

        var second = (await f.CurrentAsync(p.BatchId))!;
        Assert.NotEqual(p.QcUserId, second.QcUserId);
        Assert.Equal((2, "AutoReassign"), (second.AttemptNo!.Value, second.AssignmentSource));
        await ExpectAsync(await f.CheckInAsync(f.Qc(second.QcUserId), p.Code), HttpStatusCode.UnprocessableEntity, "harvest.not_accepted");

        await Br15Fixture.Body(await f.RespondAsync(f.Qc(second.QcUserId), second.QcRecordId, "Decline", "Ở xa"));
        Assert.Null(await f.CurrentAsync(p.BatchId));
        await f.SweepAsync();
        await f.SweepAsync();
        Assert.Null(await f.CurrentAsync(p.BatchId));
        var only = Assert.Single(await IncidentsAsync(p.BatchId));
        Assert.Equal(("NoConfirmedQc", "Open"), (only.Kind, only.Status));
    }

    [Fact]
    public async Task An_unanswered_invitation_times_out_at_its_deadline_and_is_offered_to_someone_else()
    {
        var p = await f.PlanAsync(inspectors: 2, accept: false, planAt: TodayVn(10, addDays: -1));
        var first = (await f.CurrentAsync(p.BatchId))!;
        Assert.NotNull(first.ResponseDueAt);

        f.Clock.Set(first.ResponseDueAt!.Value.AddSeconds(-1));
        await f.SweepAsync();
        Assert.Equal(first.QcRecordId, (await f.CurrentAsync(p.BatchId))!.QcRecordId);

        f.Clock.Set(first.ResponseDueAt!.Value.AddSeconds(1));
        await f.SweepAsync();
        var next = (await f.CurrentAsync(p.BatchId))!;
        Assert.NotEqual(first.QcUserId, next.QcUserId);
        await using var db = f.OpenDb();
        Assert.Equal("TimedOut", (await db.QcAssignments.SingleAsync(a => a.QcRecordId == first.QcRecordId)).ResponseStatus);
    }

    [Fact]
    public async Task A_second_invitation_inside_the_last_day_alerts_the_admin_without_waiting_for_its_answer()
    {
        var p = await f.PlanAsync(inspectors: 2, accept: false, planAt: TodayVn(10, addDays: -1));
        await Br15Fixture.Body(await f.RespondAsync(p.Qc, p.AssignmentId, "Decline", "Trùng việc"));
        await f.SweepAsync();

        var only = Assert.Single(await IncidentsAsync(p.BatchId));
        Assert.Equal(("NoConfirmedQc", "Open"), (only.Kind, only.Status));
    }

    [Fact]
    public async Task A_slot_less_than_two_hours_away_is_not_auto_assigned_and_is_urgent_for_the_admin()
    {
        f.Clock.Reset();
        await f.OnlyInspectorsAsync(2);
        var set = await Br15Scenario.CrabsAsync(f, 1);
        f.Clock.Set(TodayVn(7));
        await f.SweepAsync();

        Assert.Null(await f.CurrentAsync(set.Batch.BatchId));
        var only = Assert.Single(await IncidentsAsync(set.Batch.BatchId));
        Assert.Equal(("NoConfirmedQc", "Urgent"), (only.Kind, only.Severity));
        Assert.Equal(1, await NoticesAsync(f.AdminId, $"harvest:urgent:{only.HarvestIncidentId}"));
    }

    [Fact]
    public async Task Nobody_confirmed_a_day_ahead_alerts_the_admin_once()
    {
        var p = await f.PlanAsync(inspectors: 1, accept: false, planAt: TodayVn(5, addDays: -1));
        Assert.Empty(await IncidentsAsync(p.BatchId));
        f.Clock.Set(TodayVn(8, 30, addDays: -1));
        await f.SweepAsync();
        await f.SweepAsync();
        var only = Assert.Single(await IncidentsAsync(p.BatchId));
        Assert.Equal("NoConfirmedQc", only.Kind);
    }

    [Fact]
    public async Task The_accepted_inspector_is_chased_at_each_milestone_but_never_replaced_automatically()
    {
        var p = await f.PlanAsync(inspectors: 3);
        var farmerId = p.Set.Batch.Farmer.UserId;

        f.Clock.Set(TodayVn(7, 0));
        await f.SweepAsync();
        await f.SweepAsync();
        Assert.Equal(1, await NoticesAsync(p.QcUserId, "harvest:t60:"));
        Assert.Equal(1, await NoticesAsync(farmerId, "harvest:t60:"));

        f.Clock.Set(TodayVn(8, 14, 59));
        await f.SweepAsync();
        Assert.False((await f.VisitAsync(p.Farmer, p.Code)).GetProperty("canReportQcMissing").GetBoolean());
        await ExpectAsync(await Br15Fixture.PostJson(p.Farmer, $"/api/batches/{p.Code}/harvest-incidents", new { kind = "QcNoShow" }),
            HttpStatusCode.UnprocessableEntity, "harvest.too_early_to_report");

        f.Clock.Set(TodayVn(8, 15));
        await f.SweepAsync();
        Assert.True((await f.VisitAsync(p.Farmer, p.Code)).GetProperty("canReportQcMissing").GetBoolean());
        Assert.Equal(1, await NoticesAsync(farmerId, "harvest:t15:"));
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Farmer, $"/api/batches/{p.Code}/harvest-incidents", new { kind = "QcNoShow" }));
        Assert.False((await f.VisitAsync(p.Farmer, p.Code)).GetProperty("canReportQcMissing").GetBoolean());
        Assert.Equal("Normal", Assert.Single(await IncidentsAsync(p.BatchId)).Severity);

        f.Clock.Set(TodayVn(8, 29, 59));
        await f.SweepAsync();
        Assert.Equal("Normal", Assert.Single(await IncidentsAsync(p.BatchId)).Severity);

        f.Clock.Set(TodayVn(8, 30));
        await f.SweepAsync();
        await f.SweepAsync();
        var urgent = Assert.Single(await IncidentsAsync(p.BatchId));
        Assert.Equal(("QcNoShow", "Urgent", "Open"), (urgent.Kind, urgent.Severity, urgent.Status));
        Assert.Equal(p.AssignmentId, (await f.CurrentAsync(p.BatchId))!.QcRecordId);
        Assert.Equal(1, await NoticesAsync(f.AdminId, $"harvest:urgent:{urgent.HarvestIncidentId}"));

        // Chưa ai nhận xử lý: nhắc lại mỗi 15 phút, tối đa 3 lần.
        foreach (var (hour, minute) in new[] { (8, 46), (9, 2), (9, 18), (9, 34), (9, 50) })
        {
            f.Clock.Set(TodayVn(hour, minute));
            await f.SweepAsync();
        }
        Assert.Equal(3, await NoticesAsync(f.AdminId, $"harvest:remind:{urgent.HarvestIncidentId}:"));

        f.Clock.Set(TodayVn(10, 1));
        await f.SweepAsync();
        Assert.Contains(await IncidentsAsync(p.BatchId), i => i is { Kind: "VisitMissed", Status: "Open" });
        await ExpectAsync(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null), HttpStatusCode.UnprocessableEntity, "harvest.qc_not_ready");
    }

    [Fact]
    public async Task Without_anyone_opening_the_web_the_job_raises_the_urgent_case_at_thirty_minutes()
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(8, 31));
        await f.SweepAsync();
        var only = Assert.Single(await IncidentsAsync(p.BatchId));
        Assert.Equal(("QcNoShow", "Urgent", "System"), (only.Kind, only.Severity, only.ReporterRole));
    }

    [Fact]
    public async Task A_pending_location_check_is_prioritised_over_a_no_show()
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(7, 55));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code, metres: 900, requestVerification: true));
        f.Clock.Set(TodayVn(8, 31));
        await f.SweepAsync();
        var only = Assert.Single(await IncidentsAsync(p.BatchId));
        Assert.Equal(("LocationCheck", "Urgent"), (only.Kind, only.Severity));
    }

    [Fact]
    public async Task Arriving_late_before_any_replacement_records_the_real_time_and_closes_the_no_show()
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(8, 31));
        await f.SweepAsync();
        f.Clock.Set(TodayVn(8, 40));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        var only = Assert.Single(await IncidentsAsync(p.BatchId));
        Assert.Equal(("Resolved", "Arrived", "Qc"), (only.Status, only.Resolution, only.Cause));
        Assert.Equal(TodayVn(8, 40), (await f.CurrentAsync(p.BatchId))!.ArrivedAt);
    }

    [Fact]
    public async Task A_visit_booked_before_liquidation_is_pulled_to_today_once()
    {
        var p = await f.PlanAsync();
        using var admin = f.Admin();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{p.Code}/harvest-visit/reschedule",
            new { date = DateOnly.FromDateTime(TodayVn(0, addDays: 2).DateTime), slotCode = "S08_10", reason = "Theo trại", scheduleVersion = 1 }));
        f.Clock.Set(TodayVn(6));
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == p.BatchId).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, "Liquidating").SetProperty(b => b.LiquidationStartedAt, TodayVn(6)));

        await f.SweepAsync();
        await f.SweepAsync();

        await using var check = f.OpenDb();
        var visit = await check.HarvestVisits.SingleAsync(v => v.BatchId == p.BatchId);
        Assert.Equal((DateOnly.FromDateTime(TodayVn(6).DateTime), (string?)null, 3), (visit.ScheduledDate, visit.SlotCode, visit.ScheduleVersion));
        var current = await f.CurrentAsync(p.BatchId);
        Assert.NotNull(current);
        Assert.Null(current!.ScheduledSlotCode);
    }

    [Fact]
    public async Task An_invitation_sent_outside_working_hours_counts_its_answer_time_from_opening_time()
    {
        var p = await f.PlanAsync(accept: false, planAt: TodayVn(3));
        var assignment = (await f.CurrentAsync(p.BatchId))!;
        Assert.Equal(TodayVn(6, 30), assignment.ResponseDueAt);

        f.Clock.Set(TodayVn(5, 59));
        await f.SweepAsync();
        Assert.Equal("Pending", (await f.CurrentAsync(p.BatchId))!.ResponseStatus);
    }
}
