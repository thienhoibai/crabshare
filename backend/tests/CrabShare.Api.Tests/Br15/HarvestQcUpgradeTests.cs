using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static CrabShare.Api.Tests.Br15.HarvestQcFixture;

namespace CrabShare.Api.Tests.Br15;

/// <summary>T28: chạy V111 trên CSDL đã có dữ liệu, và các Lô đang chạy trước bản này.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcMigrationTests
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

    /// <summary>Các giá trị mà từng ràng buộc đang cho phép.</summary>
    private static async Task<Dictionary<string, HashSet<string>>> AllowedAsync(SqlConnection connection)
    {
        var found = new Dictionary<string, HashSet<string>>();
        await using var reader = await new SqlCommand("""
            SELECT name, definition FROM sys.check_constraints WHERE name IN
            ('ck_crab_unit_inventory', 'ck_inventory_event_type', 'ck_box_assignment_leave', 'ck_qc_assignment_schedule_purpose')
            """, connection).ExecuteReaderAsync();
        while (await reader.ReadAsync())
            found[reader.GetString(0)] = Regex.Matches(reader.GetString(1), "'([^']*)'").Select(m => m.Groups[1].Value).ToHashSet();
        return found;
    }

    [Fact]
    public async Task Upgrading_keeps_every_allowed_value_and_turns_only_grading_responses_into_arrivals()
    {
        var name = $"CrabShareBr15Upgrade_{Guid.NewGuid():N}";
        await using var master = new SqlConnection(Master);
        await master.OpenAsync();
        await RunAsync(master, $"CREATE DATABASE [{name}]");
        try
        {
            await using var connection = new SqlConnection(new SqlConnectionStringBuilder(Master) { InitialCatalog = name }.ConnectionString);
            await connection.OpenAsync();
            await ApplyAsync(connection, v => v < 111);
            var before = await AllowedAsync(connection);
            Assert.Equal(4, before.Count);

            // Phân công kiểu cũ; bỏ khoá ngoại để khỏi phải dựng cả Lô.
            await RunAsync(connection, """
                ALTER TABLE dbo.qc_record NOCHECK CONSTRAINT ALL;
                INSERT INTO dbo.qc_record (record_type, assignment_kind, batch_id, target_type, target_id, qc_user_id, assigned_at, status, responded_at, report_no)
                VALUES ('Assignment', 'GradingSession', 1, 'Batch', 1, 7, SYSDATETIMEOFFSET(), 'Assigned', '2026-07-01T08:05:00+07:00', 'checked-in'),
                       ('Assignment', 'GradingSession', 2, 'Batch', 2, 7, SYSDATETIMEOFFSET(), 'Assigned', NULL, 'waiting'),
                       ('Assignment', 'SiteVisit', 3, 'Batch', 3, 7, SYSDATETIMEOFFSET(), 'Assigned', '2026-07-01T09:00:00+07:00', 'site');
                """);

            await ApplyAsync(connection, v => v == 111);

            var rows = new Dictionary<string, (DateTimeOffset? Arrived, string? Method, string? Response)>();
            await using (var reader = await new SqlCommand("SELECT report_no, arrived_at, arrival_method, response_status FROM dbo.qc_record", connection)
                             .ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    rows[reader.GetString(0)] = (reader.IsDBNull(1) ? null : reader.GetDateTimeOffset(1),
                        reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3));
            Assert.Equal((DateTimeOffset.Parse("2026-07-01T08:05:00+07:00"), "Legacy", "Accepted"),
                (rows["checked-in"].Arrived!.Value, rows["checked-in"].Method, rows["checked-in"].Response));
            Assert.Equal((null, null, null), rows["waiting"]);
            Assert.Equal((null, null, null), rows["site"]);

            var after = await AllowedAsync(connection);
            foreach (var (constraint, values) in before)
            {
                var added = constraint == "ck_qc_assignment_schedule_purpose" ? "Harvest" : "Lost";
                Assert.Equal(values.Append(added).Order(), after[constraint].Order());
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await RunAsync(master, $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]");
        }
    }
}

