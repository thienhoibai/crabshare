using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T07–T09, T13, T14: Admin chờ thêm, đổi người, dời lịch và xử lý sự cố tại trại.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcAdminTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    private static Task<HttpResponseMessage> ResolveAsync(HttpClient admin, long incidentId, object body)
        => Br15Fixture.PostJson(admin, $"/api/admin/harvest-incidents/{incidentId}/resolve", body);

    private static Task<HttpResponseMessage> ReplaceAsync(HttpClient admin, string code, long expected, string reason = "Không liên lạc được")
        => Br15Fixture.PostJson(admin, $"/api/admin/batches/{code}/grading-qc/replace", new { expectedAssignmentId = expected, reason });

    private static Task<HttpResponseMessage> RescheduleAsync(HttpClient admin, string code, DateTimeOffset date, string? slotCode, int version)
        => Br15Fixture.PostJson(admin, $"/api/admin/batches/{code}/harvest-visit/reschedule",
            new { date = DateOnly.FromDateTime(date.DateTime), slotCode, reason = "Đổi theo trại", scheduleVersion = version });

    private async Task<long> IncidentIdAsync(long batchId, string kind)
    {
        await using var db = f.OpenDb();
        return (await db.HarvestIncidents.SingleAsync(i => i.BatchId == batchId && i.Kind == kind && i.Status == "Open")).HarvestIncidentId;
    }

    private async Task<(string Status, string? Resolution)> IncidentAsync(long id)
    {
        await using var db = f.OpenDb();
        var incident = await db.HarvestIncidents.SingleAsync(i => i.HarvestIncidentId == id);
        return (incident.Status, incident.Resolution);
    }

    private async Task<int> ActiveAssignmentsAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await db.QcAssignments.CountAsync(a => a.BatchId == batchId && a.AssignmentKind == "GradingSession" && a.Status == "Assigned");
    }

    private async Task<(Planned Lot, long Incident)> NoShowAsync(int inspectors = 2)
    {
        var p = await f.PlanAsync(inspectors: inspectors);
        f.Clock.Set(TodayVn(8, 31));
        await f.SweepAsync();
        return (p, await IncidentIdAsync(p.BatchId, "QcNoShow"));
    }

    [Fact]
    public async Task Waiting_keeps_the_same_inspector_and_alerts_again_when_the_recheck_time_passes()
    {
        var (p, id) = await NoShowAsync();
        using var admin = f.Admin();
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "Wait", expectedArrivalAt = TodayVn(9), recheckAt = TodayVn(9, 10) }),
            HttpStatusCode.UnprocessableEntity, "harvest.note_required");
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "Wait", note = "Kẹt xe", expectedArrivalAt = TodayVn(8), recheckAt = TodayVn(8) }),
            HttpStatusCode.UnprocessableEntity, "harvest.invalid_time");
        var waited = await Br15Fixture.Body(await ResolveAsync(admin, id,
            new { action = "Wait", note = "Kẹt xe", cause = "ForceMajeure", expectedArrivalAt = TodayVn(9), recheckAt = TodayVn(9, 10) }));
        Assert.Equal("Open", waited.GetProperty("status").GetString());
        Assert.Equal(TodayVn(9, 10), waited.GetProperty("dueAt").GetDateTimeOffset());

        f.Clock.Set(TodayVn(9, 5));
        await f.SweepAsync();
        Assert.Equal(TodayVn(9, 10), (await f.VisitAsync(p.Farmer, p.Code)).GetProperty("waitUntil").GetDateTimeOffset());

        f.Clock.Set(TodayVn(9, 11));
        await f.SweepAsync();
        var listed = (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/harvest-incidents?filter=overdue&batchCode={p.Code}"))).GetProperty("items")[0];
        Assert.Equal(("QcNoShow", true), (listed.GetProperty("incident").GetProperty("kind").GetString(),
            listed.GetProperty("incident").GetProperty("overdue").GetBoolean()));
        Assert.Equal(p.AssignmentId, (await f.CurrentAsync(p.BatchId))!.QcRecordId);
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == f.AdminId && n.DedupeKey!.StartsWith($"harvest:wait-over:{id}:")));
    }

    [Fact]
    public async Task Replacing_a_missing_inspector_revokes_them_and_the_new_one_must_accept_and_check_in()
    {
        var (p, id) = await NoShowAsync();
        using var admin = f.Admin();
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "Replace", note = "Không liên lạc được", expectedAssignmentId = p.AssignmentId + 999 }),
            HttpStatusCode.Conflict, "harvest.assignment_changed");
        Assert.Equal(HttpStatusCode.Forbidden, (await ReplaceAsync(p.Farmer, p.Code, p.AssignmentId)).StatusCode);
        await Br15Fixture.Body(await ResolveAsync(admin, id, new { action = "Replace", note = "Không liên lạc được", cause = "Qc", expectedAssignmentId = p.AssignmentId }));

        Assert.Equal(("Resolved", "Replaced"), await IncidentAsync(id));
        var next = (await f.CurrentAsync(p.BatchId))!;
        Assert.NotEqual(p.QcUserId, next.QcUserId);
        Assert.Equal("Pending", next.ResponseStatus);
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code, assignmentId: p.AssignmentId, scheduleVersion: 1), HttpStatusCode.Forbidden, "qc.not_assigned");
        var replacement = f.Qc(next.QcUserId);
        await ExpectAsync(await f.CheckInAsync(replacement, p.Code), HttpStatusCode.UnprocessableEntity, "harvest.not_accepted");
        await Br15Fixture.Body(await f.RespondAsync(replacement, next.QcRecordId));
        await Br15Fixture.Body(await f.CheckInAsync(replacement, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
    }

    [Fact]
    public async Task An_inspector_who_arrives_late_while_the_admin_is_deciding_wins_over_the_stale_replacement()
    {
        var (p, id) = await NoShowAsync();
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        using var admin = f.Admin();
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "Replace", note = "Không đến", expectedAssignmentId = p.AssignmentId }),
            HttpStatusCode.Conflict, "harvest.incident_closed");
        Assert.Equal(p.AssignmentId, (await f.CurrentAsync(p.BatchId))!.QcRecordId);
    }

    [Fact]
    public async Task A_late_check_in_racing_a_replacement_leaves_exactly_one_outcome()
    {
        var (p, id) = await NoShowAsync();
        using var admin = f.Admin();
        var checkIn = f.CheckInAsync(p.Qc, p.Code);
        var replace = ResolveAsync(admin, id, new { action = "Replace", note = "Không đến", expectedAssignmentId = p.AssignmentId });
        await Task.WhenAll(checkIn, replace);

        Assert.NotEqual((await checkIn).IsSuccessStatusCode, (await replace).IsSuccessStatusCode);
        Assert.Equal(1, await ActiveAssignmentsAsync(p.BatchId));
        Assert.Equal((await checkIn).IsSuccessStatusCode, (await f.CurrentAsync(p.BatchId))!.ArrivedAt is not null);
    }

    [Fact]
    public async Task Rescheduling_retires_the_old_slot_and_needs_a_new_acceptance()
    {
        var (p, id) = await NoShowAsync();
        using var admin = f.Admin();
        await ExpectAsync(await RescheduleAsync(admin, p.Code, TodayVn(8), "S08_10", version: 1), HttpStatusCode.UnprocessableEntity, "harvest.invalid_slot");
        await ExpectAsync(await RescheduleAsync(admin, p.Code, TodayVn(14), "S14_16", version: 7), HttpStatusCode.Conflict, "harvest.schedule_changed");
        await Br15Fixture.Body(await RescheduleAsync(admin, p.Code, TodayVn(8, addDays: 1), "S08_10", version: 1));

        Assert.Equal(("Resolved", "Rescheduled"), await IncidentAsync(id));
        var next = (await f.CurrentAsync(p.BatchId))!;
        Assert.NotEqual(p.AssignmentId, next.QcRecordId);
        Assert.Equal(("Pending", 2), (next.ResponseStatus, next.ScheduleVersion));
        Assert.Equal(p.QcUserId, next.QcUserId);
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code, assignmentId: p.AssignmentId, scheduleVersion: 1),
            HttpStatusCode.Conflict, "harvest.assignment_changed");
        await Br15Fixture.Body(await f.RespondAsync(p.Qc, next.QcRecordId));
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code), HttpStatusCode.UnprocessableEntity, "harvest.checkin_too_early");
        await ExpectAsync(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null), HttpStatusCode.UnprocessableEntity, "harvest.qc_not_ready");
        f.Clock.Set(TodayVn(8, addDays: 1));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
    }

    [Fact]
    public async Task An_approved_extension_moves_the_visit_and_invites_again_only_two_days_before()
    {
        f.Clock.Reset();
        await f.OnlyInspectorsAsync(2);
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var today = DateOnly.FromDateTime(TodayVn(5).DateTime);
        await using (var db = f.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchId == set.Batch.BatchId);
            var holding = await db.HoldingOperations.SingleAsync(h => h.BatchId == set.Batch.BatchId);
            var max = Features.Holding.HoldingRules.DayBounds(batch.CrabType).Max;
            holding.StockedAt = DateTimeOffset.UtcNow.AddDays(-(max - 10));
            holding.ExpectedEndDate = today;
            await db.SaveChangesAsync();
        }
        f.Clock.Set(TodayVn(5));
        await f.SweepAsync();
        var first = (await f.CurrentAsync(set.Batch.BatchId))!;
        using var farmer = set.Batch.Farmer.Client(f);
        using var admin = f.Admin();
        var pending = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{set.Batch.Code}/holding/extension",
            new { days = 5, reasonCode = "Undersized", reasonNote = "Mai còn mềm" }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/holding-extensions/{pending.GetProperty("id").GetInt64()}/decision",
            new { approve = true }));

        Assert.Null(await f.CurrentAsync(set.Batch.BatchId));
        await f.SweepAsync();
        Assert.Null(await f.CurrentAsync(set.Batch.BatchId));
        await using (var db = f.OpenDb())
        {
            var visit = await db.HarvestVisits.SingleAsync(v => v.BatchId == set.Batch.BatchId);
            Assert.Equal((today.AddDays(5), 2), (visit.ScheduledDate, visit.ScheduleVersion));
            Assert.Equal("Reassigned", (await db.QcAssignments.SingleAsync(a => a.QcRecordId == first.QcRecordId)).Status);
            Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == set.Batch.BatchId && i.Status == "Open"));
        }

        f.Clock.Set(TodayVn(9, addDays: 3));
        await f.SweepAsync();
        var again = (await f.CurrentAsync(set.Batch.BatchId))!;
        Assert.Equal((today.AddDays(5), 2), (again.ScheduledDate!.Value, again.ScheduleVersion));
    }

    [Fact]
    public async Task An_early_harvest_request_moves_the_visit_but_keeps_the_early_harvest_rules()
    {
        f.Clock.Reset();
        await f.OnlyInspectorsAsync(2);
        var set = await Br15Scenario.CrabsAsync(f, 1);
        await using (var db = f.OpenDb())
        {
            var holding = await db.HoldingOperations.SingleAsync(h => h.BatchId == set.Batch.BatchId);
            holding.ExpectedEndDate = DateOnly.FromDateTime(TodayVn(5).DateTime).AddDays(10);
            await db.SaveChangesAsync();
        }
        f.Clock.Set(TodayVn(5));
        await f.SweepAsync();
        Assert.Null(await f.CurrentAsync(set.Batch.BatchId));

        using var farmer = set.Batch.Farmer.Client(f);
        using var admin = f.Admin();
        var reports = $"/api/batches/{set.Batch.Code}/harvest-incidents";
        var asked = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, reports,
            new { kind = "RescheduleRequest", note = "Cua đạt sớm", requestedDate = DateOnly.FromDateTime(TodayVn(5).DateTime) }));
        var id = asked.GetProperty("id").GetInt64();
        await Br15Fixture.Body(await ResolveAsync(admin, id,
            new { action = "Reschedule", note = "Đồng ý xếp sớm", date = DateOnly.FromDateTime(TodayVn(5).DateTime), slotCode = "S08_10" }));
        Assert.Equal(("Resolved", "Rescheduled"), await IncidentAsync(id));

        var invited = (await f.CurrentAsync(set.Batch.BatchId))!;
        var qc = f.Qc(invited.QcUserId);
        await Br15Fixture.Body(await f.RespondAsync(qc, invited.QcRecordId));
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(qc, set.Batch.Code));
        await ExpectAsync(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null),
            HttpStatusCode.UnprocessableEntity, "harvest.early_reason_required");
    }

    [Fact]
    public async Task A_location_approval_cannot_be_reused_after_the_inspector_is_replaced()
    {
        var p = await f.PlanAsync(inspectors: 2);
        f.Clock.Set(TodayVn(8, 2));
        var asked = await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code, metres: 900, requestVerification: true));
        var id = asked.GetProperty("incidentId").GetInt64();
        using var admin = f.Admin();
        await Br15Fixture.Body(await ReplaceAsync(admin, p.Code, p.AssignmentId));

        Assert.Equal("Cancelled", (await IncidentAsync(id)).Status);
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "Approve", note = "Đồng ý" }), HttpStatusCode.Conflict, "harvest.incident_closed");
        await using var db = f.OpenDb();
        Assert.Null((await db.QcAssignments.SingleAsync(a => a.QcRecordId == p.AssignmentId)).ArrivedAt);
        Assert.Null((await f.CurrentAsync(p.BatchId))!.ArrivedAt);
    }

    [Fact]
    public async Task A_rejected_location_request_leaves_the_inspector_not_arrived_and_is_audited()
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(8, 2));
        var asked = await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code, metres: 900, requestVerification: true));
        var id = asked.GetProperty("incidentId").GetInt64();
        using var admin = f.Admin();
        await Br15Fixture.Body(await ResolveAsync(admin, id, new { action = "Reject", note = "Trại xác nhận chưa thấy người" }));

        Assert.Equal(("Resolved", "Rejected"), await IncidentAsync(id));
        await using var db = f.OpenDb();
        Assert.Null((await db.QcAssignments.SingleAsync(a => a.QcRecordId == p.AssignmentId)).ArrivedAt);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "harvest_incident" && a.EntityId == id && a.ActionType == "resolve_reject"));
    }

    [Theory]
    [InlineData("SiteNotReady")]
    [InlineData("FarmerAbsent")]
    public async Task A_problem_at_the_farm_blocks_the_start_without_blaming_the_inspector(string kind)
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        var reported = await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, $"/api/batches/{p.Code}/harvest-incidents",
            new { kind, note = "Chưa thể mở dàn hộp" }));
        var id = reported.GetProperty("id").GetInt64();
        await ExpectAsync(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null),
            HttpStatusCode.UnprocessableEntity, "harvest.blocked_by_incident");
        f.Clock.Set(TodayVn(8, 45));
        await f.SweepAsync();
        await using (var db = f.OpenDb())
        {
            Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == p.BatchId && i.Kind == "QcNoShow"));
            Assert.Equal("InProduction", (await db.Batches.SingleAsync(b => b.BatchId == p.BatchId)).Status);
        }

        using var admin = f.Admin();
        var handled = await Br15Fixture.Body(await ResolveAsync(admin, id, new { action = "Dismiss", note = "Trại đã sẵn sàng", cause = "Farm" }));
        Assert.Equal(("Resolved", "Farm"), (handled.GetProperty("status").GetString(), handled.GetProperty("cause").GetString()));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
    }

    [Fact]
    public async Task Acknowledging_an_urgent_incident_stops_the_reminders_and_a_no_show_cannot_be_dismissed()
    {
        var (p, id) = await NoShowAsync();
        using var admin = f.Admin();
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "Dismiss", note = "Bỏ qua" }),
            HttpStatusCode.UnprocessableEntity, "harvest.action_not_allowed");
        var seen = await Br15Fixture.Body(await ResolveAsync(admin, id, new { action = "Acknowledge" }));
        Assert.NotEqual(JsonValueKind.Null, seen.GetProperty("acknowledgedAt").ValueKind);
        f.Clock.Set(TodayVn(9, 30));
        await f.SweepAsync();
        await using var db = f.OpenDb();
        Assert.Equal(0, await db.UserNotifications.CountAsync(n => n.DedupeKey!.StartsWith($"harvest:remind:{id}:")));
    }

    [Fact]
    public async Task A_session_that_already_started_cannot_be_rescheduled()
    {
        var p = await f.PlanAsync(inspectors: 2);
        var asked = await Br15Fixture.Body(await Br15Fixture.PostJson(p.Farmer, $"/api/batches/{p.Code}/harvest-incidents",
            new { kind = "RescheduleRequest", note = "Xin dời sang mai", requestedDate = DateOnly.FromDateTime(TodayVn(0, addDays: 1).DateTime) }));
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));

        // Lời xin đổi lịch gửi trước đó hết hiệu lực khi buổi đã bắt đầu.
        Assert.Equal("Cancelled", (await IncidentAsync(asked.GetProperty("id").GetInt64())).Status);
        using var admin = f.Admin();
        await ExpectAsync(await RescheduleAsync(admin, p.Code, TodayVn(0, addDays: 1), "S08_10", 1),
            HttpStatusCode.UnprocessableEntity, "harvest.already_started");
        Assert.Equal(p.AssignmentId, (await f.CurrentAsync(p.BatchId))!.QcRecordId);
        // Màn hình Admin cần biết buổi đã bắt đầu để không mời bấm "Đổi lịch".
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Farmer, $"/api/batches/{p.Code}/harvest-incidents", new { kind = "Interruption", note = "Mất điện" }));
        var listed = (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/harvest-incidents?batchCode={p.Code}"))).GetProperty("items")[0];
        Assert.True(listed.GetProperty("harvestStarted").GetBoolean());
    }

    [Fact]
    public async Task The_admin_can_set_the_date_of_a_lot_that_has_no_visit_yet()
    {
        f.Clock.Reset();
        await f.OnlyInspectorsAsync(1);
        var set = await Br15Scenario.CrabsAsync(f, 1);
        await using (var db = f.OpenDb())
            await db.HoldingOperations.Where(h => h.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.ExpectedEndDate, DateOnly.FromDateTime(TodayVn(5).DateTime).AddDays(30)));
        f.Clock.Set(TodayVn(5));
        using var admin = f.Admin();

        await Br15Fixture.Body(await RescheduleAsync(admin, set.Batch.Code, TodayVn(0, addDays: 1), "S08_10", 0));

        await using var check = f.OpenDb();
        var visit = await check.HarvestVisits.SingleAsync(v => v.BatchId == set.Batch.BatchId);
        Assert.Equal((DateOnly.FromDateTime(TodayVn(0, addDays: 1).DateTime), "S08_10"), (visit.ScheduledDate, visit.SlotCode));
    }

    [Fact]
    public async Task Checking_in_closes_the_earlier_request_to_give_up_the_job()
    {
        var p = await f.PlanAsync();
        await Br15Fixture.Body(await f.RespondAsync(p.Qc, p.AssignmentId, "Return", "Bận việc nhà"));
        var id = await IncidentIdAsync(p.BatchId, "QcUnavailable");
        f.Clock.Set(TodayVn(8));

        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));

        Assert.Equal(("Resolved", "Arrived"), await IncidentAsync(id));
    }
}
