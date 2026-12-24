using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Lô lưu nuôi thanh lý sớm khi còn cua đã nhận mà chưa xếp hộp: cân thẳng con cua đó, không bắt xếp hộp.</summary>
[Trait("Category", "Database")]
public sealed class EarlyLiquidationUnboxedCrabTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private static object Inspection() => new
    {
        species = "Scylla paramamosain", sex = "Male", maturity = "Mature", speciesOk = true, alive = true, healthy = true, twoClaws = true,
        foodSafe = true, weightG = 380m,
    };

    [Theory]
    [InlineData("Sourcing")] // chưa xếp con nào
    [InlineData("InProduction")] // đã xếp một con, còn một con chưa xếp
    [InlineData("ReceiptOpen")] // phiếu nhận còn đang kiểm lúc biểu quyết thông qua
    public async Task Unboxed_crab_of_a_liquidating_holding_batch_is_weighed_without_a_box(string start)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true, slots: 250);
        var investorId = await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 200 * Br15Scenario.CostPerCrab);
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        await f.CreateUserAsync("Nhân viên kiểm phẩm", Roles.QcInspector);
        var supplierId = await SupplierAsync();
        using var farmer = batch.Farmer.Client(f);
        using var investor = f.Client(investorId, Roles.Investor);

        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplierId, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 200, unitPrice = 250_000,
        }));
        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/procurement-orders/{po.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 2, declaredWeightKg = 0.8m,
        }));
        var receiptPath = $"/api/goods-receipts/{receipt.GetProperty("receiptNo").GetString()}";
        using var intakeQc = f.Client(receipt.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        async Task<string> InspectAsync() => (await Br15Fixture.Body(await Br15Fixture.PostJson(intakeQc, $"{receiptPath}/inspections", Inspection())))
            .GetProperty("crabCode").GetString()!;
        async Task CompleteAsync() => await Br15Fixture.Body(await intakeQc.PostAsync($"{receiptPath}/complete", null));

        var codes = new List<string> { await InspectAsync() };
        if (start != "ReceiptOpen")
        {
            codes.Add(await InspectAsync());
            await CompleteAsync();
        }
        if (start == "InProduction")
        {
            await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/box-assignments", new { crabCode = codes[0], slotCode = "0001" }));
        }
        Assert.Equal(start == "InProduction" ? "InProduction" : "Sourcing", await StatusAsync(batch.BatchId));

        var proposal = await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/decisions", new
        {
            kind = "EarlyLiquidation", proposal = "Nguồn nước hỏng, đề nghị thanh lý sớm cả Lô",
        }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/decisions/{proposal.GetProperty("decisionNo").GetString()}/votes", new { choice = "Yes" }));
        Assert.Equal("Liquidating", await StatusAsync(batch.BatchId));

        if (start == "ReceiptOpen")
        {
            codes.Add(await InspectAsync());
            await CompleteAsync();
        }

        var unboxed = codes[^1];
        Assert.Equal("Received", await CrabStatusAsync(unboxed));

        // Admin phân người cân dù Lô chỉ còn cua chưa xếp hộp (Sourcing, ReceiptOpen) hoặc còn cả hai loại (InProduction).
        using var admin = f.Admin();
        var summary = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{batch.Code}/grading-qc", null));
        Assert.Equal("Assigned", summary.GetProperty("qcStage").GetString());

        using var weigher = await Br15Scenario.WeigherAsync(f, batch.Code);
        // Không phải xếp hộp, nhưng như mọi Lô lưu nuôi vẫn phải bắt đầu thu hoạch sau khi người kiểm đã có mặt.
        await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{batch.Code}/start-harvest", null));
        foreach (var code in codes) await WeighAndApproveAsync(weigher, code);

        await using var after = f.OpenDb();
        foreach (var code in codes) Assert.Equal("Graded", await CrabStatusAsync(code));
        // Cân xong con cuối thì việc cân của Lô được chốt và mọi con vào phạm vi thanh lý.
        Assert.Equal("Completed", await after.QcAssignments.Where(a => a.BatchId == batch.BatchId && a.AssignmentKind == "GradingSession")
            .Select(a => a.Status).SingleAsync());
        Assert.Equal(codes.Count, await after.DecisionCrabScopes.CountAsync(x => x.BatchId == batch.BatchId));

        // Con chưa từng ở hộp không có gì để "nhận lại": lô thanh lý sớm không xếp hộp nữa, kể cả qua đường chuyển hộp.
        var move = await Br15Fixture.PostJson(farmer, $"/api/crab-units/{unboxed}/move", new { slotCode = "0002", reason = "Khách trả lại" });
        Assert.Equal("holding.crab_not_in_box", await Br15Fixture.ErrorCode(move));
    }

    [Fact]
    public async Task Unboxed_crab_of_a_harvesting_holding_batch_still_waits_for_its_box()
    {
        var set = await Br15Scenario.CrabsAsync(f, 1, boxed: false);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.HasHolding, true).SetProperty(b => b.Status, "Harvesting"));
        using var weigher = await Br15Scenario.WeigherAsync(f, set.Batch.Code);

        var response = await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode = set.CrabCodes[0], procedure = "Manual" });

        Assert.Equal("grading.crab_not_ready", await Br15Fixture.ErrorCode(response));
    }

    private static async Task WeighAndApproveAsync(HttpClient weigher, string crabCode)
    {
        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode, procedure = "Manual" }));
        var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher,
            $"/api/measurement-sessions/{session.GetProperty("sessionNo").GetString()}/values", new { weightG = 410m, carapaceLengthCm = 8.3m }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher,
            $"/api/grade-decisions/{measured.GetProperty("decision").GetProperty("decisionNo").GetString()}/approve", new { }));
    }

    private async Task<string> CrabStatusAsync(string crabCode)
    {
        await using var db = f.OpenDb();
        return await db.CrabUnits.Where(c => c.CrabCode == crabCode).Select(c => c.InventoryStatus).SingleAsync();
    }

    private async Task<string> StatusAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.Status).SingleAsync();
    }

    private async Task<long> SupplierAsync()
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var supplier = new Party
        {
            LegalName = $"Vựa cua {f.Next()}", PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now,
            RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        supplier.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(supplier);
        await db.SaveChangesAsync();
        return supplier.PartyId;
    }
}
