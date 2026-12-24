using System.Globalization;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

/// <summary>
/// Format tên quy cách chào bán theo khoảng gram từ GradeRuleSet của Lô (đồng bộ với Bước 1 thiết lập).
/// </summary>
internal static class SpecWeightLabels
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static string FormatRange(string sizeCode, GradeRule? rule, string fallbackName)
    {
        if (rule?.LowerBound is not { } from)
            return string.Equals(sizeCode, "OUT", StringComparison.OrdinalIgnoreCase) ? "Ngoài chuẩn" : fallbackName;

        var lower = rule.Boundary is "UpperInclusive" or "BothExclusive" ? "Trên " : "Từ ";
        var upper = rule.Boundary is "UpperInclusive" or "BothInclusive" ? "đến" : "đến dưới";
        var fromText = from.ToString("0.##", Vi);
        if (rule.UpperBound is { } to)
            return $"{lower}{fromText} {upper} {to.ToString("0.##", Vi)} g";

        return $"{lower}{fromText} g trở lên";
    }

    public static async Task<Dictionary<string, GradeRule>> LoadSizeRulesAsync(
        AppDbContext db,
        long? gradeRuleSetId,
        string crabType,
        CancellationToken ct)
    {
        List<GradeRule> rules = [];
        if (gradeRuleSetId is { } id)
        {
            rules = await db.GradeRules.AsNoTracking()
                .Where(r => r.RuleSetId == id && r.RuleKind == "Size" && r.Metric == "WeightG")
                .ToListAsync(ct);
        }

        if (rules.Count == 0)
        {
            rules = await db.GradeRuleSets.AsNoTracking()
                .Where(s => s.CrabType == crabType && s.Status == "Active")
                .SelectMany(s => s.Rules.Where(r => r.RuleKind == "Size" && r.Metric == "WeightG"))
                .ToListAsync(ct);
        }

        return BySize(rules);
    }

    /// <summary>Quy tắc khoảng cân theo mã cỡ.</summary>
    public static Dictionary<string, GradeRule> BySize(IEnumerable<GradeRule> rules)
    {
        var map = new Dictionary<string, GradeRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rules)
        {
            if (!string.IsNullOrWhiteSpace(r.ResultLabel))
                map.TryAdd(r.ResultLabel, r);
        }
        return map;
    }
}
