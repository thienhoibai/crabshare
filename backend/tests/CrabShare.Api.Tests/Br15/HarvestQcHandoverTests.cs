using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T15–T19: tạm dừng, tiếp tục và bàn giao phần việc còn lại của buổi kiểm đang diễn ra.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcHandoverTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    private async Task<Planned> RunningAsync(int crabs = 3, int inspectors = 2)
    {
        var p = await f.PlanAsync(crabs: crabs, inspectors: inspectors);
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
        return p;
    }

    private static async Task<string> OpenManualAsync(HttpClient qc, string crabCode)
        => (await Br15Fixture.Body(await Br15Fixture.PostJson(qc, "/api/measurement-sessions", new { crabCode, procedure = "Manual" })))
            .GetProperty("sessionNo").GetString()!;

    private static Task<HttpResponseMessage> ValuesAsync(HttpClient qc, string sessionNo)
        => Br15Fixture.PostJson(qc, $"/api/measurement-sessions/{sessionNo}/values", new { weightG = 410m, carapaceLengthCm = 8.3m });

    /// <summary>Cân tay một con, trả số quyết định đang chờ duyệt.</summary>
    private static async Task<string> WeighAsync(HttpClient qc, string crabCode)
    {
        var no = await OpenManualAsync(qc, crabCode);
        return (await Br15Fixture.Body(await ValuesAsync(qc, no))).GetProperty("decision").GetProperty("decisionNo").GetString()!;
    }

    private static Task<HttpResponseMessage> ApproveAsync(HttpClient qc, string decisionNo)
        => Br15Fixture.PostJson(qc, $"/api/grade-decisions/{decisionNo}/approve", new { });

    private static Task<HttpResponseMessage> PauseAsync(HttpClient qc, string code, string reason, string? note = null)
        => Br15Fixture.PostJson(qc, $"/api/qc/batches/{code}/grading/pause", new { reason, note });

    private static Task<HttpResponseMessage> ResumeAsync(HttpClient qc, string code)
        => qc.PostAsync($"/api/qc/batches/{code}/grading/resume", null);

    /// <summary>Admin đổi người, người mới nhận lịch và điểm danh.</summary>
    private async Task<(long UserId, HttpClient Client)> HandOverAsync(Planned p, bool checkIn = true)
    {
        using var admin = f.Admin();
        var current = (await f.CurrentAsync(p.BatchId))!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{p.Code}/grading-qc/replace",
            new { expectedAssignmentId = current.QcRecordId, reason = "Người cũ phải về" }));
        var next = (await f.CurrentAsync(p.BatchId))!;
        var qc = f.Qc(next.QcUserId);
        await Br15Fixture.Body(await f.RespondAsync(qc, next.QcRecordId));
        if (checkIn) await Br15Fixture.Body(await f.CheckInAsync(qc, p.Code));
        return (next.QcUserId, qc);
    }

    [Fact]
    public async Task A_break_blocks_every_write_keeps_the_data_and_the_same_inspector_resumes()
    {
        var p = await RunningAsync();
        var codes = p.Set.CrabCodes;
        var draft = await WeighAsync(p.Qc, codes[0]);
        var open = await OpenManualAsync(p.Qc, codes[1]);

        await ExpectAsync(await PauseAsync(p.Qc, p.Code, "Other"), HttpStatusCode.UnprocessableEntity, "harvest.note_required");
        await Br15Fixture.Body(await PauseAsync(p.Qc, p.Code, "Break"));
        await ExpectAsync(await ApproveAsync(p.Qc, draft), HttpStatusCode.UnprocessableEntity, "harvest.session_paused");
        await ExpectAsync(await ValuesAsync(p.Qc, open), HttpStatusCode.UnprocessableEntity, "harvest.session_paused");
        await ExpectAsync(await Br15Fixture.PostJson(p.Qc, "/api/measurement-sessions", new { crabCode = codes[2], procedure = "Manual" }),
            HttpStatusCode.UnprocessableEntity, "harvest.session_paused");
        var seen = await f.VisitAsync(p.Farmer, p.Code);
        Assert.Equal((true, "Break"), (seen.GetProperty("paused").GetBoolean(), seen.GetProperty("pauseReason").GetString()));
        var mine = await f.VisitAsync(p.Qc, p.Code);
        Assert.Equal((true, false), (mine.GetProperty("canResume").GetBoolean(), mine.GetProperty("canMeasure").GetBoolean()));

        await Br15Fixture.Body(await ResumeAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await ValuesAsync(p.Qc, open));
        await Br15Fixture.Body(await ApproveAsync(p.Qc, draft));
    }

    [Fact]
    public async Task A_handover_moves_only_the_unfinished_work_and_keeps_every_earlier_result()
    {
        var p = await RunningAsync(crabs: 40, inspectors: 3);
        var codes = p.Set.CrabCodes;
        for (var i = 0; i < 25; i++) await Br15Fixture.Body(await ApproveAsync(p.Qc, await WeighAsync(p.Qc, codes[i])));
        var draft = await WeighAsync(p.Qc, codes[25]);
        var held = await WeighAsync(p.Qc, codes[26]);
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, $"/api/grade-decisions/{held}/hold", new { reason = "Càng yếu" }));

        await Br15Fixture.Body(await PauseAsync(p.Qc, p.Code, "Handover"));
        await ExpectAsync(await ResumeAsync(p.Qc, p.Code), HttpStatusCode.UnprocessableEntity, "harvest.handover_pending");
        using var admin = f.Admin();
        var listed = (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/harvest-incidents?batchCode={p.Code}&kind=Handover"))).GetProperty("items")[0];
        var progress = listed.GetProperty("progress");
        Assert.Equal((40, 25, 2, 1, 13), (progress.GetProperty("total").GetInt32(), progress.GetProperty("decided").GetInt32(),
            progress.GetProperty("awaitingReview").GetInt32(), progress.GetProperty("awaitingSecondQc").GetInt32(),
            progress.GetProperty("notMeasured").GetInt32()));
        long second;
        await using (var db = f.OpenDb())
            second = (await db.QcAssignments.SingleAsync(a => a.BatchId == p.BatchId && a.AssignmentKind == "SecondReview")).QcUserId;

        var (nextId, next) = await HandOverAsync(p, checkIn: false);
        Assert.NotEqual(second, nextId);
        await ExpectAsync(await ApproveAsync(next, draft), HttpStatusCode.UnprocessableEntity, "grading.checkin_required");
        await Br15Fixture.Body(await f.CheckInAsync(next, p.Code));
        await ExpectAsync(await ApproveAsync(next, draft), HttpStatusCode.UnprocessableEntity, "harvest.session_paused");
        // Người cũ còn mở trang cũng không ghi được gì nữa.
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(p.Qc, draft)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ResumeAsync(p.Qc, p.Code)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Br15Fixture.PostJson(p.Qc, "/api/measurement-sessions", new { crabCode = codes[30], procedure = "Manual" })).StatusCode);

        await Br15Fixture.Body(await ResumeAsync(next, p.Code));
        await Br15Fixture.Body(await ApproveAsync(next, draft));
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(next, held)).StatusCode);

        await using (var db = f.OpenDb())
        {
            var approved = await db.GradeDecisions.Where(d => d.BatchId == p.BatchId && d.IsCurrent && d.Status == "Approved").ToListAsync();
            Assert.Equal(26, approved.Count);
            Assert.Equal(25, approved.Count(d => d.DecidedBy == p.QcUserId));
            Assert.Equal(second, (await db.QcAssignments.SingleAsync(a => a.BatchId == p.BatchId && a.AssignmentKind == "SecondReview")).QcUserId);
            var batch = await db.Batches.SingleAsync(b => b.BatchId == p.BatchId);
            Assert.Equal(("Harvesting", TodayVn(8)), (batch.Status, batch.HarvestStartedAt!.Value));
        }
    }

    [Fact]
    public async Task An_unsaved_manual_weighing_is_cancelled_on_replacement_and_reopened_once()
    {
        var p = await RunningAsync();
        var crab = p.Set.CrabCodes[0];
        var old = await OpenManualAsync(p.Qc, crab);
        await Br15Fixture.Body(await PauseAsync(p.Qc, p.Code, "Handover"));
        var (_, next) = await HandOverAsync(p);
        await Br15Fixture.Body(await ResumeAsync(next, p.Code));

        var again = await OpenManualAsync(next, crab);
        Assert.NotEqual(old, again);
        await using var db = f.OpenDb();
        var session = await db.MeasurementSessions.SingleAsync(s => s.SessionNo == old);
        Assert.Equal("Cancelled", session.Status);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "measurement_session" && a.EntityId == session.MeasurementRecordId &&
            a.ActionType == "cancel_handover"));
        Assert.Equal(1, await db.MeasurementSessions.CountAsync(s => s.BatchId == p.BatchId && s.Status == "Open"));
    }

    [Fact]
    public async Task A_station_that_is_still_working_is_neither_freed_nor_duplicated_at_handover()
    {
        var p = await RunningAsync();
        var crab = p.Set.CrabCodes[0];
        long siteId;
        await using (var db = f.OpenDb()) siteId = (await db.HarvestVisits.SingleAsync(v => v.BatchId == p.BatchId)).SiteId!.Value;
        using var admin = f.Admin();
        var registered = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices",
            new { deviceCode = $"ST-{f.Next()}", deviceType = "Station", operatorId = p.Set.Batch.Farmer.OperatorId, siteId, cameraHeightMm = 370 }));
        var station = registered.GetProperty("device").GetProperty("deviceCode").GetString()!;
        var work = $"/api/qc/batches/{p.Code}/devices/{station}/work";
        var chosen = await Br15Fixture.Body(await p.Qc.PutAsJsonAsync(work, new { mode = "Grading", reference = p.Code }));
        var workId = chosen.GetProperty("id").GetGuid();
        var opened = await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, "/api/measurement-sessions", new { crabCode = crab, stationCode = station }));
        var sessionNo = opened.GetProperty("sessionNo").GetString()!;

        await Br15Fixture.Body(await PauseAsync(p.Qc, p.Code, "Station"));
        await ExpectAsync(await p.Qc.PostAsync($"/api/qc/batches/{p.Code}/devices/{station}/measurement-sessions/{sessionNo}/start", null),
            HttpStatusCode.UnprocessableEntity, "harvest.session_paused");
        await Br15Fixture.Body(await p.Qc.GetAsync(work));
        await Br15Fixture.Body(await PauseAsync(p.Qc, p.Code, "Handover"));
        var (_, next) = await HandOverAsync(p);
        await Br15Fixture.Body(await ResumeAsync(next, p.Code));

        await ExpectAsync(await next.PutAsJsonAsync(work, new { expectedId = workId }), HttpStatusCode.Conflict, "device.work_busy");
        await ExpectAsync(await Br15Fixture.PostJson(next, "/api/measurement-sessions", new { crabCode = crab, procedure = "Manual" }),
            HttpStatusCode.Conflict, "grading.crab_session_open");
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Qc.PutAsJsonAsync(work, new { expectedId = workId })).StatusCode);
        await Br15Fixture.Body(await next.PostAsync($"/api/measurement-sessions/{sessionNo}/cancel", null));
        await Br15Fixture.Body(await next.PutAsJsonAsync(work, new { expectedId = workId }));
        await OpenManualAsync(next, crab);
    }

    [Fact]
    public async Task The_admin_can_lock_a_running_session_and_then_let_the_same_inspector_continue()
    {
        var p = await RunningAsync();
        using var admin = f.Admin();
        var lockUrl = $"/api/admin/batches/{p.Code}/grading/pause";
        await ExpectAsync(await Br15Fixture.PostJson(admin, lockUrl, new { reason = "Break" }), HttpStatusCode.UnprocessableEntity, "harvest.note_required");
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Farmer, $"/api/batches/{p.Code}/harvest-incidents", new { kind = "Interruption" }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, lockUrl, new { reason = "Other", note = "Người kiểm mất liên lạc" }));
        await ExpectAsync(await ResumeAsync(p.Qc, p.Code), HttpStatusCode.UnprocessableEntity, "harvest.handover_pending");

        var rows = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/harvest-incidents?batchCode={p.Code}&kind=Handover"));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin,
            $"/api/admin/harvest-incidents/{rows.GetProperty("items")[0].GetProperty("incident").GetProperty("id").GetInt64()}/resolve",
            new { action = "Dismiss", note = "Đã liên lạc lại được" }));
        await Br15Fixture.Body(await ResumeAsync(p.Qc, p.Code));
        await using var db = f.OpenDb();
        Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == p.BatchId && i.Status == "Open"));
    }

    [Fact]
    public async Task A_station_result_that_arrives_after_the_handover_stays_on_its_own_session()
    {
        var p = await RunningAsync();
        var crab = p.Set.CrabCodes[0];
        long siteId;
        await using (var db = f.OpenDb()) siteId = (await db.HarvestVisits.SingleAsync(v => v.BatchId == p.BatchId)).SiteId!.Value;
        using var admin = f.Admin();
        var registered = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices",
            new { deviceCode = $"ST-{f.Next()}", deviceType = "Station", operatorId = p.Set.Batch.Farmer.OperatorId, siteId, cameraHeightMm = 370 }));
        var station = registered.GetProperty("device").GetProperty("deviceCode").GetString()!;
        await Br15Fixture.Body(await p.Qc.PutAsJsonAsync($"/api/qc/batches/{p.Code}/devices/{station}/work", new { mode = "Grading", reference = p.Code }));
        var opened = await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, "/api/measurement-sessions", new { crabCode = crab, stationCode = station }));
        var sessionNo = opened.GetProperty("sessionNo").GetString()!;

        await Br15Fixture.Body(await PauseAsync(p.Qc, p.Code, "Handover"));
        var (_, next) = await HandOverAsync(p);

        // Trạm gửi xong sau khi đã đổi người.
        using var device = f.Factory.CreateClient();
        device.DefaultRequestHeaders.Add("X-Device-Key", registered.GetProperty("deviceKey").GetString());
        var id = Guid.NewGuid();
        var meta = new
        {
            sessionNo, crabTag = opened.GetProperty("gradeAiTag").GetString() ?? crab, messageId = id, deviceCode = station, deviceType = "Station",
            firmwareVersion = "0.3.1", capturedAt = DateTimeOffset.UtcNow.AddSeconds(-2), weightG = 412.3m, weightSamples = 10, weightRangeG = 0.1m,
            tofMm = 318, cameraHeightMm = 370, lastCalibratedAt = DateTimeOffset.UtcNow.AddDays(-1),
            presets = new { white = new { exposureUs = 12000, gain = 1.0, lensPosition = 3.25 }, red = new { exposureUs = 4000, gain = 1.0, lensPosition = 3.25 } },
            doorClosed = true,
        };
        var form = new MultipartFormDataContent { { new StringContent(JsonSerializer.Serialize(meta, Br15Fixture.Json)), "meta" } };
        foreach (var name in new[] { "white", "red" })
        {
            var part = new ByteArrayContent(Br15Scenario.Jpeg(name + crab));
            part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(part, name, $"{name}.jpg");
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/devices/ingest/measurements") { Content = form };
        request.Headers.Add("Idempotency-Key", id.ToString());
        Assert.Equal(HttpStatusCode.Accepted, (await device.SendAsync(request)).StatusCode);

        var measured = await Br15Fixture.Body(await next.GetAsync($"/api/measurement-sessions/{sessionNo}/measurements"));
        var decision = measured.GetProperty("decision");
        Assert.Equal("Draft", decision.GetProperty("status").GetString());
        await using (var db = f.OpenDb())
        {
            var unit = await db.CrabUnits.SingleAsync(c => c.CrabCode == crab);
            Assert.Equal(1, await db.MeasurementSessions.CountAsync(s => s.CrabUnitId == unit.CrabUnitId));
        }
        await Br15Fixture.Body(await ResumeAsync(next, p.Code));
        await Br15Fixture.Body(await ApproveAsync(next, decision.GetProperty("decisionNo").GetString()!));
    }
}
