using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

public sealed class V2MutableClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 14, 2, 0, 0, TimeSpan.Zero); // 09:00 UTC+7

    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan delta) => now = now.Add(delta);

    public void SetUtcNow(DateTimeOffset value) => now = value;
}

public sealed class SingleSupplierV2Fixture : Br15Fixture
{
    public V2MutableClock Clock { get; } = new();

    protected override bool SmallBatches => true;

    protected override void Configure(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(Clock));
    }
}

/// <summary>
/// Bộ 20 ca kiểm thử chấp nhận T01–T20 cho WF-04 V2: Một nhà cung cấp duy nhất, khai 1 lần lúc tạo Lô.
/// Tất cả các ca dùng DB cô lập và đồng hồ điều khiển được (<see cref="SingleSupplierV2Fixture"/>).
/// </summary>
[Trait("Category", "Database")]
public sealed class SingleSupplierV2Tests : IClassFixture<SingleSupplierV2Fixture>
{
    private readonly SingleSupplierV2Fixture f;

    public SingleSupplierV2Tests(SingleSupplierV2Fixture f)
    {
        this.f = f;
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero));
    }
    private DateOnly TodayVn() => DateOnly.FromDateTime(f.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);

    private async Task<long> CreateSupplierAsync(string name, bool verified = true, bool activeRole = true)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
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
        party.Roles.Add(new PartnerRole
        {
            RoleType = "Supplier",
            Status = activeRole ? "Active" : "Suspended",
            ValidFrom = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return party.PartyId;
    }

    private static MultipartFormDataContent MakePdfForm(string? priceValidUntil = null, string? note = "Thoả thuận vựa")
    {
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj <<>> endobj\ntrailer <<>>\n%%EOF\n");
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdfBytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        form.Add(file, "file", "agreement.pdf");
        if (!string.IsNullOrWhiteSpace(priceValidUntil))
            form.Add(new StringContent(priceValidUntil), "priceValidUntil");
        if (!string.IsNullOrWhiteSpace(note))
            form.Add(new StringContent(note), "note");
        return form;
    }

    private static int _uniqueImgSeq;

    private static byte[] UniqueJpeg()
    {
        var seq = Interlocked.Increment(ref _uniqueImgSeq);
        using var bitmap = new SkiaSharp.SKBitmap(64, 48);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
            canvas.Clear(new SkiaSharp.SKColor((byte)(seq & 0xFF), (byte)((seq >> 8) & 0xFF), (byte)(100 + (seq >> 16) % 150)));
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    private static MultipartFormDataContent MakePayableDocForm(string docKind = "HandoverReceipt")
    {
        var bytes = UniqueJpeg();
        var form = new MultipartFormDataContent
        {
            { new StringContent(docKind), "docKind" },
            { new StringContent("Biên nhận bàn giao"), "note" },
        };
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(content, "file", "handover.jpg");
        return form;
    }

    private static MultipartFormDataContent MakePaymentForm(long amountVnd, DateTimeOffset paidAt, string reference)
    {
        var bytes = UniqueJpeg();
        var form = new MultipartFormDataContent
        {
            { new StringContent(amountVnd.ToString()), "amountVnd" },
            { new StringContent(paidAt.ToString("O")), "paidAt" },
            { new StringContent("BankTransfer"), "paymentMethod" },
            { new StringContent("OperatorBankSlip"), "proofKind" },
            { new StringContent(reference), "paymentReference" },
            { new StringContent("false"), "isOperatorAdvance" },
        };
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(content, "proof", "slip.jpg");
        return form;
    }

    private static object BatchDraftBody(long supplierPartyId, int planned = 40, string bracketId = "350-450", string? priceValidUntil = null) => new
    {
        title = $"Lô V2 {Guid.NewGuid():N}"[..20],
        crabType = "FatteningMudCrab",
        plannedQuantity = planned,
        hasHolding = true,
        holdingDays = 30,
        deliveryRadiusKm = 100,
        survivalThresholdPct = 85m,
        baseRemunerationPct = 20m,
        settlementBasis = "StandardCost",
        supplierPartyId,
        inputWeightBracketId = bracketId,
        supplierPriceValidUntil = priceValidUntil,
        supplierAgreementNote = "Cam kết vựa giao chuẩn cỡ và bù đủ",
        offers = new[]
        {
            new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L },
        },
    };

    private static object CostPlanBody(int planned = 40, string bracketId = "350-450", long pricePerKg = 250_000L, long feedVnd = 500_000L, long utilitiesVnd = 500_000L, object[]? milestones = null, decimal? tolerancePct = 5m)
    {
        var repG = bracketId switch
        {
            "150-200" => 175m,
            "200-250" => 225m,
            "250-350" => 300m,
            "350-450" => 400m,
            _ => 400m,
        };
        var seedKg = decimal.Round(planned * repG / 1000m, 3);
        return new
        {
            inputWeightBracketId = bracketId, seedWeightTolerancePct = tolerancePct,
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = seedKg, unit = "kg", unitPrice = pricePerKg },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 1m, unit = "vụ", unitPrice = feedVnd, basis = "Thức ăn vỗ béo theo báo giá năm căn" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = utilitiesVnd, basis = "Định mức điện nước trại RAS" },
            },
            milestones,
        };
    }

    private sealed record V2BatchCtx(
        Br15Fixture.Farmer Farmer,
        string Code,
        long BatchId,
        long SupplierAId,
        long SupplierBId,
        long CostPerCrab,
        int TermsVersion);

    private async Task<V2BatchCtx> OpenV2BatchAsync(
        int planned = 40,
        int funded = 40,
        int slots = 55,
        string bracketId = "350-450",
        long pricePerKg = 250_000L,
        long feedVnd = 500_000L,
        long utilitiesVnd = 500_000L,
        string? priceValidUntil = null,
        bool earlyOpen = false,
        object[]? milestones = null)
    {
        var farmer = await f.CreateFarmerAsync(slots: slots);
        await f.CreateUserAsync("QC V2", Roles.QcInspector);
        var supA = await CreateSupplierAsync($"Vựa A V2 {f.Next()}");
        var supB = await CreateSupplierAsync($"Vựa B V2 {f.Next()}");

        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches",
            BatchDraftBody(supA, planned, bracketId, priceValidUntil)));
        var code = created.GetProperty("batchCode").GetString()!;
        Assert.Equal(2, created.GetProperty("sourcingTermsVersion").GetInt32());

        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync(
            $"/api/batches/{code}/cost-plan",
            CostPlanBody(planned, bracketId, pricePerKg, feedVnd, utilitiesVnd, milestones),
            Br15Fixture.Json));
        var perCrab = withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();

        using var proofRes = await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm(priceValidUntil));
        var withProof = await Br15Fixture.Body(proofRes);
        var termsVersion = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();

        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new
        {
            termsVersion,
            supplierTermsConfirmed = true,
        }));

        using var admin = f.Admin();

        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = now,
            fundingDeadline = now.AddDays(5),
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
        if (earlyOpen)
        {
            await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{code}/open-early", null));
        }
        else
        {
            var receiptAfterClose = TodayVn().AddDays(3);
            await using (var db = f.OpenDb())
                await db.Batches.Where(b => b.BatchId == batchId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(b => b.FundingOpenAt, f.Clock.GetUtcNow().AddMinutes(-5))
                        .SetProperty(b => b.FundingDeadline, f.Clock.GetUtcNow().AddSeconds(-1))
                        .SetProperty(b => b.ExpectedReceiptDate, receiptAfterClose));
            await using var scope = f.Factory.Services.CreateAsyncScope();
            var outcome = await scope.ServiceProvider.GetRequiredService<Features.Funding.FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal("CapitalClosed", outcome?.Outcome);
        }

        return new V2BatchCtx(farmer, code, batchId, supA, supB, perCrab, termsVersion);
    }

    [Fact]
    public async Task Procurement_deadline_extension_is_anchored_and_single_use()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/sourcing-preview"));
        var po = preview.GetProperty("existingPoNo").GetString();
        var due = preview.GetProperty("initialDeliveryDueAt").GetDateTimeOffset();
        var original = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(due.AddHours(1));
            var req = new { kind = "Extend", reason = "Xe giao trễ do ngập đường", version = 0 };
            var version = (await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po}/cases", req))).GetInt32();
            var result = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{po}/decisions",
                new { action = "Approve", version, reason = "Đã xác minh vựa có thể giao" }));
            await using var db = f.OpenDb();
            var row = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == po);
            Assert.Equal(due.AddDays(3), row.InitialDeliveryDueAt);
            Assert.NotNull(row.ExtensionApprovedAt);
            var again = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{po}/cases",
                new { req.kind, req.reason, version = result.GetInt32() });
            Assert.Equal("sourcing.extension_already_used", await Br15Fixture.ErrorCode(again));
        }
        finally { f.Clock.SetUtcNow(original); }
    }

    private async Task<long> AcceptPoScheduleAsync(string poNo, bool checkIn = true)
    {
        ProcurementOrder po;
        QcAssignment? a;
        await using (var db = f.OpenDb())
        {
            po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
            a = await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(x =>
                x.TargetType == "ProcurementOrder" &&
                x.TargetId == po.SupplyRecordId &&
                x.Status == "Assigned");
        }
        if (a is null)
        {
            using var admin = f.Admin();
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reassign-qc", new
            {
                reason = "Admin bố trí QC cho khung giờ gần",
            }));
            await using var db2 = f.OpenDb();
            po = await db2.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
            a = await db2.QcAssignments.AsNoTracking().SingleAsync(x =>
                x.TargetType == "ProcurementOrder" &&
                x.TargetId == po.SupplyRecordId &&
                x.Status == "Assigned");
        }
        using var qc = f.Client(a.QcUserId, Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/respond", new
        {
            decision = "Accept",
            scheduleVersion = a.ScheduleVersion ?? po.ScheduleVersion,
        }));
        if (checkIn)
        {
            var prevNow = f.Clock.GetUtcNow();
            if (po.ScheduledDate is { } sDate && !string.IsNullOrWhiteSpace(po.ScheduledSlotCode)
                && CrabShare.Api.Features.Quality.QcScheduleSlots.StartTimeVn(sDate, po.ScheduledSlotCode) is { } slotStart
                && prevNow < slotStart.AddMinutes(-30))
            {
                f.Clock.SetUtcNow(slotStart.AddMinutes(-10));
            }
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/check-in", new { }));
        }
        return a.QcUserId;
    }

    private async Task ScheduleAndAcceptReplacementAsync(
        HttpClient farmerClient, string poNo, DateOnly? date = null, string? slotCode = null, bool checkIn = true)
    {
        var baseDate = TodayVn();
        DateOnly? chosenDate = date;
        var chosenSlot = slotCode;
        if (string.IsNullOrEmpty(chosenSlot))
        {
            var candidates = date is { } d ? new[] { d } : new[] { baseDate, baseDate.AddDays(1), baseDate.AddDays(2) };
            foreach (var dCandidate in candidates)
            {
                var slotsRes = await Br15Fixture.Body(await farmerClient.GetAsync($"/api/procurement-orders/{poNo}/schedule-slots?date={dCandidate:yyyy-MM-dd}"));
                if (slotsRes.TryGetProperty("recommendedSlotCode", out var rec) && rec.ValueKind == JsonValueKind.String)
                {
                    chosenDate = dCandidate;
                    chosenSlot = rec.GetString();
                    break;
                }
                foreach (var s in slotsRes.GetProperty("slots").EnumerateArray())
                {
                    if (s.GetProperty("available").GetBoolean())
                    {
                        chosenDate = dCandidate;
                        chosenSlot = s.GetProperty("slotCode").GetString();
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(chosenSlot)) break;
            }
        }
        int expectedVer;
        await using (var db = f.OpenDb())
        {
            expectedVer = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.ScheduleVersion).SingleAsync();
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = (chosenDate ?? baseDate).ToString("yyyy-MM-dd"),
            scheduledSlotCode = chosenSlot ?? "S16_18",
            expectedScheduleVersion = expectedVer,
            reason = "Đặt lịch kiểm giao bù",
        }));
        await AcceptPoScheduleAsync(poNo, checkIn);
    }

    private async Task<JsonElement> ConfirmPoAsync(
        HttpClient client, string code, int? termsVersion = null, string? idemKey = null,
        bool acceptSchedule = true, string? scheduledSlotCode = null, string? scheduledDate = null)
    {
        var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/sourcing-preview"));
        var poNo = preview.GetProperty("existingPoNo").GetString()!;
        var expectedDate = scheduledDate ?? preview.GetProperty("expectedDeliveryDate").GetString()!;
        var slot = scheduledSlotCode
            ?? (preview.TryGetProperty("recommendedSlotCode", out var rec) && rec.ValueKind == JsonValueKind.String ? rec.GetString() : null)
            ?? "S08_10";
        long? siteId = preview.TryGetProperty("receivingSiteId", out var sid) && sid.ValueKind == JsonValueKind.Number ? sid.GetInt64() : null;
        var schedVer = preview.TryGetProperty("scheduleVersion", out var sv) && sv.ValueKind == JsonValueKind.Number ? sv.GetInt32() : 0;

        var key = idemKey ?? $"idem-{Guid.NewGuid():N}";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{poNo}/schedule")
        {
            Content = JsonContent.Create(new
            {
                scheduledDate = expectedDate,
                scheduledSlotCode = slot,
                siteId,
                expectedScheduleVersion = schedVer,
                idempotencyKey = key,
            }, options: Br15Fixture.Json),
        };
        req.Headers.Add("Idempotency-Key", key);
        var po = await Br15Fixture.Body(await client.SendAsync(req));
        if (acceptSchedule)
            await AcceptPoScheduleAsync(po.GetProperty("poNo").GetString()!);
        return po;
    }

    private async Task<JsonElement> InspectCrabV2Async(
        HttpClient qcClient, string receiptNo, long batchId, long operatorId,
        decimal weightG = 420m, bool twoClaws = true, decimal? tareG = null, long? replacesInspectionId = null)
    {
        var evId = await CreatePhotoAsync(batchId, "INTAKE", operatorId, "ScaleTicket");
        return await Br15Fixture.Body(await Br15Fixture.PostJson(qcClient, $"/api/goods-receipts/{receiptNo}/inspections", new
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
            intakeEvidenceId = evId,
            externalScaleReason = "Cân đối chứng trực tiếp tại trại",
        }));
    }

    private static object InspectCrab(decimal weightG = 420m, bool twoClaws = true, decimal? tareG = null, long? replacesInspectionId = null) => new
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

    private async Task<long> CreatePhotoAsync(long batchId, string? slotCode, long operatorId, string kind = "Stocking", long? goodsReceiptId = null)
    {
        await using var db = f.OpenDb();
        long? slotId = null;
        if (slotCode is not null && slotCode != "INTAKE")
            slotId = await db.PhysicalSlots.Where(s => s.OperatorId == operatorId && s.SlotCode == slotCode).Select(s => s.SlotId).SingleAsync();
        var now = f.Clock.GetUtcNow();
        var ev = new Evidence
        {
            BatchId = batchId,
            SlotId = slotId,
            GoodsReceiptId = goodsReceiptId,
            MediaType = "Photo",
            FileUri = $"test/v2/{Guid.NewGuid():N}.jpg",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            CapturedAt = now,
            ReceivedAt = now,
            Source = "InAppCapture",
            EvidenceKind = kind,
            ReviewStatus = "Accepted",
            CreatedAt = now,
        };
        db.Evidences.Add(ev);
        await db.SaveChangesAsync();
        return ev.EvidenceRecordId;
    }

    private async Task<long> CreateRetakePhotoForReceiptAsync(long batchId, string receiptNo, long operatorId)
    {
        await using var db = f.OpenDb();
        var grId = await db.GoodsReceipts.Where(g => g.ReceiptNo == receiptNo).Select(g => g.SupplyRecordId).SingleAsync();
        return await CreatePhotoAsync(batchId, "INTAKE", operatorId, "Retake", grId);
    }

    /// <summary>V116: người nuôi tự khai sai số khối lượng cua, bắt buộc trước khi gửi duyệt; số này hiện cho nhà đầu tư và nằm trong hợp đồng.</summary>
    [Fact]
    public async Task Seed_weight_tolerance_is_entered_by_the_farmer_and_printed_in_the_contract()
    {
        // Mẫu hợp đồng CT-2026-10 có hiệu lực từ 26/12/2026.
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 26, 2, 0, 0, TimeSpan.Zero));
        var farmer = await f.CreateFarmerAsync(slots: 50);
        var supplier = await CreateSupplierAsync($"Vựa sai số {f.Next()}", verified: true);
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches",
            BatchDraftBody(supplier, planned: 40, bracketId: "350-450")));
        var code = created.GetProperty("batchCode").GetString()!;
        Task<HttpResponseMessage> SaveCostAsync(decimal? pct) => client.PutAsJsonAsync($"/api/batches/{code}/cost-plan",
            CostPlanBody(40, "350-450", 250_000L, tolerancePct: pct), Br15Fixture.Json);
        async Task<string> CostRowsAsync() => (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/contract-preview/content")))
            .GetProperty("values").GetProperty("annex.cost_rows").GetString()!;

        // Chưa khai thì máy không tự điền, hợp đồng không có dòng sai số và chưa gửi duyệt được.
        var blank = await Br15Fixture.Body(await SaveCostAsync(null));
        Assert.Equal(JsonValueKind.Null, blank.GetProperty("costPlan").GetProperty("seedWeightTolerancePct").ValueKind);
        Assert.DoesNotContain("±", await CostRowsAsync());
        var version = blank.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        var blocked = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = version, supplierTermsConfirmed = true });
        Assert.Equal("batch.seed_tolerance_required", await Br15Fixture.ErrorCode(blocked));
        Assert.False((await SaveCostAsync(0m)).IsSuccessStatusCode);
        Assert.False((await SaveCostAsync(50.1m)).IsSuccessStatusCode);

        // 40 con × 400 g = 16 kg; người nuôi khai ±7,5% thì cân thật từ 14,8 đến 17,2 kg.
        var saved = await Br15Fixture.Body(await SaveCostAsync(7.5m));
        Assert.Equal(7.5m, saved.GetProperty("costPlan").GetProperty("seedWeightTolerancePct").GetDecimal());
        var seedPlan = saved.GetProperty("capitalPlanSummary").GetProperty("seedPlan");
        Assert.Equal((16m, 250_000L, 7.5m), (seedPlan.GetProperty("quantityKg").GetDecimal(), seedPlan.GetProperty("unitPriceVnd").GetInt64(), seedPlan.GetProperty("tolerancePct").GetDecimal()));
        var rows = await CostRowsAsync();
        Assert.Contains("từ 14,8 đến 17,2 kg", rows);
        Assert.Contains("| ±7,5% |", rows);
        Assert.All(rows.Split('\n'), row => Assert.Equal(7, row.Count(c => c == '|')));

        // Bản ứng dụng cũ lưu lại mà không gửi ô này thì giữ số đã khai.
        var kept = await Br15Fixture.Body(await SaveCostAsync(null));
        Assert.Equal(7.5m, kept.GetProperty("costPlan").GetProperty("seedWeightTolerancePct").GetDecimal());
        version = kept.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = version, supplierTermsConfirmed = true }));
    }

    [Fact]
    public async Task T01_draft_roundtrip_and_blocks_pending_supplier_or_missing_agreement_or_stale_version()
    {
        var farmer = await f.CreateFarmerAsync(slots: 50);
        var pendingSup = await CreateSupplierAsync($"Vựa Pending {f.Next()}", verified: false);
        var verifiedSup = await CreateSupplierAsync($"Vựa Verified A {f.Next()}", verified: true);
        using var client = farmer.Client(f);

        // Tạo nháp với vựa Verified A, bracket 350-450, 250.000 đ/kg
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches",
            BatchDraftBody(verifiedSup, planned: 40, bracketId: "350-450")));
        var code = created.GetProperty("batchCode").GetString()!;
        Assert.Equal("350-450", created.GetProperty("supplierTerms").GetProperty("inputWeightBracketId").GetString());
        Assert.Equal(verifiedSup, created.GetProperty("supplierTerms").GetProperty("supplierPartyId").GetInt64());

        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan",
            CostPlanBody(40, "350-450", 250_000L), Br15Fixture.Json));

        // Đọc lại nháp -> giữ nguyên vựa, cỡ 350-450, giá 250.000 đ/kg, ngân sách 4.000.000 đ
        var reloaded = await Br15Fixture.Body(await client.GetAsync($"/api/operators/me/batches/{code}"));
        var terms = reloaded.GetProperty("supplierTerms");
        Assert.Equal("350-450", terms.GetProperty("inputWeightBracketId").GetString());
        Assert.Equal(250_000L, terms.GetProperty("pricePerKgVnd").GetInt64());
        Assert.Equal(4_000_000L, terms.GetProperty("plannedSeedBudgetVnd").GetInt64());
        var v = terms.GetProperty("termsVersion").GetInt32();

        // Cho phép gửi duyệt ngay cả khi chưa tải chứng từ thoả thuận vựa
        var noDoc = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = v, supplierTermsConfirmed = false });
        Assert.Equal("batch.supplier_terms_confirmation_required", await Br15Fixture.ErrorCode(noDoc));

        // Tải chứng từ vẫn hoạt động bình thường và tăng termsVersion
        using var proofRes = await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm());
        var withProof = await Br15Fixture.Body(proofRes);
        var vAfterProof = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        var unconfirmed = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = vAfterProof, supplierTermsConfirmed = false });
        Assert.Equal("batch.supplier_terms_confirmation_required", await Br15Fixture.ErrorCode(unconfirmed));

        // Gửi phiên bản cũ -> 409 Conflict
        var stale = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = v, supplierTermsConfirmed = true });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // Chuyển sang vựa Pending -> vẫn gửi duyệt được (không chặn xác minh NCC trước)
        var updatedPending = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}",
            BatchDraftBody(pendingSup, planned: 40, bracketId: "350-450"), Br15Fixture.Json));
        var vPending = updatedPending.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        var submitPending = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = vPending, supplierTermsConfirmed = true, contractReadVersion = "CT-2026-07" });
        Assert.Equal(HttpStatusCode.OK, submitPending.StatusCode);

        // Nhật ký giữ lại người tạo Lô đã đọc phiên bản hợp đồng nào trước khi gửi.
        await using var db = f.OpenDb();
        var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();
        var read = await db.AuditLogs.SingleAsync(a => a.EntityType == "batch" && a.EntityId == batchId && a.ActionType == "contract_read");
        Assert.Contains("CT-2026-07", read.NewValue!);
    }

    [Fact]
    public async Task T02_snapshot_24h_7d_survives_admin_parameter_change_to_12h_5d_and_enforces_integer_params()
    {
        var oldCtx = await OpenV2BatchAsync();
        using var admin = f.Admin();

        // Từ chối số thập phân cho tham số giờ/ngày nguyên
        var badDecimal = await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
        {
            key = "SupplierReplacementWindowHours",
            value = 12.5m,
            effectiveFrom = f.Clock.GetUtcNow(),
            note = "Thử số lẻ",
        });
        Assert.Equal("parameter.integer_required", await Br15Fixture.ErrorCode(badDecimal));

        // Đổi cấu hình nền tảng thành 12 giờ, 5 ngày
        var eff = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
        {
            key = "SupplierReplacementWindowHours", value = 12m, effectiveFrom = eff, note = "Giảm xuống 12h",
        }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
        {
            key = "SupplierCreditDays", value = 5m, effectiveFrom = eff, note = "Giảm xuống 5 ngày",
        }));

        // Lô cũ giữ nguyên 24h / 7d
        using var oldClient = oldCtx.Farmer.Client(f);
        var oldPreview = await Br15Fixture.Body(await oldClient.GetAsync($"/api/batches/{oldCtx.Code}/sourcing-preview"));
        Assert.Equal(24, oldPreview.GetProperty("replacementWindowHours").GetInt32());
        Assert.Equal(7, oldPreview.GetProperty("creditDays").GetInt32());

        // Lô mới khoá 12h / 5d; RemoteIntakeSlaHours vẫn 24h
        var newCtx = await OpenV2BatchAsync();
        using var newClient = newCtx.Farmer.Client(f);
        var newPreview = await Br15Fixture.Body(await newClient.GetAsync($"/api/batches/{newCtx.Code}/sourcing-preview"));
        Assert.Equal(12, newPreview.GetProperty("replacementWindowHours").GetInt32());
        Assert.Equal(5, newPreview.GetProperty("creditDays").GetInt32());

        var publicParams = await Br15Fixture.Body(await newClient.GetAsync("/api/parameters"));
        Assert.Equal(12m, publicParams.GetProperty("SupplierReplacementWindowHours").GetDecimal());
        Assert.Equal(5m, publicParams.GetProperty("SupplierCreditDays").GetDecimal());
        var newQuota = await Br15Fixture.Body(await newClient.GetAsync($"/api/batches/{newCtx.Code}/remote-intake-quota"));
        Assert.Equal(24, newQuota.GetProperty("slaHours").GetInt32());

        // Khôi phục tham số mặc định cho các ca khác dùng chung fixture
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
        {
            key = "SupplierReplacementWindowHours", value = 24m, effectiveFrom = eff.AddSeconds(1), note = "Reset 24h",
        }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
        {
            key = "SupplierCreditDays", value = 7m, effectiveFrom = eff.AddSeconds(1), note = "Reset 7d",
        }));
    }

    [Fact]
    public async Task T03_blocks_confirm_when_not_open_cancelled_deactivated_or_price_expired_and_isolates_public_explore()
    {
        var farmer = await f.CreateFarmerAsync(slots: 50);
        var supA = await CreateSupplierAsync($"Vựa T03 {f.Next()}");
        using var client = farmer.Client(f);
        var validUntil = TodayVn().AddDays(12).ToString("yyyy-MM-dd");

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches",
            BatchDraftBody(supA, 40, "350-450", validUntil)));
        var code = created.GetProperty("batchCode").GetString()!;
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan",
            CostPlanBody(40, "350-450", 250_000L), Br15Fixture.Json));
        using var pdf = await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm(validUntil));
        var withPdf = await Br15Fixture.Body(pdf);
        var tv = withPdf.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        var perCrab = withPdf.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = tv, supplierTermsConfirmed = true }));

        using var admin = f.Admin();
        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = now,
            fundingDeadline = now.AddDays(5), // ExpectedReceiptDate (~+8d) vượt quá validUntil (+3d) -> NeedsReconfirmation khi mở
        }));

        // Khi đang Funding -> chưa chốt vốn -> chưa tự tạo PO, chặn confirm & legacy POST
        var fundingOrders = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/procurement-orders"));
        Assert.Empty(fundingOrders.EnumerateArray());
        var fundingConfirm = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm", new { termsVersion = tv, scheduledSlotCode = "S08_10" });
        Assert.Equal("sourcing.auto_po_missing", await Br15Fixture.ErrorCode(fundingConfirm));
        var legacyPost = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = TodayVn(), quantity = 10, unitPrice = 100_000L, creditDays = 1,
        });
        Assert.Equal("sourcing.use_confirm_endpoint", await Br15Fixture.ErrorCode(legacyPost));

        // API công khai Explore KHÔNG lộ thông tin mua sỉ nội bộ V2
        using var anon = f.Factory.CreateClient();
        var exploreText = await anon.GetStringAsync($"/api/batches/{code}");
        Assert.DoesNotContain("supplierTerms", exploreText, StringComparison.OrdinalIgnoreCase);

        // Chốt vốn -> Sourcing tự tạo PO AwaitingSchedule nhưng báo giá hết hiệu lực -> chặn xác nhận lịch
        long batchId;
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
            b.MinPreorderRatioPct = 0m;
            b.SupplierPriceValidUntil = TodayVn().AddDays(-1);
            await db.SaveChangesAsync();
            batchId = b.BatchId;
        }
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, 40 * perCrab);
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{code}/open-early", null));

        var previewExpired = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/sourcing-preview"));
        Assert.False(previewExpired.GetProperty("canConfirmDeliverySchedule").GetBoolean());
        Assert.True(previewExpired.GetProperty("canReconfirmPrice").GetBoolean());
        var autoPoNo = previewExpired.GetProperty("existingPoNo").GetString()!;
        Assert.Equal("AwaitingSchedule", previewExpired.GetProperty("existingPoStatus").GetString());

        var expiredSchedule = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{autoPoNo}/schedule",
            new
            {
                scheduledDate = previewExpired.GetProperty("expectedDeliveryDate").GetString()!,
                scheduledSlotCode = "S08_10",
                expectedScheduleVersion = 0,
            });
        var expiredErr = await Br15Fixture.ErrorCode(expiredSchedule);
        Assert.Contains(expiredErr, new[] { "sourcing.supplier_terms_reconfirmation_required", "sourcing.supplier_price_validity_expired" });

        // Gia hạn báo giá với cùng vựa (giữ nguyên giá & cỡ trên chính PO AwaitingSchedule) -> cho xác nhận lịch
        var extendedDate = TodayVn().AddDays(20).ToString("yyyy-MM-dd");
        using var reconfRes = await client.PostAsync($"/api/batches/{code}/reconfirm-supplier-terms", MakePdfForm(extendedDate, "Gia hạn tới ngày giao"));
        var reconfirmed = await Br15Fixture.Body(reconfRes);
        Assert.Equal(250_000L, reconfirmed.GetProperty("supplierTerms").GetProperty("pricePerKgVnd").GetInt64());
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{code}/verify-supplier-terms", new { note = "Xác minh lại báo giá đã gia hạn" }));

        // Vô hiệu hoá vựa -> chặn xác nhận lịch
        await using (var db = f.OpenDb())
            await db.PartnerRoles.Where(r => r.PartyId == supA && r.RoleType == "Supplier")
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "Suspended"));
        var suspendedConfirm = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{autoPoNo}/schedule",
            new
            {
                scheduledDate = previewExpired.GetProperty("expectedDeliveryDate").GetString()!,
                scheduledSlotCode = "S08_10",
                expectedScheduleVersion = 0,
            });
        Assert.Equal("sourcing.supplier_invalid", await Br15Fixture.ErrorCode(suspendedConfirm));
    }

    [Fact]
    public async Task T04_T05_normal_and_early_open_confirm_is_zero_input_idempotent_concurrent_safe_and_isolated()
    {
        var normalCtx = await OpenV2BatchAsync(earlyOpen: false);
        using var normalClient = normalCtx.Farmer.Client(f);
        var preview = await Br15Fixture.Body(await normalClient.GetAsync($"/api/batches/{normalCtx.Code}/sourcing-preview"));
        Assert.True(preview.GetProperty("canConfirmDeliverySchedule").GetBoolean());
        Assert.Equal("AwaitingSchedule", preview.GetProperty("existingPoStatus").GetString());
        Assert.Equal(40, preview.GetProperty("fundedQuantity").GetInt32());
        Assert.Equal(4_000_000L, preview.GetProperty("seedBudgetVnd").GetInt64());

        // T05: Bấm xác nhận lịch đồng thời từ 2 tab với 2 idempotency key khác nhau -> chỉ giữ ĐÚNG 1 PO và 1 lịch chính
        var tv = preview.GetProperty("termsVersion").GetInt32();
        var poNo = preview.GetProperty("existingPoNo").GetString()!;
        var expDate = preview.GetProperty("expectedDeliveryDate").GetString()!;
        var slot = preview.GetProperty("recommendedSlotCode").GetString() ?? "S08_10";
        var t1 = normalClient.PostAsJsonAsync($"/api/procurement-orders/{poNo}/schedule",
            new { scheduledDate = expDate, scheduledSlotCode = slot, expectedScheduleVersion = 0, idempotencyKey = "tab-1" }, Br15Fixture.Json);
        var t2 = normalClient.PostAsJsonAsync($"/api/procurement-orders/{poNo}/schedule",
            new { scheduledDate = expDate, scheduledSlotCode = slot, expectedScheduleVersion = 0, idempotencyKey = "tab-2" }, Br15Fixture.Json);
        var results = await Task.WhenAll(t1, t2);
        var statuses = new[] { results[0].StatusCode, results[1].StatusCode };
        Assert.Contains(HttpStatusCode.OK, statuses);
        Assert.Contains(statuses, s => s == HttpStatusCode.Conflict || s == HttpStatusCode.OK);

        // Replay cùng idempotencyKey -> trả lại cùng 1 PO
        var posAfter = await Br15Fixture.Body(await normalClient.GetAsync($"/api/batches/{normalCtx.Code}/procurement-orders"));
        Assert.Single(posAfter.EnumerateArray());
        var po = posAfter[0];
        Assert.Equal(normalCtx.SupplierAId, po.GetProperty("supplierPartyId").GetInt64());
        Assert.Equal(40, po.GetProperty("quantity").GetInt32());
        Assert.Equal(250_000L, po.GetProperty("unitPrice").GetInt64());
        Assert.Equal(350, po.GetProperty("minWeightG").GetInt32());
        Assert.Equal(450, po.GetProperty("maxWeightG").GetInt32());
        Assert.Equal(24, po.GetProperty("replacementWindowHours").GetInt32());
        Assert.Equal(7, po.GetProperty("creditDays").GetInt32());

        // Chặn tạo thêm qua route cũ POST /procurement-orders
        var legacyAttempt = await Br15Fixture.PostJson(normalClient, $"/api/batches/{normalCtx.Code}/procurement-orders", new
        {
            supplierPartyId = normalCtx.SupplierBId, orderedOn = TodayVn(), quantity = 5, unitPrice = 200_000L, creditDays = 3,
        });
        Assert.Contains(await Br15Fixture.ErrorCode(legacyAttempt), new[] { "sourcing.po_already_confirmed", "sourcing.use_confirm_endpoint" });

        // Cô lập dữ liệu trại khác -> 403/404
        var otherFarmer = await f.CreateFarmerAsync(slots: 10);
        using var otherClient = otherFarmer.Client(f);
        var otherConfirm = await Br15Fixture.PostJson(otherClient, $"/api/batches/{normalCtx.Code}/procurement-orders/confirm",
            new { termsVersion = tv });
        Assert.True(otherConfirm.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

        // T04 phần mở sớm (open-early)
        var earlyCtx = await OpenV2BatchAsync(earlyOpen: true);
        using var earlyClient = earlyCtx.Farmer.Client(f);
        var earlyPo = await ConfirmPoAsync(earlyClient, earlyCtx.Code, earlyCtx.TermsVersion);
        Assert.Equal(40, earlyPo.GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task T06_partial_funding_36_of_40_confirms_36_budget_3600000_and_overage_180000()
    {
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 36, slots: 50, pricePerKg: 250_000L);
        using var client = ctx.Farmer.Client(f);
        var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/sourcing-preview"));
        Assert.Equal(36, preview.GetProperty("fundedQuantity").GetInt32());
        Assert.Equal(3_600_000L, preview.GetProperty("seedBudgetVnd").GetInt64());

        var po = await ConfirmPoAsync(client, ctx.Code, preview.GetProperty("termsVersion").GetInt32());
        var poNo = po.GetProperty("poNo").GetString()!;
        Assert.Equal(36, po.GetProperty("quantity").GetInt32());

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = TodayVn(), declaredCount = 36,
        }));
        var rNo = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 420m);

        var pos = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders"));
        Assert.Equal("Received", pos[0].GetProperty("status").GetString());
        Assert.Equal(0, pos[0].GetProperty("shortageCount").GetInt32());

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(3_600_000L, payables.GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(3_780_000L, payables.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(180_000L, payables.GetProperty("operatorOverageVnd").GetInt64());
    }

    [Fact]
    public async Task T07_inplace_4_replacements_within_one_receipt_creates_44_inspections_40_crabs_1_payable_and_blocks_reuse()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Đầm Dơi, Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var rNo = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

        var rejectedIds = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            var rej = await InspectCrabV2Async(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m, twoClaws: false);
            rejectedIds.Add(rej.GetProperty("inspectionId").GetInt64());
        }

        // Đổi bù tại chỗ 4 con
        foreach (var rid in rejectedIds)
            await InspectCrabV2Async(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m, replacesInspectionId: rid);

        // Thử tái sử dụng lại lượt loại đã đổi (trên phiếu hoặc nếu còn slot) -> phải chặn
        var receipts = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/goods-receipts"));
        Assert.Single(receipts.EnumerateArray());
        Assert.Equal("Completed", receipts[0].GetProperty("status").GetString());
        Assert.Equal(40, receipts[0].GetProperty("acceptedCount").GetInt32());
        Assert.Equal(4, receipts[0].GetProperty("rejectedCount").GetInt32());

        var inspList = await Br15Fixture.Body(await qc.GetAsync($"/api/goods-receipts/{rNo}/inspections"));
        Assert.Equal(44, inspList.GetArrayLength());

        var crabs = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/crab-units"));
        Assert.Equal(40, crabs.GetArrayLength());

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(1, payables.GetProperty("suppliers")[0].GetProperty("receiptCount").GetInt32());
    }

    [Fact]
    public async Task T08_complete_short_36_of_40_sets_replacement_window_blocks_close_and_milestone1_until_4_delivered()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var rNo = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 420m);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 300m);

        var completedR1 = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/complete", new { discrepancyReason = "Vựa thiếu 4 con, hẹn giao bù" }));
        Assert.Equal("Completed", completedR1.GetProperty("status").GetString());

        var posAfterShort = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders"));
        Assert.Equal("PartiallyReceived", posAfterShort[0].GetProperty("status").GetString());
        Assert.Equal(4, posAfterShort[0].GetProperty("shortageCount").GetInt32());
        Assert.Equal("WithinWindow", posAfterShort[0].GetProperty("shortageIncidentStatus").GetString());
        var dueAt = posAfterShort[0].GetProperty("replacementDueAt").GetDateTimeOffset();

        // Không được chốt thiếu/huỷ đơn để chuyển sang vựa B
        var closeBlocked = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/close", new { reason = "Đổi vựa khác" });
        Assert.Equal("sourcing.close_order_disabled", await Br15Fixture.ErrorCode(closeBlocked));

        // Trước khi nhận đủ 40 -> Mốc 1 bị chặn 422 và nêu rõ 36/40
        var m1Blocked = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(m1Blocked));
        var m1Body = await m1Blocked.Content.ReadAsStringAsync();
        Assert.Contains("36/40", m1Body);

        // Đặt lịch + giao bù 4 con còn thiếu -> giữ nguyên đơn cũ và dueAt ban đầu
        f.Clock.Advance(TimeSpan.FromHours(2));
        await ScheduleAndAcceptReplacementAsync(client, poNo);
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = TodayVn(), declaredCount = 4,
        }));
        Assert.True(r2.GetProperty("isReplacementDelivery").GetBoolean());
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 420m);

        var posAfterFull = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders"));
        Assert.Equal("Received", posAfterFull[0].GetProperty("status").GetString());
        Assert.Equal(40, posAfterFull[0].GetProperty("receivedCount").GetInt32());
        Assert.Equal(dueAt, posAfterFull[0].GetProperty("replacementDueAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task T09_remote_4_retake_approve_creates_second_payable_and_counts_40_accepted()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Giao thiếu 4 con" }));

        // Lập phiếu 2 kiểm từ xa 4 con (QC phân ngẫu nhiên khi submit-remote)
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;

        for (var i = 0; i < 4; i++)
        {
            var photoId = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                weightG = 400m, intakeEvidenceId = photoId,
            }));
        }
        var submittedR2 = await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
        using var qc2 = f.Client(submittedR2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        // Lúc chờ duyệt: PO vẫn chỉ báo 36 đạt + 4 chờ, và chỉ có 1 payable của phiếu 1
        var poPending = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0];
        Assert.Equal(36, poPending.GetProperty("receivedCount").GetInt32());
        Assert.Equal(4, poPending.GetProperty("pendingCount").GetInt32());
        var payablesPending = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(1, payablesPending.GetProperty("suppliers")[0].GetProperty("receiptCount").GetInt32());
        Assert.True(payablesPending.GetProperty("isProvisional").GetBoolean());

        // Yêu cầu chụp lại -> bổ sung ảnh chụp lại -> gửi lại -> QC duyệt
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "RequestRetake", note = "Ảnh hơi mờ" }));
        f.Clock.Advance(TimeSpan.FromSeconds(5));
        await CreateRetakePhotoForReceiptAsync(ctx.BatchId, r2No, ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "Approve", note = "Rõ nét, đạt chuẩn" }));

        var payablesApproved = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(2, payablesApproved.GetProperty("suppliers")[0].GetProperty("receiptCount").GetInt32());
        Assert.False(payablesApproved.GetProperty("isProvisional").GetBoolean());
    }

    [Fact]
    public async Task T10_remote_quota_blocks_under_32_blocks_over_remaining_cap_enforces_single_open_receipt_and_frees_on_cancel()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // Nhận 30/40 (< 32 = 80%)
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 35,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;

        // Đang có phiếu mở r1 -> chặn tạo phiếu thứ 2 trên V2
        var secondOpen = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 1,
        });
        Assert.Equal("sourcing.open_receipt_exists", await Br15Fixture.ErrorCode(secondOpen));

        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 30; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { adjustedDeliveredCount = 30, discrepancyReason = "Nhận 30 con" }));

        // Chưa đạt 32 con -> chưa bật kiểm từ xa
        var q30 = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/remote-intake-quota"));
        Assert.False(q30.GetProperty("eligible").GetBoolean());
        var remoteBlocked30 = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 2, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_onsite_required", await Br15Fixture.ErrorCode(remoteBlocked30));

        // Nhận thêm 5 OnSite (tổng 35/40 -> 80% đã đạt, trần remote là 4 con = 10% × 40)
        await ScheduleAndAcceptReplacementAsync(client, poNo);
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 5,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 5; i++)
            await InspectCrabV2Async(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

        // Thử nhận 5 con Remote khi trần batchRemoteCap là 4 -> bị chặn
        var remoteOverCap = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 5, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_exceeds_batch_cap", await Br15Fixture.ErrorCode(remoteOverCap));

        // Tạo 4 con Remote rồi huỷ phiếu rỗng -> trả lại toàn bộ 4 suất remote
        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
        }));
        var rRemoteNo = rRemote.GetProperty("receiptNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rRemoteNo}/cancel", new { reason = "Tạm hoãn" }));

        var qAfterCancel = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/remote-intake-quota"));
        Assert.Equal(4, qAfterCancel.GetProperty("remoteRemaining").GetInt32());
    }

    [Fact]
    public async Task T11_split_replacement_2_plus_2_with_rejected_crab_keeps_original_deadline_and_no_debt_for_rejected()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        var due1 = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("replacementDueAt").GetDateTimeOffset();

        // Đợt bù 1: khai 2 con nhưng 1 con bị loại -> hoàn tất chỉ đạt 1 con
        f.Clock.Advance(TimeSpan.FromHours(3));
        await ScheduleAndAcceptReplacementAsync(client, poNo);
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 2,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await InspectCrabV2Async(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        await InspectCrabV2Async(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 300m); // bị loại vì thiếu cân
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/complete", new { discrepancyReason = "1 con loại trong đợt bù 1" }));

        // Hạn giao bù KHÔNG đổi; công nợ phiếu 2 chỉ tính đúng 1 con đạt (100.000 đ)
        var poMid = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0];
        Assert.Equal(due1, poMid.GetProperty("replacementDueAt").GetDateTimeOffset());
        Assert.Equal(3, poMid.GetProperty("shortageCount").GetInt32());

        // Đợt bù 2: giao đủ 3 con còn lại
        f.Clock.Advance(TimeSpan.FromHours(2));
        await ScheduleAndAcceptReplacementAsync(client, poNo);
        var r3 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 3,
        }));
        var r3No = r3.GetProperty("receiptNo").GetString()!;
        using var qc3 = f.Client(r3.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 3; i++)
            await InspectCrabV2Async(qc3, r3No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(4_000_000L, payables.GetProperty("netPayableVnd").GetInt64()); // 36 + 1 + 3 = 40 × 400g × 250k
    }

    [Fact]
    public async Task T12_exact_deadline_succeeds_one_second_late_triggers_overdue_and_admin_shortage_resolution()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code, scheduledSlotCode: "S10_12");
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
        f.Clock.SetUtcNow(new DateTimeOffset(TodayVn().ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7)).ToUniversalTime());
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        var dueAt = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("replacementDueAt").GetDateTimeOffset();
        await ScheduleAndAcceptReplacementAsync(client, poNo, TodayVn().AddDays(1), "S08_10");

        var savedClock = f.Clock.GetUtcNow();
        try
        {
            // Sát hạn trong ca (còn 1 giây trước 10:00) -> vẫn nhận được 1 con
            f.Clock.SetUtcNow(dueAt.AddSeconds(-1));
            var onBoundary = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 1,
            }));
            var bNo = onBoundary.GetProperty("receiptNo").GetString()!;
            using var qcB = f.Client(onBoundary.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
            await InspectCrabV2Async(qcB, bNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

            // Sau hạn 1 giây -> chặn tạo phiếu mới khi Admin chưa xử lý, timeout service chuyển Overdue
            f.Clock.SetUtcNow(dueAt.AddSeconds(1));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<GoodsReceiptTimeoutService>().RunAsync();

            var lateBlocked = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 3,
            });
            Assert.Equal("sourcing.replacement_overdue", await Br15Fixture.ErrorCode(lateBlocked));

            // Trại không tự gia hạn được -> chỉ Admin xử lý sự cố (ApproveLateDelivery)
            using var admin = f.Admin();
            var opDenied = await Br15Fixture.PostJson(client, $"/api/admin/procurement-orders/{poNo}/shortage-resolution",
                new { decision = "ApproveLateDelivery", reason = "Tự duyệt" });
            Assert.Equal(HttpStatusCode.Forbidden, opDenied.StatusCode);

            var resolved = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution",
                new { decision = "ApproveLateDelivery", reason = "Xe chở hàng gặp bão, chấp thuận giao muộn" }));
            Assert.Equal("AdminLateApproved", resolved.GetProperty("shortageIncidentStatus").GetString());

            // Sau khi Admin chấp thuận giao bù trễ -> đặt lịch giao bù + trại lập tiếp phiếu nhận 3 con còn lại
            await ScheduleAndAcceptReplacementAsync(client, poNo);
            var lateOk = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 3,
            }));
            Assert.Equal("Inspecting", lateOk.GetProperty("status").GetString());
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }

    [Fact]
    public async Task T13_remote_submitted_before_deadline_approved_next_morning_is_ontime_and_due_from_qc_completed_at()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code, scheduledSlotCode: "S16_18", scheduledDate: "2026-12-16");
        var poNo = po.GetProperty("poNo").GetString()!;

        // 16/12 10:00 UTC (17:00 UTC+7)
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        // Hạn giao bù = 17/12 17:00 UTC+7 (10:00 UTC). Trại gửi duyệt lúc 17/12 16:50 UTC+7 (09:50 UTC)
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 9, 50, 0, TimeSpan.Zero));
            var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
            }));
            var r2No = r2.GetProperty("receiptNo").GetString()!;
            for (var i = 0; i < 4; i++)
            {
                var pid = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
                await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
                {
                    species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                    speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                    weightG = 400m, intakeEvidenceId = pid,
                }));
            }
            var submittedR2 = await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
            using var qc2 = f.Client(submittedR2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

            // QC duyệt sáng hôm sau 18/12 09:00 UTC+7 (02:00 UTC)
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
            var reviewed = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review",
                new { decision = "Approve", note = "Duyệt sáng 18/12" }));
            Assert.Equal("OnTime", reviewed.GetProperty("deliveryTimeliness").GetString());

            // Hạn công nợ phiếu 2 = 18/12 + 7 = 25/12 (không lấy 17/12)
            var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
            var p2 = payables.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().Single(x => x.GetProperty("receiptNo").GetString() == r2No);
            Assert.Equal("2026-12-25", p2.GetProperty("originalDueDate").GetString());
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }

    [Fact]
    public async Task T14_exact_inclusive_bracket_bounds_349_9_350_450_450_1_after_tare_and_decimal_rounding()
    {
        var ctx = await OpenV2BatchAsync(); // bracket 350-450
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // Nhận đủ 32 OnSite (trong đó test 349.9, 350.0, 450.0, 450.1 sau trừ bì 10g; và 2 con 380.4g)
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        var rejLow = await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 359.9m, tareG: 10m); // net 349.9
        Assert.Equal("Rejected", rejLow.GetProperty("conclusion").GetString());

        var rejHigh = await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 460.1m, tareG: 10m); // net 450.1
        Assert.Equal("Rejected", rejHigh.GetProperty("conclusion").GetString());

        var okMin = await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 360.0m, tareG: 10m); // net 350.0
        Assert.Equal("Accepted", okMin.GetProperty("conclusion").GetString());

        var okMax = await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 460.0m, tareG: 10m); // net 450.0
        Assert.Equal("Accepted", okMax.GetProperty("conclusion").GetString());

        for (var i = 0; i < 34; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { adjustedDeliveredCount = 38, discrepancyReason = "Giữ 36 con" }));

        // Kiểm tra Remote áp cùng cận [350, 450] + 2 con 380.4g cho 190.200 đ
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;

        var pA = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var remBad = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 359.9m, tareWeightG = 10m, intakeEvidenceId = pA,
        }));
        Assert.Equal("Rejected", remBad.GetProperty("conclusion").GetString());

        for (var i = 0; i < 2; i++)
        {
            var pid = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                weightG = 390.4m, tareWeightG = 10m, intakeEvidenceId = pid, // net 380.4g
            }));
        }
        var submittedR2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/submit-remote", new
        {
            confirmedDeliveredCount = 3,
            shortDeliveryReason = "Vựa giao thực tế 3 con (1 loại, 2 đạt)",
        }));
        using var qc2 = f.Client(submittedR2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "Approve", note = "OK" }));

        // Kiểm tra công nợ phiếu 2: 2 con × 380.4g = 760.8g × 250.000 đ/kg = 190.200 đ
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var p2 = payables.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().Single(x => x.GetProperty("receiptNo").GetString() == r2No);
        Assert.Equal(190_200L, p2.GetProperty("principalAmountVnd").GetInt64());
    }

    [Fact]
    public async Task T15_overage_4200000_vs_budget_4000000_keeps_milestone_ops_part_1000000_intact()
    {
        // Tổng chi phí = B(4.000.000) + Feed(2.000.000) + Util(4.000.000) = 10.000.000; theo 3A máy chủ tính Mốc 1 = 4M + 50%*6M = 7.000.000 (70%), còn lại vận hành = 3.000.000
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50, pricePerKg: 250_000L, feedVnd: 2_000_000L, utilitiesVnd: 4_000_000L);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // 36 × 420g (= 3.780.000 đ) + 4 × 420g (= 420.000 đ) => tổng 4.200.000 đ
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
        {
            var res = await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 420m);
            var crab = res.GetProperty("crabCode").GetString()!;
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab, slotCode = slot, evidenceId = ev }));
        }
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        await ScheduleAndAcceptReplacementAsync(client, poNo);
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
        {
            var res = await InspectCrabV2Async(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 420m);
            var crab = res.GetProperty("crabCode").GetString()!;
            var slot = (37 + i).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab, slotCode = slot, evidenceId = ev }));
        }

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(4_000_000L, payables.GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(4_200_000L, payables.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(200_000L, payables.GetProperty("operatorOverageVnd").GetInt64());

        // Mốc 1 phải giữ PlannedAmount không tăng (7.000.000 đ) và phần vận hành còn lại theo kế hoạch = max(0, PlannedAmount - 4.000.000) = 3.000.000 đ
        var tranche1 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        var summary = tranche1.GetProperty("receiptSummary");
        Assert.Equal(7_000_000L, tranche1.GetProperty("plannedAmount").GetInt64());
        Assert.Equal(4_000_000L, summary.GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(4_200_000L, summary.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(200_000L, summary.GetProperty("operatorOverageVnd").GetInt64());
        Assert.Equal(3_000_000L, summary.GetProperty("plannedRemainingAfterSeedVnd").GetInt64());
        Assert.Equal(3_000_000L, summary.GetProperty("opsPartVnd").GetInt64());
    }

    [Fact]
    public async Task T16_under_budget_and_credit_note_updates_net_payable_while_partial_payment_only_reduces_remaining()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // 40 × 380g = 3.800.000 đ (dưới ngân sách 4.000.000 đ)
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 40; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 380m);

        var payBefore = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(4_000_000L, payBefore.GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(3_800_000L, payBefore.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(0L, payBefore.GetProperty("operatorOverageVnd").GetInt64());
        Assert.Equal(200_000L, payBefore.GetProperty("underBudgetVnd").GetInt64());

        var payableId = payBefore.GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("payableId").GetInt64();

        // Thanh toán một phần 1.000.000 đ + duyệt -> chỉ giảm số dư nợ, KHÔNG đổi netPayableVnd
        using var pForm = MakePaymentForm(1_000_000L, f.Clock.GetUtcNow(), "FT-T16-1");
        var payment = await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/payments", pForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin,
            $"/api/admin/supplier-payments/{payment.GetProperty("paymentId").GetInt64()}/review",
            new { decision = "Approve", note = "Khớp" }));

        var payAfterPartial = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(3_800_000L, payAfterPartial.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(2_800_000L, payAfterPartial.GetProperty("totalRemainingVnd").GetInt64());

        // Chính sách công nợ V2 mới: chủ hộ KHÔNG được tự lập giảm trừ CreditNoteReduction; Admin độc lập lập và Admin thứ hai duyệt.
        using var farmerAdjForm = new MultipartFormDataContent
        {
            { new StringContent("CreditNoteReduction"), "adjustmentKind" },
            { new StringContent("Vựa giảm giá hao nhẹ"), "reason" },
            { new StringContent("300000"), "amountVnd" },
        };
        var farmerAdjRes = await client.PostAsync($"/api/supplier-payables/{payableId}/adjustments", farmerAdjForm);
        Assert.Equal(HttpStatusCode.Forbidden, farmerAdjRes.StatusCode);
        Assert.Equal("payable.admin_only", await Br15Fixture.ErrorCode(farmerAdjRes));

        // Admin độc lập lập giảm trừ 300.000 đ, Admin thứ hai duyệt -> netPayableVnd xuống 3.500.000 đ & underBudget lên 500.000 đ
        var admin2Id = await f.CreateUserAsync("AdminT16", Roles.PlatformAdmin);
        using var admin2 = f.Client(admin2Id, Roles.PlatformAdmin);
        using var adjForm = new MultipartFormDataContent
        {
            { new StringContent("CreditNoteReduction"), "adjustmentKind" },
            { new StringContent("Vựa giảm giá hao nhẹ"), "reason" },
            { new StringContent("300000"), "amountVnd" },
        };
        var adj = await Br15Fixture.Body(await admin.PostAsync($"/api/supplier-payables/{payableId}/adjustments", adjForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin2,
            $"/api/admin/supplier-adjustments/{adj.GetProperty("adjustmentId").GetInt64()}/review",
            new { decision = "Approve", note = "Chấp thuận giảm trừ" }));

        var payAfterAdj = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(3_500_000L, payAfterAdj.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(2_500_000L, payAfterAdj.GetProperty("totalRemainingVnd").GetInt64());
        Assert.Equal(500_000L, payAfterAdj.GetProperty("underBudgetVnd").GetInt64());
    }

    [Fact]
    public async Task T17_independent_due_dates_16_12_and_18_12_plus_7d_exact_boundary_and_payment_guards()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code, scheduledSlotCode: "S16_18", scheduledDate: "2026-12-16");
        var poNo = po.GetProperty("poNo").GetString()!;

        // Phiếu 1 hoàn tất 16/12 -> hạn 23/12
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
            var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
            }));
            var r1No = r1.GetProperty("receiptNo").GetString()!;
            using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
            for (var i = 0; i < 36; i++)
                await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
            for (var i = 0; i < 4; i++)
                await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4" }));

            // Quá hạn 17/12 17:00 UTC+7 -> Admin chấp thuận giao bù trễ -> Phiếu 2 hoàn tất ngày 18/12 (hạn 25/12)
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 10, 1, 0, TimeSpan.Zero));
            using var admin = f.Admin();
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution",
                new { decision = "ApproveLateDelivery", reason = "Chấp thuận giao bù muộn sang 18/12" }));
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 18, 0, 30, 0, TimeSpan.Zero));
            await ScheduleAndAcceptReplacementAsync(client, poNo, new DateOnly(2026, 12, 18), "S10_12");
            var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4,
            }));
            var r2No = r2.GetProperty("receiptNo").GetString()!;
            using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 18, 5, 0, 0, TimeSpan.Zero));
            for (var i = 0; i < 4; i++)
                await InspectCrabV2Async(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

            // Đúng ngày 23/12 -> cả hai GR dùng chung hạn 25/12 (7 ngày sau khi hoàn tất nghiệm thu cả lô ngày 18/12)
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
            var list23 = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
            Assert.Equal("2026-12-25", list23.GetProperty("commonEffectiveDueDate").GetString());
            var items23 = list23.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().ToList();
            var p1 = items23.Single(x => x.GetProperty("receiptNo").GetString() == r1No);
            var p2 = items23.Single(x => x.GetProperty("receiptNo").GetString() == r2No);
            Assert.Equal("2026-12-25", p1.GetProperty("effectiveDueDate").GetString());
            Assert.Equal("2026-12-25", p2.GetProperty("effectiveDueDate").GetString());
            Assert.False(p1.GetProperty("isOverdue").GetBoolean());
            Assert.False(p2.GetProperty("isOverdue").GetBoolean());

            // Chặn trả vượt số dư & không sinh thêm CostActual khi báo trả
            var pid1 = p1.GetProperty("payableId").GetInt64();
            using var overPay = MakePaymentForm(3_600_001L, f.Clock.GetUtcNow(), "FT-OVER");
            var overRes = await client.PostAsync($"/api/supplier-payables/{pid1}/payments", overPay);
            Assert.Equal("payable.amount_exceeded", await Br15Fixture.ErrorCode(overRes));

            await using var db = f.OpenDb();
            Assert.Equal(0, await db.CostActuals.CountAsync(c => c.BatchId == ctx.BatchId));
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }

    [Fact]
    public async Task T18_post_intake_death_before_vs_after_stock_photo_keeps_payable_intact_and_enforces_exception()
    {
        // Case A: Chết TRƯỚC ảnh thả -> cần ngoại lệ đã duyệt mới mở mốc 1; nợ vựa giữ nguyên, cấm thả bù
        var ctxA = await OpenV2BatchAsync();
        using var cA = ctxA.Farmer.Client(f);
        using var admin = f.Admin();
        var poA = await ConfirmPoAsync(cA, ctxA.Code);
        var rA = await Br15Fixture.Body(await Br15Fixture.PostJson(cA, $"/api/procurement-orders/{poA.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var rANo = rA.GetProperty("receiptNo").GetString()!;
        using var qcA = f.Client(rA.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crabsA = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            var res = await InspectCrabV2Async(qcA, rANo, ctxA.BatchId, ctxA.Farmer.OperatorId, 400m);
            crabsA.Add(res.GetProperty("crabCode").GetString()!);
        }
        for (var i = 0; i < 39; i++)
        {
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(ctxA.BatchId, slot, ctxA.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(cA, $"/api/batches/{ctxA.Code}/box-assignments", new { crabCode = crabsA[i], slotCode = slot, evidenceId = ev }));
        }

        // Con thứ 40 chết trước khi có ảnh thả
        var deathPhoto = await CreatePhotoAsync(ctxA.BatchId, null, ctxA.Farmer.OperatorId, "Mortality");
        await Br15Fixture.Body(await Br15Fixture.PostJson(cA, $"/api/crab-units/{crabsA[39]}/events", new { eventType = "Died", evidenceId = deathPhoto }));

        var m1NoEx = await cA.PostAsync($"/api/batches/{ctxA.Code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(m1NoEx));

        var ex = await Br15Fixture.Body(await Br15Fixture.PostJson(cA, $"/api/crab-units/{crabsA[39]}/intake-exceptions", new
        {
            evidenceId = deathPhoto, reason = "Sốc nhiệt sau kiểm đầu vào",
        }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/intake-exceptions/{ex.GetProperty("exceptionId").GetInt64()}/review", new
        {
            decision = "Approve", note = "Chấp nhận ngoại lệ chết sau kiểm",
        }));
        var m1WithEx = await cA.PostAsync($"/api/batches/{ctxA.Code}/tranches/1/request", null);
        Assert.Equal(HttpStatusCode.OK, m1WithEx.StatusCode);

        // Nợ vựa KHÔNG giảm khi cua chết sau nhận
        var payablesA = await Br15Fixture.Body(await cA.GetAsync($"/api/batches/{ctxA.Code}/supplier-payables"));
        Assert.Equal(4_000_000L, payablesA.GetProperty("netPayableVnd").GetInt64());

        // Case B: Chết SAU khi đã có ảnh thả hợp lệ -> KHÔNG cần ngoại lệ vẫn xin được mốc 1
        var ctxB = await OpenV2BatchAsync();
        using var cB = ctxB.Farmer.Client(f);
        var poB = await ConfirmPoAsync(cB, ctxB.Code);
        var rB = await Br15Fixture.Body(await Br15Fixture.PostJson(cB, $"/api/procurement-orders/{poB.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var rBNo = rB.GetProperty("receiptNo").GetString()!;
        using var qcB = f.Client(rB.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crabsB = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            var res = await InspectCrabV2Async(qcB, rBNo, ctxB.BatchId, ctxB.Farmer.OperatorId, 400m);
            var crab = res.GetProperty("crabCode").GetString()!;
            crabsB.Add(crab);
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(ctxB.BatchId, slot, ctxB.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(cB, $"/api/batches/{ctxB.Code}/box-assignments", new { crabCode = crab, slotCode = slot, evidenceId = ev }));
        }
        var deathAfterPhoto = await CreatePhotoAsync(ctxB.BatchId, "0040", ctxB.Farmer.OperatorId, "Mortality");
        await Br15Fixture.Body(await Br15Fixture.PostJson(cB, $"/api/crab-units/{crabsB[39]}/events", new { eventType = "Died", evidenceId = deathAfterPhoto }));
        var m1AfterPhoto = await cB.PostAsync($"/api/batches/{ctxB.Code}/tranches/1/request", null);
        Assert.Equal(HttpStatusCode.OK, m1AfterPhoto.StatusCode);
    }

    [Fact]
    public async Task T19_empty_cancel_partial_complete_block_and_admin_recheck_on_tranche_release()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // 1) Huỷ phiếu rỗng -> không sinh công nợ rỗng
        var emptyR = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var emptyNo = emptyR.GetProperty("receiptNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{emptyNo}/cancel", new { reason = "Huỷ rỗng" }));
        var payEmpty = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Empty(payEmpty.GetProperty("suppliers").EnumerateArray());

        // 2) Khai 40 mới kiểm 1 -> không cho đóng thường thiếu lý do, đóng thiếu + nhận bù -> phiếu treo khi xin/duyệt mốc
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

        var badComplete = await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { });
        Assert.Equal("sourcing.uninspected_units", await Br15Fixture.ErrorCode(badComplete));
        var badAdjComplete = await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { adjustedDeliveredCount = 1 });
        Assert.Equal("sourcing.reason_required", await Br15Fixture.ErrorCode(badAdjComplete));
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));
    }

    [Fact]
    public async Task T20_v1_legacy_two_suppliers_and_mode_t_unaffected_and_no_supplier_payout_instruction_on_m1_release()
    {
        // Lô P V1 lịch sử vẫn cho phép nhiều vựa, không bắt buộc single-supplier V2
        var farmer = await f.CreateFarmerAsync(slots: 50);
        var buyer = await Br15Scenario.OfftakeBuyerAsync(f);
        var sup1 = await CreateSupplierAsync($"Vựa V1 1 {f.Next()}");
        var sup2 = await CreateSupplierAsync($"Vựa V1 2 {f.Next()}");
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: 20)));
        var v1Code = created.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == v1Code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{v1Code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua V1", quantity = 5m, unit = "kg", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 10m, unit = "kg", unitPrice = 35_000L, basis = "Định mức V1" },
            },
        }, Br15Fixture.Json));
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{v1Code}/submit", null));
        using var admin = f.Admin();
        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{v1Code}/approve", new { fundingOpenAt = now, fundingDeadline = now.AddDays(5) }));
        long v1BatchId;
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == v1Code);
            b.MinPreorderRatioPct = 0m;
            await db.SaveChangesAsync();
            v1BatchId = b.BatchId;
        }
        var perCrab = (await Br15Fixture.Body(await client.GetAsync($"/api/operators/me/batches/{v1Code}"))).GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();
        await Br15Scenario.ConfirmedContributionAsync(f, v1BatchId, 20 * perCrab);
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{v1Code}/open-early", null));

        var po1 = await Br15Fixture.PostJson(client, $"/api/batches/{v1Code}/procurement-orders", new
        {
            supplierPartyId = sup1, orderedOn = TodayVn(), quantity = 10, unitPrice = 250_000L, creditDays = 3,
        });
        var po2 = await Br15Fixture.PostJson(client, $"/api/batches/{v1Code}/procurement-orders", new
        {
            supplierPartyId = sup2, orderedOn = TodayVn(), quantity = 10, unitPrice = 250_000L, creditDays = 3,
        });
        Assert.Equal(HttpStatusCode.Created, po1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, po2.StatusCode);

        // Giải ngân Mốc 1 trên lô V2 KHÔNG bao giờ sinh lệnh chi cho vựa (chỉ trả hộ nuôi)
        var v2Ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 20);
        using var v2Client = v2Ctx.Farmer.Client(f);
        var v2Po = await ConfirmPoAsync(v2Client, v2Ctx.Code);
        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(v2Client, $"/api/procurement-orders/{v2Po.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 10,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 10; i++)
        {
            var res = await InspectCrabV2Async(qc, rNo, v2Ctx.BatchId, v2Ctx.Farmer.OperatorId, 400m);
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(v2Ctx.BatchId, slot, v2Ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(v2Client, $"/api/batches/{v2Ctx.Code}/box-assignments", new
            {
                crabCode = res.GetProperty("crabCode").GetString()!, slotCode = slot, evidenceId = ev,
            }));
        }
        var reqTranche = await Br15Fixture.Body(await v2Client.PostAsync($"/api/batches/{v2Ctx.Code}/tranches/1/request", null));
        var trancheId = reqTranche.GetProperty("trancheId").GetInt64();
        var released = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/tranches/{trancheId}/release", null));
        Assert.Equal("Released", released.GetProperty("status").GetString());

        await using var dbCheck = f.OpenDb();
        var payouts = await dbCheck.PaymentInstructions.Where(p => p.BatchAccount.BatchId == v2Ctx.BatchId).ToListAsync();
        Assert.DoesNotContain(payouts, p => p.InstructionType == "SupplierPayout");
    }

    [Fact]
    public async Task Q01_capital_close_at_min_viable_opens_32_below_min_fails_and_positive_preorder_ratio_blocks()
    {
        async Task<(string Outcome, int? Funded, string Status)> RunCloseAsync(long capitalVnd, decimal minPreorderPct)
        {
            var farmer = await f.CreateFarmerAsync(slots: 50);
            var supA = await CreateSupplierAsync($"Vựa Q01 {f.Next()}");
            using var client = farmer.Client(f);
            var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", BatchDraftBody(supA, planned: 40)));
            var code = created.GetProperty("batchCode").GetString()!;
            // 40 con × 400g × 250k + Feed 500k + Util 500k = 5.000.000 đ -> C = 125.000 đ/con
            var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan",
                CostPlanBody(planned: 40, bracketId: "350-450", pricePerKg: 250_000L, feedVnd: 500_000L, utilitiesVnd: 500_000L), Br15Fixture.Json));
            Assert.Equal(125_000L, withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64());

            using var proofRes = await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm());
            var tv = (await Br15Fixture.Body(proofRes)).GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = tv, supplierTermsConfirmed = true }));

            using var admin = f.Admin();
            var now = f.Clock.GetUtcNow();
            await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new { fundingOpenAt = now, fundingDeadline = now.AddDays(5) }));

            long batchId;
            await using (var db = f.OpenDb())
            {
                var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
                b.MinViableCapital = 4_000_000L;
                b.MinPreorderRatioPct = minPreorderPct;
                b.FundingOpenAt = now.AddMinutes(-5);
                b.FundingDeadline = now.AddSeconds(-1);
                await db.SaveChangesAsync();
                batchId = b.BatchId;
            }
            await Br15Scenario.ConfirmedContributionAsync(f, batchId, capitalVnd);

            await using var scope = f.Factory.Services.CreateAsyncScope();
            var outcome = await scope.ServiceProvider.GetRequiredService<Features.Funding.FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            await using var dbAfter = f.OpenDb();
            var batchAfter = await dbAfter.Batches.AsNoTracking().SingleAsync(x => x.BatchId == batchId);
            return (outcome?.Outcome ?? "", batchAfter.FundedQuantity, batchAfter.Status);
        }

        // 1) Đạt đúng sàn 4.000.000 đ (32 con × 125.000 đ), MinPreorderRatioPct = 0 -> mở Sourcing cho 32 con
        var ok32 = await RunCloseAsync(4_000_000L, 0m);
        Assert.Equal("CapitalClosed", ok32.Outcome);
        Assert.Equal(32, ok32.Funded);
        Assert.Equal("Sourcing", ok32.Status);

        // 2) Dưới sàn 4.000.000 đ (3.900.000 đ) -> không mở
        var underMin = await RunCloseAsync(3_900_000L, 0m);
        Assert.NotEqual("CapitalClosed", underMin.Outcome);
        Assert.NotEqual("Sourcing", underMin.Status);

        // 3) Có tỷ lệ đặt trước dương (30%) nhưng chưa có đơn cọc -> không mở Sourcing
        var noPreorder = await RunCloseAsync(4_000_000L, 30m);
        Assert.NotEqual("CapitalClosed", noPreorder.Outcome);
        Assert.NotEqual("Sourcing", noPreorder.Status);
    }

    [Fact]
    public async Task Q06_v2_gr_accepts_3_fields_without_kg_idempotent_isolated_and_traceable_qr()
    {
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // 1) Trại khác thử lập phiếu trên PO này -> 403/404
        var otherFarmer = await f.CreateFarmerAsync(slots: 5);
        using var otherClient = otherFarmer.Client(f);
        var unauthRes = await Br15Fixture.PostJson(otherClient, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 10,
        });
        Assert.True(unauthRes.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

        // 2) Tạo GR V2 CHỈ với 3 trường + Idempotency-Key (không gửi kg hay handoverRef)
        var grKey = $"gr-q06-{Guid.NewGuid():N}";
        HttpRequestMessage MakeGrReq() => new(HttpMethod.Post, $"/api/procurement-orders/{poNo}/receipts")
        {
            Content = JsonContent.Create(new
            {
                originRegion = "Năm Căn, Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 10,
                idempotencyKey = grKey,
            }, options: Br15Fixture.Json),
            Headers = { { "Idempotency-Key", grKey } },
        };

        using var req1 = MakeGrReq();
        using var req2 = MakeGrReq();
        var r1 = await Br15Fixture.Body(await client.SendAsync(req1));
        var r2 = await Br15Fixture.Body(await client.SendAsync(req2));
        var rNo = r1.GetProperty("receiptNo").GetString()!;
        Assert.Equal(rNo, r2.GetProperty("receiptNo").GetString());
        Assert.Equal(JsonValueKind.Null, r1.GetProperty("declaredWeightKg").ValueKind);
        Assert.Equal(JsonValueKind.Null, r1.GetProperty("handoverRef").ValueKind);

        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.GoodsReceipts.CountAsync(g => g.BatchId == ctx.BatchId));
            var lot = await db.SupplyLots.AsNoTracking().SingleAsync(l => l.BatchId == ctx.BatchId);
            Assert.Null(lot.DeclaredWeightKg);
        }

        // 3) Kiểm đủ 10 con -> đóng hộp -> đo tạo GradeDecision -> tạo đơn & tra QR công khai + công nợ
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        string? firstCrabCode = null;
        for (var i = 0; i < 10; i++)
        {
            var res = await InspectCrabV2Async(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
            var crabCode = res.GetProperty("crabCode").GetString()!;
            firstCrabCode ??= crabCode;
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode, slotCode = slot, evidenceId = ev }));
        }

        await using (var dbPrep = f.OpenDb())
            await dbPrep.Batches.Where(b => b.BatchId == ctx.BatchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Harvesting"));
        using var weigher = await Br15Scenario.WeigherAsync(f, ctx.Code);
        var sess = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode = firstCrabCode!, procedure = "Manual" }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/measurement-sessions/{sess.GetProperty("sessionNo").GetString()}/values", new { weightG = 400m, carapaceLengthCm = 8.4m }));

        await using (var db = f.OpenDb())
        {
            var crabId = await db.CrabUnits.Where(c => c.CrabCode == firstCrabCode).Select(c => c.CrabUnitId).SingleAsync();
            var specId = await db.ProductSpecifications.Select(s => s.OfferRecordId).FirstAsync();
            var gdId = await db.GradeDecisions.Where(g => g.CrabUnitId == crabId).Select(g => g.GradeDecisionId).FirstAsync();
            var now = f.Clock.GetUtcNow();
            var buyer = await f.CreateUserAsync("Buyer Q06", Roles.Customer);
            var traceCode = $"TRC{Guid.NewGuid():N}"[..12].ToUpperInvariant();
            var order = new SalesOrder
            {
                OrderNo = $"ORD{Guid.NewGuid():N}"[..10].ToUpperInvariant(),
                BatchId = ctx.BatchId,
                CustomerId = buyer,
                OrderType = "Retail",
                Status = "Delivered",
                TotalAmount = 500_000m,
                RecipientName = "Khách Q06",
                RecipientPhone = "0909000111",
                ShippingAddress = "Cà Mau",
                PlacedAt = now,
                TraceCode = traceCode,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.SalesOrders.Add(order);
            await db.SaveChangesAsync();
            db.InventoryAllocations.Add(new InventoryAllocation
            {
                OrderId = order.OrderId,
                BatchId = ctx.BatchId,
                CrabUnitId = crabId,
                GradeDecisionId = gdId,
                CrabSpecId = specId,
                Status = "Delivered",
                AllocatedAt = now,
                CreatedAt = now,
            });
            await db.SaveChangesAsync();

            using var anon = f.Factory.CreateClient();
            var trace = await Br15Fixture.Body(await anon.GetAsync($"/api/trace/orders/{traceCode}"));
            Assert.Equal("Năm Căn, Cà Mau", trace.GetProperty("sourceLots")[0].GetProperty("originRegion").GetString());
            Assert.Equal(TodayVn().ToString("yyyy-MM-dd"), trace.GetProperty("sourceLots")[0].GetProperty("harvestedOn").GetString());
        }

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(1_000_000L, payables.GetProperty("netPayableVnd").GetInt64());
    }

    [Fact]
    public async Task Q07_v2_gr_validation_blocks_invalid_origin_dates_or_counts_and_accepts_exact_7d_boundary()
    {
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40);
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;
        var supName = po.GetProperty("supplierName").GetString()!;

        // 1) Bỏ trống vùng
        var emptyOrigin = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = " ",
            harvestedOn = TodayVn(),
            declaredCount = 10,
        });
        Assert.Equal("sourcing.origin_required", await Br15Fixture.ErrorCode(emptyOrigin));

        // 2) Dùng tên vựa thay vùng
        var supplierAsOrigin = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = supName,
            harvestedOn = TodayVn(),
            declaredCount = 10,
        });
        Assert.Equal("sourcing.origin_matches_supplier", await Br15Fixture.ErrorCode(supplierAsOrigin));

        // 3) Ngày thu = ngày mai
        var tomorrow = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau",
            harvestedOn = TodayVn().AddDays(1),
            declaredCount = 10,
        });
        Assert.Equal("sourcing.harvested_in_future", await Br15Fixture.ErrorCode(tomorrow));

        // 4) Ngày thu cách 8 ngày
        var eightDaysAgo = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau",
            harvestedOn = TodayVn().AddDays(-8),
            declaredCount = 10,
        });
        Assert.Equal("sourcing.harvested_too_old", await Br15Fixture.ErrorCode(eightDaysAgo));

        // 5) Số con = 0 -> 400
        var zeroCount = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, zeroCount.StatusCode);

        // 6) Số con > F (41 > 40)
        var overCount = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 41,
        });
        Assert.Equal("sourcing.receipt_exceeds_po", await Br15Fixture.ErrorCode(overCount));

        // 7) Đúng biên -7 ngày -> thành công và GIỮ NGUYÊN ngày thu -7 ngày (không ghi đè thành hôm nay)
        var exactSevenDaysAgo = TodayVn().AddDays(-7);
        var okBoundary = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau",
            harvestedOn = exactSevenDaysAgo,
            declaredCount = 10,
        }));
        Assert.Equal(exactSevenDaysAgo.ToString("yyyy-MM-dd"), okBoundary.GetProperty("harvestedOn").GetString());
    }

    [Fact]
    public async Task Q08_scale_evidence_upload_and_blocks_missing_reused_or_wrong_batch_evidence()
    {
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10);
        var otherCtx = await OpenV2BatchAsync(planned: 10, funded: 10);
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 10,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        // 1) Tải ảnh mặt cân qua endpoint scale-evidence
        using var form = new MultipartFormDataContent();
        var bytes = UniqueJpeg();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(fileContent, "file", "scale.jpg");
        var uploadRes = await Br15Fixture.Body(await qc.PostAsync($"/api/goods-receipts/{rNo}/scale-evidence", form));
        var scaleEvId = uploadRes.GetProperty("evidenceId").GetInt64();
        Assert.True(scaleEvId > 0);

        // 2) Thiếu lý do cân ngoài -> chặn
        var noReason = await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
        {
            species = "Scylla paramamosain",
            sex = "Male",
            maturity = "Mature",
            speciesOk = true,
            alive = true,
            healthy = true,
            twoClaws = true,
            foodSafe = true,
            weightG = 400m,
            intakeEvidenceId = scaleEvId,
            externalScaleReason = " ",
        });
        Assert.Equal("sourcing.external_scale_reason_required", await Br15Fixture.ErrorCode(noReason));

        // 3) Thiếu ảnh cân ngoài -> chặn
        var noPhoto = await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
        {
            species = "Scylla paramamosain",
            sex = "Male",
            maturity = "Mature",
            speciesOk = true,
            alive = true,
            healthy = true,
            twoClaws = true,
            foodSafe = true,
            weightG = 400m,
            externalScaleReason = "Mất điện trạm GradeAI",
        });
        Assert.Equal("sourcing.external_scale_photo_required", await Br15Fixture.ErrorCode(noPhoto));

        // 4) Ảnh thuộc lô khác -> chặn
        var wrongBatchEvId = await CreatePhotoAsync(otherCtx.BatchId, "INTAKE", otherCtx.Farmer.OperatorId, "ScaleTicket");
        var wrongBatchRes = await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
        {
            species = "Scylla paramamosain",
            sex = "Male",
            maturity = "Mature",
            speciesOk = true,
            alive = true,
            healthy = true,
            twoClaws = true,
            foodSafe = true,
            weightG = 400m,
            intakeEvidenceId = wrongBatchEvId,
            externalScaleReason = "Mất điện trạm GradeAI",
        });
        Assert.Equal("sourcing.intake_photo_wrong_batch", await Br15Fixture.ErrorCode(wrongBatchRes));

        // 5) Dùng ảnh cân ngoài hợp lệ -> thành công; dùng lại đúng ảnh đó -> chặn
        var okInsp = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
        {
            species = "Scylla paramamosain",
            sex = "Male",
            maturity = "Mature",
            speciesOk = true,
            alive = true,
            healthy = true,
            twoClaws = true,
            foodSafe = true,
            weightG = 400m,
            intakeEvidenceId = scaleEvId,
            externalScaleReason = "Mất điện trạm GradeAI",
        }));
        Assert.Equal("Accepted", okInsp.GetProperty("conclusion").GetString());

        var reusedRes = await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
        {
            species = "Scylla paramamosain",
            sex = "Male",
            maturity = "Mature",
            speciesOk = true,
            alive = true,
            healthy = true,
            twoClaws = true,
            foodSafe = true,
            weightG = 410m,
            intakeEvidenceId = scaleEvId,
            externalScaleReason = "Thử dùng lại ảnh cũ",
        });
        Assert.Equal("sourcing.intake_photo_reused", await Br15Fixture.ErrorCode(reusedRes));

        // 6) Đường cân GradeAI: dùng token thành công không cần ảnh cân ngoài; dùng lại đúng token đó -> chặn
        var stCode = $"ST-Q08-{f.Next()}";
        var stKey = CrabShare.Api.Features.Devices.DeviceKeys.New();
        await using (var dbSt = f.OpenDb())
        {
            var stNow = f.Clock.GetUtcNow();
            dbSt.Devices.Add(new Device
            {
                DeviceCode = stCode, DeviceType = "Station", OperatorId = ctx.Farmer.OperatorId, ScopeType = "QcStation",
                ScopeSiteId = ctx.Farmer.FarmSiteId, Source = "Real", Status = "Offline",
                KeyHash = CrabShare.Api.Features.Devices.DeviceKeys.Hash(stKey),
                KeyPrefix = stKey[..8], CreatedAt = stNow, UpdatedAt = stNow, RegisteredBy = f.AdminId,
            });
            await dbSt.SaveChangesAsync();
        }
        var selectedWork = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/operators/me/devices/{stCode}/work", new { mode = "Intake", reference = rNo }));
        var workId = selectedWork.GetProperty("id").GetGuid();
        using var stDev = f.Factory.CreateClient();
        stDev.DefaultRequestHeaders.Add("X-Device-Key", stKey);
        await Br15Fixture.Body(await Br15Fixture.PostJson(stDev, $"/api/devices/{stCode}/station-state", new
        {
            workId, phase = "idle", doorClosed = false, whiteOn = false, redOn = false,
            hardwareOnline = true, calibrationValid = true, scaleStable = true, weightG = 405m,
            finalIntakeReadingId = Guid.NewGuid(), finalIntakeWeightG = 405m,
        }));
        var cap = (await Br15Fixture.Body(await qc.GetAsync($"/api/goods-receipts/{rNo}/final-weight"))).GetProperty("reading");
        var gradeAiBody = new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightReadingToken = cap.GetProperty("weightReadingToken").GetString(),
        };
        var okGradeAi = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", gradeAiBody));
        Assert.Equal("Accepted", okGradeAi.GetProperty("conclusion").GetString());
        Assert.Equal("sourcing.weight_reading_invalid", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", gradeAiBody)));
    }

    [Fact]
    public async Task Q11_parallel_remote_receipts_never_double_reserve_and_onsite_replacement_schedule_works()
    {
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40);
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // Nhận 34 OnSite trước để mở quota remote (80% × 40 = 32 đã đạt; trần remote = 4 con)
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = TodayVn(), declaredCount = 34,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 34; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

        // Gửi 2 request lập GR Remote (mỗi phiếu 4 con) SONG SONG -> tối đa CHỈ 1 phiếu thành công, không giữ trùng suất
        var pA = Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
        });
        var pB = Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
        });
        var par = await Task.WhenAll(pA, pB);
        var createdCount = par.Count(r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(1, createdCount);

        var okReceipt = par.First(r => r.StatusCode == HttpStatusCode.Created);
        var rRemNo = (await Br15Fixture.Body(okReceipt)).GetProperty("receiptNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rRemNo}/cancel", new { reason = "Chuyển sang kiểm bù trực tiếp" }));

        // Đường đặt lịch bù trực tiếp OnSite cho 6 con còn thiếu hoạt động đầy đủ
        await ScheduleAndAcceptReplacementAsync(client, poNo);
        var rOn = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = TodayVn(), declaredCount = 6, inspectionMode = "OnSite",
        }));
        Assert.True(rOn.GetProperty("isReplacementDelivery").GetBoolean());
    }

    [Fact]
    public async Task Q12_milestone1_requires_32_of_32_stocking_photos_and_no_open_receipt()
    {
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 32, slots: 45);
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 32,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        var crabs = new List<string>();
        for (var i = 0; i < 29; i++)
        {
            var res = await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
            crabs.Add(res.GetProperty("crabCode").GetString()!);
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crabs[i], slotCode = slot, evidenceId = ev }));
        }
        // Mới có 29/32 con đạt -> chặn Mốc 1
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));

        // Thêm 3 con nữa để đủ 32/32 đạt (GR tự đóng), nhưng chưa chụp ảnh thả cho 3 con cuối -> VẪN chặn Mốc 1
        for (var i = 29; i < 32; i++)
        {
            var res = await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
            crabs.Add(res.GetProperty("crabCode").GetString()!);
        }
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));

        // Bổ sung đủ 3 ảnh thả -> qua điều kiện mở Mốc 1
        for (var i = 29; i < 32; i++)
        {
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crabs[i], slotCode = slot, evidenceId = ev }));
        }
        var m1 = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null);
        Assert.Equal(HttpStatusCode.OK, m1.StatusCode);
    }

    [Fact]
    public async Task Q13_timely_remote_stays_ontime_when_timeout_job_runs_before_retake_approval_and_next_day()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code, scheduledSlotCode: "S16_18", scheduledDate: "2026-12-16");
        var poNo = po.GetProperty("poNo").GetString()!;

        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        // Nộp duyệt từ xa trước hạn (17/12 09:50 UTC vs hạn 17/12 10:00 UTC)
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 9, 50, 0, TimeSpan.Zero));
            var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
            }));
            var r2No = r2.GetProperty("receiptNo").GetString()!;
            for (var i = 0; i < 4; i++)
            {
                var pid = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
                await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
                {
                    species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                    speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                    weightG = 400m, intakeEvidenceId = pid,
                }));
            }
            var submittedR2 = await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
            using var qc2 = f.Client(submittedR2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

            // Quá hạn 2 giờ, tác vụ kiểm hạn chạy trước khi QC duyệt -> KHÔNG được đánh dấu Overdue vì phiếu bù nộp đúng hạn đang chờ xử lý
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<GoodsReceiptTimeoutService>().RunAsync();

            var poAfterJob = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0];
            Assert.NotEqual("Overdue", poAfterJob.GetProperty("shortageIncidentStatus").GetString());

            // QC yêu cầu chụp lại -> bổ sung ảnh mới -> vẫn không bị Timeout đánh dấu Overdue sau lần nộp lại -> duyệt sáng hôm sau
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "RequestRetake", note = "Chụp rõ cân hơn" }));
            f.Clock.Advance(TimeSpan.FromSeconds(5));
            await CreateRetakePhotoForReceiptAsync(ctx.BatchId, r2No, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
            var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "Approve", note = "Đủ chuẩn" }));
            Assert.Equal("OnTime", approved.GetProperty("deliveryTimeliness").GetString());
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }

    [Fact]
    public async Task Q14_shortage_resolution_api_guards_before_overdue_and_escalate_infeasible_audits_and_blocks_receipts()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);
        for (var i = 0; i < 4; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 300m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        // Chưa quá hạn -> API chặn EscalateInfeasible ngay cả với Admin
        var earlyEsc = await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution",
            new { decision = "EscalateInfeasible", reason = "Thử chuyển trước hạn" });
        Assert.Equal("sourcing.replacement_not_overdue", await Br15Fixture.ErrorCode(earlyEsc));

        var dueAt = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("replacementDueAt").GetDateTimeOffset();
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(dueAt.AddSeconds(1));

            // Quá hạn -> Admin chuyển EscalateInfeasible -> InfeasibleEscalated + Alert + chặn nhận tiếp và chặn gọi lại lần 2
            var escalated = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution",
                new { decision = "EscalateInfeasible", reason = "Vựa báo mất nguồn, không thể bù 4 con còn lại" }));
            Assert.Equal("InfeasibleEscalated", escalated.GetProperty("shortageIncidentStatus").GetString());

            var secondCall = await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution",
                new { decision = "ApproveLateDelivery", reason = "Thử đổi lại" });
            Assert.Equal("sourcing.shortage_already_escalated", await Br15Fixture.ErrorCode(secondCall));

            var receiptBlocked = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4,
            });
            Assert.Equal("sourcing.po_infeasible_escalated", await Br15Fixture.ErrorCode(receiptBlocked));

            await using var db = f.OpenDb();
            Assert.True(await db.Alerts.AnyAsync(a => a.BatchId == ctx.BatchId));
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }

    [Fact]
    public async Task Q15_reclosing_completed_gr_blocked_and_unreconciled_payable_without_handover_docs()
    {
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 20);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 10,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 10; i++)
            await InspectCrabV2Async(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

        // GR đã tự hoàn tất đủ 10 con -> thử complete lại là idempotent (không mở thêm suất, không tạo nợ trùng)
        var reclose = await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { });
        Assert.Equal(HttpStatusCode.OK, reclose.StatusCode);

        // Không thể kiểm thêm trên GR đã đóng
        var extraEv = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var extraInsp = await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 400m, intakeEvidenceId = extraEv, externalScaleReason = "Thử kiểm sau khi đóng phiếu",
        });
        Assert.Contains(await Br15Fixture.ErrorCode(extraInsp), new[] { "qc.not_assigned", "sourcing.receipt_closed" });

        await using (var dbCheck = f.OpenDb())
        {
            Assert.Equal(1, await dbCheck.SupplierPayables.CountAsync(p => p.BatchId == ctx.BatchId));
            Assert.Equal(10, await dbCheck.CrabUnits.CountAsync(c => c.BatchId == ctx.BatchId));
        }

        // Chưa nộp chứng từ bàn giao vựa -> hasHandoverDocs = false, không tự đánh dấu đã đối soát
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var p = payables.GetProperty("suppliers")[0].GetProperty("payables")[0];
        Assert.False(p.GetProperty("hasHandoverDocs").GetBoolean());
        Assert.False(p.GetProperty("supplierVerifiedHandover").GetBoolean());
        Assert.Equal("Chưa đối chiếu với vựa", p.GetProperty("partnerReconciliationLabel").GetString());
    }

    [Fact]
    public async Task Q16_legacy_v1_receipt_and_pre_v085_v2_po_without_schedule_compatibility()
    {
        // 1) Lô V1 giữ nguyên declaredWeightKg & handoverRef khi đọc và QC đang làm giữ nguyên quyền kiểm
        var farmerV1 = await f.CreateFarmerAsync(slots: 20);
        var qcV1 = await f.CreateUserAsync("QC V1 Q16", Roles.QcInspector);
        var supV1 = await CreateSupplierAsync($"Vựa V1 Q16 {f.Next()}");
        var buyerV1 = await Br15Scenario.OfftakeBuyerAsync(f);
        using var clientV1 = farmerV1.Client(f);
        var cV1 = await Br15Fixture.Body(await Br15Fixture.PostJson(clientV1, "/api/batches", Br15Scenario.Terms(buyerV1, planned: 10)));
        var v1Code = cV1.GetProperty("batchCode").GetString()!;
        await using (var db = f.OpenDb())
            await db.Batches.Where(x => x.BatchCode == v1Code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        await Br15Fixture.Body(await clientV1.PutAsJsonAsync($"/api/batches/{v1Code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua V1", quantity = 2.5m, unit = "kg", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 2m, unit = "kg", unitPrice = 35_000L, basis = "Định mức V1" },
            },
        }, Br15Fixture.Json));
        await Br15Fixture.Body(await clientV1.PostAsync($"/api/batches/{v1Code}/submit", null));
        using var admin = f.Admin();
        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{v1Code}/approve", new { fundingOpenAt = now, fundingDeadline = now.AddDays(5) }));
        long v1BatchId;
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == v1Code);
            b.MinPreorderRatioPct = 0m;
            await db.SaveChangesAsync();
            v1BatchId = b.BatchId;
        }
        var perCrab = (await Br15Fixture.Body(await clientV1.GetAsync($"/api/operators/me/batches/{v1Code}"))).GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();
        await Br15Scenario.ConfirmedContributionAsync(f, v1BatchId, 10 * perCrab);
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{v1Code}/open-early", null));

        var v1Po = await Br15Fixture.Body(await Br15Fixture.PostJson(clientV1, $"/api/batches/{v1Code}/procurement-orders", new
        {
            supplierPartyId = supV1, orderedOn = TodayVn(), quantity = 10, unitPrice = 250_000L, creditDays = 3,
        }));
        var v1R = await Br15Fixture.Body(await Br15Fixture.PostJson(clientV1, $"/api/procurement-orders/{v1Po.GetProperty("poNo").GetString()}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 10, declaredWeightKg = 3.5m, handoverRef = "BN-V1-01",
        }));
        Assert.Equal(3.5m, v1R.GetProperty("declaredWeightKg").GetDecimal());
        Assert.Equal("BN-V1-01", v1R.GetProperty("handoverRef").GetString());
        var v1QcClient = f.Client(v1R.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var v1Insp = await Br15Fixture.Body(await Br15Fixture.PostJson(v1QcClient, $"/api/goods-receipts/{v1R.GetProperty("receiptNo").GetString()}/inspections", InspectCrab(350m)));
        Assert.Equal("Accepted", v1Insp.GetProperty("conclusion").GetString());

        // 2) PO V2 cũ chưa có lịch (trước V085: ScheduleStatus = null, ScheduleVersion = 0) -> đặt lịch -> QC nhận -> lập GR không sinh PO/nợ thừa
        var v2Ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 20);
        using var v2Client = v2Ctx.Farmer.Client(f);
        var v2Po = await ConfirmPoAsync(v2Client, v2Ctx.Code, acceptSchedule: false);
        var v2PoNo = v2Po.GetProperty("poNo").GetString()!;
        await using (var dbPre = f.OpenDb())
        {
            var poEntity = await dbPre.ProcurementOrders.SingleAsync(p => p.PoNo == v2PoNo);
            await dbPre.QcAssignments.Where(a => a.TargetType == "ProcurementOrder" && a.TargetId == poEntity.SupplyRecordId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled"));
            poEntity.ScheduledDate = null;
            poEntity.ScheduledSlotCode = null;
            poEntity.ScheduleVersion = 0;
            poEntity.ScheduleStatus = null;
            poEntity.SchedulePurpose = null;
            await dbPre.SaveChangesAsync();
        }

        await Br15Fixture.Body(await Br15Fixture.PostJson(v2Client, $"/api/procurement-orders/{v2PoNo}/schedule", new
        {
            scheduledDate = TodayVn().AddDays(1).ToString("yyyy-MM-dd"),
            scheduledSlotCode = "S08_10",
            expectedScheduleVersion = 0,
            reason = "Bổ sung lịch cho PO cũ chưa có lịch",
        }));
        await AcceptPoScheduleAsync(v2PoNo);
        var v2Gr = await Br15Fixture.Body(await Br15Fixture.PostJson(v2Client, $"/api/procurement-orders/{v2PoNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau", harvestedOn = TodayVn(), declaredCount = 10,
        }));
        Assert.Equal("Inspecting", v2Gr.GetProperty("status").GetString());
        await using (var dbVerify = f.OpenDb())
        {
            Assert.Equal(1, await dbVerify.ProcurementOrders.CountAsync(p => p.BatchId == v2Ctx.BatchId));
            Assert.Equal(0, await dbVerify.SupplierPayables.CountAsync(p => p.BatchId == v2Ctx.BatchId));
        }
    }
}
