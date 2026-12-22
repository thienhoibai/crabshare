namespace CrabShare.Api.Features.Batches;

public sealed record InputWeightBracketDefinition(string Id, string Label, int MinG, int MaxG, int RepresentativeG);

/// <summary>
/// Danh mục khoảng cỡ cua đầu vào chuẩn trên server cho quy trình WF-04 V2.
/// Trọng lượng đại diện chỉ dùng cho dự toán vốn và ngân sách; kiểm đầu vào dùng chính xác [MinG, MaxG] (gồm hai cận).
/// </summary>
public static class InputWeightBrackets
{
    public static readonly IReadOnlyList<InputWeightBracketDefinition> All =
    [
        new("100-125", "100–125 g/con", 100, 125, 113),
        new("125-150", "125–150 g/con", 125, 150, 138),
        new("150-200", "150–200 g/con", 150, 200, 175),
        new("200-250", "200–250 g/con", 200, 250, 225),
        new("250-300", "250–300 g/con", 250, 300, 275),
        new("300-350", "300–350 g/con", 300, 350, 325),
        new("350-400", "350–400 g/con", 350, 400, 375),
        // Legacy brackets retained for existing batches and historical records.
        new("250-350", "250–350 g/con", 250, 350, 300),
        new("350-450", "350–450 g/con", 350, 450, 400),
    ];

    public static InputWeightBracketDefinition? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var key = id.Trim();
        return All.FirstOrDefault(b => string.Equals(b.Id, key, StringComparison.OrdinalIgnoreCase));
    }

    public static InputWeightBracketDefinition? FindByRepresentativeG(int? avgG)
    {
        if (avgG is not > 0) return null;
        return All.FirstOrDefault(b => b.RepresentativeG == avgG.Value)
            ?? All.MinBy(b => Math.Abs(b.RepresentativeG - avgG.Value));
    }

    public static long ComputeBudgetVnd(int quantity, int representativeWeightG, decimal pricePerKgVnd)
        => quantity <= 0 || representativeWeightG <= 0 || pricePerKgVnd <= 0
            ? 0L
            : (long)decimal.Round((decimal)quantity * representativeWeightG * pricePerKgVnd / 1000m, 0, MidpointRounding.AwayFromZero);
}
