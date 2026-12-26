using static CrabShare.Api.Tests.Br15.MidCycleVisitScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Cảnh báo thiếu QC xác nhận: sớm từ E − 24 giờ, khẩn từ E, một sự việc cho mỗi vòng thăm (mục 4.4).</summary>
[Trait("Category", "Database")]
public sealed class MidCycleVisitAlertTests(MidCycleVisitFixture f) : IClassFixture<MidCycleVisitFixture>
{
    /// <summary>Lời mời còn hạn qua ngưỡng: mời lúc E − 25 giờ (08:00), hạn 120 phút làm việc là 10:00, tức sau E − 24 giờ.</summary>
    private async Task<MidCycleVisitScenario> PendingAcrossThresholdAsync()
    {
        var s = await ArrangeAsync(f, qcs: 4);
        await s.SweepAsync(E.AddHours(-25));
        return s;
    }

    [Fact(DisplayName = "QC31: đúng E − 24 giờ phát một cảnh báo sớm, giữ nguyên lời mời và hạn trả lời")]
    public async Task Early_warning_starts_exactly_24_hours_before()
    {
        var s = await PendingAcrossThresholdAsync();
        var invited = (await s.ActiveAsync())!;

        await s.SweepAsync(E.AddHours(-24).AddSeconds(-1));
        Assert.Empty(await s.AlertsAsync());

        await s.SweepAsync(E.AddHours(-24));
        await s.SweepAsync(E.AddHours(-24).AddMinutes(5));

        var alert = Assert.Single(await s.AlertsAsync());
        Assert.Equal(("Early", E, (DateTimeOffset?)null), (alert.Level, alert.EligibleAt!.Value, alert.ClosedAt));
        var notice = Assert.Single(await s.AdminIncidentsAsync());
        Assert.Contains("Sắp đến mốc giữa vụ, chưa có QC xác nhận", notice.Title);
        var still = (await s.ActiveAsync())!;
        Assert.Equal((invited.QcRecordId, invited.ResponseDueAt), (still.QcRecordId, still.ResponseDueAt));
        Assert.Equal("Open", (await s.RoundsAsync()).Single().State);
    }

    [Fact(DisplayName = "QC32: QC đã nhận trước ngưỡng thì không có cảnh báo nào, kể cả khi tới E")]
    public async Task Confirmed_before_threshold_stays_quiet()
    {
        var s = await PendingAcrossThresholdAsync();
        await s.AcceptAsync((await s.ActiveAsync())!.QcRecordId);

        await s.SweepAsync(E.AddHours(-24));
        await s.SweepAsync(E);

        Assert.Empty(await s.AlertsAsync());
    }

    [Fact(DisplayName = "QC32: QC nhận sau cảnh báo thì cảnh báo tự đóng và không nâng khẩn")]
    public async Task Accepting_closes_the_early_warning()
    {
        var s = await PendingAcrossThresholdAsync();
        await s.SweepAsync(E.AddHours(-24));
        await s.AcceptAsync((await s.ActiveAsync())!.QcRecordId);

        await s.SweepAsync(E.AddHours(-23));
        await s.SweepAsync(E);

        var alert = Assert.Single(await s.AlertsAsync());
        Assert.Equal(("Early", "Confirmed"), (alert.Level, alert.CloseReason));
        Assert.Null(alert.UrgentAt);
        Assert.Single(await s.AdminIncidentsAsync());
    }

    [Fact(DisplayName = "QC33: tới E chưa ai nhận thì nâng khẩn đúng một lần trên cùng sự việc và vẫn tự tìm")]
    public async Task Alert_turns_urgent_at_the_due_time_and_search_goes_on()
    {
        var s = await PendingAcrossThresholdAsync();
        await s.SweepAsync(E.AddHours(-24));
        await s.SweepAsync(E);
        await s.SweepAsync(E.AddMinutes(5));

        var alert = Assert.Single(await s.AlertsAsync());
        Assert.Equal(("Urgent", E), (alert.Level, alert.UrgentAt!.Value));
        var incidents = await s.AdminIncidentsAsync();
        Assert.Equal(2, incidents.Count);
        Assert.StartsWith("Khẩn", incidents[1].Title);
        Assert.Equal("Open", (await s.RoundsAsync()).Single().State);
        Assert.NotNull(await s.ActiveAsync());
    }

    [Fact(DisplayName = "QC33: tới E + 48 giờ vẫn chưa ai nhận thì thêm đúng một thông báo cần Admin bố trí")]
    public async Task Expired_window_hands_the_same_incident_to_admin()
    {
        var s = await PendingAcrossThresholdAsync();
        await s.SweepAsync(E);
        await s.SweepAsync(E.AddHours(48));
        await s.SweepAsync(E.AddHours(49));

        var alert = Assert.Single(await s.AlertsAsync());
        Assert.Equal(("Urgent", "WindowExpired"), (alert.Level, alert.Reason));
        Assert.Equal(2, (await s.AdminIncidentsAsync()).Count);
        Assert.Contains("Cần Admin bố trí", (await s.AdminIncidentsAsync())[1].Title);
    }

