using System.ComponentModel.DataAnnotations;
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

/// <summary>Ô tìm kiếm chung của mọi danh sách: <c>?q=…</c>. Bộ lọc riêng của từng danh sách kế thừa lớp này.</summary>
public class SearchQuery
{
    [StringLength(100, ErrorMessage = "Từ khoá tìm kiếm tối đa 100 ký tự.")]
    public string? Q { get; set; }
}

public static class PagingExtensions
{
    /// <summary>
    /// Đối chiếu bỏ dấu tiếng Việt, dùng khi tìm theo tên: gõ "nguyen van dang" vẫn ra "Nguyễn Văn Đăng".
    /// Viết trong truy vấn: <c>EF.Functions.Collate(p.LegalName, PagingExtensions.NoAccent).Contains(term)</c>.
    /// </summary>
    public const string NoAccent = "Latin1_General_100_CI_AI";

    /// <summary>Từ khoá đã bỏ khoảng trắng hai đầu và dấu # của mã rút gọn (#7K2M) mà màn hình hiện; null khi để trống, tức là không lọc.</summary>
    public static string? Term(this SearchQuery query) => query.Q?.Trim().TrimStart('#') is { Length: > 0 } term ? term : null;

    /// <summary>Từ khoá là số thì tìm được theo mã số của dòng (ví dụ số lệnh chi); không phải số thì trả -1 để không khớp dòng nào.</summary>
    public static long AsId(string? term) => long.TryParse(term, out var id) && id > 0 ? id : -1;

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
