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

    /// <summary>Lô P đã mở với 200 con được cấp vốn, trại có 20 hộp, một nhà cung cấp đã xác minh, pool có ít nhất một QC.</summary>
    private async Task<(Opened Opened, long SupplierId)> OpenBatchAsync()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true, slots: 250);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 200 * Br15Scenario.CostPerCrab);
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
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplierId, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt 350–450 g", quantity = 100, unitPrice = 250_000,
        }));
        return await Br15Fixture.Body(await Br15Fixture.PostJson(o.Farmer, $"/api/procurement-orders/{po.GetProperty("poNo").GetString()}/receipts", new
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
        // 200 con được cấp vốn + dự phòng 10.000.000 ÷ 250.000 đ mỗi con giống = 40 con thả bù.
        var over = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 241, unitPrice = 250_000,
        });
        Assert.Equal("sourcing.exceeds_funded", await Br15Fixture.ErrorCode(over));
        var ok = await Br15Fixture.PostJson(o.Farmer, $"/api/batches/{o.Batch.Code}/procurement-orders", new
        {
            supplierPartyId = supplier, orderedOn = DateOnly.FromDateTime(DateTime.UtcNow), agreedSpec = "Cua thịt", quantity = 240, unitPrice = 250_000,
        });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        await using var db = f.OpenDb();
        Assert.True(await db.BatchParticipants.AnyAsync(p => p.BatchId == o.Batch.BatchId && p.PartyId == supplier && p.ParticipantRole == "Supplier"));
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
        var (o, supplier) = await OpenBatchAsync();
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

        // Kiểm phiếu #1: đạt 2, loại 1 -> hoàn tất -> PO chuyển PartiallyReceived (2/3).
        using (var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector))
        {
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", Inspection()));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", Inspection(weight: 400m)));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", Inspection(twoClaws: false)));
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
}
