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
        // 40 con × 225g = 9kg; 7% × (25 ngày nuôi + 7 ngày bán) = 20,16 -> 20,2kg; Điện = 40 × 32 × 1.000 = 1.280.000
        var reqs = Items(20.2m, 35_000L, 1_280_000L);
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
        // Mức chặn cứng 15% = 43,2 kg. Gửi 44 kg => bị chặn dù đã ghi Basis dài.
        var exFeed = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(44m, 35_000L, 1_280_000L, "Giải trình dài hợp lệ"), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.feed_exceeds_biological_cap", exFeed.Code);

        // Chống tách nhiều dòng nhỏ Feed để lách trần sinh học
        var splitItems = Items(22m, 35_000L, 1_280_000L, "Đợt A hợp lệ", null);
        splitItems.Add(new() { Category = "Feed", Description = "Thức ăn bổ sung", Quantity = 22m, Unit = "kg", UnitPrice = 35_000L, Basis = "Đợt B hợp lệ", CostBearer = "Batch" });
        var exSplit = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, splitItems, CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.feed_exceeds_biological_cap", exSplit.Code);

        // Giá tối đa 70.000 đ/kg lấy từ cấu hình, thông báo nêu đúng mức đang đặt
        var exFeedPrice = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(20.2m, 300_000L, 1_280_000L), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.feed_price_too_high", exFeedPrice.Code);
        Assert.Contains($"{70_000:N0} đ/kg", exFeedPrice.Message);
        var lower = CostNormEvaluator.DefaultConfig with { FeedUnitPriceHardMaxVnd = 45_000L };
        var exLower = Assert.Throws<BusinessRuleException>(() => CostNormEvaluator.ValidateModeP(batch, Items(20.2m, 46_000L, 1_280_000L), lower));
        Assert.Contains($"{45_000:N0} đ/kg", exLower.Message);
        CostNormEvaluator.ValidateModeP(batch, Items(20.2m, 300_000L, 1_280_000L), CostNormEvaluator.DefaultConfig with { FeedUnitPriceHardMaxVnd = 300_000L });

        // Trần điện nước 5.000 đ/hộp/ngày => 40 × 32 × 5.000 = 6.400.000 đ. Gửi 6.500.000 đ => chặn.
        var exUtil = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(20.2m, 35_000L, 6_500_000L, null, "Giải trình dài hợp lệ"), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.utilities_exceeds_cap", exUtil.Code);
    }

    [Fact]
    public void Utilities_deviation_requires_basis_and_is_high_risk()
    {
        var batch = SampleBatch();
        // Điện nước 2.000.000 đ (+56% => HighRisk) thiếu Basis => chặn
        var exUtilMissing = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateModeP(batch, Items(20.2m, 35_000L, 2_000_000L, utilBasis: ""), CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.cost_basis_required", exUtilMissing.Code);

        var valid = Items(20.2m, 48_000L, 2_000_000L, utilBasis: "Chạy thêm chiller làm mát theo hóa đơn EVN tháng 11");
        CostNormEvaluator.ValidateModeP(batch, valid, CostNormEvaluator.DefaultConfig);
        var (byId, summary) = CostNormEvaluator.EvaluateSaved(batch, Saved(valid), CostNormEvaluator.DefaultConfig);
        Assert.Equal("HighRisk", summary.OverallLevel);
        Assert.Equal("Ok", byId[2].Level);
        Assert.Equal("HighRisk", byId[3].Level);
    }

    [Fact]
    public void Feed_price_far_from_approved_median_only_warns_and_needs_five_batches()
    {
        var batch = SampleBatch();
        var items = Items(20.2m, 48_000L, 1_280_000L);
        // Giá lệch không bắt người nuôi giải trình.
        CostNormEvaluator.ValidateModeP(batch, items, CostNormEvaluator.DefaultConfig);

        var four = FeedPricePeers.From([28_000, 30_000, 30_000, 32_000]);
        Assert.Equal("Ok", CostNormEvaluator.EvaluateSaved(batch, Saved(items), CostNormEvaluator.DefaultConfig, four).ByItemId[2].Level);

        var five = FeedPricePeers.From([28_000, 30_000, 30_000, 32_000, 33_000]);
        Assert.Equal(new FeedPricePeers(30_000, 5), five);
        var eval = CostNormEvaluator.EvaluateSaved(batch, Saved(items), CostNormEvaluator.DefaultConfig, five).ByItemId[2];
        Assert.Equal("Warning", eval.Level);
        Assert.False(eval.RequiresBasis);
        Assert.Equal(60m, eval.DeviationPct);
        Assert.Contains("5 Lô đã duyệt", eval.Message);
    }

    [Fact]
    public void Server_computes_feed_kg_from_herd_weight_rate_and_funded_days()
    {
        // 100 con × 225 g = 22,5 kg; 7% × (30 + 7) ngày = 58,275 -> 58,3 kg. Số kg gửi lên bị bỏ qua.
        var batch = SampleBatch(qty: 100, days: 30);
        var computed = CostNormEvaluator.WithComputedFeed(batch, Items(999m, 30_000L, 3_700_000L), 22.5m, CostNormEvaluator.DefaultConfig);
        Assert.Equal(58.3m, computed[1].Quantity);
        Assert.Equal(1_749_000L, BatchService.Amount(computed[1].Quantity, computed[1].UnitPrice));
        Assert.Contains("37 ngày", computed[1].Basis);

        // Lô mở trước khi có luật 7 ngày bán: không cộng ngày bán.
        Assert.Equal(30, CostNormEvaluator.FundedDays(batch, CostNormEvaluator.DefaultConfig with { InvestorSaleDays = 0 }));

        var twoRows = Items(1m, 30_000L, 3_700_000L);
        twoRows.Add(new() { Category = "Feed", Description = "Thức ăn 2", Quantity = 1m, Unit = "kg", UnitPrice = 30_000L, CostBearer = "Batch" });
        var ex = Assert.Throws<BusinessRuleException>(() => CostNormEvaluator.WithComputedFeed(batch, twoRows, 22.5m, CostNormEvaluator.DefaultConfig));
        Assert.Equal("batch.feed_single_row", ex.Code);
    }

    private static List<StandardCostItem> Saved(IEnumerable<CostItemRequest> items) => items.Select((r, idx) => new StandardCostItem
    {
        CostRecordId = idx + 1, Category = r.Category, Description = r.Description,
        Quantity = r.Quantity, Unit = r.Unit, UnitPrice = r.UnitPrice, Basis = r.Basis, CostBearer = r.CostBearer,
    }).ToList();

    [Fact]
    public void Farm_utilities_overlap_detects_concurrent_batches_and_ignores_sequential_ones()
    {
        // Giao nhau khoảng ngày nuôi: 01/12..25/12 vs 15/12..10/01 => trùng; vs 25/12..15/01 => không trùng.
        var sA = new DateOnly(2026, 12, 1);
        var eA = new DateOnly(2026, 12, 25);
        Assert.True(CostNormEvaluator.RangesOverlap(sA, eA, new DateOnly(2026, 12, 15), new DateOnly(2027, 1, 10)));
        Assert.False(CostNormEvaluator.RangesOverlap(sA, eA, new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 15)));

        // Trại 520 hộp (mốc chuẩn 520.000 đ/ngày). Lô A (200 hộp × 2.000 đ = 400.000 đ/ngày) đang chạy,
        // Lô B (300 hộp × 1.200 đ = 360.000 đ/ngày, tổng 25 + 7 ngày = 11.520.000 đ).
        var batchB = SampleBatch(qty: 300, days: 25);
        var concurrent = new List<ConcurrentBatchUtilitiesResponse>
        {
            new("B-A", "Lô A", "InProduction", 200, sA, eA, 400_000L, 2_000L),
        };
        var overlap = CostNormEvaluator.EvaluateFarmUtilitiesOverlap(batchB, 11_520_000L, 520, concurrent, CostNormEvaluator.DefaultConfig);
        Assert.NotNull(overlap);
        Assert.Equal("HighRisk", overlap!.Level); // (400k + 360k = 760k) vs 520k => +46.2% (> 40%)
        Assert.Equal(760_000L, overlap.CombinedDailyUtilitiesVnd);
        Assert.Equal(520_000L, overlap.FarmDailyReferenceVnd);

        // Chặn cứng nếu tổng/ngày vượt trần toàn trại (vd khi trần mới hạ xuống 1.400 đ/hộp/ngày => trần trại 728.000 đ/ngày)
        var strictCfg = CostNormEvaluator.DefaultConfig with { UtilitiesRateHardMaxVnd = 1_400L };
        var ex = Assert.Throws<BusinessRuleException>(() =>
            CostNormEvaluator.ValidateFarmUtilitiesOverlap(batchB, 11_520_000L, 520, concurrent, strictCfg));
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
        values[ParamKeys.FeedPctMinPerDay] = 8m;
        var exFeed = Assert.Throws<BusinessRuleException>(() => ParameterAdminService.ValidateCostNormOrder(values));
        Assert.Equal("parameter.invalid_order", exFeed.Code);

        // Vốn góp không trả nhiều ngày bán hơn số ngày bán của Lô
        values[ParamKeys.FeedPctMinPerDay] = 5m;
        values[ParamKeys.InvestorSaleDays] = 15m;
        Assert.Throws<BusinessRuleException>(() => ParameterAdminService.ValidateCostNormOrder(values));
    }
}
