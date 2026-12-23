using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Xunit;

namespace CrabShare.Api.Tests;

public sealed class CapitalDisbursementPlanTests
{
    [Fact]
    public void TwoMilestonePolicy_WithoutContingency_MatchesLegacyExactMath()
    {
        var (m1Legacy, m2Legacy, _, _) = BatchMilestonePolicy.ComputeExactAmounts(capital: 30_000_000, seedAndInit: 20_000_000, ops: 10_000_000);
        var (m1, m2, m3, _, _, _) = BatchMilestonePolicy.ComputeExactAmountsWithContingency(capital: 30_000_000, seedAndInit: 20_000_000, ops: 10_000_000, contingency: 0, opsM1SharePct: 50m);

        Assert.Equal(m1Legacy, m1);
        Assert.Equal(m2Legacy, m2);
        Assert.Equal(0L, m3);
        Assert.Equal(30_000_000L, m1 + m2 + m3);

        var milestones = BatchMilestonePolicy.BuildMilestonesForV2(20_000_000, 10_000_000, contingency: 0, mortalityReserve: 0);
        Assert.Equal(2, milestones.Count);
        Assert.Equal("Receipt", milestones[0].Kind);
        Assert.Equal("MidCycle", milestones[1].Kind);
        Assert.Equal(100m, milestones.Sum(m => m.Pct));
    }

    [Fact]
    public void ThreeMilestonePolicy_WithContingency_SumsExactlyAndBlocksMortalityReserve()
    {
        var (m1, m2, m3, _, _, _) = BatchMilestonePolicy.ComputeExactAmountsWithContingency(
            capital: 33_000_000, seedAndInit: 20_000_000, ops: 10_000_000, contingency: 3_000_000, opsM1SharePct: 50m);

        Assert.Equal(25_000_000L, m1);
        Assert.Equal(5_000_000L, m2);
        Assert.Equal(3_000_000L, m3);
        Assert.Equal(33_000_000L, m1 + m2 + m3);

        var milestones = BatchMilestonePolicy.BuildMilestonesForV2(20_000_000, 10_000_000, contingency: 3_000_000, mortalityReserve: 0);
        Assert.Equal(3, milestones.Count);
        Assert.Equal("Contingency", milestones[2].Kind);
        Assert.Equal(100m, milestones.Sum(m => m.Pct));

        Assert.Throws<BusinessRuleException>(() =>
            BatchMilestonePolicy.BuildMilestonesForV2(20_000_000, 10_000_000, contingency: 0, mortalityReserve: 500_000));
    }

    [Fact]
    public void RuleBuilder_MasksSupplierPhoneForInvestors_AndWarnsSingleWaveLiquidity()
    {
        var batch = new Batch
        {
            SeedQuantity = 100,
            MinPlannedQuantity = 80,
            SeedPayoutMode = "CreditReimburseOperator",
            CrabType = "FatteningMudCrab",
        };
        var items = new List<StandardCostItem>
        {
            new() { Category = "Seed", Description = "Cua đầu vào", Quantity = 25m, Unit = "kg", UnitPrice = 1_000_000m, CostBearer = "Batch" },
            new() { Category = "Feed", Description = "Thức ăn cả vụ", Quantity = 1m, Unit = "vụ", UnitPrice = 5_000_000m, CostBearer = "Batch" },
            new() { Category = "Utilities", Description = "Điện nước RAS", Quantity = 1m, Unit = "vụ", UnitPrice = 2_000_000m, CostBearer = "Batch" },
            new() { Category = "Contingency", Description = "Dự phòng sự cố", Quantity = 1m, Unit = "vụ", UnitPrice = 3_000_000m, CostBearer = "Batch" },
        };
        var sourcing = new List<BatchSourcingPlan>
        {
            new()
            {
                SequenceNo = 1,
                SupplierName = "Vựa Cua Năm Căn",
                SupplierPhone = "0912345678",
                InputWeightBracketId = "200-250",
                PlannedQuantity = 100,
                PlannedWeightKg = 25m,
                UnitPricePerKg = 1_000_000m,
                PlannedAmountVnd = 25_000_000m,
                PayoutMode = "CreditReimburseOperator",
            },
        };
        var policy = CapitalPolicyService.FallbackFor("FatteningMudCrab");

        var investorView = CapitalDisbursementRuleBuilder.Build(batch, items, sourcing, policy, maskSupplierContact: true);
        Assert.Equal("", investorView.SourcingPlans[0].SupplierPhone);
        Assert.Equal(["M1", "M2", "CONTINGENCY"], investorView.DisbursementRules.Select(r => r.Code));
        // Mốc 1 = toàn bộ tiền cua + nửa đầu thức ăn, điện nước; Mốc 2 = nửa còn lại. Cộng lại đúng bằng dự toán ở cả hai quy mô.
        Assert.Equal([28_500_000L, 3_500_000L, 3_000_000L], investorView.DisbursementRules.Select(r => r.TargetAmount));
        Assert.Equal(investorView.TargetScenario.TotalCapital, investorView.DisbursementRules.Sum(r => r.TargetAmount));
        Assert.Equal(investorView.MinViableScenario.TotalCapital, investorView.DisbursementRules.Sum(r => r.MinViableAmount));
        Assert.Equal(7, investorView.SupplierCreditDays);
        Assert.DoesNotContain(investorView.Warnings, w => w.Code == "single_wave_liquidity");
        Assert.Contains(investorView.Warnings, w => w.Code == "contingency_ring_fenced");

        var operatorView = CapitalDisbursementRuleBuilder.Build(batch, items, sourcing, policy, maskSupplierContact: false);
        Assert.Equal("0912345678", operatorView.SourcingPlans[0].SupplierPhone);

        // Lô trả thẳng nhà cung cấp thì người nuôi không nợ tiền cua.
        batch.SeedPayoutMode = "DirectToSupplier";
        Assert.Null(CapitalDisbursementRuleBuilder.Build(batch, items, sourcing, policy, maskSupplierContact: true).SupplierCreditDays);
    }

    [Fact]
    public void SpecWeightLabels_FormatRange_MatchesStep1Wording()
    {
        var mRule = new GradeRule { LowerBound = 250m, UpperBound = 300m, Boundary = "LowerInclusive" };
        var xxlRule = new GradeRule { LowerBound = 400m, UpperBound = null, Boundary = "LowerInclusive" };

        Assert.Equal("Từ 250 đến dưới 300 g", SpecWeightLabels.FormatRange("M", mRule, "Cua thịt size M chắc thịt"));
        Assert.Equal("Từ 400 g trở lên", SpecWeightLabels.FormatRange("XXL", xxlRule, "Cua thịt size XXL chắc thịt"));
        Assert.Equal("Ngoài chuẩn", SpecWeightLabels.FormatRange("OUT", null, "Cua ngoài chuẩn"));
        Assert.Equal("Cua thịt size L chắc thịt", SpecWeightLabels.FormatRange("L", null, "Cua thịt size L chắc thịt"));
    }
}
