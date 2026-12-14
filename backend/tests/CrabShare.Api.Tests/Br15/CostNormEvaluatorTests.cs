using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Tests.Br15;

public sealed class CostNormEvaluatorTests
{
    private static Batch SampleBatch(int qty = 40, short days = 25, int avgG = 225) => new()
    {
        BatchCode = "TEST-NORM-1",
        BatchMode = "P",
        HasHolding = true,
        SeedQuantity = qty,
        CycleDays = days,
        ExpectedAvgWeightG = avgG,
    };

    private static List<CostItemRequest> Items(
        decimal feedKg,
        long feedPrice,
        long utilAmount,
        string? feedBasis = null,
        string? utilBasis = null) =>
    [
        new() { Category = "Seed", Description = "Cua đầu vào", Quantity = 9m, Unit = "kg", UnitPrice = 320_000L, CostBearer = "Batch" },
        new() { Category = "Feed", Description = "Thức ăn cả vụ", Quantity = feedKg, Unit = "kg", UnitPrice = feedPrice, Basis = feedBasis, CostBearer = "Batch" },
        new() { Category = "Utilities", Description = "Điện nước RAS", Quantity = 1m, Unit = "vụ", UnitPrice = utilAmount, Basis = utilBasis, CostBearer = "Batch" },
    ];

    [Fact]
    public void Auto_calculated_plan_passes_as_Ok_without_extra_basis()
    {
        var batch = SampleBatch();
        // 40 con × 225g = 9kg; 5% × 25 ngày = 11.25 -> 11.3kg × 35.000; Điện = 40 × 25 × 1.000 = 1.000.000
        var reqs = Items(11.3m, 35_000L, 1_000_000L);
        CostNormEvaluator.ValidateModeP(batch, reqs, CostNormEvaluator.DefaultConfig);

        var saved = reqs.Select((r, idx) => new StandardCostItem
        {
            CostRecordId = idx + 1, Category = r.Category, Description = r.Description,
            Quantity = r.Quantity, Unit = r.Unit, UnitPrice = r.UnitPrice, Basis = r.Basis, CostBearer = r.CostBearer,
        }).ToList();
        var (byId, summary) = CostNormEvaluator.EvaluateSaved(batch, saved, CostNormEvaluator.DefaultConfig);
        Assert.Equal("Ok", summary.OverallLevel);
        Assert.Equal("Ok", byId[2].Level);
        Assert.Equal("Ok", byId[3].Level);
    }

    [Fact]
    public void Biological_and_utilities_hard_caps_block_saving()
    {
        var batch = SampleBatch();
        // Trần sinh học 10% = 22.5 kg. Gửi 28 kg => bị chặn dù đã ghi Basis dài.
        var exFeed = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(28m, 35_000L, 1_000_000L, "Giải trình dài hợp lệ"), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.feed_exceeds_biological_cap", exFeed.Code);

        // Chống tách nhiều dòng nhỏ Feed để lách trần sinh học
        var splitItems = Items(12m, 35_000L, 1_000_000L, "Đợt A hợp lệ", null);
        splitItems.Add(new() { Category = "Feed", Description = "Thức ăn bổ sung", Quantity = 15m, Unit = "kg", UnitPrice = 35_000L, Basis = "Đợt B hợp lệ", CostBearer = "Batch" });
        var exSplit = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, splitItems, CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.feed_exceeds_biological_cap", exSplit.Code);

        // Trần đơn giá thức ăn 120.000 đ/kg
        var exFeedPrice = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(11.3m, 150_000L, 1_000_000L, "Giải trình dài hợp lệ"), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.feed_price_too_high", exFeedPrice.Code);

        // Trần điện nước 5.000 đ/hộp/ngày => 40 × 25 × 5.000 = 5.000.000 đ. Gửi 5.500.000 đ => chặn.
        var exUtil = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(11.3m, 35_000L, 5_500_000L, null, "Giải trình dài hợp lệ"), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.utilities_exceeds_cap", exUtil.Code);
    }

    [Fact]
    public void Deviation_requires_basis_and_evaluates_warning_and_high_risk()
    {
        var batch = SampleBatch();
        // Đơn giá 48.000 đ/kg (+37.1% => Warning) nhưng thiếu Basis => chặn batch.cost_basis_required
        var exMissingBasis = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(11.3m, 48_000L, 1_000_000L, feedBasis: "ngắn"), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.cost_basis_required", exMissingBasis.Code);

        // Điện nước 1.600.000 đ (+60% => HighRisk) thiếu Basis => chặn
        var exUtilMissing = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(11.3m, 35_000L, 1_600_000L, utilBasis: ""), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.cost_basis_required", exUtilMissing.Code);

        // Nhập đủ Basis >= 8 ký tự => Pass và EvaluateSaved trả đúng Warning + HighRisk
        var valid = Items(11.3m, 48_000L, 1_600_000L,
            feedBasis: "Mùa mưa giá cá tạp tăng lên 48.000đ/kg tại vựa Năm Căn",
            utilBasis: "Chạy thêm chiller làm mát theo hóa đơn EVN tháng 11");
        CostNormEvaluator.ValidateModeP(batch, valid, CostNormEvaluator.DefaultConfig);

        var saved = valid.Select((r, idx) => new StandardCostItem
        {
            CostRecordId = idx + 1, Category = r.Category, Description = r.Description,
            Quantity = r.Quantity, Unit = r.Unit, UnitPrice = r.UnitPrice, Basis = r.Basis, CostBearer = r.CostBearer,
        }).ToList();
        var (byId, summary) = CostNormEvaluator.EvaluateSaved(batch, saved, CostNormEvaluator.DefaultConfig);
        Assert.Equal("HighRisk", summary.OverallLevel);
        Assert.Equal(1, summary.WarningCount);
        Assert.Equal(1, summary.HighRiskCount);
        Assert.Equal("Warning", byId[2].Level);
        Assert.True(byId[2].RequiresBasis);
        Assert.Equal("HighRisk", byId[3].Level);
    }

