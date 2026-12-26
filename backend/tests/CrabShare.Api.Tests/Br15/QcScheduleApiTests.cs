using System.Net;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static CrabShare.Api.Tests.Br15.MidCycleVisitScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Lịch QC tổng hợp của Admin, thông báo và phần chủ hộ được xem (WF3).</summary>
[Trait("Category", "Database")]
public sealed class QcScheduleApiTests(MidCycleVisitFixture f) : IClassFixture<MidCycleVisitFixture>
{
    private const string VisitDay = "2027-03-16";

    [Fact(DisplayName = "QC12: lời mời chưa nhận hiện ở lịch Admin nhưng chủ hộ chưa thấy gì; nhận rồi chủ hộ mới thấy")]
    public async Task Farmer_sees_only_accepted_visits()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;

        var row = Assert.Single(await RowsAsync(s, $"from={VisitDay}&to={VisitDay}"));
        Assert.Equal(("Pending", visit.QcRecordId), (row.GetProperty("state").GetString(), row.GetProperty("assignmentId").GetInt64()));
        Assert.Equal("None", (await FarmerViewAsync(s)).GetProperty("state").GetString());

        await Br15Fixture.Body(await s.RespondAsync(visit, "Accept"));
        var accepted = await FarmerViewAsync(s);
        Assert.Equal(("Scheduled", VisitDay, "10:00–12:00"), (accepted.GetProperty("state").GetString(),
            accepted.GetProperty("scheduledDate").GetString(), accepted.GetProperty("slotLabel").GetString()));
        Assert.Equal(["accepted"], (await s.BellAsync(s.Lot.Farmer.UserId)).Select(EventOf));

