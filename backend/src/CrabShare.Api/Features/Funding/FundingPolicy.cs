namespace CrabShare.Api.Features.Funding;

/// <summary>Quy tắc của Lô gọi vốn có funding_policy_version: giới hạn số người góp, trần mỗi người, ký hợp đồng trước trả tiền sau.
/// Lô để trống cột này chạy theo quy tắc cũ.</summary>
public static class FundingPolicy
{
    public const int Version = 1;
    public const int OperatorSignHours = 24;
    public const int OperatorRemindHours = 12;
    public const int MaxAbandonedHolds = 2;
    public const int AbandonedHoldWaitHours = 24;
    public const int ShortHoldMinutes = 5;

    /// <summary>Mức góp thấp nhất và cao nhất của một người (đồng). Thấp nhất đủ để không quá <paramref name="maxInvestors"/> người lấp đầy vốn mục tiêu;
    /// cao nhất không quá <paramref name="maxPct"/>% vốn mục tiêu và không quá nửa vốn tối thiểu mở Lô. Max &lt; Min: Lô không chia được.</summary>
    public static (long Min, long Max) Limits(long target, long minViable, long minParam, int maxInvestors, decimal maxPct)
    {
        var min = Math.Max(minParam, (target + maxInvestors - 1) / maxInvestors);
        var max = Math.Min((long)decimal.Round(target * maxPct / 100m, 0, MidpointRounding.AwayFromZero), minViable / 2);
        return (min, max);
    }
}
