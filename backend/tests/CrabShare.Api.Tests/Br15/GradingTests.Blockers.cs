using System.Net;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Ba lỗi của luồng "cân con nào, duyệt con đó": lô thanh lý sớm mất đường cân (L1), giữ cua còn thiếu chiều dài mai thì kẹt (L2),
/// hai cửa sổ sửa cùng một con làm trộn số đo (L3). Dữ liệu cũ mang cả hai cờ được dựng thẳng trong CSDL thử, không nới API.
/// </summary>
public sealed partial class GradingTests
{
    private const string Caliper = "CaliperRequired";

    private static string Values(string sessionNo) => $"/api/measurement-sessions/{sessionNo}/values";

    /// <summary>Số đo gửi kèm khoá phiên bản của bản đề xuất người gửi đang xem.</summary>
    private static object Against(JsonElement decision, decimal? weightG = null, decimal? length = null, decimal? width = null) => new
    {
        weightG, carapaceLengthCm = length, carapaceWidthCm = width,
        expectedDecisionNo = decision.GetProperty("decisionNo").GetString(), expectedVersionNo = decision.GetProperty("versionNo").GetInt32(),
    };

    private static string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    private static string[] Reasons(JsonElement decision) => decision.GetProperty("holdReasons").EnumerateArray().Select(x => x.GetString()!).ToArray();

    private static async Task AssertRejected(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Chờ {(int)status} {code}, nhận {(int)response.StatusCode}: {body}");
        Assert.Equal(code, await Br15Fixture.ErrorCode(response));
    }

