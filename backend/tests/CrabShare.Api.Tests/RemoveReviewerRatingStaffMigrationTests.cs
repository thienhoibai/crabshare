using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace CrabShare.Api.Tests;

/// <summary>V127 trên CSDL rỗng và trên CSDL còn dữ liệu cũ: chỉ mất đánh giá, quyền EvidenceReviewer và thành viên Staff.</summary>
[Trait("Category", "Database")]
public sealed class RemoveReviewerRatingStaffMigrationTests
{
    private const string Master = "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True";

    private static async Task RunAsync(SqlConnection connection, string sql)
        => await new SqlCommand(sql, connection) { CommandTimeout = 120 }.ExecuteNonQueryAsync();

    private static async Task<string> TextAsync(SqlConnection connection, string sql)
        => Convert.ToString(await new SqlCommand(sql, connection).ExecuteScalarAsync()) ?? "";

    private static async Task ApplyAsync(SqlConnection connection, Func<int, bool> version)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Migrations"), "V*.sql").Order())
        {
            if (!version(int.Parse(Path.GetFileName(file)[1..4]))) continue;
            foreach (var batch in Regex.Split(await File.ReadAllTextAsync(file), @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                if (!string.IsNullOrWhiteSpace(batch)) await RunAsync(connection, batch);
        }
    }

    private static Task<string> RolesAsync(SqlConnection connection, string email) => TextAsync(connection, $"""
        SELECT STRING_AGG(r.role_code, ',') WITHIN GROUP (ORDER BY r.role_code) FROM dbo.user_record r
        JOIN dbo.app_user u ON u.user_id = r.user_id WHERE r.record_type = 'Role' AND u.email = '{email}'
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task V127_removes_only_ratings_reviewer_grants_and_staff(bool withOldData)
    {
        var name = $"CrabShareV127_{Guid.NewGuid():N}";
        await using var master = new SqlConnection(Master);
        await master.OpenAsync();
        await RunAsync(master, $"CREATE DATABASE [{name}]");
        try
        {
            await using var connection = new SqlConnection(new SqlConnectionStringBuilder(Master) { InitialCatalog = name }.ConnectionString);
            await connection.OpenAsync();
            await ApplyAsync(connection, v => v < 127);
            if (withOldData)
                await RunAsync(connection, """
                    INSERT INTO dbo.app_user (email, full_name, password_hash, status) VALUES
                        ('owner@t.local', N'Chủ', 'x', 'Active'), ('staff@t.local', N'Nhân viên', 'x', 'Active'),
                        ('reviewer@t.local', N'Thẩm định', 'x', 'Active'), ('both@t.local', N'Kiêm', 'x', 'Active');
                    INSERT INTO dbo.user_record (record_type, user_id, role_code, granted_at, created_at)
                    SELECT 'Role', u.user_id, v.role_code, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET() FROM dbo.app_user u
                    JOIN (VALUES ('owner@t.local', 'OperatorMember'), ('staff@t.local', 'OperatorMember'), ('staff@t.local', 'Customer'),
                                 ('reviewer@t.local', 'EvidenceReviewer'), ('both@t.local', 'EvidenceReviewer'), ('both@t.local', 'PlatformAdmin')) v(email, role_code)
                      ON v.email = u.email;
                    ALTER TABLE dbo.operator_member NOCHECK CONSTRAINT ALL;
                    INSERT INTO dbo.operator_member (user_id, operator_id, member_role)
                    SELECT user_id, 1, CASE email WHEN 'owner@t.local' THEN 'Owner' ELSE 'Staff' END FROM dbo.app_user WHERE email IN ('owner@t.local', 'staff@t.local');
                    ALTER TABLE dbo.operator_member CHECK CONSTRAINT ALL;
                    ALTER TABLE dbo.sales_record NOCHECK CONSTRAINT ALL;
                    INSERT INTO dbo.sales_record (record_type, order_id, stars, comment, created_by, created_at) VALUES ('Rating', 1, 5, N'Tốt', 1, SYSDATETIMEOFFSET());
                    INSERT INTO dbo.sales_record (record_type, order_id, created_at) VALUES ('Claim', 1, SYSDATETIMEOFFSET());
                    ALTER TABLE dbo.sales_record CHECK CONSTRAINT ALL;
                    """);

            await ApplyAsync(connection, v => v == 127);

            Assert.Equal("0", await TextAsync(connection, "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.sales_record') AND name IN ('stars', 'comment')"));
            foreach (var (table, column, removed) in new[] { ("sales_record", "record_type", "Rating"), ("user_record", "role_code", "EvidenceReviewer"), ("operator_member", "member_role", "Staff") })
                Assert.Equal("0", await TextAsync(connection, $"SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID('dbo.{table}') AND definition LIKE '%''{removed}''%' AND definition LIKE '%{column}%'"));
            if (!withOldData) return;

            Assert.Equal("4", await TextAsync(connection, "SELECT COUNT(*) FROM dbo.app_user WHERE email LIKE '%@t.local'"));
            Assert.Equal("OperatorMember", await RolesAsync(connection, "owner@t.local"));
            Assert.Equal("Customer", await RolesAsync(connection, "staff@t.local"));
            Assert.Equal("", await RolesAsync(connection, "reviewer@t.local"));
            Assert.Equal("PlatformAdmin", await RolesAsync(connection, "both@t.local"));
            Assert.Equal("Owner", await TextAsync(connection, "SELECT STRING_AGG(member_role, ',') FROM dbo.operator_member"));
            Assert.Equal("Claim", await TextAsync(connection, "SELECT STRING_AGG(record_type, ',') FROM dbo.sales_record"));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await RunAsync(master, $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]");
        }
    }
}
