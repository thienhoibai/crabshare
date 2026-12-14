using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Batches;

/// <summary>Cấu hình định mức chi phí sản xuất Lô P đọc từ bảng platform_parameter theo ngày hiệu lực (BR-217, BR-218).</summary>
public sealed record CostNormConfigResponse(
    decimal FeedPctMinPerDay,
    decimal FeedPctDefaultPerDay,
    decimal FeedPctMaxPerDay,
    decimal FeedPctHardCapPerDay,
    long FeedUnitPriceRefVnd,
    long FeedUnitPriceHardMaxVnd,
    long UtilitiesRateDefaultVnd,
    long UtilitiesRateHardMaxVnd,
    decimal DeviationYellowPct,
    decimal DeviationRedPct);

/// <summary>Kết quả đánh giá định mức cho từng khoản chi phí: Ok (Xanh), Warning (Vàng), HighRisk (Đỏ).</summary>
public sealed record CostItemAssessmentResponse(
    string Level,
    decimal? DeviationPct,
    string? ReferenceLabel,
    string? Message,
    bool RequiresBasis);

/// <summary>Thông tin một Lô khác đang chạy/chờ duyệt trùng khoảng ngày nuôi tại cùng một trại.</summary>
public sealed record ConcurrentBatchUtilitiesResponse(
    string BatchCode,
    string Title,
    string Status,
    int PlannedQuantity,
    DateOnly StartDate,
    DateOnly EndDate,
    long DailyUtilitiesVnd,
    long RatePerBoxDayVnd);

/// <summary>Kết quả đối chiếu điện nước dùng chung toàn trại khi có nhiều Lô chạy song song (BR-081, BR-115).</summary>
public sealed record FarmUtilitiesOverlapResponse(
    string Level,
    int TotalFarmBoxes,
    int CombinedBoxes,
    long CombinedDailyUtilitiesVnd,
    long FarmDailyReferenceVnd,
    long FarmDailyHardCapVnd,
    decimal? DeviationPct,
    string? Message,
    IReadOnlyList<ConcurrentBatchUtilitiesResponse> ConcurrentBatches);

/// <summary>Tổng hợp đánh giá kế hoạch chi phí phục vụ Admin duyệt ngoại lệ (Tầng 2).</summary>
public sealed record CostPlanAssessmentResponse(
    string OverallLevel,
    int WarningCount,
    int HighRiskCount,
    string? Summary,
    FarmUtilitiesOverlapResponse? FarmUtilitiesOverlap = null);

/// <summary>
/// Kiểm soát 3 tầng cho chi phí sản xuất Lô P RAS (Thức ăn & Điện nước):
/// - Tầng 1: Chặn cứng trần sinh học (khẩu phần %/ngày, trần đơn giá thức ăn) & trần vận hành điện nước (đ/hộp/ngày).
/// - Tầng 2: Chấm mức độ lệch (Ok / Warning / HighRisk) theo cấu hình platform_parameter; bắt buộc nhập căn cứ (Basis) khi lệch chuẩn.
/// </summary>
public static class CostNormEvaluator
{
    public const int MinBasisLength = 8;

    public static CostNormConfigResponse DefaultConfig { get; } = new(
        ParamKeys.CostNormDefaults[ParamKeys.FeedPctMinPerDay],
        ParamKeys.CostNormDefaults[ParamKeys.FeedPctDefaultPerDay],
        ParamKeys.CostNormDefaults[ParamKeys.FeedPctMaxPerDay],
        ParamKeys.CostNormDefaults[ParamKeys.FeedPctHardCapPerDay],
        (long)ParamKeys.CostNormDefaults[ParamKeys.FeedUnitPriceRefVnd],
        (long)ParamKeys.CostNormDefaults[ParamKeys.FeedUnitPriceHardMaxVnd],
        (long)ParamKeys.CostNormDefaults[ParamKeys.UtilitiesRateDefaultVnd],
        (long)ParamKeys.CostNormDefaults[ParamKeys.UtilitiesRateHardMaxVnd],
        ParamKeys.CostNormDefaults[ParamKeys.CostDeviationYellowPct],
        ParamKeys.CostNormDefaults[ParamKeys.CostDeviationRedPct]);

