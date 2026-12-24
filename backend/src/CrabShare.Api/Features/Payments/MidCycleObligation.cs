using CrabShare.Api.Features.Grading;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// Quyết định 2A: thu hoạch, phân hạng và bán không chờ mốc giữa vụ, nhưng quyết toán thì chờ. Một chỗ duy nhất trả lời
/// "mốc giữa vụ của Lô đã xử lý xong chưa" cho bộ quét chuyển trạng thái, màn điều kiện, tính, công bố và duyệt quyết toán.
/// </summary>
public static class MidCycleObligation
{
    /// <param name="Reason">Đang vướng gì và ai làm tiếp.</param>
    public sealed record Result(bool Applies, string? Reason);

    private static readonly Result NotApplicable = new(false, null);
    private static readonly Result Done = new(true, null);

    public static async Task<Result> CheckAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        if (batch is not { BatchMode: "P", HasHolding: true }) return NotApplicable;
        var milestones = await db.DisbursementTranches.AsNoTracking().Where(t => t.BatchId == batch.BatchId && t.MilestoneKind != null).ToListAsync(ct);
        var midCycle = milestones.Where(t => t.MilestoneKind == "MidCycle").ToList();
        if (midCycle.Count == 0)
            return milestones.Count > 0 && batch.IsCreditA1()
                ? new(true, "Lô thiếu kế hoạch mốc giữa vụ: Admin đối soát lịch giải ngân trước khi quyết toán.")
                : NotApplicable;

        var ids = midCycle.Select(t => (long?)t.PaymentRecordId).ToList();
        var instructions = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.InstructionType == "Disbursement" && ids.Contains(i.TrancheId))
            .Select(i => new { i.TrancheId, i.Status, i.Amount, i.BatchAccountId }).ToListAsync(ct);
        var accountId = await db.BatchAccounts.AsNoTracking().Where(a => a.BatchId == batch.BatchId).Select(a => (long?)a.BatchRecordId).SingleOrDefaultAsync(ct);
        // Thanh lý sớm hoặc đóng vì hết cua dừng các mốc chưa chi (BR-210): đó là quyết định cuối. Hết cua xét theo từng con chứ không
        // theo trạng thái Lô: Lô đóng vì cua bị loại hết hoặc mất hết vẫn phải quyết toán được sau khi đã sang chờ quyết toán.
        var crabStatuses = await db.CrabUnits.AsNoTracking().Where(c => c.BatchId == batch.BatchId).Select(c => c.InventoryStatus).Distinct().ToListAsync(ct);
        var noStock = crabStatuses.Count > 0 && crabStatuses.All(s => s is "Dead" or "Destroyed" or "Returned" or "Lost");
        var stoppedLot = noStock || batch.LiquidationStartedAt is not null || batch.Status is "Liquidating" or NoStockClosure.Status;

        foreach (var tranche in midCycle)
        {
            var own = instructions.Where(i => i.TrancheId == tranche.PaymentRecordId).ToList();
            // Lệnh còn có thể thành công thì chưa biết tiền đi đâu, kể cả khi mốc đã dừng.
            if (own.Any(i => i.Status is "Created" or "Sent" or "Disputed"))
                return new(true, $"Lệnh chi mốc giữa vụ (đợt {tranche.TrancheNo}) chưa được xác nhận: Admin đối soát với ngân hàng.");
            if (tranche.Status == "Stopped" || stoppedLot) continue;
            if (tranche.Status == "Released" && own.Any(i => i.Status == "Succeeded" && i.Amount == tranche.PlannedAmount && i.BatchAccountId == accountId))
                continue;
            return new(true, tranche.Status switch
            {
                "Planned" => $"Hộ nuôi chưa xin giải ngân mốc giữa vụ (đợt {tranche.TrancheNo}).",
                "Requested" => $"Mốc giữa vụ (đợt {tranche.TrancheNo}) đang chờ Admin duyệt.",
                "NeedsExplanation" => $"Mốc giữa vụ (đợt {tranche.TrancheNo}) đang chờ hộ nuôi giải trình.",
                "Blocked" => $"Mốc giữa vụ (đợt {tranche.TrancheNo}) đã dừng chi và chờ Admin đối soát khoản tiền.",
                _ => $"Lệnh chi mốc giữa vụ (đợt {tranche.TrancheNo}) không thành công hoặc không khớp: Admin đối soát.",
            });
        }
        return Done;
    }
}
