using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using static CrabShare.Api.Tests.Br15.MidCycleVisitScenario;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Dịch vụ điều phối tự phân QC thăm trại giữa vụ (WF3): chọn khung, chọn QC, chuyển Admin, chống trùng.</summary>
[Trait("Category", "Database")]
public sealed class MidCycleVisitTests(MidCycleVisitFixture f) : IClassFixture<MidCycleVisitFixture>
{
    private static readonly DateOnly VisitDay = new(2027, 3, 16);
    private static readonly string[] AllSlots = [.. QcScheduleSlots.All.Select(s => s.Code)];

    [Fact(DisplayName = "QC03: đúng 48 giờ trước mốc mới mời một QC, chạy lại không mời thêm")]
    public async Task Invites_exactly_one_qc_from_48_hours_before_the_visit_is_due()
    {
        var s = await ArrangeAsync(f);

        await s.SweepAsync(E.AddHours(-48).AddSeconds(-1));
        Assert.Empty(await s.VisitsAsync());

        await s.SweepAsync(E.AddHours(-48));
        await s.SweepAsync();

        var visit = Assert.Single(await s.VisitsAsync());
        Assert.Equal(("Assigned", "Pending", "MidCycle", "AutoSchedule", 1),
            (visit.Status, visit.ResponseStatus, visit.SchedulePurpose, visit.AssignmentSource, visit.AttemptNo));
        Assert.Equal((VisitDay, "S10_12"), (visit.ScheduledDate!.Value, visit.ScheduledSlotCode));
        Assert.Equal(E.AddHours(-46), visit.ResponseDueAt);
        Assert.Equal(s.Lot.Farmer.FarmSiteId, visit.ScheduleSiteId);
        Assert.Equal($"MC-{s.Lot.BatchId}-1", visit.ScheduleRoundKey);
        Assert.NotNull(visit.SampleSeed);
        Assert.Contains(visit.QcUserId, s.Qcs);
        var round = Assert.Single(await s.RoundsAsync());
        Assert.Equal(("Open", visit.QcRecordId, E), (round.State, round.CurrentAssignmentId!.Value, round.EligibleAt!.Value));
    }

    [Fact(DisplayName = "QC12: mời QC thì Admin và QC được báo, chủ hộ chưa nhận gì")]
    public async Task Invitation_notifies_admin_and_qc_but_not_the_farmer()
    {
        var s = await ArrangeAsync(f);

        await s.SweepAsync(E.AddHours(-48));
        await s.SweepAsync();

        var visit = (await s.ActiveAsync())!;
        var admin = Assert.Single(await s.BellAsync(f.AdminId));
        Assert.Equal("Brand", admin.Tone);
        Assert.Contains(s.Lot.Code, admin.Title);
        var mail = Assert.Single(await s.MailAsync(visit.QcUserId));
        Assert.NotNull(mail.SentAt);
        Assert.Contains("10:00–12:00", mail.Body);
        Assert.Equal("/qc/site-visits", Assert.Single(await s.BellAsync(visit.QcUserId)).Link);
        Assert.Empty(await s.BellAsync(s.Lot.Farmer.UserId));
        Assert.Empty(await s.MailAsync(s.Lot.Farmer.UserId));
    }

    [Fact(DisplayName = "QC01: lượt thả tạm đã trả không được tính làm mốc bắt đầu")]
    public async Task Returned_provisional_stocking_does_not_move_the_start()
    {
        var s = await ArrangeAsync(f);
        await using (var db = f.OpenDb())
        {
            var first = await db.BoxAssignments.Where(a => a.BatchId == s.Lot.BatchId).OrderBy(a => a.AssignedAt).FirstAsync();
            first.AssignedAt = StockedAt.AddDays(-5);
            first.LeftAt = StockedAt.AddDays(-4);
            first.LeaveReason = "Returned";
            await db.SaveChangesAsync();
        }

        await s.SweepAsync(E.AddHours(-49));
        Assert.Empty(await s.VisitsAsync());

        await s.SweepAsync(E.AddHours(-48));
        Assert.Equal(E, Assert.Single(await s.RoundsAsync()).EligibleAt);
    }

    [Fact(DisplayName = "QC04: mốc nhận cua giải ngân muộn thì chờ, sau đó tính lại mốc thăm và mời ngay")]
    public async Task Waits_for_the_receipt_milestone_then_searches_from_its_release()
    {
        var s = await ArrangeAsync(f, receiptReleased: false);

        await s.SweepAsync(E.AddHours(-48));
        var waiting = Assert.Single(await s.RoundsAsync());
        Assert.Equal(("Waiting", "WaitingReceiptMilestone"), (waiting.State, waiting.Reason));
        Assert.Null(waiting.EligibleAt);
        Assert.Empty(await s.VisitsAsync());

        var released = new DateTimeOffset(2027, 3, 17, 15, 0, 0, Vn);
        await s.ReleaseReceiptAsync(released);
        await s.SweepAsync(released);

        Assert.Equal(released, Assert.Single(await s.RoundsAsync()).EligibleAt);
        var visit = (await s.ActiveAsync())!;
        Assert.Equal((new DateOnly(2027, 3, 18), "S06_08"), (visit.ScheduledDate!.Value, visit.ScheduledSlotCode));
    }

