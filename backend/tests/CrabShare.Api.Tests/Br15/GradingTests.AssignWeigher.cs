using System.Net;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Admin phân (lại) người cân cho Lô thanh lý sớm chỉ còn cua chưa cân: chưa có đề xuất nào chờ duyệt mà vẫn còn cua phải cân.
/// Cua chờ cân theo đúng điều kiện mở lượt đo: Lô lưu nuôi là cua ở hộp (Holding) lẫn cua chưa xếp hộp (Received, cân thẳng),
/// Lô không lưu nuôi là cua vừa nhận (Received).
/// </summary>
public sealed partial class GradingTests
{
    private static string AssignWeigher(string batchCode) => $"/api/admin/batches/{batchCode}/grading-qc";

    /// <summary>Lô thanh lý sớm chưa cân con nào và không ai đang được phân.</summary>
    private async Task<Br15Scenario.CrabSet> LiquidatingUnweighedAsync(bool hasHolding, bool boxed)
    {
        await f.CreateUserAsync("Kiểm phẩm cân", Roles.QcInspector);
        var set = await Br15Scenario.CrabsAsync(f, 2, boxed);
        await using var db = f.OpenDb();
        await db.Batches.Where(b => b.BatchId == set.Batch.BatchId)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.HasHolding, hasHolding).SetProperty(b => b.Status, "Liquidating"));
        return set;
    }

    /// <param name="previous">Trạng thái phân công cũ của Lô; null là chưa từng phân (lúc đó pool trống).</param>
    [Theory]
    [InlineData(true, true, null)]
    [InlineData(true, false, null)]
    [InlineData(false, false, null)]
    [InlineData(true, true, "Cancelled")]
    [InlineData(false, false, "Completed")]
    public async Task Admin_assigns_a_weigher_to_a_liquidating_lot_that_only_has_crabs_to_weigh(bool hasHolding, bool boxed, string? previous)
    {
        var set = await LiquidatingUnweighedAsync(hasHolding, boxed);
        if (previous is not null)
        {
            var former = await f.CreateUserAsync("Kiểm phẩm cũ", Roles.QcInspector);
            var then = DateTimeOffset.UtcNow.AddDays(-1);
            await using var db = f.OpenDb();
            db.QcAssignments.Add(new QcAssignment
            {
                AssignmentKind = "GradingSession", BatchId = set.Batch.BatchId, TargetType = "Batch", TargetId = set.Batch.BatchId,
                QcUserId = former, AssignedAt = then, CompletedAt = then, Status = previous,
            });
            await db.SaveChangesAsync();
        }
        using var admin = f.Admin();

        var summary = await Br15Fixture.Body(await admin.PostAsync(AssignWeigher(set.Batch.Code), null));

        Assert.Equal("Assigned", Text(summary, "qcStage"));
        Assert.Equal(await AssignedQcAsync(set.Batch.BatchId), summary.GetProperty("assignedQcUserId").GetInt64());
        // Người vừa được phân điểm danh rồi cân được; Lô có lưu nuôi còn phải được người nuôi bắt đầu thu hoạch trước.
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);
        if (hasHolding)
        {
            using var farmer = set.Batch.Farmer.Client(f);
            await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{set.Batch.Code}/start-harvest", null));
        }
        var decision = await DecisionOfAsync(weigher, await MeasureManuallyAsync(weigher, set.CrabCodes[0], 410m, 8.3m));
        Assert.Equal("Draft", Text(decision, "status"));
    }

    [Theory]
    [InlineData(false, true)] // Lô không lưu nuôi: chỉ cua vừa nhận mới chờ cân.
    public async Task Admin_cannot_assign_a_weigher_when_no_crab_of_a_liquidating_lot_can_be_weighed(bool hasHolding, bool boxed)
    {
        var set = await LiquidatingUnweighedAsync(hasHolding, boxed);
        using var admin = f.Admin();

        await AssertRejected(await admin.PostAsync(AssignWeigher(set.Batch.Code), null), HttpStatusCode.UnprocessableEntity, "grading.nothing_to_review");

        await using var db = f.OpenDb();
        Assert.False(await db.QcAssignments.AnyAsync(a => a.BatchId == set.Batch.BatchId && a.AssignmentKind == "GradingSession"));
    }
}
