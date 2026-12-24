using System.Net;
using CrabShare.Api.Common.Auth;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T30: người khác Lô không xem được sự cố, vị trí và không đổi được người kiểm.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcAccessTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    [Fact]
    public async Task Outsiders_cannot_read_the_visit_report_on_it_or_change_who_inspects()
    {
        var other = await f.PlanAsync();
        var p = await f.PlanAsync(inspectors: 1);
        var stranger = f.Qc(await f.CreateUserAsync("Người kiểm lạ", Roles.QcInspector));
        var path = $"/api/batches/{p.Code}/harvest-visit";

        // Hộ nuôi khác.
        Assert.Contains((await other.Farmer.GetAsync(path)).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });
        Assert.Contains((await Br15Fixture.PostJson(other.Farmer, $"/api/batches/{p.Code}/harvest-incidents", new { kind = "Interruption" })).StatusCode,
            new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound });

        // Nhân viên kiểm phẩm không được phân cho Lô này.
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.RespondAsync(stranger, p.AssignmentId)).StatusCode);
        await ExpectAsync(await f.CheckInAsync(stranger, p.Code, assignmentId: p.AssignmentId, scheduleVersion: 1), HttpStatusCode.Forbidden, "qc.not_assigned");
        await ExpectAsync(await Br15Fixture.PostJson(stranger, $"/api/qc/batches/{p.Code}/grading/pause", new { reason = "Break" }),
            HttpStatusCode.Forbidden, "qc.not_assigned");

        // Đổi người, dời lịch và hàng sự cố chỉ dành cho Admin.
        foreach (var client in new[] { p.Farmer, p.Qc })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/harvest-incidents")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(client, $"/api/admin/batches/{p.Code}/grading-qc/replace",
                new { expectedAssignmentId = p.AssignmentId, reason = "Đổi" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(client, $"/api/admin/batches/{p.Code}/harvest-visit/reschedule",
                new { date = DateOnly.FromDateTime(TodayVn(0, addDays: 2).Date), reason = "Đổi" })).StatusCode);
        }

        await using var db = f.OpenDb();
        Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == p.BatchId));
        Assert.Null((await db.QcAssignments.SingleAsync(a => a.QcRecordId == p.AssignmentId)).ArrivedAt);
    }
}