    [Fact(DisplayName = "QC06: ngày giữa vụ kín thì lấy khung sớm nhất của ngày sau, không chuyển Admin")]
    public async Task Full_day_moves_to_the_earliest_slot_of_the_next_day()
    {
        var s = await ArrangeAsync(f);
        foreach (var qc in s.Qcs) await s.OccupyAsync(qc, VisitDay, AllSlots);

        await s.SweepAsync(E.AddHours(-48));

        var visit = (await s.ActiveAsync())!;
        Assert.Equal((VisitDay.AddDays(1), "S06_08"), (visit.ScheduledDate!.Value, visit.ScheduledSlotCode));
        Assert.Empty(await s.AlertsAsync());
    }

    [Fact(DisplayName = "QC07: không còn QC trong cả cửa sổ thì có một việc chờ Admin và một thông báo")]
    public async Task No_qc_at_all_leaves_one_job_for_admin()
    {
        var s = await ArrangeAsync(f, qcs: 0);

        await s.SweepAsync(E.AddHours(-48));
        await s.SweepAsync(E.AddHours(-47));

        Assert.Empty(await s.VisitsAsync());
        var round = Assert.Single(await s.RoundsAsync());
        Assert.Equal(("NeedsAdmin", "NoEligibleQc"), (round.State, round.Reason));
        Assert.Equal(E.AddHours(-48), round.EscalatedAt);
        Assert.Single(await s.AlertsAsync());
        Assert.Single(await s.AdminIncidentsAsync());
    }

    [Fact(DisplayName = "QC08: nhà đầu tư của Lô và QC sai địa bàn không được mời")]
    public async Task Conflicted_or_out_of_region_qc_is_never_invited()
    {
        var s = await ArrangeAsync(f, qcs: 0);
        await using (var db = f.OpenDb())
        {
            db.AppUserRoles.Add(new AppUserRole { UserId = s.InvestorId, RoleCode = "QcInspector", GrantedAt = StockedAt, CreatedAt = StockedAt });
            await db.SaveChangesAsync();
        }
        await s.SweepAsync(E.AddHours(-48));
        Assert.Empty(await s.VisitsAsync());

        var outsider = await f.CreateUserAsync("QC ngoài tỉnh", "QcInspector");
        await f.SetParameterAsync("QcOnSiteRegionFilterEnabled", 1);
        try
        {
            await s.SweepAsync();
            Assert.Empty(await s.VisitsAsync());
        }
        finally { await f.SetParameterAsync("QcOnSiteRegionFilterEnabled", 0); }

        await s.SweepAsync();
        Assert.Equal(outsider, (await s.ActiveAsync())!.QcUserId);
        Assert.NotNull(Assert.Single(await s.AlertsAsync()).ClosedAt);
    }

    [Theory(DisplayName = "QC09: thiếu trại, nhiều trại không rõ, thiếu toạ độ hoặc thiếu tỉnh thì Admin thấy đúng lý do")]
    [InlineData("none", "SiteMissing")]
    [InlineData("two", "SiteAmbiguous")]
    [InlineData("coordinates", "SiteLocationMissing")]
    [InlineData("province", "SiteProvinceMissing")]
    public async Task Unclear_farm_goes_to_admin_with_the_reason(string fault, string reason)
    {
        var s = await ArrangeAsync(f);
        await using (var db = f.OpenDb())
        {
            var farm = await db.PartySites.SingleAsync(p => p.PartyRecordId == s.Lot.Farmer.FarmSiteId);
            switch (fault)
            {
                case "none": farm.SiteType = "Warehouse"; break;
                case "coordinates": farm.Latitude = null; farm.Longitude = null; break;
                case "province": farm.Province = null; break;
                case "two":
                    farm.IsDefault = false;
                    db.PartySites.Add(new PartySite
                    {
                        PartyId = farm.PartyId, SiteCode = "TRAI-02", SiteType = "Farm", Name = "Trại thứ hai", AddressLine = "Đầm Dơi, Cà Mau",
                        Province = "Cà Mau", Latitude = 8.9m, Longitude = 105.1m, Status = "Active", CreatedAt = StockedAt, UpdatedAt = StockedAt,
                    });
                    break;
            }
            await db.Batches.Where(b => b.BatchId == s.Lot.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.DispatchSiteId, (long?)null));
            await db.SaveChangesAsync();
        }
        await f.SetParameterAsync("QcOnSiteRegionFilterEnabled", fault == "province" ? 1 : 0);
        try { await s.SweepAsync(E.AddHours(-48)); }
        finally { await f.SetParameterAsync("QcOnSiteRegionFilterEnabled", 0); }