    public static async Task<CostNormConfigResponse> LoadAsync(PlatformParameters parameters, DateTimeOffset? at = null, CancellationToken ct = default)
    {
        var snap = await parameters.SnapshotAsync(at, ct);
        decimal GetDec(string key) => snap.TryGetValue(key, out var v) ? v : ParamKeys.CostNormDefaults[key];
        long GetLong(string key) => (long)decimal.Truncate(GetDec(key));

        return new CostNormConfigResponse(
            FeedPctMinPerDay: GetDec(ParamKeys.FeedPctMinPerDay),
            FeedPctDefaultPerDay: GetDec(ParamKeys.FeedPctDefaultPerDay),
            FeedPctMaxPerDay: GetDec(ParamKeys.FeedPctMaxPerDay),
            FeedPctHardCapPerDay: GetDec(ParamKeys.FeedPctHardCapPerDay),
            FeedUnitPriceRefVnd: GetLong(ParamKeys.FeedUnitPriceRefVnd),
            FeedUnitPriceHardMaxVnd: GetLong(ParamKeys.FeedUnitPriceHardMaxVnd),
            UtilitiesRateDefaultVnd: GetLong(ParamKeys.UtilitiesRateDefaultVnd),
            UtilitiesRateHardMaxVnd: GetLong(ParamKeys.UtilitiesRateHardMaxVnd),
            DeviationYellowPct: GetDec(ParamKeys.CostDeviationYellowPct),
            DeviationRedPct: GetDec(ParamKeys.CostDeviationRedPct));
    }

