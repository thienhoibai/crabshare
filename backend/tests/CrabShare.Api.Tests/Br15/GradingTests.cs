using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Grading;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>AI đo mai giả cho test: trả đúng số được đặt, để kiểm tính C và các nhánh Hold.</summary>
public sealed class FakeCarapaceAi : ICarapaceAi
{
    public decimal LengthCm { get; set; } = 8.3m;
    public decimal Confidence { get; set; } = 0.95m;
    public bool Fail { get; set; }

    public Task<CarapaceAiResult> InferAsync(CarapaceAiRequest request, CancellationToken ct)
    {
        var white = Fail
            ? CarapaceImageResult.Failed("Không tìm thấy vạch ArUco")
            : new CarapaceImageResult("Succeeded", "Good", "{}", LengthCm, decimal.Round(LengthCm * 1.45m, 2), 42m, null, Confidence, null);
        var red = request.RedImage is null ? null : new CarapaceImageResult("Succeeded", "Good", null, null, null, null, 0.3m, Confidence, null);
        return Task.FromResult(new CarapaceAiResult("test-carapace", "1.0", false, white, red));
    }
}

public sealed class GradingFixture : Br15Fixture
{
    public FakeCarapaceAi Ai { get; } = new();
    protected override void Configure(IWebHostBuilder builder) => builder.ConfigureTestServices(s => s.AddSingleton<ICarapaceAi>(Ai));
}

/// <summary>G5: phân hạng từng con: trạm đo → AI → đề xuất → Nhân viên kiểm phẩm duyệt, giữ lại, loại, sửa (BR-017, BR-038, BR-151 – BR-158, BR-226).</summary>
[Trait("Category", "Database")]
public sealed partial class GradingTests(GradingFixture f) : IClassFixture<GradingFixture>
{
    private sealed record Station(string Code, string Key);

