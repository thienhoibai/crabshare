using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Grading;

public static class GradeLabels
{
    public const string Out = "OUT";
    /// <summary>Mã cũ "Đặc cấp": từ phương án A chỉ còn đạt / chưa đạt nên Đặc cấp được xem như Đạt (G1), không còn được đề xuất hay duyệt mới.</summary>
    public const string Special = "SPECIAL";
    /// <summary>Đạt: chắc thịt (cua thịt, cua cái non) hoặc có gạch (cua gạch, cua gạch dầu).</summary>
    public const string Grade1 = "G1";
    /// <summary>Chưa đạt: chưa chắc thịt hoặc không có gạch; là dưới chuẩn, chỉ bán qua đơn có hoá đơn.</summary>
    public const string Below = "BELOW";
    public const string Pass = Grade1;

    public static int SizeRank(string? size) => size switch { "M" => 1, "L" => 2, "XL" => 3, "XXL" => 4, _ => 0 };
    /// <summary>Hạng chỉ còn hai mức: đạt (1) và chưa đạt (0). Mã cũ SPECIAL tính như đạt.</summary>
    public static int GradeRank(string? grade) => grade switch { Special or Grade1 => 1, _ => 0 };

    /// <summary>Quy về hai mức đạt / chưa đạt: kết quả SPECIAL của bộ quy tắc cũ thành G1.</summary>
    public static string? Normalize(string? grade) => grade == Special ? Grade1 : grade;
    public static bool IsSize(string? s) => s is "M" or "L" or "XL" or "XXL" or Out;
    public static bool IsGrade(string? g) => g is Special or Grade1 or Below;

    /// <summary>BR-158: ngoài quy cách hoặc mức C dưới ngưỡng là dưới chuẩn.</summary>
    public static bool IsSubstandard(string size, string grade) => size == Out || grade == Below;

    /// <summary>Mã quy cách hàng (V019): FAT/ROE/YFC/OIL-size-hạng; ngoài quy cách chỉ có một quy cách OUT-G1.</summary>
    public static string? SpecCode(string crabType, string size, string grade)
    {
        var abbr = crabType switch
        {
            "FatteningMudCrab" => "FAT", "RoeCrab" => "ROE", "YoungFemaleCrab" => "YFC", "OilRoeCrab" => "OIL", _ => null,
        };
        if (abbr is null || grade == Below) return null;
        return size == Out ? $"{abbr}-OUT-G1" : $"{abbr}-{size}-{grade}";
    }
}

/// <summary>
/// Phán quyết gạch cua của Nhân viên kiểm phẩm theo thang giai đoạn buồng trứng cua bùn cái Scylla paramamosain
/// (Huang et al., Fishes 2026 DOI 10.3390/fishes11070388 &amp; Animals 2026 DOI 10.3390/ani16223674):
/// None = Giai đoạn I–II (không có gạch / chưa phát triển),
/// Low  = Giai đoạn III–IV (gạch ít / đang phát triển, chưa thành thục thương mại),
/// High = Giai đoạn V (gạch nhiều / đầy gạch, thành thục thương mại).
/// </summary>
public static class RoeAssessments
{
    public const string None = "None";
    public const string Low = "Low";
    public const string High = "High";

    public static bool IsValid(string? value) => value is None or Low or High;

    /// <summary>Cua gạch và cua gạch dầu phân hạng theo gạch và cảm quan nên bắt buộc QC phán quyết gạch (BR-038, BR-227).</summary>
    public static bool IsRequiredFor(string crabType) => crabType is "RoeCrab" or "OilRoeCrab";

    /// <summary>
    /// Hạng cuối tối đa theo mức gạch QC phán quyết (lô Cua gạch và Cua gạch dầu). Phương án A: chỉ gạch nhiều (Gđ V, thành thục)
    /// là "Có gạch" → được duyệt Đạt (G1); gạch ít (Gđ III–IV) và không có gạch đều là "Không có gạch" → Chưa đạt (BELOW).
    /// </summary>
    public static string? MaxAllowedGrade(string crabType, string? roeAssessment) => (crabType, roeAssessment) switch
    {
        ("RoeCrab" or "OilRoeCrab", None or Low) => GradeLabels.Below,
        ("RoeCrab" or "OilRoeCrab", High) => GradeLabels.Grade1,
        _ => null,
    };

    public static string? DescribeVi(string? roeAssessment) => roeAssessment switch
    {
        None => "Không có gạch (Gđ I–II)",
        Low => "Gạch ít · Đang phát triển (Gđ III–IV)",
        High => "Gạch nhiều · Thành thục (Gđ V)",
        _ => null,
    };
}

