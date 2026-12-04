using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Devices;

namespace CrabShare.Api.Tests.Br15;

public class RailCameraScheduleTests
{
    private static DateTimeOffset Vn(int year, int month, int day, int hour, int minute, int second = 0)
        => new(year, month, day, hour, minute, second, TimeSpan.FromHours(7));

    [Fact]
    public void NormalizeTimes_trims_sorts_deduplicates_and_validates()
    {
        Assert.Equal(["07:00", "12:30", "19:00"], RailCameraSchedule.NormalizeTimes([" 19:00 ", "07:00", "12:30", "07:00", ""]));
        Assert.Empty(RailCameraSchedule.NormalizeTimes(null));

        Assert.Throws<BusinessRuleException>(() => RailCameraSchedule.NormalizeTimes(["25:00"]));
        Assert.Throws<BusinessRuleException>(() => RailCameraSchedule.NormalizeTimes(["7:00"]));
        Assert.Throws<BusinessRuleException>(() => RailCameraSchedule.NormalizeTimes(["01:00", "02:00", "03:00", "04:00", "05:00", "06:00", "07:00"]));
    }

    [Fact]
    public void FindDueSlot_respects_vietnam_timezone_trigger_window_and_last_triggered()
    {
        const string slots = "07:00,19:00,23:55";

        // Trước giờ hẹn thì chưa chạy
        Assert.Null(RailCameraSchedule.FindDueSlot(slots, Vn(2026, 12, 4, 6, 59, 59), null));

        // Trong cửa sổ 15 phút (07:00 -> 07:14:59) thì trả đúng slot
        var due = RailCameraSchedule.FindDueSlot(slots, Vn(2026, 12, 4, 7, 1), null);
        Assert.NotNull(due);
        Assert.Equal("07:00", due!.Label);
        Assert.Equal(Vn(2026, 12, 4, 7, 0), due.SlotAt);

        // Đã kích hoạt sau hoặc đúng giờ hẹn rồi thì không bắn lại
        Assert.Null(RailCameraSchedule.FindDueSlot(slots, Vn(2026, 12, 4, 7, 2), Vn(2026, 12, 4, 7, 0, 30)));

        // Quá cửa sổ 15 phút thì bỏ qua không bắn bù
        Assert.Null(RailCameraSchedule.FindDueSlot(slots, Vn(2026, 12, 4, 7, 15, 0), null));

        // Qua nửa đêm theo giờ Việt Nam (23:55 hôm trước kiểm lúc 00:05 hôm sau vẫn trong 15 phút)
        var midnightWrap = RailCameraSchedule.FindDueSlot(slots, Vn(2026, 12, 5, 0, 5), Vn(2026, 12, 4, 19, 1));
        Assert.NotNull(midnightWrap);
        Assert.Equal("23:55", midnightWrap!.Label);
        Assert.Equal(Vn(2026, 12, 4, 23, 55), midnightWrap.SlotAt);
    }
}