/// <summary>T27, T28: Lô đang chạy trước bản này và các luồng không qua lịch thu hoạch.</summary>
[Trait("Category", "Database")]
public sealed class HarvestQcUpgradeTests(HarvestQcFixture f) : IClassFixture<HarvestQcFixture>
{
    /// <summary>Lô như trước bản này: đúng trạng thái, chưa có kế hoạch buổi; phân công (nếu có) theo kiểu cũ.</summary>
    private async Task<(Br15Scenario.CrabSet Set, long? QcUserId, long? AssignmentId)> LegacyAsync(string status, bool assigned = false,
        bool checkedIn = false, bool holding = true)
    {
        f.Clock.Reset();
        var qcs = await f.OnlyInspectorsAsync(1);
        var set = await Br15Scenario.CrabsAsync(f, 2);
        await using var db = f.OpenDb();
        await db.BoxAssignments.Where(a => a.BatchId == set.Batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(a => a.AssignedAt, TodayVn(0, addDays: -3)));
        var batch = await db.Batches.SingleAsync(b => b.BatchId == set.Batch.BatchId);
        batch.Status = status;
        batch.HasHolding = holding;
        if (status == "GradingTest") (batch.BatchMode, batch.ApprovedAt) = ("X", null);
        if (status == "Harvesting") batch.HarvestStartedAt = TodayVn(6, addDays: -1);
        QcAssignment? assignment = null;
        if (assigned)
        {
            assignment = new QcAssignment
            {
                AssignmentKind = "GradingSession", BatchId = batch.BatchId, TargetType = "Batch", TargetId = batch.BatchId,
                QcUserId = qcs[0], AssignedAt = TodayVn(6, addDays: -1), Status = "Assigned",
                ResponseStatus = checkedIn ? "Accepted" : null, RespondedAt = checkedIn ? TodayVn(6, addDays: -1) : null,
                ArrivedAt = checkedIn ? TodayVn(6, addDays: -1) : null, ArrivalMethod = checkedIn ? "Legacy" : null,
            };
            db.QcAssignments.Add(assignment);
        }
        await db.SaveChangesAsync();
        f.Clock.Set(TodayVn(9));
        return (set, assigned ? qcs[0] : null, assignment?.QcRecordId);
    }