    [Fact(DisplayName = "QC34: đã chuyển Admin từ trước thì tới ngưỡng không báo thêm, tới E mới nâng khẩn")]
    public async Task Exhausted_search_is_not_reported_again_at_the_threshold()
    {
        var s = await ArrangeAsync(f, qcs: 0);
        await s.SweepAsync(E.AddHours(-48));
        Assert.Single(await s.AdminIncidentsAsync());

        await s.SweepAsync(E.AddHours(-24));
        Assert.Single(await s.AdminIncidentsAsync());
        Assert.Equal("NeedsAdmin", (await s.RoundsAsync()).Single().State);

        await s.SweepAsync(E);
        Assert.Equal(2, (await s.AdminIncidentsAsync()).Count);
        Assert.Equal("Urgent", Assert.Single(await s.AlertsAsync()).Level);
    }

    [Fact(DisplayName = "QC35: job ngừng qua ngưỡng, hai tiến trình chạy bù sau E chỉ phát một cảnh báo khẩn")]
    public async Task Catch_up_run_reports_only_the_current_level()
    {
        var s = await ArrangeAsync(f);
        f.Clock.SetUtcNow(E.AddMinutes(10));

        await Task.WhenAll(s.SweepAsync(), s.SweepAsync());

        var alert = Assert.Single(await s.AlertsAsync());
        Assert.Equal("Urgent", alert.Level);
        Assert.StartsWith("Khẩn", Assert.Single(await s.AdminIncidentsAsync()).Title);
    }

    [Fact(DisplayName = "QC36: lịch đã nhận bị thu hồi trong 24 giờ thì mở lại cảnh báo một lần dù đổi QC nhiều lượt")]
    public async Task Losing_the_confirmed_qc_reopens_the_alert_once()
    {
        var s = await PendingAcrossThresholdAsync();
        var first = (await s.ActiveAsync())!;
        await s.AcceptAsync(first.QcRecordId);
        await using (var db = f.OpenDb())
        {
            (await db.AppUsers.FindAsync(first.QcUserId))!.Status = "Locked";
            await db.SaveChangesAsync();
        }

        await s.SweepAsync(E.AddHours(-20));
        await s.SweepAsync((await s.ActiveAsync())!.ResponseDueAt!.Value);

        Assert.Null(Assert.Single(await s.AlertsAsync()).ClosedAt);
        Assert.Single(await s.AdminIncidentsAsync());

        await s.AcceptAsync((await s.ActiveAsync())!.QcRecordId);
        await s.SweepAsync();
        Assert.Equal("Confirmed", Assert.Single(await s.AlertsAsync()).CloseReason);
    }

    [Fact(DisplayName = "QC37: mốc nhận cua chưa chi thì chỉ báo lý do chờ; chi xong mới xét mức thiếu QC")]
    public async Task Missing_receipt_release_is_not_reported_as_missing_qc()
    {
        var s = await ArrangeAsync(f, receiptReleased: false);
        await s.SweepAsync(E.AddHours(-24));
        Assert.Empty(await s.AdminIncidentsAsync());

        await s.SweepAsync(E);
        await s.SweepAsync(E.AddHours(1));
        Assert.Null(Assert.Single(await s.AlertsAsync("ReceiptPending")).ClosedAt);
        Assert.Single(await s.AdminIncidentsAsync());
        Assert.Empty(await s.AlertsAsync());

        var released = E.AddHours(30);
        await s.ReleaseReceiptAsync(released);
        await s.SweepAsync(released);

        Assert.NotNull(Assert.Single(await s.AlertsAsync("ReceiptPending")).ClosedAt);
        var alert = Assert.Single(await s.AlertsAsync());
        Assert.Equal(("Urgent", released), (alert.Level, alert.EligibleAt!.Value));
    }

    [Fact(DisplayName = "Mốc thăm đổi muộn hơn thì cảnh báo không còn đúng được đóng")]
    public async Task Later_due_time_closes_a_premature_alert()
    {
        var s = await PendingAcrossThresholdAsync();
        await s.SweepAsync(E.AddHours(-24));
        Assert.Null(Assert.Single(await s.AlertsAsync()).ClosedAt);

        await s.ReleaseReceiptAsync(E.AddHours(-24));
        await using (var db = f.OpenDb())
        {
            foreach (var box in db.BoxAssignments.Where(a => a.BatchId == s.Lot.BatchId)) box.AssignedAt = StockedAt.AddHours(20);
            await db.SaveChangesAsync();
        }
        await s.SweepAsync(E.AddHours(-23));

        Assert.NotNull(Assert.Single(await s.AlertsAsync()).ClosedAt);
    }
}
