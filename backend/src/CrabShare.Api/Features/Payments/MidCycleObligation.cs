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

    /// <summary>
    /// Lô đã dừng nuôi: thanh lý sớm hoặc chết hết cua dừng mọi mốc chưa chi (BR-210). Lô hết cua vì bị loại hoặc mất ở đầu ra thì không:
    /// kỳ giữa vụ đã nuôi thật nên mốc này vẫn phải có kết luận.
    /// </summary>
    public static bool FarmStopped(Batch batch)
        => batch.StockDepletedAt is not null || batch.LiquidationStartedAt is not null || batch.Status == "Liquidating";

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
        var farmStopped = FarmStopped(batch);

        foreach (var tranche in midCycle)
        {
            var own = instructions.Where(i => i.TrancheId == tranche.PaymentRecordId).ToList();
            // Lệnh còn có thể thành công thì chưa biết tiền đi đâu, kể cả khi mốc đã dừng.
            if (own.Any(i => i.Status is "Created" or "Sent" or "Disputed"))
                return new(true, $"Lệnh chi mốc giữa vụ (đợt {tranche.TrancheNo}) chưa được xác nhận: Admin đối soát với ngân hàng.");
            if (tranche.Status == "Stopped") continue;
            if (tranche.Status == "Released" && own.Any(i => i.Status == "Succeeded" && i.Amount == tranche.PlannedAmount && i.BatchAccountId == accountId))
                continue;
            if (farmStopped)
            {
                // Lệnh thất bại sau khi Lô dừng không được gửi lại, nhưng cũng chưa coi là xong khi chưa ai đối soát.
                if (own.All(i => i.Status != "Failed")) continue;
                return new(true, $"Lệnh chi mốc giữa vụ (đợt {tranche.TrancheNo}) thất bại khi Lô đã dừng nuôi: Admin đối soát rồi kết luận ở màn Duyệt giải ngân.");
            }
            return new(true, tranche.Status switch
            {
                "Planned" => $"Hộ nuôi chưa xin giải ngân mốc giữa vụ (đợt {tranche.TrancheNo}): Admin kết luận ở màn Duyệt giải ngân nếu hộ nuôi không gửi được nữa.",
                "Requested" => $"Mốc giữa vụ (đợt {tranche.TrancheNo}) đang chờ Admin duyệt.",
                "NeedsExplanation" => $"Mốc giữa vụ (đợt {tranche.TrancheNo}) đang chờ hộ nuôi giải trình; quá hạn thì Admin kết luận ở màn Duyệt giải ngân.",
                "Blocked" => $"Mốc giữa vụ (đợt {tranche.TrancheNo}) đang bị dừng chi: Admin kết luận ở màn Duyệt giải ngân.",
                _ => $"Lệnh chi mốc giữa vụ (đợt {tranche.TrancheNo}) không thành công hoặc không khớp: Admin đối soát.",
            });
        }
        return Done;
    }
}
