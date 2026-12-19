using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Batches;

/// <summary>
/// Chính sách chia 2 mốc giải ngân (3A) cho lô P nuôi hộp một nhà cung cấp V2 (CreditA1, dự toán chuẩn, không dự phòng thả bù).
/// Luôn giữ tỷ số chính xác từ dự toán khoá (S, O) tới bước tính đồng nguyên:
///   M1 = floor(V × (2S + O) / (2 × (S + O))), M2 = V − M1.
/// Tỷ lệ làm tròn 2 chữ số thập phân chỉ dùng để lưu hiển thị và phải nằm trong [0.01, 99.99].
/// </summary>
public static class BatchMilestonePolicy
{
    public const string ReceiptName = "Đợt 1 · Nhận cua & đầu vụ";
    public const string MidCycleName = "Đợt 2 · Giữa vụ";

    public static bool IsTwoMilestoneV2(Batch? batch)
        => batch is { BatchMode: "P", HasHolding: true, SettlementBasis: "StandardCost" } && batch.IsSingleSupplierV2();

    public static (long SeedAndInit, long Ops, long Reserve) SplitCostItems(IEnumerable<StandardCostItem> items)
    {
        long seedAndInit = 0, ops = 0, reserve = 0;
        foreach (var item in items.Where(i => i.CostBearer == "Batch"))
        {
            var amount = BatchService.Amount(item.Quantity, item.UnitPrice);
            if (item.Category is "Seed" or "Other") seedAndInit += amount;
            else if (item.Category is "Feed" or "Utilities" or "Labour") ops += amount;
            else reserve += amount;
        }
        return (seedAndInit, ops, reserve);
    }

    public static (long SeedAndInit, long Ops, long Reserve) SplitCostItems(IEnumerable<CostItemRequest> items)
    {
        long seedAndInit = 0, ops = 0, reserve = 0;
        foreach (var item in items.Where(i => i.CostBearer == "Batch"))
        {
            var amount = BatchService.Amount(item.Quantity, item.UnitPrice);
            if (item.Category is "Seed" or "Other") seedAndInit += amount;
            else if (item.Category is "Feed" or "Utilities" or "Labour") ops += amount;
            else reserve += amount;
        }
        return (seedAndInit, ops, reserve);
    }

    /// <summary>Tính chính xác số tiền nguyên đồng M1, M2 từ vốn chốt V và cặp (S, O).</summary>
    public static (long M1, long M2, decimal M1ExactPct, decimal M2ExactPct) ComputeExactAmounts(long capital, long seedAndInit, long ops)
    {
        if (seedAndInit <= 0)
            throw new BusinessRuleException("batch.seed_amount_invalid", "Chi phí cua đầu vào (S) phải lớn hơn 0.");
        if (ops <= 0)
            throw new BusinessRuleException("batch.midcycle_cost_required",
                "Chi phí vận hành giữa vụ (O: Thức ăn, Điện nước hoặc Nhân công) phải lớn hơn 0.");
        if (capital <= 0)
            throw new BusinessRuleException("batch.invalid_cost", "Tổng vốn dùng chia mốc phải lớn hơn 0.");

        var denom = 2m * (seedAndInit + ops);
        var numer = 2m * seedAndInit + ops;
        var m1 = (long)decimal.Truncate(capital * numer / denom);
        var m2 = capital - m1;
        if (m1 <= 0 || m2 <= 0)
            throw new BusinessRuleException("batch.milestone_amount_zero",
                "Dự toán không thể chia thành hai mốc đều dương; cần tăng chi phí vận hành giữa vụ hoặc điều chỉnh dự toán.");

        var m1PctExact = numer * 100m / denom;
        var m2PctExact = 100m - m1PctExact;
        return (m1, m2, m1PctExact, m2PctExact);
    }

    /// <summary>Sinh 2 mốc chuẩn từ S và O cho lô V2 (không còn trần 95% hay ép về 99%).</summary>
    public static List<MilestoneRequest> BuildTwoMilestones(long seedAndInit, long ops, long reserve, long? checkCapital = null)
    {
        if (reserve > 0)
            throw new BusinessRuleException("batch.reserve_disabled",
                "Lô P nuôi hộp một nhà cung cấp V2 không dùng quỹ dự phòng hao hụt hoặc thả bù.");
        var total = checkCapital ?? (seedAndInit + ops);
        var (_, _, m1ExactPct, _) = ComputeExactAmounts(total, seedAndInit, ops);
        var m1PctDisplay = Math.Clamp(decimal.Round(m1ExactPct, 2, MidpointRounding.AwayFromZero), 0.01m, 99.99m);
        var m2PctDisplay = 100m - m1PctDisplay;
        return
        [
            new MilestoneRequest { No = 1, Kind = "Receipt", Name = ReceiptName, Pct = m1PctDisplay },
            new MilestoneRequest { No = 2, Kind = "MidCycle", Name = MidCycleName, Pct = m2PctDisplay },
        ];
    }

    /// <summary>Kiểm tra lịch client gửi lên có khớp tuyệt đối lịch 2 mốc chuẩn của máy chủ hay không.</summary>
    public static void EnsureMatchesServerPlan(IReadOnlyList<MilestoneRequest> submitted, IReadOnlyList<MilestoneRequest> expected)
    {
        if (submitted.Count != expected.Count)
            throw new BusinessRuleException("batch.milestone_plan_mismatch",
                "Lô P nuôi hộp một nhà cung cấp V2 chỉ dùng lịch hai mốc chuẩn (Đợt 1 Nhận cua & đầu vụ → Đợt 2 Giữa vụ) do máy chủ tính.");
        var orderedSub = submitted.OrderBy(m => m.No).ToList();
        var orderedExp = expected.OrderBy(m => m.No).ToList();
        for (var i = 0; i < orderedExp.Count; i++)
        {
            if (orderedSub[i].No != orderedExp[i].No ||
                orderedSub[i].Kind != orderedExp[i].Kind ||
                orderedSub[i].Pct != orderedExp[i].Pct)
            {
                throw new BusinessRuleException("batch.milestone_plan_mismatch",
                    "Lịch giải ngân gửi lên khác với lịch hai mốc chuẩn do máy chủ tính; vui lòng gửi lại không kèm lịch tuỳ chỉnh.");
            }
        }
    }
}
