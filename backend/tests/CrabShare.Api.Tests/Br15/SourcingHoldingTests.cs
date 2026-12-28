using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Devices;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>G3: đơn mua nguồn, phiếu nhận, kiểm đầu vào từng con, mã cua, xếp hộp kèm ảnh, chết, thả bù, chuyển hộp (BR-017, 098…128).</summary>
[Trait("Category", "Database")]
public sealed class SourcingHoldingTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private sealed record Opened(Br15Scenario.BatchHandle Batch, HttpClient Farmer);

    /// <summary>Lô P đã mở với <paramref name="fundedCrabs"/> con được cấp vốn, trại có đủ hộp, một nhà cung cấp đã xác minh, pool có ít nhất một QC.</summary>
    private async Task<(Opened Opened, long SupplierId)> OpenBatchAsync(int fundedCrabs = 200)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true, slots: 250);
        if (fundedCrabs < 60)
        {
            await using var dbMin = f.OpenDb();
            var bRow = await dbMin.Batches.SingleAsync(b => b.BatchId == batch.BatchId);
            bRow.MinViableCapital = fundedCrabs * Br15Scenario.CostPerCrab;
            await dbMin.SaveChangesAsync();
        }
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, fundedCrabs * Br15Scenario.CostPerCrab);
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        await f.CreateUserAsync("Nhân viên kiểm phẩm", Roles.QcInspector);
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var supplier = new Party
        {
            LegalName = $"Vựa cua Năm Căn {f.Next()}", PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now,
            RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        supplier.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(supplier);
        await db.SaveChangesAsync();
        return (new Opened(batch, batch.Farmer.Client(f)), supplier.PartyId);
    }

    private static object Inspection(bool twoClaws = true, decimal weight = 380m) => new
    {
        species = "Scylla paramamosain", sex = "Male", maturity = "Mature", speciesOk = true, alive = true, healthy = true, twoClaws, foodSafe = true,
        weightG = weight,
    };

    /// <summary>Ảnh hộp chụp trong ứng dụng (ghi thẳng như sau khi tải lên).</summary>
    private async Task<long> BoxPhotoAsync(long batchId, string slotCode, long operatorId)
    {
        await using var db = f.OpenDb();
        var slotId = await db.PhysicalSlots.Where(s => s.OperatorId == operatorId && s.SlotCode == slotCode).Select(s => s.SlotId).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var evidence = new Evidence
        {
            BatchId = batchId, SlotId = slotId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg", Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            CapturedAt = now, ReceivedAt = now, Source = "InAppCapture", ReviewStatus = "Accepted", CreatedAt = now,
        };
        db.Evidences.Add(evidence);
        await db.SaveChangesAsync();
        return evidence.EvidenceRecordId;
    }

    /// <summary>Nhận 3 con: 2 đạt, 1 thiếu càng. Trả về mã hai con đạt.</summary>
    private async Task<(string Receipt, string[] Codes)> ReceiveAsync(Opened o, long supplierId)
    {
        var receipt = await OpenReceiptAsync(o, supplierId);
        var receiptNo = receipt.GetProperty("receiptNo").GetString()!;
        var qcId = receipt.GetProperty("qcUserId").GetInt64();
        using var qc = f.Client(qcId, Roles.QcInspector);
        var a = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection()));
        var b = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 410m)));
        var c = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(twoClaws: false)));
        Assert.Equal("Rejected", c.GetProperty("conclusion").GetString());
        Assert.Contains("thiếu càng", c.GetProperty("rejectReason").GetString());
        Assert.Equal(JsonValueKind.Null, c.GetProperty("crabCode").ValueKind);
        var done = await Br15Fixture.Body(await qc.PostAsync($"/api/goods-receipts/{receiptNo}/complete", null));
        Assert.Equal("Completed", done.GetProperty("status").GetString());
        Assert.Equal(2, done.GetProperty("acceptedCount").GetInt32());
        Assert.Equal(1, done.GetProperty("rejectedCount").GetInt32());
        return (receiptNo, [a.GetProperty("crabCode").GetString()!, b.GetProperty("crabCode").GetString()!]);
    }

    private static async Task<JsonElement> OpenReceiptAsync(Opened o, long supplierId)
    {
        var existing = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/procurement-orders"));
        string poNo;
        if (existing.GetArrayLength() > 0)
        {
            poNo = existing[0].GetProperty("poNo").GetString()!;
        }
        else
        {
            var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
            {
                supplierPartyId = supplierId, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt 350–450 g", quantity = 200, unitPrice = 250_000,
            }));
            poNo = po.GetProperty("poNo").GetString()!;
        }
        return await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 3, declaredWeightKg = 1.2m,
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Assigned_qc_captures_a_stable_station_weight_and_cannot_reuse_it_for_the_next_crab(bool borrowStation)
    {
        var (o, supplier) = await OpenBatchAsync();
        var receipt = await OpenReceiptAsync(o, supplier);
        using var qc = f.Client(receipt.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var path = $"/api/goods-receipts/{receipt.GetProperty("receiptNo").GetString()}";
        var code = $"ST-IN-{f.Next()}";
        var key = DeviceKeys.New();
        await using var db = f.OpenDb();
        var owner = borrowStation ? await f.CreateFarmerAsync() : o.Batch.Farmer;
        var now = DateTimeOffset.UtcNow;
        db.Devices.Add(new Device
        {
            DeviceCode = code, DeviceType = "Station", OperatorId = owner.OperatorId, ScopeType = "QcStation",
            ScopeSiteId = owner.FarmSiteId, Source = "Real", Status = "Offline", KeyHash = DeviceKeys.Hash(key),
            KeyPrefix = key[..8], CreatedAt = now, UpdatedAt = now, RegisteredBy = f.AdminId,
        });
        await db.SaveChangesAsync();
        if (borrowStation)
        {
            using var admin = f.Admin();
            (await admin.PutAsJsonAsync($"/api/admin/devices/{code}/operators/{o.Batch.Farmer.OperatorId}",
                new { enabled = true })).EnsureSuccessStatusCode();
        }
        Assert.Equal("sourcing.weight_station_unset", await Br15Fixture.ErrorCode(await qc.PostAsync(path + "/capture-weight", null)));
        var workPath = $"/api/operators/me/devices/{code}/work";
        var choices = await Br15Fixture.Body(await o.Farmer.GetAsync(workPath + "/receipts?includeBatch=true"));
        Assert.Contains(choices.EnumerateArray(), r => r.GetProperty("batchCode").GetString() == o.Batch.Code
            && r.GetProperty("receiptNo").GetString() == receipt.GetProperty("receiptNo").GetString());
        var selected = await Br15Fixture.Body(await o.Farmer.PutAsJsonAsync(workPath, new { mode = "Intake", reference = receipt.GetProperty("receiptNo").GetString() }));
        var workId = selected.GetProperty("id").GetGuid();
        Assert.Equal("sourcing.weight_station_offline", await Br15Fixture.ErrorCode(await qc.PostAsync(path + "/capture-weight", null)));
        using var device = f.Factory.CreateClient();
        device.DefaultRequestHeaders.Add("X-Device-Key", key);
        var runtimePath = $"/api/devices/{code}/station-state";
        var reading = new { workId, phase = "idle", doorClosed = false, whiteOn = false, redOn = false, hardwareOnline = true, calibrationValid = true, scaleStable = false, weightG = 312.2m, finalIntakeReadingId = (Guid?)null, finalIntakeWeightG = (decimal?)null };
        await Br15Fixture.Body(await Br15Fixture.PostJson(device, runtimePath, reading with { workId = Guid.NewGuid(), finalIntakeReadingId = Guid.NewGuid(), finalIntakeWeightG = 300m }));
        Assert.Equal("sourcing.weight_context_pending", await Br15Fixture.ErrorCode(await qc.PostAsync(path + "/capture-weight", null)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(device, runtimePath, reading));
        Assert.Equal("sourcing.weight_unstable", await Br15Fixture.ErrorCode(await qc.PostAsync(path + "/capture-weight", null)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(device, runtimePath, reading with { scaleStable = true, finalIntakeReadingId = Guid.NewGuid(), finalIntakeWeightG = 312.5m }));
        var capture = (await Br15Fixture.Body(await qc.GetAsync(path + "/final-weight"))).GetProperty("reading");
        Assert.Equal(code, capture.GetProperty("stationCode").GetString());
        Assert.Equal(312.5m, capture.GetProperty("weightG").GetDecimal());
        var inspected = new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightReadingToken = capture.GetProperty("weightReadingToken").GetString(),
        };
        var saved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, path + "/inspections", inspected));
        Assert.Equal(312.5m, saved.GetProperty("weightG").GetDecimal());
        Assert.Equal("sourcing.weight_reading_invalid",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, path + "/inspections", inspected)));

        Assert.Equal(JsonValueKind.Null, (await Br15Fixture.Body(await qc.GetAsync(path + "/final-weight"))).GetProperty("reading").ValueKind);
        Assert.Equal("measurement.no_open_session", await Br15Fixture.ErrorCode(await device.GetAsync($"/api/devices/{code}/open-session")));
        Assert.False((await qc.PostAsync(path + "/gradeai", null)).IsSuccessStatusCode);
        Assert.Equal("sourcing.weight_only", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, path + "/inspections",
            new { species = "Scylla paramamosain", weightG = 312.5m, assessmentDecision = "Approve" })));
        Assert.Equal("device.work_busy", await Br15Fixture.ErrorCode(await o.Farmer.PutAsJsonAsync(workPath, new { expectedId = workId })));
        await Br15Fixture.Body(await Br15Fixture.PostJson(device, runtimePath, reading));
        await Br15Fixture.Body(await o.Farmer.PutAsJsonAsync(workPath, new { expectedId = workId }));
        Assert.Equal("sourcing.weight_station_unset", await Br15Fixture.ErrorCode(await qc.PostAsync(path + "/capture-weight", null)));
        var receiptNumber = receipt.GetProperty("receiptNo").GetString();
        Assert.Empty(await db.IncomingGradeAiAssessments.Where(a => a.ReceiptId == db.GoodsReceipts
            .Where(r => r.ReceiptNo == receiptNumber).Select(r => r.SupplyRecordId).Single()).ToListAsync());

    }

    [Fact]
    public async Task Procurement_is_capped_by_funded_crabs_plus_restock_reserve()
    {
        var (o, supplier) = await OpenBatchAsync();
        await using var db2 = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var supplier2 = new Party
        {
            LegalName = $"Vựa cua Ngọc Hiển {f.Next()}", PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now,
            RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        supplier2.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db2.Parties.Add(supplier2);
        await db2.SaveChangesAsync();

        // BR-098: có thể chia nhiều đơn mua ở nhiều nhà cung cấp trong tổng số được cấp vốn (120 + 80 = 200 con).
        var po1 = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 120, unitPrice = 250_000,
        });
        Assert.Equal(HttpStatusCode.Created, po1.StatusCode);

        var po2 = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier2.PartyId, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 80, unitPrice = 250_000,
        });
        Assert.Equal(HttpStatusCode.Created, po2.StatusCode);

        // Dự phòng 10.000.000 ÷ 250.000 đ mỗi con giống = 40 con thả bù tối đa (tổng trần = 240 con).
        var overRestock = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 41, unitPrice = 250_000,
        });
        Assert.Equal("sourcing.exceeds_funded", await Br15Fixture.ErrorCode(overRestock));

        var restockOk = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 40, unitPrice = 250_000,
        });
        Assert.Equal(HttpStatusCode.Created, restockOk.StatusCode);

        await using var db = f.OpenDb();
        Assert.True(await db.BatchParticipants.AnyAsync(p => p.BatchId == o.Batch.BatchId && p.PartyId == supplier && p.ParticipantRole == "Supplier"));
        Assert.True(await db.BatchParticipants.AnyAsync(p => p.BatchId == o.Batch.BatchId && p.PartyId == supplier2.PartyId && p.ParticipantRole == "Supplier"));
    }

    [Fact]
    public async Task Mode_p_supports_multiple_suppliers_close_short_releases_quota_and_expected_delivery_date()
    {
        var farmer = await f.CreateFarmerAsync(slots: 40);
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        await f.CreateUserAsync("Nhân viên kiểm phẩm", Roles.QcInspector);
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: 10)));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống 10 con", quantity = 10m, unit = "con", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "vụ", unitPrice = 1_500_000L, basis = "Báo giá thức ăn tươi trọn vụ cho lô nhỏ" },
            },
        }, Br15Fixture.Json));
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1), fundingDeadline = DateTimeOffset.UtcNow.AddDays(10),
        }));
        long batchId;
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
            b.MinPreorderRatioPct = 0m;
            await db.SaveChangesAsync();
            batchId = b.BatchId;
        }
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, 10 * 400_000L);
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batchId));

        await using var dbSup = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        Party NewSupplier(string name)
        {
            var p = new Party { LegalName = name, PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now };
            p.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
            return p;
        }
        var supplierA = NewSupplier($"Vựa A {f.Next()}");
        var supplierB = NewSupplier($"Vựa B {f.Next()}");
        var supplierC = NewSupplier($"Vựa C {f.Next()}");
        dbSup.Parties.AddRange(supplierA, supplierB, supplierC);
        await dbSup.SaveChangesAsync();

        var todayVn = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var beforeOrder = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierA.PartyId, orderedOn = todayVn, expectedDeliveryDate = todayVn.AddDays(-1), quantity = 6, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.expected_delivery_before_order", await Br15Fixture.ErrorCode(beforeOrder));

        var tooFar = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierA.PartyId, orderedOn = todayVn, expectedDeliveryDate = todayVn.AddDays(61), quantity = 6, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.expected_delivery_too_far", await Br15Fixture.ErrorCode(tooFar));

        var po1Res = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierA.PartyId, orderedOn = todayVn, expectedDeliveryDate = todayVn.AddDays(2), quantity = 6, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal(HttpStatusCode.Created, po1Res.StatusCode);
        var po1 = await Br15Fixture.Body(po1Res);
        var po1No = po1.GetProperty("poNo").GetString()!;
        Assert.Equal(todayVn.AddDays(2).ToString("yyyy-MM-dd"), po1.GetProperty("expectedDeliveryDate").GetString());

        var po2Res = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierB.PartyId, orderedOn = todayVn, expectedDeliveryDate = todayVn.AddDays(3), quantity = 4, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal(HttpStatusCode.Created, po2Res.StatusCode);

        var overCap = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierC.PartyId, quantity = 1, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.exceeds_funded", await Br15Fixture.ErrorCode(overCap));

        // Nhận 6 con trên PO1 -> QC đạt 4, loại 2, bấm Hoàn tất thiếu (PartiallyReceived)
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po1No}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = todayVn, declaredCount = 6, declaredWeightKg = 2.4m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;

        // Khi còn phiếu nhận đang mở -> chặn /close đơn
        var blockedClose = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po1No}/close", new { reason = "Chốt sớm" });
        Assert.Equal("sourcing.po_has_open_receipt", await Br15Fixture.ErrorCode(blockedClose));

        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{r1No}/inspections", Inspection(weight: 390m)));
        for (var i = 0; i < 2; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{r1No}/inspections", Inspection(twoClaws: false, weight: 380m)));
        await Br15Fixture.Body(await qc.PostAsync($"/api/goods-receipts/{r1No}/complete", null));

        // Chốt thiếu PO1 -> Status = Received, trả lại 2 con hạn mức để đặt mua từ Vựa C
        var closedPo1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po1No}/close", new { reason = "Vựa A hết hàng bù" }));
        Assert.Equal("Received", closedPo1.GetProperty("status").GetString());
        Assert.Equal(4, closedPo1.GetProperty("receivedCount").GetInt32());

        var po3Res = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierC.PartyId, orderedOn = todayVn, expectedDeliveryDate = todayVn.AddDays(4), quantity = 2, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal(HttpStatusCode.Created, po3Res.StatusCode);
        var po3No = (await Br15Fixture.Body(po3Res)).GetProperty("poNo").GetString()!;

        var overAfterPo3 = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierC.PartyId, quantity = 1, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal("sourcing.exceeds_funded", await Br15Fixture.ErrorCode(overAfterPo3));

        // Huỷ đơn PO3 chưa nhận con nào -> Status = Cancelled, nhả lại 2 con
        var cancelledPo3 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po3No}/close", new { reason = "Đổi vựa khác" }));
        Assert.Equal("Cancelled", cancelledPo3.GetProperty("status").GetString());

        var po4Res = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supplierC.PartyId, orderedOn = todayVn, quantity = 2, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal(HttpStatusCode.Created, po4Res.StatusCode);
    }

    [Fact]
    public async Task Only_the_randomly_assigned_qc_inspects_and_accepted_crabs_get_internal_codes()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (receiptNo, codes) = await ReceiveAsync(o, supplier);
        Assert.All(codes, c => Assert.StartsWith("CU", c));
        var other = await f.CreateUserAsync("QC khác", Roles.QcInspector);
        using var otherClient = f.Client(other, Roles.QcInspector);
        var forbidden = await Br15Fixture.PostJson(otherClient, $"/api/goods-receipts/{receiptNo}/inspections", Inspection());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var crab = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/crab-units/{codes[0]}"));
        Assert.Equal("Received", crab.GetProperty("inventoryStatus").GetString());
        Assert.Equal("Năm Căn, Cà Mau", crab.GetProperty("originRegion").GetString());
        Assert.Equal("Received", crab.GetProperty("events")[0].GetProperty("eventType").GetString());

        var rows = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/goods-receipts/{receiptNo}/inspections"));
        Assert.Equal(3, rows.GetArrayLength());
        Assert.Equal("Accepted", rows[0].GetProperty("conclusion").GetString());
        Assert.Equal(codes[0], rows[0].GetProperty("crabCode").GetString());
        Assert.Equal("Rejected", rows[2].GetProperty("conclusion").GetString());
        Assert.Equal(JsonValueKind.Null, rows[2].GetProperty("crabCode").ValueKind);
        Assert.Contains("thiếu càng", rows[2].GetProperty("rejectReason").GetString());

        var stranger = await f.CreateUserAsync("Nhà đầu tư ngoài", Roles.Investor);
        using var strangerClient = f.Client(stranger, Roles.Investor);
        var strangerResp = await strangerClient.GetAsync($"/api/goods-receipts/{receiptNo}/inspections");
        Assert.Equal(HttpStatusCode.Forbidden, strangerResp.StatusCode);
    }

    [Fact]
    public async Task Qc_with_a_stake_in_the_batch_is_never_assigned()
    {
        var (o, _) = await OpenBatchAsync();
        // Nhà đầu tư của chính Lô này được bật quyền QC: phải bị loại khỏi danh sách được phân.
        var investorQc = await f.CreateUserAsync("NĐT kiêm QC", Roles.Investor, Roles.QcInspector);
        await using (var db = f.OpenDb())
        {
            db.BatchParticipants.Add(new BatchParticipant
            {
                BatchId = o.Batch.BatchId, PartyId = await db.AppUsers.Where(u => u.UserId == investorQc).Select(u => u.PartyId!.Value).SingleAsync(),
                ParticipantRole = "Investor", JoinedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var eligible = await scope.ServiceProvider.GetRequiredService<QcAssignmentService>().EligibleAsync(o.Batch.BatchId, null, CancellationToken.None);
        Assert.DoesNotContain(investorQc, eligible);
        Assert.NotEmpty(eligible);
    }

    [Fact]
    public async Task Boxing_needs_a_fresh_in_app_photo_of_that_box_and_starts_holding()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (_, codes) = await ReceiveAsync(o, supplier);
        var wrongPhoto = await BoxPhotoAsync(o.Batch.BatchId, "0002", o.Batch.Farmer.OperatorId);
        var mismatch = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new { crabCode = codes[0], slotCode = "0001", evidenceId = wrongPhoto });
        Assert.Equal("holding.photo_wrong_box", await Br15Fixture.ErrorCode(mismatch));

        var photo = await BoxPhotoAsync(o.Batch.BatchId, "0001", o.Batch.Farmer.OperatorId);
        var boxed = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new { crabCode = codes[0], slotCode = "0001", evidenceId = photo }));
        Assert.Equal("Holding", boxed.GetProperty("inventoryStatus").GetString());
        Assert.Equal("0001", boxed.GetProperty("currentSlotCode").GetString());

        var occupied = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[1], slotCode = "0001", evidenceId = await BoxPhotoAsync(o.Batch.BatchId, "0001", o.Batch.Farmer.OperatorId),
        });
        Assert.Equal("holding.slot_occupied", await Br15Fixture.ErrorCode(occupied));

        // Ảnh hộp gửi qua API thật (web và app đi đường này): hộp còn trống nên phải đánh dấu là ảnh xếp hộp, không thì bị từ chối như trước.
        using (var plain = EvidenceControllerTests.Upload(o.Batch.Code, "0002", EvidenceImages.Noise(915001)))
            Assert.Equal("evidence.slot_not_allocated", await Br15Fixture.ErrorCode(await o.Farmer.PostAsync("/api/evidence", plain)));
        using (var boxing = EvidenceControllerTests.Upload(o.Batch.Code, "0002", EvidenceImages.Noise(915002)))
        {
            boxing.Add(new StringContent("Boxed"), "slotEventType");
            var sent = await o.Farmer.PostAsync("/api/evidence", boxing);
            Assert.Equal(System.Net.HttpStatusCode.Created, sent.StatusCode);
            var uploaded = (await Br15Fixture.Body(sent)).GetProperty("id").GetInt64();
            var viaApi = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new { crabCode = codes[1], slotCode = "0002", evidenceId = uploaded }));
            Assert.Equal("0002", viaApi.GetProperty("currentSlotCode").GetString());
        }
        using (var taken = EvidenceControllerTests.Upload(o.Batch.Code, "0002", EvidenceImages.Noise(915003)))
        {
            taken.Add(new StringContent("Boxed"), "slotEventType");
            Assert.Equal("evidence.box_not_free", await Br15Fixture.ErrorCode(await o.Farmer.PostAsync("/api/evidence", taken)));
        }

        var holding = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/holding"));
        Assert.Equal("Active", holding.GetProperty("status").GetString());
        Assert.Equal(40, holding.GetProperty("maxRestock").GetInt32());
        await using var db = f.OpenDb();
        Assert.Equal("InProduction", await db.Batches.Where(b => b.BatchId == o.Batch.BatchId).Select(b => b.Status).SingleAsync());
        var evidence = await db.Evidences.SingleAsync(e => e.EvidenceRecordId == photo);
        Assert.Equal("Stocking", evidence.EvidenceKind);
    }

    [Fact]
    public async Task Stocking_photo_supplement_allows_boxed_crab_without_photo_and_rejects_after_confirmed()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (_, codes) = await ReceiveAsync(o, supplier);

        // Xếp cua vào hộp 0003 trước nhưng chưa có ảnh thả (giả lập dữ liệu cũ / xếp chưa chụp ảnh).
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[0], slotCode = "0003", evidenceId = await BoxPhotoAsync(o.Batch.BatchId, "0003", o.Batch.Farmer.OperatorId),
        }));
        await using (var db = f.OpenDb())
        {
            var crab = await db.CrabUnits.SingleAsync(c => c.CrabCode == codes[0]);
            var box = await db.BoxAssignments.SingleAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null);
            box.EvidenceId = null;
            box.AssignedAt = box.AssignedAt.AddMinutes(-10);
            await db.SaveChangesAsync();
        }

        // Gửi thiếu crabCode vẫn bị từ chối như hộp đã có cua.
        using (var noCrab = EvidenceControllerTests.Upload(o.Batch.Code, "0003", EvidenceImages.Noise(916001)))
        {
            noCrab.Add(new StringContent("Boxed"), "slotEventType");
            Assert.Equal("evidence.box_not_free", await Br15Fixture.ErrorCode(await o.Farmer.PostAsync("/api/evidence", noCrab)));
        }

        // Gửi sai crabCode cũng bị từ chối.
        using (var wrongCrab = EvidenceControllerTests.Upload(o.Batch.Code, "0003", EvidenceImages.Noise(916002)))
        {
            wrongCrab.Add(new StringContent("Boxed"), "slotEventType");
            wrongCrab.Add(new StringContent(codes[1]), "crabCode");
            Assert.Equal("evidence.box_not_free", await Br15Fixture.ErrorCode(await o.Farmer.PostAsync("/api/evidence", wrongCrab)));
        }

        // Gửi đúng crabCode đang ở hộp 0003 và thiếu ảnh -> cho phép tải lên & xác nhận bổ sung ảnh thả.
        long uploadedId;
        using (var supplement = EvidenceControllerTests.Upload(o.Batch.Code, "0003", EvidenceImages.Noise(916003)))
        {
            supplement.Add(new StringContent("Boxed"), "slotEventType");
            supplement.Add(new StringContent(codes[0]), "crabCode");
            var sent = await o.Farmer.PostAsync("/api/evidence", supplement);
            Assert.Equal(System.Net.HttpStatusCode.Created, sent.StatusCode);
            uploadedId = (await Br15Fixture.Body(sent)).GetProperty("id").GetInt64();
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/crab-units/{codes[0]}/stocking-photo", new
        {
            evidenceId = uploadedId,
        }));

        await using (var db = f.OpenDb())
        {
            var crab = await db.CrabUnits.SingleAsync(c => c.CrabCode == codes[0]);
            var box = await db.BoxAssignments.SingleAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null);
            Assert.Equal(uploadedId, box.EvidenceId);
            var ev = await db.Evidences.SingleAsync(e => e.EvidenceRecordId == uploadedId);
            Assert.Equal(crab.CrabUnitId, ev.CrabUnitId);
            Assert.Equal("Stocking", ev.EvidenceKind);
        }

        // Sau khi đã có ảnh thả được xác nhận, upload lại Boxed cho hộp 0003 vẫn bị chặn.
        using (var alreadyConfirmed = EvidenceControllerTests.Upload(o.Batch.Code, "0003", EvidenceImages.Noise(916004)))
        {
            alreadyConfirmed.Add(new StringContent("Boxed"), "slotEventType");
            alreadyConfirmed.Add(new StringContent(codes[0]), "crabCode");
            Assert.Equal("evidence.box_not_free", await Br15Fixture.ErrorCode(await o.Farmer.PostAsync("/api/evidence", alreadyConfirmed)));
        }
    }

    [Fact]
    public async Task Death_needs_photo_frees_the_box_and_restock_replaces_only_that_crab()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (_, codes) = await ReceiveAsync(o, supplier);
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[0], slotCode = "0003", evidenceId = await BoxPhotoAsync(o.Batch.BatchId, "0003", o.Batch.Farmer.OperatorId),
        }));
        var noPhoto = await Br15Fixture.PostJson(o.Farmer, $"/api/crab-units/{codes[0]}/events", new { eventType = "Died" });
        Assert.Equal("holding.photo_required", await Br15Fixture.ErrorCode(noPhoto));
        var died = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/crab-units/{codes[0]}/events", new
        {
            eventType = "Died", evidenceId = await BoxPhotoAsync(o.Batch.BatchId, "0003", o.Batch.Farmer.OperatorId), note = "Chết sáng nay",
        }));
        Assert.Equal("Dead", died.GetProperty("inventoryStatus").GetString());
        Assert.Equal(JsonValueKind.Null, died.GetProperty("currentSlotCode").ValueKind);

        var wrongBox = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[1], slotCode = "0004", replacesCrabCode = codes[0], evidenceId = await BoxPhotoAsync(o.Batch.BatchId, "0004", o.Batch.Farmer.OperatorId),
        });
        Assert.Equal("holding.restock_invalid", await Br15Fixture.ErrorCode(wrongBox));
        var restock = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[1], slotCode = "0003", replacesCrabCode = codes[0], evidenceId = await BoxPhotoAsync(o.Batch.BatchId, "0003", o.Batch.Farmer.OperatorId),
        }));
        Assert.Equal(codes[0], restock.GetProperty("replacesCrabCode").GetString());
        Assert.Equal("Restock", restock.GetProperty("boxes")[0].GetProperty("reason").GetString());

        // Sự kiện tồn không sửa, không xoá được (BR-102).
        await using var db = f.OpenDb();
        var sql = () => db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.inventory_record WHERE record_type = 'Event'");
        await Assert.ThrowsAnyAsync<Exception>(sql);
    }

    [Fact]
    public async Task Move_keeps_the_same_crab_and_other_farm_cannot_operate()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (_, codes) = await ReceiveAsync(o, supplier);
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[0], slotCode = "0005", evidenceId = await BoxPhotoAsync(o.Batch.BatchId, "0005", o.Batch.Farmer.OperatorId),
        }));
        var moved = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/crab-units/{codes[0]}/move", new { slotCode = "0006" }));
        Assert.Equal("0006", moved.GetProperty("currentSlotCode").GetString());
        Assert.Equal(2, moved.GetProperty("boxes").GetArrayLength());

        var stranger = await f.CreateFarmerAsync(5);
        using var strangerClient = stranger.Client(f);
        var denied = await Br15Fixture.PostJson(strangerClient, $"/api/batches/{o.Batch.Code}/box-assignments", new { crabCode = codes[1], slotCode = "0001", evidenceId = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Incoming_inspection_rejects_wrong_sex_for_roe_crab_batches()
    {
        Assert.False(CrabShare.Api.Features.Sourcing.SourcingService.MatchesCrabType("RoeCrab", "Male", "Mature"));
        Assert.True(CrabShare.Api.Features.Sourcing.SourcingService.MatchesCrabType("RoeCrab", "Female", "Mature"));
        Assert.False(CrabShare.Api.Features.Sourcing.SourcingService.MatchesCrabType("YoungFemaleCrab", "Female", "Mature"));
        Assert.True(CrabShare.Api.Features.Sourcing.SourcingService.MatchesCrabType("FatteningMudCrab", "Male", "Unknown"));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Rapid_keyboard_boxing_works_without_photo_and_rejects_unnumbered_cell()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (_, codes) = await ReceiveAsync(o, supplier);

        await using (var db = f.OpenDb())
        {
            db.PhysicalSlots.Add(new PhysicalSlot
            {
                OperatorId = o.Batch.Farmer.OperatorId, SlotCode = "~Z-01-01-01",
                RowCode = "Z", RackNo = 1, TierNo = 1, ColumnNo = 1, Status = "Available",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var unnumbered = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[0], slotCode = "~Z-01-01-01",
        });
        Assert.Equal("holding.slot_unnumbered", await Br15Fixture.ErrorCode(unnumbered));

        var boxed = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[0], slotCode = "0001",
        }));
        Assert.Equal("Holding", boxed.GetProperty("inventoryStatus").GetString());
        Assert.Equal("0001", boxed.GetProperty("currentSlotCode").GetString());
    }

    [Fact]
    public async Task BoxAssignment_CanUseRailCameraDeviceImage_AndCreatesFarmApiEvidence()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (_, codes) = await ReceiveAsync(o, supplier);

        using var admin = f.Admin();
        var registered = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices", new
        {
            deviceCode = $"RC-{f.Next()}",
            deviceType = "RailCamera",
            operatorId = o.Batch.Farmer.OperatorId,
            rackCode = "R01",
        }));
        var deviceCode = registered.GetProperty("device").GetProperty("deviceCode").GetString()!;
        var deviceKey = registered.GetProperty("deviceKey").GetString()!;

        using var device = f.Factory.CreateClient();
        device.DefaultRequestHeaders.Add("X-Device-Key", deviceKey);

        var meta = JsonSerializer.Serialize(new
        {
            messageId = Guid.NewGuid(),
            deviceCode,
            deviceType = "RailCamera",
            rackCode = "R01",
            boxCode = "0001",
            tier = 1,
            column = 1,
            runId = $"run-{f.Next()}",
            capturedAt = DateTimeOffset.UtcNow,
            illumination = "White",
        }, Br15Fixture.Json);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(meta), "meta");
        var imgContent = new ByteArrayContent(Br15Scenario.Jpeg());
        imgContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(imgContent, "image", "box0001.jpg");

        var ingested = await Br15Fixture.Body(await device.PostAsync("/api/devices/ingest/box-images", form));
        var deviceImageId = ingested.GetProperty("id").GetInt64();

        // Trước khi xếp hộp (BatchId == null), hộ nuôi vẫn xem được ảnh vừa chụp của hộp 0001 và tải tệp ảnh.
        var slotImages = await Br15Fixture.Body(await o.Farmer.GetAsync("/api/operators/me/slots/0001/device-images"));
        Assert.Contains(slotImages.EnumerateArray(), x => x.GetProperty("deviceImageId").GetInt64() == deviceImageId);

        var farmerFile = await o.Farmer.GetAsync($"/api/device-images/{deviceImageId}/file");
        Assert.Equal(HttpStatusCode.OK, farmerFile.StatusCode);
        Assert.Equal("image/jpeg", farmerFile.Content.Headers.ContentType?.MediaType);

        var stranger = await f.CreateFarmerAsync(2);
        using var strangerClient = stranger.Client(f);
        var strangerFile = await strangerClient.GetAsync($"/api/device-images/{deviceImageId}/file");
        Assert.Equal(HttpStatusCode.Forbidden, strangerFile.StatusCode);

        // Dùng nhầm ảnh hộp 0001 để xếp vào hộp 0002 phải bị từ chối.
        var wrongBox = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[0], slotCode = "0002", deviceImageId,
        });
        Assert.Equal("holding.photo_wrong_box", await Br15Fixture.ErrorCode(wrongBox));

        // Xếp đúng hộp 0001 với deviceImageId thành công và tạo Evidence nguồn FarmApi.
        var boxed = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = codes[0], slotCode = "0001", deviceImageId,
        }));
        Assert.Equal("Holding", boxed.GetProperty("inventoryStatus").GetString());
        Assert.Equal("0001", boxed.GetProperty("currentSlotCode").GetString());

        await using var db = f.OpenDb();
        var crab = await db.CrabUnits.SingleAsync(c => c.CrabCode == codes[0]);
        var assignment = await db.BoxAssignments.SingleAsync(a => a.CrabUnitId == crab.CrabUnitId && a.LeftAt == null);
        Assert.NotNull(assignment.EvidenceId);
        var evidence = await db.Evidences.SingleAsync(e => e.EvidenceRecordId == assignment.EvidenceId);
        Assert.Equal("FarmApi", evidence.Source);
        Assert.Equal("Stocking", evidence.EvidenceKind);
        Assert.Equal(o.Batch.BatchId, evidence.BatchId);
        Assert.Equal(crab.CrabUnitId, evidence.CrabUnitId);

        var devImg = await db.DeviceImages.SingleAsync(i => i.DeviceRecordId == deviceImageId);
        Assert.Equal(o.Batch.BatchId, devImg.BatchId);
        Assert.Equal(crab.CrabUnitId, devImg.CrabUnitId);
    }

    [Fact]
    public async Task Incoming_inspection_cannot_accept_more_than_po_quantity_across_partial_receipts()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 3);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt 350–450 g", quantity = 3, unitPrice = 250_000,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        // Không cho phép khai báo phiếu nhận vượt số con còn lại của đơn mua (3 con).
        var overDeclared = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 4, declaredWeightKg = 1.6m,
        });
        Assert.Equal("sourcing.receipt_exceeds_po", await Br15Fixture.ErrorCode(overDeclared));

        // Phiếu #1: giao 3 con -> đang chờ kiểm đủ 3/3 nên không lập thêm phiếu song song.
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 3, declaredWeightKg = 1.2m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        var concurrentDenied = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 1, declaredWeightKg = 0.4m,
        });
        Assert.Equal("sourcing.receipt_exceeds_po", await Br15Fixture.ErrorCode(concurrentDenied));

        // Kiểm phiếu #1: đạt 2, loại 1 -> vẫn đang giữ suất đổi bù tại chỗ nên không mở được phiếu #2 cho tới khi QC bấm Hoàn tất.
        using (var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector))
        {
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", Inspection()));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", Inspection(weight: 400m)));
            var rejected = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", Inspection(twoClaws: false)));
            Assert.False(rejected.GetProperty("receiptCompleted").GetBoolean());

            var blockedWhileOpen = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
                declaredCount = 1, declaredWeightKg = 0.4m,
            });
            Assert.Equal("sourcing.receipt_exceeds_po", await Br15Fixture.ErrorCode(blockedWhileOpen));

            var done1 = await Br15Fixture.Body(await qc1.PostAsync($"/api/goods-receipts/{r1No}/complete", null));
            Assert.Equal("Completed", done1.GetProperty("status").GetString());
        }

        // Còn thiếu 1 con trên PO: lập phiếu #2 với 2 con bị chặn, lập với 1 con thành công.
        var overRemaining = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 2, declaredWeightKg = 0.8m,
        });
        Assert.Equal("sourcing.receipt_exceeds_po", await Br15Fixture.ErrorCode(overRemaining));

        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 1, declaredWeightKg = 0.4m,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        var r2LotCode = r2.GetProperty("lotCode").GetString()!;

        // Bảo vệ lớp 2 ở InspectAsync: giả lập phiếu cũ có declaredCount = 2 vẫn chặn nhận con đạt thứ 2 vượt PO.
        await using (var dbSeed = f.OpenDb())
        {
            await dbSeed.SupplyLots.Where(l => l.LotCode == r2LotCode)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.DeclaredCount, 2));
        }

        using (var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector))
        {
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", Inspection(weight: 390m)));
            var overPo = await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", Inspection(weight: 395m));
            Assert.Equal("sourcing.po_fulfilled", await Br15Fixture.ErrorCode(overPo));

            // Lập thêm phiếu #3 khi tổng con đạt trên PO đã đủ 3/3 cũng bị chặn.
            var r3Denied = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
                declaredCount = 1, declaredWeightKg = 0.4m,
            });
            Assert.Equal("sourcing.po_fulfilled", await Br15Fixture.ErrorCode(r3Denied));

            var done2 = await Br15Fixture.Body(await qc2.PostAsync($"/api/goods-receipts/{r2No}/complete", null));
            Assert.Equal("Completed", done2.GetProperty("status").GetString());
        }

        var orders = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/procurement-orders"));
        var poAfter = orders.EnumerateArray().Single(x => x.GetProperty("poNo").GetString() == poNo);
        Assert.Equal("Received", poAfter.GetProperty("status").GetString());
        Assert.Equal(3, poAfter.GetProperty("receivedCount").GetInt32());

        await using var db = f.OpenDb();
        Assert.Equal(3, await db.CrabUnits.CountAsync(c => c.BatchId == o.Batch.BatchId));
    }

    [Fact]
    public async Task Fast_boxing_and_ScanRack_verifies_partial_then_remaining_boxes_and_skips_empty_or_no_crab_photos()
    {
        var (o, supplier) = await OpenBatchAsync();
        var (_, batch1) = await ReceiveAsync(o, supplier);

        using var admin = f.Admin();
        var registered = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices", new
        {
            deviceCode = $"RC-{f.Next()}",
            deviceType = "RailCamera",
            operatorId = o.Batch.Farmer.OperatorId,
            rackCode = "R01",
        }));
        var deviceCode = registered.GetProperty("device").GetProperty("deviceCode").GetString()!;
        var deviceKey = registered.GetProperty("deviceKey").GetString()!;

        // 1. Xếp 2 con đầu vào hộp 0001 & 0002 không chụp ảnh trước -> BoxAssignment.EvidenceId là null.
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = batch1[0], slotCode = "0001",
        }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = batch1[1], slotCode = "0002",
        }));

        await using (var dbCheck = f.OpenDb())
        {
            var initial = await dbCheck.BoxAssignments.AsNoTracking()
                .Where(a => a.BatchId == o.Batch.BatchId && a.LeftAt == null).ToListAsync();
            Assert.Equal(2, initial.Count);
            Assert.All(initial, a => Assert.Null(a.EvidenceId));
        }

        using var device = f.Factory.CreateClient();
        device.DefaultRequestHeaders.Add("X-Device-Key", deviceKey);

        async Task PostBoxScanAsync(string boxCode, int column, string runId)
        {
            var meta = JsonSerializer.Serialize(new
            {
                messageId = Guid.NewGuid(),
                deviceCode,
                deviceType = "RailCamera",
                rackCode = "R01",
                boxCode,
                tier = 1,
                column,
                runId,
                capturedAt = DateTimeOffset.UtcNow,
                illumination = "IR850",
            }, Br15Fixture.Json);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(meta), "meta");
            var imgContent = new ByteArrayContent(Br15Scenario.Jpeg());
            imgContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(imgContent, "image", $"box{boxCode}.jpg");
            await Br15Fixture.Body(await device.PostAsync("/api/devices/ingest/box-images", form));
        }

        // 2. Quét cả dàn 1 lượt khi mới xếp một phần (0001, 0002 có cua; 0003 còn trống).
        var run1 = $"run-{f.Next()}";
        await PostBoxScanAsync("0001", 1, run1);
        await PostBoxScanAsync("0002", 2, run1);
        await PostBoxScanAsync("0003", 3, run1);

        var boxesAfterRun1 = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/boxes"));
        var box1AfterRun1 = boxesAfterRun1.EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "0001");
        var box2AfterRun1 = boxesAfterRun1.EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "0002");
        Assert.NotEqual(JsonValueKind.Null, box1AfterRun1.GetProperty("evidenceId").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, box2AfterRun1.GetProperty("evidenceId").ValueKind);
        var box1EvidenceId = box1AfterRun1.GetProperty("evidenceId").GetInt64();
        var box2EvidenceId = box2AfterRun1.GetProperty("evidenceId").GetInt64();

        await using (var dbCheck = f.OpenDb())
        {
            var evidences = await dbCheck.Evidences.AsNoTracking()
                .Where(e => e.BatchId == o.Batch.BatchId).ToListAsync();
            Assert.Equal(2, evidences.Count);
            Assert.All(evidences, e =>
            {
                Assert.Equal("FarmApi", e.Source);
                Assert.Equal("Stocking", e.EvidenceKind);
            });
            var assignments = await dbCheck.BoxAssignments.AsNoTracking()
                .Where(a => a.BatchId == o.Batch.BatchId && a.LeftAt == null).ToListAsync();
            Assert.Equal(2, assignments.Count);
            Assert.All(assignments, a => Assert.NotNull(a.EvidenceId));
        }

        // 3. Nhập bổ sung và xếp con thứ 3 vào hộp 0003 -> quét cả dàn lần 2: giữ nguyên EvidenceId của 0001 & 0002, xác nhận cho 0003.
        var (_, batch2) = await ReceiveAsync(o, supplier);
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode = batch2[0], slotCode = "0003",
        }));
        var boxesBeforeRun2 = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/boxes"));
        var box3BeforeRun2 = boxesBeforeRun2.EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "0003");
        Assert.Equal(JsonValueKind.Null, box3BeforeRun2.GetProperty("evidenceId").ValueKind);

        var run2 = $"run-{f.Next()}";
        await PostBoxScanAsync("0001", 1, run2);
        await PostBoxScanAsync("0002", 2, run2);
        await PostBoxScanAsync("0003", 3, run2);

        var boxesAfterRun2 = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/boxes"));
        Assert.Equal(box1EvidenceId, boxesAfterRun2.EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "0001").GetProperty("evidenceId").GetInt64());
        Assert.Equal(box2EvidenceId, boxesAfterRun2.EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "0002").GetProperty("evidenceId").GetInt64());
        Assert.NotEqual(JsonValueKind.Null, boxesAfterRun2.EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "0003").GetProperty("evidenceId").ValueKind);
    }

    [Fact]
    public async Task Remote_intake_enforces_onsite_prerequisite_and_cumulative_batch_cap_against_splitting()
    {
        var (o, supplier) = await OpenBatchAsync();
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt 350–450 g", quantity = 200, unitPrice = 250_000,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        // 1. Chưa đạt 80% (160/200 con) kiểm trực tiếp OnSite -> từ chối lập phiếu Remote.
        var deniedEarly = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 5, declaredWeightKg = 2.0m, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_onsite_required", await Br15Fixture.ErrorCode(deniedEarly));

        // 2. Sau khi đã kiểm trực tiếp 160/200 con (80%) -> mở hạn mức Remote (tối đa 10 con/phiếu, 20 con/lô).
        await using (var db = f.OpenDb())
        {
            var p = await db.ProcurementOrders.SingleAsync(x => x.PoNo == poNo);
            var now = DateTimeOffset.UtcNow.AddDays(-2);
            var lot = new SupplyLot
            {
                LotCode = $"LN-{f.Next()}", ProcurementOrderId = p.SupplyRecordId, BatchId = o.Batch.BatchId, OriginRegion = "Năm Căn, Cà Mau",
                HarvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-3)), DeclaredSpecies = "Scylla paramamosain",
                DeclaredCount = 160, DeclaredWeightKg = 64m, TraceStatus = "Verified", CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync();
            db.GoodsReceipts.Add(new GoodsReceipt
            {
                ReceiptNo = $"GR-{f.Next()}", SupplyLotId = lot.SupplyRecordId, BatchId = o.Batch.BatchId,
                ReceivedAt = now, ReceivedBy = o.Batch.Farmer.UserId, InspectionMode = "OnSite",
                Status = "Completed", AcceptedCount = 160, RejectedCount = 0, AcceptedWeightG = 64_000, CompletedAt = now, CreatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        var quota = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/remote-intake-quota"));
        Assert.True(quota.GetProperty("eligible").GetBoolean());
        Assert.Equal(160, quota.GetProperty("minOnSiteRequired").GetInt32());
        Assert.Equal(10, quota.GetProperty("maxPerReceipt").GetInt32());
        Assert.Equal(20, quota.GetProperty("batchRemoteCap").GetInt32());
        Assert.Equal(20, quota.GetProperty("remoteRemaining").GetInt32());

        // Quá trần mỗi phiếu (> 10 con) -> chặn.
        var overReceipt = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 11, declaredWeightKg = 4.4m, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_exceeds_receipt_cap", await Br15Fixture.ErrorCode(overReceipt));

        // Chia nhỏ nhiều phiếu: 8 + 8 = 16 con được phép; phiếu thứ 3 xin thêm 5 con (tổng 21 > 20) -> chặn chống lách.
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 8, declaredWeightKg = 3.2m, inspectionMode = "Remote",
        }));
        Assert.Equal("Remote", r1.GetProperty("inspectionMode").GetString());

        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 8, declaredWeightKg = 3.2m, inspectionMode = "Remote",
        }));

        var splitOverCap = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 5, declaredWeightKg = 2.0m, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_exceeds_batch_cap", await Br15Fixture.ErrorCode(splitOverCap));
    }

    [Fact]
    public async Task Remote_intake_provisional_boxing_blocks_disbursement_until_qc_approves_and_supports_retake_onsite_reject()
    {
        var (o, supplier) = await OpenBatchAsync();
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt 350–450 g", quantity = 200, unitPrice = 250_000,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        // Đạt sẵn 160 con OnSite (80%) để mở chế độ Remote và đủ điều kiện số lượng khi chốt phiếu.
        await using (var db = f.OpenDb())
        {
            var p = await db.ProcurementOrders.SingleAsync(x => x.PoNo == poNo);
            var now = DateTimeOffset.UtcNow.AddDays(-1);
            var lot = new SupplyLot
            {
                LotCode = $"LN-{f.Next()}", ProcurementOrderId = p.SupplyRecordId, BatchId = o.Batch.BatchId, OriginRegion = "Năm Căn, Cà Mau",
                HarvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), DeclaredSpecies = "Scylla paramamosain",
                DeclaredCount = 160, DeclaredWeightKg = 64m, TraceStatus = "Verified", CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync();
            db.GoodsReceipts.Add(new GoodsReceipt
            {
                ReceiptNo = $"GR-{f.Next()}", SupplyLotId = lot.SupplyRecordId, BatchId = o.Batch.BatchId,
                ReceivedAt = now, ReceivedBy = o.Batch.Farmer.UserId, InspectionMode = "OnSite",
                Status = "Completed", AcceptedCount = 160, RejectedCount = 0, AcceptedWeightG = 64_000, CompletedAt = now, CreatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        async Task<HttpResponseMessage> UploadRemoteEvidenceAsync(string batchCode, decimal lat, decimal lng, int seed, string slotEventType = "RemoteIntake", string? slotCode = null)
        {
            var form = new MultipartFormDataContent();
            form.Add(new StringContent(batchCode), "batchCode");
            if (!string.IsNullOrEmpty(slotCode))
                form.Add(new StringContent(slotCode), "slotCode");
            form.Add(new StringContent(slotEventType), "slotEventType");
            form.Add(new StringContent(DateTimeOffset.UtcNow.AddSeconds(-1).ToString("O")), "capturedAt");
            form.Add(new StringContent(lat.ToString(System.Globalization.CultureInfo.InvariantCulture)), "latitude");
            form.Add(new StringContent(lng.ToString(System.Globalization.CultureInfo.InvariantCulture)), "longitude");
            var bytes = EvidenceImages.Noise(seed);
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "image", $"remote-{seed}.png");
            return await o.Farmer.PostAsync("/api/evidence", form);
        }

        // GPS cách trại quá xa -> bị từ chối.
        var farUpload = await UploadRemoteEvidenceAsync(o.Batch.Code, 10.77m, 106.69m, 920001);
        Assert.Equal("evidence.not_at_farm", await Br15Fixture.ErrorCode(farUpload));

        // Lập phiếu Remote gồm 2 con.
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 2, declaredWeightKg = 0.8m, inspectionMode = "Remote",
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;

        // Dùng cân ngoài mà không có ảnh chụp trong app -> chặn.
        var noPhoto = await Br15Fixture.PostJson(o.Farmer, $"/api/goods-receipts/{r1No}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 390m, slotCode = "0001",
        });
        Assert.Equal("sourcing.remote_photo_required", await Br15Fixture.ErrorCode(noPhoto));

        var ev1 = await Br15Fixture.Body(await UploadRemoteEvidenceAsync(o.Batch.Code, 8.7600m, 105.0500m, 920002));
        var ev1Id = ev1.GetProperty("id").GetInt64();
        var ev2 = await Br15Fixture.Body(await UploadRemoteEvidenceAsync(o.Batch.Code, 8.7600m, 105.0500m, 920003));
        var ev2Id = ev2.GetProperty("id").GetInt64();

        var rec1 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/goods-receipts/{r1No}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 390m, intakeEvidenceId = ev1Id, slotCode = "0001",
        }));
        var rec2 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/goods-receipts/{r1No}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 410m, intakeEvidenceId = ev2Id, slotCode = "0002",
        }));
        Assert.Equal("PendingVerification", rec1.GetProperty("crabInventoryStatus").GetString());
        Assert.Equal("0001", rec1.GetProperty("slotCode").GetString());
        Assert.Equal("PendingVerification", rec2.GetProperty("crabInventoryStatus").GetString());

        // Cua đã thả hộp tạm nhưng còn PendingVerification nên giải ngân mốc 1 vẫn bị chặn.
        var disbursementBlock = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/tranches/1/request", new { });
        Assert.NotEqual(HttpStatusCode.OK, disbursementBlock.StatusCode);

        // Người nuôi gửi QC duyệt từ xa -> PendingVerification kèm SLA.
        var submitted = await Br15Fixture.Body(await o.Farmer.PostAsync($"/api/goods-receipts/{r1No}/submit-remote", null));
        Assert.Equal("PendingVerification", submitted.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, submitted.GetProperty("remoteReviewDueAt").ValueKind);

        // QC yêu cầu chụp lại hộp 0001 -> phiếu chuyển Flagged, sinh CaptureRequest và Alert EvidenceFlag.
        var qcId = submitted.GetProperty("qcUserId").GetInt64();
        using var qcClient = f.Client(qcId, Roles.QcInspector);
        var flagged = await Br15Fixture.Body(await Br15Fixture.PostJson(qcClient, $"/api/goods-receipts/{r1No}/remote-review", new
        {
            decision = "RequestRetake", note = "Ảnh hộp 0001 hơi tối", slotCodes = new[] { "0001" },
        }));
        Assert.Equal("Flagged", flagged.GetProperty("status").GetString());
        await using (var dbCheck = f.OpenDb())
        {
            var slot1Id = await dbCheck.PhysicalSlots.Where(s => s.OperatorId == o.Batch.Farmer.OperatorId && s.SlotCode == "0001")
                .Select(s => s.SlotId).SingleAsync();
            Assert.True(await dbCheck.CaptureRequests.AnyAsync(c => c.BatchId == o.Batch.BatchId && c.SlotId == slot1Id && c.Status == "Open"));
            Assert.True(await dbCheck.Alerts.AnyAsync(a => a.BatchId == o.Batch.BatchId && a.AlertType == "EvidenceFlag"));
        }

        // Chưa chụp ảnh mới sau khi bị gắn cờ -> chặn gửi duyệt lại.
        Assert.Equal("sourcing.retake_evidence_required", await Br15Fixture.ErrorCode(await o.Farmer.PostAsync($"/api/goods-receipts/{r1No}/submit-remote", null)));

        // Chụp lại ảnh mới cho hộp 0001 -> gửi lại và đúng QC được giao duyệt (Admin không duyệt thay, BR-245) -> cua chuyển sang Holding, phiếu Completed, xem được ảnh.
        await Br15Fixture.Body(await UploadRemoteEvidenceAsync(o.Batch.Code, 8.7600m, 105.0500m, 920099, "Retake", "0001"));
        var resubmitted = await Br15Fixture.Body(await o.Farmer.PostAsync($"/api/goods-receipts/{r1No}/submit-remote", null));
        using var reviewerClient = f.Client(resubmitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        using var adminClient = f.Client(await f.CreateUserAsync("Admin từ xa", Roles.PlatformAdmin), Roles.PlatformAdmin);
        using var otherQc = f.Client(await f.CreateUserAsync("QC không được giao", Roles.QcInspector), Roles.QcInspector);
        foreach (var wrong in new[] { adminClient, otherQc })
            Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(wrong, $"/api/goods-receipts/{r1No}/remote-review", new { decision = "Approve", note = "Duyệt thay" })).StatusCode);
        var pendingList = await Br15Fixture.Body(await reviewerClient.GetAsync("/api/goods-receipts/remote-pending"));
        Assert.Contains(pendingList.EnumerateArray(), x => x.GetProperty("receiptNo").GetString() == r1No);
        var imgResp = await reviewerClient.GetAsync($"/api/goods-receipts/{r1No}/evidence/{ev1Id}/image");
        Assert.Equal(HttpStatusCode.OK, imgResp.StatusCode);

        var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(reviewerClient, $"/api/goods-receipts/{r1No}/remote-review", new
        {
            decision = "Approve", note = "Ảnh và số cân hợp lệ",
        }));
        Assert.Equal("Completed", approved.GetProperty("status").GetString());

        await using (var dbCheck = f.OpenDb())
        {
            var crab1 = await dbCheck.CrabUnits.SingleAsync(c => c.CrabCode == rec1.GetProperty("crabCode").GetString());
            var crab2 = await dbCheck.CrabUnits.SingleAsync(c => c.CrabCode == rec2.GetProperty("crabCode").GetString());
            Assert.Equal("Holding", crab1.InventoryStatus);
            Assert.Equal("Holding", crab2.InventoryStatus);
        }

        // Phiếu Remote thứ 2: test RequireOnSite (tạo phân công SiteVisit) rồi Reject (cua thành Returned, trả hộp 0003 về Available).
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 1, declaredWeightKg = 0.4m, inspectionMode = "Remote",
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        var ev3 = await Br15Fixture.Body(await UploadRemoteEvidenceAsync(o.Batch.Code, 8.7600m, 105.0500m, 920004));
        var rec3 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/goods-receipts/{r2No}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 375m, intakeEvidenceId = ev3.GetProperty("id").GetInt64(), slotCode = "0003",
        }));
        var r2Submitted = await Br15Fixture.Body(await o.Farmer.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
        using var qc2 = f.Client(r2Submitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var requireVisit = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new
        {
            decision = "RequireOnSite", note = "Cần tới trại kiểm tra thực tế",
        }));
        Assert.Equal("Flagged", requireVisit.GetProperty("status").GetString());
        await using (var dbCheck = f.OpenDb())
        {
            Assert.True(await dbCheck.QcAssignments.AnyAsync(a => a.BatchId == o.Batch.BatchId && a.AssignmentKind == "SiteVisit" && a.Status == "Assigned"));
        }

        var rejected = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new
        {
            decision = "Reject", note = "Không đạt kiểm tra đầu vào",
        }));
        Assert.Equal("Cancelled", rejected.GetProperty("status").GetString());
        Assert.Equal(0, rejected.GetProperty("acceptedCount").GetInt32());
        Assert.Equal(1, rejected.GetProperty("rejectedCount").GetInt32());

        await using (var dbCheck = f.OpenDb())
        {
            var crab3 = await dbCheck.CrabUnits.SingleAsync(c => c.CrabCode == rec3.GetProperty("crabCode").GetString());
            Assert.Equal("Returned", crab3.InventoryStatus);
            var slot3 = await dbCheck.PhysicalSlots.SingleAsync(s => s.OperatorId == o.Batch.Farmer.OperatorId && s.SlotCode == "0003");
            Assert.Equal("Available", slot3.Status);
        }
    }

    [Fact]
    public async Task OnSite_receipt_auto_completes_on_last_crab_and_complete_endpoint_is_idempotent()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 2);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 2, unitPrice = 250_000,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;
        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 2, declaredWeightKg = 0.8m,
        }));
        var receiptNo = receipt.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(receipt.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        var first = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 380m)));
        Assert.False(first.GetProperty("receiptCompleted").GetBoolean());

        var second = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 410m)));
        Assert.True(second.GetProperty("receiptCompleted").GetBoolean());

        var after = await Br15Fixture.Body(await qc.GetAsync($"/api/goods-receipts/{receiptNo}"));
        Assert.Equal("Completed", after.GetProperty("status").GetString());
        Assert.Equal(2, after.GetProperty("acceptedCount").GetInt32());

        // Gọi lại /complete lần nữa vẫn trả 200 idempotent, tránh gãy thao tác cũ.
        var idempotent = await Br15Fixture.Body(await qc.PostAsync($"/api/goods-receipts/{receiptNo}/complete", null));
        Assert.Equal("Completed", idempotent.GetProperty("status").GetString());
    }

    [Fact]
    public async Task OnSite_receipt_allows_inplace_replacement_after_rejection_and_auto_completes_on_accepted_target()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 3);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 3, unitPrice = 250_000,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;
        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 3, declaredWeightKg = 1.2m,
        }));
        var receiptNo = receipt.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(receipt.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        var c1 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 380m)));
        Assert.False(c1.GetProperty("receiptCompleted").GetBoolean());

        var c2 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(twoClaws: false, weight: 370m)));
        Assert.Equal("Rejected", c2.GetProperty("conclusion").GetString());
        Assert.False(c2.GetProperty("receiptCompleted").GetBoolean());

        // Con thứ 3 đạt (mới đạt 2/3, loại 1): phiếu KHÔNG được tự đóng sớm, vẫn mở để kiểm con đổi bù tại chỗ.
        var c3 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 390m)));
        Assert.False(c3.GetProperty("receiptCompleted").GetBoolean());

        var extraDenied = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 1, declaredWeightKg = 0.4m,
        });
        Assert.Equal("sourcing.receipt_exceeds_po", await Br15Fixture.ErrorCode(extraDenied));

        // Con thứ 4 đổi bù đạt -> đủ 3/3 con đạt, phiếu tự động hoàn tất và PO chuyển Received.
        var c4 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 405m)));
        Assert.True(c4.GetProperty("receiptCompleted").GetBoolean());

        var after = await Br15Fixture.Body(await qc.GetAsync($"/api/goods-receipts/{receiptNo}"));
        Assert.Equal("Completed", after.GetProperty("status").GetString());
        Assert.Equal(3, after.GetProperty("acceptedCount").GetInt32());
        Assert.Equal(1, after.GetProperty("rejectedCount").GetInt32());

        var orders = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/procurement-orders"));
        Assert.Equal("Received", orders.EnumerateArray().Single(x => x.GetProperty("poNo").GetString() == poNo).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Operator_can_cancel_empty_receipt_to_free_po_capacity()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 3);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 3, unitPrice = 250_000,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 3, declaredWeightKg = 1.2m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;

        var cancelled = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/goods-receipts/{r1No}/cancel", new
        {
            reason = "Nhập nhầm số con, lập lại phiếu",
        }));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());

        // Đã trả lại hạn mức 3/3 con cho PO -> lập được phiếu mới ngay.
        var r2 = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 3, declaredWeightKg = 1.2m,
        });
        Assert.Equal(HttpStatusCode.Created, r2.StatusCode);

        // Nếu phiếu đã kiểm >= 1 con thì không cho tự huỷ.
        var r2Body = await Br15Fixture.Body(r2);
        var r2No = r2Body.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r2Body.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{r2No}/inspections", Inspection(weight: 390m)));
        var denyCancel = await Br15Fixture.PostJson(o.Farmer, $"/api/goods-receipts/{r2No}/cancel", new { reason = "Thử huỷ" });
        Assert.Equal("sourcing.receipt_has_inspections", await Br15Fixture.ErrorCode(denyCancel));
    }

    [Fact]
    public async Task Admin_can_reassign_qc_force_close_stuck_receipt_and_timeout_job_raises_alert()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 3);
        await f.CreateUserAsync("Nhân viên kiểm phẩm dự phòng", Roles.QcInspector);

        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 3, unitPrice = 250_000,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;
        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), declaredSpecies = "Scylla paramamosain",
            declaredCount = 3, declaredWeightKg = 1.2m,
        }));
        var receiptNo = receipt.GetProperty("receiptNo").GetString()!;
        var oldQcId = receipt.GetProperty("qcUserId").GetInt64();

        // Quá ngưỡng 4h chưa đóng -> job nền tự phát cảnh báo MilestoneDelay.
        await using (var dbSeed = f.OpenDb())
        {
            await dbSeed.GoodsReceipts.Where(r => r.ReceiptNo == receiptNo)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ReceivedAt, DateTimeOffset.UtcNow.AddHours(-5)));
        }
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var job = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Features.Sourcing.GoodsReceiptTimeoutService>();
            Assert.True(await job.RunAsync() >= 1);
        }
        await using (var dbCheck = f.OpenDb())
        {
            Assert.True(await dbCheck.Alerts.AnyAsync(a => a.BatchId == o.Batch.BatchId && a.AlertType == "MilestoneDelay" && a.Status == "Open"));
        }

        // Admin phân công lại QC khác -> QC cũ bị từ chối (403), QC mới kiểm tiếp được.
        using var admin = f.Admin();
        var reassigned = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/goods-receipts/{receiptNo}/reassign-qc", new
        {
            reason = "QC cũ bị sự cố thiết bị",
        }));
        var newQcId = reassigned.GetProperty("qcUserId").GetInt64();
        Assert.NotEqual(oldQcId, newQcId);

        using var oldQc = f.Client(oldQcId, Roles.QcInspector);
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(oldQc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection())).StatusCode);

        using var newQc = f.Client(newQcId, Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(newQc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 395m)));

        // QC mới kiểm dở 1/3 rồi dừng -> Admin đóng sự cố chốt Completed theo 1 con và nhả hạn mức 2 con còn lại.
        var closed = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/goods-receipts/{receiptNo}/admin-close", new
        {
            reason = "Chốt phần đã kiểm do nhà cung cấp giao thiếu",
        }));
        Assert.Equal("Completed", closed.GetProperty("status").GetString());
        Assert.Equal(1, closed.GetProperty("acceptedCount").GetInt32());

        var nextReceipt = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = DateOnly.FromDateTime(DateTime.UtcNow), declaredSpecies = "Scylla paramamosain",
            declaredCount = 2, declaredWeightKg = 0.8m,
        });
        Assert.Equal(HttpStatusCode.Created, nextReceipt.StatusCode);
    }

    [Fact]
    public async Task Sourcing_auto_fills_defaults_and_enforces_ordered_and_harvested_date_bounds()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 5);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);

        // Kiểm tra validation OrderedOn: tương lai hoặc quá 30 ngày đều bị từ chối.
        var futurePo = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn.AddDays(1), quantity = 5,
        });
        Assert.Equal("sourcing.ordered_in_future", await Br15Fixture.ErrorCode(futurePo));

        var stalePo = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn.AddDays(-31), quantity = 5,
        });
        Assert.Equal("sourcing.ordered_too_old", await Br15Fixture.ErrorCode(stalePo));

        // Lô P không gửi unitPrice / agreedSpec / orderedOn -> tự lấy ngày VN, agreedSpec rỗng, giá quy đổi từ Seed (250.000 * 1000 / 420 = 595.238).
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, quantity = 5,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;
        Assert.Equal(todayVn.ToString("yyyy-MM-dd"), po.GetProperty("orderedOn").GetString());
        Assert.Equal("", po.GetProperty("agreedSpec").GetString());
        Assert.Equal(595_238L, po.GetProperty("unitPrice").GetInt64());

        // Kiểm tra validation HarvestedOn: tương lai hoặc quá 7 ngày đều bị từ chối.
        var futureReceipt = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn.AddDays(1), declaredCount = 2, declaredWeightKg = 0.8m,
        });
        Assert.Equal("sourcing.harvested_in_future", await Br15Fixture.ErrorCode(futureReceipt));

        var staleReceipt = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn.AddDays(-8), declaredCount = 2, declaredWeightKg = 0.8m,
        });
        Assert.Equal("sourcing.harvested_too_old", await Br15Fixture.ErrorCode(staleReceipt));

        // Không gửi originRegion trên lô Legacy -> không tự lấy tên nhà cung cấp làm xuất xứ mà đánh dấu cần kiểm tra (originNeedsReview = true).
        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn.AddDays(-7), declaredCount = 2, declaredWeightKg = 0.8m,
        }));
        Assert.Equal("", receipt.GetProperty("originRegion").GetString());
        Assert.True(receipt.GetProperty("originNeedsReview").GetBoolean());
        Assert.Equal(po.GetProperty("supplierName").GetString(), receipt.GetProperty("supplierName").GetString());

        // Lô T vẫn bắt buộc nhập unitPrice khi lập đơn mua nguồn.
        var tBatch = await Br15Scenario.TBatchAsync(f);
        using var tFarmer = tBatch.Farmer.Client(f);
        var missingPrice = await Br15Fixture.PostJson(tFarmer, $"/api/batches/{tBatch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, quantity = 5,
        });
        Assert.Equal("sourcing.unit_price_required", await Br15Fixture.ErrorCode(missingPrice));
    }

    [Fact]
    public async Task Holding_batch_blocks_sourcing_in_harvesting_and_blocks_restock_after_cutoff()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 4);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn, quantity = 2,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;
        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 1, declaredWeightKg = 0.4m,
        }));
        var receiptNo = receipt.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(receipt.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var insp = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 390m)));
        var crabCode = insp.GetProperty("crabCode").GetString()!;
        var evId = await BoxPhotoAsync(o.Batch.BatchId, "0001", o.Batch.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode, slotCode = "0001", evidenceId = evId,
        }));

        // Lô đã sang InProduction và quá hạn thả bù (RestockCutoffDays) -> chặn mua vượt funded.
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == o.Batch.BatchId);
            b.StockedAt = DateTimeOffset.UtcNow.AddDays(-(b.RestockCutoffDays + 2));
            await db.SaveChangesAsync();
        }
        var restockAfterCutoff = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn, quantity = 3,
        });
        Assert.Equal("sourcing.restock_cutoff", await Br15Fixture.ErrorCode(restockAfterCutoff));

        // Lô đã sang Harvesting -> chặn cả lập đơn mới lẫn lập phiếu nhận mới trên đơn còn mở.
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == o.Batch.BatchId);
            b.Status = "Harvesting";
            await db.SaveChangesAsync();
        }
        var poInHarvest = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn, quantity = 1,
        });
        Assert.Equal("sourcing.batch_not_open", await Br15Fixture.ErrorCode(poInHarvest));

        var receiptInHarvest = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 1, declaredWeightKg = 0.4m,
        });
        Assert.Equal("sourcing.batch_not_open", await Br15Fixture.ErrorCode(receiptInHarvest));
    }

    [Fact]
    public async Task Create_receipt_validates_declared_weight_average_and_usable_box_capacity()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 5);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        await using (var db = f.OpenDb())
        {
            // Giữ lại đúng 3 hộp khả dụng (0001..0003), các hộp còn lại đặt Maintenance.
            await db.PhysicalSlots
                .Where(s => s.OperatorId == o.Batch.Farmer.OperatorId && s.SlotCode != "0001" && s.SlotCode != "0002" && s.SlotCode != "0003")
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.Status, "Maintenance"));
        }

        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn, quantity = 5,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        var tooLight = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 4, declaredWeightKg = 0.2m,
        });
        Assert.Equal("sourcing.declared_weight_unrealistic", await Br15Fixture.ErrorCode(tooLight));

        var tooHeavy = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 4, declaredWeightKg = 8.0m,
        });
        Assert.Equal("sourcing.declared_weight_unrealistic", await Br15Fixture.ErrorCode(tooHeavy));

        var noBoxes = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 4, declaredWeightKg = 1.6m,
        });
        Assert.Equal("sourcing.insufficient_boxes", await Br15Fixture.ErrorCode(noBoxes));

        // 3 hộp trống -> nhận 3 con hợp lệ.
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 3, declaredWeightKg = 1.2m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;

        // 1 con đạt xếp hộp 0001 rồi chết -> hộp 0001 trống trở lại, còn 2 con chưa nhận trên r1 -> đủ sức chứa cho thêm 1 con nữa (3 - 0 - 2 = 1).
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var insp = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{r1No}/inspections", Inspection(weight: 390m)));
        var crabCode = insp.GetProperty("crabCode").GetString()!;
        var boxEv = await BoxPhotoAsync(o.Batch.BatchId, "0001", o.Batch.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/box-assignments", new
        {
            crabCode, slotCode = "0001", evidenceId = boxEv,
        }));
        var deadEv = await BoxPhotoAsync(o.Batch.BatchId, "0001", o.Batch.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/crab-units/{crabCode}/events", new
        {
            eventType = "Died", evidenceId = deadEv, note = "Cua chết",
        }));

        var r2Ok = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 1, declaredWeightKg = 0.4m,
        });
        Assert.Equal(HttpStatusCode.Created, r2Ok.StatusCode);
    }

    [Fact]
    public async Task Incoming_inspection_rejects_crab_below_batch_weight_threshold_and_allows_replacement()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 2);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn, quantity = 2,
        }));
        var receipt = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{po.GetProperty("poNo").GetString()}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 2, declaredWeightKg = 0.8m,
        }));
        var receiptNo = receipt.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(receipt.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        // Lô ExpectedAvgWeightG = 420 g, có lưu nuôi -> ngưỡng tối thiểu 210 g; con 120 g tự động loại dù các tiêu chí khác đạt.
        var undersized = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 120m)));
        Assert.Equal("Rejected", undersized.GetProperty("conclusion").GetString());
        Assert.Contains("khối lượng dưới ngưỡng đầu vào (210 g)", undersized.GetProperty("rejectReason").GetString());
        Assert.Equal(JsonValueKind.Null, undersized.GetProperty("crabCode").ValueKind);
        Assert.False(undersized.GetProperty("receiptCompleted").GetBoolean());

        var ok1 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 320m)));
        Assert.Equal("Accepted", ok1.GetProperty("conclusion").GetString());
        Assert.False(ok1.GetProperty("receiptCompleted").GetBoolean());

        var ok2 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", Inspection(weight: 350m)));
        Assert.True(ok2.GetProperty("receiptCompleted").GetBoolean());
    }

    [Fact]
    public async Task Remote_intake_quota_reserves_full_unaccepted_slots_when_open_receipt_has_rejections()
    {
        var (o, supplier) = await OpenBatchAsync(fundedCrabs: 200);
        var todayVn = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = todayVn, quantity = 200,
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        await using (var db = f.OpenDb())
        {
            var p = await db.ProcurementOrders.SingleAsync(x => x.PoNo == poNo);
            var now = DateTimeOffset.UtcNow.AddDays(-2);
            var lot = new SupplyLot
            {
                LotCode = $"LN-{f.Next()}", ProcurementOrderId = p.SupplyRecordId, BatchId = o.Batch.BatchId, OriginRegion = "Năm Căn, Cà Mau",
                HarvestedOn = todayVn.AddDays(-2), DeclaredSpecies = "Scylla paramamosain",
                DeclaredCount = 160, DeclaredWeightKg = 64m, TraceStatus = "Verified", CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync();
            db.GoodsReceipts.Add(new GoodsReceipt
            {
                ReceiptNo = $"GR-{f.Next()}", SupplyLotId = lot.SupplyRecordId, BatchId = o.Batch.BatchId,
                ReceivedAt = now, ReceivedBy = o.Batch.Farmer.UserId, InspectionMode = "OnSite",
                Status = "Completed", AcceptedCount = 160, RejectedCount = 0, AcceptedWeightG = 64_000, CompletedAt = now, CreatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        // Mở 2 phiếu Remote (8 + 8 = 16/20 con) -> trên phiếu r1 ghi 2 con bị loại (chưa đạt).
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 8, declaredWeightKg = 3.2m, inspectionMode = "Remote",
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 8, declaredWeightKg = 3.2m, inspectionMode = "Remote",
        }));

        async Task<long> UploadRemotePhotoAsync(int seed)
        {
            var form = new MultipartFormDataContent();
            form.Add(new StringContent(o.Batch.Code), "batchCode");
            form.Add(new StringContent("RemoteIntake"), "slotEventType");
            form.Add(new StringContent(DateTimeOffset.UtcNow.AddSeconds(-1).ToString("O")), "capturedAt");
            form.Add(new StringContent("8.7600"), "latitude");
            form.Add(new StringContent("105.0500"), "longitude");
            var bytes = EvidenceImages.Noise(seed);
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "image", $"remote-{seed}.png");
            var ev = await Br15Fixture.Body(await o.Farmer.PostAsync("/api/evidence", form));
            return ev.GetProperty("id").GetInt64();
        }

        for (var i = 0; i < 2; i++)
        {
            var photo = await UploadRemotePhotoAsync(930001 + i);
            var rej = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/goods-receipts/{r1No}/remote-intake", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = false, foodSafe = true,
                weightG = 350m, intakeEvidenceId = photo,
            }));
            Assert.Equal("Rejected", rej.GetProperty("conclusion").GetString());
        }

        // Phiếu r1 vẫn đang mở giữ đủ 8 chỗ (8 - 0 accepted), không được nhả ảo 2 chỗ vì có con bị loại -> remoteRemaining = 4.
        var quota = await Br15Fixture.Body(await o.Farmer.GetAsync($"/api/batches/{o.Batch.Code}/remote-intake-quota"));
        Assert.Equal(16, quota.GetProperty("remoteUsed").GetInt32());
        Assert.Equal(4, quota.GetProperty("remoteRemaining").GetInt32());

        var overCap = await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{poNo}/receipts", new
        {
            harvestedOn = todayVn, declaredCount = 5, declaredWeightKg = 2.0m, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_exceeds_batch_cap", await Br15Fixture.ErrorCode(overCap));
    }
}
