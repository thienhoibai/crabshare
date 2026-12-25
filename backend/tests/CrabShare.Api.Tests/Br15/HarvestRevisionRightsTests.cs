using System.Net;
using System.Net.Http.Headers;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Sửa hạng, loại và cân lại con đã duyệt: chỉ người đang giữ buổi kiểm của Lô, đã điểm danh, buổi không tạm dừng và không có quan hệ với Lô.
/// Có vai trò kiểm phẩm và nằm trong nhóm đủ điều kiện là chưa đủ.
/// </summary>
[Trait("Category", "Database")]
public sealed class HarvestRevisionRightsTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    private async Task<Planned> RunningAsync(int crabs = 2, int inspectors = 1)
    {
        var p = await f.PlanAsync(crabs: crabs, inspectors: inspectors);
        f.Clock.Set(TodayVn(8));
        await Br15Fixture.Body(await f.CheckInAsync(p.Qc, p.Code));
        await Br15Fixture.Body(await p.Farmer.PostAsync($"/api/batches/{p.Code}/start-harvest", null));
        return p;
    }

    /// <summary>Cân tay rồi duyệt đạt một con, trả mã lượt đo và mã quyết định.</summary>
    private static async Task<(string Session, string Decision)> ApproveAsync(HttpClient qc, string crabCode)
    {
        var session = (await Br15Fixture.Body(await Br15Fixture.PostJson(qc, "/api/measurement-sessions", new { crabCode, procedure = "Manual" })))
            .GetProperty("sessionNo").GetString()!;
        var decision = (await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/measurement-sessions/{session}/values",
            new { weightG = 410m, carapaceLengthCm = 8.3m }))).GetProperty("decision").GetProperty("decisionNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{decision}/approve", new { }));
        return (session, decision);
    }

    private static MultipartFormDataContent Photo(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        var part = new ByteArrayContent(Br15Scenario.Jpeg(Guid.NewGuid().ToString("N")));
        part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(part, "Photo", "crab.jpg");
        return form;
    }

    private static Task<HttpResponseMessage> ReviseAsync(HttpClient client, string decisionNo)
        => client.PostAsync($"/api/grade-decisions/{decisionNo}/revise", Photo(("FinalGrade", "BELOW"), ("Reason", "Ấn mai thấy lún")));

    private static Task<HttpResponseMessage> RejectAsync(HttpClient client, string decisionNo)
        => client.PostAsync($"/api/grade-decisions/{decisionNo}/reject", Photo(("LiveStatus", "Weak"), ("FoodSafety", "Fail"), ("Reason", "Nghi nhiễm bệnh")));

    private static Task<HttpResponseMessage> ReweighAsync(HttpClient client, string sessionNo)
        => Br15Fixture.PostJson(client, $"/api/measurement-sessions/{sessionNo}/remeasure", new { stationCode = "ST-01" });

    private sealed record Results(int Approved, int ByFirst, int Passed, int Versions, int InStock, int OpenBoxes);

    /// <summary>Kết quả hiện hành của Lô: số con đạt, do người thứ nhất duyệt, còn hạng Đạt, tổng số phiên bản, còn trong tồn, còn giữ hộp.</summary>
    private async Task<Results> ResultsAsync(Planned p)
    {
        await using var db = f.OpenDb();
        var all = await db.GradeDecisions.AsNoTracking().Where(d => d.BatchId == p.BatchId).ToListAsync();
        var current = all.Where(d => d.IsCurrent && d.Status == "Approved").ToList();
        return new Results(current.Count, current.Count(d => d.DecidedBy == p.QcUserId), current.Count(d => d.FinalGrade == "G1"), all.Count,
            await db.CrabUnits.CountAsync(c => c.BatchId == p.BatchId && c.InventoryStatus == "Graded"),
            await db.BoxAssignments.CountAsync(a => a.BatchId == p.BatchId && a.LeftAt == null));
    }

    /// <summary>Quản trị viên đổi người; người mới nhận lịch, điểm danh và tiếp tục buổi.</summary>
    private async Task<(long UserId, HttpClient Client)> HandOverAsync(Planned p)
    {
        using var admin = f.Admin();
        var current = (await f.CurrentAsync(p.BatchId))!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{p.Code}/grading-qc/replace",
            new { expectedAssignmentId = current.QcRecordId, reason = "Người cũ phải về" }));
        var next = (await f.CurrentAsync(p.BatchId))!;
        var qc = f.Qc(next.QcUserId);
        await Br15Fixture.Body(await f.RespondAsync(qc, next.QcRecordId));
        await Br15Fixture.Body(await f.CheckInAsync(qc, p.Code));
        await Br15Fixture.Body(await qc.PostAsync($"/api/qc/batches/{p.Code}/grading/resume", null));
        return (next.QcUserId, qc);
    }

    // Ca 03
    [Fact]
    public async Task After_a_handover_only_the_new_inspector_may_revise_reject_or_reweigh_the_twenty_earlier_results()
    {
        var p = await RunningAsync(crabs: 40, inspectors: 3);
        var done = new List<(string Session, string Decision)>();
        foreach (var code in p.Set.CrabCodes.Take(20)) done.Add(await ApproveAsync(p.Qc, code));
        var before = await ResultsAsync(p);
        Assert.Equal(new Results(20, 20, 20, 20, 20, 40), before);

        var (nextId, next) = await HandOverAsync(p);
        var outsider = f.Qc(p.Inspectors.First(i => i != p.QcUserId && i != nextId));
        foreach (var other in new[] { p.Qc, outsider })
        {
            await ExpectAsync(await ReviseAsync(other, done[0].Decision), HttpStatusCode.Forbidden, "qc.not_assigned");
            await ExpectAsync(await RejectAsync(other, done[1].Decision), HttpStatusCode.Forbidden, "qc.not_assigned");
            await ExpectAsync(await ReweighAsync(other, done[2].Session), HttpStatusCode.Forbidden, "grading.assigned_qc_only");
        }
        using var admin = f.Admin();
        Assert.Equal(HttpStatusCode.Forbidden, (await ReviseAsync(admin, done[0].Decision)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RejectAsync(admin, done[1].Decision)).StatusCode);
        Assert.Equal(before, await ResultsAsync(p));

        await Br15Fixture.Body(await ReviseAsync(next, done[0].Decision));
        await Br15Fixture.Body(await RejectAsync(next, done[1].Decision));
        Assert.Equal(new Results(19, 18, 18, 22, 19, 39), await ResultsAsync(p));
        foreach (var code in p.Set.CrabCodes.Skip(20)) await ApproveAsync(next, code);

        await using var db = f.OpenDb();
        Assert.Equal("Selling", await db.Batches.Where(b => b.BatchId == p.BatchId).Select(b => b.Status).SingleAsync());
        Assert.Equal(new Results(39, 18, 38, 42, 39, 39), await ResultsAsync(p));
    }

    [Fact]
    public async Task Once_the_session_is_over_an_approved_crab_can_no_longer_be_changed()
    {
        var p = await RunningAsync();
        var first = await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        var second = await ApproveAsync(p.Qc, p.Set.CrabCodes[1]);

        await ExpectAsync(await ReviseAsync(p.Qc, first.Decision), HttpStatusCode.Forbidden, "qc.not_assigned");
        await ExpectAsync(await RejectAsync(p.Qc, second.Decision), HttpStatusCode.Forbidden, "qc.not_assigned");

        Assert.Equal(new Results(2, 2, 2, 2, 2, 2), await ResultsAsync(p));
    }

    [Fact]
    public async Task A_paused_session_or_a_missing_check_in_locks_the_approved_results()
    {
        var p = await RunningAsync();
        var (_, decision) = await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);

        await Br15Fixture.Body(await Br15Fixture.PostJson(p.Qc, $"/api/qc/batches/{p.Code}/grading/pause", new { reason = "Break" }));
        await ExpectAsync(await ReviseAsync(p.Qc, decision), HttpStatusCode.UnprocessableEntity, "harvest.session_paused");
        await ExpectAsync(await RejectAsync(p.Qc, decision), HttpStatusCode.UnprocessableEntity, "harvest.session_paused");
        await Br15Fixture.Body(await p.Qc.PostAsync($"/api/qc/batches/{p.Code}/grading/resume", null));

        f.Clock.Set(TodayVn(8, addDays: 1));
        await ExpectAsync(await ReviseAsync(p.Qc, decision), HttpStatusCode.UnprocessableEntity, "grading.checkin_required");
        await ExpectAsync(await RejectAsync(p.Qc, decision), HttpStatusCode.UnprocessableEntity, "grading.checkin_required");
        Assert.Equal(new Results(1, 1, 1, 1, 1, 2), await ResultsAsync(p));

        f.Clock.Set(TodayVn(8, 30));
        await Br15Fixture.Body(await ReviseAsync(p.Qc, decision));
    }

    [Fact]
    public async Task The_assigned_inspector_who_now_has_a_stake_in_the_lot_cannot_change_an_approved_crab()
    {
        var p = await RunningAsync();
        var (_, decision) = await ApproveAsync(p.Qc, p.Set.CrabCodes[0]);
        await using (var db = f.OpenDb())
        {
            var now = f.Clock.GetUtcNow();
            var investor = new Party
            {
                LegalName = "Người kiểm góp vốn", PartyType = "Individual", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now,
                CreatedAt = now, UpdatedAt = now,
            };
            db.Parties.Add(investor);
            await db.SaveChangesAsync();
            await db.AppUsers.Where(u => u.UserId == p.QcUserId).ExecuteUpdateAsync(u => u.SetProperty(x => x.PartyId, investor.PartyId));
            db.BatchParticipants.Add(new BatchParticipant
            {
                BatchId = p.BatchId, PartyId = investor.PartyId, ParticipantRole = ParticipantRoles.Investor, JoinedAt = now, CreatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        await ExpectAsync(await ReviseAsync(p.Qc, decision), HttpStatusCode.Forbidden, "qc.not_eligible");
        await ExpectAsync(await RejectAsync(p.Qc, decision), HttpStatusCode.Forbidden, "qc.not_eligible");
        Assert.Equal(new Results(1, 1, 1, 1, 1, 2), await ResultsAsync(p));
    }
}
