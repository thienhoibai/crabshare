using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// V119 chạy trên CSDL đã có phiếu "bán phần dư" kiểu cũ (hỏi có cho bán ngoài web không).
/// Phiếu cũ của Lô còn đang bán bị huỷ, không xoá; Lô đã qua giai đoạn bán và phiếu khác loại giữ nguyên.
/// Lô qua hạn bán mà còn cua sau đó được hệ thống áp dụng mặc định giảm giá (xem EarlyLiquidationAndDirectSaleTests).
/// </summary>
[Trait("Category", "Database")]
public sealed class WebOnlySurplusUpgradeTests
{
    private const string Master = "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True";

    private static async Task RunAsync(SqlConnection connection, string sql)
        => await new SqlCommand(sql, connection) { CommandTimeout = 120 }.ExecuteNonQueryAsync();

    private static async Task ApplyAsync(SqlConnection connection, Func<int, bool> version)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Migrations"), "V*.sql").Order())
        {
            if (!version(int.Parse(Path.GetFileName(file)[1..4]))) continue;
            foreach (var batch in Regex.Split(await File.ReadAllTextAsync(file), @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                if (!string.IsNullOrWhiteSpace(batch)) await RunAsync(connection, batch);
        }
    }

    [Fact]
    public async Task Upgrading_cancels_old_surplus_votes_of_lots_still_selling_and_leaves_the_rest()
    {
        var name = $"CrabShareBr15Upgrade_{Guid.NewGuid():N}";
        await using var master = new SqlConnection(Master);
        await master.OpenAsync();
        await RunAsync(master, $"CREATE DATABASE [{name}]");
        try
        {
            await using var connection = new SqlConnection(new SqlConnectionStringBuilder(Master) { InitialCatalog = name }.ConnectionString);
            await connection.OpenAsync();
            await ApplyAsync(connection, v => v < 119);

            // Mỗi phiếu một Lô vì mỗi Lô chỉ có một phiếu phần dư còn hiệu lực. Bỏ khoá ngoại để khỏi dựng trại và nhà đầu tư.
            await RunAsync(connection, """
                ALTER TABLE dbo.batch NOCHECK CONSTRAINT ALL;
                ALTER TABLE dbo.batch_record NOCHECK CONSTRAINT ALL;
                SET IDENTITY_INSERT dbo.batch ON;
                INSERT INTO dbo.batch (batch_id, batch_code, operator_id, crab_type, title, seed_quantity, expected_output_kg, cycle_days, restock_cutoff_days,
                                       min_viable_capital, target_capital, max_capital, status)
                VALUES (1, 'UP-OPEN', 1, 'MeatCrab', N'Đang bán, phiếu mở', 40, 10, 60, 10, 1, 2, 3, 'Selling'),
                       (2, 'UP-PASS', 1, 'MeatCrab', N'Đang bán, phiếu thông qua', 40, 10, 60, 10, 1, 2, 3, 'Selling'),
                       (3, 'UP-REJ', 1, 'MeatCrab', N'Đang bán, phiếu không thông qua', 40, 10, 60, 10, 1, 2, 3, 'Selling'),
                       (4, 'UP-DONE', 1, 'MeatCrab', N'Đã qua giai đoạn bán', 40, 10, 60, 10, 1, 2, 3, 'Settling'),
                       (5, 'UP-LIQ', 1, 'MeatCrab', N'Đang bán, phiếu thanh lý', 40, 10, 60, 10, 1, 2, 3, 'Selling');
                SET IDENTITY_INSERT dbo.batch OFF;
                INSERT INTO dbo.batch_record (record_type, batch_id, decision_kind, decision_no, status, opened_at, closes_at, decided_at)
                VALUES ('CollectiveDecision', 1, 'SurplusSale', 'UP-D1', 'Open', '2026-12-01T08:00:00+07:00', '2026-12-30T08:00:00+07:00', NULL),
                       ('CollectiveDecision', 2, 'SurplusSale', 'UP-D2', 'Passed', '2026-12-01T08:00:00+07:00', '2026-12-02T08:00:00+07:00', '2026-12-02T08:00:00+07:00'),
                       ('CollectiveDecision', 3, 'SurplusSale', 'UP-D3', 'Rejected', '2026-12-01T08:00:00+07:00', '2026-12-02T08:00:00+07:00', '2026-12-02T08:00:00+07:00'),
                       ('CollectiveDecision', 4, 'SurplusSale', 'UP-D4', 'Passed', '2026-12-01T08:00:00+07:00', '2026-12-02T08:00:00+07:00', '2026-12-02T08:00:00+07:00'),
                       ('CollectiveDecision', 5, 'EarlyLiquidation', 'UP-D5', 'Open', '2026-12-01T08:00:00+07:00', '2026-12-30T08:00:00+07:00', NULL);
                """);

            await ApplyAsync(connection, v => v == 119);

            var rows = new Dictionary<string, (string Status, string? Reason, bool Decided)>();
            await using (var reader = await new SqlCommand("SELECT decision_no, status, close_reason, decided_at FROM dbo.batch_record WHERE record_type = 'CollectiveDecision'", connection)
                             .ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    rows[reader.GetString(0)] = (reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), !reader.IsDBNull(3));

            Assert.Equal(("Cancelled", "Superseded", true), rows["UP-D1"]);
            Assert.Equal(("Cancelled", "Superseded", true), rows["UP-D2"]);
            Assert.Equal(("Cancelled", "Superseded", true), rows["UP-D3"]);
            Assert.Equal(("Passed", null, true), rows["UP-D4"]);
            Assert.Equal(("Open", null, false), rows["UP-D5"]);

            // Đơn chia cua được phép, các tham số của đợt giảm giá đã có.
            var types = (string)(await new SqlCommand("SELECT definition FROM sys.check_constraints WHERE name = 'ck_sales_order_order_type'", connection).ExecuteScalarAsync())!;
            Assert.Contains("'Distribution'", types);
            var keys = (int)(await new SqlCommand("""
                SELECT COUNT(*) FROM dbo.platform_parameter WHERE param_key IN
                ('SurplusVoteHours', 'SurplusDiscountPct', 'SurplusDiscountDays', 'SurplusDiscountMinCrabs', 'DistributionProposeHours', 'DistributionRescheduleHours', 'DistributionReceiveHours')
                """, connection).ExecuteScalarAsync())!;
            Assert.Equal(7, keys);

            // Chạy lại không đổi gì thêm.
            await ApplyAsync(connection, v => v == 119);
            Assert.Equal(3, (int)(await new SqlCommand("SELECT COUNT(*) FROM dbo.batch_record WHERE close_reason = 'Superseded'", connection).ExecuteScalarAsync())!);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await RunAsync(master, $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]");
        }
    }
}
