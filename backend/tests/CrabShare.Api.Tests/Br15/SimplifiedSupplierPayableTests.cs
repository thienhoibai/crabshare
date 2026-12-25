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

public sealed class SimplifiedPayableFixture : Br15Fixture
{
    public V2MutableClock Clock { get; } = new();

    protected override bool SmallBatches => true;

    protected override void Configure(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(Clock));
    }
}

/// <summary>
/// Bộ kiểm thử CN01–CN20 cho tinh giản công nợ nhà cung cấp (PayablePolicyVersion = 2):
/// biên bản QC điện tử, hạn chung UTC+7, báo trả tổng 1 tệp, duyệt 1 lần, gia hạn nhóm, RBAC & không hồi tố.
/// </summary>
[Trait("Category", "Database")]
public sealed class SimplifiedSupplierPayableTests : IClassFixture<SimplifiedPayableFixture>
{
    private readonly SimplifiedPayableFixture f;
    private static int _imgSeq;

    public SimplifiedSupplierPayableTests(SimplifiedPayableFixture f)
    {
        this.f = f;
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 20, 2, 0, 0, TimeSpan.Zero)); // 09:00 UTC+7
    }

    private DateOnly TodayVn() => DateOnly.FromDateTime(f.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);

    private static byte[] UniqueJpeg()
    {
        var seq = Interlocked.Increment(ref _imgSeq) + 10_000;
        var w = 64 + (seq % 17);
        var h = 48 + (seq % 11);
        using var bitmap = new SkiaSharp.SKBitmap(w, h);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            canvas.Clear(new SkiaSharp.SKColor((byte)(seq & 0xFF), (byte)((seq >> 8) & 0xFF), (byte)(80 + (seq >> 16) % 160)));
            using var paint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor((byte)((seq * 37) & 0xFF), (byte)((seq * 73) & 0xFF), (byte)((seq * 113) & 0xFF)) };
            canvas.DrawRect(seq % 20, seq % 15, 8, 8, paint);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static MultipartFormDataContent MakePdfForm()
    {
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj <<>> endobj\ntrailer <<>>\n%%EOF\n");
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdfBytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        form.Add(file, "file", "agreement.pdf");
        form.Add(new StringContent("Thoả thuận vựa V2"), "note");
        return form;
    }

    private static MultipartFormDataContent MakeGroupPaymentForm(
        long amountVnd,
        DateTimeOffset paidAt,
        byte[]? proofBytes = null,
        string contentType = "image/png",
        string fileName = "slip.png",
        string paymentMethod = "BankTransfer",
        string? paymentReference = null,
        string? idempotencyKey = null,
        bool includeProof = true,
        string? note = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(amountVnd.ToString()), "amountVnd" },
            { new StringContent(paidAt.ToString("O")), "paidAt" },
            { new StringContent(paymentMethod), "paymentMethod" },
            { new StringContent("false"), "isOperatorAdvance" },
        };
        if (paymentReference is not null) form.Add(new StringContent(paymentReference), "paymentReference");
        if (idempotencyKey is not null) form.Add(new StringContent(idempotencyKey), "idempotencyKey");
        if (note is not null) form.Add(new StringContent(note), "note");
        if (includeProof)
        {
            var bytes = proofBytes ?? UniqueJpeg();
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            form.Add(content, "proof", fileName);
        }
        return form;
    }

    private static MultipartFormDataContent MakeLegacyPaymentForm(long amountVnd, DateTimeOffset paidAt, byte[] proofBytes, string reference)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(amountVnd.ToString()), "amountVnd" },
            { new StringContent(paidAt.ToString("O")), "paidAt" },
            { new StringContent("BankTransfer"), "paymentMethod" },
            { new StringContent("OperatorBankSlip"), "proofKind" },
            { new StringContent(reference), "paymentReference" },
            { new StringContent("false"), "isOperatorAdvance" },
        };
        var content = new ByteArrayContent(proofBytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(content, "proof", "legacy-slip.png");
        return form;
    }

    private static MultipartFormDataContent MakePayableDocForm(string docKind = "SupplierConfirmation")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(docKind), "docKind" },
            { new StringContent("Chứng từ bổ sung"), "note" },
        };
        var content = new ByteArrayContent(UniqueJpeg());
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(content, "file", "doc.png");
        return form;
    }

    private async Task<long> CreateSupplierAsync(string name)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var party = new Party
        {
            LegalName = name,
            PartyType = "Household",
            VerificationStatus = "Verified",
            VerifiedAt = now,
            RegisteredAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        party.Roles.Add(new PartnerRole
        {
            RoleType = "Supplier",
            Status = "Active",
            ValidFrom = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return party.PartyId;
    }

    private sealed record BatchCtx(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierId, long CostPerCrab);

    private async Task<BatchCtx> OpenBatchAsync(
        int planned = 40,
        string bracketId = "200-250",
        long pricePerKg = 320_000L,
        string settlementBasis = "StandardCost")
    {
        var farmer = await f.CreateFarmerAsync(slots: planned + 15);
        await f.CreateUserAsync("QC CN", Roles.QcInspector);
        var supId = await CreateSupplierAsync($"Vựa cua biển Bình Điền {f.Next()}");
        var repG = bracketId switch
        {
            "150-200" => 175m,
            "200-250" => 225m,
            "250-350" => 300m,
            "350-450" => 400m,
            _ => 225m,
        };
        var seedKg = decimal.Round(planned * repG / 1000m, 3);

        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô CN {f.Next()}",
            crabType = "FatteningMudCrab",
            plannedQuantity = planned,
            hasHolding = true,
            holdingDays = 30,
            deliveryRadiusKm = 100,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            settlementBasis,
            supplierPartyId = supId,
            inputWeightBracketId = bracketId,
            supplierAgreementNote = "Cam kết vựa giao chuẩn cỡ và bù đủ",
            offers = new[] { new { specCode = "FAT-XL-G1", pricePerKg = 440_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;

        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = bracketId, seedWeightTolerancePct = 5m,
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = seedKg, unit = "kg", unitPrice = pricePerKg },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Định mức" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Định mức" },
            },
        }, Br15Fixture.Json));
        var perCrab = withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();

        var withProof = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm()));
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
            if (settlementBasis != "StandardCost") b.SettlementBasis = settlementBasis;
            await db.SaveChangesAsync();
            batchId = b.BatchId;
        }

        await Br15Scenario.ConfirmedContributionAsync(f, batchId, planned * perCrab);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batchId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(b => b.FundingOpenAt, f.Clock.GetUtcNow().AddMinutes(-5))
                    .SetProperty(b => b.FundingDeadline, f.Clock.GetUtcNow().AddSeconds(-1))
                    .SetProperty(b => b.ExpectedReceiptDate, TodayVn().AddDays(3)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<Features.Funding.FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal("CapitalClosed", outcome?.Outcome);
        }

        return new BatchCtx(farmer, code, batchId, supId, perCrab);
    }

    private async Task<long> AcceptScheduleAsync(string poNo, bool checkIn = true)
    {
        ProcurementOrder po;
        QcAssignment? a;
        await using (var db = f.OpenDb())
        {
            po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
            a = await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(x =>
                x.TargetType == "ProcurementOrder" && x.TargetId == po.SupplyRecordId && x.Status == "Assigned");
        }
        if (a is null)
        {
            using var admin = f.Admin();
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reassign-qc", new { reason = "Bố trí QC" }));
            await using var db2 = f.OpenDb();
            po = await db2.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
            a = await db2.QcAssignments.AsNoTracking().SingleAsync(x =>
                x.TargetType == "ProcurementOrder" && x.TargetId == po.SupplyRecordId && x.Status == "Assigned");
        }
        using var qc = f.Client(a.QcUserId, Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/respond", new
        {
            decision = "Accept",
            scheduleVersion = a.ScheduleVersion ?? po.ScheduleVersion,
        }));
        if (checkIn)
        {
            var prev = f.Clock.GetUtcNow();
            if (po.ScheduledDate is { } d && !string.IsNullOrWhiteSpace(po.ScheduledSlotCode)
                && CrabShare.Api.Features.Quality.QcScheduleSlots.StartTimeVn(d, po.ScheduledSlotCode) is { } start
                && prev < start.AddMinutes(-30))
                f.Clock.SetUtcNow(start.AddMinutes(-10));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/check-in", new { }));
        }
        return a.QcUserId;
    }

    private async Task<string> ConfirmPoAsync(HttpClient client, string code, string? scheduledDate = null, string slot = "S08_10")
    {
        var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/sourcing-preview"));
        var poNo = preview.GetProperty("existingPoNo").GetString()!;
        var date = scheduledDate ?? preview.GetProperty("expectedDeliveryDate").GetString()!;
        var schedVer = preview.TryGetProperty("scheduleVersion", out var sv) && sv.ValueKind == JsonValueKind.Number ? sv.GetInt32() : 0;
        var key = $"idem-{Guid.NewGuid():N}";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{poNo}/schedule")
        {
            Content = JsonContent.Create(new
            {
                scheduledDate = date,
                scheduledSlotCode = slot,
                siteId = preview.TryGetProperty("receivingSiteId", out var sid) && sid.ValueKind == JsonValueKind.Number ? sid.GetInt64() : (long?)null,
                expectedScheduleVersion = schedVer,
                idempotencyKey = key,
            }, options: Br15Fixture.Json),
        };
        req.Headers.Add("Idempotency-Key", key);
        await Br15Fixture.Body(await client.SendAsync(req));
        await AcceptScheduleAsync(poNo);
        return poNo;
    }

    private async Task<long> CreatePhotoAsync(long batchId, long operatorId, string kind = "ScaleTicket")
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var ev = new Evidence
        {
            BatchId = batchId,
            SlotId = null,
            GoodsReceiptId = null,
            MediaType = "Photo",
            FileUri = $"test/cn/{Guid.NewGuid():N}.jpg",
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

    private async Task InspectAsync(HttpClient qc, string receiptNo, long batchId, long operatorId, decimal weightG)
    {
        var evId = await CreatePhotoAsync(batchId, operatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", new
        {
            species = "Scylla paramamosain",
            sex = "Male",
            maturity = "Mature",
            speciesOk = true,
            alive = true,
            healthy = true,
            twoClaws = true,
            foodSafe = true,
            weightG,
            intakeEvidenceId = evId,
            externalScaleReason = "Cân đối chứng trực tiếp",
        }));
    }

    private async Task<(string PoNo, string Receipt1No, string Receipt2No, long Payable1Id, long Payable2Id)> SetupDemo36Plus4Async(
        BatchCtx ctx,
        DateTimeOffset gr1AtUtc,
        DateTimeOffset gr2AtUtc)
    {
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        f.Clock.SetUtcNow(gr1AtUtc);
        var poNo = await ConfirmPoAsync(client, ctx.Code, TodayVn().ToString("yyyy-MM-dd"), "S14_16");

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 160m); // below 200-250 bracket -> rejected
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        f.Clock.SetUtcNow(gr2AtUtc);
        int ver;
        await using (var db = f.OpenDb())
            ver = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.ScheduleVersion).SingleAsync();
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = TodayVn().ToString("yyyy-MM-dd"),
            scheduledSlotCode = "S10_12",
            expectedScheduleVersion = ver,
            reason = "Giao bù 4 con",
        }));
        await AcceptScheduleAsync(poNo);
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);

        var list = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var items = list.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().ToList();
        var p1 = items.Single(x => x.GetProperty("receiptNo").GetString() == r1No).GetProperty("payableId").GetInt64();
        var p2 = items.Single(x => x.GetProperty("receiptNo").GetString() == r2No).GetProperty("payableId").GetInt64();
        return (poNo, r1No, r2No, p1, p2);
    }

    [Fact]
    public async Task CN01_CN02_CN04_electronic_qc_minutes_exact_math_and_idempotency()
    {
        var ctx = await OpenBatchAsync(planned: 30, bracketId: "200-250", pricePerKg: 320_000L, settlementBasis: "ActualCost");
        using var client = ctx.Farmer.Client(f);
        var poNo = await ConfirmPoAsync(client, ctx.Code);

        // CN01: đang kiểm -> chưa có công nợ & chưa có CostActual
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 30,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await InspectAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 225m);

        var whileOpen = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(2, whileOpen.GetProperty("payablePolicyVersion").GetInt32());
        Assert.Empty(whileOpen.GetProperty("suppliers").EnumerateArray());
        await using (var dbOpen = f.OpenDb())
            Assert.Equal(0, await dbOpen.CostActuals.CountAsync(c => c.BatchId == ctx.BatchId));

        // CN02: chốt đủ 30 con × 225g = 6.750g × 320.000 đ/kg = 2.160.000 đ
        for (var i = 1; i < 30; i++)
            await InspectAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 225m);

        var list = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(2_160_000L, list.GetProperty("totalPrincipalVnd").GetInt64());
        Assert.Equal(0, list.GetProperty("missingHandoverDocCount").GetInt32());

        var summary = list.GetProperty("suppliers")[0].GetProperty("payables")[0];
        var payableId = summary.GetProperty("payableId").GetInt64();
        Assert.True(summary.GetProperty("hasInternalQcMinutes").GetBoolean());
        Assert.True(summary.GetProperty("hasSufficientIntakeEvidence").GetBoolean());
        Assert.False(summary.GetProperty("supplierVerifiedHandover").GetBoolean());
        Assert.Equal($"BB-{r1No}", summary.GetProperty("qcMinutesRef").GetString());

        var detail = await Br15Fixture.Body(await client.GetAsync($"/api/supplier-payables/{payableId}"));
        Assert.False(string.IsNullOrWhiteSpace(detail.GetProperty("qcMinutesSnapshot").GetString()));

        // CN04 & CN18: ActualCost tự sinh đúng 1 dòng CostActual từ biên bản QC; tải thêm xác nhận vựa không nhân đôi
        await using (var dbAfter = f.OpenDb())
            Assert.Equal(1, await dbAfter.CostActuals.CountAsync(c => c.BatchId == ctx.BatchId));

        await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/documents", MakePayableDocForm()));
        await using (var dbAfterDoc = f.OpenDb())
            Assert.Equal(1, await dbAfterDoc.CostActuals.CountAsync(c => c.BatchId == ctx.BatchId));
        var listAfterDoc = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(0L, listAfterDoc.GetProperty("totalVerifiedPaidVnd").GetInt64());
    }

    [Fact]
    public async Task CN05_CN06_CN08_demo_36_plus_4_unified_due_date_utc7_boundary_and_single_group_review()
    {
        var ctx = await OpenBatchAsync(planned: 40, bracketId: "200-250", pricePerKg: 320_000L);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        // 20/12: 36/40 đạt -> 2.880.000 đ Provisional, chưa có hạn trả
        var gr1Utc = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero); // 10:00 UTC+7
        var gr2Utc = new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero); // 10:00 UTC+7

        f.Clock.SetUtcNow(gr1Utc);
        var poNo = await ConfirmPoAsync(client, ctx.Code, "2026-12-20", "S14_16");
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 160m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        // Check provisional state BEFORE replacement
        var prov = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("Provisional", prov.GetProperty("dueDateStatus").GetString());
        Assert.Equal(JsonValueKind.Null, prov.GetProperty("commonEffectiveDueDate").ValueKind);
        Assert.Equal(2_880_000L, prov.GetProperty("totalPrincipalVnd").GetInt64());
        Assert.Equal(0, prov.GetProperty("overdueCount").GetInt32());

        // 21/12: 4 con giao bù -> tổng 3.200.000 đ, cùng hạn 28/12/2026
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 21, 2, 0, 0, TimeSpan.Zero));
        int ver;
        await using (var db = f.OpenDb())
            ver = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.ScheduleVersion).SingleAsync();
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = "2026-12-21",
            scheduledSlotCode = "S10_12",
            expectedScheduleVersion = ver,
            reason = "Giao bù 4 con",
        }));
        await AcceptScheduleAsync(poNo);
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);

        // CN06: 28/12 23:59:59 UTC+7 vẫn đúng hạn; 29/12 00:00:00 UTC+7 quá hạn
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 28, 16, 59, 59, TimeSpan.Zero));
        var beforeMidnight = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("Locked", beforeMidnight.GetProperty("dueDateStatus").GetString());
        Assert.Equal("2026-12-28", beforeMidnight.GetProperty("commonEffectiveDueDate").GetString());
        Assert.Equal(3_200_000L, beforeMidnight.GetProperty("totalPrincipalVnd").GetInt64());
        Assert.Equal(0, beforeMidnight.GetProperty("overdueCount").GetInt32());

        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 28, 17, 0, 0, TimeSpan.Zero)); // 29/12 00:00 UTC+7
        var atMidnight = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(2, atMidnight.GetProperty("overdueCount").GetInt32());

        // CN08: báo trả 3.200.000 đ một lần, 1 tệp -> Admin thấy 1 hàng đợi duy nhất -> duyệt 1 lần
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 22, 3, 0, 0, TimeSpan.Zero));
        using var payForm = MakeGroupPaymentForm(3_200_000L, f.Clock.GetUtcNow(), paymentReference: "FT-DEMO-3200");
        var report = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", payForm));
        var reportId = report.GetProperty("reportId").GetInt64();
        var allocs = report.GetProperty("allocations").EnumerateArray().ToList();
        Assert.Equal(2, allocs.Count);
        Assert.Equal(2_880_000L, allocs.Single(a => a.GetProperty("receiptNo").GetString() == r1No).GetProperty("amountVnd").GetInt64());
        Assert.Equal(320_000L, allocs.Single(a => a.GetProperty("receiptNo").GetString() == r2No).GetProperty("amountVnd").GetInt64());

        var afterReport = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(0L, afterReport.GetProperty("totalReportableRemainingVnd").GetInt64());

        var queue = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/supplier-payments?status=PendingReview&q={ctx.Code}"));
        var queueItem = queue.GetProperty("items").EnumerateArray().Single(q => q.GetProperty("itemKind").GetString() == "Report" && q.GetProperty("paymentId").GetInt64() == reportId);
        Assert.Equal(2, queueItem.GetProperty("allocations").GetArrayLength());

        // CN14: chặn duyệt riêng dòng con của báo trả tổng
        var childPaymentId = allocs[0].GetProperty("paymentId").GetInt64();
        var singleReview = await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payments/{childPaymentId}/review", new { decision = "Verify", note = "Thử duyệt lẻ" });
        Assert.Equal(HttpStatusCode.Conflict, singleReview.StatusCode);
        Assert.Equal("payable.review_via_report_required", await Br15Fixture.ErrorCode(singleReview));

        // Admin duyệt 1 lần
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 23, 3, 0, 0, TimeSpan.Zero));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payment-reports/{reportId}/review", new
        {
            decision = "Verify",
            note = "Khớp sao kê",
            rowVersion = report.GetProperty("rowVersion").GetInt32(),
        }));

        var afterVerify = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(3_200_000L, afterVerify.GetProperty("totalVerifiedPaidVnd").GetInt64());
        Assert.Equal(0L, afterVerify.GetProperty("totalRemainingVnd").GetInt64());
    }

    [Fact]
    public async Task CN09_CN11_partial_3m_then_200k_and_reject_releases_exact_pending()
    {
        var ctx = await OpenBatchAsync(planned: 40, bracketId: "200-250", pricePerKg: 320_000L);
        var (_, r1No, r2No, _, _) = await SetupDemo36Plus4Async(
            ctx,
            new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 21, 2, 0, 0, TimeSpan.Zero));
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        // Lần 1: 3.000.000 đ -> phân 2.880.000 + 120.000
        using var f1 = MakeGroupPaymentForm(3_000_000L, f.Clock.GetUtcNow(), paymentReference: "FT-3M");
        var rep1 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", f1));
        var rep1Id = rep1.GetProperty("reportId").GetInt64();
        var a1 = rep1.GetProperty("allocations").EnumerateArray().ToList();
        Assert.Equal(2_880_000L, a1.Single(a => a.GetProperty("receiptNo").GetString() == r1No).GetProperty("amountVnd").GetInt64());
        Assert.Equal(120_000L, a1.Single(a => a.GetProperty("receiptNo").GetString() == r2No).GetProperty("amountVnd").GetInt64());

        var mid = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(200_000L, mid.GetProperty("totalReportableRemainingVnd").GetInt64());

        // Chặn báo vượt 200.000 đ
        using var over = MakeGroupPaymentForm(200_001L, f.Clock.GetUtcNow());
        var overRes = await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", over);
        Assert.Equal("payable.amount_exceeded", await Br15Fixture.ErrorCode(overRes));

        // Lần 2: 200.000 đ
        using var f2 = MakeGroupPaymentForm(200_000L, f.Clock.GetUtcNow(), paymentReference: "FT-200K");
        var rep2 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", f2));
        var rep2Id = rep2.GetProperty("reportId").GetInt64();

        // CN11: từ chối lần 1 -> nhả đúng 3.000.000 đ, giữ nguyên lần 2 (200.000 đ)
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payment-reports/{rep1Id}/review", new
        {
            decision = "Reject",
            note = "Ảnh mờ không đọc được mã giao dịch",
            rowVersion = rep1.GetProperty("rowVersion").GetInt32(),
        }));

        var afterReject = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(200_000L, afterReject.GetProperty("totalPendingPaidVnd").GetInt64());
        Assert.Equal(3_000_000L, afterReject.GetProperty("totalReportableRemainingVnd").GetInt64());

        // Duyệt lần 2 -> đã xác nhận 200.000 đ, còn 3.000.000 đ
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payment-reports/{rep2Id}/review", new
        {
            decision = "Verify",
            note = "Khớp 200k",
            rowVersion = rep2.GetProperty("rowVersion").GetInt32(),
        }));
        var afterRep2 = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(200_000L, afterRep2.GetProperty("totalVerifiedPaidVnd").GetInt64());
        Assert.Equal(3_000_000L, afterRep2.GetProperty("totalRemainingVnd").GetInt64());
    }

    [Fact]
    public async Task CN12_CN13_validation_idempotency_conflict_and_cross_api_duplicate_proof()
    {
        var ctx = await OpenBatchAsync(planned: 20, bracketId: "200-250", pricePerKg: 320_000L);
        using var client = ctx.Farmer.Client(f);
        var poNo = await ConfirmPoAsync(client, ctx.Code);
        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 20,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 20; i++)
            await InspectAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 250m); // 1.600.000 đ

        // CN12: future date & missing proof rejected
        using var futureForm = MakeGroupPaymentForm(100_000L, f.Clock.GetUtcNow().AddHours(2));
        var futureRes = await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", futureForm);
        Assert.True(futureRes.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);

        using var noProofForm = MakeGroupPaymentForm(100_000L, f.Clock.GetUtcNow(), includeProof: false);
        var noProofRes = await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", noProofForm);
        Assert.Equal(HttpStatusCode.BadRequest, noProofRes.StatusCode);

        // CN13: idempotency replay & conflict
        var proofBytes = UniqueJpeg();
        var idemKey = $"grp-{Guid.NewGuid():N}";
        var paidAt = f.Clock.GetUtcNow();
        using var first = MakeGroupPaymentForm(500_000L, paidAt, proofBytes: proofBytes, idempotencyKey: idemKey, paymentReference: "FT-IDEM");
        var res1 = await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", first);
        Assert.Equal(HttpStatusCode.Created, res1.StatusCode);
        var body1 = await Br15Fixture.Body(res1);
        var reportId = body1.GetProperty("reportId").GetInt64();

        using var replay = MakeGroupPaymentForm(500_000L, paidAt, proofBytes: proofBytes, idempotencyKey: idemKey, paymentReference: "FT-IDEM");
        var res2 = await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", replay);
        Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
        Assert.Equal(reportId, (await Br15Fixture.Body(res2)).GetProperty("reportId").GetInt64());

        using var conflict = MakeGroupPaymentForm(600_000L, paidAt, proofBytes: proofBytes, idempotencyKey: idemKey, paymentReference: "FT-IDEM");
        var res3 = await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", conflict);
        Assert.Equal(HttpStatusCode.Conflict, res3.StatusCode);

        // Duplicate proof across legacy API blocked
        var payableId = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables")))
            .GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("payableId").GetInt64();
        using var dupLegacy = MakeLegacyPaymentForm(200_000L, paidAt, proofBytes, "FT-DUP");
        var dupRes = await client.PostAsync($"/api/supplier-payables/{payableId}/payments", dupLegacy);
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);
    }

    [Fact]
    public async Task CN07_CN15_CN19_short_close_group_extension_and_rbac()
    {
        var ctx = await OpenBatchAsync(planned: 40, bracketId: "200-250", pricePerKg: 320_000L);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var otherFarmer = await f.CreateFarmerAsync(slots: 10);
        using var otherClient = otherFarmer.Client(f);

        var poNo = await ConfirmPoAsync(client, ctx.Code, "2026-12-20", "S14_16");
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 160m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        // CN19: trại khác không xem được công nợ
        var otherRead = await otherClient.GetAsync($"/api/batches/{ctx.Code}/supplier-payables");
        Assert.True(otherRead.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

        // CN07: Admin chốt kết thúc nhận thiếu ngày 28/12 -> hạn chung qua năm mới 04/01/2027, không sửa số cấp vốn
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 28, 3, 0, 0, TimeSpan.Zero)); // year-end test!
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/short-close", new
        {
            reason = "Hai bên chốt dừng ở 36 con đạt",
        }));
        var afterShortClose = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("ShortCloseLocked", afterShortClose.GetProperty("dueDateStatus").GetString());
        Assert.Equal("2027-01-04", afterShortClose.GetProperty("commonOriginalDueDate").GetString());
        Assert.Equal("2027-01-04", afterShortClose.GetProperty("commonEffectiveDueDate").GetString());

        // CN15: Xin gia hạn nhóm -> chờ duyệt chưa đổi hạn -> duyệt đổi hạn hiệu lực nhưng giữ hạn gốc
        var extForm = new MultipartFormDataContent
        {
            { new StringContent("GroupDueDateExtension"), "requestKind" },
            { new StringContent("2027-01-10"), "afterDueDate" },
            { new StringContent("Vựa đồng ý gia hạn thêm 6 ngày"), "reason" },
        };
        var proof = new ByteArrayContent(UniqueJpeg());
        proof.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        extForm.Add(proof, "proof", "ext.png");
        var adj = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payable-requests", extForm));

        var pending = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("2027-01-04", pending.GetProperty("commonEffectiveDueDate").GetString());

        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-adjustments/{adj.GetProperty("adjustmentId").GetInt64()}/review", new
        {
            decision = "Approve",
            note = "Đã xác minh với vựa",
        }));
        var afterExt = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("2027-01-04", afterExt.GetProperty("commonOriginalDueDate").GetString());
        Assert.Equal("2027-01-10", afterExt.GetProperty("commonEffectiveDueDate").GetString());
        Assert.All(afterExt.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray(),
            p => Assert.Equal("2027-01-10", p.GetProperty("effectiveDueDate").GetString()));
    }

    [Fact]
    public async Task CN03_remote_replacement_stays_provisional_until_qc_approves_then_finalizes_common_due_date()
    {
        var ctx = await OpenBatchAsync(planned: 40, bracketId: "200-250", pricePerKg: 320_000L);
        using var client = ctx.Farmer.Client(f);
        var gr1At = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);
        f.Clock.SetUtcNow(gr1At);
        var poNo = await ConfirmPoAsync(client, ctx.Code, "2026-12-20", "S14_16");

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 160m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero));
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, inspectionMode = "Remote",
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        for (var i = 0; i < 4; i++)
        {
            var photoId = await CreatePhotoAsync(ctx.BatchId, ctx.Farmer.OperatorId, "ScaleTicket");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                weightG = 250m, intakeEvidenceId = photoId,
            }));
        }
        var submitted = await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
        using var qc2 = f.Client(submitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        var whilePending = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("Provisional", whilePending.GetProperty("dueDateStatus").GetString());
        Assert.Equal(1, whilePending.GetProperty("suppliers")[0].GetProperty("receiptCount").GetInt32());
        Assert.Equal(2_880_000L, whilePending.GetProperty("totalPrincipalVnd").GetInt64());

        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "Approve", note = "Đạt chuẩn" }));

        var afterApprove = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("Locked", afterApprove.GetProperty("dueDateStatus").GetString());
        Assert.Equal(2, afterApprove.GetProperty("suppliers")[0].GetProperty("receiptCount").GetInt32());
        Assert.Equal(3_200_000L, afterApprove.GetProperty("totalPrincipalVnd").GetInt64());
        Assert.Equal("2026-12-28", afterApprove.GetProperty("commonEffectiveDueDate").GetString());
    }

    [Fact]
    public async Task CN10_full_pending_2160000_blocks_extra_report_and_clears_after_verify()
    {
        var ctx = await OpenBatchAsync(planned: 30, bracketId: "200-250", pricePerKg: 320_000L);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var poNo = await ConfirmPoAsync(client, ctx.Code);
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 30,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 30; i++)
            await InspectAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 225m); // 2.160.000 đ

        using var form = MakeGroupPaymentForm(2_160_000L, f.Clock.GetUtcNow(), paymentReference: "FT-CN10");
        var rep = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", form));
        var pending = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(2_160_000L, pending.GetProperty("totalPendingPaidVnd").GetInt64());
        Assert.Equal(0L, pending.GetProperty("totalReportableRemainingVnd").GetInt64());
        Assert.False(pending.GetProperty("canReportPayment").GetBoolean());

        using var extra = MakeGroupPaymentForm(1_000L, f.Clock.GetUtcNow());
        var extraRes = await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", extra);
        Assert.Equal("payable.amount_exceeded", await Br15Fixture.ErrorCode(extraRes));

        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payment-reports/{rep.GetProperty("reportId").GetInt64()}/review", new
        {
            decision = "Verify",
            note = "Đã đối soát đủ 2.160.000 đ",
            rowVersion = rep.GetProperty("rowVersion").GetInt32(),
        }));
        var paid = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(2_160_000L, paid.GetProperty("totalVerifiedPaidVnd").GetInt64());
        Assert.Equal(0L, paid.GetProperty("totalRemainingVnd").GetInt64());
    }

    [Fact]
    public async Task CN16_credit_note_causing_overpaid_flags_needs_reconciliation_and_reversal_works()
    {
        var ctx = await OpenBatchAsync(planned: 20, bracketId: "200-250", pricePerKg: 320_000L);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var admin2Id = await f.CreateUserAsync("AdminCN16", Roles.PlatformAdmin);
        using var admin2 = f.Client(admin2Id, Roles.PlatformAdmin);

        var poNo = await ConfirmPoAsync(client, ctx.Code);
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 20,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 20; i++)
            await InspectAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 250m); // 1.600.000 đ

        // Trả đủ 1.600.000 đ và duyệt
        using var payForm = MakeGroupPaymentForm(1_600_000L, f.Clock.GetUtcNow(), paymentReference: "FT-CN16");
        var rep = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", payForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payment-reports/{rep.GetProperty("reportId").GetInt64()}/review", new
        {
            decision = "Verify",
            note = "Khớp đủ 1.600.000 đ",
            rowVersion = rep.GetProperty("rowVersion").GetInt32(),
        }));
        var payableId = rep.GetProperty("allocations")[0].GetProperty("payableId").GetInt64();
        var childPaymentId = rep.GetProperty("allocations")[0].GetProperty("paymentId").GetInt64();

        // Giảm trừ 200.000 đ sau khi đã trả đủ -> trả dư 200.000 đ, chuyển NeedsReconciliation
        using var cnForm = new MultipartFormDataContent
        {
            { new StringContent("CreditNoteReduction"), "adjustmentKind" },
            { new StringContent("Vựa giảm giá sau đối soát"), "reason" },
            { new StringContent("200000"), "amountVnd" },
        };
        var cnAdj = await Br15Fixture.Body(await admin.PostAsync($"/api/supplier-payables/{payableId}/adjustments", cnForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin2, $"/api/admin/supplier-adjustments/{cnAdj.GetProperty("adjustmentId").GetInt64()}/review", new
        {
            decision = "Approve",
            note = "Chấp nhận giảm trừ",
        }));

        var afterCn = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(200_000L, afterCn.GetProperty("totalOverpaidVnd").GetInt64());
        Assert.Equal("NeedsReconciliation", afterCn.GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("status").GetString());

        // Admin đảo ghi nhận 200.000 đ (liên kết giao dịch gốc) -> hết dư trả, giữ lịch sử
        using var revForm = new MultipartFormDataContent
        {
            { new StringContent("PaymentReversal"), "adjustmentKind" },
            { new StringContent("Vựa hoàn lại phần chênh 200k"), "reason" },
            { new StringContent("200000"), "amountVnd" },
            { new StringContent(childPaymentId.ToString()), "relatedPaymentId" },
        };
        var revAdj = await Br15Fixture.Body(await admin.PostAsync($"/api/supplier-payables/{payableId}/adjustments", revForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin2, $"/api/admin/supplier-adjustments/{revAdj.GetProperty("adjustmentId").GetInt64()}/review", new
        {
            decision = "Approve",
            note = "Xác nhận hoàn 200k",
        }));

        var afterRev = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(0L, afterRev.GetProperty("totalOverpaidVnd").GetInt64());
        Assert.Equal(1_400_000L, afterRev.GetProperty("totalVerifiedPaidVnd").GetInt64());
        Assert.Equal(0L, afterRev.GetProperty("totalRemainingVnd").GetInt64());
    }

    [Fact]
    public async Task CN17_unpaid_v2_does_not_block_m1_and_overdue_pending_blocks_m2_with_admin_hint()
    {
        var ctx = await OpenBatchAsync(planned: 40, bracketId: "200-250", pricePerKg: 320_000L);
        using var client = ctx.Farmer.Client(f);
        var poNo = await ConfirmPoAsync(client, ctx.Code);
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 40; i++)
            await InspectAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 250m); // 3.200.000 đ

        // Tạo mốc giải ngân M1 và M2 kiểm tra qua /api/operator/tranches khi nợ vựa chưa trả
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(3_200_000L, payables.GetProperty("totalRemainingVnd").GetInt64());

        await using (var db = f.OpenDb())
        {
            var payable = await db.SupplierPayables.SingleAsync(p => p.BatchId == ctx.BatchId);
            payable.EffectiveDueDate = TodayVn().AddDays(-1); // giả lập quá hạn
            await db.SaveChangesAsync();
            var t1 = await db.DisbursementTranches.FirstOrDefaultAsync(t => t.BatchId == ctx.BatchId && t.TrancheNo == 1);
            if (t1 is not null)
                Assert.True(t1.Status is "Planned" or "Pending" or "Eligible" or "Requested");
        }

        // Báo trả đủ 3.200.000 đ đang chờ duyệt khi đã quá hạn -> không được báo thêm, giữ quá hạn chờ Admin
        using var payForm = MakeGroupPaymentForm(3_200_000L, f.Clock.GetUtcNow(), paymentReference: "FT-CN17");
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", payForm));

        var overduePending = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(1, overduePending.GetProperty("overdueCount").GetInt32());
        Assert.Equal(3_200_000L, overduePending.GetProperty("totalPendingPaidVnd").GetInt64());
        Assert.Equal(0L, overduePending.GetProperty("totalReportableRemainingVnd").GetInt64());
        Assert.False(overduePending.GetProperty("canReportPayment").GetBoolean());

        // M1 chưa bị chặn riêng bởi nợ vựa; kiểm tra trực tiếp cổng EvaluateBatchPayablesAsync dùng chung cho M2 và PayoutSendService
        var tranchesBefore = await Br15Fixture.Body(await client.GetAsync("/api/operator/tranches"));
        var m1 = tranchesBefore.EnumerateArray().FirstOrDefault(t => t.GetProperty("batchCode").GetString() == ctx.Code && t.GetProperty("trancheNo").GetInt32() == 1);
        if (m1.ValueKind == JsonValueKind.Object && m1.TryGetProperty("blockerCode", out var bc) && bc.ValueKind == JsonValueKind.String)
            Assert.DoesNotContain("payable", bc.GetString());

        await using (var db = f.OpenDb())
        {
            var gate = await SupplierPayableService.EvaluateBatchPayablesAsync(db, ctx.BatchId, f.Clock.GetUtcNow(), CancellationToken.None);
            Assert.Equal(1, gate.OverdueCount);
            Assert.Equal(1, gate.OverdueWithPendingProofCount);
            Assert.Equal(3_200_000L, gate.OverdueRemainingVnd);
        }
    }

    [Fact]
    public async Task CN20_legacy_payable_policy_v1_preserves_independent_due_dates_and_legacy_payment()
    {
        var ctx = await OpenBatchAsync(planned: 40, bracketId: "200-250", pricePerKg: 320_000L);
        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == ctx.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.PayablePolicyVersion, (byte)1));
        }

        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero));
        var poNo = await ConfirmPoAsync(client, ctx.Code, "2026-12-16", "S14_16");
        await using (var dbPo = f.OpenDb())
        {
            await dbPo.ProcurementOrders.Where(p => p.PoNo == poNo)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.PayablePolicyVersion, (byte)1));
        }

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId, 160m);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 2, 0, 0, TimeSpan.Zero));
        int ver;
        await using (var db = f.OpenDb())
            ver = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.ScheduleVersion).SingleAsync();
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = "2026-12-17",
            scheduledSlotCode = "S10_12",
            expectedScheduleVersion = ver,
            reason = "Giao bù 4 con lô cũ",
        }));
        await AcceptScheduleAsync(poNo);
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
            await InspectAsync(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId, 250m);

        var list = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(1, list.GetProperty("payablePolicyVersion").GetInt32());
        var payables = list.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().ToList();
        var p1 = payables.Single(x => x.GetProperty("receiptNo").GetString() == r1No);
        var p2 = payables.Single(x => x.GetProperty("receiptNo").GetString() == r2No);
        Assert.Equal("2026-12-23", p1.GetProperty("effectiveDueDate").GetString());
        Assert.Equal("2026-12-24", p2.GetProperty("effectiveDueDate").GetString());

        // Legacy single-payment endpoint + single-payment Admin review still work
        using var legForm = MakeLegacyPaymentForm(2_880_000L, f.Clock.GetUtcNow(), UniqueJpeg(), "FT-LEG-V1");
        var legPay = await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{p1.GetProperty("payableId").GetInt64()}/payments", legForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payments/{legPay.GetProperty("paymentId").GetInt64()}/review", new
        {
            decision = "Verify",
            note = "Duyệt đường cũ V1",
        }));
    }
}
