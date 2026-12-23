using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

/// <summary>
/// Một cửa cho mọi đường giải ngân và thu hoạch thương phẩm (WF3): đang biểu quyết thanh lý sớm, hoặc Lô đã xuống mốc tỷ lệ sống mà
/// phiếu chưa mở được, thì tạm dừng. Tính từ dữ liệu mới nhất trong giao dịch đang chạy; hoàn cọc, hoàn vốn và việc chăm sóc không qua cửa này.
/// </summary>
public static class LiquidationHold
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);

    /// <summary>Lý do đang tạm dừng; null là không vướng.</summary>
    public static async Task<string?> CheckAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        var open = await db.CollectiveDecisions.AsNoTracking()
            .Where(d => d.BatchId == batch.BatchId && d.DecisionKind == "EarlyLiquidation" && d.Status == "Open")
            .Select(d => new { d.DecisionNo, d.ClosesAt }).FirstOrDefaultAsync(ct);
        if (open is not null)
            return $"Đang biểu quyết thanh lý sớm ({open.DecisionNo}, hạn {open.ClosesAt.ToOffset(Vietnam):HH:mm dd/MM/yyyy}); tạm dừng tới khi có kết quả.";
        // Chết hết theo số liệu mà chưa đóng được (nhận cua chưa chốt, còn con chưa đối soát): không chi thêm.
        if (batch is { SurvivalPolicyVersion: not null, StockDepletedAt: null, SurvivalBaseCount: { } baseCount }
            && batch.Status is "InProduction" or "Harvesting"
            && await MortalityVoteService.DeadCountAsync(db, batch.BatchId, ct) >= baseCount)
            return "Lô không còn cua sống theo số liệu nhưng chưa đối soát xong; tạm dừng.";
        return await MortalityVoteService.PendingMarkAsync(db, batch, ct) is { } mark
            ? $"Lô đã xuống mốc tỷ lệ sống {mark}% nhưng biểu quyết chưa mở được; tạm dừng chờ Quản trị viên xử lý."
            : null;
    }
}
