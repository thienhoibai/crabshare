using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Bộ 30 ca kiểm thử hồi quy cho 12 lỗi nghiệp vụ WF-04 (BL-01 đến BL-12):
/// - 18 ca gốc từ buổi review (Case01a..CaseD2)
/// - 12 ca bổ sung phương án A và các nhánh dễ tái phát (CaseA1..CaseA12).
/// </summary>
[Trait("Category", "Database")]
public sealed class Wf04BusinessLogicTests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
{
    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);
    private static int _imgSeq;

    private void ResetClock(int hourVn = 8, int minuteVn = 0, int day = 16)
        => f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, day, hourVn, minuteVn, 0, Vn));

    private DateOnly TodayVn() => DateOnly.FromDateTime(f.Clock.GetUtcNow().ToOffset(Vn).DateTime);

    private static byte[] UniqueJpeg()
    {
        var seq = Interlocked.Increment(ref _imgSeq);
        using var bitmap = new SkiaSharp.SKBitmap(64, 48);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            canvas.Clear(SkiaSharp.SKColors.White);
            using var paint = new SkiaSharp.SKPaint();
            for (var stripe = 0; stripe < 8; stripe++)
            {
                var bit = ((seq >> stripe) & 1) == 1;
                paint.Color = bit
                    ? new SkiaSharp.SKColor((byte)((seq * 37 + stripe * 53) & 0xFF), (byte)((seq * 19 + stripe * 97) & 0xFF), (byte)(80 + (stripe * 20)))
                    : new SkiaSharp.SKColor((byte)(200 - stripe * 15), (byte)(50 + ((seq >> 4) & 0x7F)), (byte)((seq * 13 + stripe * 41) & 0xFF));
                canvas.DrawRect(stripe * 8, (stripe % 2 == 0 ? 0 : 12), 8, 36, paint);
            }
            paint.Color = SkiaSharp.SKColors.Black;
            canvas.DrawLine((seq * 3) % 64, 0, 63 - ((seq * 5) % 64), 47, paint);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    private sealed record BatchCtx(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierId, long PerCrab, int TermsVersion);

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

    private async Task<BatchCtx> OpenV2BatchAsync(
        int planned = 40,
        int funded = 40,
        int slots = 55,
        int holdingDays = 30,
        long pricePerKg = 250_000L,
        long feedVnd = 500_000L,
        long utilitiesVnd = 500_000L,
        object[]? milestones = null,
        bool earlyOpen = false)
    {
        var farmer = await f.CreateFarmerAsync(slots: slots);
        await f.CreateUserAsync($"QC BL {f.Next()}", Roles.QcInspector);
        var supId = await CreateSupplierAsync($"Vựa BL {f.Next()}");

        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô BL {f.Next()}",
            crabType = "FatteningMudCrab",
            plannedQuantity = planned,
            hasHolding = true,
            holdingDays,
            deliveryRadiusKm = 100,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            settlementBasis = "StandardCost",
            supplierPartyId = supId,
            inputWeightBracketId = "350-450",
            supplierAgreementNote = "Cam kết vựa giao chuẩn cỡ",
            offers = new[] { new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;

        var seedKg = decimal.Round(planned * 400m / 1000m, 3);
        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m,
            items = new object[]
            {
                new { category = "Seed", description = $"Cua giống {planned} con", quantity = seedKg, unit = "kg", unitPrice = pricePerKg },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 1m, unit = "vụ", unitPrice = feedVnd, basis = "Thức ăn vỗ béo theo báo giá năm căn" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = utilitiesVnd, basis = "Định mức điện nước trại RAS" },
            },
            milestones,
        }, Br15Fixture.Json));
        var perCrab = withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();

        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj <<>> endobj\ntrailer <<>>\n%%EOF\n");
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdfBytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        form.Add(file, "file", "agreement.pdf");
        form.Add(new StringContent("Thoả thuận vựa"), "note");
        var withProof = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", form));
        var termsVersion = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();

        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion, supplierTermsConfirmed = true }));

        using var admin = f.Admin();
        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new { fundingOpenAt = now, fundingDeadline = now.AddDays(5) }));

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
            await using (var db = f.OpenDb())
                await db.Batches.Where(b => b.BatchId == batchId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(b => b.FundingOpenAt, f.Clock.GetUtcNow().AddMinutes(-5))
                        .SetProperty(b => b.FundingDeadline, f.Clock.GetUtcNow().AddSeconds(-1)));
            await using var scope = f.Factory.Services.CreateAsyncScope();
            var outcome = await scope.ServiceProvider.GetRequiredService<Features.Funding.FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal("CapitalClosed", outcome?.Outcome);
        }
        return new BatchCtx(farmer, code, batchId, supId, perCrab, termsVersion);
    }

    private async Task<JsonElement> ScheduleAndConfirmPoAsync(HttpClient client, string code, string? slot = null, string? date = null, bool checkIn = true)
    {
        var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/sourcing-preview"));
        var poNo = preview.GetProperty("existingPoNo").GetString()!;
        var expectedDate = date ?? preview.GetProperty("expectedDeliveryDate").GetString()!;
        var slotCode = slot ?? (preview.TryGetProperty("recommendedSlotCode", out var rec) && rec.ValueKind == JsonValueKind.String ? rec.GetString() : null) ?? "S08_10";
        long? siteId = preview.TryGetProperty("receivingSiteId", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : null;
        var ver = preview.GetProperty("scheduleVersion").GetInt32();
        var key = $"idem-{Guid.NewGuid():N}";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{poNo}/schedule")
        {
            Content = JsonContent.Create(new { scheduledDate = expectedDate, scheduledSlotCode = slotCode, siteId, expectedScheduleVersion = ver, idempotencyKey = key }, options: Br15Fixture.Json),
        };
        req.Headers.Add("Idempotency-Key", key);
        var po = await Br15Fixture.Body(await client.SendAsync(req));
        await AcceptScheduleAsync(poNo, checkIn);
        return po;
    }

    private async Task<long> AcceptScheduleAsync(string poNo, bool checkIn = true)
    {
        ProcurementOrder po;
        QcAssignment? a;
        await using (var db = f.OpenDb())
        {
            po = await db.ProcurementOrders.AsNoTracking().SingleAsync(x => x.PoNo == poNo);
            a = await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(x =>
                x.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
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
            po = await db2.ProcurementOrders.AsNoTracking().SingleAsync(x => x.PoNo == poNo);
            a = await db2.QcAssignments.AsNoTracking().SingleAsync(x =>
                x.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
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
        if (checkIn && po.ScheduledDate is { } sDate && !string.IsNullOrWhiteSpace(po.ScheduledSlotCode)
            && QcScheduleSlots.StartTimeVn(sDate, po.ScheduledSlotCode) is { } slotStart)
        {
            if (f.Clock.GetUtcNow() < slotStart.AddMinutes(-30))
                f.Clock.SetUtcNow(slotStart.AddMinutes(-10));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/check-in", new { }));
        }
        return a.QcUserId;
    }

    private async Task<long> CreatePhotoAsync(long batchId, string? slotCode, long operatorId, string kind = "Stocking", long? goodsReceiptId = null, DateTimeOffset? capturedAt = null)
    {
        await using var db = f.OpenDb();
        long? slotId = null;
        if (!string.IsNullOrWhiteSpace(slotCode) && slotCode != "INTAKE")
            slotId = await db.PhysicalSlots.Where(s => s.OperatorId == operatorId && s.SlotCode == slotCode).Select(s => s.SlotId).SingleAsync();
        var now = capturedAt ?? f.Clock.GetUtcNow();
        var ev = new CrabShare.Api.Infrastructure.Persistence.Entities.Evidence
        {
            BatchId = batchId,
            SlotId = slotId,
            GoodsReceiptId = goodsReceiptId,
            MediaType = "Photo",
            FileUri = $"test/{Guid.NewGuid():N}.jpg",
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

    private async Task<long> UploadEvidenceApiAsync(HttpClient client, string batchCode, string? slotCode, string? slotEventType, DateTimeOffset? capturedAt = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(batchCode), "BatchCode" },
            { new StringContent((capturedAt ?? f.Clock.GetUtcNow()).ToString("O")), "CapturedAt" },
            { new StringContent("8.7600"), "Latitude" },
            { new StringContent("105.0500"), "Longitude" },
        };
        if (!string.IsNullOrWhiteSpace(slotCode))
            form.Add(new StringContent(slotCode), "SlotCode");
        if (!string.IsNullOrWhiteSpace(slotEventType))
            form.Add(new StringContent(slotEventType), "SlotEventType");
        var bytes = UniqueJpeg();
        var img = new ByteArrayContent(bytes);
        img.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(img, "Image", "photo.jpg");
        var res = await client.PostAsync("/api/evidence", form);
        res.EnsureSuccessStatusCode();
        var body = await Br15Fixture.Body(res);
        return body.GetProperty("id").GetInt64();
    }

    private async Task SeedRecentBoxEvidenceAsync(long batchId, long operatorId, int boxCount, DateTimeOffset capturedAt)
    {
        await using var db = f.OpenDb();
        for (var i = 1; i <= boxCount; i++)
        {
            var slotCode = i.ToString("D4");
            var slotId = await db.PhysicalSlots.Where(s => s.OperatorId == operatorId && s.SlotCode == slotCode).Select(s => s.SlotId).SingleAsync();
            db.Evidences.Add(new CrabShare.Api.Infrastructure.Persistence.Entities.Evidence
            {
                BatchId = batchId,
                SlotId = slotId,
                MediaType = "Photo",
                FileUri = $"test/{Guid.NewGuid():N}.jpg",
                Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                CapturedAt = capturedAt,
                ReceivedAt = capturedAt,
                Source = "InAppCapture",
                ReviewStatus = "Accepted",
                CreatedAt = capturedAt,
            });
        }
        await db.SaveChangesAsync();
    }

    private async Task<JsonElement> InspectCrabAsync(HttpClient qc, string receiptNo, long batchId, long operatorId, decimal weightG = 400m, bool twoClaws = true, long? replacesId = null)
    {
        var evId = await CreatePhotoAsync(batchId, "INTAKE", operatorId, "ScaleTicket");
        return await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{receiptNo}/inspections", new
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
            replacesInspectionId = replacesId,
            intakeEvidenceId = evId,
            externalScaleReason = "Cân đối chứng trực tiếp",
        }));
    }

    private async Task<List<string>> StockOnSiteAsync(BatchCtx ctx, int count, int startSlot = 1, bool completeReceipt = true, string slotCode = "S14_16")
    {
        using var client = ctx.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code, slot: slotCode);
        var poNo = po.GetProperty("poNo").GetString()!;
        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = count,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crabs = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var res = await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId);
            var crab = res.GetProperty("crabCode").GetString()!;
            crabs.Add(crab);
            var slot = (startSlot + i).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab, slotCode = slot, evidenceId = ev }));
        }
        if (completeReceipt)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/complete", new { }));
        return crabs;
    }

    private async Task ConfigureThresholdsAsync(HttpClient client, string code)
    {
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/production-thresholds", new
        {
            expectedVersionNo = 0,
            phMin = 7.2m,
            phMax = 8.4m,
            waterTempMinC = 25.0m,
            waterTempMaxC = 32.0m,
            salinityMinPpt = 15.0m,
            salinityMaxPpt = 25.0m,
        }, Br15Fixture.Json));
    }

    private async Task RecordLogAsync(HttpClient client, string code, DateOnly? logDate = null)
    {
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/production-logs", new
        {
            ph = 7.8m,
            waterTempC = 28.5m,
            salinityPpt = 20.0m,
            feedKg = 1.2m,
            note = "Sinh hoạt ổn định",
            logDate,
        }));
    }

    private async Task<HttpResponseMessage> PostSiteVisitReportAsync(string code, string boxCodes, int crabsSeen, long? targetAssignmentId = null)
    {
        using var admin = f.Admin();
        long assignmentId;
        long qcId;
        if (targetAssignmentId is { } id)
        {
            assignmentId = id;
            await using var db = f.OpenDb();
            qcId = await db.QcAssignments.Where(a => a.QcRecordId == id).Select(a => a.QcUserId).SingleAsync();
        }
        else
        {
            var assigned = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{code}/site-visits", null));
            assignmentId = assigned.GetProperty("assignmentId").GetInt64();
            qcId = await f.OpenDb().QcAssignments.Where(a => a.QcRecordId == assignmentId).Select(a => a.QcUserId).SingleAsync();
        }
        using var qc = f.Client(qcId, Roles.QcInspector);
        using var form = new MultipartFormDataContent
        {
            { new StringContent("8.7600"), "Latitude" },
            { new StringContent("105.0500"), "Longitude" },
            { new StringContent(boxCodes), "BoxCodes" },
            { new StringContent(crabsSeen.ToString()), "CrabsSeen" },
            { new StringContent("Kiểm tra thực địa tại trại"), "Findings" },
        };
        var img = new ByteArrayContent(UniqueJpeg());
        img.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(img, "Photo", "visit.jpg");
        return await qc.PostAsync($"/api/qc/site-visits/{assignmentId}/report", form);
    }

    private async Task<JsonElement> SubmitSiteVisitAsync(string code, string boxCodes, int crabsSeen, long? targetAssignmentId = null)
        => await Br15Fixture.Body(await PostSiteVisitReportAsync(code, boxCodes, crabsSeen, targetAssignmentId));

    /// <summary>QC thăm trại giữa vụ, kiểm đúng các hộp hệ thống giao; mặc định hộp nào cũng có cua.</summary>
    private async Task<JsonElement> SubmitSampledSiteVisitAsync(string code, int? crabsSeen = null)
    {
        using var admin = f.Admin();
        var assignmentId = (await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{code}/site-visits", null))).GetProperty("assignmentId").GetInt64();
        await using var db = f.OpenDb();
        var qcId = await db.QcAssignments.Where(a => a.QcRecordId == assignmentId).Select(a => a.QcUserId).SingleAsync();
        using var qc = f.Client(qcId, Roles.QcInspector);
        var task = (await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"))).EnumerateArray().Single(t => t.GetProperty("assignmentId").GetInt64() == assignmentId);
        var boxes = task.GetProperty("requiredBoxCodes").EnumerateArray().Select(x => x.GetString()!).ToArray();
        return await SubmitSiteVisitAsync(code, string.Join(',', boxes), crabsSeen ?? boxes.Length, assignmentId);
    }

    private async Task<long> ReleaseTranche1Async(BatchCtx ctx)
    {
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var req = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        var tid = req.GetProperty("trancheId").GetInt64();
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/tranches/{tid}/release", null));
        return tid;
    }

    private async Task CompleteM1PayoutAndPayablesAsync(BatchCtx ctx)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var inst = await db.PaymentInstructions
            .Where(i => i.BatchAccount.BatchId == ctx.BatchId && i.InstructionType == "Disbursement")
            .OrderByDescending(i => i.PaymentRecordId)
            .FirstAsync();
        inst.Status = "Succeeded";
        inst.SentAt ??= now;
        inst.CompletedAt = now;
        inst.UpdatedAt = now;
        var payables = await db.SupplierPayables.Where(p => p.BatchId == ctx.BatchId).ToListAsync();
        foreach (var p in payables)
            p.EffectiveDueDate = DateOnly.FromDateTime(now.ToOffset(Vn).AddDays(30).DateTime);
        await db.SaveChangesAsync();
    }

    // ==================== 18 CA GỐC TỪ BUỔI REVIEW ====================

    [Fact]
    public async Task Case01a_MidCycleBlockedOnDay1_EvenWithValidSiteVisit()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 30);
        await StockOnSiteAsync(ctx, 10);
        await ReleaseTranche1Async(ctx);
        await CompleteM1PayoutAndPayablesAsync(ctx);

        using var client = ctx.Farmer.Client(f);
        await ConfigureThresholdsAsync(client, ctx.Code);
        await RecordLogAsync(client, ctx.Code);
        f.Clock.Advance(TimeSpan.FromMinutes(20));
        var earlyVisit = await PostSiteVisitReportAsync(ctx.Code, "0001,0002", 2);
        Assert.Equal("sitevisit.before_mid_cycle", await Br15Fixture.ErrorCode(earlyVisit));

        var t2 = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(t2));
        await using var db = f.OpenDb();
        var tranche2 = await db.DisbursementTranches.SingleAsync(t => t.BatchId == ctx.BatchId && t.TrancheNo == 2);
        Assert.Equal("Planned", tranche2.Status);
        Assert.Equal(1, await db.PaymentInstructions.CountAsync(p => p.BatchAccount.BatchId == ctx.BatchId));
    }

    [Fact]
    public async Task Case01b_SiteVisitWrongBoxOrZeroCrabsBlocksMidCycleAndLogsAlert()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await StockOnSiteAsync(ctx, 10); // 0001..0010 occupied, physical slots 0001..0015 exist
        await ReleaseTranche1Async(ctx);
        await CompleteM1PayoutAndPayablesAsync(ctx);

        using var client = ctx.Farmer.Client(f);
        await ConfigureThresholdsAsync(client, ctx.Code);
        await RecordLogAsync(client, ctx.Code);
        for (var d = 1; d <= 10; d++)
        {
            f.Clock.Advance(TimeSpan.FromDays(1));
            await RecordLogAsync(client, ctx.Code);
        }
        await SeedRecentBoxEvidenceAsync(ctx.BatchId, ctx.Farmer.OperatorId, 10, f.Clock.GetUtcNow().AddMinutes(-30));

        // Hộp 0011 thuộc trại nhưng KHÔNG thuộc lô đang dùng (0001..0010)
        var wrongBoxRes = await PostSiteVisitReportAsync(ctx.Code, "0011", 1);
        Assert.Equal("sitevisit.box_not_in_batch", await Br15Fixture.ErrorCode(wrongBoxRes));
        var blocked1 = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blocked1));

        // Bây giờ kiểm đúng hộp nhưng thấy 0 con
        var zeroCrabReport = await SubmitSampledSiteVisitAsync(ctx.Code, crabsSeen: 0);
        Assert.Equal("Anomaly", zeroCrabReport.GetProperty("visitOutcome").GetString());
        var blocked2 = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blocked2));

        await using var db = f.OpenDb();
        Assert.True(await db.Alerts.AnyAsync(a => a.BatchId == ctx.BatchId && a.AlertType == "NoCrabDetected"));
    }

    [Fact]
    public async Task Case02_CustomMilestoneBeforeReceiptBlockedAtPlanAndRequest()
    {
        ResetClock();
        var farmer = await f.CreateFarmerAsync(slots: 20);
        var supId = await CreateSupplierAsync($"Vựa Custom {f.Next()}");
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô Custom {f.Next()}",
            crabType = "FatteningMudCrab",
            plannedQuantity = 10,
            hasHolding = true,
            holdingDays = 30,
            deliveryRadiusKm = 100,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            settlementBasis = "StandardCost",
            supplierPartyId = supId,
            inputWeightBracketId = "350-450",
            offers = new[] { new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;

        // Cố cấu hình 90% Custom trước 10% Receipt -> bị chặn
        var badPlan = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m,
            items = new object[]
            {
                new { category = "Seed", description = "Cua", quantity = 4m, unit = "kg", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "vụ", unitPrice = 300_000L, basis = "Thức ăn vỗ béo theo báo giá" },
                new { category = "Utilities", description = "Điện nước", quantity = 1m, unit = "vụ", unitPrice = 300_000L, basis = "Định mức điện nước trại RAS" },
            },
            milestones = new object[]
            {
                new { no = 1, kind = "Custom", name = "Tạm ứng tuỳ chọn", pct = 90m },
                new { no = 2, kind = "Receipt", name = "Nhận cua", pct = 10m },
            },
        }, Br15Fixture.Json);
        Assert.False(badPlan.IsSuccessStatusCode);

        // Nếu dữ liệu cũ lọt vào DB -> vẫn chặn ở bước xin giải ngân
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        await using (var db = f.OpenDb())
        {
            var t1 = await db.DisbursementTranches.SingleAsync(t => t.BatchId == ctx.BatchId && t.TrancheNo == 1);
            t1.MilestoneKind = "Custom";
            await db.SaveChangesAsync();
        }
        using var c2 = ctx.Farmer.Client(f);
        var reqBlocked = await c2.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(reqBlocked));
    }

    [Fact]
    public async Task Case03_ProvisionalRejectFreesSlotAndReplacementCompletes10Boxes_AndPayableOnlyCounts10Accepted()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        await StockOnSiteAsync(ctx, 9, startSlot: 1);

        using var client = ctx.Farmer.Client(f);
        var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;

        var quota = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/remote-intake-quota"));
        Assert.True(quota.GetProperty("eligible").GetBoolean());

        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 1,
            inspectionMode = "Remote",
        }));
        var remNo = rRemote.GetProperty("receiptNo").GetString()!;
        var scaleEv = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var intakeRes = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/remote-intake", new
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
            intakeEvidenceId = scaleEv,
            slotCode = "0010",
        }));
        var tempCrab = intakeRes.GetProperty("crabCode").GetString()!;
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new { }));
        using var qcRem = f.Client(submitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qcRem, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "Reject", note = "Cua yếu không đạt" }));

        await using (var db = f.OpenDb())
        {
            var slot10 = await db.PhysicalSlots.SingleAsync(s => s.OperatorId == ctx.Farmer.OperatorId && s.SlotCode == "0010");
            Assert.Equal("Available", slot10.Status);
            var ba = await db.BoxAssignments
                .Join(db.CrabUnits, b => b.CrabUnitId, c => c.CrabUnitId, (b, c) => new { b, c })
                .Where(x => x.c.CrabCode == tempCrab)
                .Select(x => x.b)
                .SingleAsync();
            Assert.Equal("Returned", ba.LeaveReason);
        }

        // Giao con thứ 10 hợp lệ tại trại vào hộp 0010 -> đủ 10/10, 10 mã tính nợ, xin được mốc 1
        var nextMorning = TodayVn().AddDays(1);
        f.Clock.SetUtcNow(new DateTimeOffset(nextMorning.Year, nextMorning.Month, nextMorning.Day, 7, 50, 0, Vn));
        await ScheduleAndConfirmPoAsync(client, ctx.Code, slot: "S08_10", date: nextMorning.ToString("yyyy-MM-dd"));
        var rFinal = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 1,
        }));
        var rFinalNo = rFinal.GetProperty("receiptNo").GetString()!;
        using var qcFinal = f.Client(rFinal.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var finalCrab = (await InspectCrabAsync(qcFinal, rFinalNo, ctx.BatchId, ctx.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
        var boxEv10 = await CreatePhotoAsync(ctx.BatchId, "0010", ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = finalCrab, slotCode = "0010", evidenceId = boxEv10 }));

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(1_000_000L, payables.GetProperty("netPayableVnd").GetInt64());
        var t1 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        Assert.Equal("Requested", t1.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Case04_StaleDeviceImageBeforeStockingBlocked_AndSameMessageIdIsIdempotent()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        await StockOnSiteAsync(ctx, 10, startSlot: 1);

        using var admin = f.Admin();
        var reg = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices", new
        {
            deviceCode = $"RC-BL-{f.Next()}",
            deviceType = "RailCamera",
            operatorId = ctx.Farmer.OperatorId,
            rackCode = "R01",
        }));
        var devCode = reg.GetProperty("device").GetProperty("deviceCode").GetString()!;
        var devKey = reg.GetProperty("deviceKey").GetString()!;
        using var device = f.Factory.CreateClient();
        device.DefaultRequestHeaders.Add("X-Device-Key", devKey);

        DateTimeOffset assignedAt;
        long devImgId;
        string crab10Code;
        await using (var db = f.OpenDb())
        {
            var ba10 = await db.BoxAssignments.OrderByDescending(b => b.InventoryRecordId).FirstAsync(b => b.BatchId == ctx.BatchId);
            assignedAt = ba10.AssignedAt;
            ba10.EvidenceId = null;
            await db.SaveChangesAsync();
            crab10Code = await db.CrabUnits.Where(c => c.CrabUnitId == ba10.CrabUnitId).Select(c => c.CrabCode).SingleAsync();
        }

        // Dàn đẩy ảnh hộp 0010 chụp trước khi thả 30 phút với cùng MessageId gửi 2 lần
        var msgId = Guid.NewGuid();
        var staleMeta = JsonSerializer.Serialize(new
        {
            messageId = msgId,
            deviceCode = devCode,
            deviceType = "RailCamera",
            rackCode = "R01",
            boxCode = "0010",
            tier = 1,
            column = 10,
            runId = "run-bl04",
            capturedAt = assignedAt.AddMinutes(-30),
            tofMm = 55,
            illumination = "IR850",
            exposureUs = 30000,
            gain = 6.0,
        }, Br15Fixture.Json);

        using var form1 = new MultipartFormDataContent { { new StringContent(staleMeta), "meta" } };
        var b1 = new ByteArrayContent(UniqueJpeg());
        b1.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form1.Add(b1, "image", "cam.jpg");
        var res1 = await device.PostAsync("/api/devices/ingest/box-images", form1);
        Assert.Equal(HttpStatusCode.Accepted, res1.StatusCode);

        using var form2 = new MultipartFormDataContent { { new StringContent(staleMeta), "meta" } };
        var b2 = new ByteArrayContent(UniqueJpeg());
        b2.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form2.Add(b2, "image", "cam.jpg");
        var res2 = await device.PostAsync("/api/devices/ingest/box-images", form2);
        Assert.Equal(HttpStatusCode.Conflict, res2.StatusCode);

        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.DeviceImages.CountAsync(d => d.MessageId == msgId));
            devImgId = await db.DeviceImages.Where(d => d.MessageId == msgId).Select(d => d.DeviceRecordId).SingleAsync();
            var ba10 = await db.BoxAssignments.OrderByDescending(b => b.InventoryRecordId).FirstAsync(b => b.BatchId == ctx.BatchId);
            Assert.Null(ba10.EvidenceId);
        }

        using var client = ctx.Farmer.Client(f);
        var badConfirm = await Br15Fixture.PostJson(client, $"/api/crab-units/{crab10Code}/stocking-photo", new { deviceImageId = devImgId, reason = "Gán ảnh cũ" });
        Assert.False(badConfirm.IsSuccessStatusCode);
        var blockedT1 = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blockedT1));
    }

    [Fact]
    public async Task Case05a_MortalityRejectsStockingPhotoAndAcceptsMortalityPhoto()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        var crabs = await StockOnSiteAsync(ctx, 10);
        using var client = ctx.Farmer.Client(f);

        long stockingEvId;
        await using (var db = f.OpenDb())
        {
            var cid = await db.CrabUnits.Where(c => c.CrabCode == crabs[0]).Select(c => c.CrabUnitId).SingleAsync();
            stockingEvId = (await db.BoxAssignments.SingleAsync(b => b.CrabUnitId == cid && b.LeftAt == null)).EvidenceId!.Value;
        }

        var badDeath = await Br15Fixture.PostJson(client, $"/api/crab-units/{crabs[0]}/events", new { eventType = "Died", evidenceId = stockingEvId, note = "Dùng lại ảnh thả" });
        Assert.Equal("evidence.purpose_mismatch", await Br15Fixture.ErrorCode(badDeath));

        var deathEvId = await UploadEvidenceApiAsync(client, ctx.Code, "0001", "Mortality");
        var okDeath = await Br15Fixture.PostJson(client, $"/api/crab-units/{crabs[0]}/events", new { eventType = "Died", evidenceId = deathEvId, note = "Cua chết sau thả" });
        okDeath.EnsureSuccessStatusCode();

        await using var db2 = f.OpenDb();
        var cid2 = await db2.CrabUnits.Where(c => c.CrabCode == crabs[0]).Select(c => c.CrabUnitId).SingleAsync();
        var ba = await db2.BoxAssignments.SingleAsync(b => b.CrabUnitId == cid2);
        Assert.Equal(stockingEvId, ba.EvidenceId);
        Assert.Equal("Died", ba.LeaveReason);
        var holdingRes = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/holding"));
        Assert.Equal(0, holdingRes.GetProperty("maxRestock").GetInt32());
    }

    [Fact]
    public async Task Case05b_SingleMortalityPhotoCannotBeReusedAcrossThreeCrabs()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        using var client = ctx.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;
        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 3,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var unboxed = new List<string>(3);
        for (var i = 0; i < 3; i++)
            unboxed.Add((await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId)).GetProperty("crabCode").GetString()!);

        var mortEvId = await UploadEvidenceApiAsync(client, ctx.Code, null, "Mortality");
        var r1 = await Br15Fixture.PostJson(client, $"/api/crab-units/{unboxed[0]}/events", new { eventType = "Died", evidenceId = mortEvId });
        r1.EnsureSuccessStatusCode();

        var r2 = await Br15Fixture.PostJson(client, $"/api/crab-units/{unboxed[1]}/events", new { eventType = "Died", evidenceId = mortEvId });
        Assert.Equal("evidence.already_used", await Br15Fixture.ErrorCode(r2));

        var r3 = await Br15Fixture.PostJson(client, $"/api/crab-units/{unboxed[2]}/events", new { eventType = "Died", evidenceId = mortEvId });
        Assert.Equal("evidence.already_used", await Br15Fixture.ErrorCode(r3));

        await using var db = f.OpenDb();
        Assert.Equal(1, await db.InventoryEvents.CountAsync(e => e.BatchId == ctx.BatchId && e.EventType == "Died" && e.EvidenceId == mortEvId));
    }

    [Fact]
    public async Task Case05c_MortalityOccurredAtPastOrFutureRejected()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        var crabs = await StockOnSiteAsync(ctx, 10);
        using var client = ctx.Farmer.Client(f);

        var mortEvId = await UploadEvidenceApiAsync(client, ctx.Code, "0001", "Mortality");
        var rPast = await Br15Fixture.PostJson(client, $"/api/crab-units/{crabs[0]}/events", new
        {
            eventType = "Died",
            evidenceId = mortEvId,
            occurredAt = f.Clock.GetUtcNow().AddDays(-3),
        });
        Assert.Equal("holding.invalid_occurred_at", await Br15Fixture.ErrorCode(rPast));

        var rFuture = await Br15Fixture.PostJson(client, $"/api/crab-units/{crabs[0]}/events", new
        {
            eventType = "Died",
            evidenceId = mortEvId,
            occurredAt = f.Clock.GetUtcNow().AddHours(1),
        });
        Assert.Equal("holding.invalid_occurred_at", await Br15Fixture.ErrorCode(rFuture));

        await using var db = f.OpenDb();
        Assert.Equal(10, await db.CrabUnits.CountAsync(c => c.BatchId == ctx.BatchId && c.InventoryStatus == "Holding"));
    }

    [Fact]
    public async Task Case06_RequireOnSiteBlocksDirectApprove_AndRemoteVerifyVisitDoesNotUnlockMidCycle()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await StockOnSiteAsync(ctx, 8, startSlot: 1);

        using var client = ctx.Farmer.Client(f);
        var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;
        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 1,
            inspectionMode = "Remote",
        }));
        var remNo = rRemote.GetProperty("receiptNo").GetString()!;
        var ev1 = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var remIntake = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/remote-intake", new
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
            intakeEvidenceId = ev1,
        }));
        var crab9 = remIntake.GetProperty("crabCode").GetString()!;
        var sub = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new { }));
        using var qc = f.Client(sub.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var onSiteReq = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "RequireOnSite", note = "Cần kiểm thực địa" }));
        Assert.Equal("Flagged", onSiteReq.GetProperty("status").GetString());
        Assert.Equal("OnSiteRequired", onSiteReq.GetProperty("remoteFlagReason").GetString());

        var approveBlocked = await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "Approve", note = "Duyệt luôn" });
        Assert.False(approveBlocked.IsSuccessStatusCode);

        long svAssignId;
        long svQcId;
        await using (var db = f.OpenDb())
        {
            var sv = await db.QcAssignments.AsNoTracking().SingleAsync(a => a.BatchId == ctx.BatchId && a.AssignmentKind == QcAssignmentKinds.SiteVisit && a.TargetType == "GoodsReceipt");
            svAssignId = sv.QcRecordId;
            svQcId = sv.QcUserId;
        }
        var visitReport = await SubmitSiteVisitAsync(ctx.Code, "0001,0002", 2, svAssignId);
        Assert.Equal("RemoteVerify", visitReport.GetProperty("visitPurpose").GetString());

        // Sau SiteVisit RemoteVerify -> QC phụ trách phiếu duyệt nhập tồn; đến ngày giữa vụ vẫn không mở Mốc 2 nếu thiếu biên bản MidCycle
        var doneOnSite = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "Approve", note = "Đã kiểm thực địa đạt" }));
        Assert.Equal("Completed", doneOnSite.GetProperty("status").GetString());
        var ev9 = await CreatePhotoAsync(ctx.BatchId, "0009", ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab9, slotCode = "0009", evidenceId = ev9 }));

        var nextMorning06 = TodayVn().AddDays(1);
        f.Clock.SetUtcNow(new DateTimeOffset(nextMorning06.Year, nextMorning06.Month, nextMorning06.Day, 7, 50, 0, Vn));
        await ScheduleAndConfirmPoAsync(client, ctx.Code, slot: "S08_10", date: nextMorning06.ToString("yyyy-MM-dd"));
        var rLast = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 1,
        }));
        var rLastNo = rLast.GetProperty("receiptNo").GetString()!;
        using var qcLast = f.Client(rLast.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crab10 = (await InspectCrabAsync(qcLast, rLastNo, ctx.BatchId, ctx.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
        var ev10 = await CreatePhotoAsync(ctx.BatchId, "0010", ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab10, slotCode = "0010", evidenceId = ev10 }));
        await ReleaseTranche1Async(ctx);

        await ConfigureThresholdsAsync(client, ctx.Code);
        for (var d = 0; d < 10; d++)
        {
            await RecordLogAsync(client, ctx.Code);
            f.Clock.Advance(TimeSpan.FromDays(1));
        }
        await RecordLogAsync(client, ctx.Code);
        await SeedRecentBoxEvidenceAsync(ctx.BatchId, ctx.Farmer.OperatorId, 10, f.Clock.GetUtcNow().AddMinutes(-30));

        var blockedT2 = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blockedT2));
    }

    [Fact]
    public async Task Case07a_ShortRemoteSubmitRequiresConfirmationAndRecordsShortage()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        await StockOnSiteAsync(ctx, 32, startSlot: 1);

        using var client = ctx.Farmer.Client(f);
        var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;
        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 4,
            inspectionMode = "Remote",
        }));
        var remNo = rRemote.GetProperty("receiptNo").GetString()!;
        var ev1 = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var remIntake = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/remote-intake", new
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
            intakeEvidenceId = ev1,
        }));
        var crab9 = remIntake.GetProperty("crabCode").GetString()!;

        var unconfirmed = await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new { });
        Assert.Equal("sourcing.short_delivery_confirmation_required", await Br15Fixture.ErrorCode(unconfirmed));

        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new
        {
            confirmedDeliveredCount = 1,
            shortDeliveryReason = "Vựa chỉ giao được 1 con trong chuyến này",
        }));
        using var qc = f.Client(submitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "Approve", note = "OK" }));

        var poAfter = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders"));
        Assert.Equal(7, poAfter[0].GetProperty("shortageCount").GetInt32());
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var remotePayable = payables.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().Single(p => p.GetProperty("receiptNo").GetString() == remNo);
        Assert.Equal(100_000L, remotePayable.GetProperty("principalAmountVnd").GetInt64());
    }

    [Fact]
    public async Task Case07b_RetakeLocksRemoteList_AllowsRetakePhoto_BlocksLateNewCrabs()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        using var client = ctx.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 36,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        var repDate = TodayVn().AddDays(1);
        await using (var db = f.OpenDb())
        {
            var poRow = await db.ProcurementOrders.SingleAsync(x => x.PoNo == poNo);
            poRow.ScheduleStatus = "Confirmed";
            poRow.SchedulePurpose = "Replacement";
            poRow.ScheduledDate = repDate;
            poRow.ScheduledSlotCode = "S10_12";
            await db.SaveChangesAsync();
        }

        var rRep = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 1,
            inspectionMode = "Remote",
        }));
        var remNo = rRep.GetProperty("receiptNo").GetString()!;
        var ev1 = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var remIntake = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/remote-intake", new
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
            intakeEvidenceId = ev1,
        }));
        var crab9 = remIntake.GetProperty("crabCode").GetString()!;
        var sub = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new { }));
        using var qcRem = f.Client(sub.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var retakeReq = await Br15Fixture.Body(await Br15Fixture.PostJson(qcRem, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "RequestRetake", note = "Mờ số cân" }));
        Assert.Equal("Flagged", retakeReq.GetProperty("status").GetString());
        Assert.Equal("RetakeRequired", retakeReq.GetProperty("remoteFlagReason").GetString());
        Assert.NotEqual(JsonValueKind.Null, retakeReq.GetProperty("remoteListLockedAt").ValueKind);

        f.Clock.Advance(TimeSpan.FromHours(25));

        var lateEv = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var addOld = await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/remote-intake", new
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
            intakeEvidenceId = lateEv,
        });
        Assert.Equal("sourcing.remote_list_locked", await Br15Fixture.ErrorCode(addOld));

        var grId = await f.OpenDb().GoodsReceipts.Where(g => g.ReceiptNo == remNo).Select(g => g.SupplyRecordId).SingleAsync();
        await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "Retake", grId);
        var resubmitOk = await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new { });
        resubmitOk.EnsureSuccessStatusCode();
        // QC duyệt phiếu bù 1 con (từ ảnh retake) -> GR đóng, PO vẫn còn thiếu 3 con và đã quá hạn bù
        var subAfterRetake = await Br15Fixture.Body(resubmitOk);
        using var qcApproveRetake = f.Client(subAfterRetake.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qcApproveRetake, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "Approve", note = "Ảnh chụp lại đạt" }));

        var lateNewGr = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 3,
        });
        Assert.Equal("sourcing.replacement_overdue", await Br15Fixture.ErrorCode(lateNewGr));
    }

    [Fact]
    public async Task Case08_AdminLateExtensionEnforcesExactBoundary_ZeroSecondPassAndOneSecondFail()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 36,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await InspectCrabAsync(qc1, r1No, ctx.BatchId, ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        f.Clock.Advance(TimeSpan.FromHours(25));
        var dLate = TodayVn();
        var newDue = new DateTimeOffset(dLate.Year, dLate.Month, dLate.Day, 18, 0, 0, Vn);
        using var admin2 = f.Admin();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin2, $"/api/admin/procurement-orders/{poNo}/shortage-resolution", new
        {
            decision = "ApproveLateDelivery",
            reason = "Xe vận chuyển trễ đã xác nhận đến cuối ca chiều",
            lateDeliveryDueAt = newDue,
        }));
        await ScheduleAndConfirmPoAsync(client, ctx.Code, slot: "S16_18", date: dLate.ToString("yyyy-MM-dd"));

        // Ca 08: Mở GR1 trước hạn, qua hạn 1 giây mới ghi nhận giao (chặn cả trực tiếp lẫn từ xa); mở GR2 & ghi nhận đúng hạn newDue (0 giây trễ) -> đạt
        var rExpiredOnSite = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 2,
        }));
        var rExpiredNo = rExpiredOnSite.GetProperty("receiptNo").GetString()!;
        using var qcLate = f.Client(rExpiredOnSite.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        f.Clock.SetUtcNow(newDue.AddSeconds(1));
        var evOnSite = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var pastOnSite = await Br15Fixture.PostJson(qcLate, $"/api/goods-receipts/{rExpiredNo}/inspections", new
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
            intakeEvidenceId = evOnSite,
            externalScaleReason = "Trễ 1 giây",
        });
        Assert.Equal("sourcing.replacement_overdue", await Br15Fixture.ErrorCode(pastOnSite));

        // Quay lại trước hạn mở GR từ xa (đã đủ ngưỡng 80% trực tiếp ở 36/40), rồi tới newDue + 1s mới ghi -> cũng chặn
        f.Clock.SetUtcNow(newDue.AddMinutes(-5));
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rExpiredNo}/cancel", new { reason = "Thử GR khác" }));
        var rRemOpen = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 2,
            inspectionMode = "Remote",
        }));
        var rRemNo = rRemOpen.GetProperty("receiptNo").GetString()!;
        f.Clock.SetUtcNow(newDue.AddSeconds(1));
        var evRem = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var pastRemote = await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rRemNo}/remote-intake", new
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
            intakeEvidenceId = evRem,
        });
        Assert.Equal("sourcing.replacement_overdue", await Br15Fixture.ErrorCode(pastRemote));

        // Thử đúng mốc newDue (0 giây trễ): ghi nhận thành công
        f.Clock.SetUtcNow(newDue);
        var atBoundary = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rRemNo}/remote-intake", new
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
            intakeEvidenceId = evRem,
        }));
        // Remote intake hợp lệ trả conclusion="Hold" (chờ QC xác nhận) và inventoryStatus="PendingVerification"
        Assert.Equal("Hold", atBoundary.GetProperty("conclusion").GetString());
        Assert.Equal("PendingVerification", atBoundary.GetProperty("crabInventoryStatus").GetString());
    }

    [Fact]
    public async Task Case09_AdminInfeasibleConflictsWithPendingRemoteReview_AndBlocksReopenByOldReview()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        await StockOnSiteAsync(ctx, 36);

        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;

        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 4,
            inspectionMode = "Remote",
        }));
        var remNo = rRemote.GetProperty("receiptNo").GetString()!;
        for (var i = 0; i < 4; i++)
        {
            var ev = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/remote-intake", new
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
                intakeEvidenceId = ev,
            }));
        }
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new { }));
        using var qc = f.Client(submitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        f.Clock.Advance(TimeSpan.FromHours(25));
        var infeasibleEarly = await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution", new
        {
            decision = "EscalateInfeasible",
            reason = "Vựa báo hết hàng",
        });
        Assert.Equal("sourcing.shortage_covered_by_pending_qc", await Br15Fixture.ErrorCode(infeasibleEarly));

        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "Reject", note = "Huỷ giao bù" }));
        var infeasibleOk = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution", new
        {
            decision = "EscalateInfeasible",
            reason = "Không thể giao bù thêm",
        }));
        Assert.Equal("InfeasibleEscalated", infeasibleOk.GetProperty("shortageIncidentStatus").GetString());

        var adminCloseBlocked = await Br15Fixture.PostJson(admin, $"/api/admin/goods-receipts/{remNo}/admin-close", new { action = "Cancel", reason = "Thử đóng lại" });
        Assert.False(adminCloseBlocked.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Case10_CheckInWindowAndExpiredSlotEnforced_At0729_0730_0959_1000()
    {
        ResetClock(hourVn: 7, minuteVn: 29, day: 16);
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        using var client = ctx.Farmer.Client(f);
        var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/sourcing-preview"));
        var poNo = preview.GetProperty("existingPoNo").GetString()!;
        var targetDate = TodayVn().AddDays(2);

        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{poNo}/schedule")
        {
            Content = JsonContent.Create(new
            {
                scheduledDate = targetDate.ToString("yyyy-MM-dd"),
                scheduledSlotCode = "S08_10",
                siteId = preview.GetProperty("receivingSiteId").GetInt64(),
                expectedScheduleVersion = preview.GetProperty("scheduleVersion").GetInt32(),
                idempotencyKey = $"case10-{Guid.NewGuid():N}",
            }, options: Br15Fixture.Json),
        };
        await Br15Fixture.Body(await client.SendAsync(req));
        await AcceptScheduleAsync(poNo, checkIn: false);

        long assignId;
        long qcId;
        await using (var db = f.OpenDb())
        {
            var a = await db.QcAssignments.AsNoTracking().SingleAsync(x => x.BatchId == ctx.BatchId && x.TargetType == "ProcurementOrder");
            assignId = a.QcRecordId;
            qcId = a.QcUserId;
        }
        using var qc = f.Client(qcId, Roles.QcInspector);

        var tooEarlyDays = await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{assignId}/check-in", new { });
        Assert.Equal("sourcing.checkin_too_early", await Br15Fixture.ErrorCode(tooEarlyDays));

        f.Clock.SetUtcNow(new DateTimeOffset(targetDate.Year, targetDate.Month, targetDate.Day, 7, 29, 0, Vn));
        Assert.Equal("sourcing.checkin_too_early", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{assignId}/check-in", new { })));

        f.Clock.SetUtcNow(new DateTimeOffset(targetDate.Year, targetDate.Month, targetDate.Day, 10, 0, 0, Vn));
        Assert.Equal("sourcing.schedule_window_passed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{assignId}/check-in", new { })));

        f.Clock.SetUtcNow(new DateTimeOffset(targetDate.Year, targetDate.Month, targetDate.Day, 7, 30, 0, Vn));
        var ok0730 = await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{assignId}/check-in", new { });
        ok0730.EnsureSuccessStatusCode();

        f.Clock.SetUtcNow(new DateTimeOffset(targetDate.Year, targetDate.Month, targetDate.Day, 9, 59, 0, Vn));
        var grOk = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = targetDate,
            declaredCount = 5,
        }));
        var grOkNo = grOk.GetProperty("receiptNo").GetString()!;
        Assert.Equal("Inspecting", grOk.GetProperty("status").GetString());
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{grOkNo}/cancel", new { reason = "Huỷ để thử hết ca" }));

        f.Clock.SetUtcNow(new DateTimeOffset(targetDate.AddDays(2).Year, targetDate.AddDays(2).Month, targetDate.AddDays(2).Day, 10, 0, 0, Vn));
        var lateGr = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = targetDate,
            declaredCount = 5,
        });
        Assert.Equal("sourcing.schedule_window_passed", await Br15Fixture.ErrorCode(lateGr));
    }

    [Fact]
    public async Task Case11_ExpiredInitialDeliveryDateRecoveryAndAdminReschedule_KeepsSinglePoAndTerms()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        var preview1 = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/sourcing-preview"));
        var poNo = preview1.GetProperty("existingPoNo").GetString()!;

        var origDate = DateOnly.Parse(preview1.GetProperty("expectedDeliveryDate").GetString()!);
        f.Clock.SetUtcNow(new DateTimeOffset(origDate.AddDays(1).Year, origDate.AddDays(1).Month, origDate.AddDays(1).Day, 9, 0, 0, Vn));

        var previewExpired = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/sourcing-preview"));
        Assert.True(previewExpired.GetProperty("isInitialDeliveryDateExpired").GetBoolean());

        var noReasonBlocked = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = origDate.ToString("yyyy-MM-dd"),
            scheduledSlotCode = "S10_12",
            expectedScheduleVersion = previewExpired.GetProperty("scheduleVersion").GetInt32(),
        });
        Assert.False(noReasonBlocked.IsSuccessStatusCode);

        var newDate = origDate.AddDays(3);
        var resched = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reschedule-initial-delivery", new
        {
            newExpectedDeliveryDate = newDate,
            scheduledSlotCode = "S08_10",
            reason = "Gia hạn ngày giao đợt đầu do ngập tuyến",
        }));
        Assert.Equal(poNo, resched.GetProperty("poNo").GetString());
        Assert.Equal(40, resched.GetProperty("quantity").GetInt32());
        Assert.Equal(250_000L, resched.GetProperty("unitPrice").GetInt64());
        Assert.Equal(1, await f.OpenDb().ProcurementOrders.CountAsync(p => p.BatchId == ctx.BatchId));
    }

    [Fact]
    public async Task Case12_CreditNoteCannotExceedPrincipalOrConcurrentOverReduce()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        await StockOnSiteAsync(ctx, 10);

        using var client = ctx.Farmer.Client(f);
        // Chính sách công nợ mới: Admin lập giảm trừ, một Admin khác duyệt.
        using var admin = f.Admin();
        using var reviewer = f.Client(await f.CreateUserAsync("Admin duyệt Case12", Roles.PlatformAdmin), Roles.PlatformAdmin);
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var payableId = payables.GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("payableId").GetInt64();

        async Task<HttpResponseMessage> CreateCreditNoteAsync(long amount)
        {
            using var form = new MultipartFormDataContent
            {
                { new StringContent("CreditNoteReduction"), "adjustmentKind" },
                { new StringContent("Giảm trừ kiểm tra giới hạn"), "reason" },
                { new StringContent(amount.ToString()), "amountVnd" },
            };
            return await admin.PostAsync($"/api/supplier-payables/{payableId}/adjustments", form);
        }

        Assert.Equal("payable.reduction_exceeds_principal", await Br15Fixture.ErrorCode(await CreateCreditNoteAsync(1_200_000L)));

        var createdConcurrent = await Task.WhenAll(CreateCreditNoteAsync(600_000L), CreateCreditNoteAsync(600_000L));
        Assert.Equal(1, createdConcurrent.Count(r => r.IsSuccessStatusCode));
        var okAdj = await Br15Fixture.Body(createdConcurrent.Single(r => r.IsSuccessStatusCode));
        var id1 = okAdj.GetProperty("adjustmentId").GetInt64();
        (await Br15Fixture.PostJson(reviewer, $"/api/admin/supplier-adjustments/{id1}/review", new { decision = "Approve", note = "Duyệt 1" })).EnsureSuccessStatusCode();

        var after = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(400_000L, after.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(400_000L, after.GetProperty("totalRemainingVnd").GetInt64());
        var status = after.GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("status").GetString();
        Assert.NotEqual("Paid", status);
    }

    [Fact]
    public async Task CaseD1_ShortageAt1700_0700NextDayFor08_10_IsUrgentEscalatedNotAutoConfirmed()
    {
        ResetClock(hourVn: 14, minuteVn: 30, day: 16);
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        using var client = ctx.Farmer.Client(f);
        var previewD1 = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/sourcing-preview"));
        var d1Date = previewD1.GetProperty("expectedDeliveryDate").GetString()!;
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code, slot: "S16_18", date: d1Date);
        var poNo = po.GetProperty("poNo").GetString()!;

        var schedDay = DateOnly.Parse(d1Date);
        f.Clock.SetUtcNow(new DateTimeOffset(schedDay.Year, schedDay.Month, schedDay.Day, 17, 0, 0, Vn));
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 35,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 35; i++)
            await InspectCrabAsync(qc, r1No, ctx.BatchId, ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 5 con lúc 17h" }));

        var nextDay = schedDay.AddDays(1);
        f.Clock.SetUtcNow(new DateTimeOffset(nextDay.Year, nextDay.Month, nextDay.Day, 7, 0, 0, Vn));
        var poCur = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders"));
        var curVer = poCur[0].GetProperty("scheduleVersion").GetInt32();
        var urgentSched = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = nextDay.ToString("yyyy-MM-dd"),
            scheduledSlotCode = "S08_10",
            expectedScheduleVersion = curVer,
        }));
        Assert.Equal("WaitingForQc", urgentSched.GetProperty("scheduleStatus").GetString());
        Assert.Equal("UrgentWindow", urgentSched.GetProperty("scheduleWaitingReason").GetString());
    }

    [Fact]
    public async Task CaseD2_RemoteReplacementSubmittedOnTimeApprovedAfter25h_StillOnTime_AndSharesCommonDueDate()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        await StockOnSiteAsync(ctx, 36);

        using var client = ctx.Farmer.Client(f);
        var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;
        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 4,
            inspectionMode = "Remote",
        }));
        var remNo = rRemote.GetProperty("receiptNo").GetString()!;
        for (var i = 0; i < 4; i++)
        {
            var ev = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/remote-intake", new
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
                intakeEvidenceId = ev,
            }));
        }
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{remNo}/submit-remote", new { }));

        // Còn 4 con chờ duyệt thì chưa chốt hạn trả cho phiếu 36 con đã nhận trước.
        var whilePending = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal("Provisional", whilePending.GetProperty("dueDateStatus").GetString());
        Assert.Equal(JsonValueKind.Null, whilePending.GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("effectiveDueDate").ValueKind);

        f.Clock.Advance(TimeSpan.FromHours(25));
        using var qc = f.Client(submitted.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{remNo}/remote-review", new { decision = "Approve", note = "Duyệt sau 25h" }));
        Assert.Equal("Completed", approved.GetProperty("status").GetString());

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var items = payables.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal(4_000_000L, payables.GetProperty("netPayableVnd").GetInt64());
        // Hai phiếu dùng chung một hạn: 7 ngày kể từ ngày duyệt đủ 40 con, không phải ngày nộp ảnh.
        var commonDue = TodayVn().AddDays(7).ToString("yyyy-MM-dd");
        Assert.Equal("Locked", payables.GetProperty("dueDateStatus").GetString());
        Assert.Equal(commonDue, payables.GetProperty("commonEffectiveDueDate").GetString());
        Assert.All(items, i => Assert.Equal(commonDue, i.GetProperty("effectiveDueDate").GetString()));
    }

    // ==================== 12 CA BỔ SUNG PHƯƠNG ÁN A (A1..A12) ====================

    [Fact]
    public async Task CaseA1_36Day1_4Day2_KeepsT0AnchoredOnDay1_ThroughMovesAndLateImages()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        var day1Crabs = await StockOnSiteAsync(ctx, 36, startSlot: 1);
        using var client = ctx.Farmer.Client(f);
        var t0Day1 = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/holding"))).GetProperty("stockedAt").GetDateTimeOffset();

        var nextMorningA1 = TodayVn().AddDays(1);
        f.Clock.SetUtcNow(new DateTimeOffset(nextMorningA1.Year, nextMorningA1.Month, nextMorningA1.Day, 7, 50, 0, Vn));
        await ScheduleAndConfirmPoAsync(client, ctx.Code, slot: "S08_10", date: nextMorningA1.ToString("yyyy-MM-dd"));
        var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 4,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
        {
            var c = (await InspectCrabAsync(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
            var slot = (37 + i).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = c, slotCode = slot, evidenceId = ev }));
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{day1Crabs[0]}/move", new { slotCode = "0045", reason = "Kiểm tra A1" }));

        var holding = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/holding"));
        var stockedAt = holding.GetProperty("stockedAt").GetDateTimeOffset();
        Assert.Equal(t0Day1.ToOffset(Vn).Date, stockedAt.ToOffset(Vn).Date);
    }

    [Fact]
    public async Task CaseA2_MidCycleExactBoundaries_20_30_31DaysAndVnMidnight()
    {
        foreach (var days in new[] { 20, 30, 31 })
        {
            ResetClock(hourVn: 23, minuteVn: 55, day: 16);
            var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: days, feedVnd: 400_000L, utilitiesVnd: 600_000L);
            await StockOnSiteAsync(ctx, 10);
            await ReleaseTranche1Async(ctx);
            await CompleteM1PayoutAndPayablesAsync(ctx);
            using var client = ctx.Farmer.Client(f);
            await ConfigureThresholdsAsync(client, ctx.Code);

            await using var db = f.OpenDb();
            var h = await db.HoldingOperations.AsNoTracking().SingleAsync(x => x.BatchId == ctx.BatchId);
            var eligibleAt = h.StockedAt.AddHours(days * 12L);

            while (f.Clock.GetUtcNow().ToOffset(Vn).Date <= eligibleAt.ToOffset(Vn).Date)
            {
                await RecordLogAsync(client, ctx.Code);
                f.Clock.Advance(TimeSpan.FromDays(1));
            }
            f.Clock.SetUtcNow(eligibleAt.AddSeconds(-1));
            var earlySv = await PostSiteVisitReportAsync(ctx.Code, "0001,0002", 2);
            Assert.Equal("sitevisit.before_mid_cycle", await Br15Fixture.ErrorCode(earlySv));
            var blockedBefore = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
            Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blockedBefore));

            f.Clock.SetUtcNow(eligibleAt);
            await SeedRecentBoxEvidenceAsync(ctx.BatchId, ctx.Farmer.OperatorId, 10, eligibleAt.AddMinutes(-30));
            await SubmitSampledSiteVisitAsync(ctx.Code);
            var okAtBoundary = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
            okAtBoundary.EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task CaseA3_ConcurrentFirstTwoBoxesCreateSingleHoldingAndSingleOpenLog()
    {
        ResetClock();
        var ctx2 = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        using var client2 = ctx2.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client2, ctx2.Code);
        var poNo = po.GetProperty("poNo").GetString()!;
        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(client2, $"/api/procurement-orders/{poNo}/receipts", new { originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 2 }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var c1 = (await InspectCrabAsync(qc, rNo, ctx2.BatchId, ctx2.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
        var c2 = (await InspectCrabAsync(qc, rNo, ctx2.BatchId, ctx2.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
        var ev1 = await CreatePhotoAsync(ctx2.BatchId, "0001", ctx2.Farmer.OperatorId);
        var ev2 = await CreatePhotoAsync(ctx2.BatchId, "0002", ctx2.Farmer.OperatorId);

        using var ca = ctx2.Farmer.Client(f);
        using var cb = ctx2.Farmer.Client(f);
        var t1 = Br15Fixture.PostJson(ca, $"/api/batches/{ctx2.Code}/box-assignments", new { crabCode = c1, slotCode = "0001", evidenceId = ev1 });
        var t2 = Br15Fixture.PostJson(cb, $"/api/batches/{ctx2.Code}/box-assignments", new { crabCode = c2, slotCode = "0002", evidenceId = ev2 });
        var responses = await Task.WhenAll(t1, t2);
        Assert.All(responses, res => res.EnsureSuccessStatusCode());

        await using var db = f.OpenDb();
        Assert.Equal(1, await db.HoldingOperations.CountAsync(h => h.BatchId == ctx2.BatchId));
        Assert.Equal(2, await db.BoxAssignments.CountAsync(b => b.BatchId == ctx2.BatchId));
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.ActionType == "start_holding" && a.EntityId == ctx2.BatchId));
    }

    [Fact]
    public async Task CaseA4_ProvisionalAndDeadFirstCrabT0Handling()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        await StockOnSiteAsync(ctx, 8, startSlot: 1);

        DateTimeOffset origT0;
        string deadCrab;
        await using (var db = f.OpenDb())
        {
            var holding = await db.HoldingOperations.AsNoTracking().SingleAsync(h => h.BatchId == ctx.BatchId);
            origT0 = holding.StockedAt;
            deadCrab = await db.CrabUnits.Where(c => c.BatchId == ctx.BatchId).OrderBy(c => c.CrabUnitId).Select(c => c.CrabCode).FirstAsync();
        }
        using var client = ctx.Farmer.Client(f);
        f.Clock.Advance(TimeSpan.FromDays(2));
        var mortEv = await UploadEvidenceApiAsync(client, ctx.Code, "0001", "Mortality");
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{deadCrab}/events", new { eventType = "Died", evidenceId = mortEv }));

        var afterHolding = await f.OpenDb().HoldingOperations.AsNoTracking().SingleAsync(h => h.BatchId == ctx.BatchId);
        Assert.Equal(origT0, afterHolding.StockedAt);
    }

    [Fact]
    public async Task CaseA5_80PercentFundingUses32Target_RequiresStockingPhotosOrValidException()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 32, slots: 45);
        await StockOnSiteAsync(ctx, 29, startSlot: 1);

        using var client = ctx.Farmer.Client(f);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));

        var nextMorning06 = TodayVn().AddDays(1);
        f.Clock.SetUtcNow(new DateTimeOffset(nextMorning06.Year, nextMorning06.Month, nextMorning06.Day, 7, 50, 0, Vn));
        await ScheduleAndConfirmPoAsync(client, ctx.Code, slot: "S08_10", date: nextMorning06.ToString("yyyy-MM-dd"));
        var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 3,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var lastCrab = "";
        for (var i = 0; i < 3; i++)
        {
            lastCrab = (await InspectCrabAsync(qc2, r2No, ctx.BatchId, ctx.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
            var slot = (30 + i).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = lastCrab, slotCode = slot, evidenceId = ev }));
        }
        await using (var db = f.OpenDb())
        {
            var lastId = await db.CrabUnits.Where(c => c.CrabCode == lastCrab).Select(c => c.CrabUnitId).SingleAsync();
            var lastBa = await db.BoxAssignments.SingleAsync(b => b.CrabUnitId == lastId);
            lastBa.EvidenceId = null;
            await db.SaveChangesAsync();
        }

        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));

        var okEv32 = await UploadEvidenceApiAsync(client, ctx.Code, "0032", null);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{lastCrab}/stocking-photo", new { evidenceId = okEv32, reason = "Bổ sung ảnh thả hợp lệ cho hộp 0032" }));
        var req1 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        Assert.Equal("Requested", req1.GetProperty("status").GetString());
    }

    [Fact]
    public async Task CaseA6_MidCycleBlocksMissingLog_WrongBatchEvidence_FlaggedEvidence_AndReVerifyOnRelease()
    {
        ResetClock();
        // Phần 1: Thiếu nhật ký 1 ngày -> chặn mở mốc 2 dù đã thăm trại
        var ctxMiss = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await StockOnSiteAsync(ctxMiss, 10);
        await ReleaseTranche1Async(ctxMiss);
        using var cMiss = ctxMiss.Farmer.Client(f);
        await ConfigureThresholdsAsync(cMiss, ctxMiss.Code);
        for (var d = 0; d <= 10; d++)
        {
            if (d != 5) await RecordLogAsync(cMiss, ctxMiss.Code);
            if (d < 10) f.Clock.Advance(TimeSpan.FromDays(1));
        }
        await SeedRecentBoxEvidenceAsync(ctxMiss.BatchId, ctxMiss.Farmer.OperatorId, 10, f.Clock.GetUtcNow().AddMinutes(-30));
        await SubmitSampledSiteVisitAsync(ctxMiss.Code);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await cMiss.PostAsync($"/api/batches/{ctxMiss.Code}/tranches/2/request", null)));

        // Phần 2: Đủ nhật ký + bằng chứng + thăm trại -> xin được mốc 2; gắn cờ sau khi xin phải chặn tại duyệt
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await StockOnSiteAsync(ctx, 10);
        await ReleaseTranche1Async(ctx);
        await CompleteM1PayoutAndPayablesAsync(ctx);

        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        await ConfigureThresholdsAsync(client, ctx.Code);
        for (var d = 0; d <= 10; d++)
        {
            await RecordLogAsync(client, ctx.Code);
            if (d < 10) f.Clock.Advance(TimeSpan.FromDays(1));
        }
        await SeedRecentBoxEvidenceAsync(ctx.BatchId, ctx.Farmer.OperatorId, 10, f.Clock.GetUtcNow().AddMinutes(-30));
        await SubmitSampledSiteVisitAsync(ctx.Code);
        var req2 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null));
        var t2Id = req2.GetProperty("trancheId").GetInt64();

        await using (var db = f.OpenDb())
        {
            var ev = await db.Evidences.FirstAsync(e => e.BatchId == ctx.BatchId);
            ev.ReviewStatus = "Flagged";
            await db.SaveChangesAsync();
        }
        var relBlocked = await admin.PostAsync($"/api/admin/tranches/{t2Id}/release", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(relBlocked));
    }

    [Fact]
    public async Task CaseA7_44OnSiteChecksWith4SwapsYields40AcceptedAndOnePayable4000000()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        using var client = ctx.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;
        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 40,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        for (var i = 0; i < 36; i++)
            await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m);

        var rejIds = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            var rej = await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m, twoClaws: false);
            rejIds.Add(rej.GetProperty("inspectionId").GetInt64());
        }
        foreach (var rid in rejIds)
            await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, 400m, twoClaws: true, replacesId: rid);

        var dupEv = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "ScaleTicket");
        var dupReplace = await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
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
            replacesInspectionId = rejIds[0],
            intakeEvidenceId = dupEv,
            externalScaleReason = "Đổi trùng",
        });
        Assert.False(dupReplace.IsSuccessStatusCode);

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var list = payables.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().ToList();
        Assert.Single(list);
        Assert.Equal(4_000_000L, payables.GetProperty("netPayableVnd").GetInt64());
    }

    [Fact]
    public async Task CaseA8_InfeasibleShortageKeepsHoldingAndBlocksTranche1()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50);
        await StockOnSiteAsync(ctx, 36);

        f.Clock.Advance(TimeSpan.FromHours(25));
        using var admin = f.Admin();
        var poNo = await f.OpenDb().ProcurementOrders.Where(p => p.BatchId == ctx.BatchId).Select(p => p.PoNo).SingleAsync();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution", new
        {
            decision = "EscalateInfeasible",
            reason = "Vựa xác nhận hết nguồn",
        }));

        using var client = ctx.Farmer.Client(f);
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(3_600_000L, payables.GetProperty("netPayableVnd").GetInt64());

        await ConfigureThresholdsAsync(client, ctx.Code);
        await RecordLogAsync(client, ctx.Code);
        var t1Blocked = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(t1Blocked));

        await using var db = f.OpenDb();
        var b = await db.Batches.SingleAsync(x => x.BatchId == ctx.BatchId);
        Assert.Equal("InProduction", b.Status);
        Assert.Equal(40, b.SeedQuantity);
    }

    [Fact]
    public async Task CaseA9_ConcurrentApproveOrRetry_ProducesOnlyOnePayableAndOnePayout()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        await StockOnSiteAsync(ctx, 10);

        using var c1 = ctx.Farmer.Client(f);
        using var c2 = ctx.Farmer.Client(f);
        var res = await Task.WhenAll(
            c1.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null),
            c2.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        Assert.Equal(1, res.Count(r => r.IsSuccessStatusCode));

        var tid = await f.OpenDb().DisbursementTranches.Where(t => t.BatchId == ctx.BatchId && t.TrancheNo == 1).Select(t => t.PaymentRecordId).SingleAsync();
        using var a1 = f.Admin();
        using var a2 = f.Admin();
        var rel = await Task.WhenAll(
            a1.PostAsync($"/api/admin/tranches/{tid}/release", null),
            a2.PostAsync($"/api/admin/tranches/{tid}/release", null));
        Assert.Equal(1, rel.Count(r => r.IsSuccessStatusCode));

        await using var db = f.OpenDb();
        Assert.Equal(1, await db.PaymentInstructions.CountAsync(p => p.BatchAccount.BatchId == ctx.BatchId));
        Assert.Equal(1, await db.SupplierPayables.CountAsync(p => p.BatchId == ctx.BatchId));
    }

    [Fact]
    public async Task CaseA10_QcReassignmentBlocksOldQcCheckInAndStaleScheduleVersion()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        var qc2Id = await f.CreateUserAsync($"QC Reassign {f.Next()}", Roles.QcInspector);
        using var client = ctx.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code, checkIn: false);
        var poNo = po.GetProperty("poNo").GetString()!;

        long oldAssignId;
        long oldQcId;
        int curVer;
        await using (var db = f.OpenDb())
        {
            var a = await db.QcAssignments.AsNoTracking().SingleAsync(x => x.BatchId == ctx.BatchId && x.TargetType == "ProcurementOrder" && x.Status == "Assigned");
            oldAssignId = a.QcRecordId;
            oldQcId = a.QcUserId;
            curVer = (await db.ProcurementOrders.AsNoTracking().SingleAsync(x => x.PoNo == poNo)).ScheduleVersion;
        }

        var staleRes = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = po.GetProperty("scheduledDate").GetString(),
            scheduledSlotCode = "S10_12",
            expectedScheduleVersion = curVer - 1,
        });
        Assert.Equal(HttpStatusCode.Conflict, staleRes.StatusCode);

        using var admin = f.Admin();
        var targetQc = oldQcId == qc2Id ? await f.CreateUserAsync($"QC Reassign Alt {f.Next()}", Roles.QcInspector) : qc2Id;
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reassign-qc", new
        {
            qcUserId = targetQc,
            reason = "Đổi QC phụ trách ca",
        }));

        using var oldQc = f.Client(oldQcId, Roles.QcInspector);
        var oldCheckIn = await Br15Fixture.PostJson(oldQc, $"/api/qc/assignments/{oldAssignId}/check-in", new { });
        Assert.False(oldCheckIn.IsSuccessStatusCode);
    }

    [Fact]
    public async Task CaseA11_DelayedCameraImageAfterCrabMoveDoesNotBindNewCrab_ManualAuditFallbackAllowed()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        using var client = ctx.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;
        var r = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 2,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crab1 = (await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
        var crab2 = (await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId)).GetProperty("crabCode").GetString()!;
        var ev1 = await CreatePhotoAsync(ctx.BatchId, "0001", ctx.Farmer.OperatorId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab1, slotCode = "0001", evidenceId = ev1 }));

        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{crab1}/move", new { slotCode = "0005", reason = "Đổi hộp" }));

        var oldCapturedAt = f.Clock.GetUtcNow().AddMinutes(-45);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab2, slotCode = "0001", evidenceId = (long?)null }));
        using var admin = f.Admin();
        var reg = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices", new
        {
            deviceCode = $"RC-A11-{f.Next()}",
            deviceType = "RailCamera",
            operatorId = ctx.Farmer.OperatorId,
            rackCode = "R01",
        }));
        var devCode = reg.GetProperty("device").GetProperty("deviceCode").GetString()!;
        var devKey = reg.GetProperty("deviceKey").GetString()!;
        using var device = f.Factory.CreateClient();
        device.DefaultRequestHeaders.Add("X-Device-Key", devKey);

        long crab2Id;
        await using (var db = f.OpenDb())
            crab2Id = await db.CrabUnits.Where(c => c.CrabCode == crab2).Select(c => c.CrabUnitId).SingleAsync();

        var meta = JsonSerializer.Serialize(new
        {
            messageId = Guid.NewGuid(),
            deviceCode = devCode,
            deviceType = "RailCamera",
            rackCode = "R01",
            boxCode = "0001",
            tier = 1,
            column = 1,
            runId = "run-a11",
            capturedAt = oldCapturedAt,
            tofMm = 55,
            illumination = "IR850",
            exposureUs = 30000,
            gain = 6.0,
        }, Br15Fixture.Json);
        using var form = new MultipartFormDataContent { { new StringContent(meta), "meta" } };
        var img = new ByteArrayContent(UniqueJpeg());
        img.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(img, "image", "cam.jpg");
        await device.PostAsync("/api/devices/ingest/box-images", form);

        await using (var db = f.OpenDb())
        {
            var baNew = await db.BoxAssignments.SingleAsync(b => b.CrabUnitId == crab2Id && b.LeftAt == null);
            Assert.Null(baNew.EvidenceId);
        }
        var manualEv = await UploadEvidenceApiAsync(client, ctx.Code, "0001", null);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{crab2}/stocking-photo", new
        {
            evidenceId = manualEv,
            reason = "Xác nhận thủ công khi AI không khả dụng",
        }));
        await using (var db = f.OpenDb())
        {
            var baConfirmed = await db.BoxAssignments.SingleAsync(b => b.CrabUnitId == crab2Id && b.LeftAt == null);
            Assert.Equal(manualEv, baConfirmed.EvidenceId);
        }
    }

    [Fact]
    public async Task CaseA12_Paid800kThenApprovedCreditNote300kOn1000k_MarksNeedsReconciliation100k()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15);
        await StockOnSiteAsync(ctx, 10);

        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        using var reviewer = f.Client(await f.CreateUserAsync("Admin duyệt A12", Roles.PlatformAdmin), Roles.PlatformAdmin);
        var payableId = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables")))
            .GetProperty("suppliers")[0].GetProperty("payables")[0].GetProperty("payableId").GetInt64();

        using var pForm = new MultipartFormDataContent
        {
            { new StringContent("800000"), "amountVnd" },
            { new StringContent(f.Clock.GetUtcNow().ToString("O")), "paidAt" },
            { new StringContent("BankTransfer"), "paymentMethod" },
            { new StringContent("OperatorBankSlip"), "proofKind" },
            { new StringContent("FT-A12"), "paymentReference" },
            { new StringContent("false"), "isOperatorAdvance" },
        };
        var img = new ByteArrayContent(UniqueJpeg());
        img.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        pForm.Add(img, "proof", "slip.jpg");
        var payment = await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/payments", pForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payments/{payment.GetProperty("paymentId").GetInt64()}/review", new { decision = "Approve", note = "Khớp" }));

        using var aForm = new MultipartFormDataContent
        {
            { new StringContent("CreditNoteReduction"), "adjustmentKind" },
            { new StringContent("Giảm 300k sau khi đã trả 800k"), "reason" },
            { new StringContent("300000"), "amountVnd" },
        };
        // Chính sách công nợ mới: Admin lập giảm trừ, một Admin khác duyệt.
        var adj = await Br15Fixture.Body(await admin.PostAsync($"/api/supplier-payables/{payableId}/adjustments", aForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(reviewer, $"/api/admin/supplier-adjustments/{adj.GetProperty("adjustmentId").GetInt64()}/review", new { decision = "Approve", note = "Duyệt" }));

        var after = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var p = after.GetProperty("suppliers")[0].GetProperty("payables")[0];
        Assert.Equal("NeedsReconciliation", p.GetProperty("status").GetString());
        Assert.Equal(700_000L, p.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(800_000L, p.GetProperty("verifiedPaidVnd").GetInt64());
        Assert.Equal(0L, p.GetProperty("remainingVnd").GetInt64());
        Assert.Equal(100_000L, p.GetProperty("overpaidVnd").GetInt64());
    }
}
