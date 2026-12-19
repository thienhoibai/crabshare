using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Batches;

/// <summary>
/// Sinh kế hoạch sử dụng vốn, kịch bản quy mô tối thiểu / mục tiêu, quy tắc giải ngân và cảnh báo chống ôm tiền / thiếu vốn.
/// Tuyệt đối không hiển thị lợi nhuận hay lợi suất kỳ vọng (BR-219).
/// </summary>
public static class CapitalDisbursementRuleBuilder
{
    public const string OfftakeDepositRuleText =
        "Tiền cọc đơn bao tiêu / đặt trước B2B được quản lý riêng tại tài khoản Lô theo từng đơn, tuyệt đối không cộng vào vốn huy động và không dùng để giải ngân chi phí nuôi.";

    public const string OperatorSkinInGameText =
        "Người nuôi đóng góp hạ tầng trại RAS và công chăm sóc cả vụ (không tính lương công nuôi hay phí thuê trại vào vốn góp NĐT), chỉ nhận thù lao từ tiền lời thực tế theo bậc tỷ lệ sống.";

    public static CapitalPlanSummaryResponse Build(
        Batch batch,
        IReadOnlyList<StandardCostItem> items,
        IReadOnlyList<BatchSourcingPlan> sourcingPlans,
        CapitalPolicyResponse policy,
        bool maskSupplierContact,
        CostNormConfigResponse? norms = null,
        FeedPricePeers? feedPeers = null)
    {
        var plannedQty = Math.Max(1, batch.SeedQuantity);
        var minCrabs = batch.MinPlannedQuantity is { } mq
            ? Math.Clamp(mq, 1, plannedQty)
            : (int)decimal.Ceiling(plannedQty * (policy.MinViableRatioDefaultPct / 100m));

        var batchItems = items.Where(i => i.CostBearer is null or "Batch").ToList();
        var seedAmount = batchItems.Where(i => i.Category is "Seed" or "Other").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var feedAmount = batchItems.Where(i => i.Category == "Feed").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var utilitiesAmount = batchItems.Where(i => i.Category == "Utilities").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var contingencyAmount = batchItems.Where(i => i.Category == "Contingency").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var directTotal = seedAmount + feedAmount + utilitiesAmount;
        var rawTotal = directTotal + contingencyAmount;

        var costPerCrab = BatchService.CostPerCrab(rawTotal, plannedQty);
        var targetCapital = costPerCrab * plannedQty;
        var minViableCapital = costPerCrab * minCrabs;
        var ratio = (decimal)minCrabs / plannedQty;

        long Scale(long target) => (long)decimal.Round(target * ratio, 0, MidpointRounding.AwayFromZero);

        var targetScenario = new CapitalScenarioSummary(
            plannedQty,
            targetCapital,
            seedAmount,
            feedAmount,
            utilitiesAmount,
            contingencyAmount,
            costPerCrab);

        var minSeed = Scale(seedAmount);
        var minFeed = Scale(feedAmount);
        var minUtilities = Scale(utilitiesAmount);
        var minContingency = Math.Max(0L, minViableCapital - minSeed - minFeed - minUtilities);
        var minScenario = new CapitalScenarioSummary(
            minCrabs,
            minViableCapital,
            minSeed,
            minFeed,
            minUtilities,
            minContingency,
            costPerCrab);

        var payoutMode = string.IsNullOrWhiteSpace(batch.SeedPayoutMode)
            ? "CreditReimburseOperator"
            : batch.SeedPayoutMode;
        var isDirectSupplier = string.Equals(payoutMode, "DirectToSupplier", StringComparison.Ordinal);

        var opsM1Pct = Math.Clamp(policy.OpsM1SharePct, 20m, 80m);
        var opsM2Pct = 100m - opsM1Pct;
        var opsTotal = feedAmount + utilitiesAmount;
        var opsM1Target = (long)decimal.Round(opsTotal * (opsM1Pct / 100m), 0, MidpointRounding.ToZero);
        var opsM2Target = Math.Max(0L, opsTotal - opsM1Target);
        var minOpsTotal = minFeed + minUtilities;
        var opsM1Min = (long)decimal.Round(minOpsTotal * (opsM1Pct / 100m), 0, MidpointRounding.ToZero);
        var opsM2Min = Math.Max(0L, minOpsTotal - opsM1Min);

        var rules = new List<DisbursementRuleSummaryResponse>
        {
            new(
                Code: "SEED",
                Title: "Tiền mua cua đầu vào",
                CostBehavior: "Variable",
                TargetAmount: seedAmount,
                MinViableAmount: minSeed,
                BeneficiaryLabel: isDirectSupplier
                    ? "Nhà cung cấp cua (trả thẳng từ tài khoản Lô)"
                    : "Hộ nuôi (hoàn ứng theo từng đợt QC)",
                DrawdownMode: "PerQcDelivery",
                DrawdownModeLabel: "Linh hoạt 1–N đợt theo thực tế nhập cua (không đóng cứng số lần chuyển)",
                EvidenceRequirements:
                [
                    "Phiếu nhận hàng QC cân kiểm 100% con",
                    "Ảnh thả cua vào hộp chụp trong ứng dụng",
                    "Phiếu cân / xác nhận đơn giá khớp ngân sách đã duyệt",
                ],
                ProtectionNote:
                    "0% giải ngân trước khi có cua thật; chỉ chi min(ngân sách duyệt, kg thực nhận × đơn giá), phần chênh dư giữ lại tại tài khoản Lô.",
                UnusedFundsRule: "Phần dư thực nhập thấp hơn dự toán hoàn về tài khoản Lô / Nhà đầu tư khi quyết toán."),
            new(
                Code: "OPS_M1",
                Title: $"Vận hành đầu vụ ({opsM1Pct:0.#}% Thức ăn + Điện nước RAS)",
                CostBehavior: "Mixed",
                TargetAmount: opsM1Target,
                MinViableAmount: opsM1Min,
                BeneficiaryLabel: "Hộ nuôi (tài khoản chính chủ Bên A)",
                DrawdownMode: "MilestoneSplit",
                DrawdownModeLabel: "Mở ngay sau khi hoàn tất thả cua vào hộp",
                EvidenceRequirements:
                [
                    "Hoàn tất nghiệm thu & thả cua đợt đầu vào hộp RAS",
                    "Đủ ảnh thả hộp hợp lệ không bị gắn cờ",
                ],
                ProtectionNote:
                    $"Cấp ngay {opsM1Pct:0.#}% ngân sách vận hành sau khi có cua thật trong hộp để hộ nuôi đủ tiền mua mồi và đóng điện, không bị đứt vốn giữa vụ.",
                UnusedFundsRule: "Theo chi phí chuẩn đã khoá; chi vượt định mức do hộ nuôi tự chịu."),
            new(
                Code: "OPS_M2",
                Title: $"Vận hành giữa vụ ({opsM2Pct:0.#}% Thức ăn + Điện nước RAS còn lại)",
                CostBehavior: "Mixed",
                TargetAmount: opsM2Target,
                MinViableAmount: opsM2Min,
                BeneficiaryLabel: "Hộ nuôi (tài khoản chính chủ Bên A)",
                DrawdownMode: "MilestoneSplit",
                DrawdownModeLabel: "Mở từ giữa vụ sau khi kiểm tra thực địa",
                EvidenceRequirements:
                [
                    "Đạt tối thiểu 50% số ngày nuôi",
                    "Đủ nhật ký chăm sóc hằng ngày & ảnh hộp 7 ngày gần nhất",
                    "Biên bản thăm trại của QC được phân ngẫu nhiên",
                    "Không có công nợ nhà cung cấp quá hạn",
                ],
                ProtectionNote: "Chỉ mở khi đàn cua đang sống thực tế và QC độc lập xác nhận trực tiếp tại trại.",
                UnusedFundsRule: "Theo chi phí chuẩn đã khoá; tạm giữ nếu có sự cố chết hàng loạt chưa xử lý."),
        };

        if (contingencyAmount > 0)
        {
            rules.Add(new DisbursementRuleSummaryResponse(
                Code: "CONTINGENCY",
                Title: "Quỹ dự phòng sự cố (khoá tại tài khoản Lô)",
                CostBehavior: "Conditional",
                TargetAmount: contingencyAmount,
                MinViableAmount: minContingency,
                BeneficiaryLabel: "Khoá tại tài khoản Lô — chi theo thực tế được duyệt",
                DrawdownMode: "AdminContingencyApproval",
                DrawdownModeLabel: "Chỉ phát sinh khi có sự cố & Admin duyệt riêng",
                EvidenceRequirements:
                [
                    "Báo cáo sự cố thực tế (mất điện / máy phát, xử lý nước khẩn, chờ bán bất khả kháng)",
                    "Ảnh hiện trường & chứng từ chi thực tế",
                    "Phê duyệt riêng của Admin",
                ],
                ProtectionNote: "Không bao giờ tự động giải ngân ở Mốc 1 hoặc Mốc 2; cấm chi cho Bên liên quan.",
                UnusedFundsRule: "100% số dư không dùng hoàn trả về Nhà đầu tư khi quyết toán (không thuộc người nuôi)."));
        }

        var mappedPlans = sourcingPlans
            .OrderBy(p => p.SequenceNo)
            .Select(p => new SourcingPlanResponse(
                p.SequenceNo,
                p.SupplierPartyId,
                p.SupplierName,
                maskSupplierContact ? "" : p.SupplierPhone,
                p.InputWeightBracketId,
                p.PlannedQuantity,
                p.PlannedWeightKg,
                (long)p.UnitPricePerKg,
                (long)p.PlannedAmountVnd,
                p.ExpectedOffsetDays,
                p.PayoutMode,
                p.Note))
            .ToList();

        var warnings = new List<CapitalPlanWarningResponse>();
        if (!isDirectSupplier && mappedPlans.Count <= 1 && seedAmount >= 20_000_000L)
        {
            warnings.Add(new CapitalPlanWarningResponse(
                Code: "single_wave_liquidity",
                Level: "Warning",
                Message:
                    $"Bạn đang chọn tự ứng / mua chịu 1 đợt duy nhất cho khoản cua {seedAmount:N0} đ trước khi QC nghiệm thu hoàn ứng. " +
                    "Nếu không muốn áp lực vốn đầu vụ, nên chuyển sang 'Trả thẳng Nhà cung cấp' hoặc chia 2–3 đợt gom cua xoay vòng."));
        }
        if (contingencyAmount > 0)
        {
            warnings.Add(new CapitalPlanWarningResponse(
                Code: "contingency_ring_fenced",
                Level: "Info",
                Message:
                    $"Quỹ dự phòng {contingencyAmount:N0} đ được khoá riêng trong tài khoản Lô; phần không sử dụng sẽ hoàn trả 100% cho Nhà đầu tư khi quyết toán."));
        }
        if (minCrabs < plannedQty)
        {
            warnings.Add(new CapitalPlanWarningResponse(
                Code: "min_scale_fixed_cost",
                Level: "Info",
                Message:
                    $"Ở quy mô tối thiểu {minCrabs:N0}/{plannedQty:N0} con, hệ thống RAS vẫn cần chạy 24/7. Hộ nuôi cần đảm bảo đủ chi phí điện nước nền khi Lô mở dưới 100% vốn."));
        }

        return new CapitalPlanSummaryResponse(
            PolicyId: policy.PolicyId,
            MinPlannedQuantity: minCrabs,
            PlannedQuantity: plannedQty,
            SeedPayoutMode: payoutMode,
            OpsM1SharePct: opsM1Pct,
            ContingencyAmountVnd: contingencyAmount,
            TargetScenario: targetScenario,
            MinViableScenario: minScenario,
            DisbursementRules: rules,
            SourcingPlans: mappedPlans,
            Warnings: warnings,
            OfftakeDepositRule: OfftakeDepositRuleText,
            OperatorSkinInGameNote: OperatorSkinInGameText,
            FeedPlan: norms is null ? null : BuildFeedPlan(batch, batchItems, feedAmount, norms, feedPeers));
    }

