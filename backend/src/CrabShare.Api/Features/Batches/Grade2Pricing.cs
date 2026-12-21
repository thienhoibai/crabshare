using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Batches;

/// <summary>Giá cua loại 2 (Chưa đạt) = giá cua Đạt cùng khoảng cân trừ tỷ lệ giảm của Lô.</summary>
public static class Grade2Pricing
{
    public const decimal FallbackMinPct = 10m, FallbackMaxPct = 20m, FallbackDefaultPct = 15m;

    /// <summary>Tỷ lệ của Lô; Lô cũ chưa có thì lấy mức mặc định lúc Lô mở gọi vốn.</summary>
    public static async Task<decimal> DiscountOfAsync(Batch batch, PlatformParameters parameters, CancellationToken ct)
        => batch.Grade2DiscountPct
           ?? await parameters.GetOrDefaultAsync(ParamKeys.Grade2DiscountDefaultPct, FallbackDefaultPct, batch.FundingOpenAt ?? batch.ApprovedAt, ct);

    public static async Task EnsureInRangeAsync(decimal pct, PlatformParameters parameters, DateTimeOffset? at, CancellationToken ct)
    {
        var min = await parameters.GetOrDefaultAsync(ParamKeys.Grade2DiscountMinPct, FallbackMinPct, at, ct);
        var max = await parameters.GetOrDefaultAsync(ParamKeys.Grade2DiscountMaxPct, FallbackMaxPct, at, ct);
        if (pct < min || pct > max)
            throw new BusinessRuleException("batch.grade2_discount_out_of_range", $"Mức giảm giá cua loại 2 phải từ {min:0.##}% đến {max:0.##}%.");
    }

    /// <summary>
    /// Giá 1 kg của con cua dưới chuẩn. Cua ngoài quy cách mà Đạt thì theo giá chào ngoài quy cách, không giảm.
    /// Lô không chào giá khoảng cân đó thì lấy khoảng nhỏ hơn gần nhất có giá, không có nữa thì lấy khoảng nhỏ nhất.
    /// </summary>
    public static long? PricePerKg(string? size, string? grade, IReadOnlyCollection<(string Size, decimal Price)> offers, decimal discountPct)
    {
        decimal? pass = null;
        if (size == GradeLabels.Out)
        {
            var outOffers = offers.Where(o => o.Size == GradeLabels.Out).ToList();
            if (outOffers.Count > 0) pass = outOffers.Min(o => o.Price);
        }
        else
        {
            var rank = GradeLabels.SizeRank(size);
            var sized = offers.Where(o => o.Size != GradeLabels.Out).OrderBy(o => GradeLabels.SizeRank(o.Size)).ThenBy(o => o.Price).ToList();
            var near = sized.Where(o => GradeLabels.SizeRank(o.Size) <= rank).ToList();
            if (near.Count > 0)
            {
                var best = GradeLabels.SizeRank(near[^1].Size);
                pass = near.First(o => GradeLabels.SizeRank(o.Size) == best).Price;
            }
            else if (sized.Count > 0) pass = sized[0].Price;
        }
        if (pass is not { } price) return null;
        return (long)decimal.Round(grade == GradeLabels.Below ? price * (100m - discountPct) / 100m : price, 0, MidpointRounding.AwayFromZero);
    }
}
