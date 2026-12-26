namespace CrabShare.Api.Features.Funding;

/// <summary>Quy tắc của Lô gọi vốn có funding_policy_version: giới hạn số người góp, trần mỗi người, ký hợp đồng trước trả tiền sau.
/// Lô để trống cột này chạy theo quy tắc cũ.</summary>
public static class FundingPolicy
{
    public const int Version = 1;
    public const int OperatorSignHours = 24;

    public const int MaxAbandonedHolds = 2;
    public const int AbandonedHoldWaitHours = 24;
    public const int ShortHoldMinutes = 5;

    /// <summary>Hạn người nuôi ký sau khi tiền của nhà đầu tư về; hạn gọi vốn tới trước thì lấy hạn gọi vốn.</summary>
    public static DateTimeOffset OperatorSignDueAt(DateTimeOffset paidAt, DateTimeOffset? fundingDeadline)
    {
        var due = paidAt.AddHours(OperatorSignHours);
        return fundingDeadline < due ? fundingDeadline.Value : due;
    }

    /// <summary>Lúc nhắc người nuôi ký: giữa khoảng từ khi tiền về tới hạn ký, để cửa sổ ngắn (Lô sắp hết hạn gọi vốn) vẫn được nhắc.</summary>
    public static DateTimeOffset OperatorRemindAt(DateTimeOffset paidAt, DateTimeOffset dueAt) => paidAt + (dueAt - paidAt) / 2;

    /// <summary>Mức góp thấp nhất và cao nhất của một người (đồng). Thấp nhất đủ để không quá <paramref name="maxInvestors"/> người lấp đầy vốn mục tiêu;
    /// cao nhất không quá <paramref name="maxPct"/>% vốn mục tiêu và không quá nửa vốn tối thiểu mở Lô. Max &lt; Min: Lô không chia được.</summary>
    public static (long Min, long Max) Limits(long target, long minViable, long minParam, int maxInvestors, decimal maxPct)
    {
        var min = Math.Max(minParam, (target + maxInvestors - 1) / maxInvestors);
        var max = Math.Min((long)decimal.Round(target * maxPct / 100m, 0, MidpointRounding.AwayFromZero), minViable / 2);
        return (min, max);
    }

    /// <summary>Khoảng tiền một người còn góp được ở Lô ngay lúc này. <paramref name="reserved"/> là phần đang giữ chỗ của mọi người,
    /// <paramref name="mine"/> là phần đã xác nhận và đang giữ chỗ của chính người đó.</summary>
    public static FundingRoom Room(long target, long min, long max, long confirmed, long reserved, long mine)
    {
        var left = target - confirmed;
        if (left <= 0) return new(0, 0, "Full");
        // Phần lẻ cuối xét theo vốn đã xác nhận, không trừ tiền đang giữ chỗ: khoản giữ chỗ hết hạn sau đó không được mở thêm chỗ thứ 11.
        var floor = Math.Min(min, left);
        var own = max - mine;
        if (own < floor) return new(0, 0, "InvestorLimit");
        var free = left - reserved;
        if (free < floor) return new(0, 0, "WaitingForHolds");
        return new(floor, left < min ? left : Math.Min(own, free), null);
    }
}

/// <param name="Block">null: góp được từ Min tới Max. Ngược lại Min = Max = 0, lý do là <c>WaitingForHolds</c>, <c>InvestorLimit</c> hoặc <c>Full</c>.
/// Khi mọi khoản giữ chỗ đều đã trả tiền thì FundingService đổi <c>WaitingForHolds</c> thành <c>WaitingForSignatures</c>.</param>
public sealed record FundingRoom(long Min, long Max, string? Block);