public static class HoldReasons
{
    public const string NearThreshold = "NearThreshold";
    public const string ImageQuality = "ImageQuality";
    public const string LowConfidence = "LowConfidence";
    public const string CaliperRequired = "CaliperRequired";
    public const string SensoryPending = "SensoryPending";
    public const string QcHold = "QcHold";
    /// <summary>Khối lượng ngoài khoảng của cua bùn hoặc không khớp chiều dài mai (cân trạm lỗi, gõ nhầm đơn vị): QC thấy cờ này khi duyệt.</summary>
    public const string WeightSuspect = "WeightSuspect";

    public static IReadOnlyList<string> Parse(string? value)
        => string.IsNullOrWhiteSpace(value) ? [] : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static string? Join(IEnumerable<string> reasons)
    {
        var list = reasons.Distinct().ToList();
        return list.Count == 0 ? null : string.Join(',', list);
    }
}

/// <summary>Số đo đưa vào đề xuất. Chiều dài mai chỉ dùng khi đo bằng thước kẹp hoặc AI đủ tin cậy (BR-153, BR-226).</summary>
public sealed record GradeInput(decimal WeightG, decimal? CarapaceLengthCm, decimal? EdgeBandMm, decimal? AiConfidence, string? ImageQuality,
    bool CarapaceFromCaliper, decimal ConfidenceThreshold);

public sealed record GradeProposal(string Size, decimal? CIndex, string? CLevel, string? Sensory, string? Grade, IReadOnlyList<string> HoldReasons)
{
    public string Status => HoldReasons.Count == 0 ? "Draft" : "Hold";
}

/// <summary>
/// Đề xuất phân hạng từ số đo theo bộ quy tắc của Lô (BR-038, BR-153, BR-155, BR-227). Hệ thống chỉ đề xuất;
/// Nhân viên kiểm phẩm kiểm cảm quan rồi mới duyệt. C = khối lượng (g) ÷ CL (cm)³ là chỉ số hình thái, không phải tỷ lệ thịt.
/// </summary>
public static class GradeEngine
{
    public static bool UsesCIndex(IEnumerable<GradeRule> rules) => rules.Any(r => r.RuleKind == "PhysicalFactor" && r.Metric == "CIndex");

    /// <summary>Giới hạn nhập tay ở API: ngoài khoảng này gần như chắc là gõ nhầm.</summary>
    public const decimal MinWeightG = 30, MaxWeightG = 1500;

    /// <summary>Cua thương phẩm thường 250–500 g/con, 500–750 g vẫn gặp; trên 1.000 g là hiếm nên gắn cờ để kiểm phẩm cân lại.</summary>
    public const decimal SuspectAboveWeightG = 1000;

    /// <summary>C = W ÷ CL³ của cua thật nằm khoảng 0,4–1,2; ngoài 0,4–2 gần như chắc là cân hoặc số đo sai.</summary>
    public const decimal MinPlausibleCIndex = 0.4m, MaxPlausibleCIndex = 2m;

    /// <summary>Khối lượng đáng ngờ: ngoài khoảng của cua thương phẩm, hoặc lệch hẳn so với chiều dài mai đo được.</summary>
    public static bool WeightSuspect(decimal weightG, decimal? carapaceLengthCm)
    {
        if (weightG < MinWeightG || weightG > SuspectAboveWeightG) return true;
        if (carapaceLengthCm is not { } cl || cl <= 0) return false;
        var c = weightG / (cl * cl * cl);
        return c < MinPlausibleCIndex || c > MaxPlausibleCIndex;
    }