        using var admin = f.Admin();
        var roundVersion = (await s.RoundsAsync()).Last().Version;
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit/actions",
            new { action = "Revoke", version = roundVersion, reason = "Xe hỏng giữa đường" }));
        var cancelled = await FarmerViewAsync(s);
        Assert.Equal("Cancelled", cancelled.GetProperty("state").GetString());
        Assert.DoesNotContain("Xe hỏng", cancelled.GetRawText());
    }

    [Fact(DisplayName = "QC07: Lô chưa có QC nào vẫn nằm trong Cần xử lý, dù Admin đang xem ngày khác")]
    public async Task Attention_ignores_the_date_filter()
    {
        var s = await ArrangeAsync(f, qcs: 0);
        await s.SweepAsync(E.AddHours(-20));

        var schedule = await ScheduleAsync("from=2027-01-01&to=2027-01-01");
        var item = Assert.Single(schedule.GetProperty("attention").EnumerateArray(), a => a.GetProperty("batchCode").GetString() == s.Lot.Code);

        Assert.Equal(("NoConfirmedQc", "Early"), (item.GetProperty("kind").GetString(), item.GetProperty("level").GetString()));
        Assert.Equal(E, item.GetProperty("eligibleAt").GetDateTimeOffset());
        Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("siteName").GetString()));
        Assert.Empty(schedule.GetProperty("items").EnumerateArray());
    }

    [Fact(DisplayName = "QC27: đơn mua đã thành phiếu nhận chỉ tính một chuyến; phân hạng chưa có giờ không bị gán giờ")]
    public async Task Trips_are_counted_once_and_unscheduled_work_has_no_time()
    {
        var s = await ArrangeAsync(f);
        f.Clock.SetUtcNow(E.AddDays(-1));
        string title;
        await using (var db = f.OpenDb())
        {
            QcAssignment Trip(string type, long target, string status) => new()
            {
                AssignmentKind = QcAssignmentKinds.IncomingInspection, BatchId = s.Lot.BatchId, TargetType = type, TargetId = target, QcUserId = s.Qcs[0],
                AssignedAt = f.Clock.GetUtcNow(), Status = status, ScheduledDate = new DateOnly(2027, 3, 16), ScheduledSlotCode = "S08_10",
                ResponseStatus = "Accepted", SchedulePurpose = "Initial",
            };
            var receipt = await db.GoodsReceipts.Where(r => db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.BatchId == s.Lot.BatchId))
                .Select(r => r.SupplyRecordId).FirstAsync();
            var order = Trip("ProcurementOrder", 8_500_000 + f.Next(), "Completed");
            order.LinkedReceiptId = receipt;
            db.QcAssignments.Add(order);
            await db.SaveChangesAsync();
            db.QcAssignments.Add(Trip("GoodsReceipt", receipt, "Assigned"));
            db.QcAssignments.Add(new QcAssignment
            {
                AssignmentKind = QcAssignmentKinds.GradingSession, BatchId = s.Lot.BatchId, TargetType = "Batch", TargetId = s.Lot.BatchId,
                QcUserId = s.Qcs[1], AssignedAt = f.Clock.GetUtcNow(), Status = "Assigned",
            });
            await db.SaveChangesAsync();
            title = (await db.Batches.SingleAsync(b => b.BatchId == s.Lot.BatchId)).Title;
        }

        var schedule = await ScheduleAsync($"from={VisitDay}&to={VisitDay}&batch={s.Lot.Code}");

        var row = Assert.Single(schedule.GetProperty("items").EnumerateArray());
        var byName = await ScheduleAsync($"from={VisitDay}&to={VisitDay}&batch={Uri.EscapeDataString(title)}");
        Assert.Contains(byName.GetProperty("items").EnumerateArray(), r => r.GetProperty("batchCode").GetString() == s.Lot.Code);
        Assert.Equal("GoodsReceipt", row.GetProperty("targetType").GetString());
        Assert.Equal(1, schedule.GetProperty("totals").GetProperty("total").GetInt32());
        Assert.Contains(schedule.GetProperty("attention").EnumerateArray(),
            a => a.GetProperty("batchCode").GetString() == s.Lot.Code && a.GetProperty("kind").GetString() == "NoSlot");
        var grading = Assert.Single(await RowsAsync(s, "state=NoSlot"));
        Assert.Equal(("GradingSession", JsonValueKind.Null, JsonValueKind.Null), (grading.GetProperty("kind").GetString(),
            grading.GetProperty("startsAt").ValueKind, grading.GetProperty("scheduledDate").ValueKind));
    }

    [Fact(DisplayName = "Buổi thu hoạch: nhận lịch chỉ là đã nhận, điểm danh tại trại mới là đang kiểm")]
    public async Task Accepting_a_harvest_visit_is_not_arriving()
    {
        var s = await ArrangeAsync(f);
        f.Clock.SetUtcNow(E.AddDays(-1));
        var harvest = new QcAssignment
        {
            AssignmentKind = QcAssignmentKinds.GradingSession, BatchId = s.Lot.BatchId, TargetType = "Batch", TargetId = s.Lot.BatchId, QcUserId = s.Qcs[1],
            AssignedAt = f.Clock.GetUtcNow(), Status = "Assigned", SchedulePurpose = "Harvest", ScheduledDate = new DateOnly(2027, 3, 16), ScheduledSlotCode = "S08_10",
            ResponseStatus = "Accepted", RespondedAt = f.Clock.GetUtcNow(),
        };
        await using var db = f.OpenDb();
        db.QcAssignments.Add(harvest);
        await db.SaveChangesAsync();
        var query = $"from={VisitDay}&to={VisitDay}&kind=GradingSession";

        Assert.Equal("Accepted", Assert.Single(await RowsAsync(s, query)).GetProperty("state").GetString());

        (harvest.ArrivedAt, harvest.ArrivalMethod) = (f.Clock.GetUtcNow(), "Gps");
        await db.SaveChangesAsync();
        Assert.Equal("InProgress", Assert.Single(await RowsAsync(s, query)).GetProperty("state").GetString());
    }

    [Fact(DisplayName = "QC27: lọc theo QC, loại việc, tình trạng; tổng tính trên toàn bộ kết quả lọc")]
    public async Task Filters_and_totals_agree()
    {
        var s = await ArrangeAsync(f);
        await s.AcceptedVisitAsync();
        var visit = (await s.ActiveAsync())!;

        Assert.Single(await RowsAsync(s, $"from={VisitDay}&to={VisitDay}&kind=SiteVisit&qcUserId={visit.QcUserId}&state=Accepted"));
        Assert.Empty(await RowsAsync(s, $"from={VisitDay}&to={VisitDay}&kind=GradingSession"));
        Assert.Empty(await RowsAsync(s, $"from={VisitDay}&to={VisitDay}&state=Pending"));
        var paged = await ScheduleAsync($"from={VisitDay}&to={VisitDay}&batch={s.Lot.Code}&page=2&pageSize=1");
        Assert.Empty(paged.GetProperty("items").EnumerateArray());
        Assert.Equal((1, 1), (paged.GetProperty("total").GetInt32(), paged.GetProperty("totals").GetProperty("accepted").GetInt32()));
    }

    [Fact(DisplayName = "Chi tiết lịch giữ đủ lịch sử đổi người và biên bản")]
    public async Task Detail_shows_history_and_report()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var firstVisit = (await s.ActiveAsync())!;
        await s.AddAutoBatchSameDayAsync(firstVisit.QcUserId, firstVisit.ScheduledDate!.Value);
        await Br15Fixture.Body(await s.RespondAsync(firstVisit, "Decline", "Trùng lịch khám"));
        var visit = (await s.ActiveAsync())!;
        await Br15Fixture.Body(await s.RespondAsync(visit, "Accept"));
        f.Clock.SetUtcNow(E.AddHours(1));
        await Br15Fixture.Body(await s.ReportAsync(visit));
        using var admin = f.Admin();

        var detail = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/qc-schedule/{visit.QcRecordId}"));

        Assert.Equal("Completed", detail.GetProperty("item").GetProperty("state").GetString());
        Assert.StartsWith("TT", detail.GetProperty("item").GetProperty("reportNo").GetString());
        var first = detail.GetProperty("history").EnumerateArray().First();
        Assert.Equal(("Ended", "Trùng lịch khám"), (first.GetProperty("state").GetString(), first.GetProperty("reason").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/admin/qc-schedule/999999999")).StatusCode);
    }

    [Fact(DisplayName = "QC27: mỗi Admin có trạng thái đọc riêng; đọc thông báo không đóng sự cố")]
    public async Task Read_state_is_per_admin()
    {
        var s = await ArrangeAsync(f, qcs: 0);
        var otherId = await f.CreateUserAsync("Admin hai", Roles.PlatformAdmin);
        await s.SweepAsync(E.AddHours(-48));
        using var admin = f.Admin();
        using var other = f.Client(otherId, Roles.PlatformAdmin);

        var mine = Assert.Single(await s.BellAsync(f.AdminId));
        var before = await UnreadAsync(admin);
        (await Br15Fixture.PostJson(admin, "/api/me/inbox/read", new { id = mine.UserRecordId })).EnsureSuccessStatusCode();

        Assert.Equal(before - 1, await UnreadAsync(admin));
        Assert.Equal(1, await UnreadAsync(other));
        Assert.Null(Assert.Single(await s.AlertsAsync()).ClosedAt);
        await using var db = f.OpenDb();
        await db.AppUserRoles.Where(r => r.UserId == otherId).ExecuteDeleteAsync();
    }

    [Fact(DisplayName = "QC28: sai vai trò và chủ hộ khác không đọc được lịch nội bộ hay lịch của trại khác")]
    public async Task Other_roles_are_refused()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        var stranger = await f.CreateFarmerAsync(1);
        using var owner = s.Lot.Farmer.Client(f);
        using var otherFarmer = stranger.Client(f);
        using var investor = f.Client(s.InvestorId, Roles.Investor);
        using var qc = f.Client(visit.QcUserId, Roles.QcInspector);

        foreach (var client in new[] { owner, otherFarmer, investor, qc })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/qc-schedule")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/admin/qc-schedule/{visit.QcRecordId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(client, $"/api/admin/batches/{s.Lot.Code}/mid-cycle-visit/actions",
                new { action = "Revoke", version = 1, reason = "Thử" })).StatusCode);
        }
        foreach (var client in new[] { otherFarmer, investor, qc })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/batches/{s.Lot.Code}/mid-cycle-visit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(owner, $"/api/qc/site-visits/{visit.QcRecordId}/response",
            new { decision = "Accept", scheduleVersion = visit.ScheduleVersion })).StatusCode);
    }

    [Fact(DisplayName = "QC29: email lỗi chỉ gửi lại đúng thư lỗi, lịch không bị tạo lại")]
    public async Task Failed_email_is_retried_alone()
    {
        var s = await ArrangeAsync(f, qcs: 1);
        string address;
        await using (var db = f.OpenDb()) address = await db.AppUsers.Where(u => u.UserId == s.Qcs[0]).Select(u => u.Email).SingleAsync();
        f.Mailbox.FailFor = address;
        await s.SweepAsync(E.AddHours(-48));
        Assert.NotNull(Assert.Single(await s.MailAsync(s.Qcs[0])).LastError);
        f.Mailbox.FailFor = null;

        await s.SweepAsync(E.AddHours(-48).AddMinutes(5));
        await s.SweepAsync(E.AddHours(-48).AddMinutes(10));

        Assert.NotNull(Assert.Single(await s.MailAsync(s.Qcs[0])).SentAt);
        Assert.Single(f.Mailbox.Sent, m => m.To == address);
        Assert.Single(await s.VisitsAsync());
    }

    [Fact(DisplayName = "QC29: thư đang được tiến trình khác gửi thì không gửi trùng; tiến trình đó chết thì gửi lại sau khi hết giờ giữ chỗ")]
    public async Task Claimed_email_is_not_sent_twice()
    {
        var s = await ArrangeAsync(f, qcs: 1);
        string address;
        await using (var db = f.OpenDb()) address = await db.AppUsers.Where(u => u.UserId == s.Qcs[0]).Select(u => u.Email).SingleAsync();
        await s.SweepAsync(E.AddHours(-48));
        var mail = Assert.Single(await s.MailAsync(s.Qcs[0]));
        await using (var db = f.OpenDb())
            await db.QcNotices.Where(n => n.NoticeId == mail.NoticeId).ExecuteUpdateAsync(u => u.SetProperty(n => n.SentAt, (DateTimeOffset?)null)
                .SetProperty(n => n.ClaimedUntil, E.AddHours(-48).AddMinutes(5)));

        await s.SweepAsync(E.AddHours(-48).AddMinutes(4));
        Assert.Single(f.Mailbox.Sent, m => m.To == address);
        await s.SweepAsync(E.AddHours(-48).AddMinutes(6));

        Assert.Equal(2, f.Mailbox.Sent.Count(m => m.To == address));
        Assert.NotNull(Assert.Single(await s.MailAsync(s.Qcs[0])).SentAt);
    }

    [Fact(DisplayName = "QC20: kiểm thực địa đầu vào và thăm giữa vụ là hai việc độc lập")]
    public async Task Remote_verification_does_not_replace_the_visit()
    {
        var s = await ArrangeAsync(f);
        await using (var db = f.OpenDb())
        {
            db.QcAssignments.Add(new QcAssignment
            {
                AssignmentKind = QcAssignmentKinds.SiteVisit, BatchId = s.Lot.BatchId, TargetType = "GoodsReceipt", TargetId = 7_000_000 + f.Next(),
                QcUserId = s.Qcs[0], AssignedAt = f.Clock.GetUtcNow(), Status = "Assigned", SchedulePurpose = "RemoteVerify",
            });
            await db.SaveChangesAsync();
        }

        await s.SweepAsync(E.AddHours(-48));

        Assert.NotNull(await s.ActiveAsync());
        Assert.Equal(["MidCycle", "RemoteVerify"], (await RowsAsync(s, "state=NoSlot")).Concat(await RowsAsync(s, $"from={VisitDay}&to={VisitDay}"))
            .Select(r => r.GetProperty("purpose").GetString()).Order());
    }

    [Fact(DisplayName = "QC22: biên bản đạt nhưng thiếu điều kiện khác thì mốc 2 vẫn bị chặn và không tạo chuyến mới")]
    public async Task Passing_report_does_not_open_the_milestone_alone()
    {
        var s = await ArrangeAsync(f);
        var visit = await s.AcceptedVisitAsync();
        f.Clock.SetUtcNow(E.AddHours(1));
        await Br15Fixture.Body(await s.ReportAsync(visit));
        using var owner = s.Lot.Farmer.Client(f);

        var request = await owner.PostAsync($"/api/batches/{s.Lot.Code}/tranches/2/request", null);
        await s.SweepAsync(E.AddHours(6));

        Assert.False(request.IsSuccessStatusCode);
        Assert.Single(await s.VisitsAsync());
    }

    [Fact(DisplayName = "Phân QC cho việc khác cũng báo Admin một lần; gọi lại trả việc cũ thì không báo thêm")]
    public async Task Other_assignments_notify_admins_once()
    {
        var s = await ArrangeAsync(f);
        for (var i = 0; i < 2; i++)
        {
            await using var scope = f.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<QcAssignmentService>()
                .AssignAsync(QcAssignmentKinds.GradingSession, s.Lot.BatchId, "Batch", s.Lot.BatchId, null, default);
        }
        Assert.Single(await s.BellAsync(f.AdminId), n => EventOf(n) == "assigned");

        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<QcAssignmentService>()
                .ReassignAsync(QcAssignmentKinds.GradingSession, s.Lot.BatchId, "Batch", s.Lot.BatchId, default);

        Assert.Equal(2, (await s.BellAsync(f.AdminId)).Count(n => EventOf(n) == "assigned"));
    }

    private async Task<JsonElement> ScheduleAsync(string query)
    {
        using var admin = f.Admin();
        return await Br15Fixture.Body(await admin.GetAsync($"/api/admin/qc-schedule?{query}"));
    }

    private async Task<JsonElement[]> RowsAsync(MidCycleVisitScenario s, string query)
        => [.. (await ScheduleAsync($"{query}&batch={s.Lot.Code}")).GetProperty("items").EnumerateArray()];

    private async Task<JsonElement> FarmerViewAsync(MidCycleVisitScenario s)
    {
        using var owner = s.Lot.Farmer.Client(f);
        return await Br15Fixture.Body(await owner.GetAsync($"/api/batches/{s.Lot.Code}/mid-cycle-visit"));
    }

    private static async Task<int> UnreadAsync(HttpClient client)
        => (await Br15Fixture.Body(await client.GetAsync("/api/me/inbox/pulse"))).GetProperty("unread").GetInt32();
}