    private async Task<(int Visits, int Assignments)> CountAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return (await db.HarvestVisits.CountAsync(v => v.BatchId == batchId),
            await db.QcAssignments.CountAsync(a => a.BatchId == batchId && a.AssignmentKind == "GradingSession"));
    }

    [Fact]
    public async Task A_running_lot_without_an_inspector_goes_to_the_admin_queue_once()
    {
        var (set, _, _) = await LegacyAsync("Harvesting");
        await f.SweepAsync();
        await f.SweepAsync();

        Assert.Equal((1, 0), await CountAsync(set.Batch.BatchId));
        await using (var db = f.OpenDb())
        {
            var visit = await db.HarvestVisits.SingleAsync(v => v.BatchId == set.Batch.BatchId);
            Assert.Equal(TodayVn(6, addDays: -1), visit.StartedAt);
            var incident = await db.HarvestIncidents.SingleAsync(i => i.BatchId == set.Batch.BatchId);
            Assert.Equal(("NoConfirmedQc", "Open", "Urgent"), (incident.Kind, incident.Status, incident.Severity));
        }
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{set.Batch.Code}/grading-qc", null));
        Assert.Equal((1, 1), await CountAsync(set.Batch.BatchId));
    }

    [Fact]
    public async Task A_running_lot_with_a_checked_in_inspector_keeps_the_session_and_asks_for_todays_check_in()
    {
        var (set, qcUserId, assignmentId) = await LegacyAsync("Harvesting", assigned: true, checkedIn: true);
        await f.SweepAsync();
        await f.SweepAsync();

        Assert.Equal((1, 1), await CountAsync(set.Batch.BatchId));
        var qc = f.Qc(qcUserId!.Value);
        var view = await f.VisitAsync(qc, set.Batch.Code);
        Assert.False(view.GetProperty("canMeasure").GetBoolean());
        Assert.True(view.GetProperty("canCheckIn").GetBoolean());
        await Br15Fixture.Body(await f.CheckInAsync(qc, set.Batch.Code));
        Assert.True((await f.VisitAsync(qc, set.Batch.Code)).GetProperty("canMeasure").GetBoolean());
        await using var db = f.OpenDb();
        Assert.Equal(TodayVn(6, addDays: -1), (await db.Batches.SingleAsync(b => b.BatchId == set.Batch.BatchId)).HarvestStartedAt);
        Assert.False(await db.HarvestIncidents.AnyAsync(i => i.BatchId == set.Batch.BatchId));
    }

    [Theory]
    [InlineData("Harvesting")]
    [InlineData("InProduction")]
    public async Task An_old_assignment_that_never_checked_in_can_still_be_accepted(string status)
    {
        var (set, qcUserId, assignmentId) = await LegacyAsync(status, assigned: true);
        await using (var db = f.OpenDb())
            await db.HoldingOperations.Where(h => h.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.ExpectedEndDate, DateOnly.FromDateTime(TodayVn(0).Date)));
        f.Clock.Set(TodayVn(7, 40));
        await f.SweepAsync();

        Assert.Equal((1, 1), await CountAsync(set.Batch.BatchId));
        var qc = f.Qc(qcUserId!.Value);
        Assert.True((await f.VisitAsync(qc, set.Batch.Code)).GetProperty("canRespond").GetBoolean());
        await Br15Fixture.Body(await f.RespondAsync(qc, assignmentId!.Value));
        await Br15Fixture.Body(await f.CheckInAsync(qc, set.Batch.Code));
    }

    [Fact]
    public async Task A_liquidating_lot_gets_an_urgent_visit_without_a_time_window_and_stays_in_liquidation()
    {
        var (set, _, _) = await LegacyAsync("Liquidating");
        f.Clock.Set(TodayVn(15, 30));
        await f.SweepAsync();

        var current = (await f.CurrentAsync(set.Batch.BatchId))!;
        Assert.Null(current.ScheduledSlotCode);
        var qc = f.Qc(current.QcUserId);
        await Br15Fixture.Body(await f.RespondAsync(qc, current.QcRecordId));
        await Br15Fixture.Body(await f.CheckInAsync(qc, set.Batch.Code));
        var farmer = set.Batch.Farmer.Client(f);
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        Assert.True((await f.VisitAsync(qc, set.Batch.Code)).GetProperty("canMeasure").GetBoolean());
        await using var db = f.OpenDb();
        Assert.Equal("Liquidating", (await db.Batches.SingleAsync(b => b.BatchId == set.Batch.BatchId)).Status);
    }

    [Fact]
    public async Task A_liquidating_lot_whose_crabs_were_never_boxed_still_gets_an_inspector()
    {
        f.Clock.Reset();
        await f.OnlyInspectorsAsync(1);
        var set = await Br15Scenario.CrabsAsync(f, 2, boxed: false);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Liquidating").SetProperty(b => b.HasHolding, true));
        f.Clock.Set(TodayVn(9));

        await f.SweepAsync();

        Assert.NotNull(await f.CurrentAsync(set.Batch.BatchId));
    }

    [Theory]
    [InlineData("GradingTest", true)]
    [InlineData("Sourcing", false)]
    [InlineData("Selling", false)]
    public async Task Lots_outside_the_harvest_flow_get_no_visit_and_keep_the_old_check_in(string status, bool holding)
    {
        var (set, qcUserId, _) = await LegacyAsync(status, assigned: true, holding: holding);
        await using (var db = f.OpenDb())
            await db.HoldingOperations.Where(h => h.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.ExpectedEndDate, DateOnly.FromDateTime(TodayVn(0).Date)));
        await f.SweepAsync();

        Assert.Equal((0, 1), await CountAsync(set.Batch.BatchId));
        var qc = f.Qc(qcUserId!.Value);
        var done = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/batches/{set.Batch.Code}/grading/check-in", new { }));
        Assert.Equal("CheckedIn", done.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_lot_liquidated_in_the_middle_of_harvest_keeps_its_start_and_can_be_finished()
    {
        var (set, qcUserId, _) = await LegacyAsync("Liquidating", assigned: true, checkedIn: true);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.HarvestStartedAt, TodayVn(6, addDays: -1)));
        await f.SweepAsync();

        var qc = f.Qc(qcUserId!.Value);
        await Br15Fixture.Body(await f.CheckInAsync(qc, set.Batch.Code));
        Assert.True((await f.VisitAsync(qc, set.Batch.Code)).GetProperty("canMeasure").GetBoolean());
    }

    [Fact]
    public async Task A_liquidating_lot_is_not_weighed_before_harvest_is_started()
    {
        var (set, qcUserId, assignmentId) = await LegacyAsync("Liquidating", assigned: true);
        await f.SweepAsync();
        var qc = f.Qc(qcUserId!.Value);
        await Br15Fixture.Body(await f.RespondAsync(qc, assignmentId!.Value));
        await Br15Fixture.Body(await f.CheckInAsync(qc, set.Batch.Code));
        var weigh = new { crabCode = set.CrabCodes[0], procedure = "Manual" };

        await ExpectAsync(await Br15Fixture.PostJson(qc, "/api/measurement-sessions", weigh),
            HttpStatusCode.UnprocessableEntity, "harvest.not_started");

        await Br15Fixture.Body(await set.Batch.Farmer.Client(f).PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, "/api/measurement-sessions", weigh));
    }
}
