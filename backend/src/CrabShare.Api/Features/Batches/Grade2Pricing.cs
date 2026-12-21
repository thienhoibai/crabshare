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

    /// <summary>Dòng chào giá dùng để tính cho một khoảng cân; null khi Lô không bán khoảng cân đó.</summary>
    public static T? OfferFor<T>(string? size, IEnumerable<T> offers, Func<T, string> sizeOf, Func<T, decimal> priceOf) where T : class
    {
        var byPrice = offers.OrderBy(priceOf).ToList();
        if (size == GradeLabels.Out) return byPrice.Where(o => sizeOf(o) == GradeLabels.Out).FirstOrDefault();
        var sized = byPrice.Where(o => sizeOf(o) != GradeLabels.Out).OrderBy(o => GradeLabels.SizeRank(sizeOf(o))).ToList();
        var rank = GradeLabels.SizeRank(size);
        var near = sized.Where(o => GradeLabels.SizeRank(sizeOf(o)) <= rank).ToList();
        if (near.Count == 0) return sized.FirstOrDefault();
        var best = GradeLabels.SizeRank(sizeOf(near[^1]));
        return near.First(o => GradeLabels.SizeRank(sizeOf(o)) == best);
    }

    /// <summary>
    /// Giá 1 kg của con cua dưới chuẩn. Cua ngoài quy cách mà Đạt thì theo giá chào ngoài quy cách, không giảm.
    /// Lô không chào giá khoảng cân đó thì lấy khoảng nhỏ hơn gần nhất có giá, không có nữa thì lấy khoảng nhỏ nhất.
    /// </summary>
    public static long? PricePerKg(string? size, string? grade, IReadOnlyCollection<(string Size, decimal Price)> offers, decimal discountPct)
    {
        var pass = OfferFor(size, offers.Select(o => Tuple.Create(o.Size, o.Price)), o => o.Item1, o => o.Item2);
        if (pass is not { } offer) return null;
        var price = offer.Item2;
        return (long)decimal.Round(grade == GradeLabels.Below ? price * (100m - discountPct) / 100m : price, 0, MidpointRounding.AwayFromZero);
    }
}