    /// <summary>Kiểm tra chặt khi lưu kế hoạch chi phí hoặc gửi duyệt Lô P: chặn trần cứng và yêu cầu Basis khi lệch chuẩn.</summary>
    public static void ValidateModeP(Batch batch, IReadOnlyList<CostItemRequest> items, CostNormConfigResponse cfg)
    {
        if (batch.BatchMode != "P" || !batch.HasHolding || batch.SeedQuantity <= 0) return;

        var holdingDays = Math.Max(1, (int)batch.CycleDays);
        var seedTotalKg = ResolveSeedTotalKg(batch, items.Select(i => (i.Category, i.Unit, i.Quantity)));
        var totalUtilities = items.Where(i => i.Category == "Utilities").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));

        // Kiểm tra trần tổng điện nước toàn Lô (chống tách nhiều dòng Utilities nhỏ để lách trần).
        if (totalUtilities > 0)
        {
            var boxDays = (decimal)batch.SeedQuantity * holdingDays;
            var totalRate = totalUtilities / boxDays;
            if (totalRate > cfg.UtilitiesRateHardMaxVnd)
                throw new BusinessRuleException("batch.utilities_exceeds_cap",
                    $"Tổng chi phí điện, nước quy đổi ({Math.Round(totalRate):N0} đ/hộp/ngày) vượt trần cho phép ({cfg.UtilitiesRateHardMaxVnd:N0} đ/hộp/ngày).");
        }

        // Kiểm tra tổng khẩu phần thức ăn (kg) toàn Lô nếu nhập theo kg (chống tách nhiều dòng Feed để lách trần sinh học).
        var feedKgItems = items.Where(i => i.Category == "Feed" && i.Unit.Trim().Equals("kg", StringComparison.OrdinalIgnoreCase)).ToList();
        if (feedKgItems.Count > 0 && seedTotalKg > 0)
        {
            var totalFeedKg = feedKgItems.Sum(i => i.Quantity);
            var hardCapKg = Math.Max(1m, seedTotalKg * (cfg.FeedPctHardCapPerDay / 100m) * holdingDays);
            if (totalFeedKg > hardCapKg + 0.05m)
            {
                var dailyPct = totalFeedKg / (seedTotalKg * holdingDays) * 100m;
                throw new BusinessRuleException("batch.feed_exceeds_biological_cap",
                    $"Lượng thức ăn {totalFeedKg:0.#} kg ({dailyPct:0.#}%/ngày) là quá nhiều cho đàn cua — tối đa chỉ cho phép {hardCapKg:0.#} kg cả vụ ({cfg.FeedPctHardCapPerDay:0.#}% khối lượng đàn/ngày) để tránh dư thừa làm ô nhiễm nước RAS.");
            }
        }

        foreach (var item in items)
        {
            if (item.Category == "Feed")
            {
                var eval = EvaluateFeedItem(item.Quantity, item.Unit, item.UnitPrice, seedTotalKg, holdingDays, cfg, enforceHardCaps: true);
                RequireBasisIfFlagged(item.Description, item.Basis, eval);
            }
            else if (item.Category == "Utilities")
            {
                var amount = BatchService.Amount(item.Quantity, item.UnitPrice);
                var eval = EvaluateUtilitiesItem(amount, batch.SeedQuantity, holdingDays, cfg, enforceHardCaps: true);
                RequireBasisIfFlagged(item.Description, item.Basis, eval);
            }
        }
    }

    /// <summary>Đánh giá toàn bộ các khoản chi phí đã lưu để hiển thị badge/cảnh báo cho Operator và Admin.</summary>
    public static (IReadOnlyDictionary<long, CostItemAssessmentResponse> ByItemId, CostPlanAssessmentResponse Summary) EvaluateSaved(
        Batch batch, IReadOnlyList<StandardCostItem> items, CostNormConfigResponse cfg)
    {
        var map = new Dictionary<long, CostItemAssessmentResponse>();
        if (batch.BatchMode != "P" || !batch.HasHolding || batch.SeedQuantity <= 0 || items.Count == 0)
            return (map, new CostPlanAssessmentResponse("Ok", 0, 0, null));

        var holdingDays = Math.Max(1, (int)batch.CycleDays);
        var seedTotalKg = ResolveSeedTotalKg(batch, items.Select(i => (i.Category, i.Unit, i.Quantity)));

        var warningCount = 0;
        var highRiskCount = 0;
        var flaggedNames = new List<string>();

        foreach (var item in items)
        {
            CostItemAssessmentResponse? assessment = item.Category switch
            {
                "Feed" => EvaluateFeedItem(item.Quantity, item.Unit, (long)item.UnitPrice, seedTotalKg, holdingDays, cfg, enforceHardCaps: false),
                "Utilities" => EvaluateUtilitiesItem(BatchService.Amount(item.Quantity, item.UnitPrice), batch.SeedQuantity, holdingDays, cfg, enforceHardCaps: false),
                _ => null,
            };

            if (assessment is null) continue;
            map[item.CostRecordId] = assessment;
            if (assessment.Level == "HighRisk")
            {
                highRiskCount++;
                flaggedNames.Add(item.Description);
            }
            else if (assessment.Level == "Warning")
            {
                warningCount++;
                flaggedNames.Add(item.Description);
            }
        }

        var overall = highRiskCount > 0 ? "HighRisk" : warningCount > 0 ? "Warning" : "Ok";
        string? summary = overall switch
        {
            "HighRisk" => $"Có {highRiskCount} khoản vượt ngưỡng rủi ro cao ({string.Join(", ", flaggedNames)}) — cần kiểm tra kỹ căn cứ giải trình trước khi duyệt.",
            "Warning" => $"Có {warningCount} khoản lệch định mức chuẩn ({string.Join(", ", flaggedNames)}) — cần xem căn cứ giải trình ở tab Chi phí.",
            _ => "Các khoản thức ăn và điện nước đều nằm trong định mức chuẩn.",
        };

        return (map, new CostPlanAssessmentResponse(overall, warningCount, highRiskCount, summary));
    }

    private static readonly TimeSpan VnOffset = TimeSpan.FromHours(7);

    /// <summary>Xác định khoảng ngày sử dụng điện nước RAS của một Lô (theo giờ Việt Nam).</summary>
    public static (DateOnly Start, DateOnly End) ResolveHoldingWindow(Batch batch, DateOnly todayVn)
    {
        var days = Math.Max(1, (int)batch.CycleDays);
        var lead = Math.Max(1, (int)batch.SourcingLeadDays);
        DateOnly start;
        if (batch.StockedAt is { } stocked)
            start = DateOnly.FromDateTime(stocked.ToOffset(VnOffset).DateTime);
        else if (batch.ExpectedReceiptDate is { } receipt)
            start = receipt;
        else if (batch.FundingDeadline is { } deadline)
            start = DateOnly.FromDateTime(deadline.ToOffset(VnOffset).DateTime).AddDays(lead);
        else
            start = todayVn.AddDays(lead);

        return (start, start.AddDays(days));
    }

    public static bool RangesOverlap(DateOnly startA, DateOnly endA, DateOnly startB, DateOnly endB)
        => startA < endB && startB < endA;

    /// <summary>Chặn cứng nếu tổng điện nước/ngày của mọi Lô trùng kỳ tại cùng trại vượt trần toàn trại.</summary>
    public static void ValidateFarmUtilitiesOverlap(
        Batch batch,
        long currentUtilitiesTotal,
        int totalFarmBoxes,
        IReadOnlyList<ConcurrentBatchUtilitiesResponse> concurrentBatches,
        CostNormConfigResponse cfg)
    {
        if (batch.BatchMode != "P" || !batch.HasHolding || batch.SeedQuantity <= 0 || concurrentBatches.Count == 0)
            return;

        var holdingDays = Math.Max(1, (int)batch.CycleDays);
        var currentDaily = (long)decimal.Round((decimal)currentUtilitiesTotal / holdingDays, 0, MidpointRounding.AwayFromZero);
        var combinedDaily = currentDaily + concurrentBatches.Sum(x => x.DailyUtilitiesVnd);
        var combinedBoxes = batch.SeedQuantity + concurrentBatches.Sum(x => x.PlannedQuantity);
        var effectiveFarmBoxes = Math.Max(totalFarmBoxes, combinedBoxes);
        var farmDailyHardCap = effectiveFarmBoxes * cfg.UtilitiesRateHardMaxVnd;

        if (combinedDaily > farmDailyHardCap)
            throw new BusinessRuleException("batch.farm_utilities_overlap_cap",
                $"Tổng chi phí điện, nước/ngày của các Lô chạy trùng kỳ tại trại ({combinedDaily:N0} đ/ngày) vượt trần cho phép của toàn trại ({farmDailyHardCap:N0} đ/ngày cho {effectiveFarmBoxes} hộp).");
    }

    /// <summary>Đánh giá trùng kỳ điện nước cấp Trại để cảnh báo cho Admin duyệt Lô.</summary>
    public static FarmUtilitiesOverlapResponse? EvaluateFarmUtilitiesOverlap(
        Batch batch,
        long currentUtilitiesTotal,
        int totalFarmBoxes,
        IReadOnlyList<ConcurrentBatchUtilitiesResponse> concurrentBatches,
        CostNormConfigResponse cfg)
    {
        if (batch.BatchMode != "P" || !batch.HasHolding || batch.SeedQuantity <= 0 || concurrentBatches.Count == 0)
            return null;

        var holdingDays = Math.Max(1, (int)batch.CycleDays);
        var currentDaily = (long)decimal.Round((decimal)currentUtilitiesTotal / holdingDays, 0, MidpointRounding.AwayFromZero);
        var combinedDaily = currentDaily + concurrentBatches.Sum(x => x.DailyUtilitiesVnd);
        var combinedBoxes = batch.SeedQuantity + concurrentBatches.Sum(x => x.PlannedQuantity);
        var effectiveFarmBoxes = Math.Max(totalFarmBoxes, combinedBoxes);
        var farmDailyRef = effectiveFarmBoxes * cfg.UtilitiesRateDefaultVnd;
        var farmDailyHardCap = effectiveFarmBoxes * cfg.UtilitiesRateHardMaxVnd;

        var devPct = farmDailyRef > 0
            ? decimal.Round((combinedDaily - farmDailyRef) * 100m / farmDailyRef, 1)
            : 0m;
        var anyPeerHigh = concurrentBatches.Any(x =>
            x.RatePerBoxDayVnd > cfg.UtilitiesRateDefaultVnd * (1m + cfg.DeviationYellowPct / 100m));

        var level = devPct > cfg.DeviationRedPct
            ? "HighRisk"
            : devPct > cfg.DeviationYellowPct || anyPeerHigh
                ? "Warning"
                : "Ok";

        var message = level switch
        {
            "HighRisk" => $"Trại đang có {concurrentBatches.Count} Lô chạy trùng kỳ: tổng điện nước toàn trại là {combinedDaily:N0} đ/ngày, cao hơn +{devPct:0.#}% so với mốc chuẩn {farmDailyRef:N0} đ/ngày ({effectiveFarmBoxes} hộp) — kiểm tra kỹ nguy cơ thu trùng.",
            "Warning" when devPct > cfg.DeviationYellowPct => $"Trại đang có {concurrentBatches.Count} Lô chạy trùng kỳ: tổng điện nước toàn trại là {combinedDaily:N0} đ/ngày (+{devPct:0.#}% so với mốc chuẩn {farmDailyRef:N0} đ/ngày).",
            "Warning" => $"Trại đang có {concurrentBatches.Count} Lô chạy trùng kỳ trong đó có Lô vượt định mức điện nước (tổng {combinedDaily:N0} đ/ngày trên mốc chuẩn {farmDailyRef:N0} đ/ngày).",
            _ => $"Trại đang có {concurrentBatches.Count} Lô chạy trùng kỳ: tổng điện nước {combinedDaily:N0} đ/ngày nằm trong mốc chuẩn toàn trại ({farmDailyRef:N0} đ/ngày).",
        };

        return new FarmUtilitiesOverlapResponse(
            level, effectiveFarmBoxes, combinedBoxes, combinedDaily, farmDailyRef, farmDailyHardCap,
            devPct, message, concurrentBatches);
    }

    public static string MergeLevel(string a, string b) => WorstLevel(a, b);

    private static void RequireBasisIfFlagged(string description, string? basis, CostItemAssessmentResponse eval)
    {
        if (!eval.RequiresBasis) return;
        var trimmed = basis?.Trim() ?? "";
        if (trimmed.Length < MinBasisLength)
            throw new BusinessRuleException("batch.cost_basis_required",
                $"Khoản \"{description}\" lệch định mức chuẩn ({eval.Message}). Vui lòng nhập căn cứ giải trình (tối thiểu {MinBasisLength} ký tự).");
    }

    private static decimal ResolveSeedTotalKg(Batch batch, IEnumerable<(string Category, string Unit, decimal Quantity)> items)
    {
        var seed = items.FirstOrDefault(i => i.Category == "Seed");
        if (!string.IsNullOrEmpty(seed.Category) && seed.Unit.Trim().Equals("kg", StringComparison.OrdinalIgnoreCase) && seed.Quantity > 0)
            return seed.Quantity;
        var avgG = batch.ExpectedAvgWeightG is > 0 ? batch.ExpectedAvgWeightG.Value : 225;
        return batch.SeedQuantity * (decimal)avgG / 1000m;
    }

    private static CostItemAssessmentResponse EvaluateFeedItem(
        decimal quantity, string unit, long unitPrice, decimal seedTotalKg, int holdingDays, CostNormConfigResponse cfg, bool enforceHardCaps)
    {
        var amount = BatchService.Amount(quantity, unitPrice);
        var defaultKg = seedTotalKg > 0
            ? Math.Max(1m, Math.Round(seedTotalKg * (cfg.FeedPctDefaultPerDay / 100m) * holdingDays, 1, MidpointRounding.AwayFromZero))
            : 0m;
        var defaultAmount = defaultKg > 0 ? BatchService.Amount(defaultKg, cfg.FeedUnitPriceRefVnd) : 0L;
        var devAmountPct = defaultAmount > 0 ? decimal.Round((amount - defaultAmount) * 100m / defaultAmount, 1) : 0m;

        var isKg = unit.Trim().Equals("kg", StringComparison.OrdinalIgnoreCase);
        if (isKg && seedTotalKg > 0)
        {
            var dailyPct = quantity / (seedTotalKg * holdingDays) * 100m;
            var minKg = seedTotalKg * (cfg.FeedPctMinPerDay / 100m) * holdingDays;
            var maxKg = seedTotalKg * (cfg.FeedPctMaxPerDay / 100m) * holdingDays;
            var hardCapKg = Math.Max(1m, seedTotalKg * (cfg.FeedPctHardCapPerDay / 100m) * holdingDays);

            if (enforceHardCaps)
            {
                if (quantity > hardCapKg + 0.05m)
                    throw new BusinessRuleException("batch.feed_exceeds_biological_cap",
                        $"Lượng thức ăn {quantity:0.#} kg ({dailyPct:0.#}%/ngày) là quá nhiều cho đàn cua — tối đa chỉ cho phép {hardCapKg:0.#} kg cả vụ ({cfg.FeedPctHardCapPerDay:0.#}% khối lượng đàn/ngày) để tránh dư thừa làm ô nhiễm nước RAS.");
                if (unitPrice > cfg.FeedUnitPriceHardMaxVnd)
                    throw new BusinessRuleException("batch.feed_price_too_high",
                        $"Đơn giá thức ăn ({unitPrice:N0} đ/kg) vượt trần cho phép ({cfg.FeedUnitPriceHardMaxVnd:N0} đ/kg).");
            }

            // Chiều 1: đánh giá số lượng theo dải [MinPct, MaxPct]
            var qtyLevel = "Ok";
            string? qtyMsg = null;
            var matchesAutoMin = Math.Abs(quantity - defaultKg) <= 0.1m;
            if (!matchesAutoMin)
            {
                if (quantity > maxKg + 0.05m)
                {
                    var midHigh = cfg.FeedPctMaxPerDay + (cfg.FeedPctHardCapPerDay - cfg.FeedPctMaxPerDay) * 0.5m;
                    qtyLevel = dailyPct >= midHigh ? "HighRisk" : "Warning";
                    qtyMsg = $"khẩu phần {dailyPct:0.#}%/ngày vượt chuẩn tối đa {cfg.FeedPctMaxPerDay:0.#}%/ngày";
                }
                else if (quantity < minKg - 0.05m && minKg >= 1m)
                {
                    qtyLevel = dailyPct < cfg.FeedPctMinPerDay * 0.5m ? "HighRisk" : "Warning";
                    qtyMsg = $"khẩu phần {dailyPct:0.#}%/ngày thấp hơn mức tối thiểu {cfg.FeedPctMinPerDay:0.#}%/ngày";
                }
            }

            // Chiều 2: đánh giá đơn giá so với FeedUnitPriceRefVnd
            var priceDevPct = cfg.FeedUnitPriceRefVnd > 0
                ? (unitPrice - cfg.FeedUnitPriceRefVnd) * 100m / cfg.FeedUnitPriceRefVnd
                : 0m;
            var priceLevel = "Ok";
            string? priceMsg = null;
            if (priceDevPct > cfg.DeviationRedPct)
            {
                priceLevel = "HighRisk";
                priceMsg = $"đơn giá {unitPrice:N0} đ/kg cao hơn tham chiếu {priceDevPct:0.#}%";
            }
            else if (priceDevPct > cfg.DeviationYellowPct)
            {
                priceLevel = "Warning";
                priceMsg = $"đơn giá {unitPrice:N0} đ/kg cao hơn tham chiếu {priceDevPct:0.#}%";
            }
            else if (priceDevPct < -50m)
            {
                priceLevel = "Warning";
                priceMsg = $"đơn giá {unitPrice:N0} đ/kg thấp bất thường ({priceDevPct:0.#}%)";
            }

            var finalLevel = WorstLevel(qtyLevel, priceLevel);
            var reasons = new[] { qtyMsg, priceMsg }.Where(s => !string.IsNullOrEmpty(s)).ToList();
            var refLabel = $"Chuẩn {cfg.FeedPctMinPerDay:0.#}–{cfg.FeedPctMaxPerDay:0.#}%/ngày (~{defaultKg:0.#} kg) · {cfg.FeedUnitPriceRefVnd:N0} đ/kg";
            var msg = reasons.Count > 0 ? string.Join("; ", reasons) : $"Khẩu phần {dailyPct:0.#}%/ngày · nằm trong định mức chuẩn";
            return new CostItemAssessmentResponse(finalLevel, devAmountPct, refLabel, msg, finalLevel != "Ok");
        }

        // Trường hợp đơn vị khác kg (vd: gói/con) — kiểm tra theo tổng tiền quy đổi để không thể lách bằng cách đổi đơn vị.
        if (defaultAmount > 0)
        {
            var hardMaxAmount = BatchService.Amount(
                Math.Max(1m, seedTotalKg * (cfg.FeedPctHardCapPerDay / 100m) * holdingDays),
                cfg.FeedUnitPriceHardMaxVnd);
            if (enforceHardCaps && amount > hardMaxAmount)
                throw new BusinessRuleException("batch.feed_exceeds_biological_cap",
                    $"Tổng chi phí thức ăn ({amount:N0} đ) vượt trần tối đa cho phép ({hardMaxAmount:N0} đ).");

            var level = devAmountPct > cfg.DeviationRedPct
                ? "HighRisk"
                : devAmountPct > cfg.DeviationYellowPct || devAmountPct < -50m
                    ? "Warning"
                    : "Ok";
            var refLabel = $"Tham chiếu ~{defaultAmount:N0} đ ({defaultKg:0.#} kg × {cfg.FeedUnitPriceRefVnd:N0} đ/kg)";
            var msg = level == "Ok"
                ? "Nằm trong định mức chuẩn"
                : $"Lệch {(devAmountPct >= 0 ? "+" : "")}{devAmountPct:0.#}% so với chi phí thức ăn tham chiếu";
            return new CostItemAssessmentResponse(level, devAmountPct, refLabel, msg, level != "Ok");
        }

        return new CostItemAssessmentResponse("Ok", 0m, null, "Đạt chuẩn", false);
    }

    private static CostItemAssessmentResponse EvaluateUtilitiesItem(
        long amount, int plannedQuantity, int holdingDays, CostNormConfigResponse cfg, bool enforceHardCaps)
    {
        var boxDays = (decimal)plannedQuantity * holdingDays;
        if (boxDays <= 0) return new CostItemAssessmentResponse("Ok", 0m, null, "Đạt chuẩn", false);

        var rate = amount / boxDays;
        if (enforceHardCaps && rate > cfg.UtilitiesRateHardMaxVnd)
            throw new BusinessRuleException("batch.utilities_exceeds_cap",
                $"Chi phí điện, nước quy đổi ({Math.Round(rate):N0} đ/hộp/ngày) vượt trần cho phép ({cfg.UtilitiesRateHardMaxVnd:N0} đ/hộp/ngày).");

        var devPct = cfg.UtilitiesRateDefaultVnd > 0
            ? decimal.Round((rate - cfg.UtilitiesRateDefaultVnd) * 100m / cfg.UtilitiesRateDefaultVnd, 1)
            : 0m;

        var level = devPct > cfg.DeviationRedPct
            ? "HighRisk"
            : devPct > cfg.DeviationYellowPct || devPct < -50m
                ? "Warning"
                : "Ok";

        var refLabel = $"Chuẩn {cfg.UtilitiesRateDefaultVnd:N0} đ/hộp/ngày (~{cfg.UtilitiesRateDefaultVnd * plannedQuantity * holdingDays:N0} đ)";
        var msg = level switch
        {
            "HighRisk" => $"Quy đổi {Math.Round(rate):N0} đ/hộp/ngày, cao hơn định mức +{devPct:0.#}%",
            "Warning" when devPct > 0 => $"Quy đổi {Math.Round(rate):N0} đ/hộp/ngày, cao hơn định mức +{devPct:0.#}%",
            "Warning" => $"Quy đổi {Math.Round(rate):N0} đ/hộp/ngày, thấp bất thường ({devPct:0.#}%)",
            _ => $"Quy đổi {Math.Round(rate):N0} đ/hộp/ngày · nằm trong định mức chuẩn",
        };
        return new CostItemAssessmentResponse(level, devPct, refLabel, msg, level != "Ok");
    }

    private static string WorstLevel(string a, string b)
    {
        if (a == "HighRisk" || b == "HighRisk") return "HighRisk";
        if (a == "Warning" || b == "Warning") return "Warning";
        return "Ok";
    }
}
