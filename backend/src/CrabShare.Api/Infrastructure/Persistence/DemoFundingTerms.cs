using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

/// <summary>
/// Điều khoản Business Rule v1.5 của hai Lô mẫu đang gọi vốn CS-2610-02 và CS-2610-03 (Chi phí chuẩn mỗi con, phí nền tảng, giá sàn,
/// bên cam kết thu mua, bậc thù lao, chào giá, tỷ lệ mốc). Dùng chung một file SQL với migration V072: CSDL đã có hai Lô thì migration
/// bổ sung; CSDL mới thì migration chạy khi chưa có Lô nào, nên seed gọi lại đúng file đó sau khi tạo Lô và bên cam kết thu mua.
/// File được copy ra thư mục chạy (Reference/demo-funding-lots-br15-terms.sql, xem CrabShare.Api.csproj). Chạy lại không đổi gì.
/// </summary>
internal static class DemoFundingTerms
{
    public static async Task ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Reference", "demo-funding-lots-br15-terms.sql");
        var sql = await File.ReadAllTextAsync(path, ct);
        foreach (var batch in sql.Split(["\r\nGO\r\n", "\nGO\n", "\nGO\r\n", "\r\nGO"], StringSplitOptions.RemoveEmptyEntries))
            if (!string.IsNullOrWhiteSpace(batch) && batch.Trim() != "GO")
                await db.Database.ExecuteSqlRawAsync(batch, ct);
    }
}
