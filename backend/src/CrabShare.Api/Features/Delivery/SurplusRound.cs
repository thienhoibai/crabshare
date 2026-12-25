using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>
/// Cua còn lại lúc hết hạn bán (chỉ bán qua web). Nhà đầu tư biểu quyết 2 ngày cuối hạn bán:
/// đồng ý (Yes) = giảm giá, bán thêm một đợt trên trang sỉ; không đồng ý (No) = dừng bán, chia cua cho nhà đầu tư.
/// Hoà hoặc không ai bỏ phiếu thì giảm giá; qua hạn bán mà chưa có kết quả cũng giảm giá. Mỗi Lô tối đa một đợt giảm giá.
/// </summary>
public static class SurplusRound
{
    public const string DecisionKind = "SurplusSale";
    public const string DiscountChoice = "Yes";
    public const string DistributeChoice = "No";

    /// <summary>
    /// Đợt giảm giá của Lô nếu nhà đầu tư đã chọn giảm giá (không cần đang diễn ra). Bắt đầu ở hạn bán gốc; nếu kết quả có sau hạn bán
    /// (Lô qua hạn mà chưa có kết quả nên áp dụng mặc định) thì bắt đầu từ lúc có kết quả, đủ số ngày.
    /// </summary>
    public static async Task<DiscountRound?> DiscountAsync(AppDbContext db, PlatformParameters parameters, Batch batch, CancellationToken ct)
    {
        if (batch.Status == "Liquidating") return await LiquidationRoundAsync(db, parameters, batch, ct);
        if (SellingPolicy.SalesCloseAt(batch) is not { } close) return null;
        var decided = await db.CollectiveDecisions.Where(d => d.BatchId == batch.BatchId && d.DecisionKind == DecisionKind && d.Status == "Passed")
            .Select(d => new { d.DecidedAt }).FirstOrDefaultAsync(ct);
        if (decided is null) return null;
        var start = decided.DecidedAt is { } at && at > close ? at : close;
        var days = await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountDays, 7, start, ct);
        var pct = await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountPct, 20, start, ct);
        var min = (int)await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountMinCrabs, 20, start, ct);
        return new DiscountRound(start, start.AddDays((double)days), pct, min);
    }

    /// <summary>
    /// Lô thanh lý sớm: bán giảm giá trên trang sỉ như đợt giảm giá cua còn lại, cùng tỷ lệ, số ngày và số con tối thiểu.
    /// Bắt đầu khi QC thanh lý xong (khoá danh sách cua) và quyết định thanh lý đã có hiệu lực; không có biểu quyết thứ hai.
    /// Hết đợt còn cua thì chia cho nhà đầu tư.
    /// </summary>
    private static async Task<DiscountRound?> LiquidationRoundAsync(AppDbContext db, PlatformParameters parameters, Batch batch, CancellationToken ct)
    {
        if (batch.LiquidationDecisionId is not { } id) return null;
        var decision = await db.CollectiveDecisions.Where(d => d.BatchRecordId == id && d.Status == "Passed")
            .Select(d => new { d.DecidedAt, d.ScopeLockedAt }).FirstOrDefaultAsync(ct);
        if (decision?.ScopeLockedAt is not { } locked) return null;
        var start = decision.DecidedAt is { } at && at > locked ? at : locked;
        var days = await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountDays, 7, start, ct);
        var pct = await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountPct, 20, start, ct);
        var min = (int)await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountMinCrabs, 20, start, ct);
        return new DiscountRound(start, start.AddDays((double)days), pct, min);
    }

    /// <summary>Giá sau giảm, làm tròn như tiền bán hàng; giá loại 2 giảm trên giá loại 2, chỉ giảm một lần.</summary>
    public static long DiscountedPrice(long pricePerKg, decimal pct) => (long)SalesLedger.Money(pricePerKg * (100m - pct) / 100m);

    /// <summary>
    /// Cua còn lại của Lô: còn trong tồn (kể cả cua khách trả về), đã duyệt hạng có cân, an toàn thực phẩm và chưa ai giữ.
    /// Trang sỉ, biểu quyết và chia cua cùng đếm tập này.
    /// </summary>
    public static IQueryable<CrabUnit> LeftoverCrabs(AppDbContext db, long batchId)
        => db.CrabUnits.Where(c => c.BatchId == batchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")
            && db.GradeDecisions.Any(d => d.CrabUnitId == c.CrabUnitId && d.IsCurrent && d.Status == "Approved" && d.FoodSafety == "Pass"
                && d.WeightG > 0 && d.FinalSize != null && d.FinalGrade != null)
            && !db.InventoryAllocations.Any(a => a.CrabUnitId == c.CrabUnitId && a.ReleasedAt == null));


    /// <summary>
    /// Cua còn lại ít hơn một đơn tối thiểu: không ai đặt mua được nữa nên Lô không biểu quyết, không giảm giá,
    /// hết hạn bán thì chia thẳng cho nhà đầu tư.
    /// </summary>
    public static async Task<bool> TooFewToSellAsync(AppDbContext db, PlatformParameters parameters, long batchId, DateTimeOffset now, CancellationToken ct)
    {
        var left = await LeftoverCrabs(db, batchId).CountAsync(ct);
        return left > 0 && left < await parameters.GetIntAsync(ParamKeys.MinOrderCrabs, now, ct);
    }

    /// <summary>Khách để quá hạn cọc (hết giờ giữ đơn mà chưa cọc) ở Lô này bao nhiêu đơn.</summary>
    public static Task<int> OverdueDepositsAsync(AppDbContext db, long batchId, long userId, CancellationToken ct)
        => db.SalesOrders.CountAsync(o => o.BatchId == batchId && o.CustomerId == userId && o.OrderType == "PreOrder"
            && o.Status == PreorderStatus.Cancelled && o.DepositedAt == null && o.HoldExpiresAt != null && o.CancelledAt >= o.HoldExpiresAt, ct);
}