    public static decimal CIndex(decimal weightG, decimal carapaceLengthCm)
        => decimal.Round(weightG / (carapaceLengthCm * carapaceLengthCm * carapaceLengthCm), 4, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Khoảng cân của một khối lượng theo bộ quy tắc; ngoài mọi khoảng là OUT (BR-158). Hai khoảng cùng chứa một số gram là lỗi
    /// cấu hình, báo ra chứ không tự chọn một.
    /// </summary>
    public static string SizeOf(IEnumerable<GradeRule> rules, decimal weightG)
    {
        var labels = rules.Where(r => r.RuleKind == "Size" && r.Metric == "WeightG" && Matches(r, weightG))
            .Select(r => r.ResultLabel).Distinct().ToList();
        if (labels.Count > 1)
            throw new BusinessRuleException("grading.rules_overlap",
                $"Bộ quy tắc phân hạng có hai khoảng cân cùng chứa {weightG:0.#} g ({string.Join(", ", labels)}). Admin cần sửa bộ quy tắc.");
        return labels.Count == 0 ? GradeLabels.Out : labels[0];
    }

    public static GradeProposal Propose(IReadOnlyCollection<GradeRule> rules, decimal nearThresholdPct, GradeInput input)
    {
        var holds = new List<string>();
        var sizeRules = rules.Where(r => r.RuleKind == "Size" && r.Metric == "WeightG").ToList();
        var size = SizeOf(sizeRules, input.WeightG); // BR-158: nhỏ hơn M là ngoài quy cách
        if (IsNear(sizeRules, input.WeightG, nearThresholdPct)) holds.Add(HoldReasons.NearThreshold);

        // Ảnh lỗi hoặc AI không chắc thì bắt buộc đo thước kẹp (BR-226), trừ khi đã có số thước kẹp.
        var aiUntrusted = !input.CarapaceFromCaliper &&
                          (input.ImageQuality is "Poor" or "Unusable" || input.AiConfidence is { } conf && conf < input.ConfidenceThreshold);
        if (!input.CarapaceFromCaliper && input.ImageQuality is "Poor" or "Unusable") holds.Add(HoldReasons.ImageQuality);
        if (!input.CarapaceFromCaliper && input.AiConfidence is { } c && c < input.ConfidenceThreshold) holds.Add(HoldReasons.LowConfidence);

        var trustedLength = aiUntrusted ? null : input.CarapaceLengthCm;
        if (WeightSuspect(input.WeightG, trustedLength)) holds.Add(HoldReasons.WeightSuspect);

        decimal? cIndex = null;
        string? cLevel = null;
        if (UsesCIndex(rules))
        {
            var length = trustedLength;
            if (length is { } cl and > 0)
            {
                cIndex = CIndex(input.WeightG, cl);
                var cRules = rules.Where(r => r.RuleKind == "PhysicalFactor" && r.Metric == "CIndex").ToList();
                cLevel = GradeLabels.Normalize(Classify(cRules, cIndex.Value)) ?? GradeLabels.Below;
                if (IsNearPassMark(cRules, cIndex.Value, nearThresholdPct)) holds.Add(HoldReasons.NearThreshold);
            }
            else holds.Add(HoldReasons.CaliperRequired);
        }

        string? sensory = null;
        var sensoryRules = rules.Where(r => r.RuleKind == "Sensory" && r.Metric == "EdgeBandMm").ToList();
        if (sensoryRules.Count > 0 && input.EdgeBandMm is { } band && !(aiUntrusted && input.ImageQuality is "Unusable"))
        {
            sensory = GradeLabels.Normalize(Classify(sensoryRules, band));
            if (IsNearPassMark(sensoryRules, band, nearThresholdPct)) holds.Add(HoldReasons.NearThreshold);
        }

        var levels = new[] { cLevel, sensory }.Where(l => l is not null).ToList();
        var grade = levels.Count == 0 ? null : levels.MinBy(GradeLabels.GradeRank);
        if (grade is null && !holds.Contains(HoldReasons.CaliperRequired)) holds.Add(HoldReasons.SensoryPending);
        if (UsesCIndex(rules) && cLevel is null) grade = null;
        return new GradeProposal(size, cIndex, cLevel, sensory, grade, holds.Distinct().ToList());
    }

    /// <summary>Nhãn của quy tắc chứa giá trị; null nếu không quy tắc nào chứa.</summary>
    public static string? Classify(IEnumerable<GradeRule> rules, decimal value)
        => rules.OrderBy(r => r.SortOrder).FirstOrDefault(r => Matches(r, value))?.ResultLabel;

    public static bool Matches(GradeRule rule, decimal x)
    {
        var lowerIncl = rule.Boundary is "LowerInclusive" or "BothInclusive";
        var upperIncl = rule.Boundary is "UpperInclusive" or "BothInclusive";
        var aboveLower = rule.LowerBound is not { } lo || x > lo || (lowerIncl && x == lo);
        var belowUpper = rule.UpperBound is not { } hi || x < hi || (upperIncl && x == hi);
        return aboveLower && belowUpper;
    }

    /// <summary>
    /// Cận ngưỡng của mức chất lượng chỉ tính ở mốc chia đạt / chưa đạt (cận của quy tắc BELOW). Mốc Đặc cấp–Cấp 1 của bộ quy tắc cũ
    /// không còn đổi kết quả nên không giữ lại vì nó.
    /// </summary>
    public static bool IsNearPassMark(IEnumerable<GradeRule> rules, decimal x, decimal nearPct)
        => IsNear(rules.Where(r => r.ResultLabel == GradeLabels.Below), x, nearPct);

    /// <summary>Số đo cách một ngưỡng không quá near% của ngưỡng đó thì vào Hold (BR-155: cận ngưỡng).</summary>
    public static bool IsNear(IEnumerable<GradeRule> rules, decimal x, decimal nearPct)
    {
        if (nearPct <= 0) return false;
        foreach (var r in rules)
            foreach (var bound in new[] { r.LowerBound, r.UpperBound })
                if (bound is { } b && b > 0 && Math.Abs(x - b) <= b * nearPct / 100m)
                    return true;
        return false;
    }
}
