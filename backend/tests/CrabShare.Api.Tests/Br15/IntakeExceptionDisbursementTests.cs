using System.Net;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

public sealed class IntakeExceptionFixture : Br15Fixture
{
    protected override bool SmallBatches => true;
}

/// <summary>
/// Bộ ca kiểm thử Mốc 1 &amp; Ngoại lệ thiếu ảnh thả (A07, A11, A12, A13, A20).
/// </summary>
[Trait("Category", "Database")]
public sealed class IntakeExceptionDisbursementTests(IntakeExceptionFixture f) : IClassFixture<IntakeExceptionFixture>
{
    private async Task<(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierId, string PoNo)> OpenCreditA1Async(
        int count = 40,
        long seedPerKg = 250_000L,
        int avgWeightG = 380)
    {
        var farmer = await f.CreateFarmerAsync(slots: count + 10);
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        await f.CreateUserAsync("Kiểm phẩm Mốc 1", Roles.QcInspector);
        using var client = farmer.Client(f);

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô RAS Mốc 1 {f.Next()}",
            crabType = "FatteningMudCrab",
            plannedQuantity = count,
            hasHolding = true,
            holdingDays = 30,
            sourcingLeadDays = 3,
            expectedAvgWeightG = avgWeightG,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = count * 100_000L,
            minViableBasis = "Đủ hộp tiêu chuẩn",
            minPreorderRatioPct = 0m,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            floorPricePerKg = 350_000L,
            offtakeBuyerPartyId = buyer,
            settlementBasis = "StandardCost",
            offers = new[]
            {
                new
                {
                    specCode = avgWeightG >= 400 ? "FAT-XXL-G1" : avgWeightG >= 350 ? "FAT-XL-G1" : "FAT-L-G1",
                    pricePerKg = 440_000L,
                    conversionWeightG = avgWeightG,
                    offeredQuantity = count,
                },
            },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        var seedKg = decimal.Round(count * avgWeightG / 1000m, 3);
        var cost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = $"Cua giống {count} con", quantity = seedKg, unit = "kg", unitPrice = seedPerKg },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = seedKg * 2.5m, unit = "kg", unitPrice = 35_000L },
                new { category = "Utilities", description = "Điện nước RAS", quantity = count * 30m, unit = "hộp-ngày", unitPrice = 1_000L, basis = "Điện nước theo hoá đơn thực tế, cao hơn định mức 350 đ/hộp/ngày" },
            },
        }, Br15Fixture.Json));
        var perCrab = cost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();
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
            await db.SaveChangesAsync();
            batchId = b.BatchId;
        }
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, count * perCrab);
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batchId));

        await using var dbSup = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var sup = new Party
        {
            LegalName = $"Vựa M1 {f.Next()}", PartyType = "Household", VerificationStatus = "Verified",
            VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        sup.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        dbSup.Parties.Add(sup);
        await dbSup.SaveChangesAsync();

        var todayVn = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = sup.PartyId, orderedOn = todayVn, quantity = count, unitPrice = seedPerKg, creditDays = 5,
        }));
        return (farmer, code, batchId, sup.PartyId, po.GetProperty("poNo").GetString()!);
    }

    private async Task<long> CreatePhotoAsync(long batchId, string? slotCode = null, long operatorId = 0, string kind = "Stocking", string status = "Accepted")
    {
        await using var db = f.OpenDb();
        long? slotId = null;
        if (slotCode is not null)
            slotId = await db.PhysicalSlots.Where(s => s.OperatorId == operatorId && s.SlotCode == slotCode).Select(s => s.SlotId).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var ev = new Evidence
        {
            BatchId = batchId, SlotId = slotId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            CapturedAt = now, ReceivedAt = now, Source = "InAppCapture", EvidenceKind = kind, ReviewStatus = status, CreatedAt = now,
        };
        db.Evidences.Add(ev);
        await db.SaveChangesAsync();
        return ev.EvidenceRecordId;
    }

    [Fact]
    public async Task A07_A12_milestone1_blocks_short_or_open_and_allows_approved_death_exception_once()
    {
        var (farmer, code, batchId, _, poNo) = await OpenCreditA1Async(count: 10);
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        // Nhận 9/10 con và hoàn tất phiếu -> thiếu số lượng chặn mốc 1
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 9, declaredWeightKg = 3.42m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crabCodes = new List<string>();
        for (var i = 0; i < 9; i++)
        {
            var slotCode = (i + 1).ToString("D4");
            var insp = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true, weightG = 380m,
            }));
            var crab = insp.GetProperty("crabCode").GetString()!;
            crabCodes.Add(crab);
            var evId = await CreatePhotoAsync(batchId, slotCode, farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/box-assignments", new
            {
                crabCode = crab, slotCode, evidenceId = evId,
            }));
        }

        var reqShort = await client.PostAsync($"/api/batches/{code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(reqShort));

        // A07: Mở phiếu thứ 2 nhận con thứ 10 nhưng chưa kiểm xong -> báo còn phiếu đang kiểm
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 1, declaredWeightKg = 0.38m,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        var reqOpen = await client.PostAsync($"/api/batches/{code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(reqOpen));

        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var lastInsp = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true, weightG = 380m,
        }));
        var lastCrab = lastInsp.GetProperty("crabCode").GetString()!;

        // Đủ 10/10 nhưng con thứ 10 thiếu ảnh thả -> vẫn chặn
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{code}/tranches/1/request", null)));

        // Con sống chưa chết không được gửi ngoại lệ
        var alivePhoto = await CreatePhotoAsync(batchId, null, 0, "Mortality");
        var aliveEx = await Br15Fixture.PostJson(client, $"/api/crab-units/{lastCrab}/intake-exceptions", new
        {
            evidenceId = alivePhoto, reason = "Cua còn sống thử nộp ngoại lệ",
        });
        Assert.Equal("intake_exception.crab_not_dead", await Br15Fixture.ErrorCode(aliveEx));

        // Không được dùng ScaleTicket làm bằng chứng ngoại lệ
        var scalePhoto = await CreatePhotoAsync(batchId, null, 0, "ScaleTicket");
        // Ghi con cuối chết ở trạng thái chưa xếp hộp kèm ảnh chết ở cấp lô
        var deathPhoto = await CreatePhotoAsync(batchId, null, 0, "Mortality");
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{lastCrab}/events", new
        {
            eventType = "Died", evidenceId = deathPhoto, note = "Chết sau nhận trước khi xếp hộp",
        }));

        var badScaleEx = await Br15Fixture.PostJson(client, $"/api/crab-units/{lastCrab}/intake-exceptions", new
        {
            evidenceId = scalePhoto, reason = "Thử dùng ảnh cân",
        });
        Assert.Equal("intake_exception.scale_ticket_forbidden", await Br15Fixture.ErrorCode(badScaleEx));

        // Nộp ngoại lệ hợp lệ cho con thứ 10 -> trước Admin duyệt vẫn chặn -> sau Admin duyệt thì mở Mốc 1 (summary đủ số liệu & công nợ)
        var submittedEx = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{lastCrab}/intake-exceptions", new
        {
            evidenceId = deathPhoto, reason = "Cua yếu sốc nhiệt chết sau QC đạt trước lúc thả hộp",
        }));
        Assert.Equal("PendingReview", submittedEx.GetProperty("reviewStatus").GetString());
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{code}/tranches/1/request", null)));

        var approvedEx = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/intake-exceptions/{submittedEx.GetProperty("exceptionId").GetInt64()}/review", new
        {
            decision = "Approve", note = "Đã đối chiếu thời điểm nhận và ảnh chết hợp lệ",
        }));
        Assert.Equal("Approved", approvedEx.GetProperty("reviewStatus").GetString());

        var requested = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/tranches/1/request", null));
        Assert.Equal("Requested", requested.GetProperty("status").GetString());
        var summary = requested.GetProperty("receiptSummary");
        Assert.Equal(10, summary.GetProperty("acceptedCount").GetInt32());
        Assert.Equal(9, summary.GetProperty("stockPhotoCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("approvedExceptionCount").GetInt32());
        Assert.Equal(0, summary.GetProperty("missingEvidenceCount").GetInt32());
        Assert.Equal(10 * 95_000L, summary.GetProperty("supplierPayablesTotalVnd").GetInt64());
    }

    [Fact]
    public async Task A11_A13_dead_after_stocking_forbids_restock_and_milestone_release_never_clears_vendor_payable()
    {
        var (farmer, code, batchId, _, poNo) = await OpenCreditA1Async(count: 10);
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        var rec = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 10, declaredWeightKg = 3.80m,
        }));
        var rNo = rec.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(rec.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crabCodes = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var slotCode = (i + 1).ToString("D4");
            var insp = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true, weightG = 380m,
            }));
            var crab = insp.GetProperty("crabCode").GetString()!;
            crabCodes.Add(crab);
            var evId = await CreatePhotoAsync(batchId, slotCode, farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/box-assignments", new
            {
                crabCode = crab, slotCode, evidenceId = evId,
            }));
        }

        // A11: 1 con chết sau khi đã có đủ ảnh thả -> công nợ KHÔNG giảm, thả bù bị chặn cả trực tiếp lẫn mua thêm
        var deathEv = await CreatePhotoAsync(batchId, "0001", farmer.OperatorId, "Mortality");
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{crabCodes[0]}/events", new
        {
            eventType = "Died", evidenceId = deathEv, note = "Hao hụt trong lưu nuôi",
        }));

        var extraOrder = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = 1, orderedOn = todayVn, quantity = 1, unitPrice = 250_000L, creditDays = 5,
        });
        Assert.NotEqual(HttpStatusCode.Created, extraOrder.StatusCode);

        // Vẫn xin được Mốc 1 vì đã có 10/10 ảnh thả trước khi chết
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/tranches/1/request", null));

        // A13: Admin yêu cầu giải trình -> người nuôi xin lại -> nếu ảnh thả đổi sang Rejected trước khi duyệt thì chặn
        var trancheId = (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/tranches?q={code}")))
            .GetProperty("items").EnumerateArray().Single(t => t.GetProperty("batchCode").GetString() == code).GetProperty("trancheId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/tranches/{trancheId}/need-explanation", new { reason = "Kiểm tra lại ảnh hộp 0002" }));

        long secondEvId;
        await using (var db = f.OpenDb())
        {
            secondEvId = await db.BoxAssignments.Where(a => a.BatchId == batchId).OrderBy(a => a.InventoryRecordId).Skip(1).Select(a => a.EvidenceId!.Value).FirstAsync();
            await db.Evidences.Where(e => e.EvidenceRecordId == secondEvId).ExecuteUpdateAsync(s => s.SetProperty(e => e.ReviewStatus, "Rejected"));
        }
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, $"/api/batches/{code}/tranches/1/request", new { explanationNote = "Đã kiểm tra lại ảnh hộp 0002" })));

        // Khôi phục ảnh hộp 0002 -> xin & duyệt giải ngân về tài khoản nhận tiền của TRẠI -> công nợ vựa giữ nguyên Unpaid
        await using (var db = f.OpenDb())
            await db.Evidences.Where(e => e.EvidenceRecordId == secondEvId).ExecuteUpdateAsync(s => s.SetProperty(e => e.ReviewStatus, "Accepted"));

        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/tranches/1/request", new { explanationNote = "Ảnh hộp 0002 đã được khôi phục hợp lệ" }));
        var released = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/tranches/{trancheId}/release", null));
        Assert.Equal("Released", released.GetProperty("status").GetString());
        Assert.Equal("Created", released.GetProperty("instructionStatus").GetString());

        await using (var db = f.OpenDb())
        {
            var inst = await db.PaymentInstructions.SingleAsync(i => i.TrancheId == trancheId);
            var payoutAccount = await db.PayoutAccounts.SingleAsync(p => p.UserRecordId == inst.PayoutAccountId);
            Assert.Equal(farmer.OperatorId, payoutAccount.OwnerOperatorId); // Người nhận là TRẠI, không phải vựa
        }
        var payAfterRelease = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/supplier-payables"));
        Assert.Equal(10 * 95_000L, payAfterRelease.GetProperty("totalRemainingVnd").GetInt64());
        Assert.Equal("Unpaid", payAfterRelease.GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task A20_remote_dead_crab_blocks_approve_and_all_dead_exceptions_cannot_unlock_milestone()
    {
        // A20 phần 1: Duyệt từ xa khi có cua chết trong lúc chờ duyệt -> chặn, không hồi sinh và không sinh nợ
        var (farmer, code, batchId, _, poNo) = await OpenCreditA1Async(count: 10);
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        var rOnSite = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 9, declaredWeightKg = 3.42m,
        }));
        var rOnNo = rOnSite.GetProperty("receiptNo").GetString()!;
        using var qcOn = f.Client(rOnSite.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 9; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcOn, $"/api/goods-receipts/{rOnNo}/inspections", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true, weightG = 380m,
            }));

        var rRem = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 1, declaredWeightKg = 0.38m, inspectionMode = "Remote",
        }));
        var rRemNo = rRem.GetProperty("receiptNo").GetString()!;
        var intakeEv = await CreatePhotoAsync(batchId, null, 0, "ScaleTicket");
        var recRem = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rRemNo}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 380m, intakeEvidenceId = intakeEv,
        }));
        var remCrab = recRem.GetProperty("crabCode").GetString()!;
        var submitted = await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{rRemNo}/submit-remote", null));

        // Cua chết trong khi chờ duyệt từ xa
        var deadRemEv = await CreatePhotoAsync(batchId, null, 0, "Mortality");
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{remCrab}/events", new
        {
            eventType = "Died", evidenceId = deadRemEv, note = "Chết lúc chờ QC duyệt",
        }));

        using var qcRem = f.Client(submitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var approveBlocked = await Br15Fixture.PostJson(qcRem, $"/api/goods-receipts/{rRemNo}/remote-review", new
        {
            decision = "Approve", note = "Thử duyệt",
        });
        Assert.Equal("sourcing.remote_dead_while_pending", await Br15Fixture.ErrorCode(approveBlocked));

        // A20 phần 2: Lô mới khác -> toàn bộ 10 con đều chết trước khi có ảnh thả, 10 ngoại lệ được duyệt -> KHÔNG được mở mốc 1 bằng hàng loạt ngoại lệ
        var (f2, c2, b2Id, _, po2No) = await OpenCreditA1Async(count: 10);
        using var cl2 = f2.Client(f);
        var rAll = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/procurement-orders/{po2No}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 10, declaredWeightKg = 3.80m,
        }));
        var rAllNo = rAll.GetProperty("receiptNo").GetString()!;
        using var qcAll = f.Client(rAll.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var allCrabs = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var cr = await Br15Fixture.Body(await Br15Fixture.PostJson(qcAll, $"/api/goods-receipts/{rAllNo}/inspections", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true, weightG = 380m,
            }));
            allCrabs.Add(cr.GetProperty("crabCode").GetString()!);
        }
        foreach (var crCode in allCrabs)
        {
            var dEv = await CreatePhotoAsync(b2Id, null, 0, "Mortality");
            await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/crab-units/{crCode}/events", new
            {
                eventType = "Died", evidenceId = dEv, note = "Sự cố chết toàn bộ trước thả",
            }));
            var ex = await Br15Fixture.Body(await Br15Fixture.PostJson(cl2, $"/api/crab-units/{crCode}/intake-exceptions", new
            {
                evidenceId = dEv, reason = "Chết toàn bộ do nguồn nước",
            }));
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/intake-exceptions/{ex.GetProperty("exceptionId").GetInt64()}/review", new
            {
                decision = "Approve", note = "Ghi nhận tổn thất",
            }));
        }
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await cl2.PostAsync($"/api/batches/{c2}/tranches/1/request", null)));
    }
}
