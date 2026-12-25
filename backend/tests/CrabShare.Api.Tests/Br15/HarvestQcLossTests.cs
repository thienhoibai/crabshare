using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T20–T26, T29, T30: hộp trống, giải trình, xác minh, thất thoát và tiến độ đóng Lô.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcLossTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    private async Task<Planned> RunningAsync(int crabs = 3, int inspectors = 2)
    {
        var p = await f.PlanAsync(crabs: crabs, inspectors: inspectors);
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
        return p;
    }

    private static MultipartFormDataContent Form(string? photo, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        if (photo is not null)
        {
            var part = new ByteArrayContent(Br15Scenario.Jpeg(photo));
            part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(part, "photo", "box.jpg");
        }
        return form;
    }

    private async Task<HttpResponseMessage> MissingAsync(HttpClient qc, string code, string crabCode, bool photo = true, string? slot = null)
        => await qc.PostAsync($"/api/qc/batches/{code}/harvest-incidents/missing-crab",
            Form(photo ? "empty" + crabCode : null, ("crabCode", crabCode), ("slotCode", slot ?? await SlotOfAsync(crabCode))));

    /// <summary>Hộp đang giữ con cua, như người kiểm đọc trên màn hình.</summary>
    private async Task<string> SlotOfAsync(string crabCode)
    {
        await using var db = f.OpenDb();
        return await (from a in db.BoxAssignments
                      join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                      join s in db.PhysicalSlots on a.SlotId equals s.SlotId
                      where a.LeftAt == null && c.CrabCode == crabCode
                      select s.SlotCode).FirstOrDefaultAsync() ?? "0001";
    }

    private async Task<long> ReportAsync(Planned p, string crabCode)
        => (await Br15Fixture.Body(await MissingAsync(p.Qc, p.Code, crabCode))).GetProperty("id").GetInt64();

    private static Task<HttpResponseMessage> ResolveAsync(HttpClient admin, long id, object body)
        => Br15Fixture.PostJson(admin, $"/api/admin/harvest-incidents/{id}/resolve", body);

    private static Task<HttpResponseMessage> OpenAsync(HttpClient qc, string crabCode)
        => Br15Fixture.PostJson(qc, "/api/measurement-sessions", new { crabCode, procedure = "Manual" });

    private static async Task<string> WeighAsync(HttpClient qc, string crabCode)
    {
        var no = (await Br15Fixture.Body(await OpenAsync(qc, crabCode))).GetProperty("sessionNo").GetString();
        var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/measurement-sessions/{no}/values",
            new { weightG = 410m, carapaceLengthCm = 8.3m }));
        return measured.GetProperty("decision").GetProperty("decisionNo").GetString()!;
    }

    private static async Task ApproveAsync(HttpClient qc, string crabCode)
        => await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{await WeighAsync(qc, crabCode)}/approve", new { }));

    private async Task<(string Batch, string Crab, int LostEvents, string? LeaveReason, int OpenBoxes)> StateAsync(Planned p, string crabCode)
    {
        await using var db = f.OpenDb();
        var crab = await db.CrabUnits.SingleAsync(c => c.CrabCode == crabCode);
        var boxes = await db.BoxAssignments.Where(a => a.CrabUnitId == crab.CrabUnitId).ToListAsync();
        return ((await db.Batches.SingleAsync(b => b.BatchId == p.BatchId)).Status, crab.InventoryStatus,
            await db.InventoryEvents.CountAsync(e => e.CrabUnitId == crab.CrabUnitId && e.EventType == "Lost"),
            boxes.Where(b => b.LeftAt != null).Select(b => b.LeaveReason).LastOrDefault(), boxes.Count(b => b.LeftAt == null));
    }

    private static (int Decided, int NotMeasured, int Verifying, int Lost) Progress(JsonElement view)
    {
        var p = view.GetProperty("progress");
        return (p.GetProperty("decided").GetInt32(), p.GetProperty("notMeasured").GetInt32(), p.GetProperty("verifying").GetInt32(),
            p.GetProperty("lost").GetInt32());
    }

    [Fact]
    public async Task One_empty_box_report_locks_only_that_crab_and_a_repeat_is_the_same_incident()
    {
        var p = await RunningAsync();
        var missing = p.Set.CrabCodes[0];
        await ExpectAsync(await MissingAsync(p.Qc, p.Code, missing, photo: false), HttpStatusCode.UnprocessableEntity, "harvest.photo_required");
        Assert.Equal(HttpStatusCode.Forbidden, (await MissingAsync(p.Farmer, p.Code, missing)).StatusCode);
        var other = f.Qc(p.Inspectors.First(i => i != p.QcUserId));
        Assert.Equal(HttpStatusCode.Forbidden, (await MissingAsync(other, p.Code, missing)).StatusCode);

        var both = await Task.WhenAll(MissingAsync(p.Qc, p.Code, missing), MissingAsync(p.Qc, p.Code, missing));
        var ids = new List<long>();
        foreach (var response in both) ids.Add((await Br15Fixture.Body(response)).GetProperty("id").GetInt64());
        Assert.Equal(ids[0], ids[1]);

        Assert.Equal(("Harvesting", "Holding", 0, (string?)null, 1), await StateAsync(p, missing));
        var view = await f.VisitAsync(p.Qc, p.Code);
        Assert.Equal((0, 2, 1, 0), Progress(view));
        Assert.Equal(missing, view.GetProperty("incidents")[0].GetProperty("crabCode").GetString());
        var summary = await Br15Fixture.Body(await p.Farmer.GetAsync($"/api/batches/{p.Code}/grading"));
        Assert.Equal((2, 1), (summary.GetProperty("notMeasured").GetInt32(), summary.GetProperty("verifying").GetInt32()));
        await ExpectAsync(await OpenAsync(p.Qc, missing), HttpStatusCode.UnprocessableEntity, "grading.crab_under_verification");
        await ExpectAsync(await Br15Fixture.PostJson(p.Farmer, $"/api/crab-units/{missing}/events", new { eventType = "Died", evidenceId = 1 }),
            HttpStatusCode.UnprocessableEntity, "holding.crab_under_verification");
        await ExpectAsync(await Br15Fixture.PostJson(p.Farmer, $"/api/crab-units/{missing}/move", new { slotCode = "A-01" }),
            HttpStatusCode.UnprocessableEntity, "holding.crab_under_verification");
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
    }

    [Fact]
    public async Task A_crab_already_out_for_weighing_or_already_decided_cannot_be_reported_missing()
    {
        var p = await RunningAsync();
        await Br15Fixture.Body(await OpenAsync(p.Qc, p.Set.CrabCodes[0]));
        await ExpectAsync(await MissingAsync(p.Qc, p.Code, p.Set.CrabCodes[0]), HttpStatusCode.UnprocessableEntity, "harvest.crab_not_reportable");
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        await ExpectAsync(await MissingAsync(p.Qc, p.Code, p.Set.CrabCodes[1]), HttpStatusCode.UnprocessableEntity, "harvest.crab_not_reportable");
        await ExpectAsync(await MissingAsync(p.Qc, p.Code, "KHONGCO"), HttpStatusCode.UnprocessableEntity, "harvest.crab_not_reportable");
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.GradeDecisions.CountAsync(d => d.BatchId == p.BatchId && d.IsCurrent && d.Status == "Approved"));
        Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == p.BatchId));
    }

    [Fact]
    public async Task Twenty_nine_of_thirty_waits_for_the_verdict_and_a_found_crab_returns_once()
    {
        var p = await RunningAsync(crabs: 30);
        var missing = p.Set.CrabCodes[29];
        var id = await ReportAsync(p, missing);
        foreach (var code in p.Set.CrabCodes.Take(29)) await ApproveAsync(p.Qc, code);

        Assert.Equal("Harvesting", (await StateAsync(p, missing)).Batch);
        Assert.Equal((29, 0, 1, 0), Progress(await f.VisitAsync(p.Qc, p.Code)));

        using var admin = f.Admin();
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "Found" }), HttpStatusCode.UnprocessableEntity, "harvest.note_required");
        await Br15Fixture.Body(await ResolveAsync(admin, id, new { action = "Found", note = "Cua ở hộp bên cạnh" }));
        Assert.Equal((29, 1, 0, 0), Progress(await f.VisitAsync(p.Qc, p.Code)));
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "ConfirmLost", note = "Nhầm" }), HttpStatusCode.Conflict, "harvest.incident_closed");

        await ApproveAsync(p.Qc, missing);
        var state = await StateAsync(p, missing);
        Assert.Equal(("Selling", "Graded", 0), (state.Batch, state.Crab, state.LostEvents));
        await using var db = f.OpenDb();
        Assert.Equal(30, await db.GradeDecisions.CountAsync(d => d.BatchId == p.BatchId && d.IsCurrent && d.Status == "Approved"));
    }

    [Fact]
    public async Task Confirming_the_last_crab_lost_records_it_once_and_finishes_the_lot()
    {
        var p = await RunningAsync(crabs: 30);
        var missing = p.Set.CrabCodes[29];
        foreach (var code in p.Set.CrabCodes.Take(29)) await ApproveAsync(p.Qc, code);
        var id = await ReportAsync(p, missing);

        using var admin = f.Admin();
        var colleague = await f.CreateUserAsync("Admin ca sau", Common.Auth.Roles.PlatformAdmin);
        var body = new { action = "ConfirmLost", note = "Đã đối chiếu camera và nhật ký dàn" };
        await Br15Fixture.Body(await ResolveAsync(admin, id, body));
        await Br15Fixture.Body(await ResolveAsync(admin, id, body));

        Assert.Equal(("Selling", "Lost", 1, "Lost", 0), await StateAsync(p, missing));
        Assert.Equal((29, 0, 0, 1), Progress(await f.VisitAsync(p.Farmer, p.Code)));
        await using var db = f.OpenDb();
        Assert.Equal(29, await db.GradeDecisions.CountAsync(d => d.BatchId == p.BatchId && d.IsCurrent));
        Assert.Equal(29, await db.CrabUnits.CountAsync(c => c.BatchId == p.BatchId && c.InventoryStatus == "Graded"));

        var found = await Br15Fixture.Body(await ResolveAsync(admin, id, new { action = "FoundAfterLost", note = "Tìm thấy dưới dàn" }));
        Assert.Equal("FoundAfterLost", found.GetProperty("resolution").GetString());
        Assert.Equal("Lost", (await StateAsync(p, missing)).Crab);
        Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == colleague && n.DedupeKey!.StartsWith($"harvest:reconcile:{id}")));
    }

    [Fact]
    public async Task Losing_every_crab_closes_the_lot_for_reconciliation_without_a_sale()
    {
        var p = await RunningAsync(crabs: 2);
        using var admin = f.Admin();
        foreach (var code in p.Set.CrabCodes)
            await Br15Fixture.Body(await ResolveAsync(admin, await ReportAsync(p, code), new { action = "ConfirmLost", note = "Đã đối chiếu" }));

        await using var db = f.OpenDb();
        var batch = await db.Batches.SingleAsync(b => b.BatchId == p.BatchId);
        Assert.Equal("ClosingNoStock", batch.Status);
        Assert.Null(batch.SellingStartedAt);
        Assert.False(await db.GradeDecisions.AnyAsync(d => d.BatchId == p.BatchId));
        Assert.Equal(0, await db.CrabUnits.CountAsync(c => c.BatchId == p.BatchId && c.InventoryStatus == "Dead"));
    }

    [Fact]
    public async Task A_missing_explanation_and_a_late_admin_are_flagged_but_nothing_is_concluded()
    {
        var p = await RunningAsync();
        var missing = p.Set.CrabCodes[0];
        var id = await ReportAsync(p, missing);

        f.Clock.Set(TodayVn(8, 1, addDays: 1));
        await f.SweepAsync();
        await f.SweepAsync();
        await using (var db = f.OpenDb())
        {
            var incident = await db.HarvestIncidents.SingleAsync(i => i.HarvestIncidentId == id);
            Assert.NotNull(incident.ExplanationOverdueAt);
            Assert.Null(incident.OverdueAt);
            Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == f.AdminId && n.DedupeKey == $"harvest:unexplained:{id}"));
        }

        f.Clock.Set(TodayVn(8, 1, addDays: 2));
        await f.SweepAsync();
        await f.SweepAsync();
        await using (var db = f.OpenDb())
        {
            var incident = await db.HarvestIncidents.SingleAsync(i => i.HarvestIncidentId == id);
            Assert.Equal(("Open", (string?)null), (incident.Status, incident.Resolution));
            Assert.NotNull(incident.OverdueAt);
            Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == f.AdminId && n.DedupeKey == $"harvest:overdue:{id}"));
        }
        Assert.Equal(("Harvesting", "Holding", 0, (string?)null, 1), await StateAsync(p, missing));
    }

    [Fact]
    public async Task The_farm_explains_the_admin_asks_for_more_and_only_the_right_people_see_the_photos()
    {
        var p = await RunningAsync();
        var id = await ReportAsync(p, p.Set.CrabCodes[0]);
        var url = $"/api/harvest-incidents/{id}/explanation";
        await ExpectAsync(await p.Farmer.PostAsync(url, Form(null, ("choice", "Other"))), HttpStatusCode.UnprocessableEntity, "harvest.note_required");
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Qc.PostAsync(url, Form(null, ("choice", "NotFound")))).StatusCode);
        f.Clock.Set(TodayVn(10));
        var explained = await Br15Fixture.Body(await p.Farmer.PostAsync(url, Form("tray", ("choice", "NotFound"), ("note", "Đã tìm quanh dàn"))));
        Assert.Equal("NotFound", explained.GetProperty("explanationChoice").GetString());
        Assert.Equal(TodayVn(10, addDays: 1), explained.GetProperty("dueAt").GetDateTimeOffset());

        using var admin = f.Admin();
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "RequestInfo", note = "Gửi ảnh đáy bể" }),
            HttpStatusCode.UnprocessableEntity, "harvest.invalid_time");
        var asked = await Br15Fixture.Body(await ResolveAsync(admin, id,
            new { action = "RequestInfo", note = "Gửi ảnh đáy bể", followUpAt = TodayVn(16) }));
        Assert.Equal(("Open", TodayVn(16)), (asked.GetProperty("status").GetString(), asked.GetProperty("dueAt").GetDateTimeOffset()));

        var photos = $"/api/harvest-incidents/{id}/photo";
        foreach (var viewer in new[] { admin, p.Farmer, p.Qc })
        {
            Assert.Equal("image/jpeg", (await viewer.GetAsync($"{photos}?which=report")).Content.Headers.ContentType!.MediaType);
            Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"{photos}?which=explanation")).StatusCode);
        }
        var stranger = f.Qc(p.Inspectors.First(i => i != p.QcUserId));
        var neighbour = await Br15Scenario.CustomerAsync(f);
        using var buyer = neighbour.Client(f);
        foreach (var outsider in new[] { stranger, buyer })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"{photos}?which=report")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/batches/{p.Code}/harvest-visit")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Farmer.GetAsync("/api/admin/harvest-incidents")).StatusCode);
    }

    [Fact]
    public async Task A_proven_death_goes_through_the_death_record_and_is_never_also_lost()
    {
        var p = await RunningAsync();
        var missing = p.Set.CrabCodes[0];
        var id = await ReportAsync(p, missing);
        using var admin = f.Admin();
        var waiting = await Br15Fixture.Body(await ResolveAsync(admin, id, new { action = "RecordDeath", note = "Camera thấy xác cua" }));
        Assert.Equal("AwaitingDeathRecord", waiting.GetProperty("status").GetString());
        await ExpectAsync(await ResolveAsync(admin, id, new { action = "ConfirmLost", note = "Nhầm" }), HttpStatusCode.Conflict, "harvest.incident_closed");
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[2]);
        Assert.Equal("Harvesting", (await StateAsync(p, missing)).Batch);

        long evidenceId;
        await using (var db = f.OpenDb())
        {
            var now = f.Clock.GetUtcNow();
            var photo = new Evidence
            {
                BatchId = p.BatchId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg", Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                CapturedAt = now, ReceivedAt = now, Source = "InAppCapture", ReviewStatus = "Accepted", CreatedAt = now,
            };
            db.Evidences.Add(photo);
            await db.SaveChangesAsync();
            evidenceId = photo.EvidenceRecordId;
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Farmer, $"/api/crab-units/{missing}/events", new { eventType = "Died", evidenceId }));

        var state = await StateAsync(p, missing);
        Assert.Equal(("Selling", "Dead", 0, "Died"), (state.Batch, state.Crab, state.LostEvents, state.LeaveReason));
        await using var check = f.OpenDb();
        var incident = await check.HarvestIncidents.SingleAsync(i => i.HarvestIncidentId == id);
        Assert.Equal(("Resolved", "Dead"), (incident.Status, incident.Resolution));
    }

    [Fact]
    public async Task A_report_racing_the_weighing_of_the_same_crab_keeps_one_of_them()
    {
        var p = await RunningAsync();
        var crab = p.Set.CrabCodes[0];
        var report = MissingAsync(p.Qc, p.Code, crab);
        var open = OpenAsync(p.Qc, crab);
        await Task.WhenAll(report, open);

        Assert.NotEqual((await report).IsSuccessStatusCode, (await open).IsSuccessStatusCode);
        await using var db = f.OpenDb();
        var unit = await db.CrabUnits.SingleAsync(c => c.CrabCode == crab);
        var sessions = await db.MeasurementSessions.CountAsync(s => s.CrabUnitId == unit.CrabUnitId && s.Status == "Open");
        var incidents = await db.HarvestIncidents.CountAsync(i => i.CrabUnitId == unit.CrabUnitId && i.Status == "Open");
        Assert.Equal(1, sessions + incidents);
    }

    [Fact]
    public async Task Lost_crabs_are_reported_apart_from_dead_ones()
    {
        var p = await RunningAsync(crabs: 2);
        using var admin = f.Admin();
        var ids = new List<long>();
        foreach (var code in p.Set.CrabCodes)
        {
            ids.Add(await ReportAsync(p, code));
            await Br15Fixture.Body(await ResolveAsync(admin, ids[^1], new { action = "ConfirmLost", note = "Đã đối chiếu" }));
        }
        await Br15Fixture.Body(await ResolveAsync(admin, ids[0], new { action = "FoundAfterLost", note = "Thấy ở hộp bên cạnh" }));

        var progress = await Br15Fixture.Body(await p.Farmer.GetAsync($"/api/batches/{p.Code}/progress"));
        Assert.Equal((2, 0), (progress.GetProperty("lostCrabs").GetInt32(), progress.GetProperty("deadCrabs").GetInt32()));

        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == p.BatchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "AwaitingSettlement"));
            // Mất hết cua ở đầu ra không thay cho kết luận mốc giữa vụ: Lô chỉ quyết toán khi mốc này đã xong.
            await db.DisbursementTranches.Where(t => t.BatchId == p.BatchId && t.MilestoneKind == "MidCycle").ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, "Stopped"));
        }
        var sheet = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{p.Code}/settlements", new { }));
        var breakdown = sheet.GetProperty("breakdown");
        Assert.Equal((2, 1, 0), (breakdown.GetProperty("lostCount").GetInt32(), breakdown.GetProperty("lostFoundCount").GetInt32(),
            breakdown.GetProperty("deadCount").GetInt32()));
    }

    [Fact]
    public async Task A_crab_moved_to_another_box_cannot_be_reported_from_the_old_one()
    {
        var p = await RunningAsync();
        var crab = p.Set.CrabCodes[0];
        var seen = await SlotOfAsync(crab);
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Farmer, $"/api/crab-units/{crab}/move", new { slotCode = "0200" }));

        await ExpectAsync(await MissingAsync(p.Qc, p.Code, crab, slot: seen), HttpStatusCode.UnprocessableEntity, "harvest.crab_not_reportable");
        await using (var db = f.OpenDb())
            Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == p.BatchId));
        // Đối chiếu lại đúng hộp thì báo được.
        await Br15Fixture.Body(await MissingAsync(p.Qc, p.Code, crab, slot: "0200"));
    }

    [Fact]
    public async Task Deciding_the_other_crab_while_one_is_reported_missing_never_opens_the_lot_for_sale()
    {
        var p = await RunningAsync(crabs: 2);
        var (decided, missing) = (p.Set.CrabCodes[0], p.Set.CrabCodes[1]);
        var draft = await WeighAsync(p.Qc, decided);
        var slot = await SlotOfAsync(missing);

        var approve = Br15Fixture.PostJson(p.Qc, $"/api/grade-decisions/{draft}/approve", new { });
        var report = MissingAsync(p.Qc, p.Code, missing, slot: slot);
        await Task.WhenAll(approve, report);

        await Br15Fixture.Body(await approve);
        await Br15Fixture.Body(await report);
        Assert.Equal(("Harvesting", "Holding", 0, (string?)null, 1), await StateAsync(p, missing));
    }
}
