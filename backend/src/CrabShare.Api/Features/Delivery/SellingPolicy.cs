using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Delivery;

public sealed record SellingPermissionSummary(
    bool CanOfftake,
    bool CanWholesale,
    DateTimeOffset? SalesCloseAt,
    string? BlockedReason,
    DateTimeOffset? DiscountEndsAt = null,
    decimal? DiscountPct = null);

/// <summary>Đợt giảm giá sau khi nhà đầu tư chọn giảm giá: [StartsAt, EndsAt), giảm Pct % trên giá đang bán.</summary>
public sealed record DiscountRound(DateTimeOffset StartsAt, DateTimeOffset EndsAt, decimal Pct, int MinCrabs)
{
    public bool IsActive(DateTimeOffset now) => now >= StartsAt && now < EndsAt;
}

/// <summary>
/// Quy tắc quyền bán dùng chung cho Lỗi 1, 4, 5, 6 và 7 (WF-02 / WF-04).
/// Tính từ trạng thái lô, thời điểm mở bán, hạn đóng bán (14 ngày), loại đơn và quyết định có hiệu lực.
/// </summary>
public static class SellingPolicy
{
    public const int DefaultSaleDays = 14;
    public const int DefaultWholesaleMaxReceiveHours = 48;

    /// <summary>
    /// Lô T và Lô A không có nhà đầu tư nên không biểu quyết phần dư: hết số ngày bán vẫn bán tiếp giá gốc trên trang sỉ tới khi hết cua.
    /// </summary>
    public static bool SellsUntilSoldOut(Batch batch) => batch.BatchMode is "T" or "A";

    public static DateTimeOffset? SalesCloseAt(Batch batch)
    {
        if (batch.SellingStartedAt is not { } started) return null;
        var days = batch.SaleDays is > 0 ? batch.SaleDays.Value : DefaultSaleDays;
        return started.AddDays(days);
    }

    public static bool IsOfftakeOpen(Batch batch, DateTimeOffset now)
        => batch.BatchMode == "P"
           && batch.Status == "Funding"
           && batch.CapitalClosedAt == null
           && batch.FundingOpenAt <= now
           && batch.FundingDeadline > now;

    /// <summary>
    /// Khoảng mở bán sỉ nửa mở: [SellingStartedAt, SalesCloseAt), cộng thêm đợt giảm giá nếu nhà đầu tư đã chọn giảm giá.
    /// Mọi cua chỉ bán qua web, kể cả Lô có bên thu mua cuối Lô. Lô T và Lô A không đóng theo hạn bán.
    /// </summary>
    public static bool IsWholesaleOpen(Batch batch, DateTimeOffset now, DiscountRound? discount = null)
        => batch.Status == "Liquidating" ? batch.BatchMode == "P" && discount?.IsActive(now) == true
           : batch.Status == "Selling"
           && batch.BatchMode != "X"
           && batch.SellingStartedAt is { } started
           && now >= started
           && (SellsUntilSoldOut(batch) || SalesCloseAt(batch) is not { } close || now < close || discount?.IsActive(now) == true);

    /// <summary>Hạn chót của đơn đang đặt: hết đợt giảm giá nếu đang trong đợt, không thì hạn bán gốc. Lô T và Lô A không có hạn chót.</summary>
    public static DateTimeOffset? OrderDeadline(Batch batch, DateTimeOffset now, DiscountRound? discount)
        => SellsUntilSoldOut(batch) ? null : discount?.IsActive(now) == true ? discount.EndsAt : SalesCloseAt(batch);

    public static bool IsSalesWindowExpired(Batch batch, DateTimeOffset now)
        => batch.Status == "Selling"
           && !SellsUntilSoldOut(batch)
           && SalesCloseAt(batch) is { } close
           && now >= close;

    public static DateTimeOffset MaxWholesaleReceiveAt(SalesOrder order, int maxReceiveHours = DefaultWholesaleMaxReceiveHours)
        => order.PlacedAt.AddHours(maxReceiveHours);

    public static DateTimeOffset MaxWholesaleReceiveAtFrom(DateTimeOffset placedAt, int maxReceiveHours = DefaultWholesaleMaxReceiveHours)
        => placedAt.AddHours(maxReceiveHours);

    public static bool IsWholesaleOrder(SalesOrder order)
        => order.OrderType == "PreOrder" && string.Equals(order.SaleReason, Wholesale.SaleReason, StringComparison.Ordinal);

    public static SellingPermissionSummary Describe(Batch batch, DateTimeOffset now, DiscountRound? discount = null)
    {
        var closeAt = SellsUntilSoldOut(batch) ? null : SalesCloseAt(batch);
        var canOfftake = IsOfftakeOpen(batch, now);
        var canWholesale = IsWholesaleOpen(batch, now, discount);
        var inDiscount = discount?.IsActive(now) == true;

        string? blocked = null;
        if (!canOfftake && !canWholesale)
        {
            blocked = batch.Status switch
            {
                "Sourcing" or "InProduction" or "Harvesting" => "Lô chưa hoàn tất kiểm phẩm cuối cùng nên chưa mở bán.",
                "Selling" when closeAt is { } c && now >= c => "Đã hết hạn bán trên web; cua còn lại theo kết quả biểu quyết của nhà đầu tư.",
                "Liquidating" => "Lô đang thanh lý sớm: chờ kiểm phẩm xong mới bán giảm giá trên trang sỉ, hết đợt thì chia cua cho nhà đầu tư.",
                _ => "Lô hiện không trong giai đoạn mở bán.",
            };
        }

        return new SellingPermissionSummary(canOfftake, canWholesale, closeAt, blocked,
            inDiscount ? discount!.EndsAt : null, inDiscount ? discount!.Pct : null);
    }
}