    /// <summary>Lô lưu nuôi đang thu hoạch, người được phân đã điểm danh.</summary>
    private async Task<(Br15Scenario.CrabSet Set, HttpClient Farmer, HttpClient Weigher, long WeigherId)> HarvestingAsync(int crabs, string status = "InProduction")
    {
        await f.CreateUserAsync("Kiểm phẩm cân", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, crabs);
        if (status != "InProduction")
        {
            await using var setup = f.OpenDb();
            await setup.Batches.Where(b => b.BatchId == set.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, status));
        }
        var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        return (set, farmer, weigher, await AssignedQcAsync(set.Batch.BatchId));
    }

    /// <summary>Mọi thứ một lần ghi số đo có thể đụng tới của Lô, để khẳng định lần bị từ chối không ghi gì.</summary>
    private async Task<string> SnapshotAsync(long batchId)
    {
        await using var db = f.OpenDb();
        var sessions = await db.MeasurementSessions.AsNoTracking().Where(s => s.BatchId == batchId).OrderBy(s => s.MeasurementRecordId)
            .Select(s => new { s.MeasurementRecordId, s.SessionNo, s.Status, s.WeightG, s.UpdatedAt }).ToListAsync();
        var ids = sessions.Select(s => s.MeasurementRecordId).ToList();
        var values = await db.MeasurementValues.AsNoTracking().Where(v => ids.Contains(v.MeasurementSessionId)).OrderBy(v => v.MeasurementRecordId)
            .Select(v => new { v.MeasurementSessionId, v.Metric, v.Value, v.Method }).ToListAsync();
        var decisions = await db.GradeDecisions.AsNoTracking().Where(d => d.BatchId == batchId).OrderBy(d => d.GradeDecisionId)
            .Select(d => new { d.DecisionNo, d.VersionNo, d.Status, d.IsCurrent, d.HoldReasons, d.HeldBy, d.SecondQcId, d.SecondConfirmedAt, d.UpdatedAt }).ToListAsync();
        var jobs = await db.QcAssignments.AsNoTracking().Where(a => a.BatchId == batchId).OrderBy(a => a.QcRecordId)
            .Select(a => new { a.AssignmentKind, a.TargetId, a.QcUserId, a.Status }).ToListAsync();
        var stock = await db.InventoryEvents.CountAsync(e => e.BatchId == batchId);
        var decisionIds = await db.GradeDecisions.Where(d => d.BatchId == batchId).Select(d => d.GradeDecisionId).ToListAsync();
        var audits = await db.AuditLogs.CountAsync(a => a.EntityType == "measurement_session" && ids.Contains(a.EntityId) ||
                                                        a.EntityType == "grade_decision" && decisionIds.Contains(a.EntityId));
        return JsonSerializer.Serialize(new { sessions, values, decisions, jobs, stock, audits });
    }

    /// <summary>Hồ sơ cũ bị kẹt: đã giữ lại (QcHold) khi còn thiếu chiều dài mai, đã phân người thứ hai.</summary>
    private async Task<long> StuckAsync(string decisionNo, long batchId, long holderId, bool confirmed)
    {
        var second = await f.CreateUserAsync("Kiểm phẩm hai", Roles.QcInspector);
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var d = await db.GradeDecisions.SingleAsync(x => x.DecisionNo == decisionNo);
        d.Status = "Hold";
        d.HoldReasons = $"{d.HoldReasons},QcHold";
        d.HeldBy = holderId;
        d.HeldAt = now;
        d.Reason = "Nghi càng yếu";
        if (confirmed) (d.SecondQcId, d.SecondConfirmedAt) = (second, now);
        db.QcAssignments.Add(new QcAssignment
        {
            AssignmentKind = "SecondReview", BatchId = batchId, TargetType = "CrabUnit", TargetId = d.CrabUnitId, QcUserId = second,
            AssignedAt = now, Status = "Assigned",
        });
        await db.SaveChangesAsync();
        return second;
    }

    // ---------- Luồng thường ----------

    /// <summary>Chặn hồi quy: ba con liên tiếp ở trạm GradeAI (AI giả), duyệt ngay từng con, không phải nhập thêm số nào.</summary>
    [Theory]
    [InlineData("InProduction")]
    [InlineData("Liquidating")]
    public async Task Three_crabs_in_a_row_at_the_station_need_no_extra_input(string status)
    {
        var (set, _, weigher, weigherId) = await HarvestingAsync(3, status);
        var station = await StationAsync(set.Batch.Farmer);
        (f.Ai.LengthCm, f.Ai.Confidence, f.Ai.Fail) = (8.3m, 0.95m, false);
        using var qc = Qc(weigherId);
        foreach (var crabCode in set.CrabCodes)
        {
            var session = await MeasureAtStationAsync(weigher, station, set.Batch.Code, crabCode, assign: crabCode == set.CrabCodes[0]);
            var decision = await DecisionOfAsync(qc, session);
            Assert.Equal("Draft", Text(decision, "status"));
            Assert.Equal(1, decision.GetProperty("versionNo").GetInt32());
            Assert.Empty(Reasons(decision));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{Text(decision, "decisionNo")}/approve", new { }));
        }
        await using var db = f.OpenDb();
        var current = await db.GradeDecisions.Where(d => d.BatchId == set.Batch.BatchId && d.IsCurrent).Select(d => d.Status).ToListAsync();
        Assert.Equal(["Approved", "Approved", "Approved"], current);
        Assert.Equal(3, await db.MeasurementSessions.CountAsync(s => s.BatchId == set.Batch.BatchId));
    }

    // ---------- L1 · thanh lý sớm ----------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Early_liquidation_with_holding_weighs_the_crabs_left_and_closes_the_job_once(bool rejectLast)
    {
        var (set, farmer, weigher, weigherId) = await HarvestingAsync(3, "Liquidating");
        var path = $"/api/batches/{set.Batch.Code}/grading";
        var summary = await Br15Fixture.Body(await weigher.GetAsync(path));
        Assert.Equal("Liquidating", Text(summary, "batchStatus"));
        Assert.True(summary.GetProperty("hasHolding").GetBoolean());
        Assert.Equal(3, summary.GetProperty("notMeasured").GetInt32());

        async Task<string> WeighAsync(int index)
            => Text(await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, set.CrabCodes[index], 410m, 8.3m)), "decisionNo");

        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{await WeighAsync(0)}/approve", new { }));

        var held = await WeighAsync(1);
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{held}/hold", new { reason = "Càng hơi yếu" }));
        var last = await WeighAsync(2);
        if (rejectLast) (held, last) = (last, held);
        // Con bị giữ còn chờ người thứ hai nên chưa được đóng việc.
        if (!rejectLast)
        {
            await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{last}/approve", new { }));
            Assert.Equal("OnSite", Text(await Br15Fixture.Body(await weigher.GetAsync(path)), "qcStage"));
        }
        using var second = Qc(await AssignedQcAsync(set.Batch.BatchId, "SecondReview"));
        var secondNo = rejectLast ? last : held;
        await Br15Fixture.Body(await second.PostAsync($"/api/grade-decisions/{secondNo}/confirm-hold", null));
        await Br15Fixture.Body(await Br15Fixture.PostJson(second, $"/api/grade-decisions/{secondNo}/approve", new { }));
        if (rejectLast)
        {
            Assert.Equal("OnSite", Text(await Br15Fixture.Body(await weigher.GetAsync(path)), "qcStage"));
            await Br15Fixture.Body(await weigher.PostAsync($"/api/grade-decisions/{held}/reject",
                PhotoForm(("LiveStatus", "Weak"), ("FoodSafety", "Fail"), ("Reason", "Cua yếu nặng"))));
        }

        await using var db = f.OpenDb();
        Assert.Equal("Liquidating", await db.Batches.Where(b => b.BatchId == set.Batch.BatchId).Select(b => b.Status).SingleAsync());
        var job = Assert.Single(await db.QcAssignments.Where(a => a.BatchId == set.Batch.BatchId && a.AssignmentKind == "GradingSession").ToListAsync());
        Assert.Equal("Completed", job.Status);
        Assert.Equal(weigherId, job.QcUserId);
        Assert.Equal("Closed", await db.HoldingOperations.Where(h => h.BatchId == set.Batch.BatchId).Select(h => h.Status).SingleAsync());
    }

    [Fact]
    public async Task Early_liquidation_without_holding_weighs_the_received_crabs()
    {
        await f.CreateUserAsync("Kiểm phẩm cân", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 2, boxed: false);
        await using (var setup = f.OpenDb())
            await setup.Batches.Where(b => b.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.HasHolding, false).SetProperty(b => b.Status, "Liquidating"));
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        var summary = await Br15Fixture.Body(await weigher.GetAsync($"/api/batches/{set.Batch.Code}/grading"));
        Assert.False(summary.GetProperty("hasHolding").GetBoolean());
        Assert.Equal(2, summary.GetProperty("notMeasured").GetInt32());
        foreach (var code in set.CrabCodes)
        {
            var no = Text(await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, code, 410m, 8.3m)), "decisionNo");
            await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{no}/approve", new { }));
        }
        await using var db = f.OpenDb();
        Assert.Equal("Liquidating", await db.Batches.Where(b => b.BatchId == set.Batch.BatchId).Select(b => b.Status).SingleAsync());
        Assert.Equal("Completed", await db.QcAssignments.Where(a => a.BatchId == set.Batch.BatchId && a.AssignmentKind == "GradingSession").Select(a => a.Status).SingleAsync());
    }

    [Fact]
    public async Task Early_liquidation_without_holding_can_still_weigh_at_the_station()
    {
        await f.CreateUserAsync("Kiểm phẩm cân", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 2, boxed: false);
        await using (var setup = f.OpenDb())
            await setup.Batches.Where(b => b.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.HasHolding, false).SetProperty(b => b.Status, "Liquidating"));
        var station = await StationAsync(set.Batch.Farmer);
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        (f.Ai.LengthCm, f.Ai.Confidence, f.Ai.Fail) = (8.3m, 0.95m, false);
        foreach (var crabCode in set.CrabCodes)
        {
            var session = await MeasureAtStationAsync(weigher, station, set.Batch.Code, crabCode, assign: crabCode == set.CrabCodes[0]);
            var decisionNo = Text(await DecisionOfAsync(weigher, session), "decisionNo");
            await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{decisionNo}/approve", new { }));
        }
        await using var db = f.OpenDb();
        var current = await db.GradeDecisions.Where(d => d.BatchId == set.Batch.BatchId && d.IsCurrent).Select(d => d.Status).ToListAsync();
        Assert.Equal(["Approved", "Approved"], current);
    }

    // ---------- L2 · giữ lại khi còn thiếu chiều dài mai ----------

    [Fact]
    public async Task A_crab_missing_the_caliper_length_cannot_be_held_until_it_is_measured()
    {
        var (set, _, weigher, _) = await HarvestingAsync(1);
        var session = await MeasureManuallyAsync(weigher, set.CrabCodes[0], 420m, null);
        var decision = await DecisionOfAsync(weigher, session);
        Assert.Contains(Caliper, Reasons(decision));
        var before = await SnapshotAsync(set.Batch.BatchId);

        await AssertRejected(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{Text(decision, "decisionNo")}/hold", new { reason = "Càng yếu" }),
            HttpStatusCode.UnprocessableEntity, "grading.caliper_required");
        Assert.Equal(before, await SnapshotAsync(set.Batch.BatchId));

        // Bổ sung đủ số đo thì giữ được như thường; người giữ không tự chốt, người thứ hai xác nhận rồi duyệt.
        var next = (await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, Values(session), Against(decision, length: 8.2m)))).GetProperty("decision");
        Assert.DoesNotContain(Caliper, Reasons(next));
        var no = Text(next, "decisionNo");
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{no}/hold", new { reason = "Càng yếu" }));
        Assert.Equal("qc.not_assigned", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{no}/approve", new { })));
        using var second = Qc(await AssignedQcAsync(set.Batch.BatchId, "SecondReview"));
        await Br15Fixture.Body(await second.PostAsync($"/api/grade-decisions/{no}/confirm-hold", null));
        Assert.Equal("Approved", Text(await Br15Fixture.Body(await Br15Fixture.PostJson(second, $"/api/grade-decisions/{no}/approve", new { })), "status"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_stuck_held_crab_is_completed_by_the_weigher_and_confirmed_again(bool atStation, bool confirmedBefore)
    {
        var (set, farmer, weigher, holderId) = await HarvestingAsync(1);
        string session;
        if (atStation)
        {
            f.Ai.Fail = true;
            try { session = await MeasureAtStationAsync(weigher, await StationAsync(set.Batch.Farmer), set.Batch.Code, set.CrabCodes[0]); }
            finally { f.Ai.Fail = false; }
        }
        else session = await MeasureManuallyAsync(weigher, set.CrabCodes[0], 420m, null);
        var old = await DecisionOfAsync(weigher, session);
        var oldNo = Text(old, "decisionNo");
        var weight = old.GetProperty("weightG").GetDecimal();
        var secondId = await StuckAsync(oldNo, set.Batch.BatchId, holderId, confirmedBefore);
        using var second = Qc(secondId);
        var stuck = await SnapshotAsync(set.Batch.BatchId);

        // Người thứ hai không xác nhận một hồ sơ còn thiếu số đo.
        if (!confirmedBefore)
            await AssertRejected(await second.PostAsync($"/api/grade-decisions/{oldNo}/confirm-hold", null),
                HttpStatusCode.UnprocessableEntity, "grading.caliper_required");
        await AssertRejected(await Br15Fixture.PostJson(second, $"/api/grade-decisions/{oldNo}/approve", new { }),
            HttpStatusCode.UnprocessableEntity, confirmedBefore ? "grading.caliper_required" : "grading.second_confirmation_required");

        // Chỉ người được phân cân buổi này bổ sung được, kể cả khi chính họ là người đã giữ.
        using var stranger = Qc(await f.CreateUserAsync("Kiểm phẩm khác", Roles.QcInspector));
        foreach (var other in new[] { farmer, second, stranger })
            Assert.Equal("grading.assigned_qc_only", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(other, Values(session), Against(old, length: 8.2m))));
        if (atStation)
            await AssertRejected(await Br15Fixture.PostJson(weigher, Values(session), Against(old, weightG: 500m)),
                HttpStatusCode.UnprocessableEntity, "grading.weight_from_station");
        else
            await AssertRejected(await Br15Fixture.PostJson(weigher, Values(session), Against(old, weightG: 405m, length: 8.2m)),
                HttpStatusCode.UnprocessableEntity, "grading.caliper_only");
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(session), Against(old, width: 12m)),
            HttpStatusCode.UnprocessableEntity, "grading.caliper_only");
        Assert.Equal(stuck, await SnapshotAsync(set.Batch.BatchId));

        var saved = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, Values(session), Against(old, length: 8.2m)));
        var next = saved.GetProperty("decision");
        var nextNo = Text(next, "decisionNo");
        Assert.NotEqual(oldNo, nextNo);
        Assert.Equal(2, next.GetProperty("versionNo").GetInt32());
        Assert.Equal(weight, next.GetProperty("weightG").GetDecimal());
        Assert.Equal(8.2m, next.GetProperty("carapaceLengthCm").GetDecimal());
        Assert.Equal("Hold", Text(next, "status"));
        Assert.Contains("QcHold", Reasons(next));
        Assert.DoesNotContain(Caliper, Reasons(next));
        Assert.Equal(holderId, next.GetProperty("heldBy").GetInt64());
        Assert.Equal("Nghi càng yếu", Text(next, "reason"));
        Assert.Equal(JsonValueKind.Null, next.GetProperty("secondConfirmedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, next.GetProperty("secondQcId").ValueKind);

        await using (var db = f.OpenDb())
        {
            var previous = await db.GradeDecisions.AsNoTracking().SingleAsync(d => d.DecisionNo == oldNo);
            Assert.False(previous.IsCurrent);
            Assert.Equal("Superseded", previous.Status);
            Assert.Equal(confirmedBefore, previous.SecondConfirmedAt is not null);
            var reviews = await db.QcAssignments.Where(a => a.BatchId == set.Batch.BatchId && a.AssignmentKind == "SecondReview").ToListAsync();
            Assert.Equal(secondId, Assert.Single(reviews).QcUserId);
            var sessionId = await db.MeasurementSessions.Where(s => s.SessionNo == session).Select(s => s.MeasurementRecordId).SingleAsync();
            var audit = await db.AuditLogs.Where(a => a.EntityType == "measurement_session" && a.EntityId == sessionId && a.ActionType == "record_values")
                .OrderByDescending(a => a.AuditId).FirstAsync();
            Assert.Contains(oldNo, audit.OldValue);
            Assert.Contains(nextNo, audit.NewValue);
        }

        // Xác nhận cũ không theo sang số đo mới.
        await AssertRejected(await Br15Fixture.PostJson(second, $"/api/grade-decisions/{nextNo}/approve", new { }),
            HttpStatusCode.UnprocessableEntity, "grading.second_confirmation_required");
        await Br15Fixture.Body(await second.PostAsync($"/api/grade-decisions/{nextNo}/confirm-hold", null));
        var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(second, $"/api/grade-decisions/{nextNo}/approve", new { }));
        Assert.Equal(secondId, approved.GetProperty("decidedBy").GetInt64());
        var summary = await Br15Fixture.Body(await weigher.GetAsync($"/api/batches/{set.Batch.Code}/grading"));
        Assert.Equal(1, summary.GetProperty("approved").GetInt32());
        Assert.Equal(0, summary.GetProperty("hold").GetInt32());
        Assert.Equal(0, summary.GetProperty("notMeasured").GetInt32());
    }

    [Fact]
    public async Task A_stuck_crab_is_completed_by_the_newly_assigned_weigher_and_not_by_the_replaced_one()
    {
        var (set, _, holder, holderId) = await HarvestingAsync(1);
        var session = await MeasureManuallyAsync(holder, set.CrabCodes[0], 420m, null);
        var old = await DecisionOfAsync(holder, session);
        await StuckAsync(Text(old, "decisionNo"), set.Batch.BatchId, holderId, confirmed: false);
        await using (var db = f.OpenDb())
            await db.QcAssignments.Where(a => a.BatchId == set.Batch.BatchId && a.AssignmentKind == "GradingSession")
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, "Cancelled"));
        Assert.Equal("grading.assigned_qc_only",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(holder, Values(session), Against(old, length: 8.2m))));
        using var replacement = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await Br15Fixture.PostJson(replacement, Values(session), Against(old, length: 8.2m)));
    }

    [Fact]
    public async Task Only_the_missing_caliper_blocks_a_second_review_and_a_dead_crab_can_still_be_rejected()
    {
        var (set, _, weigher, _) = await HarvestingAsync(2);
        var dead = await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, set.CrabCodes[0], 420m, null));
        Assert.Contains(Caliper, Reasons(dead));
        var rejected = await Br15Fixture.Body(await weigher.PostAsync($"/api/grade-decisions/{Text(dead, "decisionNo")}/reject",
            PhotoForm(("LiveStatus", "Dead"), ("FoodSafety", "Fail"), ("Reason", "Cua chết trong hộp"))));
        Assert.Equal("Rejected", Text(rejected, "status"));

        // Cận ngưỡng không phải thiếu số đo: giữ được như trước.
        var near = await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, set.CrabCodes[1], 264m, 7.5m));
        Assert.Contains("NearThreshold", Reasons(near));
        var held = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{Text(near, "decisionNo")}/hold", new { reason = "Sát mốc" }));
        Assert.Contains("QcHold", Reasons(held));
    }

    // ---------- L3 · hai cửa sổ cùng sửa ----------

    [Fact]
    public async Task The_first_write_needs_no_version_and_cannot_be_replayed()
    {
        var (set, _, weigher, _) = await HarvestingAsync(1);
        var opened = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode = set.CrabCodes[0], procedure = "Manual" }));
        var session = Text(opened, "sessionNo");
        var first = new { weightG = 420m, carapaceLengthCm = 8.2m, expectedDecisionNo = (string?)null, expectedVersionNo = (int?)null };
        var saved = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, Values(session), first));
        Assert.Equal(1, saved.GetProperty("decision").GetProperty("versionNo").GetInt32());
        var after = await SnapshotAsync(set.Batch.BatchId);

        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(session), first), HttpStatusCode.Conflict, "grading.measurement_conflict");
        Assert.Equal(after, await SnapshotAsync(set.Batch.BatchId));
    }

    [Fact]
    public async Task A_form_opened_on_an_older_version_is_refused_without_writing_anything()
    {
        var (set, _, weigher, _) = await HarvestingAsync(1);
        var session = await MeasureManuallyAsync(weigher, set.CrabCodes[0], 420m, 8.2m);
        var seenByBoth = await DecisionOfAsync(weigher, session);

        // B sửa chiều dài trước.
        var byB = (await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, Values(session), Against(seenByBoth, length: 7.5m)))).GetProperty("decision");
        var after = await SnapshotAsync(set.Batch.BatchId);
        // A sửa khối lượng trên biểu mẫu cũ: bị từ chối, không trộn hai bản.
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(session), Against(seenByBoth, weightG: 405m)),
            HttpStatusCode.Conflict, "grading.measurement_conflict");
        Assert.Equal(after, await SnapshotAsync(set.Batch.BatchId));
        var current = await DecisionOfAsync(weigher, session);
        Assert.Equal(420m, current.GetProperty("weightG").GetDecimal());
        Assert.Equal(7.5m, current.GetProperty("carapaceLengthCm").GetDecimal());
        Assert.Equal(2, current.GetProperty("versionNo").GetInt32());

        // A xem bản mới rồi chủ động nhập lại mới được ghi.
        var byA = (await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, Values(session), Against(byB, weightG: 405m)))).GetProperty("decision");
        Assert.Equal(3, byA.GetProperty("versionNo").GetInt32());
        Assert.Equal(405m, byA.GetProperty("weightG").GetDecimal());
        Assert.Equal(7.5m, byA.GetProperty("carapaceLengthCm").GetDecimal());
    }

    [Fact]
    public async Task Two_writes_sent_together_on_the_same_version_let_exactly_one_win()
    {
        var (set, _, weigher, weigherId) = await HarvestingAsync(4);
        using var other = Qc(weigherId);
        foreach (var code in set.CrabCodes)
        {
            var session = await MeasureManuallyAsync(weigher, code, 420m, 8.2m);
            var seen = await DecisionOfAsync(weigher, session);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task<HttpResponseMessage> Send(HttpClient client, object body)
            {
                await gate.Task;
                return await Br15Fixture.PostJson(client, Values(session), body);
            }
            var a = Send(weigher, Against(seen, weightG: 405m));
            var b = Send(other, Against(seen, length: 7.5m));
            gate.SetResult();
            var responses = await Task.WhenAll(a, b);
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).OrderBy(s => (int)s));

            var winner = (await Br15Fixture.Body(responses.Single(r => r.IsSuccessStatusCode))).GetProperty("decision");
            var current = await DecisionOfAsync(weigher, session);
            Assert.Equal(2, current.GetProperty("versionNo").GetInt32());
            Assert.Equal(Text(winner, "decisionNo"), Text(current, "decisionNo"));
            // Chỉ một trong hai thay đổi được áp dụng, không trộn.
            var pair = (current.GetProperty("weightG").GetDecimal(), current.GetProperty("carapaceLengthCm").GetDecimal());
            Assert.Contains(pair, new[] { (405m, 8.2m), (420m, 7.5m) });
        }
    }

    [Fact]
    public async Task Version_keys_must_be_complete_well_formed_and_current()
    {
        var (set, farmer, weigher, _) = await HarvestingAsync(2);
        var session = await MeasureManuallyAsync(weigher, set.CrabCodes[0], 420m, 8.2m);
        var current = await DecisionOfAsync(weigher, session);
        var otherCrab = await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, set.CrabCodes[1], 420m, 8.2m));
        var no = Text(current, "decisionNo");
        var before = await SnapshotAsync(set.Batch.BatchId);
        Task<HttpResponseMessage> Send(string? decisionNo, int? versionNo)
            => Br15Fixture.PostJson(weigher, Values(session), new { weightG = 405m, expectedDecisionNo = decisionNo, expectedVersionNo = versionNo });

        foreach (var (decisionNo, versionNo) in new (string?, int?)[]
                 { (no, null), (null, 1), (no, 0), (no, -1), ("", 1), ("   ", 1), ("abc", 1), ("GD-1", 1), ("GD" + new string('A', 30), 1) })
            await AssertRejected(await Send(decisionNo, versionNo), HttpStatusCode.UnprocessableEntity, "grading.invalid_measurement_version");
        foreach (var (decisionNo, versionNo) in new (string?, int?)[] { (null, null), (no, 2), (Text(otherCrab, "decisionNo"), 1), ("GD0000000000", 1) })
            await AssertRejected(await Send(decisionNo, versionNo), HttpStatusCode.Conflict, "grading.measurement_conflict");
        // Sai quyền thì báo quyền, không tiết lộ tình trạng phiên bản.
        Assert.Equal("grading.assigned_qc_only",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(farmer, Values(session), new { weightG = 405m, expectedDecisionNo = no, expectedVersionNo = 9 })));
        Assert.Equal(before, await SnapshotAsync(set.Batch.BatchId));

        // Lượt mở mới của cùng con không tự thay bản đang chờ ở lượt trước.
        var reopened = Text(await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions",
            new { crabCode = set.CrabCodes[0], procedure = "Manual" })), "sessionNo");
        var opened = await SnapshotAsync(set.Batch.BatchId);
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(reopened), new { weightG = 405m }), HttpStatusCode.Conflict, "grading.measurement_conflict");
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(reopened), Against(current, weightG: 405m)),
            HttpStatusCode.Conflict, "grading.measurement_conflict");
        Assert.Equal(opened, await SnapshotAsync(set.Batch.BatchId));
    }

    [Fact]
    public async Task An_older_form_cannot_change_a_crab_that_was_held_decided_or_has_left_stock()
    {
        var (set, _, weigher, _) = await HarvestingAsync(3);
        var sessions = new List<(string No, JsonElement Seen)>();
        foreach (var code in set.CrabCodes)
        {
            var session = await MeasureManuallyAsync(weigher, code, 420m, 8.2m);
            sessions.Add((session, await DecisionOfAsync(weigher, session)));
        }
        // Người khác giữ lại (cùng mã quyết định), duyệt, và con thứ ba chết trong hộp.
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{Text(sessions[0].Seen, "decisionNo")}/hold", new { reason = "Càng yếu" }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{Text(sessions[1].Seen, "decisionNo")}/approve", new { }));
        await using (var db = f.OpenDb())
            await db.CrabUnits.Where(c => c.CrabCode == set.CrabCodes[2]).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Dead"));
        var before = await SnapshotAsync(set.Batch.BatchId);

        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(sessions[0].No), Against(sessions[0].Seen, weightG: 405m)),
            HttpStatusCode.Conflict, "grading.measurement_conflict");
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(sessions[1].No), Against(sessions[1].Seen, weightG: 405m)),
            HttpStatusCode.Conflict, "grading.already_decided");
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(sessions[2].No), Against(sessions[2].Seen, weightG: 405m)),
            HttpStatusCode.UnprocessableEntity, "grading.crab_closed");
        Assert.Equal(before, await SnapshotAsync(set.Batch.BatchId));
        var held = await DecisionOfAsync(weigher, sessions[0].No);
        Assert.Contains("QcHold", Reasons(held));
        Assert.Equal(420m, held.GetProperty("weightG").GetDecimal());
    }

    [Fact]
    public async Task A_length_sent_alone_is_checked_against_the_stored_width()
    {
        var (set, _, weigher, _) = await HarvestingAsync(1);
        var opened = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode = set.CrabCodes[0], procedure = "Manual" }));
        var session = Text(opened, "sessionNo");
        var first = (await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, Values(session), new { weightG = 420m, carapaceLengthCm = 8.2m, carapaceWidthCm = 9m })))
            .GetProperty("decision");
        var before = await SnapshotAsync(set.Batch.BatchId);
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(session), Against(first, length: 9.5m)),
            HttpStatusCode.UnprocessableEntity, "grading.width_not_above_length");
        await AssertRejected(await Br15Fixture.PostJson(weigher, Values(session), Against(first, width: 8m)),
            HttpStatusCode.UnprocessableEntity, "grading.width_not_above_length");
        Assert.Equal(before, await SnapshotAsync(set.Batch.BatchId));
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, Values(session), Against(first, length: 8.5m)));
    }
}