        Assert.Empty(await s.VisitsAsync());
        var round = Assert.Single(await s.RoundsAsync());
        Assert.Equal(("NeedsAdmin", reason), (round.State, round.Reason));
    }

    [Fact(DisplayName = "QC10: QC bận đơn mua ở khung đầu thì Lô lấy khung kế tiếp")]
    public async Task Slot_held_for_a_purchase_order_is_not_double_booked()
    {
        var s = await ArrangeAsync(f, qcs: 1);
        await s.OccupyAsync(s.Qcs[0], VisitDay, "S10_12");

        await s.SweepAsync(E.AddHours(-48));

        Assert.Equal("S14_16", (await s.ActiveAsync())!.ScheduledSlotCode);
    }

    [Fact(DisplayName = "QC11: nhiều tiến trình cùng quét một Lô chỉ tạo một lịch và một thông báo")]
    public async Task Concurrent_sweeps_create_one_visit()
    {
        var s = await ArrangeAsync(f, qcs: 3);
        f.Clock.SetUtcNow(E.AddHours(-48));

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => s.SweepAsync()));

        var visit = Assert.Single(await s.VisitsAsync());
        Assert.Single(await s.BellAsync(f.AdminId));
        Assert.Single(await s.MailAsync(visit.QcUserId));
    }

    [Fact(DisplayName = "QC26: Lô đã có lịch thủ công chưa có khung thì không mời thêm và không báo thiếu QC")]
    public async Task Legacy_manual_visit_blocks_a_second_invitation()
    {
        var s = await ArrangeAsync(f);
        await using (var db = f.OpenDb())
        {
            db.QcAssignments.Add(new QcAssignment
            {
                AssignmentKind = QcAssignmentKinds.SiteVisit, BatchId = s.Lot.BatchId, TargetType = "Batch", TargetId = s.Lot.BatchId,
                QcUserId = s.Qcs[0], AssignedAt = StockedAt, Status = "Assigned",
            });
            await db.SaveChangesAsync();
        }

        await s.SweepAsync(E.AddHours(1));

        var visit = Assert.Single(await s.VisitsAsync());
        Assert.Null(visit.ResponseStatus);
        Assert.Equal("Assigned", visit.Status);
        Assert.Empty(await s.AlertsAsync());
        Assert.Equal("Unscheduled", Assert.Single(await s.RoundsAsync()).Reason);
    }

    [Fact(DisplayName = "QC26: Lô đã có biên bản hợp lệ thì không đặt lịch nữa")]
    public async Task Valid_report_ends_the_search()
    {
        var s = await ArrangeAsync(f);
        await s.AddReportAsync(E.AddMinutes(30));

        await s.SweepAsync(E.AddHours(1));

        Assert.Single(await s.VisitsAsync());
        Assert.Empty(await s.AlertsAsync());
    }

    [Fact(DisplayName = "QC15, QC16: chạm đúng hạn là quá hạn; hết lượt của khung thì sang khung sau, không gọi lại người đã im lặng")]
    public async Task Silent_qc_is_replaced_and_the_slot_has_a_limit()
    {
        var s = await ArrangeAsync(f, qcs: 5);
        await s.SweepAsync(E.AddHours(-48));
        for (var i = 0; i < 3; i++)
        {
            var due = (await s.ActiveAsync())!.ResponseDueAt!.Value;
            await s.SweepAsync(due);
        }

        var visits = await s.VisitsAsync();
        Assert.Equal(["S10_12", "S10_12", "S10_12", "S14_16"], visits.Select(v => v.ScheduledSlotCode));
        Assert.Equal([1, 2, 3, 1], visits.Select(v => v.AttemptNo!.Value));
        Assert.All(visits.Take(3), v => Assert.Equal(("TimedOut", "Reassigned"), (v.ResponseStatus, v.Status)));
        Assert.Equal(4, visits.Select(v => v.QcUserId).Distinct().Count());
        Assert.Equal("AutoReassign", visits[3].AssignmentSource);
    }

    [Fact(DisplayName = "QC16: hết cửa sổ E + 48 giờ thì dừng tự tìm và chuyển Admin")]
    public async Task Search_window_never_extends()
    {
        var s = await ArrangeAsync(f);

        await s.SweepAsync(E.AddHours(48));

        Assert.Empty(await s.VisitsAsync());
        var round = Assert.Single(await s.RoundsAsync());
        Assert.Equal(("NeedsAdmin", "WindowExpired"), (round.State, round.Reason));
    }

    [Fact(DisplayName = "QC25: Lô đóng hoặc mốc bị dừng thì thu hồi lịch và nhả khung, giữ lịch sử")]
    public async Task Stopped_milestone_cancels_the_future_visit()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var visit = (await s.ActiveAsync())!;
        await s.AcceptAsync(visit.QcRecordId);
        await using (var db = f.OpenDb())
            await db.DisbursementTranches.Where(t => t.BatchId == s.Lot.BatchId && t.MilestoneKind == "MidCycle")
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "Stopped"));

        await s.SweepAsync(E.AddHours(-20));

        var cancelled = Assert.Single(await s.VisitsAsync());
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.False(string.IsNullOrWhiteSpace(cancelled.ChangeReason));
        Assert.Equal("Stopped", Assert.Single(await s.RoundsAsync()).State);
        Assert.Contains(await s.BellAsync(s.Lot.Farmer.UserId), n => EventOf(n) == "cancelled");
        Assert.Contains(await s.MailAsync(visit.QcUserId), n => n.Kind == "VisitCancelled");
    }

    [Fact(DisplayName = "Lô không còn con nào vì thất thoát thì không mời QC đi thăm nữa")]
    public async Task Lot_with_only_lost_crabs_needs_no_visit()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        Assert.NotNull(await s.ActiveAsync());
        await using (var db = f.OpenDb())
            await db.CrabUnits.Where(c => c.BatchId == s.Lot.BatchId).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Lost"));

        await s.SweepAsync(E.AddHours(-47));

        Assert.Null(await s.ActiveAsync());
        Assert.Equal("Stopped", Assert.Single(await s.RoundsAsync()).State);
    }

    [Fact(DisplayName = "QC25: Lô đang thu hoạch chưa từng có lịch thì chuyển Admin, không tự mời")]
    public async Task Harvesting_lot_is_left_to_admin()
    {
        var s = await ArrangeAsync(f);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == s.Lot.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, "Harvesting"));

        await s.SweepAsync(E);

        Assert.Empty(await s.VisitsAsync());
        Assert.Equal(("NeedsAdmin", "Harvesting"), (await s.RoundsAsync()).Select(r => (r.State, r.Reason)).Single());
    }

    [Fact(DisplayName = "QC đã nhận nhưng mất quyền thì bị thu hồi, báo chủ hộ và tìm người khác")]
    public async Task Accepted_qc_who_loses_the_role_is_replaced()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        var first = (await s.ActiveAsync())!;
        await s.AcceptAsync(first.QcRecordId);
        await using (var db = f.OpenDb())
            await db.AppUsers.Where(u => u.UserId == first.QcUserId).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Locked"));

        await s.SweepAsync(E.AddHours(-30));

        var visits = await s.VisitsAsync();
        Assert.Equal("Cancelled", visits[0].Status);
        Assert.Equal(("Assigned", "Pending"), (visits[1].Status, visits[1].ResponseStatus));
        Assert.NotEqual(first.QcUserId, visits[1].QcUserId);
        Assert.Contains(await s.BellAsync(s.Lot.Farmer.UserId), n => EventOf(n) == "cancelled");
    }

    [Fact(DisplayName = "QC18: hết khung chưa có biên bản thì báo Admin một lần, không điều người thứ hai")]
    public async Task Missing_report_after_the_slot_is_flagged_once()
    {
        var s = await ArrangeAsync(f);
        await s.SweepAsync(E.AddHours(-48));
        await s.AcceptAsync((await s.ActiveAsync())!.QcRecordId);

        await s.SweepAsync(E.AddHours(3));
        await s.SweepAsync(E.AddHours(60));

        Assert.Equal("Assigned", Assert.Single(await s.VisitsAsync()).Status);
        Assert.Null(Assert.Single(await s.AlertsAsync("ReportMissing")).ClosedAt);
        Assert.Single(await s.AdminIncidentsAsync());
        Assert.Empty(await s.AlertsAsync());
    }

    [Fact(DisplayName = "Tắt tự phân: không mời ai nhưng Lô vẫn hiện là việc cần Admin")]
    public async Task Switch_off_only_lists_the_lot()
    {
        var s = await ArrangeAsync(f);
        await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 0);
        try
        {
            await s.SweepAsync(E.AddHours(-48));
            Assert.Empty(await s.VisitsAsync());
            Assert.Equal(("NeedsAdmin", "AutoAssignOff"), (await s.RoundsAsync()).Select(r => (r.State, r.Reason)).Single());
            Assert.Empty(await s.AlertsAsync());
        }
        finally { await f.SetParameterAsync("MidCycleVisitAutoAssignEnabled", 1); }

        await s.SweepAsync(E.AddHours(-47));
        Assert.Single(await s.VisitsAsync());
    }
}
