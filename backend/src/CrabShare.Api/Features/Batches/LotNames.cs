using System.Text.RegularExpressions;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

/// <summary>Tên một Lô mà người gọi được biết, để màn hình gọi Lô bằng tên.</summary>
public sealed record LotNameResponse(string Code, string Title);

/// <summary>
/// Không ai nhớ được mã Lô, nên câu chữ tới tay người dùng phải gọi Lô bằng tên. Dữ liệu lưu (cảnh báo, ghi chú lệnh chi…)
/// vẫn ghi "Lô {mã}" để đối soát; đổi sang tên lúc trả ra hoặc lúc gửi đi, nên câu đã lưu từ trước cũng đọc được.
/// </summary>
public static partial class LotNames
{
    [GeneratedRegex(@"\b(?<word>[Ll]ô)(?<gap>:? )(?<code>[A-Za-z0-9]+(?:-[A-Za-z0-9]+)+)")]
    private static partial Regex Mention();

    /// <summary>"Lô Cua gạch tháng 12"; tên đã mở đầu bằng "Lô" thì giữ nguyên.</summary>
    public static string Call(string title) => StartsWithLot(title) ? title : $"Lô {title}";

    /// <summary>Đổi trong câu của đúng một Lô đã biết tên.</summary>
    public static string Use(string text, string code, string? title)
        => string.IsNullOrWhiteSpace(title) ? text : Replace(text, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [code] = title });

    /// <summary>Trả về hàm đổi mọi "Lô {mã}" có trong các câu đã cho. Mã không có thật thì giữ nguyên câu.</summary>
    public static async Task<Func<string, string>> ForAsync(AppDbContext db, IEnumerable<string?> texts, CancellationToken ct)
    {
        var codes = texts.OfType<string>().SelectMany(t => Mention().Matches(t)).Select(m => m.Groups["code"].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes.Count == 0) return text => text;
        var titles = (await db.Batches.AsNoTracking().Where(b => codes.Contains(b.BatchCode)).Select(b => new { b.BatchCode, b.Title }).ToListAsync(ct))
            .Where(b => !string.IsNullOrWhiteSpace(b.Title)).ToDictionary(b => b.BatchCode, b => b.Title, StringComparer.OrdinalIgnoreCase);
        return text => Replace(text, titles);
    }

    private static string Replace(string text, Dictionary<string, string> titles) => Mention().Replace(text, m =>
    {
        if (!titles.TryGetValue(m.Groups["code"].Value, out var title)) return m.Value;
        var gap = m.Groups["gap"].Value;
        return gap == " " && StartsWithLot(title) ? title : m.Groups["word"].Value + gap + title;
    });

    private static bool StartsWithLot(string title) => title.StartsWith("Lô ", StringComparison.OrdinalIgnoreCase);
}
