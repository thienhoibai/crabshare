using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Hộ nuôi báo chết khi buổi kiểm thu hoạch đang diễn ra: báo cáo chờ người kiểm kết luận, chưa trừ tồn, chưa đóng hộp; chỉ con đó bị khoá;
/// mọi kết luận đều xét lại việc chốt Lô. Ngoài buổi kiểm thì ghi chết ngay như cũ.
/// </summary>
[Trait("Category", "Database")]
public sealed class HarvestDeathReportTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    private async Task<Planned> RunningAsync(int crabs = 3, int inspectors = 2)
    {
        var p = await f.PlanAsync(crabs: crabs, inspectors: inspectors);
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
        return p;
    }

    /// <summary>Ảnh hộp chụp trong ứng dụng, đúng hộp đang giữ con cua.</summary>
    private async Task<long> PhotoAsync(Planned p, string crabCode)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var slot = await (from a in db.BoxAssignments
                          join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
                          where a.LeftAt == null && c.CrabCode == crabCode
                          select (long?)a.SlotId).FirstOrDefaultAsync();
        var photo = new Evidence
        {
            BatchId = p.BatchId, SlotId = slot, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), CapturedAt = now, ReceivedAt = now, Source = "InAppCapture",
            ReviewStatus = "Accepted", CreatedAt = now,
        };
        db.Evidences.Add(photo);
        await db.SaveChangesAsync();
        return photo.EvidenceRecordId;
    }

    private static Task<HttpResponseMessage> DiedAsync(HttpClient farmer, string crabCode, long evidenceId)
        => Br15Fixture.PostJson(farmer, $"/api/crab-units/{crabCode}/events", new { eventType = "Died", evidenceId, note = "Nằm im, không phản ứng" });

    /// <summary>Hộ nuôi báo chết con cua, trả mã sự cố đang chờ người kiểm.</summary>
    private async Task<long> ReportAsync(Planned p, string crabCode)
    {
        var crab = await Br15Fixture.Body(await DiedAsync(p.Farmer, crabCode, await PhotoAsync(p, crabCode)));
        Assert.Equal("DeathReport", crab.GetProperty("pendingCheck").GetString());
        await using var db = f.OpenDb();
        return await db.HarvestIncidents.Where(i => i.Kind == "DeathReport" && i.Status == "Open" &&
                db.CrabUnits.Any(c => c.CrabUnitId == i.CrabUnitId && c.CrabCode == crabCode))
            .Select(i => i.HarvestIncidentId).SingleAsync();
    }

    private static Task<HttpResponseMessage> JudgeAsync(HttpClient qc, long incidentId, bool died, string? note = null)
        => Br15Fixture.PostJson(qc, $"/api/qc/harvest-incidents/{incidentId}/death", new { confirmed = died, note });

    private static Task<HttpResponseMessage> OpenAsync(HttpClient qc, string crabCode)
        => Br15Fixture.PostJson(qc, "/api/measurement-sessions", new { crabCode, procedure = "Manual" });

    private static async Task<(string SessionNo, string DecisionNo)> WeighAsync(HttpClient qc, string crabCode)
    {
        var no = (await Br15Fixture.Body(await OpenAsync(qc, crabCode))).GetProperty("sessionNo").GetString()!;
        var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/measurement-sessions/{no}/values",
            new { weightG = 410m, carapaceLengthCm = 8.3m }));
        return (no, measured.GetProperty("decision").GetProperty("decisionNo").GetString()!);
    }

    private static Task<HttpResponseMessage> ApproveDecisionAsync(HttpClient qc, string decisionNo)
        => Br15Fixture.PostJson(qc, $"/api/grade-decisions/{decisionNo}/approve", new { });

    private static async Task<string> ApproveAsync(HttpClient qc, string crabCode)
    {
        var no = (await WeighAsync(qc, crabCode)).DecisionNo;
        await Br15Fixture.Body(await ApproveDecisionAsync(qc, no));
        return no;
    }

    private static MultipartFormDataContent Photo(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        var part = new ByteArrayContent(Br15Scenario.Jpeg(Guid.NewGuid().ToString("N")));
        part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(part, "photo", "crab.jpg");
        return form;
    }

    private sealed record State(string Batch, string Crab, int Deaths, int Approved, int OpenBoxes, int TimesOpened, string? LeaveReason);

    /// <summary>Trạng thái Lô và con cua, số sự kiện chết và số con đạt của cả Lô, số hộp còn giữ cua, số lần mở bán.</summary>
    private async Task<State> StateAsync(Planned p, string crabCode)
    {
        await using var db = f.OpenDb();
        var crab = await db.CrabUnits.SingleAsync(c => c.CrabCode == crabCode);
        var batch = await db.Batches.SingleAsync(b => b.BatchId == p.BatchId);
        return new State(batch.Status, crab.InventoryStatus,
            await db.InventoryEvents.CountAsync(e => e.BatchId == p.BatchId && e.EventType == "Died"),
            await db.GradeDecisions.CountAsync(d => d.BatchId == p.BatchId && d.IsCurrent && d.Status == "Approved"),
            await db.BoxAssignments.CountAsync(a => a.BatchId == p.BatchId && a.LeftAt == null),
            await db.AuditLogs.CountAsync(a => a.EntityType == "batch" && a.EntityId == p.BatchId && a.ActionType == "start_selling"),
            await db.BoxAssignments.Where(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt != null).Select(a => a.LeaveReason).FirstOrDefaultAsync());
    }

    private static (int Total, int Decided, int NotMeasured, int Verifying) Progress(JsonElement view)
    {
        var p = view.GetProperty("progress");
        return (p.GetProperty("total").GetInt32(), p.GetProperty("decided").GetInt32(), p.GetProperty("notMeasured").GetInt32(),
            p.GetProperty("verifying").GetInt32());
    }

    // ---------- Ca 01, 02 ----------

    [Fact]
    public async Task The_last_crab_reported_dead_waits_for_the_inspector_and_confirming_twice_opens_sales_once()
    {
        var p = await RunningAsync(crabs: 40);
        var last = p.Set.CrabCodes[39];
        foreach (var code in p.Set.CrabCodes.Take(39)) await ApproveAsync(p.Qc, code);

        var id = await ReportAsync(p, last);
        Assert.Equal(new State("Harvesting", "Holding", 0, 39, 40, 0, null), await StateAsync(p, last));
        var view = await f.VisitAsync(p.Qc, p.Code);
        Assert.Equal((40, 39, 0, 1), Progress(view));
        var incident = view.GetProperty("incidents").EnumerateArray().Single(i => i.GetProperty("id").GetInt64() == id);
        Assert.Equal(("DeathReport", last, "Open", true), (incident.GetProperty("kind").GetString(), incident.GetProperty("crabCode").GetString(),
            incident.GetProperty("status").GetString(), incident.GetProperty("hasPhoto").GetBoolean()));

        var both = await Task.WhenAll(JudgeAsync(p.Qc, id, died: true), JudgeAsync(p.Qc, id, died: true));
        foreach (var response in both) Assert.Equal("Dead", (await Br15Fixture.Body(response)).GetProperty("resolution").GetString());
        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: true));

        Assert.Equal(new State("Selling", "Dead", 1, 39, 39, 1, "Died"), await StateAsync(p, last));
        await using var db = f.OpenDb();
        Assert.Equal(39, await db.CrabUnits.CountAsync(c => c.BatchId == p.BatchId && c.InventoryStatus == "Graded"));
        var progress = await Br15Fixture.Body(await p.Farmer.GetAsync($"/api/batches/{p.Code}/progress"));
        Assert.Equal(1, progress.GetProperty("deadCrabs").GetInt32());
    }

    [Fact]
    public async Task A_refused_report_keeps_the_crab_in_stock_and_it_can_be_weighed_to_reach_forty()
    {
        var p = await RunningAsync(crabs: 40);
        var last = p.Set.CrabCodes[39];
        foreach (var code in p.Set.CrabCodes.Take(39)) await ApproveAsync(p.Qc, code);
        var id = await ReportAsync(p, last);

        await ExpectAsync(await JudgeAsync(p.Qc, id, died: false), HttpStatusCode.UnprocessableEntity, "harvest.note_required");
        var refused = await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: false, "Cua còn phản ứng khi chạm"));
        Assert.Equal(("Resolved", "Refused", "Cua còn phản ứng khi chạm"), (refused.GetProperty("status").GetString(),
            refused.GetProperty("resolution").GetString(), refused.GetProperty("resolutionNote").GetString()));
        Assert.Equal(new State("Harvesting", "Holding", 0, 39, 40, 0, null), await StateAsync(p, last));
        Assert.Equal((40, 39, 1, 0), Progress(await f.VisitAsync(p.Qc, p.Code)));
        await ExpectAsync(await JudgeAsync(p.Qc, id, died: true), HttpStatusCode.Conflict, "harvest.incident_closed");

        await ApproveAsync(p.Qc, last);
        Assert.Equal(new State("Selling", "Graded", 0, 40, 40, 1, null), await StateAsync(p, last));
        // Lịch sử báo cáo vẫn còn cho cả hai bên xem.
        var history = (await f.VisitAsync(p.Farmer, p.Code)).GetProperty("incidents").EnumerateArray().Single(i => i.GetProperty("id").GetInt64() == id);
        Assert.Equal("Refused", history.GetProperty("resolution").GetString());
    }

    // ---------- Gửi lại, khoá riêng con cua ----------

    [Fact]
    public async Task Sending_the_same_photo_again_never_makes_a_second_report_even_after_a_refusal()
    {
        var p = await RunningAsync();
        var crab = p.Set.CrabCodes[0];
        var photo = await PhotoAsync(p, crab);
        var both = await Task.WhenAll(DiedAsync(p.Farmer, crab, photo), DiedAsync(p.Farmer, crab, photo));
        foreach (var response in both) Assert.Equal("Holding", (await Br15Fixture.Body(response)).GetProperty("inventoryStatus").GetString());
        await ExpectAsync(await DiedAsync(p.Farmer, crab, await PhotoAsync(p, crab)), HttpStatusCode.UnprocessableEntity, "holding.crab_under_verification");

        async Task<List<HarvestIncident>> ReportsAsync()
        {
            await using var db = f.OpenDb();
            return await db.HarvestIncidents.AsNoTracking().Where(i => i.BatchId == p.BatchId && i.Kind == "DeathReport").ToListAsync();
        }
        var first = Assert.Single(await ReportsAsync());
        await Br15Fixture.Body(await JudgeAsync(p.Qc, first.HarvestIncidentId, died: false, "Còn sống"));

        var again = await Br15Fixture.Body(await DiedAsync(p.Farmer, crab, photo));
        Assert.Equal(JsonValueKind.Null, again.GetProperty("pendingCheck").ValueKind);
        Assert.Single(await ReportsAsync());
        // Con cua yếu dần rồi chết thật: ảnh mới thì báo lại được. Ảnh cũ không dùng cho con khác.
        await ExpectAsync(await DiedAsync(p.Farmer, p.Set.CrabCodes[1], photo), HttpStatusCode.UnprocessableEntity, "holding.photo_wrong_box");
        await ReportAsync(p, crab);
        Assert.Equal(2, (await ReportsAsync()).Count);
    }

    [Fact]
    public async Task Only_the_reported_crab_is_locked_and_the_others_are_still_processed()
    {
        var p = await RunningAsync(crabs: 4);
        var (waiting, open, drafted, other) = (p.Set.CrabCodes[0], p.Set.CrabCodes[1], p.Set.CrabCodes[2], p.Set.CrabCodes[3]);
        var session = (await Br15Fixture.Body(await OpenAsync(p.Qc, open))).GetProperty("sessionNo").GetString();
        var draft = (await WeighAsync(p.Qc, drafted)).DecisionNo;
        await ReportAsync(p, waiting);
        await ReportAsync(p, open);
        await ReportAsync(p, drafted);

        await ExpectAsync(await OpenAsync(p.Qc, waiting), HttpStatusCode.UnprocessableEntity, "grading.crab_under_verification");
        await ExpectAsync(await Br15Fixture.PostJson(p.Qc, $"/api/measurement-sessions/{session}/values", new { weightG = 410m, carapaceLengthCm = 8.3m }),
            HttpStatusCode.UnprocessableEntity, "grading.crab_under_verification");
        await ExpectAsync(await ApproveDecisionAsync(p.Qc, draft), HttpStatusCode.UnprocessableEntity, "grading.crab_under_verification");
        await ExpectAsync(await Br15Fixture.PostJson(p.Farmer, $"/api/crab-units/{waiting}/move", new { slotCode = "0200" }),
            HttpStatusCode.UnprocessableEntity, "holding.crab_under_verification");
        await ExpectAsync(await p.Qc.PostAsync($"/api/qc/batches/{p.Code}/harvest-incidents/missing-crab",
            Photo(("crabCode", waiting), ("slotCode", "0001"))), HttpStatusCode.UnprocessableEntity, "harvest.crab_not_reportable");

        Assert.Equal((4, 0, 1, 3), Progress(await f.VisitAsync(p.Qc, p.Code)));
        var summary = await Br15Fixture.Body(await p.Farmer.GetAsync($"/api/batches/{p.Code}/grading"));
        Assert.Equal((1, 0, 3), (summary.GetProperty("notMeasured").GetInt32(), summary.GetProperty("draft").GetInt32(),
            summary.GetProperty("verifying").GetInt32()));
        // Danh sách hộp của Lô và sơ đồ hộp của trại đều nói con nào đang chờ.
        foreach (var boxes in new[]
                 {
                     await Br15Fixture.Body(await p.Farmer.GetAsync($"/api/batches/{p.Code}/boxes")),
                     (await Br15Fixture.Body(await p.Farmer.GetAsync("/api/boxes/layout"))).GetProperty("items"),
                 })
        {
            var pending = boxes.EnumerateArray().Where(b => b.GetProperty("crabCode").ValueKind == JsonValueKind.String)
                .ToDictionary(b => b.GetProperty("crabCode").GetString()!, b => b.GetProperty("pendingCheck").GetString());
            Assert.Equal(("DeathReport", (string?)null), (pending[waiting], pending[other]));
        }

        await ApproveAsync(p.Qc, other);
        Assert.Equal(1, (await StateAsync(p, other)).Approved);
    }

    // ---------- Ai được kết luận, và khi nào ----------

    [Fact]
    public async Task A_paused_session_takes_the_report_but_only_a_running_one_concludes_it()
    {
        var p = await RunningAsync();
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, $"/api/qc/batches/{p.Code}/grading/pause", new { reason = "Break" }));
        var id = await ReportAsync(p, p.Set.CrabCodes[0]);
        Assert.Equal("Holding", (await StateAsync(p, p.Set.CrabCodes[0])).Crab);
        await ExpectAsync(await JudgeAsync(p.Qc, id, died: true), HttpStatusCode.UnprocessableEntity, "harvest.session_paused");

        await Br15Fixture.Body(await p.Qc.PostAsync($"/api/qc/batches/{p.Code}/grading/resume", null));
        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: true));
        Assert.Equal("Dead", (await StateAsync(p, p.Set.CrabCodes[0])).Crab);
    }

    [Fact]
    public async Task After_a_handover_only_the_new_inspector_concludes_the_waiting_report()
    {
        var p = await RunningAsync(inspectors: 3);
        var id = await ReportAsync(p, p.Set.CrabCodes[0]);
        using var admin = f.Admin();
        var current = (await f.CurrentAsync(p.BatchId))!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{p.Code}/grading-qc/replace",
            new { expectedAssignmentId = current.QcRecordId, reason = "Người cũ phải về" }));
        var next = (await f.CurrentAsync(p.BatchId))!;
        var second = f.Qc(next.QcUserId);
        await Br15Fixture.Body(await f.RespondAsync(second, next.QcRecordId));
        await Br15Fixture.Body(await f.CheckInAsync(second, p.Code));
        await Br15Fixture.Body(await second.PostAsync($"/api/qc/batches/{p.Code}/grading/resume", null));

        var outsider = f.Qc(p.Inspectors.First(i => i != p.QcUserId && i != next.QcUserId));
        await ExpectAsync(await JudgeAsync(p.Qc, id, died: true), HttpStatusCode.Forbidden, "qc.not_assigned");
        await ExpectAsync(await JudgeAsync(outsider, id, died: false, "Còn sống"), HttpStatusCode.Forbidden, "qc.not_assigned");
        Assert.Equal(HttpStatusCode.Forbidden, (await JudgeAsync(admin, id, died: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await JudgeAsync(p.Farmer, id, died: true)).StatusCode);
        await ExpectAsync(await Br15Fixture.PostJson(admin, $"/api/admin/harvest-incidents/{id}/resolve", new { action = "RecordDeath", note = "Nhầm" }),
            HttpStatusCode.UnprocessableEntity, "harvest.action_not_allowed");
        Assert.Equal("Holding", (await StateAsync(p, p.Set.CrabCodes[0])).Crab);

        await Br15Fixture.Body(await JudgeAsync(second, id, died: true));
        // Người mới đã kết luận thì người khác gửi trễ không thêm kết luận nào.
        await ExpectAsync(await JudgeAsync(p.Qc, id, died: true), HttpStatusCode.Forbidden, "qc.not_assigned");
        Assert.Equal(("Dead", 1), ((await StateAsync(p, p.Set.CrabCodes[0])).Crab, (await StateAsync(p, p.Set.CrabCodes[0])).Deaths));
    }

    // ---------- Kết quả phân hạng đã có của con cua ----------

    [Fact]
    public async Task A_confirmed_death_closes_the_draft_or_held_result_and_its_second_review()
    {
        var p = await RunningAsync(crabs: 3, inspectors: 2);
        var (held, measuring, other) = (p.Set.CrabCodes[0], p.Set.CrabCodes[1], p.Set.CrabCodes[2]);
        var heldNo = (await WeighAsync(p.Qc, held)).DecisionNo;
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, $"/api/grade-decisions/{heldNo}/hold", new { reason = "Nghi yếu" }));
        var session = (await Br15Fixture.Body(await OpenAsync(p.Qc, measuring))).GetProperty("sessionNo").GetString();

        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, held), died: true));
        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, measuring), died: true));
        await ApproveAsync(p.Qc, other);

        Assert.Equal(new State("Selling", "Dead", 2, 1, 1, 1, "Died"), await StateAsync(p, held));
        await using var db = f.OpenDb();
        var decision = await db.GradeDecisions.SingleAsync(d => d.DecisionNo == heldNo);
        Assert.Equal(("Rejected", "Dead", true), (decision.Status, decision.LiveStatus, decision.IsCurrent));
        var crabId = await db.CrabUnits.Where(c => c.CrabCode == held).Select(c => c.CrabUnitId).SingleAsync();
        Assert.Equal("Cancelled", await db.QcAssignments.Where(a => a.AssignmentKind == "SecondReview" && a.TargetId == crabId).Select(a => a.Status).SingleAsync());
        Assert.Equal("Cancelled", await db.MeasurementSessions.Where(s => s.SessionNo == session).Select(s => s.Status).SingleAsync());
    }

    [Fact]
    public async Task An_approved_crab_under_report_holds_the_lot_until_the_verdict_and_then_loses_its_grade()
    {
        var p = await RunningAsync(crabs: 3);
        var (graded, last) = (p.Set.CrabCodes[0], p.Set.CrabCodes[2]);
        var approvedNo = await ApproveAsync(p.Qc, graded);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        var id = await ReportAsync(p, graded);
        await ApproveAsync(p.Qc, last);

        // Mọi con đã có hạng nhưng còn một báo cáo chờ: chưa mở bán.
        Assert.Equal(("Harvesting", "Graded", 0), ((await StateAsync(p, graded)).Batch, (await StateAsync(p, graded)).Crab, (await StateAsync(p, graded)).TimesOpened));
        Assert.Equal((3, 2, 0, 1), Progress(await f.VisitAsync(p.Qc, p.Code)));

        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: true));
        Assert.Equal(new State("Selling", "Dead", 1, 2, 2, 1, "Died"), await StateAsync(p, graded));
        await using var db = f.OpenDb();
        var before = await db.GradeDecisions.SingleAsync(d => d.DecisionNo == approvedNo);
        Assert.Equal(("Approved", false), (before.Status, before.IsCurrent));
        var after = await db.GradeDecisions.SingleAsync(d => d.SupersedesDecisionId == before.GradeDecisionId);
        Assert.Equal(("Rejected", "Dead", true), (after.Status, after.LiveStatus, after.IsCurrent));
    }

    [Fact]
    public async Task Refusing_the_last_open_report_also_finishes_the_lot()
    {
        var p = await RunningAsync(crabs: 2);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        var id = await ReportAsync(p, p.Set.CrabCodes[0]);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        Assert.Equal("Harvesting", (await StateAsync(p, p.Set.CrabCodes[0])).Batch);

        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: false, "Cua còn khoẻ"));
        Assert.Equal(new State("Selling", "Graded", 0, 2, 2, 1, null), await StateAsync(p, p.Set.CrabCodes[0]));
    }

    [Fact]
    public async Task A_held_crab_keeps_the_lot_open_when_the_last_other_crab_is_confirmed_dead()
    {
        var p = await RunningAsync(crabs: 3);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        var heldNo = (await WeighAsync(p.Qc, p.Set.CrabCodes[1])).DecisionNo;
        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, $"/api/grade-decisions/{heldNo}/hold", new { reason = "Nghi yếu" }));
        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, p.Set.CrabCodes[2]), died: true));
        Assert.Equal(("Harvesting", 0), ((await StateAsync(p, p.Set.CrabCodes[2])).Batch, (await StateAsync(p, p.Set.CrabCodes[2])).TimesOpened));
    }

    // ---------- Nhánh hết tồn, thanh lý, ngoài phiên ----------

    [Fact]
    public async Task Every_crab_dying_during_the_visit_ends_the_lot_as_depleted_not_as_rejected()
    {
        var p = await RunningAsync(crabs: 2);
        var draft = await WeighAsync(p.Qc, p.Set.CrabCodes[0]);
        Assert.NotNull(draft.DecisionNo);
        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, p.Set.CrabCodes[0]), died: true));
        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, p.Set.CrabCodes[1]), died: true));

        await using var db = f.OpenDb();
        var batch = await db.Batches.SingleAsync(b => b.BatchId == p.BatchId);
        Assert.Equal("ClosingNoStock", batch.Status);
        Assert.NotNull(batch.StockDepletedAt);
        Assert.Null(batch.SellingStartedAt);
    }

    [Fact]
    public async Task A_death_after_the_only_other_crab_was_rejected_closes_the_lot_instead_of_leaving_it_stuck()
    {
        var p = await RunningAsync(crabs: 2);
        // Lô gọi vốn mới luôn có chính sách tỷ lệ sống; còn một con bị loại mà không chết thì không phải Lô chết hết.
        await using (var setup = f.OpenDb())
            await setup.Batches.Where(b => b.BatchId == p.BatchId).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.SurvivalPolicyVersion, (byte?)1).SetProperty(b => b.SurvivalVotePct1, (byte?)70)
                .SetProperty(b => b.SurvivalVotePct2, (byte?)50).SetProperty(b => b.SurvivalVotePct3, (byte?)30)
                .SetProperty(b => b.SurvivalVoteHours, (int?)72).SetProperty(b => b.SurvivalVoteMinTurnoutPct, (decimal?)30m)
                .SetProperty(b => b.SurvivalVoteExtensionHours, (int?)24));
        var weak = (await WeighAsync(p.Qc, p.Set.CrabCodes[0])).DecisionNo;
        await Br15Fixture.Body(await p.Qc.PostAsync($"/api/grade-decisions/{weak}/reject",
            Photo(("LiveStatus", "Weak"), ("FoodSafety", "Pass"), ("Reason", "Yếu nặng, mất càng"))));
        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, p.Set.CrabCodes[1]), died: true));

        var state = await StateAsync(p, p.Set.CrabCodes[1]);
        Assert.Equal(("ClosingNoStock", 0), (state.Batch, state.TimesOpened));
        await using var db = f.OpenDb();
        Assert.Null((await db.Batches.SingleAsync(b => b.BatchId == p.BatchId)).StockDepletedAt);
    }

    [Fact]
    public async Task A_liquidating_lot_in_the_middle_of_weighing_also_waits_for_the_inspector()
    {
        var p = await RunningAsync(crabs: 2);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == p.BatchId).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, "Liquidating").SetProperty(b => b.LiquidationStartedAt, f.Clock.GetUtcNow()));
        var id = await ReportAsync(p, p.Set.CrabCodes[1]);
        Assert.Equal(("Liquidating", "Holding"), ((await StateAsync(p, p.Set.CrabCodes[1])).Batch, (await StateAsync(p, p.Set.CrabCodes[1])).Crab));
        Assert.NotNull(await f.CurrentAsync(p.BatchId));

        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: true));
        Assert.Equal(("Liquidating", "Dead"), ((await StateAsync(p, p.Set.CrabCodes[1])).Batch, (await StateAsync(p, p.Set.CrabCodes[1])).Crab));
        // Đã cân xong: lượt phân kết thúc, từ đây báo chết ghi ngay như ngoài buổi kiểm.
        Assert.Null(await f.CurrentAsync(p.BatchId));
        var crab = await Br15Fixture.Body(await DiedAsync(p.Farmer, p.Set.CrabCodes[0], await PhotoAsync(p, p.Set.CrabCodes[0])));
        Assert.Equal("Dead", crab.GetProperty("inventoryStatus").GetString());
    }

    [Fact]
    public async Task Before_the_visit_starts_and_after_it_ends_a_death_is_recorded_at_once()
    {
        var p = await f.PlanAsync(crabs: 2);
        f.Clock.Set(TodayVn(8));
        var before = await Br15Fixture.Body(await DiedAsync(p.Farmer, p.Set.CrabCodes[0], await PhotoAsync(p, p.Set.CrabCodes[0])));
        Assert.Equal("Dead", before.GetProperty("inventoryStatus").GetString());

        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        Assert.Equal("Selling", (await StateAsync(p, p.Set.CrabCodes[1])).Batch);
        var after = await Br15Fixture.Body(await DiedAsync(p.Farmer, p.Set.CrabCodes[1], await PhotoAsync(p, p.Set.CrabCodes[1])));
        Assert.Equal("Dead", after.GetProperty("inventoryStatus").GetString());
        await using var db = f.OpenDb();
        Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == p.BatchId && i.Kind == "DeathReport"));
    }

    [Fact]
    public async Task A_report_racing_the_approval_of_the_same_crab_never_leaves_it_both_dead_and_approved()
    {
        var p = await RunningAsync(crabs: 2);
        var crab = p.Set.CrabCodes[0];
        var draft = (await WeighAsync(p.Qc, crab)).DecisionNo;
        var photo = await PhotoAsync(p, crab);
        var report = DiedAsync(p.Farmer, crab, photo);
        var approve = ApproveDecisionAsync(p.Qc, draft);
        await Task.WhenAll(report, approve);

        // Bên nào ghi trước thì con cua cũng đang chờ người kiểm, chưa ai trừ tồn.
        Assert.Equal("DeathReport", (await Br15Fixture.Body(await report)).GetProperty("pendingCheck").GetString());
        var state = await StateAsync(p, crab);
        Assert.Equal(("Harvesting", 0), (state.Batch, state.Deaths));
        Assert.Equal((await approve).IsSuccessStatusCode ? "Graded" : "Holding", state.Crab);
    }

    [Fact]
    public async Task The_people_concerned_are_told_and_only_they_see_the_photo()
    {
        var p = await RunningAsync();
        var id = await ReportAsync(p, p.Set.CrabCodes[0]);
        await using (var db = f.OpenDb())
            Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == p.QcUserId && n.DedupeKey == $"harvest:death:{id}"));
        var stranger = f.Qc(p.Inspectors.First(i => i != p.QcUserId));
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync($"/api/harvest-incidents/{id}/photo?which=report")).StatusCode);

        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: false, "Còn sống"));
        await using (var db = f.OpenDb())
            Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == p.Set.Batch.Farmer.UserId && n.DedupeKey == $"harvest:death-result:{id}"));
    }

    // ---------- Đơn hàng, thanh lý và phân người kiểm khi còn báo cáo chờ ----------

    private sealed record Order(long LineId, long TrancheId, string ShipmentNo);

    /// <summary>Đơn bao tiêu đã nhận cọc, một đợt giao trong ngày, đúng quy cách của con cua đã duyệt.</summary>
    private async Task<Order> OrderAsync(Planned p, string likeCrab, int crabs)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var specId = await db.GradeDecisions.Where(d => d.IsCurrent && db.CrabUnits.Any(c => c.CrabUnitId == d.CrabUnitId && c.CrabCode == likeCrab))
            .Select(d => d.SpecId!.Value).SingleAsync();
        var offerId = await db.Offers.Where(o => o.BatchId == p.BatchId).Select(o => o.OfferRecordId).FirstAsync();
        var order = new SalesOrder
        {
            OrderNo = $"PD{Guid.NewGuid():N}"[..12], CustomerId = await f.CreateUserAsync("Khách đặt trước", Roles.Customer), BatchId = p.BatchId,
            OrderType = "PreOrder", Status = "Confirmed", TotalAmount = 400_000 * crabs, DepositAmount = 100_000, DepositedAt = now, ConfirmedAt = now,
            RecipientName = "Khách", RecipientPhone = "0900000000", ShippingAddress = "Địa chỉ", PlacedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync();
        var line = new SalesOrderLine
        {
            OrderId = order.OrderId, BatchId = p.BatchId, OfferId = offerId, SpecId = specId, OrderMode = "ByCount", QtyCrabs = crabs,
            ConvertedCrabs = crabs, PricePerKg = 800_000, ConversionWeightG = 400, EstimatedKg = 0.4m * crabs, EstimatedValue = 320_000 * crabs, CreatedAt = now,
        };
        db.SalesOrderLines.Add(line);
        await db.SaveChangesAsync();
        var tranche = new DeliveryTranche
        {
            OrderId = order.OrderId, Seq = 1, DueDate = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).Date), PromisedAt = now.AddHours(3),
            Status = "Planned", CreatedAt = now, UpdatedAt = now,
        };
        tranche.Lines.Add(new DeliveryTrancheLine { LineId = line.SalesRecordId, QtyCrabs = crabs, ConvertedCrabs = crabs });
        db.DeliveryTranches.Add(tranche);
        await db.SaveChangesAsync();
        var shipment = new Shipment
        {
            ShipmentNo = $"CH{Guid.NewGuid():N}"[..12].ToUpperInvariant(), OrderId = order.OrderId, TrancheId = tranche.DeliveryRecordId, BatchId = p.BatchId,
            ScheduledAt = now.AddHours(1), Status = "Scheduled", CreatedBy = p.Set.Batch.Farmer.UserId, CreatedAt = now, UpdatedAt = now,
        };
        shipment.Lines.Add(new ShipmentLine { LineId = line.SalesRecordId, PricePerKg = 800_000 });
        db.Shipments.Add(shipment);
        await db.SaveChangesAsync();
        return new Order(line.SalesRecordId, tranche.DeliveryRecordId, shipment.ShipmentNo);
    }

    private async Task<string[]> AllocatedAsync(Order order)
    {
        await using var db = f.OpenDb();
        return await db.InventoryAllocations.Where(a => a.TrancheId == order.TrancheId && a.ReleasedAt == null)
            .Join(db.CrabUnits, a => a.CrabUnitId, c => c.CrabUnitId, (a, c) => c.CrabCode).OrderBy(c => c).ToArrayAsync();
    }

    [Fact]
    public async Task A_waiting_crab_never_fills_an_order_and_goes_back_to_it_when_the_report_is_refused()
    {
        var p = await RunningAsync(crabs: 3);
        var (spare, sold) = (p.Set.CrabCodes[0], p.Set.CrabCodes[1]);
        await ApproveAsync(p.Qc, spare);
        var order = await OrderAsync(p, spare, crabs: 1);
        await ApproveAsync(p.Qc, sold);
        Assert.Equal([sold], await AllocatedAsync(order));

        var waiting = await ReportAsync(p, spare);
        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, sold), died: true));
        Assert.Empty(await AllocatedAsync(order));

        await Br15Fixture.Body(await JudgeAsync(p.Qc, waiting, died: false, "Cua còn phản ứng"));
        Assert.Equal([spare], await AllocatedAsync(order));
        Assert.Equal("Allocated", (await StateAsync(p, spare)).Crab);
    }

    [Fact]
    public async Task A_shipment_cannot_leave_with_a_crab_that_is_waiting_for_the_inspector()
    {
        var p = await RunningAsync(crabs: 3);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        var order = await OrderAsync(p, p.Set.CrabCodes[0], crabs: 1);
        var packed = p.Set.CrabCodes[1];
        await ApproveAsync(p.Qc, packed);
        var id = await ReportAsync(p, packed);
        Task<HttpResponseMessage> Dispatch() => Br15Fixture.PostJson(p.Farmer, $"/api/shipments/{order.ShipmentNo}/dispatch",
            new { lines = new[] { new { lineId = order.LineId, dispatchedCrabs = 1, dispatchedKg = 0.41m } } });

        await ExpectAsync(await Dispatch(), HttpStatusCode.Conflict, "delivery.crab_under_verification");
        Assert.Equal("Allocated", (await StateAsync(p, packed)).Crab);

        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: false, "Cua còn phản ứng"));
        await Br15Fixture.Body(await Dispatch());
        Assert.Equal("Shipped", (await StateAsync(p, packed)).Crab);
    }

    [Fact]
    public async Task Starting_a_liquidation_keeps_the_waiting_crab_out_of_the_sale_list_until_the_verdict()
    {
        var p = await RunningAsync(crabs: 3);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        var id = await ReportAsync(p, p.Set.CrabCodes[0]);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[2]);

        long investorId;
        await using (var db = f.OpenDb())
            investorId = await db.CapitalShares.Where(s => s.BatchId == p.BatchId).Select(s => s.InvestorId).SingleAsync();
        using var investor = f.Client(investorId, Roles.Investor);
        var vote = (await Br15Fixture.Body(await Br15Fixture.PostJson(p.Farmer, $"/api/batches/{p.Code}/decisions",
            new { kind = "EarlyLiquidation", proposal = "Nguồn nước hỏng, đề nghị thanh lý sớm", votingHours = 48 }))).GetProperty("decisionNo").GetString();
        await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/decisions/{vote}/votes", new { choice = "Yes" }));

        async Task<string[]> ScopeAsync()
        {
            await using var db = f.OpenDb();
            return await db.DecisionCrabScopes.Where(s => s.BatchId == p.BatchId)
                .Join(db.CrabUnits, s => s.CrabUnitId, c => c.CrabUnitId, (s, c) => c.CrabCode).ToArrayAsync();
        }
        Assert.Equal("Liquidating", (await StateAsync(p, p.Set.CrabCodes[0])).Batch);
        Assert.Empty(await ScopeAsync());
        await ExpectAsync(await Br15Fixture.PostJson(p.Farmer, $"/api/batches/{p.Code}/invoiced-sales",
                new { saleReason = "Surplus", buyerName = "Vựa mua lẻ", crabCodes = new[] { p.Set.CrabCodes[1] }, pricePerKg = 300_000 }),
            HttpStatusCode.UnprocessableEntity, "sale.qc_not_finalized");

        await Br15Fixture.Body(await JudgeAsync(p.Qc, id, died: true));
        Assert.Equal(new[] { p.Set.CrabCodes[1], p.Set.CrabCodes[2] }.Order(), (await ScopeAsync()).Order());
        Assert.Null(await f.CurrentAsync(p.BatchId));
    }

    [Fact]
    public async Task A_lot_whose_only_open_work_is_a_report_still_gets_an_inspector()
    {
        var p = await RunningAsync(crabs: 2, inspectors: 2);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        var id = await ReportAsync(p, p.Set.CrabCodes[0]);
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        await using (var db = f.OpenDb())
            await db.QcAssignments.Where(a => a.QcRecordId == p.AssignmentId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, "Cancelled")
                .SetProperty(a => a.CompletedAt, f.Clock.GetUtcNow()));

        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{p.Code}/grading-qc", null));
        var next = (await f.CurrentAsync(p.BatchId))!;
        var qc = f.Qc(next.QcUserId);
        if (next.ResponseStatus != "Accepted") await Br15Fixture.Body(await f.RespondAsync(qc, next.QcRecordId));
        await Br15Fixture.Body(await f.CheckInAsync(qc, p.Code));
        if ((await f.VisitAsync(qc, p.Code)).GetProperty("paused").GetBoolean())
            await Br15Fixture.Body(await qc.PostAsync($"/api/qc/batches/{p.Code}/grading/resume", null));
        await Br15Fixture.Body(await JudgeAsync(qc, id, died: true));
        Assert.Equal(new State("Selling", "Dead", 1, 1, 1, 1, "Died"), await StateAsync(p, p.Set.CrabCodes[0]));
    }

    [Fact]
    public async Task A_station_result_arriving_after_the_verdict_never_grades_the_dead_crab()
    {
        var p = await RunningAsync(crabs: 2);
        var crab = p.Set.CrabCodes[0];
        var sessionNo = (await Br15Fixture.Body(await OpenAsync(p.Qc, crab))).GetProperty("sessionNo").GetString()!;
        // Trạm đã gửi ảnh và cân, hệ thống chưa kịp xử lý thì người kiểm kết luận con cua chết.
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
            var image = scope.ServiceProvider.GetRequiredService<GradeAiImageStorage>().AddJpeg(Br15Scenario.Jpeg(), "test");
            var session = await db.MeasurementSessions.SingleAsync(s => s.SessionNo == sessionNo);
            (session.Status, session.WeightG, session.WhiteImageUri, session.ReceivedAt) = ("Received", 410m, image.Uri, f.Clock.GetUtcNow());
            await db.SaveChangesAsync();
        }
        await Br15Fixture.Body(await JudgeAsync(p.Qc, await ReportAsync(p, crab), died: true));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
            var id = await db.MeasurementSessions.Where(s => s.SessionNo == sessionNo).Select(s => s.MeasurementRecordId).SingleAsync();
            await scope.ServiceProvider.GetRequiredService<GradingService>().ProcessStationAsync(id, CancellationToken.None);
            Assert.Equal("Measured", await db.MeasurementSessions.Where(s => s.SessionNo == sessionNo).Select(s => s.Status).SingleAsync());
            Assert.False(await db.GradeDecisions.AnyAsync(d => d.MeasurementSessionId == id));
        }
        await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);
        Assert.Equal("Selling", (await StateAsync(p, crab)).Batch);
    }
}
