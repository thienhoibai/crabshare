using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

public sealed class SupplierPayableCreditFixture : Br15Fixture
{
    protected override bool SmallBatches => true;
}

/// <summary>
/// Bộ ca kiểm thử WF-04 mua chịu theo phương án A: A01–A06, A08–A10, A14–A19.
/// Lô P nuôi hộp RAS mới mặc định SourcingPolicy = CreditA1 (không dự phòng, không thả bù, công nợ theo phiếu nhận).
/// </summary>
[Trait("Category", "Database")]
public sealed class SupplierPayableCreditTests(SupplierPayableCreditFixture f) : IClassFixture<SupplierPayableCreditFixture>
{
    private async Task<long> CreateSupplierAsync(string name, bool verified = true)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var party = new Party
        {
            LegalName = name,
            PartyType = "Household",
            VerificationStatus = verified ? "Verified" : "Pending",
            VerifiedAt = verified ? now : null,
            RegisteredAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        party.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return party.PartyId;
    }

    private async Task<(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierAId, long SupplierBId)> OpenCreditA1BatchAsync(
        int planned = 40,
        int funded = 40,
        int slots = 50,
        string settlementBasis = "StandardCost",
        long seedUnitPricePerKg = 250_000L,
        int expectedAvgWeightG = 350)
    {
        var farmer = await f.CreateFarmerAsync(slots: slots);
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        await f.CreateUserAsync("Kiểm phẩm A1", Roles.QcInspector);
        using var client = farmer.Client(f);

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô RAS CreditA1 {f.Next()}",
            crabType = "FatteningMudCrab",
            plannedQuantity = planned,
            hasHolding = true,
            holdingDays = 30,
            sourcingLeadDays = 3,
            expectedAvgWeightG,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = Math.Min(funded, planned) * 100_000L,
            minViableBasis = "Đủ hộp RAS tiêu chuẩn",
            minPreorderRatioPct = 0m,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            floorPricePerKg = 350_000L,
            offtakeBuyerPartyId = buyer,
            settlementBasis,
            offers = new[]
            {
                new
                {
                    specCode = expectedAvgWeightG >= 400 ? "FAT-XXL-G1" : expectedAvgWeightG >= 350 ? "FAT-XL-G1" : "FAT-L-G1",
                    pricePerKg = 440_000L,
                    conversionWeightG = expectedAvgWeightG,
                    offeredQuantity = planned,
                },
            },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        Assert.Equal("CreditA1", created.GetProperty("sourcingPolicy").GetString());
        Assert.False(created.GetProperty("allowRestock").GetBoolean());
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == code).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.SourcingTermsVersion, 1)
                .SetProperty(x => x.SettlementBasis, settlementBasis));

        var seedKg = decimal.Round(planned * expectedAvgWeightG / 1000m, 3);
        var savedCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = $"Cua giống {planned} con", quantity = seedKg, unit = "kg", unitPrice = seedUnitPricePerKg },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = seedKg * 2.5m, unit = "kg", unitPrice = 35_000L },
                new { category = "Utilities", description = "Điện nước RAS", quantity = planned * 30m, unit = "hộp-ngày", unitPrice = 1_000L, basis = "Điện nước theo hoá đơn thực tế, cao hơn định mức 350 đ/hộp/ngày" },
            },
        }, Br15Fixture.Json));
        var perCrab = savedCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();

        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            fundingDeadline = DateTimeOffset.UtcNow.AddDays(10),
        }));

        long batchId;
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
            b.MinPreorderRatioPct = 0m;
            if (funded < planned) b.MinViableCapital = funded * perCrab;
            await db.SaveChangesAsync();
            batchId = b.BatchId;
        }
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, funded * perCrab);
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batchId));

        var supA = await CreateSupplierAsync($"Vựa A Long Bình {f.Next()}");
        var supB = await CreateSupplierAsync($"Vựa B Ngọc Hiển {f.Next()}");
        return (farmer, code, batchId, supA, supB);
    }

    private static object InspectCrab(decimal weightG = 380m, bool twoClaws = true, decimal? tareG = null, long? replacesInspectionId = null) => new
    {
        species = "Scylla paramamosain",
        sex = "Male",
        maturity = "Mature",
        speciesOk = true,
        alive = true,
        healthy = true,
        twoClaws,
        foodSafe = true,
        weightG,
        tareWeightG = tareG,
        replacesInspectionId,
    };

    private static byte[] UniqueJpeg(string seed = "pay") =>
        [.. Br15Scenario.Jpeg(seed), .. Guid.NewGuid().ToByteArray()];

    private static MultipartFormDataContent MakePaymentForm(
        long amountVnd,
        DateTimeOffset paidAt,
        string method = "BankTransfer",
        string? reference = "FT-TEST-001",
        string? proofKind = null,
        bool isOperatorAdvance = false,
        byte[]? jpegBytes = null,
        string? fileName = "slip.jpg",
        string? note = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(amountVnd.ToString()), "amountVnd" },
            { new StringContent(paidAt.ToString("O")), "paidAt" },
            { new StringContent(method), "paymentMethod" },
            { new StringContent(isOperatorAdvance ? "true" : "false"), "isOperatorAdvance" },
        };
        if (reference is not null) form.Add(new StringContent(reference), "paymentReference");
        if (proofKind is not null) form.Add(new StringContent(proofKind), "proofKind");
        if (note is not null) form.Add(new StringContent(note), "note");
        var fileContent = new ByteArrayContent(jpegBytes ?? UniqueJpeg());
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(fileContent, "proof", fileName!);
        return form;
    }

    private static MultipartFormDataContent MakeDocForm(string docKind, byte[]? jpegBytes = null, string note = "Biên nhận bàn giao")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(docKind), "docKind" },
            { new StringContent(note), "note" },
        };
        var fileContent = new ByteArrayContent(jpegBytes ?? UniqueJpeg("doc"));
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(fileContent, "file", "handover.jpg");
        return form;
    }

    [Fact]
    public async Task A01_guards_reserve_unverified_supplier_price_credit_days_and_origin()
    {
        var farmer = await f.CreateFarmerAsync(slots: 50);
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        using var client = farmer.Client(f);

        // Tạo lô P mới -> mặc định CreditA1, từ chối MortalityReserve > 0
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: 40)));
        var draftCode = created.GetProperty("batchCode").GetString()!;
        Assert.Equal("CreditA1", created.GetProperty("sourcingPolicy").GetString());
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == draftCode).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));

        var badReserve = await client.PutAsJsonAsync($"/api/batches/{draftCode}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống", quantity = 14m, unit = "kg", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 21m, unit = "kg", unitPrice = 35_000L },
                new { category = "MortalityReserve", description = "Dự phòng", quantity = 1m, unit = "gói", unitPrice = 500_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.reserve_disabled", await Br15Fixture.ErrorCode(badReserve));

        var (f2, code, _, supA, _) = await OpenCreditA1BatchAsync(planned: 40, funded: 40);
        using var batchClient = f2.Client(f);
        var pendingSup = await CreateSupplierAsync($"Vựa chờ duyệt {f.Next()}", verified: false);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        var r1 = await Br15Fixture.PostJson(batchClient, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = pendingSup, orderedOn = todayVn, quantity = 10, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.supplier_invalid", await Br15Fixture.ErrorCode(r1));

        var r2 = await Br15Fixture.PostJson(batchClient, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 10, creditDays = 3,
        });
        Assert.Equal("sourcing.unit_price_required", await Br15Fixture.ErrorCode(r2));

        var r3 = await Br15Fixture.PostJson(batchClient, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 10, unitPrice = 250_000L,
        });
        Assert.Equal("sourcing.credit_terms_required", await Br15Fixture.ErrorCode(r3));

        var r4 = await Br15Fixture.PostJson(batchClient, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 10, unitPrice = 280_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.price_variance_reason_required", await Br15Fixture.ErrorCode(r4));

        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(batchClient, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, expectedDeliveryDate = todayVn.AddDays(1),
            quantity = 10, unitPrice = 250_000L, creditDays = 3, agreementRef = "A01-HD",
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        // Thiếu vùng thu -> bị chặn với sourcing.origin_required (không lấy tên vựa thay thế)
        var missingOrigin = await Br15Fixture.PostJson(batchClient, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 10, declaredWeightKg = 3.8m,
        });
        Assert.Equal("sourcing.origin_required", await Br15Fixture.ErrorCode(missingOrigin));

        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(batchClient, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 10, declaredWeightKg = 3.8m,
        }));
        Assert.Equal("Năm Căn, Cà Mau", receipt.GetProperty("originRegion").GetString());
        Assert.NotEqual(po.GetProperty("supplierName").GetString(), receipt.GetProperty("originRegion").GetString());
        Assert.False(receipt.GetProperty("originNeedsReview").GetBoolean());
    }

    [Fact]
    public async Task A02_A03_A04_funded_quota_concurrent_order_and_short_close_preserve_supplier_a_payable()
    {
        // A02: dự kiến 40 nhưng chỉ cấp vốn 36
        var (farmer, code, _, supA, supB) = await OpenCreditA1BatchAsync(planned: 40, funded: 36, slots: 50);
        using var client = farmer.Client(f);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        var po36 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 36, unitPrice = 250_000L, creditDays = 3,
        }));
        var over = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supB, orderedOn = todayVn, quantity = 1, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.exceeds_funded", await Br15Fixture.ErrorCode(over));

        // Huỷ đơn rỗng trả đúng hạn mức 36 -> đặt tiếp 25 ở A + tranh suất cuối A04 (thử đặt 15 và 15 song song)
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po36.GetProperty("poNo").GetString()}/close", new { reason = "Đổi cấu trúc đơn" }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 25, unitPrice = 250_000L, creditDays = 3,
        }));

        var task1 = Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supB, orderedOn = todayVn, quantity = 11, unitPrice = 250_000L, creditDays = 3,
        });
        var task2 = Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supB, orderedOn = todayVn, quantity = 11, unitPrice = 250_000L, creditDays = 3,
        });
        var raceResults = await Task.WhenAll(task1, task2);
        Assert.Single(raceResults, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(raceResults, r => r.StatusCode != HttpStatusCode.Created);

        // A03: Lô 40 riêng -> A đặt 40, đạt 30, không đặt B trước chốt thiếu; sau chốt thiếu A giữ lịch sử & nợ 30 con, đặt B 10 thành công.
        var (f2, c2, _, sA2, sB2) = await OpenCreditA1BatchAsync(planned: 40, funded: 40, slots: 50);
        using var cl2 = f2.Client(f);
        var poA = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/batches/{c2}/procurement-orders", new
        {
            supplierPartyId = sA2, orderedOn = todayVn, quantity = 40, unitPrice = 250_000L, creditDays = 3,
        }));
        var poANo = poA.GetProperty("poNo").GetString()!;

        var recA = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/procurement-orders/{poANo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 30, declaredWeightKg = 11.4m,
        }));
        var recANo = recA.GetProperty("receiptNo").GetString()!;
        Assert.Equal("sourcing.po_has_open_receipt",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(cl2, $"/api/procurement-orders/{poANo}/close", new { reason = "Chưa xong" })));

        using var qc = f.Client(recA.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 30; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{recANo}/inspections", InspectCrab(380m)));

        var blockedBeforeClose = await Br15Fixture.PostJson(cl2, $"/api/batches/{c2}/procurement-orders", new
        {
            supplierPartyId = sB2, orderedOn = todayVn, quantity = 10, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.exceeds_funded", await Br15Fixture.ErrorCode(blockedBeforeClose));

        var closedA = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/procurement-orders/{poANo}/close", new { reason = "A giao đủ 30/40" }));
        Assert.Equal("Received", closedA.GetProperty("status").GetString());
        Assert.True(closedA.GetProperty("isShortClosed").GetBoolean());
        Assert.Equal(30, closedA.GetProperty("receivedCount").GetInt32());

        var poB = await Br15Fixture.PostJson(cl2, $"/api/batches/{c2}/procurement-orders", new
        {
            supplierPartyId = sB2, orderedOn = todayVn, quantity = 10, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal(HttpStatusCode.Created, poB.StatusCode);

        var payables = await Br15Fixture.Body(await cl2.GetAsync($"/api/batches/{c2}/supplier-payables"));
        Assert.Equal(30 * 95_000L, payables.GetProperty("totalPrincipalVnd").GetInt64());
        Assert.Equal(1, payables.GetProperty("suppliers").GetArrayLength());
    }

    [Fact]
    public async Task A05_A06_inplace_replacement_vs_split_receipt_create_exact_payables_without_restock()
    {
        // A05: Giao 40, kiểm 39 đạt (380g) + 1 loại thiếu càng, đổi ngay 1 con (390g) cùng phiếu -> 41 lượt kiểm, 15.210g, nợ 3.802.500 đ
        var (f1, c1, _, supA1, _) = await OpenCreditA1BatchAsync(planned: 40, funded: 40);
        using var cl1 = f1.Client(f);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var po1 = await Br15Fixture.Body(await Br15Fixture.PostJson(cl1, $"/api/batches/{c1}/procurement-orders", new
        {
            supplierPartyId = supA1, orderedOn = todayVn, quantity = 40, unitPrice = 250_000L, creditDays = 3,
        }));
        var rec1 = await Br15Fixture.Body(await Br15Fixture.PostJson(cl1, $"/api/procurement-orders/{po1.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Đầm Dơi, Cà Mau", harvestedOn = todayVn, declaredCount = 40, declaredWeightKg = 15.2m,
        }));
        var r1No = rec1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(rec1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 39; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(380m)));
        var rej1 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(380m, twoClaws: false)));
        Assert.Equal("Rejected", rej1.GetProperty("conclusion").GetString());

        var rep1 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(390m)));
        Assert.Equal("Accepted", rep1.GetProperty("conclusion").GetString());
        Assert.True(rep1.GetProperty("receiptCompleted").GetBoolean());
        Assert.Equal(rej1.GetProperty("inspectionId").GetInt64(), rep1.GetProperty("replacesInspectionId").GetInt64());

        var pay1 = await Br15Fixture.Body(await cl1.GetAsync($"/api/batches/{c1}/supplier-payables"));
        var item1 = pay1.GetProperty("suppliers")[0].GetProperty("payables")[0];
        Assert.Equal(40, item1.GetProperty("acceptedCount").GetInt32());
        Assert.Equal(15_210m, item1.GetProperty("acceptedWeightExactG").GetDecimal());
        Assert.Equal(3_802_500L, item1.GetProperty("principalAmountVnd").GetInt64());

        // A06: Hoàn tất ở 39/40, nhận con đổi 390g qua phiếu mới -> 2 khoản nợ: 3.705.000 đ + 97.500 đ = 3.802.500 đ
        var (f2, c2, _, supA2, _) = await OpenCreditA1BatchAsync(planned: 40, funded: 40);
        using var cl2 = f2.Client(f);
        var po2 = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/batches/{c2}/procurement-orders", new
        {
            supplierPartyId = supA2, orderedOn = todayVn, quantity = 40, unitPrice = 250_000L, creditDays = 3,
        }));
        var po2No = po2.GetProperty("poNo").GetString()!;
        var r2a = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/procurement-orders/{po2No}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 40, declaredWeightKg = 15.2m,
        }));
        var r2aNo = r2a.GetProperty("receiptNo").GetString()!;
        using var qc2a = f.Client(r2a.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 39; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2a, $"/api/goods-receipts/{r2aNo}/inspections", InspectCrab(380m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2a, $"/api/goods-receipts/{r2aNo}/inspections", InspectCrab(380m, twoClaws: false)));
        await Br15Fixture.Body(await qc2a.PostAsync($"/api/goods-receipts/{r2aNo}/complete", null));

        var r2b = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/procurement-orders/{po2No}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 1, declaredWeightKg = 0.39m,
        }));
        var r2bNo = r2b.GetProperty("receiptNo").GetString()!;
        using var qc2b = f.Client(r2b.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2b, $"/api/goods-receipts/{r2bNo}/inspections", InspectCrab(390m)));

        var pay2 = await Br15Fixture.Body(await cl2.GetAsync($"/api/batches/{c2}/supplier-payables"));
        Assert.Equal(3_802_500L, pay2.GetProperty("totalPrincipalVnd").GetInt64());
        var list2 = pay2.GetProperty("suppliers")[0].GetProperty("payables");
        Assert.Equal(2, list2.GetArrayLength());
        Assert.Contains(list2.EnumerateArray(), x => x.GetProperty("principalAmountVnd").GetInt64() == 3_705_000L);
        Assert.Contains(list2.EnumerateArray(), x => x.GetProperty("principalAmountVnd").GetInt64() == 97_500L);
    }

    [Fact]
    public async Task A08_A09_A10_remote_debt_guard_uninspected_complete_weight_bounds_and_decimal_rounding()
    {
        var (farmer, code, batchId, supA, _) = await OpenCreditA1BatchAsync(planned: 40, funded: 40, expectedAvgWeightG: 400);
        using var client = farmer.Client(f);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        // A10: Dải không giao ngưỡng an toàn của lô -> bị chặn
        var badRange = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 40, unitPrice = 250_000L, creditDays = 3, minWeightG = 50, maxWeightG = 120,
        });
        Assert.Equal("sourcing.weight_range_invalid", await Br15Fixture.ErrorCode(badRange));

        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 40, unitPrice = 250_000L, creditDays = 3, minWeightG = 350, maxWeightG = 450,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        // A09: Phiếu khai 3 con, mới kiểm 1 -> chặn đóng thường
        var r9 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = todayVn, declaredCount = 3, declaredWeightKg = 1.14m,
        }));
        var r9No = r9.GetProperty("receiptNo").GetString()!;
        using var qc9 = f.Client(r9.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        // A10: 260g < 350g bị loại; hai cận 350g và 450g đạt; cộng hai con 380.4g = 760.8g -> 190.200đ (không làm tròn từng con)
        var tooLight = await Br15Fixture.Body(await Br15Fixture.PostJson(qc9, $"/api/goods-receipts/{r9No}/inspections", InspectCrab(260m)));
        Assert.Equal("Rejected", tooLight.GetProperty("conclusion").GetString());
        Assert.Contains("350", tooLight.GetProperty("rejectReason").GetString());

        var blockedNormal = await Br15Fixture.PostJson(qc9, $"/api/goods-receipts/{r9No}/complete", new { });
        Assert.Equal("sourcing.uninspected_units", await Br15Fixture.ErrorCode(blockedNormal));

        var atMin = await Br15Fixture.Body(await Br15Fixture.PostJson(qc9, $"/api/goods-receipts/{r9No}/inspections", InspectCrab(350m)));
        Assert.Equal("Accepted", atMin.GetProperty("conclusion").GetString());
        var atMax = await Br15Fixture.Body(await Br15Fixture.PostJson(qc9, $"/api/goods-receipts/{r9No}/inspections", InspectCrab(450m)));
        Assert.Equal("Accepted", atMax.GetProperty("conclusion").GetString());

        // Chốt thiếu phần chưa kiểm (39 -> chỉ kiểm 3, đổi sang AdjustedDeliveredCount = 3)
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc9, $"/api/goods-receipts/{r9No}/complete", new
        {
            adjustedDeliveredCount = 3, discrepancyReason = "Vựa thiếu 1 con khi đổ giỏ tại trạm",
        }));

        // Thử phiếu mới cân hai con 380.4g để kiểm chứng làm tròn tiền một lần ở cấp phiếu
        var rFrac = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = todayVn, declaredCount = 2, declaredWeightKg = 0.761m,
        }));
        var rFracNo = rFrac.GetProperty("receiptNo").GetString()!;
        using var qcFrac = f.Client(rFrac.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qcFrac, $"/api/goods-receipts/{rFracNo}/inspections", InspectCrab(380.4m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qcFrac, $"/api/goods-receipts/{rFracNo}/inspections", InspectCrab(380.4m)));
        var fracDone = await Br15Fixture.Body(await qcFrac.GetAsync($"/api/goods-receipts/{rFracNo}"));
        Assert.Equal(760.8m, fracDone.GetProperty("acceptedWeightExactG").GetDecimal());
        Assert.Equal(190_200L, fracDone.GetProperty("payablePrincipalVnd").GetInt64());

        // A08: Mở đủ OnSite (thêm 29 con -> tổng 33/40 >= 80% = 32), mở phiếu Remote -> PendingVerification chưa ghi nợ, Approve mới ghi nợ!
        var rOnSite = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = todayVn, declaredCount = 29, declaredWeightKg = 11.6m,
        }));
        var rOnSiteNo = rOnSite.GetProperty("receiptNo").GetString()!;
        using var qcOnSite = f.Client(rOnSite.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 29; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcOnSite, $"/api/goods-receipts/{rOnSiteNo}/inspections", InspectCrab(400m)));

        var beforeRemotePayCount = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables")))
            .GetProperty("suppliers")[0].GetProperty("payables").GetArrayLength();

        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = todayVn, declaredCount = 1, declaredWeightKg = 0.4m, inspectionMode = "Remote",
        }));
        var rRemNo = rRemote.GetProperty("receiptNo").GetString()!;

        long intakeEvId;
        await using (var db = f.OpenDb())
        {
            var ev = new Evidence
            {
                BatchId = batchId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg",
                Sha256 = new string('a', 64), CapturedAt = DateTimeOffset.UtcNow, ReceivedAt = DateTimeOffset.UtcNow,
                Source = "InAppCapture", ReviewStatus = "Accepted", Latitude = 8.76m, Longitude = 105.05m, CreatedAt = DateTimeOffset.UtcNow,
            };
            db.Evidences.Add(ev);
            await db.SaveChangesAsync();
            intakeEvId = ev.EvidenceRecordId;
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rRemNo}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 400m, intakeEvidenceId = intakeEvId,
        }));
        var remSub = await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{rRemNo}/submit-remote", null));
        // Khi đang PendingVerification -> CHƯA ghi công nợ
        var midPayCount = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables")))
            .GetProperty("suppliers")[0].GetProperty("payables").GetArrayLength();
        Assert.Equal(beforeRemotePayCount, midPayCount);

        using var qcRem = f.Client(remSub.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qcRem, $"/api/goods-receipts/{rRemNo}/remote-review", new { decision = "Approve", note = "Đạt chuẩn" }));
        var afterPayCount = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables")))
            .GetProperty("suppliers")[0].GetProperty("payables").GetArrayLength();
        Assert.Equal(beforeRemotePayCount + 1, afterPayCount);
    }

    [Fact]
    public async Task A14_A15_A16_A17_payments_concurrency_idempotency_overdue_adjustments_and_security()
    {
        var (farmer, code, batchId, supA, _) = await OpenCreditA1BatchAsync(planned: 40, funded: 40);
        using var client = farmer.Client(f);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 40, unitPrice = 250_000L, creditDays = 3,
        }));
        var rec = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 40, declaredWeightKg = 15.21m,
        }));
        var rNo = rec.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(rec.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 39; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(380m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(390m)));

        var payList = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables"));
        var payableId = payList.GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("payableId").GetInt64();

        // A14: Báo trả 2.000.000 đ (tạm ứng trước giải ngân)
        var paidAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        var img1 = Br15Scenario.Jpeg("proof-1");
        using var req1 = new HttpRequestMessage(HttpMethod.Post, $"/api/supplier-payables/{payableId}/payments")
        {
            Content = MakePaymentForm(2_000_000L, paidAt, reference: "FT-2000", isOperatorAdvance: true, jpegBytes: img1),
        };
        req1.Headers.Add("Idempotency-Key", "pay-2m-key");
        var p1 = await Br15Fixture.Body(await client.SendAsync(req1));
        Assert.Equal("PendingReview", p1.GetProperty("reviewStatus").GetString());
        var p1Id = p1.GetProperty("paymentId").GetInt64();
        var doc1Url = p1.GetProperty("documentUrl").GetString()!;

        // A15: Idempotency key lặp lại trả về cùng payment; khác số tiền -> 409
        using var reqReplay = new HttpRequestMessage(HttpMethod.Post, $"/api/supplier-payables/{payableId}/payments")
        {
            Content = MakePaymentForm(2_000_000L, paidAt, reference: "FT-2000", isOperatorAdvance: true, jpegBytes: Br15Scenario.Jpeg("proof-other")),
        };
        reqReplay.Headers.Add("Idempotency-Key", "pay-2m-key");
        var replayed = await Br15Fixture.Body(await client.SendAsync(reqReplay));
        Assert.Equal(p1Id, replayed.GetProperty("paymentId").GetInt64());

        using var reqConflict = new HttpRequestMessage(HttpMethod.Post, $"/api/supplier-payables/{payableId}/payments")
        {
            Content = MakePaymentForm(1_500_000L, paidAt, reference: "FT-DIFF", jpegBytes: Br15Scenario.Jpeg("proof-diff")),
        };
        reqConflict.Headers.Add("Idempotency-Key", "pay-2m-key");
        var idempConflict = await client.SendAsync(reqConflict);
        Assert.Equal(HttpStatusCode.Conflict, idempConflict.StatusCode);

        // Chặn trùng chứng từ SHA-256 ở giao dịch khác
        var dupProofRes = await client.PostAsync($"/api/supplier-payables/{payableId}/payments",
            MakePaymentForm(500_000L, paidAt, reference: "FT-DUP", jpegBytes: img1));
        Assert.Equal("payable.duplicate_proof", await Br15Fixture.ErrorCode(dupProofRes));

        // Chặn báo vượt phần còn có thể báo (3.802.500 - 2.000.000 = 1.802.500)
        var exceedRes = await client.PostAsync($"/api/supplier-payables/{payableId}/payments",
            MakePaymentForm(1_802_501L, paidAt, reference: "FT-OVER"));
        Assert.Equal("payable.amount_exceeded", await Br15Fixture.ErrorCode(exceedRes));

        // Khi chờ duyệt: remaining vẫn 3.802.500, reportableRemaining = 1.802.500
        var detailMid = await Br15Fixture.Body(await client.GetAsync($"/api/supplier-payables/{payableId}"));
        Assert.Equal(3_802_500L, detailMid.GetProperty("summary").GetProperty("remainingVnd").GetInt64());
        Assert.Equal(1_802_500L, detailMid.GetProperty("summary").GetProperty("reportableRemainingVnd").GetInt64());

        // A15: Hai Admin duyệt đồng thời -> 1 người thắng, 1 người bị 409 payable.already_reviewed
        var admin2Id = await f.CreateUserAsync("Admin 2", Roles.PlatformAdmin);
        using var admin1 = f.Admin();
        using var admin2 = f.Client(admin2Id, Roles.PlatformAdmin);
        var revT1 = Br15Fixture.PostJson(admin1, $"/api/admin/supplier-payments/{p1Id}/review", new { decision = "Verify", note = "Khớp sao kê", rowVersion = 1 });
        var revT2 = Br15Fixture.PostJson(admin2, $"/api/admin/supplier-payments/{p1Id}/review", new { decision = "Verify", note = "Khớp lần 2", rowVersion = 1 });
        var revBoth = await Task.WhenAll(revT1, revT2);
        Assert.Single(revBoth, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(revBoth, r => r.StatusCode == HttpStatusCode.Conflict);

        // Thanh toán nốt phần còn lại -> thử Reject rồi nộp lại và Verify -> Paid
        var p2Bad = await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/payments",
            MakePaymentForm(1_802_500L, paidAt, reference: "FT-BLUR")));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin1, $"/api/admin/supplier-payments/{p2Bad.GetProperty("paymentId").GetInt64()}/review", new
        {
            decision = "Reject", note = "Ảnh mờ mất số tiền",
        }));
        var afterReject = await Br15Fixture.Body(await client.GetAsync($"/api/supplier-payables/{payableId}"));
        Assert.Equal(1_802_500L, afterReject.GetProperty("summary").GetProperty("remainingVnd").GetInt64());

        // A16: Biên quá hạn (todayVn == effectiveDueDate -> chưa quá hạn, sắp đến hạn; todayVn > effectiveDueDate -> quá hạn) & gia hạn nợ phải giữ OriginalDueDate
        await using (var db = f.OpenDb())
        {
            await db.SupplierPayables.Where(p => p.SupplyRecordId == payableId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.EffectiveDueDate, todayVn));
        }
        var onDueSummary = await Br15Fixture.Body(await client.GetAsync($"/api/supplier-payables/{payableId}"));
        Assert.False(onDueSummary.GetProperty("summary").GetProperty("isOverdue").GetBoolean());
        Assert.True(onDueSummary.GetProperty("summary").GetProperty("isDueSoon").GetBoolean());

        await using (var db = f.OpenDb())
        {
            await db.SupplierPayables.Where(p => p.SupplyRecordId == payableId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.EffectiveDueDate, todayVn.AddDays(-1)));
        }
        var pastDueList = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables?overdueOnly=true"));
        Assert.Equal(1, pastDueList.GetProperty("overdueCount").GetInt32());

        var extReq = new MultipartFormDataContent
        {
            { new StringContent("DueDateExtension"), "adjustmentKind" },
            { new StringContent(todayVn.AddDays(10).ToString("yyyy-MM-dd")), "afterDueDate" },
            { new StringContent("Thỏa thuận gia hạn với vựa qua biên bản"), "reason" },
        };
        var extFile = new ByteArrayContent(Br15Scenario.Jpeg("ext-proof"));
        extFile.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        extReq.Add(extFile, "proof", "ext.jpg");
        var adj = await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/adjustments", extReq));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin1, $"/api/admin/supplier-adjustments/{adj.GetProperty("adjustmentId").GetInt64()}/review", new
        {
            decision = "Approve", note = "Đồng ý gia hạn",
        }));
        var afterExt = await Br15Fixture.Body(await client.GetAsync($"/api/supplier-payables/{payableId}"));
        Assert.Equal(todayVn.AddDays(3).ToString("yyyy-MM-dd"), afterExt.GetProperty("summary").GetProperty("originalDueDate").GetString());
        Assert.Equal(todayVn.AddDays(10).ToString("yyyy-MM-dd"), afterExt.GetProperty("summary").GetProperty("effectiveDueDate").GetString());
        Assert.False(afterExt.GetProperty("summary").GetProperty("isOverdue").GetBoolean());

        var p2Good = await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/payments",
            MakePaymentForm(1_802_500L, paidAt, proofKind: "SupplierSignedConfirmation", reference: "FT-CLEAR")));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin1, $"/api/admin/supplier-payments/{p2Good.GetProperty("paymentId").GetInt64()}/review", new
        {
            decision = "Verify", note = "Đã kiểm tra biên nhận có chữ ký vựa",
        }));
        var settled = await Br15Fixture.Body(await client.GetAsync($"/api/supplier-payables/{payableId}"));
        Assert.Equal("Paid", settled.GetProperty("summary").GetProperty("status").GetString());
        Assert.Equal(0L, settled.GetProperty("summary").GetProperty("remainingVnd").GetInt64());

        // A17: Kiểm quyền chặt chẽ (trại khác, QC, khách, nhà đầu tư đều bị 403)
        var otherFarmer = await f.CreateFarmerAsync(slots: 10);
        var invId = await f.CreateUserAsync("NĐT A17", Roles.Investor);
        var custId = await f.CreateUserAsync("Khách A17", Roles.Customer);
        foreach (var outsider in new[] { otherFarmer.Client(f), qc, f.Client(invId, Roles.Investor), f.Client(custId, Roles.Customer) })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/batches/{code}/supplier-payables")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/supplier-payables/{payableId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(doc1Url)).StatusCode);
        }
    }

    [Fact]
    public async Task A18_A19_actual_cost_single_seed_post_close_reconciliation_and_legacy_separation()
    {
        // A18: Lô ActualCost: chặn nhập tay Seed, chặn quyết toán khi thiếu chứng từ bàn giao, đính kèm HandoverReceipt ghi đúng 1 CostActual Seed
        var (farmer, code, batchId, supA, _) = await OpenCreditA1BatchAsync(planned: 10, funded: 10, slots: 20, settlementBasis: "ActualCost");
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = todayVn, quantity = 10, unitPrice = 250_000L, creditDays = 3,
        }));
        var rec = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 10, declaredWeightKg = 3.8m,
        }));
        var rNo = rec.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(rec.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 10; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(380m)));

        var payableId = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables")))
            .GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("payableId").GetInt64();

        // Chặn nhập tay Seed trên CostTab
        long seedCostItemId;
        await using (var db = f.OpenDb())
        {
            seedCostItemId = await db.StandardCostItems.Where(i => i.CostVersion.BatchId == batchId && i.CostVersion.Status == "Locked" && i.Category == "Seed")
                .Select(i => i.CostRecordId).SingleAsync();
            await db.Batches.Where(b => b.BatchId == batchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "AwaitingSettlement"));
        }
        var manualSeedRes = await Br15Fixture.PostJson(client, $"/api/batches/{code}/actual-costs", new
        {
            costItemId = seedCostItemId, amount = 950_000L, incurredOn = todayVn, documentRef = "MANUAL-01",
        });
        Assert.Equal("batch.seed_cost_managed_by_payable", await Br15Fixture.ErrorCode(manualSeedRes));

        // Thiếu chứng từ bàn giao -> chặn tính quyết toán ActualCost
        var missingDocCalc = await Br15Fixture.PostJson(admin, $"/api/admin/batches/{code}/settlements", new { taxWithholdingPct = 0 });
        Assert.Equal("settlement.payable_unreconciled", await Br15Fixture.ErrorCode(missingDocCalc));

        // Tải HandoverReceipt lần 1 & lần 2 + nộp chứng từ trả tiền -> chỉ có ĐÚNG 1 dòng CostActual(Seed) = 950.000 đ
        await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/documents", MakeDocForm("HandoverReceipt")));
        await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/documents", MakeDocForm("SupplierConfirmation")));
        await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/payments",
            MakePaymentForm(500_000L, DateTimeOffset.UtcNow, reference: "FT-A18-1")));

        await using (var db = f.OpenDb())
        {
            var seedActuals = await db.CostActuals.Where(c => c.BatchId == batchId && c.CostItemId == seedCostItemId).ToListAsync();
            Assert.Single(seedActuals);
            Assert.Equal(950_000m, seedActuals[0].Amount);

            // Chuyển lô Closed dù chưa trả hết nợ -> công nợ vẫn giữ nguyên, vẫn duyệt tiếp chứng từ trả sau khi đóng lô
            await db.Batches.Where(b => b.BatchId == batchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Closed"));
        }
        var afterClosePayables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables"));
        Assert.Equal(950_000L, afterClosePayables.GetProperty("totalRemainingVnd").GetInt64());

        // A19: Đảm bảo lô Legacy vẫn có allowRestock = true tách biệt hoàn toàn với CreditA1
        var legacy = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true, slots: 210);
        using var legacyClient = legacy.Farmer.Client(f);
        var legacyDetail = await Br15Fixture.Body(await legacyClient.GetAsync($"/api/operators/me/batches/{legacy.Code}"));
        Assert.Equal("Legacy", legacyDetail.GetProperty("sourcingPolicy").GetString());
        Assert.True(legacyDetail.GetProperty("allowRestock").GetBoolean());
    }
}