    private async Task<Station> StationAsync(Br15Fixture.Farmer farmer)
    {
        long siteId;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var site = new Infrastructure.Persistence.Entities.PartySite
            {
                PartyId = farmer.PartyId, SiteCode = $"TKP-{f.Next()}", SiteType = "QcStation", Name = "Trạm kiểm phẩm", AddressLine = "Năm Căn",
                Latitude = 8.76m, Longitude = 105.05m, Status = "Active", CreatedAt = now, UpdatedAt = now,
            };
            db.PartySites.Add(site);
            await db.SaveChangesAsync();
            siteId = site.PartyRecordId;
        }
        using var admin = f.Admin();
        var registered = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices",
            new { deviceCode = $"ST-{f.Next()}", deviceType = "Station", operatorId = farmer.OperatorId, siteId, cameraHeightMm = 370 }));
        return new Station(registered.GetProperty("device").GetProperty("deviceCode").GetString()!, registered.GetProperty("deviceKey").GetString()!);
    }

    /// <summary>Mở lượt đo bằng trạm rồi cho trạm gửi bản tin; trả số lượt đo.</summary>
    private async Task<string> MeasureAtStationAsync(HttpClient weigher, Station station, string batchCode, string crabCode, decimal weight = 412.3m,
        bool practice = false, bool assign = true)
    {
        var devices = practice ? "/api/operators/me/devices" : $"/api/qc/batches/{batchCode}/devices";
        // Trạm giao cho Lô một lần rồi cân lần lượt từng con, nên từ con thứ hai không giao lại.
        if (assign)
            await Br15Fixture.Body(await weigher.PutAsJsonAsync($"{devices}/{station.Code}/work",
                new { mode = "Grading", reference = batchCode }));
        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode, stationCode = station.Code }));
        using var device = f.Factory.CreateClient();
        device.DefaultRequestHeaders.Add("X-Device-Key", station.Key);
        var id = Guid.NewGuid();
        var meta = new
        {
            sessionNo = session.GetProperty("sessionNo").GetString(), crabTag = session.GetProperty("gradeAiTag").GetString() ?? crabCode,
            messageId = id, deviceCode = station.Code, deviceType = "Station", firmwareVersion = "0.3.1", capturedAt = DateTimeOffset.UtcNow.AddSeconds(-2),
            weightG = weight, weightSamples = 10, weightRangeG = 0.1m, tofMm = 318, cameraHeightMm = 370, lastCalibratedAt = DateTimeOffset.UtcNow.AddDays(-1),
            presets = new { white = new { exposureUs = 12000, gain = 1.0, lensPosition = 3.25 }, red = new { exposureUs = 4000, gain = 1.0, lensPosition = 3.25 } },
            doorClosed = true,
        };
        var form = new MultipartFormDataContent { { new StringContent(JsonSerializer.Serialize(meta, Br15Fixture.Json)), "meta" } };
        foreach (var name in new[] { "white", "red" })
        {
            var part = new ByteArrayContent(Br15Scenario.Jpeg(name + crabCode));
            part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(part, name, $"{name}.jpg");
        }
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/devices/ingest/measurements") { Content = form };
        request.Headers.Add("Idempotency-Key", id.ToString());
        Assert.Equal(HttpStatusCode.Accepted, (await device.SendAsync(request)).StatusCode);
        return session.GetProperty("sessionNo").GetString()!;
    }

    private async Task<string> MeasureManuallyAsync(HttpClient weigher, string crabCode, decimal weight, decimal? length)
    {
        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode, procedure = "Manual" }));
        var no = session.GetProperty("sessionNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/measurement-sessions/{no}/values", new { weightG = weight, carapaceLengthCm = length }));
        return no;
    }

    private static async Task<JsonElement> DecisionOfAsync(HttpClient client, string sessionNo)
        => (await Br15Fixture.Body(await client.GetAsync($"/api/measurement-sessions/{sessionNo}/measurements"))).GetProperty("decision");

    private async Task SetArrivedAsync(long batchId, DateTimeOffset? at)
    {
        await using var db = f.OpenDb();
        await db.QcAssignments.Where(a => a.BatchId == batchId && a.AssignmentKind == "GradingSession" && a.Status == "Assigned")
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ArrivedAt, at));
    }

    private async Task<long> AssignedQcAsync(long batchId, string kind = "GradingSession")
    {
        await using var db = f.OpenDb();
        return await db.QcAssignments.Where(a => a.BatchId == batchId && a.AssignmentKind == kind && a.Status == "Assigned")
            .Select(a => a.QcUserId).SingleAsync();
    }

    private HttpClient Qc(long userId) => f.Client(userId, Roles.QcInspector);

    private static MultipartFormDataContent PhotoForm(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("qc-photo"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "Photo", "photo.jpg");
        return form;
    }

    [Fact]
    public async Task Assigned_inspector_can_read_test_measurement_and_photos_while_batch_remains_private()
    {
        await f.CreateUserAsync("QC", Roles.QcInspector);
        var farm = await f.CreateFarmerAsync();
        var station = await StationAsync(await f.CreateFarmerAsync());
        using var admin = f.Admin();
        (await admin.PutAsJsonAsync($"/api/admin/devices/{station.Code}/operators/{farm.OperatorId}", new { enabled = true })).EnsureSuccessStatusCode();
        using var owner = farm.Client(f);
        var batch = await Br15Fixture.Body(await owner.PostAsync("/api/operators/me/grading-test-batch", null));
        var code = batch.GetProperty("batchCode").GetString()!;
        var crabs = await Br15Fixture.Body(await owner.GetAsync($"/api/batches/{code}/crab-units"));
        var session = await MeasureAtStationAsync(owner, station, code, crabs[0].GetProperty("crabCode").GetString()!, practice: true);
        await using var db = f.OpenDb();
        var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();
        using var qc = Qc(await AssignedQcAsync(batchId));
        var result = await Br15Fixture.Body(await qc.GetAsync($"/api/measurement-sessions/{session}/measurements"));
        var measurement = result.GetProperty("session");
        Assert.True(measurement.GetProperty("hasWhiteImage").GetBoolean());
        Assert.True(measurement.GetProperty("hasRedImage").GetBoolean());
        Assert.Equal(412.3m, measurement.GetProperty("weightG").GetDecimal());
        foreach (var kind in new[] { "white", "red" })
        {
            var image = await qc.GetAsync($"/api/measurement-sessions/{session}/images/{kind}");
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.NotEmpty(await image.Content.ReadAsByteArrayAsync());
        }
        var decision = result.GetProperty("decision").GetProperty("decisionNo").GetString();
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{decision}/approve", new { }));
        using var guest = f.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/batches/{code}")).StatusCode);
        Assert.Empty((await Br15Fixture.Body(await owner.GetAsync($"/api/batches/{code}/sellable-crabs"))).EnumerateArray());
        Assert.Equal("GradingTest", await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.Status).SingleAsync());
    }

    [Fact]
    public async Task Station_and_manual_measurements_are_proposed_then_the_assigned_inspector_approves_and_batch_starts_selling()
    {
        await f.CreateUserAsync("Kiểm phẩm A", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 2);
        var station = await StationAsync(set.Batch.Farmer);
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);

        // Con 1: trạm đo 412,3 g, AI đo CL 8,3 cm → C = 0,7211 → XXL Đặc cấp (>= 400 g), không cận ngưỡng → Draft.
        f.Ai.LengthCm = 8.3m;
        var first = await MeasureAtStationAsync(weigher, station, set.Batch.Code, set.CrabCodes[0]);
        var measured = await Br15Fixture.Body(await farmer.GetAsync($"/api/measurement-sessions/{first}/measurements"));
        Assert.Equal("Measured", measured.GetProperty("session").GetProperty("status").GetString());
        var methods = measured.GetProperty("values").EnumerateArray().Select(v => $"{v.GetProperty("metric").GetString()}:{v.GetProperty("method").GetString()}").ToList();
        Assert.Contains("WeightG:Scale", methods);
        Assert.Contains("CarapaceLengthCm:AI", methods);
        Assert.Equal(2, measured.GetProperty("inferences").GetArrayLength());
        var draft = measured.GetProperty("decision");
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal("XXL", draft.GetProperty("proposedSize").GetString());
        Assert.Equal(0.7211m, draft.GetProperty("cIndex").GetDecimal());
        Assert.Equal("G1", draft.GetProperty("proposedGrade").GetString());
        var decisionNo = draft.GetProperty("decisionNo").GetString()!;

        // Người nuôi không duyệt được; Nhân viên kiểm phẩm khác không được phân cũng không duyệt được (BR-017, BR-155).
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(farmer, $"/api/grade-decisions/{decisionNo}/approve", new { })).StatusCode);
        var assigned = await AssignedQcAsync(set.Batch.BatchId);
        var outsider = await f.CreateUserAsync("Kiểm phẩm ngoài", Roles.QcInspector);
        using (var other = Qc(outsider))
            Assert.Equal("qc.not_assigned", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(other, $"/api/grade-decisions/{decisionNo}/approve", new { })));

        using var qc = Qc(assigned);
        var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{decisionNo}/approve", new { sensoryNote = "Mai cứng, càng chắc" }));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        Assert.Equal("FAT-XXL-G1", approved.GetProperty("specCode").GetString());
        Assert.False(approved.GetProperty("isSubstandard").GetBoolean());

        // Con 2: đo tay 264 g, thước kẹp 7,5 cm → C = 0,6258 sát mốc chắc thịt 0,62 → Hold; QC hạ xuống Chưa đạt phải ghi lý do.
        var second = await MeasureManuallyAsync(weigher, set.CrabCodes[1], 264m, 7.5m);
        var held = await DecisionOfAsync(farmer, second);
        Assert.Equal("Hold", held.GetProperty("status").GetString());
        Assert.Equal("M", held.GetProperty("proposedSize").GetString());
        Assert.Contains("NearThreshold", held.GetProperty("holdReasons").EnumerateArray().Select(x => x.GetString()));
        var heldNo = held.GetProperty("decisionNo").GetString()!;
        Assert.Equal("grading.reason_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{heldNo}/approve", new { finalGrade = "BELOW" })));
        var downgraded = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{heldNo}/approve",
            new { finalGrade = "BELOW", reason = "Ấn mai thấy lún, chưa chắc thịt" }));
        Assert.Equal(JsonValueKind.Null, downgraded.GetProperty("specCode").ValueKind);
        Assert.True(downgraded.GetProperty("isSubstandard").GetBoolean());

        await using var db = f.OpenDb();
        var batch = await db.Batches.SingleAsync(b => b.BatchId == set.Batch.BatchId);
        Assert.Equal("Selling", batch.Status);
        Assert.NotNull(batch.SellingStartedAt);
        Assert.NotNull(batch.GradeRuleSetId);
        Assert.All(await db.CrabUnits.Where(c => c.BatchId == batch.BatchId).ToListAsync(), c => Assert.Equal("Graded", c.InventoryStatus));
        // Quyết định 4A: duyệt xong cua vẫn ở đúng hộp gốc tới khi rời trại.
        Assert.Equal(2, await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.LeftAt == null));
        Assert.Equal(2, await db.QcInspections.CountAsync(i => i.BatchId == batch.BatchId && i.InspectionKind == "Grading" && i.Conclusion == "Accepted"));
        Assert.Equal("Completed", await db.QcAssignments.Where(a => a.BatchId == batch.BatchId && a.AssignmentKind == "GradingSession").Select(a => a.Status).SingleAsync());
        Assert.Equal(2, await db.InventoryEvents.CountAsync(e => e.BatchId == batch.BatchId && e.EventType == "Graded"));

        // BR-017: thống kê số con đã duyệt theo Nhân viên kiểm phẩm.
        using var admin = f.Admin();
        var pool = await Br15Fixture.Body(await admin.GetAsync("/api/admin/qc-inspectors"));
        // Cùng một người có thể đã được phân ở test khác của fixture: so với số con người này đã duyệt trong CSDL (ít nhất 2 con của Lô này).
        var approvedByQc = await db.GradeDecisions.Where(d => d.Status == "Approved" && d.DecidedBy == assigned).Select(d => d.CrabUnitId).Distinct().CountAsync();
        Assert.True(approvedByQc >= 2);
        Assert.Equal(approvedByQc, pool.EnumerateArray().Single(q => q.GetProperty("userId").GetInt64() == assigned).GetProperty("approvedCount").GetInt32());
    }

    [Fact]
    public async Task Only_the_assigned_inspector_who_checked_in_can_weigh_while_the_farmer_only_watches()
    {
        await f.CreateUserAsync("Kiểm phẩm tại trại", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 1);
        var station = await StationAsync(set.Batch.Farmer);
        using var farmer = set.Batch.Farmer.Client(f);
        using var admin = f.Admin();
        var lot = set.Batch.Code;
        var manual = new { crabCode = set.CrabCodes[0], procedure = "Manual" };

        // Người được phân phải có mặt trước khi thu hoạch; sau đó xoá giờ điểm danh để kiểm cổng chặn cân.
        Assert.Equal("Unassigned", (await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{lot}/grading"))).GetProperty("qcStage").GetString());
        await Br15Scenario.ArriveInspectorAsync(f, lot);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{lot}/start-harvest", null));
        await SetArrivedAsync(set.Batch.BatchId, null);
        var summary = await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{lot}/grading"));
        Assert.Equal("Assigned", summary.GetProperty("qcStage").GetString());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("assignedQcUserId").ValueKind); // người nuôi không thấy ai được phân
        using var qc = Qc(await AssignedQcAsync(set.Batch.BatchId));
        using var stranger = Qc(await f.CreateUserAsync("Kiểm phẩm khác", Roles.QcInspector));
        var devices = $"/api/qc/batches/{lot}/devices";

        // Người nuôi, Admin và người kiểm không được phân đều không cân được; người được phân phải điểm danh trước.
        foreach (var other in new[] { farmer, admin, stranger })
            Assert.Equal("grading.assigned_qc_only", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(other, "/api/measurement-sessions", manual)));
        Assert.Equal("grading.checkin_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, "/api/measurement-sessions", manual)));
        Assert.Equal("grading.checkin_required", await Br15Fixture.ErrorCode(await qc.GetAsync(devices)));
        Assert.Equal("qc.not_assigned", await Br15Fixture.ErrorCode(await stranger.PostAsync($"/api/qc/batches/{lot}/grading/check-in", null)));
        Assert.Equal("grading.assigned_qc_only", await Br15Fixture.ErrorCode(await farmer.PutAsJsonAsync(
            $"/api/operators/me/devices/{station.Code}/work", new { mode = "Grading", reference = lot })));

        await SetArrivedAsync(set.Batch.BatchId, DateTimeOffset.UtcNow);
        var arrived = await Br15Fixture.Body(await qc.PostAsync($"/api/qc/batches/{lot}/grading/check-in", null));
        var again = await Br15Fixture.Body(await qc.PostAsync($"/api/qc/batches/{lot}/grading/check-in", null));
        Assert.Equal(arrived.GetProperty("arrivedAt").GetDateTimeOffset(), again.GetProperty("arrivedAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(5));
        var task = (await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"))).EnumerateArray()
            .Single(t => t.GetProperty("kind").GetString() == "GradingSession" && t.GetProperty("batchCode").GetString() == lot);
        Assert.NotEqual(JsonValueKind.Null, task.GetProperty("arrivedAt").ValueKind);
        Assert.Equal("OnSite", (await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{lot}/grading"))).GetProperty("qcStage").GetString());

        // Thấy trạm của trại (không kèm khoá) nhưng không dùng trạm cho việc khác ngoài Lô được phân.
        var seen = Assert.Single((await Br15Fixture.Body(await qc.GetAsync(devices))).EnumerateArray());
        Assert.Equal(station.Code, seen.GetProperty("deviceCode").GetString());
        Assert.Equal("", seen.GetProperty("keyPrefix").GetString());
        Assert.Equal("device.work_other_batch", await Br15Fixture.ErrorCode(await qc.PutAsJsonAsync($"{devices}/{station.Code}/work", new { mode = "Intake", reference = "GR-1" })));
        Assert.Equal("device.work_other_batch", await Br15Fixture.ErrorCode(await qc.PutAsJsonAsync($"{devices}/{station.Code}/work", new { mode = "Grading", reference = "LO-KHAC" })));
        var other2 = await Br15Scenario.CrabsAsync(f, 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await qc.GetAsync($"/api/qc/batches/{other2.Batch.Code}/devices")).StatusCode);

        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, "/api/measurement-sessions", manual));
        var no = session.GetProperty("sessionNo").GetString();
        foreach (var tail in new[] { "cancel", "process" })
            Assert.Equal("grading.assigned_qc_only", await Br15Fixture.ErrorCode(await farmer.PostAsync($"/api/measurement-sessions/{no}/{tail}", null)));
        Assert.Equal("grading.assigned_qc_only", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(farmer, $"/api/measurement-sessions/{no}/values", new { weightG = 410m, carapaceLengthCm = 8.3m })));

        // Chính người cân duyệt luôn hạng; người nuôi vẫn xem được kết quả.
        var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/measurement-sessions/{no}/values", new { weightG = 410m, carapaceLengthCm = 8.3m }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{measured.GetProperty("decision").GetProperty("decisionNo").GetString()}/approve", new { }));
        Assert.Equal("Approved", (await DecisionOfAsync(farmer, no!)).GetProperty("status").GetString());
        Assert.Equal("Done", (await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{lot}/grading"))).GetProperty("qcStage").GetString());
    }

    [Fact]
    public async Task Harvest_waits_when_no_inspector_is_available_and_admin_assigns_one_once_the_pool_has_one()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1);
        using var farmer = set.Batch.Farmer.Client(f);
        using var admin = f.Admin();
        List<long> pool;
        await using (var db = f.OpenDb())
        {
            pool = await db.AppUserRoles.Where(r => r.RoleCode == Roles.QcInspector && r.User.Status == "Active").Select(r => r.UserId).ToListAsync();
            await db.AppUsers.Where(u => pool.Contains(u.UserId)).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Locked"));
        }
        try
        {
            var blocked = await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null);
            Assert.Equal("harvest.qc_not_ready", await Br15Fixture.ErrorCode(blocked));
            Assert.Equal("InProduction", (await Br15Fixture.Body(await farmer.GetAsync($"/api/batches/{set.Batch.Code}/grading"))).GetProperty("batchStatus").GetString());
        }
        finally
        {
            await using var db = f.OpenDb();
            await db.AppUsers.Where(u => pool.Contains(u.UserId)).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Active"));
        }
        await f.CreateUserAsync("Kiểm phẩm bổ sung", Roles.QcInspector);
        var summary = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{set.Batch.Code}/grading-qc", null));
        Assert.Equal("Assigned", summary.GetProperty("qcStage").GetString());
    }

    [Fact]
    public async Task Failed_ai_requires_caliper_station_weight_cannot_be_overridden_and_grade_cannot_go_above_measurement()
    {
        await f.CreateUserAsync("Kiểm phẩm B", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 2);
        var station = await StationAsync(set.Batch.Farmer);
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        f.Ai.Fail = true;
        string session;
        try { session = await MeasureAtStationAsync(weigher, station, set.Batch.Code, set.CrabCodes[0]); }
        finally { f.Ai.Fail = false; }

        var hold = await DecisionOfAsync(farmer, session);
        Assert.Equal("Hold", hold.GetProperty("status").GetString());
        Assert.Contains("CaliperRequired", hold.GetProperty("holdReasons").EnumerateArray().Select(x => x.GetString()));
        using var qc = Qc(await AssignedQcAsync(set.Batch.BatchId));
        Assert.Equal("grading.caliper_required",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{hold.GetProperty("decisionNo").GetString()}/approve", new { })));
        Assert.Equal("grading.weight_from_station",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(weigher, $"/api/measurement-sessions/{session}/values", new { weightG = 500 })));

        // Thước kẹp 8,0 cm: C = 412,3 ÷ 512 = 0,8053 → phiên bản đề xuất 2, phiên bản 1 bị thay.
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/measurement-sessions/{session}/values", Against(hold, length: 8.0m)));
        var next = await DecisionOfAsync(farmer, session);
        Assert.Equal(2, next.GetProperty("versionNo").GetInt32());
        Assert.Equal(0.8053m, next.GetProperty("cIndex").GetDecimal());
        Assert.Equal("Draft", next.GetProperty("status").GetString());
        var history = await Br15Fixture.Body(await farmer.GetAsync($"/api/crab-units/{set.CrabCodes[0]}/grade-decisions"));
        Assert.Equal(["Superseded", "Draft"], history.EnumerateArray().Select(d => d.GetProperty("status").GetString()));

        // Đo tay 250 g, CL 8 cm → C = 0,4883 dưới ngưỡng: QC không nâng lên Cấp 1 được; duyệt thì là cua dưới chuẩn, không có quy cách đặt trước.
        var low = await MeasureManuallyAsync(weigher, set.CrabCodes[1], 250m, 8m);
        var below = await DecisionOfAsync(farmer, low);
        Assert.Equal("BELOW", below.GetProperty("proposedGrade").GetString());
        var belowNo = below.GetProperty("decisionNo").GetString()!;
        Assert.Equal("grading.upgrade_not_allowed",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{belowNo}/approve", new { finalGrade = "G1" })));
        var substandard = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{belowNo}/approve", new { }));
        Assert.True(substandard.GetProperty("isSubstandard").GetBoolean());
        Assert.Equal(JsonValueKind.Null, substandard.GetProperty("specCode").ValueKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Inspector_hold_needs_a_second_inspector_who_then_decides(bool reject)
    {
        await f.CreateUserAsync("Kiểm phẩm C", Roles.QcInspector);
        await f.CreateUserAsync("Kiểm phẩm D", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 1);
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        var session = await MeasureManuallyAsync(weigher, set.CrabCodes[0], 420m, 8.3m);
        var no = (await DecisionOfAsync(farmer, session)).GetProperty("decisionNo").GetString()!;
        var firstQc = await AssignedQcAsync(set.Batch.BatchId);
        using var first = Qc(firstQc);
        var held = await Br15Fixture.Body(await Br15Fixture.PostJson(first, $"/api/grade-decisions/{no}/hold", new { reason = "Càng hơi yếu, theo dõi thêm" }));
        Assert.Equal("Hold", held.GetProperty("status").GetString());
        Assert.Contains("QcHold", held.GetProperty("holdReasons").EnumerateArray().Select(x => x.GetString()));

        var secondQc = await AssignedQcAsync(set.Batch.BatchId, "SecondReview");
        Assert.NotEqual(firstQc, secondQc);
        Assert.Equal("qc.not_assigned", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(first, $"/api/grade-decisions/{no}/approve", new { })));
        using var second = Qc(secondQc);
        var path = $"/api/grade-decisions/{no}";
        Task<HttpResponseMessage> Reject() => second.PostAsync($"{path}/reject",
            PhotoForm(("LiveStatus", "Weak"), ("FoodSafety", "Fail"), ("Reason", "Cua yếu nặng")));
        Assert.Equal("grading.second_confirmation_required",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(second, $"{path}/approve", new { })));
        Assert.Equal("grading.second_confirmation_required", await Br15Fixture.ErrorCode(await Reject()));
        var pending = await DecisionOfAsync(farmer, session);
        Assert.Equal("Hold", pending.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("secondConfirmedAt").ValueKind);
        var confirmed = await Br15Fixture.Body(await second.PostAsync($"/api/grade-decisions/{no}/confirm-hold", null));
        Assert.Equal(secondQc, confirmed.GetProperty("secondQcId").GetInt64());
        var outcome = await Br15Fixture.Body(reject ? await Reject() : await Br15Fixture.PostJson(second, $"{path}/approve", new { }));
        Assert.Equal(reject ? "Rejected" : "Approved", outcome.GetProperty("status").GetString());
        Assert.Equal(secondQc, outcome.GetProperty("decidedBy").GetInt64());
        await using var db = f.OpenDb();
        Assert.Equal(reject ? "ClosingNoStock" : "Selling", await db.Batches.Where(b => b.BatchId == set.Batch.BatchId).Select(b => b.Status).SingleAsync());
    }

    [Fact]
    public async Task Reject_needs_a_reason_and_photo_and_destroys_the_crab_and_revision_keeps_the_old_decision()
    {
        await f.CreateUserAsync("Kiểm phẩm E", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 3);
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        var dead = (await DecisionOfAsync(farmer, await MeasureManuallyAsync(weigher, set.CrabCodes[0], 410m, 8.3m))).GetProperty("decisionNo").GetString()!;
        using var qc = Qc(await AssignedQcAsync(set.Batch.BatchId));

        var healthy = await qc.PostAsync($"/api/grade-decisions/{dead}/reject", PhotoForm(("LiveStatus", "Alive"), ("FoodSafety", "Pass"), ("Reason", "Thử")));
        Assert.Equal("grading.reject_reason_invalid", await Br15Fixture.ErrorCode(healthy));
        var rejected = await Br15Fixture.Body(await qc.PostAsync($"/api/grade-decisions/{dead}/reject",
            PhotoForm(("LiveStatus", "Dead"), ("FoodSafety", "Fail"), ("Reason", "Cua chết trong hộp lúc thu"))));
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        Assert.True(rejected.GetProperty("hasPhoto").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await farmer.GetAsync($"/api/grade-decisions/{dead}/photo")).StatusCode);

        var good = (await DecisionOfAsync(farmer, await MeasureManuallyAsync(weigher, set.CrabCodes[1], 410m, 8.3m))).GetProperty("decisionNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{good}/approve", new { }));
        Assert.Equal(HttpStatusCode.Forbidden, (await farmer.PostAsync($"/api/grade-decisions/{good}/revise",
            PhotoForm(("FinalSize", "L"), ("FinalGrade", "G1"), ("Reason", "Cân lại")))).StatusCode);
        var upsize = await qc.PostAsync($"/api/grade-decisions/{good}/revise", PhotoForm(("FinalSize", "XXL"), ("FinalGrade", "G1"), ("Reason", "Giữ nguyên")));
        Assert.Equal("grading.no_change", await Br15Fixture.ErrorCode(upsize));
        var revised = await Br15Fixture.Body(await qc.PostAsync($"/api/grade-decisions/{good}/revise",
            PhotoForm(("WeightG", "380"), ("FinalGrade", "G1"), ("Reason", "Cân lại sau vận chuyển hụt cân"))));
        Assert.Equal(2, revised.GetProperty("versionNo").GetInt32());
        Assert.Equal("FAT-XL-G1", revised.GetProperty("specCode").GetString());
        Assert.Equal("grading.decision_not_current",
            await Br15Fixture.ErrorCode(await qc.PostAsync($"/api/grade-decisions/{good}/revise", PhotoForm(("FinalSize", "M"), ("FinalGrade", "G1"), ("Reason", "x x x")))));

        await using var db = f.OpenDb();
        var crabs = await db.CrabUnits.Where(c => c.BatchId == set.Batch.BatchId).ToDictionaryAsync(c => c.CrabCode);
        Assert.Equal("Destroyed", crabs[set.CrabCodes[0]].InventoryStatus);
        Assert.Equal("Dead", crabs[set.CrabCodes[0]].Condition);
        Assert.True(await db.InventoryEvents.AnyAsync(e => e.CrabUnitId == crabs[set.CrabCodes[0]].CrabUnitId && e.EventType == "Destroyed"));
        Assert.True(await db.InventoryEvents.AnyAsync(e => e.CrabUnitId == crabs[set.CrabCodes[1]].CrabUnitId && e.EventType == "Downgraded"));
        var versions = await db.GradeDecisions.Where(d => d.CrabUnitId == crabs[set.CrabCodes[1]].CrabUnitId).OrderBy(d => d.VersionNo).ToListAsync();
        Assert.Equal(new[] { "Approved", "Approved" }, versions.Select(v => v.Status));
        Assert.Equal(new[] { false, true }, versions.Select(v => v.IsCurrent));
        // Con thứ 3 chưa đo nên Lô vẫn đang thu hoạch (BR-152).
        Assert.Equal("Harvesting", await db.Batches.Where(b => b.BatchId == set.Batch.BatchId).Select(b => b.Status).SingleAsync());
    }

    [Fact]
    public async Task Admin_versions_rule_sets_and_applied_sets_are_locked()
    {
        using var anonymous = f.Factory.CreateClient();
        var standards = await Br15Fixture.Body(await anonymous.GetAsync("/api/grading/standards"));
        var sets = standards[0].GetProperty("ruleSets").EnumerateArray().ToList();
        Assert.Equal(4, sets.Count);
        var meat = sets.Single(s => s.GetProperty("crabType").GetString() == "FatteningMudCrab");
        Assert.Contains(meat.GetProperty("rules").EnumerateArray(), r => r.GetProperty("resultLabel").GetString() == "M"
            && r.GetProperty("lowerBound").GetDecimal() == 250 && r.GetProperty("upperBound").GetDecimal() == 300);

        // Lô khoá bộ quy tắc phiên bản 1 trước khi phiên bản 2 được áp dụng.
        var locked = await Br15Scenario.CrabsAsync(f, 2);
        await using (var setup = f.OpenDb())
            await setup.Batches.Where(b => b.BatchId == locked.Batch.BatchId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.CrabType, "OilRoeCrab").SetProperty(b => b.GradeRuleSetId, (long?)null));
        using var farmer = locked.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, locked.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{locked.Batch.Code}/start-harvest", null));
        using var weigher = await Br15Scenario.WeigherAsync(f, locked.Batch.Code);
        await MeasureManuallyAsync(weigher, locked.CrabCodes[0], 380m, 8.3m);

        using var admin = f.Admin();
        var draft = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/grade-rule-sets", new { crabType = "OilRoeCrab", note = "Thử phiên bản 2" }));
        Assert.Equal(2, draft.GetProperty("versionNo").GetInt32());
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        var id = draft.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await Br15Fixture.PostJson(admin, "/api/admin/grade-rule-sets", new { crabType = "OilRoeCrab" })).StatusCode);

        object Rule(string label, decimal? lo, decimal? hi) => new { ruleKind = "Size", metric = "WeightG", lowerBound = lo, upperBound = hi, unit = "g", resultLabel = label };
        var overlap = await admin.PutAsJsonAsync($"/api/admin/grade-rule-sets/{id}/rules", new { rules = new[] { Rule("M", 150, 210), Rule("L", 200, 300), Rule("XL", 300, null) } });
        Assert.Equal("grading.rule_overlap", await Br15Fixture.ErrorCode(overlap));
        var missing = await admin.PutAsJsonAsync($"/api/admin/grade-rule-sets/{id}/rules", new { rules = new[] { Rule("M", 160, 200), Rule("L", 200, 300) } });
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
        Assert.Equal("grading.size_rules_incomplete", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/grade-rule-sets/{id}/activate", null)));
        await Br15Fixture.Body(await admin.PutAsJsonAsync($"/api/admin/grade-rule-sets/{id}/rules",
            new { rules = new[] { Rule("M", 160, 200), Rule("L", 200, 300), Rule("XL", 300, null) }, nearThresholdPct = 1.5m }));
        var active = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/grade-rule-sets/{id}/activate", null));
        Assert.Equal("Active", active.GetProperty("status").GetString());
        Assert.Equal(1.5m, active.GetProperty("nearThresholdPct").GetDecimal());

        await using var db = f.OpenDb();
        Assert.Equal("Retired", await db.GradeRuleSets.Where(s => s.CrabType == "OilRoeCrab" && s.VersionNo == 1).Select(s => s.Status).SingleAsync());
        // Bộ đã áp dụng không sửa được kể cả ghi thẳng vào cơ sở dữ liệu (BR-038).
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
            $"UPDATE dbo.grading_rule SET lower_bound = 170 WHERE record_type = 'Rule' AND rule_set_id = {id} AND result_label = 'M'"));
        Assert.Equal("grading.rule_set_locked", await Br15Fixture.ErrorCode(await admin.PutAsJsonAsync($"/api/admin/grade-rule-sets/{id}/rules",
            new { rules = new[] { Rule("M", 170, 200), Rule("L", 200, 300), Rule("XL", 300, null) } })));

        // Lô cũ vẫn phân hạng theo phiên bản 1 đã ngừng áp dụng, nên người cân phải đọc được đúng bộ đó; bản nháp thì không lộ ra ngoài.
        var later = await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, locked.CrabCodes[1], 380m, 8.3m));
        Assert.Equal(1, later.GetProperty("ruleSetVersion").GetInt32());
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/grade-rule-sets", new { crabType = "OilRoeCrab", note = "Thử phiên bản 3" }));
        async Task<List<JsonElement>> OilSetsAsync(string query) => (await Br15Fixture.Body(await anonymous.GetAsync($"/api/grading/standards{query}")))
            .EnumerateArray().SelectMany(s => s.GetProperty("ruleSets").EnumerateArray()).Where(s => s.GetProperty("crabType").GetString() == "OilRoeCrab").ToList();
        static string[] Versions(IEnumerable<JsonElement> found) => found.Select(s => $"{s.GetProperty("versionNo").GetInt32()} {s.GetProperty("status").GetString()}").ToArray();
        Assert.Equal(["2 Active"], Versions(await OilSetsAsync("")));
        var withRetired = await OilSetsAsync("?includeRetired=true");
        Assert.Equal(["1 Retired", "2 Active"], Versions(withRetired));
        Assert.Contains(withRetired[0].GetProperty("rules").EnumerateArray(), r => r.GetProperty("ruleKind").GetString() == "Size"
            && r.GetProperty("resultLabel").GetString() == later.GetProperty("proposedSize").GetString());
        // Màn quản trị vẫn thấy đủ cả bản nháp.
        var all = (await Br15Fixture.Body(await admin.GetAsync("/api/admin/grade-rule-sets"))).EnumerateArray().SelectMany(s => s.GetProperty("ruleSets").EnumerateArray());
        Assert.Contains("3 Draft", Versions(all.Where(s => s.GetProperty("crabType").GetString() == "OilRoeCrab")));
    }

    [Fact]
    public async Task Qc_assesses_roe_levels_on_roe_crab_batch_and_enforces_scientific_grade_caps()
    {
        await f.CreateUserAsync("Kiểm phẩm Gạch", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 4); // con thứ tư chưa cân nên buổi kiểm còn mở khi sửa hạng
        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.CrabType, "RoeCrab").SetProperty(b => b.GradeRuleSetId, (long?)null));
        }
        using var farmer = set.Batch.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, set.Batch.Code);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);

        // 3 con cua gạch size XL (380 g), không có AI đo dải viền → Hold (SensoryPending), chờ QC phán quyết gạch.
        var s1 = await MeasureManuallyAsync(weigher, set.CrabCodes[0], 380m, null);
        var s2 = await MeasureManuallyAsync(weigher, set.CrabCodes[1], 380m, null);
        var s3 = await MeasureManuallyAsync(weigher, set.CrabCodes[2], 380m, null);
        var d1 = (await DecisionOfAsync(farmer, s1)).GetProperty("decisionNo").GetString()!;
        var d2 = (await DecisionOfAsync(farmer, s2)).GetProperty("decisionNo").GetString()!;
        var d3 = (await DecisionOfAsync(farmer, s3)).GetProperty("decisionNo").GetString()!;
        using var qc = Qc(await AssignedQcAsync(set.Batch.BatchId));

        // Bắt buộc chọn phán quyết gạch với lô Cua gạch.
        Assert.Equal("grading.roe_assessment_required",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{d1}/approve", new { finalGrade = "G1" })));

        // Con 1: Không có gạch (Gđ I–II) không thể duyệt Đạt; duyệt Chưa đạt và lưu roeAssessment = None.
        Assert.Equal("grading.roe_grade_mismatch",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{d1}/approve", new { finalGrade = "G1", roeAssessment = "None" })));
        var noneApproved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{d1}/approve",
            new { finalGrade = "BELOW", roeAssessment = "None", sensoryNote = "Soi đèn trong suốt" }));
        Assert.Equal("None", noneApproved.GetProperty("roeAssessment").GetString());
        Assert.True(noneApproved.GetProperty("isSubstandard").GetBoolean());

        // Con 2: Gạch ít (Gđ III–IV, chưa thành thục) tính là không có gạch: không duyệt Đạt được, chỉ Chưa đạt.
        Assert.Equal("grading.roe_grade_mismatch",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{d2}/approve", new { finalGrade = "G1", roeAssessment = "Low" })));
        var lowApproved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{d2}/approve",
            new { finalGrade = "BELOW", roeAssessment = "Low" }));
        Assert.Equal("Low", lowApproved.GetProperty("roeAssessment").GetString());
        Assert.True(lowApproved.GetProperty("isSubstandard").GetBoolean());

        // Con 3: Gạch nhiều (Gđ V, thành thục) là có gạch → Đạt; sau đó sửa xuống gạch ít + Chưa đạt tạo phiên bản 2.
        var highApproved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{d3}/approve",
            new { finalGrade = "G1", roeAssessment = "High" }));
        Assert.Equal("High", highApproved.GetProperty("roeAssessment").GetString());
        Assert.Equal("ROE-XL-G1", highApproved.GetProperty("specCode").GetString());

        var badRevise = await qc.PostAsync($"/api/grade-decisions/{d3}/revise",
            PhotoForm(("FinalSize", "XL"), ("FinalGrade", "G1"), ("RoeAssessment", "Low"), ("Reason", "Kiểm lại thấy gạch ít")));
        Assert.Equal("grading.roe_grade_mismatch", await Br15Fixture.ErrorCode(badRevise));

        var revised = await Br15Fixture.Body(await qc.PostAsync($"/api/grade-decisions/{d3}/revise",
            PhotoForm(("FinalSize", "XL"), ("FinalGrade", "BELOW"), ("RoeAssessment", "Low"), ("Reason", "Kiểm lại thấy gạch mới phát triển"))));
        Assert.Equal(2, revised.GetProperty("versionNo").GetInt32());
        Assert.Equal("Low", revised.GetProperty("roeAssessment").GetString());
        Assert.True(revised.GetProperty("isSubstandard").GetBoolean());
    }
}
