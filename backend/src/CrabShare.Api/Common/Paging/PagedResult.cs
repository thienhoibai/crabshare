using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Common.Paging;

/// <summary>
/// Tham số phân trang chung: ?page=1&amp;pageSize=20. Trong controller nhận bằng <c>[FromQuery] PageQuery paging</c>;
/// thiếu tham số thì dùng giá trị mặc định bên dưới.
/// </summary>
public sealed class PageQuery
{
    [Range(1, int.MaxValue)]
    public int Page { get; set; } = 1;

    [Range(1, 100)]
    public int PageSize { get; set; } = 20;
}

/// <summary>Kết quả phân trang trả về cho web và mobile.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>Số dòng theo trạng thái, để các tab hiện đúng số của cả danh sách chứ không phải của trang đang xem.</summary>
public sealed record StatusCount(string Status, int Count);

/// <summary>
/// Ô tìm kiếm chung của mọi danh sách: <c>?q=…</c>. Gõ nhiều từ thì dòng phải khớp mọi từ, mỗi từ có thể nằm ở một cột khác nhau
/// (tên Lô, tên trại, người nhận…). Bộ lọc riêng của từng danh sách kế thừa lớp này.
/// </summary>
public class SearchQuery
{
    [StringLength(100, ErrorMessage = "Từ khoá tìm kiếm tối đa 100 ký tự.")]
    public string? Q { get; set; }
}

/// <summary>Danh sách lọc thêm được theo khoảng ngày: <c>?from=2026-03-01&amp;to=2026-03-31</c>, ngày theo giờ Việt Nam, tính cả hai đầu.</summary>
public class DatedSearchQuery : SearchQuery, IValidatableObject
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }

    internal DateTimeOffset? Since => From is { } day ? StartOf(day) : null;
    internal DateTimeOffset? Before => To is { } day ? StartOf(day.AddDays(1)) : null;

    private static DateTimeOffset StartOf(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7));

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (From > To || From?.Year < 1900 || To?.Year < 1900 || From?.Year >= 9999 || To?.Year >= 9999)
            yield return new("Khoảng ngày không hợp lệ (năm 1900–9998, từ ngày không sau đến ngày).", [nameof(From), nameof(To)]);
    }
}

public static partial class PagingExtensions
{
    /// <summary>
    /// Đối chiếu bỏ dấu tiếng Việt, dùng khi tìm theo tên: gõ "nguyen van dang" vẫn ra "Nguyễn Văn Đăng".
    /// Viết trong truy vấn: <c>EF.Functions.Collate(p.LegalName, PagingExtensions.NoAccent).Contains(word)</c>.
    /// </summary>
    public const string NoAccent = "Latin1_General_100_CI_AI";

    /// <summary>
    /// Các từ trong ô tìm; rỗng tức là không lọc. Mỗi từ thêm một điều kiện: <c>foreach (var (word, code) in filter.Words()) rows = rows.Where(…)</c>.
    /// <c>word</c> so với tên và nội dung, <c>code</c> so với mã, số điện thoại, email. Số ngắn gõ kèm chữ ("Cua gạch tháng 12") là số trong tên,
    /// nên <c>code</c> của nó không khớp gì; không thì mọi dòng có "12" đâu đó trong mã hay số điện thoại đều lọt vào.
    /// </summary>
    public static IReadOnlyList<(string Word, string Code)> Words(this SearchQuery query) => Words(query.Q);

    public static IReadOnlyList<(string Word, string Code)> Words(string? text)
    {
        // Số tiền chép từ màn hình có ký hiệu đồng đứng riêng ("1.500.000 ₫"); đó không phải từ cần tìm.
        var words = SpacedPhone().Replace(text ?? "", m => string.Concat(m.Value.Where(c => !char.IsWhiteSpace(c))))
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w.Trim('#') is not ("" or "₫" or "đ")).Distinct().ToList();
        var hasName = words.Exists(w => !w.All(char.IsAsciiDigit));
        // Màn hình hiện mã rút gọn có dấu # (#7K2M, #004): từ có # luôn là mã.
        return words.Select(w => (w.TrimStart('#'), hasName && IsShortNumber(w) ? NoCode : w.TrimStart('#'))).ToList();
    }

    /// <summary>Số có dưới 4 chữ số ("tháng 12", "đợt 3").</summary>
    public static bool IsShortNumber(string word) => word.Length < 4 && word.All(char.IsAsciiDigit);

    /// <summary>Không mã nào chứa dấu xuống dòng, nên so với chuỗi này thì không ra dòng nào.</summary>
    private const string NoCode = "\n";

    /// <summary>Số điện thoại gõ có dấu cách ("0912 345 678") được ghép lại thành một từ.</summary>
    [GeneratedRegex(@"(?<!\S)0\d{2,3}(\s+\d{2,4})+(?!\S)")]
    private static partial Regex SpacedPhone();

    /// <summary>Chỉ giữ các dòng có thời điểm <paramref name="at"/> nằm trong khoảng ngày đang lọc.</summary>
    public static IQueryable<T> InDays<T>(this IQueryable<T> rows, DatedSearchQuery filter, Expression<Func<T, DateTimeOffset>> at)
    {
        if (filter.Since is { } since) rows = rows.Where(Compare(ExpressionType.GreaterThanOrEqual, since));
        if (filter.Before is { } before) rows = rows.Where(Compare(ExpressionType.LessThan, before));
        return rows;

        Expression<Func<T, bool>> Compare(ExpressionType op, DateTimeOffset value)
        {
            Expression<Func<DateTimeOffset>> parameter = () => value; // giữ là biến để EF gửi thành tham số SQL
            return Expression.Lambda<Func<T, bool>>(Expression.MakeBinary(op, at.Body, parameter.Body), at.Parameters);
        }
    }

    /// <summary>Từ khoá là số thì tìm được theo mã số của dòng (ví dụ số lệnh chi); không phải số thì trả -1 để không khớp dòng nào.</summary>
    public static long AsId(string? term) => long.TryParse(term, out var id) && id > 0 ? id : -1;

    /// <summary>Từ khoá là số tiền, kể cả khi viết như trên màn hình ("1.500.000", "1,500,000đ"); không phải số tiền thì trả -1.</summary>
    public static long AsAmount(string word) => AsId(word.TrimEnd('đ', '₫').Replace(".", "").Replace(",", ""));

    /// <summary>Thay các dòng bằng dữ liệu trả về, giữ nguyên thông tin trang.</summary>
    public static PagedResult<TOut> With<TIn, TOut>(this PagedResult<TIn> page, IReadOnlyList<TOut> items) => new(items, page.Page, page.PageSize, page.Total);

    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        var total = await query.CountAsync(ct);
        var offset = (long)(page - 1) * pageSize;
        List<T> items = offset >= total ? [] : await query.Skip((int)offset).Take(pageSize).ToListAsync(ct);
        return new PagedResult<T>(items, page, pageSize, total);
    }

    public static Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, PageQuery paging, CancellationToken ct)
        => query.ToPagedAsync(paging.Page, paging.PageSize, ct);
}
