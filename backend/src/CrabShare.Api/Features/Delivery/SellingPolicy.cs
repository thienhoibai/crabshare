using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Delivery;

public sealed record SellingPermissionSummary(
    bool CanOfftake,
    bool CanWholesale,
    bool CanDirectOffPlatformSale,
    DateTimeOffset? SalesCloseAt,
    string? BlockedReason);

/// <summary>
/// Quy tắc quyền bán dùng chung cho Lỗi 1, 4, 5, 6 và 7 (WF-02 / WF-04).
/// Tính từ trạng thái lô, thời điểm mở bán, hạn đóng bán (14 ngày), loại đơn và quyết định có hiệu lực.
/// </summary>
public static class SellingPolicy
{
    public const int DefaultSaleDays = 14;
    public const int DefaultWholesaleMaxReceiveHours = 48;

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

    /// <summary>Khoảng mở bán sỉ nửa mở: [SellingStartedAt, SalesCloseAt).</summary>
    public static bool IsWholesaleOpen(Batch batch, DateTimeOffset now)
        => batch.Status == "Selling"
           && batch.BatchMode != "X"
           && batch.OfftakeBuyerPartyId == null
           && batch.SellingStartedAt is { } started
           && now >= started
           && (SalesCloseAt(batch) is not { } close || now < close);

    public static bool IsSalesWindowExpired(Batch batch, DateTimeOffset now)
        => batch.Status == "Selling"
           && SalesCloseAt(batch) is { } close
           && now >= close;

    public static DateTimeOffset MaxWholesaleReceiveAt(SalesOrder order, int maxReceiveHours = DefaultWholesaleMaxReceiveHours)
        => order.PlacedAt.AddHours(maxReceiveHours);

    public static DateTimeOffset MaxWholesaleReceiveAtFrom(DateTimeOffset placedAt, int maxReceiveHours = DefaultWholesaleMaxReceiveHours)
        => placedAt.AddHours(maxReceiveHours);

    public static bool IsWholesaleOrder(SalesOrder order)
        => order.OrderType == "PreOrder" && string.Equals(order.SaleReason, Wholesale.SaleReason, StringComparison.Ordinal);

    public static SellingPermissionSummary Describe(
        Batch batch,
        DateTimeOffset now,
        bool hasPassedSurplusVote,
        bool hasPassedLiquidationVote)
    {
        var closeAt = SalesCloseAt(batch);
        var canOfftake = IsOfftakeOpen(batch, now);
        var canWholesale = IsWholesaleOpen(batch, now);
        var canDirect = batch.Status == "Liquidating" && hasPassedLiquidationVote
                        || (batch.BatchMode == "P" && IsSalesWindowExpired(batch, now) && hasPassedSurplusVote)
                        || (batch.BatchMode != "P" && IsSalesWindowExpired(batch, now));

        string? blocked = null;
        if (!canOfftake && !canWholesale && !canDirect)
        {
            blocked = batch.Status switch
            {
                "Sourcing" or "InProduction" or "Harvesting" => "Lô chưa hoàn tất kiểm phẩm cuối cùng nên chưa mở bán.",
                "Selling" when closeAt is { } c && now >= c && batch.BatchMode == "P" =>
                    "Đã hết thời hạn bán sỉ; cần biểu quyết bán phần dư hoặc hồ sơ Admin xử lý.",
                "Liquidating" => "Lô đang thanh lý sớm; chỉ bán ngoài sau khi kiểm kê, QC xong và có quyết định hiệu lực.",
                _ => "Lô hiện không trong giai đoạn mở bán.",
            };
        }

        return new SellingPermissionSummary(canOfftake, canWholesale, canDirect, closeAt, blocked);
    }
}