    /// <summary>Chỉ có với Lô nhập giá theo kg; Lô cũ nhập tổng tiền không đủ dữ liệu để tách.</summary>
    private static FeedPlanSummaryResponse? BuildFeedPlan(
        Batch batch, IReadOnlyList<StandardCostItem> items, long feedAmount, CostNormConfigResponse norms, FeedPricePeers? peers)
    {
        var feed = items.Where(i => i.Category == "Feed").ToList();
        if (feed.Count != 1 || !CostNormEvaluator.IsKg(feed[0].Unit) || batch.SeedQuantity <= 0) return null;
        var days = CostNormEvaluator.FundedDays(batch, norms);
        var herdKg = items.Where(i => i.Category == "Seed" && CostNormEvaluator.IsKg(i.Unit)).Sum(i => i.Quantity);
        return new(
            feed[0].Quantity,
            (long)feed[0].UnitPrice,
            (long)decimal.Round((decimal)feedAmount / (batch.SeedQuantity * days), 0, MidpointRounding.AwayFromZero),
            herdKg > 0 ? decimal.Round(feed[0].Quantity * 100m / (herdKg * days), 1) : norms.FeedPctDefaultPerDay,
            days,
            norms.InvestorSaleDays,
            peers?.MedianVnd,
            peers?.BatchCount ?? 0);
    }
}
