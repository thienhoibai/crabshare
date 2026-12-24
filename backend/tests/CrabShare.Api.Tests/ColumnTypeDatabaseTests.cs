using CrabShare.Api.Tests.Br15;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CrabShare.Api.Tests;

/// <summary>
/// Cột varchar mà mô hình EF khai báo nvarchar thì tham số gửi xuống là nvarchar; SQL Server phải đổi kiểu cả cột
/// nên không dùng được chỉ mục và quét cả bảng. Lỗi này không làm sai kết quả, chỉ chậm dần theo dữ liệu.
/// </summary>
[Trait("Category", "Database")]
public sealed class ColumnTypeDatabaseTests(ListFixture f) : IClassFixture<ListFixture>
{
    [Fact]
    public async Task Model_does_not_send_nvarchar_to_varchar_columns()
    {
        var varchar = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var connection = new SqlConnection(f.ConnectionString))
        {
            await connection.OpenAsync();
            await using var reader = await new SqlCommand("SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE DATA_TYPE IN ('varchar', 'char')", connection).ExecuteReaderAsync();
            while (await reader.ReadAsync()) varchar.Add($"{reader.GetString(0)}.{reader.GetString(1)}");
        }
        await using var db = f.OpenDb();
        var wrong = db.Model.GetEntityTypes().Where(e => e.GetTableName() != null)
            .SelectMany(e => e.GetProperties().Select(p => (Property: p, Name: $"{e.GetTableName()}.{p.GetColumnName(StoreObjectIdentifier.Table(e.GetTableName()!, e.GetSchema()))}")))
            .Where(x => varchar.Contains(x.Name) && x.Property.GetColumnType().StartsWith('n')).Select(x => x.Name).Distinct().Order().ToList();
        Assert.True(wrong.Count == 0, $"{wrong.Count} cột varchar đang khai báo nvarchar: {string.Join(", ", wrong)}");
    }
}
