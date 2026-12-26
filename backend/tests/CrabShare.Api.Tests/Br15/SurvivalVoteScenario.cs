using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>CSDL riêng và đồng hồ điều khiển được cho bộ test biểu quyết theo tỷ lệ sống.</summary>
public class SurvivalVoteFixture : Br15Fixture
{
    public SurvivalVoteFixture() => Clock.SetUtcNow(DateTimeOffset.UtcNow);

    public V2MutableClock Clock { get; } = new();

    protected override bool SmallBatches => true;

    protected override void Configure(IWebHostBuilder builder)
        => builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(Clock));
}

/// <summary>Lô một nhà cung cấp (CreditA1, có lưu nuôi) là loại Lô duy nhất nhận chính sách biểu quyết theo tỷ lệ sống.</summary>
public static class SurvivalVoteScenario
{
    public sealed record Lot(string Code, long BatchId, Br15Fixture.Farmer Farmer, long CostPerCrab, int Planned);

    public static async Task<Lot> ApprovedAsync(SurvivalVoteFixture f, int planned = 40)
    {
        var farmer = await f.CreateFarmerAsync(slots: planned + 15);
        await f.CreateUserAsync("QC tỷ lệ sống", Roles.QcInspector);
        var supplierId = await SupplierAsync(f);

        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô TLS {f.Next()}", crabType = "FatteningMudCrab", plannedQuantity = planned, hasHolding = true, holdingDays = 30,
            deliveryRadiusKm = 100, survivalThresholdPct = 85m, baseRemunerationPct = 20m, settlementBasis = "StandardCost",
            supplierPartyId = supplierId, inputWeightBracketId = "350-450", supplierAgreementNote = "Cam kết giao đủ",
            offers = new[] { new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m,
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = decimal.Round(planned * 0.4m, 3), unit = "kg", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Thức ăn vỗ béo theo báo giá" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Định mức điện nước trại RAS" },
            },
        }, Br15Fixture.Json));
        var costPerCrab = withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();

        var proof = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj <<>> endobj\ntrailer <<>>\n%%EOF\n"));
        proof.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        using var form = new MultipartFormDataContent { { proof, "file", "agreement.pdf" } };
        var withProof = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", form));
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new
        {
            termsVersion = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32(), supplierTermsConfirmed = true,
        }));

        using var admin = f.Admin();
        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new { fundingOpenAt = now, fundingDeadline = now.AddDays(5) }));

        await using var db = f.OpenDb();
        var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
        batch.MinPreorderRatioPct = 0;
        await db.SaveChangesAsync();
        return new Lot(code, batch.BatchId, farmer, costPerCrab, planned);
    }

    /// <summary>Mỗi số là số con một nhà đầu tư góp vốn; chốt gọi vốn ngay sau khi góp.</summary>
    public static Task<IReadOnlyList<long>> FundAsync(SurvivalVoteFixture f, Lot lot, params int[] crabsPerInvestor)
        => FundAsync(f, lot, beforeClose: null, crabsPerInvestor);

    /// <param name="beforeClose">Việc chỉ làm được khi Lô còn đang gọi vốn (đặt trước bao tiêu).</param>
    public static async Task<IReadOnlyList<long>> FundAsync(
        SurvivalVoteFixture f, Lot lot, Func<Task>? beforeClose, params int[] crabsPerInvestor)
    {
        var funded = crabsPerInvestor.Sum();
        var investors = new List<long>();
        if (funded < lot.Planned)
            await using (var db = f.OpenDb())
                await db.Batches.Where(b => b.BatchId == lot.BatchId)
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.MinViableCapital, funded * lot.CostPerCrab));
        foreach (var crabs in crabsPerInvestor)
            investors.Add(await Br15Scenario.ConfirmedContributionAsync(f, lot.BatchId, crabs * lot.CostPerCrab));
        if (beforeClose is not null) await beforeClose();
        var now = f.Clock.GetUtcNow();
        var receipt = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(3);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == lot.BatchId).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.FundingOpenAt, now.AddMinutes(-5))
                .SetProperty(b => b.FundingDeadline, now.AddSeconds(-1))
                .SetProperty(b => b.ExpectedReceiptDate, receipt));
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<FundingCloseService>().CloseBatchAsync(lot.BatchId, CancellationToken.None);
        Assert.Equal("CapitalClosed", outcome?.Outcome);
        return investors;
    }

    /// <summary>Lô đã duyệt, đã góp đủ vốn (một nhà đầu tư nếu không chia), đã nghiệm thu và xếp hộp.</summary>
    public static async Task<(Lot Lot, IReadOnlyList<long> Investors, IReadOnlyList<string> Crabs)> StockedAsync(
        SurvivalVoteFixture f, int planned = 40, params int[] crabsPerInvestor)
    {
        var lot = await ApprovedAsync(f, planned);
        var capital = crabsPerInvestor.Length > 0 ? crabsPerInvestor : [planned];
        var investors = await FundAsync(f, lot, capital);
        var crabs = await IntakeAsync(f, lot, capital.Sum());
        return (lot, investors, crabs);
    }

    /// <summary>Ghi cua đạt kiểm vào đơn mua của Lô và xếp hộp; <paramref name="finalized"/> thì chốt đơn mua như cuối luồng nghiệm thu.</summary>
    public static async Task<IReadOnlyList<string>> IntakeAsync(
        SurvivalVoteFixture f, Lot lot, int count, bool finalized = true, bool boxed = true)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var po = await db.ProcurementOrders.Where(p => p.BatchId == lot.BatchId && p.Status != "Cancelled")
            .OrderBy(p => p.SupplyRecordId).FirstAsync();
        var batch = await db.Batches.SingleAsync(b => b.BatchId == lot.BatchId);
        var codes = new List<string>();
        if (count > 0)
        {
            var supplyLot = new SupplyLot
            {
                LotCode = $"LN{Guid.NewGuid():N}"[..12], ProcurementOrderId = po.SupplyRecordId, BatchId = lot.BatchId, OriginRegion = "Năm Căn, Cà Mau",
                HarvestedOn = DateOnly.FromDateTime(now.UtcDateTime), DeclaredSpecies = "Scylla paramamosain", DeclaredCount = count,
                DeclaredWeightKg = count * 0.4m, CreatedAt = now,
            };
            db.SupplyLots.Add(supplyLot);
            await db.SaveChangesAsync();
            var receipt = new GoodsReceipt
            {
                ReceiptNo = $"GR{Guid.NewGuid():N}"[..12], SupplyLotId = supplyLot.SupplyRecordId, BatchId = lot.BatchId, ReceivedAt = now,
                ReceivedBy = lot.Farmer.UserId, AcceptedCount = count, AcceptedWeightG = count * 400, Status = "Completed", CompletedAt = now, CreatedAt = now,
            };
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync();
            var used = await db.BoxAssignments.Where(a => a.LeftAt == null).Select(a => a.SlotId).ToListAsync();
            var slots = await db.PhysicalSlots.Where(x => x.OperatorId == lot.Farmer.OperatorId && !used.Contains(x.SlotId))
                .OrderBy(x => x.SlotCode).Take(count).ToListAsync();
            for (var i = 0; i < count; i++)
            {
                var crab = new CrabUnit
                {
                    CrabCode = $"CU{Guid.NewGuid():N}"[..10].ToUpperInvariant(), BatchId = lot.BatchId, SupplyLotId = supplyLot.SupplyRecordId,
                    GoodsReceiptId = receipt.SupplyRecordId, Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = 400,
                    InventoryStatus = boxed ? "Holding" : "Received", ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
                };
                db.CrabUnits.Add(crab);
                await db.SaveChangesAsync();
                codes.Add(crab.CrabCode);
                if (!boxed) continue;
                db.SlotAllocations.Add(new SlotAllocation { BatchId = lot.BatchId, SlotId = slots[i].SlotId, AllocatedAt = now, CreatedAt = now });
                slots[i].Status = "Occupied";
                db.BoxAssignments.Add(new BoxAssignment
                {
                    BatchId = lot.BatchId, SlotId = slots[i].SlotId, CrabUnitId = crab.CrabUnitId, AssignedAt = now, Reason = "Stock",
                    ActorId = lot.Farmer.UserId, CreatedAt = now,
                });
            }
        }
        po.Status = finalized ? "Received" : "PartiallyReceived";
        if (finalized)
        {
            po.DueDateStatus = "Locked";
            po.IntakeFinalizedAt = now;
        }
        batch.Status = "InProduction";
        batch.StockedAt ??= now;
        await db.SaveChangesAsync();
        return codes;
    }

    /// <summary>Người nuôi ghi nhận cua chết qua API như thao tác thật.</summary>
    public static async Task DieAsync(SurvivalVoteFixture f, Lot lot, IEnumerable<string> codes)
    {
        using var client = lot.Farmer.Client(f);
        foreach (var code in codes)
        {
            var evidenceId = await DeathPhotoAsync(f, lot, code);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{code}/events",
                new { eventType = "Died", evidenceId, note = "Chết trong hộp" }));
        }
    }

    /// <summary>Ảnh cua chết phải gắn đúng hộp con cua đang ở (BR-132); cua chưa xếp hộp thì ảnh không có hộp.</summary>
    public static async Task<long> DeathPhotoAsync(SurvivalVoteFixture f, Lot lot, string crabCode)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var slotId = await db.BoxAssignments.Where(a => a.LeftAt == null && db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && c.CrabCode == crabCode))
            .Select(a => (long?)a.SlotId).SingleOrDefaultAsync();
        var photo = new Evidence
        {
            BatchId = lot.BatchId, SlotId = slotId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg", Sha256 = $"{Guid.NewGuid():N}{Guid.NewGuid():N}",
            CapturedAt = now, ReceivedAt = now, Source = "InAppCapture", ReviewStatus = "Accepted", CreatedAt = now,
        };
        db.Evidences.Add(photo);
        await db.SaveChangesAsync();
        return photo.EvidenceRecordId;
    }

    /// <summary>Ghi thẳng sự kiện chết, không qua API, để một lần đánh giá thấy nhiều con chết cùng lúc.</summary>
    public static async Task KillAsync(SurvivalVoteFixture f, Lot lot, IEnumerable<string> codes)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var list = codes.ToList();
        foreach (var crab in await db.CrabUnits.Where(c => list.Contains(c.CrabCode)).ToListAsync())
        {
            crab.InventoryStatus = "Dead";
            crab.Condition = "Dead";
            db.InventoryEvents.Add(new InventoryEvent
            {
                CrabUnitId = crab.CrabUnitId, BatchId = lot.BatchId, EventType = "Died", OccurredAt = now, Source = "App",
                ActorId = lot.Farmer.UserId, CreatedAt = now,
            });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Đưa Lô về dạng duyệt trước điều khoản biểu quyết theo tỷ lệ sống (không có ngưỡng chụp lúc duyệt).</summary>
    public static async Task DropSurvivalPolicyAsync(Br15Fixture f, long batchId)
    {
        await using var db = f.OpenDb();
        await db.Batches.Where(b => b.BatchId == batchId).ExecuteUpdateAsync(u => u
            .SetProperty(b => b.SurvivalPolicyVersion, (byte?)null).SetProperty(b => b.SurvivalVotePct1, (byte?)null)
            .SetProperty(b => b.SurvivalVotePct2, (byte?)null).SetProperty(b => b.SurvivalVotePct3, (byte?)null)
            .SetProperty(b => b.SurvivalVoteHours, (int?)null).SetProperty(b => b.SurvivalVoteMinTurnoutPct, (decimal?)null)
            .SetProperty(b => b.SurvivalVoteExtensionHours, (int?)null));
    }

    public static async Task<SurvivalEvaluation> EvaluateAsync(SurvivalVoteFixture f, Lot lot)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MortalityVoteService>().EvaluateAsync(lot.BatchId, CancellationToken.None);
    }

    public static async Task<List<CollectiveDecision>> DecisionsAsync(SurvivalVoteFixture f, Lot lot)
    {
        await using var db = f.OpenDb();
        return await db.CollectiveDecisions.AsNoTracking().Where(d => d.BatchId == lot.BatchId).OrderBy(d => d.BatchRecordId).ToListAsync();
    }

    public static async Task<List<(int Threshold, bool Trigger)>> ThresholdsAsync(SurvivalVoteFixture f, Lot lot)
    {
        await using var db = f.OpenDb();
        return (await db.SurvivalVoteThresholds.AsNoTracking().Where(t => t.BatchId == lot.BatchId)
            .OrderByDescending(t => t.ThresholdPct).ToListAsync()).Select(t => ((int)t.ThresholdPct, t.IsTrigger)).ToList();
    }

    private static async Task<long> SupplierAsync(SurvivalVoteFixture f)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var party = new Party
        {
            LegalName = $"Vựa TLS {f.Next()}", PartyType = "Household", VerificationStatus = "Verified",
            VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        party.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return party.PartyId;
    }
}
