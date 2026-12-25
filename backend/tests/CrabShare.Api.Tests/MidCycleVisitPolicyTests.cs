using CrabShare.Api.Features.Quality;

namespace CrabShare.Api.Tests;

/// <summary>Cách tính mốc thăm trại giữa vụ và khung giờ tự phân (giờ Việt Nam).</summary>
public sealed class MidCycleVisitPolicyTests
{
    private static readonly QcSlaSettings Sla = new(120, 60, 30, 15, 3, 6, 18, false);

    private static DateTimeOffset At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(7));

    private static string Key(VisitSlot s) => $"{s.Date.Day}:{s.Code}";

    [Fact]
    public void Eligible_time_is_half_the_cycle_and_keeps_the_odd_half_day()
    {
        Assert.Equal(At(16, 9), MidCycleVisitPolicy.EligibleAt(At(1, 9), 30, null));
        Assert.Equal(At(16, 20), MidCycleVisitPolicy.EligibleAt(At(1, 8), 31, null));
    }

    [Fact]
    public void Eligible_time_waits_for_a_later_receipt_milestone_payout()
    {
        Assert.Equal(At(17, 15), MidCycleVisitPolicy.EligibleAt(At(1, 9), 30, At(17, 15)));
        Assert.Equal(At(16, 9), MidCycleVisitPolicy.EligibleAt(At(1, 9), 30, At(10, 15)));
    }

    [Fact]
    public void Auto_slots_start_after_eligibility_and_end_within_48_hours()
    {
        var slots = MidCycleVisitPolicy.AutoSlots(At(16, 9), At(14, 9), Sla);

        Assert.Equal(
            ["16:S10_12", "16:S14_16", "16:S16_18", "17:S06_08", "17:S08_10", "17:S10_12", "17:S14_16", "17:S16_18", "18:S06_08"],
            slots.Select(Key));
        Assert.Equal(At(14, 11), slots[0].ResponseDueAt);
        Assert.Equal(At(16, 10), slots[0].Start);
        Assert.Equal(At(16, 12), slots[0].End);
        Assert.False(slots[0].Urgent);
    }

    [Fact]
    public void A_slot_ending_exactly_48_hours_after_eligibility_is_allowed()
    {
        var slots = MidCycleVisitPolicy.AutoSlots(At(16, 8), At(14, 8), Sla);

        Assert.Equal("16:S08_10", Key(slots[0]));
        Assert.Equal("18:S06_08", Key(slots[^1]));
    }

    [Fact]
    public void A_late_payout_moves_the_window_and_drops_slots_too_close_to_answer()
    {
        var slots = MidCycleVisitPolicy.AutoSlots(At(17, 15), At(17, 15), Sla);

        Assert.Equal("18:S06_08", Key(slots[0]));
        Assert.Equal("19:S10_12", Key(slots[^1]));
    }

    [Fact]
    public void A_slot_the_inspector_cannot_answer_in_working_hours_is_skipped()
    {
        // 23:00 hỏi cho khung 06:00 hôm sau: đủ 7 giờ đồng hồ nhưng không còn giờ làm việc để trả lời.
        var slots = MidCycleVisitPolicy.AutoSlots(At(16, 9), At(16, 23), Sla);

        Assert.Equal("17:S08_10", Key(slots[0]));
    }

    [Fact]
    public void No_auto_slot_remains_after_the_window()
        => Assert.Empty(MidCycleVisitPolicy.AutoSlots(At(16, 9), At(18, 9), Sla));

    [Fact]
    public void Admin_may_book_late_or_urgently_but_never_before_eligibility_or_in_the_past()
    {
        var late = MidCycleVisitPolicy.ManualSlot(new DateOnly(2026, 12, 25), "S08_10", At(16, 9), At(19, 9), Sla);
        Assert.NotNull(late);
        Assert.False(late.Urgent);

        var urgent = MidCycleVisitPolicy.ManualSlot(new DateOnly(2026, 12, 19), "S10_12", At(16, 9), At(19, 9), Sla);
        Assert.NotNull(urgent);
        Assert.True(urgent.Urgent);
        Assert.Equal(At(19, 9, 15), urgent.ResponseDueAt);

        Assert.Null(MidCycleVisitPolicy.ManualSlot(new DateOnly(2026, 12, 16), "S08_10", At(16, 9), At(14, 9), Sla));
        Assert.Null(MidCycleVisitPolicy.ManualSlot(new DateOnly(2026, 12, 19), "S08_10", At(16, 9), At(19, 9), Sla));
        Assert.Null(MidCycleVisitPolicy.ManualSlot(new DateOnly(2026, 12, 25), "S12_14", At(16, 9), At(19, 9), Sla));
    }
}
