using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Lô lưu nuôi thanh lý sớm khi còn cua đã nhận mà chưa xếp hộp: con cua đó phải còn đường đi tiếp.</summary>
[Trait("Category", "Database")]
public sealed class EarlyLiquidationUnboxedCrabTests(Br15Fixture f, ITestOutputHelper output) : IClassFixture<Br15Fixture>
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
    public async Task Unboxed_crab_of_a_liquidating_holding_batch_can_still_be_processed(string start)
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
        await using (var db = f.OpenDb())
            Assert.Equal("Received", await db.CrabUnits.Where(c => c.CrabCode == unboxed).Select(c => c.InventoryStatus).SingleAsync());

        var box = await Br15Fixture.PostJson(farmer, $"/api/batches/{batch.Code}/box-assignments", new { crabCode = unboxed, slotCode = "0002" });
        var boxError = box.IsSuccessStatusCode ? null : await Br15Fixture.ErrorCode(box);
        using var weigher = await Br15Scenario.WeigherAsync(f, batch.Code);
        var weigh = await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode = unboxed, procedure = "Manual" });
        var weighError = weigh.IsSuccessStatusCode ? null : await Br15Fixture.ErrorCode(weigh);
        using var admin = f.Admin();
        var readiness = await Br15Fixture.Body(await admin.GetAsync($"/api/batches/{batch.Code}/settlement-readiness"));
        output.WriteLine($"{start}: xếp hộp = {boxError ?? "được"}; cân = {weighError ?? "được"}");
        output.WriteLine(JsonSerializer.Serialize(readiness, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        Assert.True(box.IsSuccessStatusCode || weigh.IsSuccessStatusCode,
            $"Cua {unboxed} kẹt ở Received: xếp hộp bị {boxError}, cân bị {weighError}.");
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
