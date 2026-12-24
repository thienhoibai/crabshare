using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T01, T04, T10–T13: lập lịch, điểm danh có xác minh vị trí và điều kiện bắt đầu thu hoạch.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcCheckInTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    [Fact]
    public async Task Planning_twice_creates_one_visit_one_assignment_at_the_batch_farm_and_one_notice()
    {
        var p = await f.PlanAsync(inspectors: 3, accept: false);
        await Task.WhenAll(f.SweepAsync(), f.SweepAsync());

        await using var db = f.OpenDb();
        var visit = await db.HarvestVisits.SingleAsync(v => v.BatchId == p.BatchId);
        Assert.Equal("S08_10", visit.SlotCode);
        Assert.Equal(8.7600m, visit.SiteLatitude);
        var assignments = await db.QcAssignments.Where(a => a.BatchId == p.BatchId && a.AssignmentKind == "GradingSession").ToListAsync();
        var one = Assert.Single(assignments);
        Assert.Equal(("Harvest", "Pending", "S08_10"), (one.SchedulePurpose, one.ResponseStatus, one.ScheduledSlotCode));
        Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == p.QcUserId && n.DedupeKey!.StartsWith("harvest:")));
    }

    [Fact]
    public async Task Harvest_cannot_start_until_the_assigned_inspector_accepts_and_checks_in_on_site()
    {
        var p = await f.PlanAsync(accept: false);
        var start = $"/api/batches/{p.Code}/start-harvest";
        await ExpectAsync(await p.Farmer.PostAsync(start, null), HttpStatusCode.UnprocessableEntity, "harvest.qc_not_ready");

        var view = await f.VisitAsync(p.Qc, p.Code);
        Assert.True(view.GetProperty("canRespond").GetBoolean());
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code), HttpStatusCode.UnprocessableEntity, "harvest.not_accepted");
        await Br15Fixture.Body(await f.RespondAsync(p.Qc, p.AssignmentId));
        view = await f.VisitAsync(p.Farmer, p.Code);
        Assert.Equal("Accepted", view.GetProperty("responseStatus").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, view.GetProperty("arrivedAt").ValueKind);
        Assert.False(view.GetProperty("canStartHarvest").GetBoolean());

        // Đã nhận lịch nhưng chưa có mặt: gọi API trực tiếp vẫn bị chặn, Lô giữ nguyên InProduction.
        await ExpectAsync(await p.Farmer.PostAsync(start, null), HttpStatusCode.UnprocessableEntity, "harvest.qc_not_ready");
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code), HttpStatusCode.UnprocessableEntity, "harvest.checkin_too_early");

        f.Clock.Set(TodayVn(7, 45));
        Assert.True((await f.VisitAsync(p.Qc, p.Code)).GetProperty("canCheckIn").GetBoolean());
        var first = await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        f.Clock.Set(TodayVn(7, 50));
        var again = await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        Assert.Equal(TodayVn(7, 45), first.GetProperty("arrivedAt").GetDateTimeOffset());
        Assert.Equal(TodayVn(7, 45), again.GetProperty("arrivedAt").GetDateTimeOffset());

        // Có mặt rồi nhưng chưa bắt đầu thu hoạch thì chưa cân được.
        Assert.False((await f.VisitAsync(p.Qc, p.Code)).GetProperty("canMeasure").GetBoolean());
        Assert.True((await f.VisitAsync(p.Farmer, p.Code)).GetProperty("canStartHarvest").GetBoolean());
        await Br15Fixture.Body(await p.Farmer.PostAsync(start, null));
        Assert.True((await f.VisitAsync(p.Qc, p.Code)).GetProperty("canMeasure").GetBoolean());

        await using var db = f.OpenDb();
        Assert.Equal("Harvesting", (await db.Batches.SingleAsync(b => b.BatchId == p.BatchId)).Status);
        Assert.Equal(1, await db.QcAssignments.CountAsync(a => a.BatchId == p.BatchId && a.AssignmentKind == "GradingSession"));
        var assignment = await db.QcAssignments.SingleAsync(a => a.QcRecordId == p.AssignmentId);
        Assert.Equal(("Gps", TodayVn(5)), (assignment.ArrivalMethod, assignment.RespondedAt!.Value));
    }

    [Theory]
    [InlineData(1000, 10, 3, "harvest.checkin_out_of_radius")]
    [InlineData(40, 250, 3, "harvest.checkin_inaccurate")]
    [InlineData(40, 10, 600, "harvest.checkin_stale_location")]
    public async Task An_unreliable_location_is_never_accepted_on_its_own(double metres, int accuracy, int age, string code)
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(8));
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code, metres, accuracy, sampleAgeSeconds: age), HttpStatusCode.UnprocessableEntity, code);
        await ExpectAsync(await Br15Fixture.PostJson(p.Qc, $"/api/qc/batches/{p.Code}/grading/check-in", new { }),
            HttpStatusCode.UnprocessableEntity, "harvest.checkin_no_location");
        await using var db = f.OpenDb();
        Assert.Null((await db.QcAssignments.SingleAsync(a => a.QcRecordId == p.AssignmentId)).ArrivedAt);
        Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == p.BatchId));
    }

    [Fact]
    public async Task The_admin_can_verify_an_out_of_radius_check_in_and_the_request_shows_coordinates_only_to_them()
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(8, 2));
        var asked = await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code, metres: 900, requestVerification: true));
        Assert.Equal("PendingVerification", asked.GetProperty("status").GetString());
        await ExpectAsync(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null), HttpStatusCode.UnprocessableEntity, "harvest.qc_not_ready");

        var forFarmer = (await f.VisitAsync(p.Farmer, p.Code)).GetProperty("incidents")[0];
        Assert.Equal("LocationCheck", forFarmer.GetProperty("kind").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, forFarmer.GetProperty("location").ValueKind);
        using var admin = f.Admin();
        var listed = (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/harvest-incidents?batchCode={p.Code}"))).GetProperty("items")[0];
        Assert.InRange(listed.GetProperty("incident").GetProperty("location").GetProperty("distanceM").GetInt32(), 880, 920);
        var id = listed.GetProperty("incident").GetProperty("id").GetInt64();

        f.Clock.Set(TodayVn(8, 10));
        await ExpectAsync(await Br15Fixture.PostJson(admin, $"/api/admin/harvest-incidents/{id}/resolve", new { action = "Approve" }),
            HttpStatusCode.UnprocessableEntity, "harvest.note_required");
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/harvest-incidents/{id}/resolve", new { action = "Approve", note = "Chủ trại xác nhận qua điện thoại" }));

        await using (var db = f.OpenDb())
        {
            var assignment = await db.QcAssignments.SingleAsync(a => a.QcRecordId == p.AssignmentId);
            Assert.Equal(("AdminVerified", TodayVn(8, 10), (long?)f.AdminId), (assignment.ArrivalMethod, assignment.ArrivedAt!.Value, assignment.ArrivalConfirmedBy));
            Assert.Null(assignment.ArrivalDistanceM);
        }
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
    }

    [Fact]
    public async Task A_check_in_from_an_earlier_day_does_not_allow_a_later_start()
    {
        var p = await f.PlanAsync();
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        f.Clock.Set(TodayVn(8, addDays: 1));
        await ExpectAsync(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null), HttpStatusCode.UnprocessableEntity, "harvest.visit_expired");
    }

    [Fact]
    public async Task Another_inspector_or_a_stale_screen_cannot_check_in()
    {
        var p = await f.PlanAsync(inspectors: 2);
        var other = f.Qc(p.Inspectors.First(id => id != p.QcUserId));
        f.Clock.Set(TodayVn(8));
        await ExpectAsync(await Br15Fixture.PostJson(other, $"/api/qc/batches/{p.Code}/grading/check-in", new { }), HttpStatusCode.Forbidden, "qc.not_assigned");
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code, assignmentId: p.AssignmentId + 999), HttpStatusCode.Conflict, "harvest.assignment_changed");
        await ExpectAsync(await f.CheckInAsync(p.Qc, p.Code, scheduleVersion: 9), HttpStatusCode.Conflict, "harvest.schedule_changed");
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"/api/batches/{p.Code}/harvest-visit")).StatusCode);
    }
}