    [Fact]
    public void Custom_config_parameters_change_evaluation_immediately()
    {
        var batch = SampleBatch();
        // Với tham chiếu mới = 50.000 đ/kg, đơn giá 48.000 đ/kg phải là Ok (không còn Warning)
        var customCfg = CostNormEvaluator.DefaultConfig with { FeedUnitPriceRefVnd = 50_000L };
        var valid = Items(11.3m, 48_000L, 1_000_000L);
        CostNormEvaluator.ValidateModeP(batch, valid, customCfg);

        var saved = valid.Select((r, idx) => new StandardCostItem
        {
            CostRecordId = idx + 1, Category = r.Category, Description = r.Description,
            Quantity = r.Quantity, Unit = r.Unit, UnitPrice = r.UnitPrice, Basis = r.Basis, CostBearer = r.CostBearer,
        }).ToList();
        var (byId, summary) = CostNormEvaluator.EvaluateSaved(batch, saved, customCfg);
        Assert.Equal("Ok", summary.OverallLevel);
        Assert.Equal("Ok", byId[2].Level);
    }

    [Fact]
    public void Farm_utilities_overlap_detects_concurrent_batches_and_ignores_sequential_ones()
    {
        // Giao nhau khoảng ngày nuôi: 01/12..25/12 vs 15/12..10/01 => trùng; vs 25/12..15/01 => không trùng.
        var sA = new DateOnly(2026, 12, 1);
        var eA = new DateOnly(2026, 12, 25);
        Assert.True(CostNormEvaluator.RangesOverlap(sA, eA, new DateOnly(2026, 12, 15), new DateOnly(2027, 1, 10)));
        Assert.False(CostNormEvaluator.RangesOverlap(sA, eA, new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 15)));

        // Trại 520 hộp (mốc chuẩn 520.000 đ/ngày). Lô A (200 hộp × 2.000 đ = 400.000 đ/ngày) đang chạy,
        // Lô B (300 hộp × 1.200 đ = 360.000 đ/ngày, tổng 25 ngày = 9.000.000 đ).
        var batchB = SampleBatch(qty: 300, days: 25);
        var concurrent = new List<ConcurrentBatchUtilitiesResponse>
        {
            new("B-A", "Lô A", "InProduction", 200, sA, eA, 400_000L, 2_000L),
        };
        var overlap = CostNormEvaluator.EvaluateFarmUtilitiesOverlap(batchB, 9_000_000L, 520, concurrent, CostNormEvaluator.DefaultConfig);
        Assert.NotNull(overlap);
        Assert.Equal("HighRisk", overlap!.Level); // (400k + 360k = 760k) vs 520k => +46.2% (> 40%)
        Assert.Equal(760_000L, overlap.CombinedDailyUtilitiesVnd);
        Assert.Equal(520_000L, overlap.FarmDailyReferenceVnd);

        // Chặn cứng nếu tổng/ngày vượt trần toàn trại (vd khi trần mới hạ xuống 1.400 đ/hộp/ngày => trần trại 728.000 đ/ngày)
        var strictCfg = CostNormEvaluator.DefaultConfig with { UtilitiesRateHardMaxVnd = 1_400L };
        var ex = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateFarmUtilitiesOverlap(batchB, 9_000_000L, 520, concurrent, strictCfg));
        Assert.Equal("batch.farm_utilities_overlap_cap", ex.Code);
    }

    [Fact]
    public void Parameter_order_validation_rejects_inverted_thresholds()
    {
        var values = new Dictionary<string, decimal>(ParamKeys.CostNormDefaults);
        // Hợp lệ mặc định
        ParameterAdminService.ValidateCostNormOrder(values);

        // Ngưỡng vàng (31%) >= Ngưỡng đỏ (30%) => parameter.invalid_order
        values[ParamKeys.CostDeviationRedPct] = 30m;
        values[ParamKeys.CostDeviationYellowPct] = 31m;
        var exColor = Assert.Throws<BusinessRuleException>(() => ParameterAdminService.ValidateCostNormOrder(values));
        Assert.Equal("parameter.invalid_order", exColor.Code);

        // Khôi phục Vàng/Đỏ, thử khẩu phần tối thiểu > mặc định
        values[ParamKeys.CostDeviationYellowPct] = 20m;
        values[ParamKeys.CostDeviationRedPct] = 40m;
        values[ParamKeys.FeedPctMinPerDay] = 6m;
        var exFeed = Assert.Throws<BusinessRuleException>(() => ParameterAdminService.ValidateCostNormOrder(values));
        Assert.Equal("parameter.invalid_order", exFeed.Code);
    }
}
