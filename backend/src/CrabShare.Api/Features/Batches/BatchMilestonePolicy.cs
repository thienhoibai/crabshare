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
    public const string ContingencyName = "Dự phòng sự cố · Khoá tại tài khoản Lô";

    public static bool IsTwoMilestoneV2(Batch? batch)
        => batch is { BatchMode: "P", HasHolding: true, SettlementBasis: "StandardCost" } && batch.IsSingleSupplierV2();

    public static (long SeedAndInit, long Ops, long Reserve) SplitCostItems(IEnumerable<StandardCostItem> items)
    {
        var (seedAndInit, ops, _, reserve) = SplitCostItemsWithContingency(items);
        return (seedAndInit, ops, reserve);
    }

    public static (long SeedAndInit, long Ops, long Contingency, long Reserve) SplitCostItemsWithContingency(IEnumerable<StandardCostItem> items)
    {
        long seedAndInit = 0, ops = 0, contingency = 0, reserve = 0;
        foreach (var item in items.Where(i => i.CostBearer == "Batch"))
        {
            var amount = BatchService.Amount(item.Quantity, item.UnitPrice);
            if (item.Category is "Seed" or "Other") seedAndInit += amount;
            else if (item.Category is "Feed" or "Utilities" or "Labour") ops += amount;
            else if (item.Category == "Contingency") contingency += amount;
            else reserve += amount;
        }
        return (seedAndInit, ops, contingency, reserve);
    }

    public static (long SeedAndInit, long Ops, long Reserve) SplitCostItems(IEnumerable<CostItemRequest> items)
    {
        var (seedAndInit, ops, _, reserve) = SplitCostItemsWithContingency(items);
        return (seedAndInit, ops, reserve);
    }

    public static (long SeedAndInit, long Ops, long Contingency, long Reserve) SplitCostItemsWithContingency(IEnumerable<CostItemRequest> items)
    {
        long seedAndInit = 0, ops = 0, contingency = 0, reserve = 0;
        foreach (var item in items.Where(i => i.CostBearer == "Batch"))
        {
            var amount = BatchService.Amount(item.Quantity, item.UnitPrice);
            if (item.Category is "Seed" or "Other") seedAndInit += amount;
            else if (item.Category is "Feed" or "Utilities" or "Labour") ops += amount;
            else if (item.Category == "Contingency") contingency += amount;
            else reserve += amount;
        }
        return (seedAndInit, ops, contingency, reserve);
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

    /// <summary>Tính chính xác số tiền nguyên đồng M1, M2, M3 (Dự phòng) theo tỷ lệ chính sách opsM1SharePct.</summary>
    public static (long M1, long M2, long M3, decimal M1ExactPct, decimal M2ExactPct, decimal M3ExactPct)
        ComputeExactAmountsWithContingency(long capital, long seedAndInit, long ops, long contingency, decimal opsM1SharePct = 50m)
    {
        if (contingency == 0 && opsM1SharePct == 50m)
        {
            var (m1Legacy, m2Legacy, m1PctLegacy, m2PctLegacy) = ComputeExactAmounts(capital, seedAndInit, ops);
            return (m1Legacy, m2Legacy, 0L, m1PctLegacy, m2PctLegacy, 0m);
        }
        if (seedAndInit <= 0)
            throw new BusinessRuleException("batch.seed_amount_invalid", "Chi phí cua đầu vào (S) phải lớn hơn 0.");
        if (ops <= 0)
            throw new BusinessRuleException("batch.midcycle_cost_required",
                "Chi phí vận hành giữa vụ (O: Thức ăn, Điện nước hoặc Nhân công) phải lớn hơn 0.");
        if (contingency < 0)
            throw new BusinessRuleException("batch.invalid_contingency", "Quỹ dự phòng sự cố không được âm.");
        if (capital <= 0)
            throw new BusinessRuleException("batch.invalid_cost", "Tổng vốn dùng chia mốc phải lớn hơn 0.");

        var opsShare = Math.Clamp(opsM1SharePct, 20m, 80m) / 100m;
        var total = (decimal)seedAndInit + ops + contingency;
        var m1Numer = seedAndInit + ops * opsShare;
        var m2Numer = ops * (1m - opsShare);
        var m1 = (long)decimal.Truncate(capital * m1Numer / total);
        var m2 = contingency > 0 ? (long)decimal.Truncate(capital * m2Numer / total) : capital - m1;
        var m3 = contingency > 0 ? capital - m1 - m2 : 0L;
        if (m1 <= 0 || m2 <= 0 || (contingency > 0 && m3 <= 0))
            throw new BusinessRuleException("batch.milestone_amount_zero",
                "Dự toán không thể chia thành các mốc đều dương; vui lòng điều chỉnh chi phí vận hành hoặc quỹ dự phòng.");

        var m1Pct = m1Numer * 100m / total;
        var m2Pct = contingency > 0 ? m2Numer * 100m / total : 100m - m1Pct;
        var m3Pct = contingency > 0 ? 100m - m1Pct - m2Pct : 0m;
        return (m1, m2, m3, m1Pct, m2Pct, m3Pct);
    }

    /// <summary>Sinh 2 mốc chuẩn (hoặc 3 mốc khi có quỹ dự phòng sự cố khoá Escrow).</summary>
    public static List<MilestoneRequest> BuildTwoMilestones(long seedAndInit, long ops, long reserve, long? checkCapital = null)
        => BuildMilestonesForV2(seedAndInit, ops, contingency: 0, mortalityReserve: reserve, opsM1SharePct: 50m, checkCapital: checkCapital);

    public static List<MilestoneRequest> BuildMilestonesForV2(
        long seedAndInit, long ops, long contingency, long mortalityReserve, decimal opsM1SharePct = 50m, long? checkCapital = null)
    {
        if (mortalityReserve > 0)
            throw new BusinessRuleException("batch.reserve_disabled",
                "Lô P nuôi hộp một nhà cung cấp V2 không dùng quỹ dự phòng hao hụt hoặc thả bù.");
        var total = checkCapital ?? (seedAndInit + ops + contingency);
        var (_, _, _, m1ExactPct, m2ExactPct, _) = ComputeExactAmountsWithContingency(total, seedAndInit, ops, contingency, opsM1SharePct);
        if (contingency <= 0)
        {
            var m1PctDisplay = Math.Clamp(decimal.Round(m1ExactPct, 2, MidpointRounding.AwayFromZero), 0.01m, 99.99m);
            var m2PctDisplay = 100m - m1PctDisplay;
            return
            [
                new MilestoneRequest { No = 1, Kind = "Receipt", Name = ReceiptName, Pct = m1PctDisplay },
                new MilestoneRequest { No = 2, Kind = "MidCycle", Name = MidCycleName, Pct = m2PctDisplay },
            ];
        }
        var m1D = Math.Clamp(decimal.Round(m1ExactPct, 2, MidpointRounding.AwayFromZero), 0.01m, 99.98m);
        var m2D = Math.Clamp(decimal.Round(m2ExactPct, 2, MidpointRounding.AwayFromZero), 0.01m, 99.99m - m1D);
        var m3D = 100m - m1D - m2D;
        return
        [
            new MilestoneRequest { No = 1, Kind = "Receipt", Name = ReceiptName, Pct = m1D },
            new MilestoneRequest { No = 2, Kind = "MidCycle", Name = MidCycleName, Pct = m2D },
            new MilestoneRequest { No = 3, Kind = "Contingency", Name = ContingencyName, Pct = m3D },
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
