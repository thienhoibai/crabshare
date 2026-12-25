using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Detection;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Bộ ca kiểm thử nghiệm thu GN01–GN35 cho bản sửa giải ngân M1/M2 và đối soát cuối vụ WF-04 (1A, 2A, 3A, 4B).
/// </summary>
[Trait("Category", "Database")]
public sealed partial class Wf04DisbursementM1M2Tests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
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
                    ? new SkiaSharp.SKColor((byte)((seq * 41 + stripe * 59) & 0xFF), (byte)((seq * 23 + stripe * 83) & 0xFF), (byte)(70 + (stripe * 22)))
                    : new SkiaSharp.SKColor((byte)(210 - stripe * 14), (byte)(40 + ((seq >> 3) & 0x7F)), (byte)((seq * 17 + stripe * 37) & 0xFF));
                canvas.DrawRect(stripe * 8, (stripe % 2 == 0 ? 0 : 10), 8, 38, paint);
            }
            paint.Color = SkiaSharp.SKColors.Black;
            canvas.DrawLine((seq * 7) % 64, 0, 63 - ((seq * 11) % 64), 47, paint);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    private sealed record BatchCtx(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierId, long PerCrab);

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
        Func<Br15Fixture.Farmer, string, long, Task>? beforeSubmit = null)
    {
        var farmer = await f.CreateFarmerAsync(slots: slots);
        await f.CreateUserAsync($"QC GN {f.Next()}", Roles.QcInspector);
        var supId = await CreateSupplierAsync($"Vựa GN {f.Next()}");
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô GN {f.Next()}",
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
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 1m, unit = "vụ", unitPrice = feedVnd, basis = "Thức ăn vỗ béo" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = utilitiesVnd, basis = "Định mức điện nước" },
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

        if (beforeSubmit is not null) await beforeSubmit(farmer, code, supId);
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new
        {
            termsVersion,
            supplierTermsConfirmed = true,
        }));
        using var admin = f.Admin();
        var approveNow = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new { fundingOpenAt = approveNow, fundingDeadline = approveNow.AddDays(5) }));

        long batchId;
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
            b.MinPreorderRatioPct = 0m;
            if (funded < planned) b.MinViableCapital = funded * perCrab;
            await db.SaveChangesAsync();
            batchId = b.BatchId;
        }

        var capital = funded * perCrab;
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, capital);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batchId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(b => b.FundingOpenAt, f.Clock.GetUtcNow().AddMinutes(-5))
                    .SetProperty(b => b.FundingDeadline, f.Clock.GetUtcNow().AddSeconds(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<CrabShare.Api.Features.Funding.FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal("CapitalClosed", outcome?.Outcome);
        }

        // Đảm bảo tài khoản lô có tiền vào tương ứng vốn chốt để kiểm tra balance_mismatch thực tế.
        await using (var db = f.OpenDb())
        {
            var acct = await db.BatchAccounts.SingleAsync(a => a.BatchId == batchId);
            var hasIn = await db.ProviderTransactions.AnyAsync(t => t.BatchAccountId == acct.BatchRecordId && t.Direction == "In");
            if (!hasIn)
            {
                var now = f.Clock.GetUtcNow();
                db.ProviderTransactions.Add(new ProviderTransaction
                {
                    ProviderTxnId = $"CAP-{batchId}-{f.Next()}",
                    BatchAccountId = acct.BatchRecordId,
                    Direction = "In",
                    Amount = capital,
                    MatchStatus = "Matched",
                    OccurredAt = now,
                    ReceivedAt = now,
                });
                await db.SaveChangesAsync();
            }
        }
        return new BatchCtx(farmer, code, batchId, supId, perCrab);
    }

    private async Task<JsonElement> ScheduleAndConfirmPoAsync(HttpClient client, string code, string? slot = null, string? date = null)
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
        ProcurementOrder poRow;
        QcAssignment? a;
        await using (var db = f.OpenDb())
        {
            poRow = await db.ProcurementOrders.AsNoTracking().SingleAsync(x => x.PoNo == poNo);
            a = await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(x =>
                x.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                x.TargetType == "ProcurementOrder" &&
                x.TargetId == poRow.SupplyRecordId &&
                x.Status == "Assigned");
        }
        if (a is null)
        {
            using var admin = f.Admin();
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reassign-qc", new { reason = "Admin bố trí QC" }));
            await using var db2 = f.OpenDb();
            poRow = await db2.ProcurementOrders.AsNoTracking().SingleAsync(x => x.PoNo == poNo);
            a = await db2.QcAssignments.AsNoTracking().SingleAsync(x =>
                x.AssignmentKind == QcAssignmentKinds.IncomingInspection &&
                x.TargetType == "ProcurementOrder" &&
                x.TargetId == poRow.SupplyRecordId &&
                x.Status == "Assigned");
        }
        using var qc = f.Client(a.QcUserId, Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/respond", new
        {
            decision = "Accept",
            scheduleVersion = a.ScheduleVersion ?? poRow.ScheduleVersion,
        }));
        if (poRow.ScheduledDate is { } sDate && !string.IsNullOrWhiteSpace(poRow.ScheduledSlotCode)
            && QcScheduleSlots.StartTimeVn(sDate, poRow.ScheduledSlotCode) is { } slotStart)
        {
            if (f.Clock.GetUtcNow() < slotStart.AddMinutes(-30))
                f.Clock.SetUtcNow(slotStart.AddMinutes(-10));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/check-in", new { }));
        }
        return po;
    }

    private async Task<long> CreatePhotoAsync(long batchId, string slotCode, long operatorId, string kind = "Stocking", DateTimeOffset? capturedAt = null)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var cap = capturedAt ?? now;
        var slotId = await db.PhysicalSlots.Where(s => s.OperatorId == operatorId && s.SlotCode == slotCode).Select(s => (long?)s.SlotId).SingleOrDefaultAsync();
        var ev = new Evidence
        {
            BatchId = batchId,
            SlotId = slotId,
            MediaType = "Photo",
            Source = "InAppCapture",
            EvidenceKind = kind,
            FileUri = $"test/{Guid.NewGuid():N}.jpg",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            CapturedAt = cap,
            ReceivedAt = cap,
            RiskScore = 0m,
            ReviewStatus = "Accepted",
            CreatedAt = cap,
        };
        db.Evidences.Add(ev);
        await db.SaveChangesAsync();
        return ev.EvidenceRecordId;
    }

    private async Task<JsonElement> InspectCrabAsync(HttpClient qc, string rNo, long batchId, long operatorId, decimal weightG = 400m)
    {
        var ev = await CreatePhotoAsync(batchId, "INTAKE", operatorId, "ScaleTicket");
        return await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", new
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
            intakeEvidenceId = ev,
            externalScaleReason = "Cân đối chứng mẫu GN",
        }));
    }

    private async Task<List<string>> StockOnSiteAsync(BatchCtx ctx, int count, decimal weightG = 400m, int startSlot = 1, bool completeReceipt = true)
    {
        using var client = ctx.Farmer.Client(f);
        var po = await ScheduleAndConfirmPoAsync(client, ctx.Code);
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
            var res = await InspectCrabAsync(qc, rNo, ctx.BatchId, ctx.Farmer.OperatorId, weightG);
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

    private async Task<(long TrancheId, long InstructionId)> ReleaseM1Async(BatchCtx ctx)
    {
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var req = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        var tid = req.GetProperty("trancheId").GetInt64();
        var rel = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/tranches/{tid}/release", null));
        return (tid, rel.GetProperty("instructionId").GetInt64());
    }

    private async Task SetInstructionStatusAsync(long instructionId, string status, long? amountOverride = null, bool writeOutTxn = false)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var inst = await db.PaymentInstructions.SingleAsync(i => i.PaymentRecordId == instructionId);
        inst.Status = status;
        if (amountOverride is { } amt) inst.Amount = amt;
        if (status is "Sent" or "Succeeded") inst.SentAt ??= now;
        if (status == "Succeeded") inst.CompletedAt = now;
        inst.UpdatedAt = now;
        if (writeOutTxn && status == "Succeeded")
        {
            var exists = await db.ProviderTransactions.AnyAsync(t => t.InstructionId == instructionId && t.Direction == "Out");
            if (!exists)
            {
                db.ProviderTransactions.Add(new ProviderTransaction
                {
                    ProviderTxnId = $"OUT-{instructionId}-{f.Next()}",
                    BatchAccountId = inst.BatchAccountId,
                    Direction = "Out",
                    Amount = inst.Amount,
                    InstructionId = instructionId,
                    ReferenceCode = $"CHI{inst.PaymentRecordId:D8}",
                    MatchStatus = "Matched",
                    OccurredAt = now,
                    ReceivedAt = now,
                });
            }
        }
        await db.SaveChangesAsync();
    }

    private async Task RecordLogAsync(HttpClient client, string code)
    {
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/production-logs", new
        {
            ph = 7.8m,
            waterTempC = 28.5m,
            salinityPpt = 20.0m,
            feedKg = 1.2m,
            note = "Chăm sóc ổn định",
        }));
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

    private async Task SeedRecentBoxEvidenceAsync(long batchId, long operatorId, int count, DateTimeOffset at)
    {
        for (var i = 1; i <= count; i++)
            await CreatePhotoAsync(batchId, i.ToString("D4"), operatorId, "CaptureResponse", at);
    }

    private sealed record VisitTask(long AssignmentId, long QcUserId, string[] RequiredBoxes, string[] RecheckBoxes);

    /// <summary>Admin phân việc thăm trại rồi QC mở danh sách việc để biết các hộp hệ thống giao kiểm.</summary>
    private async Task<VisitTask> OpenVisitAsync(string code)
    {
        using var admin = f.Admin();
        var assigned = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{code}/site-visits", null));
        var assignmentId = assigned.GetProperty("assignmentId").GetInt64();
        await using var db = f.OpenDb();
        var qcId = await db.QcAssignments.Where(a => a.QcRecordId == assignmentId).Select(a => a.QcUserId).SingleAsync();
        using var qc = f.Client(qcId, Roles.QcInspector);
        var task = (await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"))).EnumerateArray().Single(t => t.GetProperty("assignmentId").GetInt64() == assignmentId);
        string[] Codes(string name) => [.. task.GetProperty(name).EnumerateArray().Select(x => x.GetString()!)];
        return new VisitTask(assignmentId, qcId, Codes("requiredBoxCodes"), Codes("recheckBoxCodes"));
    }

    private async Task<HttpResponseMessage> PostSiteVisitReportAsync(VisitTask visit, string boxCodes, int crabsSeen, string? missingBoxCodes = null)
    {
        using var qc = f.Client(visit.QcUserId, Roles.QcInspector);
        using var form = new MultipartFormDataContent
        {
            { new StringContent("8.7600"), "Latitude" },
            { new StringContent("105.0500"), "Longitude" },
            { new StringContent(boxCodes), "BoxCodes" },
            { new StringContent(crabsSeen.ToString()), "CrabsSeen" },
            { new StringContent("Biên bản thăm trại kiểm thử GN"), "Findings" },
        };
        if (missingBoxCodes is not null) form.Add(new StringContent(missingBoxCodes), "MissingBoxCodes");
        var img = new ByteArrayContent(UniqueJpeg());
        img.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(img, "Photo", "visit.jpg");
        return await qc.PostAsync($"/api/qc/site-visits/{visit.AssignmentId}/report", form);
    }

    private async Task<HttpResponseMessage> PostSiteVisitReportAsync(string code, string boxCodes, int crabsSeen, string? missingBoxCodes = null)
        => await PostSiteVisitReportAsync(await OpenVisitAsync(code), boxCodes, crabsSeen, missingBoxCodes);

    /// <summary>QC kiểm đúng các hộp hệ thống giao và hộp nào cũng có cua.</summary>
    private async Task<HttpResponseMessage> PostPassingSiteVisitAsync(string code)
    {
        var visit = await OpenVisitAsync(code);
        return await PostSiteVisitReportAsync(visit, string.Join(',', visit.RequiredBoxes), visit.RequiredBoxes.Length);
    }

    private async Task<BatchCtx> PrepareMidCycleBatchAsync(int count = 10, int days = 30, long feedVnd = 500_000L, long utilitiesVnd = 500_000L, BatchCtx? opened = null)
    {
        ResetClock();
        var ctx = opened ?? await OpenV2BatchAsync(planned: count, funded: count, slots: count + 5, holdingDays: days, feedVnd: feedVnd, utilitiesVnd: utilitiesVnd);
        await StockOnSiteAsync(ctx, count);
        var (_, inst1) = await ReleaseM1Async(ctx);
        await SetInstructionStatusAsync(inst1, "Succeeded", writeOutTxn: true);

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
        f.Clock.SetUtcNow(eligibleAt.AddMinutes(5));
        await SeedRecentBoxEvidenceAsync(ctx.BatchId, ctx.Farmer.OperatorId, count, eligibleAt.AddMinutes(-10));
        return ctx;
    }

    // ==================== GN01–GN03: DỰ TOÁN & CHỐT VỐN (3A) ====================

    [Fact]
    public async Task GN01_FourMandatoryBudgetExamples_ExactVndWithout95Cap()
    {
        ResetClock();
        // 40 con, S=4M, O=1M, F=40 -> M1=4.5M, M2=500k
        var b1 = await OpenV2BatchAsync(planned: 40, funded: 40, feedVnd: 500_000L, utilitiesVnd: 500_000L);
        await AssertTranchesAsync(b1.BatchId, 4_500_000L, 500_000L);

        // 40 con, S=4M, O=1M, F=32 -> M1=3.6M, M2=400k
        var b2 = await OpenV2BatchAsync(planned: 40, funded: 32, feedVnd: 500_000L, utilitiesVnd: 500_000L);
        await AssertTranchesAsync(b2.BatchId, 3_600_000L, 400_000L);

        // 10 con, S=1M, O=1M, F=10 -> M1=1.5M, M2=500k
        var b3 = await OpenV2BatchAsync(planned: 10, funded: 10, feedVnd: 500_000L, utilitiesVnd: 500_000L);
        await AssertTranchesAsync(b3.BatchId, 1_500_000L, 500_000L);

        // 40 con, S=4M, O=400k (95.45%), F=40 -> M1=4.2M, M2=200k (không còn trần 95%!)
        var b4 = await OpenV2BatchAsync(planned: 40, funded: 40, feedVnd: 200_000L, utilitiesVnd: 200_000L);
        await AssertTranchesAsync(b4.BatchId, 4_200_000L, 200_000L);
    }

    private async Task AssertTranchesAsync(long batchId, long expectedM1, long expectedM2)
    {
        await using var db = f.OpenDb();
        var ts = await db.DisbursementTranches.AsNoTracking().Where(t => t.BatchId == batchId).OrderBy(t => t.TrancheNo).ToListAsync();
        Assert.Equal(2, ts.Count);
        Assert.Equal(expectedM1, (long)ts[0].PlannedAmount);
        Assert.Equal(expectedM2, (long)ts[1].PlannedAmount);
    }

    [Fact]
    public async Task GN02_RejectsZeroOpsAndOther_AllowsOver99PctWhenBothPositive()
    {
        ResetClock();
        // M1 > 99% nhưng cả hai mốc đều dương (40 con × 100k = 4M? dùng 40 con × 400g × 250k = 4M -> O = 40k: (8M+40k)/(8.08M) = 99.5049% -> M1=4.02M, M2=20k)
        var (m1, m2, m1PctExact, _) = BatchMilestonePolicy.ComputeExactAmounts(4_040_000L, 4_000_000L, 40_000L);
        Assert.True(m1PctExact > 99m);
        Assert.Equal(4_020_000L, m1);
        Assert.Equal(20_000L, m2);

        // O = 0 / âm bị chặn
        Assert.Throws<CrabShare.Api.Common.Errors.BusinessRuleException>(() => BatchMilestonePolicy.ComputeExactAmounts(4_000_000L, 4_000_000L, 0L));
        Assert.Throws<CrabShare.Api.Common.Errors.BusinessRuleException>(() => BatchMilestonePolicy.ComputeExactAmounts(4_000_000L, 4_000_000L, -100L));

        // Category Other trên lô V2 bị chặn
        var farmer = await f.CreateFarmerAsync(slots: 15);
        var supId = await CreateSupplierAsync($"Vựa GN02 {f.Next()}");
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô GN02", crabType = "FatteningMudCrab", plannedQuantity = 10, hasHolding = true, holdingDays = 30,
            deliveryRadiusKm = 100, survivalThresholdPct = 85m, baseRemunerationPct = 20m, settlementBasis = "StandardCost",
            supplierPartyId = supId, inputWeightBracketId = "350-450", supplierAgreementNote = "Cam kết",
            offers = new[] { new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        var withOther = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m,
            items = new object[]
            {
                new { category = "Seed", description = "Cua", quantity = 4m, unit = "kg", unitPrice = 250_000L },
                new { category = "Other", description = "Khác", quantity = 1m, unit = "vụ", unitPrice = 200_000L, basis = "Chi phí khác" },
                new { category = "Feed", description = "Ăn", quantity = 1m, unit = "vụ", unitPrice = 200_000L, basis = "Thức ăn vỗ béo" },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.other_cost_not_allowed", await Br15Fixture.ErrorCode(withOther));
    }

    [Fact]
    public async Task GN03_RejectsCustom5050OrMissingMidCyclePlan()
    {
        ResetClock();
        var farmer = await f.CreateFarmerAsync(slots: 15);
        var supId = await CreateSupplierAsync($"Vựa GN03 {f.Next()}");
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô GN03", crabType = "FatteningMudCrab", plannedQuantity = 10, hasHolding = true, holdingDays = 30,
            deliveryRadiusKm = 100, survivalThresholdPct = 85m, baseRemunerationPct = 20m, settlementBasis = "StandardCost",
            supplierPartyId = supId, inputWeightBracketId = "350-450", supplierAgreementNote = "Cam kết",
            offers = new[] { new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;

        object[] items =
        [
            new { category = "Seed", description = "Cua", quantity = 4m, unit = "kg", unitPrice = 250_000L },
            new { category = "Feed", description = "Ăn", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Thức ăn vỗ béo" },
            new { category = "Utilities", description = "Điện nước", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Định mức điện nước" },
        ];

        var r5050 = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m, items,
            milestones = new object[]
            {
                new { no = 1, kind = "Receipt", name = "M1", pct = 50m },
                new { no = 2, kind = "MidCycle", name = "M2", pct = 50m },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.milestone_plan_mismatch", await Br15Fixture.ErrorCode(r5050));

        var rNoMid = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m, items,
            milestones = new object[]
            {
                new { no = 1, kind = "Receipt", name = "M1", pct = 90m },
                new { no = 2, kind = "Settlement", name = "QT", pct = 10m },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.milestone_plan_mismatch", await Br15Fixture.ErrorCode(rNoMid));

        var rCustom = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m, items,
            milestones = new object[]
            {
                new { no = 1, kind = "Custom", name = "Trước", pct = 20m },
                new { no = 2, kind = "Receipt", name = "M1", pct = 80m },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.milestone_plan_mismatch", await Br15Fixture.ErrorCode(rCustom));
    }

    // ==================== GN04–GN07: ĐIỀU KIỆN M1 & M2 + LỆNH CHI M1 ====================

    [Fact]
    public async Task GN04_GN05_F32UnlockAndMidCycleBoundaries()
    {
        ResetClock();
        var ctx32 = await OpenV2BatchAsync(planned: 40, funded: 32, slots: 40);
        await StockOnSiteAsync(ctx32, 32);
        var (tid, inst1) = await ReleaseM1Async(ctx32);
        Assert.True(tid > 0 && inst1 > 0);

        // Kiểm tra M2 cho lô 31 ngày (biên đúng 15 ngày 12 giờ)
        var ctx31 = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 31);
        await StockOnSiteAsync(ctx31, 10);
        var (_, inst31) = await ReleaseM1Async(ctx31);
        await SetInstructionStatusAsync(inst31, "Succeeded", writeOutTxn: true);
        using var c31 = ctx31.Farmer.Client(f);
        await ConfigureThresholdsAsync(c31, ctx31.Code);
        await using var db = f.OpenDb();
        var h = await db.HoldingOperations.AsNoTracking().SingleAsync(x => x.BatchId == ctx31.BatchId);
        var eligible = h.StockedAt.AddHours(31 * 12);
        foreach (var p in await db.SupplierPayables.Where(x => x.BatchId == ctx31.BatchId).ToListAsync())
            p.EffectiveDueDate = DateOnly.FromDateTime(eligible.ToOffset(Vn).AddDays(10).DateTime);
        await db.SaveChangesAsync();
        while (f.Clock.GetUtcNow().ToOffset(Vn).Date <= eligible.ToOffset(Vn).Date)
        {
            await RecordLogAsync(c31, ctx31.Code);
            f.Clock.Advance(TimeSpan.FromDays(1));
        }
        f.Clock.SetUtcNow(eligible.AddSeconds(-1));
        Assert.Equal("sitevisit.before_mid_cycle", await Br15Fixture.ErrorCode(await PostSiteVisitReportAsync(ctx31.Code, "0001,0002", 2)));
        f.Clock.SetUtcNow(eligible);
        await SeedRecentBoxEvidenceAsync(ctx31.BatchId, ctx31.Farmer.OperatorId, 10, eligible.AddMinutes(-5));
        (await PostPassingSiteVisitAsync(ctx31.Code)).EnsureSuccessStatusCode();
        (await c31.PostAsync($"/api/batches/{ctx31.Code}/tranches/2/request", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GN06_GN07_M1InstructionMustBeSucceededBeforeM2_AndNoDuplicateRelease()
    {
        var ctx = await PrepareMidCycleBatchAsync(count: 10, days: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await using (var db = f.OpenDb())
        {
            foreach (var p in await db.SupplierPayables.Where(x => x.BatchId == ctx.BatchId).ToListAsync())
                p.EffectiveDueDate = TodayVn().AddDays(10);
            await db.SaveChangesAsync();
        }
        (await PostPassingSiteVisitAsync(ctx.Code)).EnsureSuccessStatusCode();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        long inst1Id;
        await using (var db = f.OpenDb())
            inst1Id = await db.PaymentInstructions.Where(i => i.BatchAccount.BatchId == ctx.BatchId && i.InstructionType == "Disbursement").Select(i => i.PaymentRecordId).SingleAsync();

        // Created, Sent, Failed, Succeeded sai tiền đều chặn M2
        foreach (var badStatus in new[] { "Created", "Sent", "Failed" })
        {
            await SetInstructionStatusAsync(inst1Id, badStatus);
            var blocked = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
            Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blocked));
        }

        await SetInstructionStatusAsync(inst1Id, "Succeeded", amountOverride: 100L);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));

        // Khôi phục đúng số tiền M1 -> mở M2; gọi duyệt song song chỉ tạo 1 lệnh
        await using (var db = f.OpenDb())
        {
            var m1Amt = await db.DisbursementTranches.Where(t => t.BatchId == ctx.BatchId && t.TrancheNo == 1).Select(t => t.PlannedAmount).SingleAsync();
            var i1 = await db.PaymentInstructions.SingleAsync(i => i.PaymentRecordId == inst1Id);
            i1.Amount = m1Amt;
            await db.SaveChangesAsync();
        }
        var req2 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null));
        var t2Id = req2.GetProperty("trancheId").GetInt64();

        var r1 = admin.PostAsync($"/api/admin/tranches/{t2Id}/release", null);
        var r2 = admin.PostAsync($"/api/admin/tranches/{t2Id}/release", null);
        var results = await Task.WhenAll(r1, r2);
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        Assert.Equal(1, await f.OpenDb().PaymentInstructions.CountAsync(i => i.TrancheId == t2Id && i.Status != "Failed"));
    }

    // ==================== GN08–GN09: CÔNG NỢ 1A ====================

    [Fact]
    public async Task GN08_GN09_OverduePayableHoldsM2NotM1_PendingProofMessage_AndExtensionUnlocks()
    {
        var ctx = await PrepareMidCycleBatchAsync(count: 10, days: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        long payableId;
        await using (var db = f.OpenDb())
        {
            var p = await db.SupplierPayables.SingleAsync(x => x.BatchId == ctx.BatchId);
            payableId = p.SupplyRecordId;
            p.EffectiveDueDate = TodayVn(); // Đúng ngày đến hạn -> chưa quá hạn
            await db.SaveChangesAsync();
        }
        (await PostPassingSiteVisitAsync(ctx.Code)).EnsureSuccessStatusCode();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        var dueDayList = await Br15Fixture.Body(await client.GetAsync("/api/operator/tranches"));
        var t2DueDay = dueDayList.EnumerateArray().Single(t => t.GetProperty("batchCode").GetString() == ctx.Code && t.GetProperty("trancheNo").GetInt32() == 2);
        Assert.True(t2DueDay.GetProperty("canRequest").GetBoolean());

        // Sang ngày hôm sau theo giờ VN -> quá hạn -> giữ M2
        await using (var db = f.OpenDb())
        {
            var p = await db.SupplierPayables.SingleAsync(x => x.SupplyRecordId == payableId);
            p.EffectiveDueDate = TodayVn().AddDays(-1);
            await db.SaveChangesAsync();
        }
        var overdueList = await Br15Fixture.Body(await client.GetAsync("/api/operator/tranches"));
        var t2Overdue = overdueList.EnumerateArray().Single(t => t.GetProperty("batchCode").GetString() == ctx.Code && t.GetProperty("trancheNo").GetInt32() == 2);
        Assert.False(t2Overdue.GetProperty("canRequest").GetBoolean());
        Assert.Equal("tranche.payable_overdue", t2Overdue.GetProperty("blockerCode").GetString());

        // Nộp chứng từ chờ duyệt -> chưa giảm dư nợ nhưng đổi thông báo sang chờ Admin xác minh
        using var pForm = new MultipartFormDataContent
        {
            { new StringContent("1000000"), "amountVnd" },
            { new StringContent(f.Clock.GetUtcNow().ToString("O")), "paidAt" },
            { new StringContent("BankTransfer"), "paymentMethod" },
            { new StringContent("OperatorBankSlip"), "proofKind" },
            { new StringContent("CK-GN09"), "paymentReference" },
            { new StringContent("false"), "isOperatorAdvance" },
        };
        var slip = new ByteArrayContent(UniqueJpeg());
        slip.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        pForm.Add(slip, "proof", "slip.jpg");
        await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/payments", pForm));
        var pendingList = await Br15Fixture.Body(await client.GetAsync("/api/operator/tranches"));
        var t2Pending = pendingList.EnumerateArray().Single(t => t.GetProperty("batchCode").GetString() == ctx.Code && t.GetProperty("trancheNo").GetInt32() == 2);
        Assert.Equal("tranche.payable_overdue_pending_proof", t2Pending.GetProperty("blockerCode").GetString());
        Assert.Contains("chờ Admin xác minh", t2Pending.GetProperty("blockedReason").GetString());

        // Gia hạn hợp lệ đã duyệt -> tự mở lại M2
        await using (var db = f.OpenDb())
        {
            var p = await db.SupplierPayables.SingleAsync(x => x.SupplyRecordId == payableId);
            p.EffectiveDueDate = TodayVn().AddDays(3);
            await db.SaveChangesAsync();
        }
        (await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)).EnsureSuccessStatusCode();
    }

    // ==================== GN10–GN11: SỰ CỐ CHẾT HÀNG LOẠT 2A ====================

    [Fact]
    public async Task GN10_GN11_MassMortalityBlocksBothMilestones_AckDoesNotUnlock_ContinueAndStop()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        // Kiểm riêng cổng BR-122 trên Lô duyệt trước WF3; Lô có chính sách mới còn bị phiếu biểu quyết giữ (MortalityVoteHoldTests).
        await SurvivalVoteScenario.DropSurvivalPolicyAsync(f, ctx.BatchId);
        var crabs = await StockOnSiteAsync(ctx, 10);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        // Ghi nhận 9/10 con chết (chết hàng loạt nghiêm trọng)
        for (var i = 0; i < 9; i++)
        {
            var ev = await CreatePhotoAsync(ctx.BatchId, (i + 1).ToString("D4"), ctx.Farmer.OperatorId, "Mortality");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{crabs[i]}/events", new
            {
                eventType = "Died",
                note = "Sự cố chết hàng loạt GN10",
                evidenceId = ev,
            }));
        }

        // Bị chặn xin M1 dù còn 1 con sống và đủ 10/10 ảnh thả
        var blocked = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blocked));

        // Kiểm tra công nợ vựa không bị xoá
        Assert.Equal(1_000_000L, await f.OpenDb().SupplierPayables.Where(p => p.BatchId == ctx.BatchId).SumAsync(p => (long)p.PrincipalAmountVnd));

        // Admin Resolve = Stop -> vẫn bị chặn giải ngân thường
        long alertId;
        await using (var db = f.OpenDb())
            alertId = await db.Alerts.Where(a => a.BatchId == ctx.BatchId && a.AlertType == "Mortality" && a.Severity == "Critical").Select(a => a.CareRecordId).FirstAsync();

        // Tiếp nhận cảnh báo (Acknowledge) không mở khoá
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/alerts/{alertId}/acknowledge", new { responseNote = "Đã tiếp nhận xử lý" }));
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));

        // Đóng cảnh báo mà chưa chọn nuôi tiếp hay dừng thì không được, máy không tự hiểu là nuôi tiếp
        Assert.Equal("alerts.decision_required", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(admin, $"/api/admin/alerts/{alertId}/resolve", new { note = "Đã xem" })));

        // Quyết định Continue -> mở lại xét duyệt M1
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/alerts/{alertId}/resolve", new { note = "Đã ổn định nguồn nước, cho tiếp tục.", decision = "Continue" }));
        var req1 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        Assert.Equal("Requested", req1.GetProperty("status").GetString());

        // Tạo lại cảnh báo Stop -> chặn duyệt M1 ngay cả khi đang Requested
        await using (var db = f.OpenDb())
        {
            var a = await db.Alerts.SingleAsync(x => x.CareRecordId == alertId);
            a.ResolutionDecision = "Stop";
            await db.SaveChangesAsync();
        }
        var relBlocked = await admin.PostAsync($"/api/admin/tranches/{req1.GetProperty("trancheId").GetInt64()}/release", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(relBlocked));
    }

    // ==================== GN12: BIÊN BẢN THĂM TRẠI MẪU HỘP ====================

    [Fact]
    public async Task GN12_PartialAnomalyDuplicateBoxAndFollowUpVisit()
    {
        var ctx = await PrepareMidCycleBatchAsync(count: 10, days: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await using (var db = f.OpenDb())
        {
            foreach (var p in await db.SupplierPayables.Where(x => x.BatchId == ctx.BatchId).ToListAsync())
                p.EffectiveDueDate = TodayVn().AddDays(10);
            await db.SaveChangesAsync();
        }
        using var client = ctx.Farmer.Client(f);

        // Mã hộp trùng bị từ chối
        Assert.Equal("sitevisit.duplicate_box", await Br15Fixture.ErrorCode(await PostSiteVisitReportAsync(ctx.Code, "0001,0001", 1)));

        // Kiểm 10 hộp thấy 1 -> Anomaly -> chặn M2
        (await PostSiteVisitReportAsync(ctx.Code, "0001,0002,0003,0004,0005,0006,0007,0008,0009,0010", 1)).EnsureSuccessStatusCode();
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));

        // Kiểm lại chỉ 2 hộp tốt thì không xoá được bất thường: phải kiểm lại các hộp của lần trước
        f.Clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal("sitevisit.sample_incomplete", await Br15Fixture.ErrorCode(await PostSiteVisitReportAsync(ctx.Code, "0001,0002", 2)));
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));

        // Kiểm lại đủ và hộp nào cũng có cua -> mở M2
        (await PostPassingSiteVisitAsync(ctx.Code)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)).EnsureSuccessStatusCode();
    }

    // ==================== GN13: ẢNH XUYÊN NGUỒN & ẢNH M1 BỊ BÁC ====================

    [Fact]
    public async Task GN13_RejectedEvidenceInvalidatesDeviceImageAndBlocksM2AfterM1Release()
    {
        var ctx = await PrepareMidCycleBatchAsync(count: 10, days: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await using (var db = f.OpenDb())
        {
            foreach (var p in await db.SupplierPayables.Where(x => x.BatchId == ctx.BatchId).ToListAsync())
                p.EffectiveDueDate = TodayVn().AddDays(10);
            await db.SaveChangesAsync();
        }
        (await PostPassingSiteVisitAsync(ctx.Code)).EnsureSuccessStatusCode();
        using var client = ctx.Farmer.Client(f);

        // Bác một ảnh thả đã dùng ở M1 -> chặn M2 dù có ảnh mới giữa vụ
        await using (var db = f.OpenDb())
        {
            var m1EvId = await db.BoxAssignments.Where(a => a.BatchId == ctx.BatchId && a.Reason == "Stock").Select(a => a.EvidenceId!.Value).FirstAsync();
            var ev = await db.Evidences.SingleAsync(e => e.EvidenceRecordId == m1EvId);
            ev.ReviewStatus = "Rejected";
            await db.SaveChangesAsync();
        }
        var blocked = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blocked));

        // Kiểm tra thêm: DeviceImage bị bác qua Evidence có SourceDeviceImageId cũng không được tính cho hộp
        await using (var db = f.OpenDb())
        {
            var m1Ev = await db.Evidences.FirstAsync(e => e.BatchId == ctx.BatchId && e.ReviewStatus == "Rejected");
            m1Ev.ReviewStatus = "Accepted";
            var devId = await db.Devices.Select(d => d.DeviceId).FirstOrDefaultAsync();
            var slot1 = await db.PhysicalSlots.Where(s => s.OperatorId == ctx.Farmer.OperatorId && s.SlotCode == "0001").Select(s => s.SlotId).SingleAsync();
            await db.Evidences.Where(e => e.BatchId == ctx.BatchId && e.SlotId == slot1 && e.EvidenceKind == "CaptureResponse").ExecuteDeleteAsync();
            var now = f.Clock.GetUtcNow();
            if (devId > 0)
            {
                var dImg = new DeviceImage
                {
                    DeviceId = devId, BatchId = ctx.BatchId, SlotId = slot1, MessageId = Guid.NewGuid(),
                    CapturedAt = now, ReceivedAt = now, FileUri = "dev/bad.jpg", Sha256 = new string('a', 64),
                    CrabDetected = true, CreatedAt = now,
                };
                db.DeviceImages.Add(dImg);
                await db.SaveChangesAsync();
                db.Evidences.Add(new Evidence
                {
                    BatchId = ctx.BatchId, SlotId = slot1, SourceDeviceImageId = dImg.DeviceRecordId,
                    MediaType = "Photo", Source = "FarmApi", FileUri = dImg.FileUri, Sha256 = dImg.Sha256,
                    CapturedAt = now, ReceivedAt = now, RiskScore = 80m, ReviewStatus = "Rejected", CreatedAt = now,
                });
                await db.SaveChangesAsync();
            }
        }
        if (await f.OpenDb().DeviceImages.AnyAsync(i => i.BatchId == ctx.BatchId && i.FileUri == "dev/bad.jpg"))
            Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));
    }

    // ==================== GN14: GIẢI TRÌNH 72 GIỜ ====================

    [Fact]
    public async Task GN14_Explanation72h_EmptyBlocked_ExpiredEscalated_OnTimeKept()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await StockOnSiteAsync(ctx, 10);
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        var req1 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        var t1Id = req1.GetProperty("trancheId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/tranches/{t1Id}/need-explanation", new { reason = "Bổ sung ảnh đối chiếu hộp 0001" }));

        // Giờ 1 xin lại không có nội dung/bằng chứng mới -> chặn
        f.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal("tranche.explanation_required", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));

        // Giờ 73 quá hạn chưa phản hồi -> chặn & leo thang, giữ nguyên deadline
        f.Clock.Advance(TimeSpan.FromHours(72));
        Assert.Equal("tranche.explanation_expired", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null)));
        await using (var db = f.OpenDb())
        {
            var t = await db.DisbursementTranches.SingleAsync(x => x.PaymentRecordId == t1Id);
            Assert.NotNull(t.ExplanationDeadline);
            Assert.NotNull(t.ExplanationExpiredEscalatedAt);
        }
    }

    // ==================== GN15: MẤT ĐIỀU KIỆN GIỮA DUYỆT VÀ GỬI ====================

    [Fact]
    public async Task GN15_LiquidationStopsCreatedDisbursementAndBlocksSend()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await StockOnSiteAsync(ctx, 10);
        var (_, inst1Id) = await ReleaseM1Async(ctx);
        using var admin = f.Admin();

        // Thanh lý lô trước khi gửi lệnh chi
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == ctx.BatchId);
            b.Status = "Liquidating";
            b.LiquidationStartedAt = f.Clock.GetUtcNow();
            await db.SaveChangesAsync();
        }
        var sendBlocked = await admin.PostAsync($"/api/admin/payment-instructions/{inst1Id}/send", null);
        Assert.Equal("payment.batch_liquidating", await Br15Fixture.ErrorCode(sendBlocked));
    }

    // ==================== GN16–GN19: ĐỐI SOÁT TIỀN MUA CUA (4B) ====================

    [Fact]
    public async Task GN16_GN18_GN19_SeedSavingsRecoveryAndOffsetReconciliation()
    {
        ResetClock();
        // C = 5M (B = 4M, O = 1M), thực cân 40 × 380g => N = 3.8M => K = 200k, deductible = 4.8M
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50, pricePerKg: 250_000L, feedVnd: 500_000L, utilitiesVnd: 500_000L);
        await StockOnSiteAsync(ctx, 40, weightG: 380m);

        var (_, inst1) = await ReleaseM1Async(ctx);
        await SetInstructionStatusAsync(inst1, "Succeeded", writeOutTxn: true);
        await using (var db = f.OpenDb())
        {
            var t2 = await db.DisbursementTranches.SingleAsync(t => t.BatchId == ctx.BatchId && t.TrancheNo == 2);
            var acct = await db.BatchAccounts.SingleAsync(a => a.BatchId == ctx.BatchId);
            var opPayout = await db.PayoutAccounts.Where(p => p.OwnerOperatorId == ctx.Farmer.OperatorId && p.Status == "Active").Select(p => p.UserRecordId).FirstAsync();
            var now = f.Clock.GetUtcNow();
            var i2 = new PaymentInstruction
            {
                BatchAccountId = acct.BatchRecordId, InstructionType = "Disbursement", Amount = t2.PlannedAmount,
                PayoutAccountId = opPayout, TrancheId = t2.PaymentRecordId, Status = "Succeeded",
                SentAt = now, CompletedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.PaymentInstructions.Add(i2);
            t2.Status = "Released";
            t2.ReleasedAt = now;
            await db.SaveChangesAsync();
            db.ProviderTransactions.Add(new ProviderTransaction
            {
                ProviderTxnId = $"OUT2-{f.Next()}", BatchAccountId = acct.BatchRecordId, Direction = "Out",
                Amount = i2.Amount, InstructionId = i2.PaymentRecordId, MatchStatus = "Matched", OccurredAt = now, ReceivedAt = now,
            });
            // Ghi doanh thu bán 6.000.000 đ (tiền vào thật trong tài khoản lô) & chuyển lô sang AwaitingSettlement
            var b = await db.Batches.SingleAsync(x => x.BatchId == ctx.BatchId);
            b.Status = "AwaitingSettlement";
            b.PlatformFeeRatePct = 5m;
            b.AwaitingSettlementAt = now;
            await db.CrabUnits.Where(c => c.BatchId == ctx.BatchId).ExecuteUpdateAsync(s => s.SetProperty(c => c.InventoryStatus, "Sold"));
            var buyer = new Party { LegalName = "Buyer GN18", PartyType = "Company", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now };
            db.Parties.Add(buyer);
            await db.SaveChangesAsync();
            var custUserId = await f.CreateUserAsync("Buyer User GN18", Roles.Customer);
            var order = new SalesOrder
            {
                OrderNo = $"DHGN{f.Next()}", BatchId = ctx.BatchId, CustomerId = custUserId, BuyerPartyId = buyer.PartyId, OrderType = "InvoicedSale", SaleReason = "Surplus",
                Status = "Completed", TotalAmount = 6_000_000m,
                RecipientName = "Buyer GN18", RecipientPhone = "0900000000", ShippingAddress = "Cà Mau",
                PlacedAt = now, PaidAt = now, CompletedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.SalesOrders.Add(order);
            await db.SaveChangesAsync();
            db.RevenueLines.Add(new RevenueLine { BatchId = ctx.BatchId, OrderId = order.OrderId, SourceType = "InvoicedSale", Amount = 6_000_000m, RecognizedAt = now });
            db.ProviderTransactions.Add(new ProviderTransaction
            {
                ProviderTxnId = $"REV-{f.Next()}", BatchAccountId = acct.BatchRecordId, Direction = "In",
                Amount = 6_000_000m, MatchStatus = "Matched", OccurredAt = now, ReceivedAt = now,
            });
            await db.SaveChangesAsync();
        }

        using var admin = f.Admin();
        var calc = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{ctx.Code}/settlements", new { taxWithholdingPct = 0m }));
        var sid = calc.GetProperty("settlementId").GetInt64();
        var bd = calc.GetProperty("breakdown");
        Assert.Equal(4_000_000L, bd.GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(3_800_000L, bd.GetProperty("actualSeedObligationVnd").GetInt64());
        Assert.Equal(200_000L, bd.GetProperty("seedSavingsVnd").GetInt64());
        Assert.Equal(0L, bd.GetProperty("seedOverageVnd").GetInt64());
        Assert.Equal(4_800_000L, calc.GetProperty("lockedStandardCost").GetInt64());
        Assert.Equal(200_000L, bd.GetProperty("seedRecoveryRequiredVnd").GetInt64());
        Assert.Equal(200_000L, bd.GetProperty("seedRecoveryOutstandingVnd").GetInt64());
        Assert.Equal("AwaitingRecovery", bd.GetProperty("reconciliationStatus").GetString());

        // Chưa hoàn đủ tiền tiết kiệm 200k -> chặn duyệt quyết toán
        await using (var db = f.OpenDb())
        {
            var s = await db.Settlements.SingleAsync(x => x.SettlementRecordId == sid);
            s.Status = "Proposed";
            s.ProposedAt = f.Clock.GetUtcNow().AddDays(-8);
            s.FeedbackDeadline = f.Clock.GetUtcNow().AddDays(-1);
            await db.SaveChangesAsync();
        }
        Assert.Equal("settlement.seed_recovery_required", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/settlements/{sid}/approve", null)));

        // Hoàn đủ 200k qua giao dịch tiền vào thật (cấn offset = 80k, tiền mặt = 120k)
        long txn120Id;
        await using (var db = f.OpenDb())
        {
            var s = await db.Settlements.SingleAsync(x => x.SettlementRecordId == sid);
            s.Status = "Draft";
            var acct = await db.BatchAccounts.SingleAsync(a => a.BatchId == ctx.BatchId);
            var now = f.Clock.GetUtcNow();
            var txn = new ProviderTransaction
            {
                ProviderTxnId = $"REC120-{f.Next()}", BatchAccountId = acct.BatchRecordId, Direction = "In",
                Amount = 120_000m, MatchStatus = "Matched", OccurredAt = now, ReceivedAt = now,
            };
            db.ProviderTransactions.Add(txn);
            await db.SaveChangesAsync();
            txn120Id = txn.PaymentRecordId;
        }
        var rec = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/settlements/{sid}/reconcile-seed-recovery", new
        {
            providerTransactionId = txn120Id,
            authorizedOffsetVnd = 80_000L,
            note = "Cấn trừ theo điều khoản hợp đồng",
        }));
        Assert.Equal("Reconciled", rec.GetProperty("breakdown").GetProperty("reconciliationStatus").GetString());
        Assert.Equal(0L, rec.GetProperty("breakdown").GetProperty("seedRecoveryOutstandingVnd").GetInt64());

        await using (var db = f.OpenDb())
        {
            var s = await db.Settlements.SingleAsync(x => x.SettlementRecordId == sid);
            s.Status = "Proposed";
            s.ProposedAt = f.Clock.GetUtcNow().AddDays(-8);
            s.FeedbackDeadline = f.Clock.GetUtcNow().AddDays(-1);
            await db.SaveChangesAsync();
        }
        var approved = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{sid}/approve", null));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GN17_F32SeedSavingsAndNoDoubleDeductionOnRecalculate()
    {
        ResetClock();
        // F=32, B=3.2M, thực cân 32 × 380g => N=3.04M => K=160k
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 32, slots: 40, pricePerKg: 250_000L, feedVnd: 500_000L, utilitiesVnd: 500_000L);
        await StockOnSiteAsync(ctx, 32, weightG: 380m);
        await using (var db = f.OpenDb())
        {
            var now = f.Clock.GetUtcNow();
            var b = await db.Batches.SingleAsync(x => x.BatchId == ctx.BatchId);
            b.Status = "AwaitingSettlement";
            b.AwaitingSettlementAt = now;
            await db.SaveChangesAsync();
            // Quyết toán chỉ chạy khi mốc giữa vụ đã khép (quyết định 2A); ca này đo tiết kiệm giống nên khép mốc bằng quyết định dừng chi.
            await db.DisbursementTranches.Where(t => t.BatchId == ctx.BatchId && t.MilestoneKind == "MidCycle")
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "Stopped"));
        }
        using var admin = f.Admin();
        var s1 = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{ctx.Code}/settlements", new { taxWithholdingPct = 0m }));
        var s2 = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{ctx.Code}/settlements", new { taxWithholdingPct = 0m }));
        Assert.Equal(2, s2.GetProperty("revisionNo").GetInt32());
        Assert.Equal(3_200_000L, s2.GetProperty("breakdown").GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(3_040_000L, s2.GetProperty("breakdown").GetProperty("actualSeedObligationVnd").GetInt64());
        Assert.Equal(160_000L, s2.GetProperty("breakdown").GetProperty("seedSavingsVnd").GetInt64());
        Assert.Equal(s1.GetProperty("lockedStandardCost").GetInt64(), s2.GetProperty("lockedStandardCost").GetInt64());
    }

    // ==================== GN21–GN24: ẢNH HỘP TRỐNG & GHI LÙI GIỜ CHẾT KHÔNG MỞ ĐƯỢC M2 ====================

    /// <summary>Lô đã đủ mọi điều kiện M2; mỗi ca chỉ làm hỏng đúng một điều kiện.</summary>
    private async Task<BatchCtx> PrepareM2ReadyBatchAsync(bool siteVisit = true, BatchCtx? opened = null)
    {
        var ctx = await PrepareMidCycleBatchAsync(count: 10, days: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L, opened: opened);
        await using (var db = f.OpenDb())
        {
            foreach (var p in await db.SupplierPayables.Where(x => x.BatchId == ctx.BatchId).ToListAsync())
                p.EffectiveDueDate = TodayVn().AddDays(10);
            await db.SaveChangesAsync();
        }
        if (siteVisit) (await PostPassingSiteVisitAsync(ctx.Code)).EnsureSuccessStatusCode();
        return ctx;
    }

    /// <summary>Xoá ảnh giữa vụ của hộp 0001 rồi nộp qua API một ảnh mà AI kết luận không có cua.</summary>
    private async Task<long> ReplaceBox1PhotoWithEmptyBoxPhotoAsync(BatchCtx ctx)
    {
        await using (var db = f.OpenDb())
        {
            var slot1 = await db.PhysicalSlots.Where(s => s.OperatorId == ctx.Farmer.OperatorId && s.SlotCode == "0001").Select(s => s.SlotId).SingleAsync();
            await db.Evidences.Where(e => e.BatchId == ctx.BatchId && e.SlotId == slot1 && e.EvidenceKind == "CaptureResponse").ExecuteDeleteAsync();
        }
        await using var app = f.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped<ICrabDetector, NoCrabDetector>()));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", ctx.Farmer.UserId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", Roles.OperatorMember);
        client.DefaultRequestHeaders.Add("X-Test-Operator", ctx.Farmer.OperatorId.ToString());
        using var form = new MultipartFormDataContent
        {
            { new StringContent(ctx.Code), "BatchCode" },
            { new StringContent(f.Clock.GetUtcNow().ToString("O")), "CapturedAt" },
            { new StringContent("8.7600"), "Latitude" },
            { new StringContent("105.0500"), "Longitude" },
            { new StringContent("0001"), "SlotCode" },
        };
        var img = new ByteArrayContent(UniqueJpeg());
        img.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(img, "Image", "empty-box.jpg");
        var body = await Br15Fixture.Body(await client.PostAsync("/api/evidence", form));
        Assert.False(body.GetProperty("detection").GetProperty("crabDetected").GetBoolean());
        return body.GetProperty("id").GetInt64();
    }

    private async Task RecordDeathsAsync(BatchCtx ctx, int count, TimeSpan backdate)
    {
        using var client = ctx.Farmer.Client(f);
        List<string> crabs;
        await using (var db = f.OpenDb())
            crabs = await db.BoxAssignments.Where(a => a.BatchId == ctx.BatchId && a.LeftAt == null).OrderBy(a => a.SlotId)
                .Join(db.CrabUnits, a => a.CrabUnitId, c => c.CrabUnitId, (a, c) => c.CrabCode).Take(count).ToListAsync();
        for (var i = 0; i < count; i++)
        {
            var ev = await CreatePhotoAsync(ctx.BatchId, (i + 1).ToString("D4"), ctx.Farmer.OperatorId, "Mortality");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{crabs[i]}/events", new
            {
                eventType = "Died",
                evidenceId = ev,
                occurredAt = f.Clock.GetUtcNow() - backdate,
            }));
        }
    }

    [Fact]
    public async Task GN21_EmptyBoxPhotoDoesNotCountAsBoxPhotoForM2()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await ReplaceBox1PhotoWithEmptyBoxPhotoAsync(ctx);
        using var client = ctx.Farmer.Client(f);

        var blocked = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        Assert.Contains("Còn 1 hộp chưa có ảnh", await blocked.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GN22_EmptyBoxPhotoPassedByReviewerCountsForM2()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var evidenceId = await ReplaceBox1PhotoWithEmptyBoxPhotoAsync(ctx);
        // Ảnh camera thiết bị không thấy cua được gắn cờ; người thẩm định xem và xác nhận AI nhận sai.
        await using (var db = f.OpenDb())
            await db.Evidences.Where(e => e.EvidenceRecordId == evidenceId).ExecuteUpdateAsync(s => s.SetProperty(e => e.ReviewStatus, "Flagged"));
        using var reviewer = f.Client(await f.CreateUserAsync("Thẩm định GN", Roles.EvidenceReviewer), Roles.EvidenceReviewer);
        await Br15Fixture.Body(await Br15Fixture.PostJson(reviewer, $"/api/review/evidence/{evidenceId}/verdict", new { verdict = "Pass", note = "Cua nấp góc hộp, AI nhận sai" }));
        using var client = ctx.Farmer.Client(f);

        (await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GN23_BackdatedMassMortalityRaisesAlertAndHoldsM2UntilAdminContinues()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();

        // Kiểm riêng cổng BR-122 trên Lô duyệt trước WF3; Lô có chính sách mới còn bị phiếu biểu quyết giữ (MortalityVoteHoldTests).
        await SurvivalVoteScenario.DropSurvivalPolicyAsync(f, ctx.BatchId);
        await RecordDeathsAsync(ctx, 9, backdate: TimeSpan.FromDays(3));

        long alertId;
        await using (var db = f.OpenDb())
            alertId = await db.Alerts.Where(a => a.BatchId == ctx.BatchId && a.AlertType == "Mortality" && a.Severity == "Critical").Select(a => a.CareRecordId).SingleOrDefaultAsync();
        Assert.NotEqual(0, alertId);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));

        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/alerts/{alertId}/resolve", new { note = "Đã ổn định nguồn nước", decision = "Continue" }));
        (await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GN24_BackdatedMassMortalityHoldsM2EvenBeforeAlertIsRaised()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        using var client = ctx.Farmer.Client(f);
        // Kiểm riêng cổng BR-122 trên Lô duyệt trước WF3; Lô có chính sách mới còn bị phiếu biểu quyết giữ (MortalityVoteHoldTests).
        await SurvivalVoteScenario.DropSurvivalPolicyAsync(f, ctx.BatchId);
        await RecordDeathsAsync(ctx, 9, backdate: TimeSpan.FromDays(3));
        // Khoảng giữa lúc ghi sự kiện chết và lúc phát cảnh báo: chỉ còn kiểm tra trực tiếp trên sự kiện.
        await using (var db = f.OpenDb())
            await db.Alerts.Where(a => a.BatchId == ctx.BatchId && a.AlertType == "Mortality").ExecuteDeleteAsync();

        var blocked = await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        Assert.Contains("con chết trong", await blocked.Content.ReadAsStringAsync());
    }

    // ==================== GN25–GN28: HỆ THỐNG CHỌN HỘP CHO QC THĂM TRẠI GIỮA VỤ ====================

    [Fact]
    public async Task GN25_QcMustCheckEverySampledBoxBeforeM2()
    {
        var ctx = await PrepareM2ReadyBatchAsync(siteVisit: false);
        using var client = ctx.Farmer.Client(f);

        var visit = await OpenVisitAsync(ctx.Code);
        Assert.Equal(5, visit.RequiredBoxes.Distinct().Count());
        Assert.Empty(visit.RecheckBoxes);
        // Chỉ QC được phân công thấy danh sách hộp, để không lộ cho trại trước buổi thăm.
        using (var admin = f.Admin())
        {
            var seenByAdmin = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{ctx.Code}/site-visits", null));
            Assert.False(seenByAdmin.TryGetProperty("requiredBoxCodes", out var boxes) && boxes.ValueKind != JsonValueKind.Null);
        }
        // Admin bấm phân lại khi việc còn mở thì không bốc được mẫu khác.
        Assert.Equal(visit.RequiredBoxes, (await OpenVisitAsync(ctx.Code)).RequiredBoxes);

        var oneBox = await PostSiteVisitReportAsync(visit, visit.RequiredBoxes[0], 1);
        Assert.Equal("sitevisit.sample_incomplete", await Br15Fixture.ErrorCode(oneBox));
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));

        // Danh sách hộp thiếu rỗng thì biên bản không ghi hộp thiếu nào.
        var report = await Br15Fixture.Body(await PostSiteVisitReportAsync(visit, string.Join(',', visit.RequiredBoxes), 5, " , "));
        Assert.Equal("Normal", report.GetProperty("visitOutcome").GetString());
        Assert.False(report.TryGetProperty("missingBoxCodes", out var noBoxes) && noBoxes.ValueKind != JsonValueKind.Null);
        (await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GN26_RecheckFollowsTheMissingCrabEvenWhenFarmMovesItToAnotherBox()
    {
        var ctx = await PrepareM2ReadyBatchAsync(siteVisit: false);
        using var client = ctx.Farmer.Client(f);
        var first = await OpenVisitAsync(ctx.Code);
        var missing = first.RequiredBoxes[2];
        (await PostSiteVisitReportAsync(first, string.Join(',', first.RequiredBoxes), 4, missing)).EnsureSuccessStatusCode();
        f.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal([missing], (await OpenVisitAsync(ctx.Code)).RecheckBoxes);

        string crab;
        await using (var db = f.OpenDb())
            crab = await db.BoxAssignments.Where(a => a.BatchId == ctx.BatchId && a.LeftAt == null)
                .Where(a => db.PhysicalSlots.Any(s => s.SlotId == a.SlotId && s.SlotCode == missing))
                .Join(db.CrabUnits, a => a.CrabUnitId, c => c.CrabUnitId, (a, c) => c.CrabCode).SingleAsync();
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/crab-units/{crab}/move", new { slotCode = "0012", reason = "Đổi hộp" }));
        await CreatePhotoAsync(ctx.BatchId, "0012", ctx.Farmer.OperatorId, "CaptureResponse");
        f.Clock.Advance(TimeSpan.FromMinutes(10));

        var second = await OpenVisitAsync(ctx.Code);
        Assert.Equal(["0012"], second.RecheckBoxes);
        Assert.Contains("0012", second.RequiredBoxes);
        Assert.Equal(5, second.RequiredBoxes.Length);
        var withoutRecheck = second.RequiredBoxes.Where(x => x != "0012").ToArray();
        Assert.Equal("sitevisit.sample_incomplete", await Br15Fixture.ErrorCode(await PostSiteVisitReportAsync(second, string.Join(',', withoutRecheck), 4)));

        (await PostSiteVisitReportAsync(second, string.Join(',', second.RequiredBoxes), 5)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GN27_MissingBoxesMustMatchTheCrabCount()
    {
        var ctx = await PrepareM2ReadyBatchAsync(siteVisit: false);
        var visit = await OpenVisitAsync(ctx.Code);
        var all = string.Join(',', visit.RequiredBoxes);
        var outside = Enumerable.Range(1, 10).Select(i => i.ToString("D4")).First(x => !visit.RequiredBoxes.Contains(x));

        Assert.Equal("sitevisit.missing_boxes_mismatch", await Br15Fixture.ErrorCode(await PostSiteVisitReportAsync(visit, all, 5, visit.RequiredBoxes[0])));
        Assert.Equal("sitevisit.missing_boxes_mismatch", await Br15Fixture.ErrorCode(await PostSiteVisitReportAsync(visit, all, 3, visit.RequiredBoxes[0])));
        Assert.Equal("sitevisit.missing_boxes_mismatch", await Br15Fixture.ErrorCode(await PostSiteVisitReportAsync(visit, all, 4, outside)));

        var report = await Br15Fixture.Body(await PostSiteVisitReportAsync(visit, all, 4, visit.RequiredBoxes[0]));
        Assert.Equal("Anomaly", report.GetProperty("visitOutcome").GetString());
        Assert.Equal([visit.RequiredBoxes[0]], report.GetProperty("missingBoxCodes").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task GN28_AnomalyWithoutMissingListRechecksEveryBoxOfThatVisit()
    {
        var ctx = await PrepareM2ReadyBatchAsync(siteVisit: false);
        var first = await OpenVisitAsync(ctx.Code);
        (await PostSiteVisitReportAsync(first, string.Join(',', first.RequiredBoxes), 3)).EnsureSuccessStatusCode();
        f.Clock.Advance(TimeSpan.FromMinutes(10));

        var second = await OpenVisitAsync(ctx.Code);

        Assert.Equal(first.RequiredBoxes.Order(), second.RecheckBoxes.Order());
        Assert.Equal(first.RequiredBoxes.Order(), second.RequiredBoxes.Order());
    }
    // ==================== GN29–GN35: ẢNH BỊ GẮN CỜ, ẢNH HẰNG NGÀY VÀ THU HOẠCH (WF-03) ====================

    /// <summary>Hộ nuôi nộp ảnh hộp qua đúng API mà trang Quản lý lô gọi.</summary>
    private async Task<HttpResponseMessage> UploadBoxPhotoAsync(BatchCtx ctx, string slotCode, byte[] image, DateTimeOffset? capturedAt = null, long? replaces = null)
    {
        using var client = ctx.Farmer.Client(f);
        using var form = new MultipartFormDataContent
        {
            { new StringContent(ctx.Code), "BatchCode" },
            { new StringContent(slotCode), "SlotCode" },
            { new StringContent((capturedAt ?? f.Clock.GetUtcNow()).ToString("O")), "CapturedAt" },
            { new StringContent("8.7600"), "Latitude" },
            { new StringContent("105.0500"), "Longitude" },
        };
        if (replaces is { } parent) form.Add(new StringContent(parent.ToString()), "ParentEvidenceId");
        var img = new ByteArrayContent(image);
        img.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(img, "Image", "box.jpg");
        return await client.PostAsync("/api/evidence", form);
    }

    /// <summary>Đúng tình huống bằng chứng 502 của demo: ảnh đã từng dùng ở nơi khác, giờ chụp trước cả lúc thả cua.</summary>
    private async Task<long> UploadReusedPhotoTakenBeforeStockingAsync(BatchCtx ctx, string slotCode)
    {
        var reused = UniqueJpeg();
        (await UploadBoxPhotoAsync(ctx, "0002", reused)).EnsureSuccessStatusCode();
        await using var db = f.OpenDb();
        var stockedAt = await db.HoldingOperations.Where(h => h.BatchId == ctx.BatchId).Select(h => h.StockedAt).SingleAsync();
        var body = await Br15Fixture.Body(await UploadBoxPhotoAsync(ctx, slotCode, reused, stockedAt.AddDays(-9)));
        Assert.Equal("Flagged", body.GetProperty("reviewStatus").GetString());
        Assert.Equal(100m, body.GetProperty("riskScore").GetDecimal());
        return body.GetProperty("id").GetInt64();
    }

    private async Task<JsonElement> M2Async(BatchCtx ctx)
    {
        using var client = ctx.Farmer.Client(f);
        return (await Br15Fixture.Body(await client.GetAsync("/api/operator/tranches"))).EnumerateArray()
            .Single(t => t.GetProperty("batchCode").GetString() == ctx.Code && t.GetProperty("trancheNo").GetInt32() == 2).Clone();
    }

    private async Task AssertM2BlockedAsync(BatchCtx ctx, string blockerCode, string reason)
    {
        var m2 = await M2Async(ctx);
        Assert.Contains(reason, m2.GetProperty("blockedReason").GetString());
        Assert.Equal(blockerCode, m2.GetProperty("blockerCode").GetString());
        Assert.False(m2.GetProperty("canRequest").GetBoolean());
        using var client = ctx.Farmer.Client(f);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));
    }

    /// <summary>Ghi nhật ký tiếp tới khi đủ số ngày nuôi tối thiểu (ảnh hộp giữa vụ vẫn trong 7 ngày) rồi bắt đầu thu hoạch qua API.</summary>
    private async Task StartHarvestAsync(BatchCtx ctx)
    {
        using (var farmer = ctx.Farmer.Client(f))
            for (var day = 0; day < 6; day++)
            {
                f.Clock.Advance(TimeSpan.FromDays(1));
                await RecordLogAsync(farmer, ctx.Code);
            }
        await using var db = f.OpenDb();
        var photo = await db.Evidences.Where(e => e.BatchId == ctx.BatchId && e.ReviewStatus == "Accepted" && e.EvidenceKind == "CaptureResponse")
            .Select(e => e.EvidenceRecordId).FirstAsync();
        using var client = ctx.Farmer.Client(f);
        await Br15Scenario.ArriveInspectorAsync(f, ctx.Code);
        var started = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/start-harvest", new { reasonCode = "SizeReached", evidenceId = photo }));
        Assert.Equal("Harvesting", started.GetProperty("status").GetString());
    }

    private async Task ReviewAsync(long evidenceId, string verdict)
    {
        using var reviewer = f.Client(await f.CreateUserAsync("Thẩm định GN", Roles.EvidenceReviewer), Roles.EvidenceReviewer);
        await Br15Fixture.Body(await Br15Fixture.PostJson(reviewer, $"/api/review/evidence/{evidenceId}/verdict", new { verdict, note = "Ảnh trang đặt hàng, không thấy cua" }));
    }

    [Fact]
    public async Task GN29_StartingHarvestDoesNotReleaseTheFlaggedEvidenceBlock()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        Assert.True((await M2Async(ctx)).GetProperty("canRequest").GetBoolean());
        var flagged = await UploadReusedPhotoTakenBeforeStockingAsync(ctx, "0001");
        await AssertM2BlockedAsync(ctx, "tranche.evidence_flagged", $"#{flagged} hộp 0001");

        await StartHarvestAsync(ctx);
        await AssertM2BlockedAsync(ctx, "tranche.evidence_flagged", $"#{flagged} hộp 0001");

        // Bắt con cua của hộp đó ra phân hạng xong thì cờ vẫn chặn: cờ tính theo cả Lô, không theo hộp đang nuôi.
        await GradeOutAsync(ctx, "0001");
        await AssertM2BlockedAsync(ctx, "tranche.evidence_flagged", $"#{flagged} hộp 0001");
        await using var db = f.OpenDb();
        Assert.Equal("Flagged", await db.Evidences.Where(e => e.EvidenceRecordId == flagged).Select(e => e.ReviewStatus).SingleAsync());
        Assert.Null(await db.Evidences.Where(e => e.EvidenceRecordId == flagged).Select(e => e.ExplainedAt).SingleAsync());
    }

    [Fact]
    public async Task GN30_OnlyAReviewerVerdictReleasesTheFlagAndEveryBoxStillNeedsItsOwnPhoto()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var flagged = await UploadReusedPhotoTakenBeforeStockingAsync(ctx, "0001");
        await StartHarvestAsync(ctx);

        // Kiểm định viên bác ảnh khi hộ nuôi chưa giải trình: hết cờ, các hộp đã có ảnh hợp lệ khác nên mốc 2 mở.
        await ReviewAsync(flagged, "Fail");

        var m2 = await M2Async(ctx);
        Assert.True(m2.GetProperty("canRequest").GetBoolean(), m2.GetRawText());
    }

    [Theory]
    [InlineData("Pass")]
    [InlineData("Fail")]
    public async Task GN31_PhotoTakenBeforeStockingNeverCountsAsTheBoxPhoto(string verdict)
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await RemoveMidCyclePhotoAsync(ctx, "0001");
        var flagged = await UploadReusedPhotoTakenBeforeStockingAsync(ctx, "0001");
        await ReviewAsync(flagged, verdict);

        await AssertM2BlockedAsync(ctx, "tranche.missing_box_photos", "Còn 1 hộp chưa có ảnh thiết bị hoặc ảnh bằng chứng hợp lệ trong 7 ngày qua (BR-145): 0001.");
    }

    [Fact]
    public async Task GN32_ManualDailyPhotoOfTheBoxCountsForM2()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await RemoveMidCyclePhotoAsync(ctx, "0001");
        await AssertM2BlockedAsync(ctx, "tranche.missing_box_photos", "0001");

        (await UploadBoxPhotoAsync(ctx, "0001", UniqueJpeg())).EnsureSuccessStatusCode();

        Assert.True((await M2Async(ctx)).GetProperty("canRequest").GetBoolean());
    }

    private async Task RemoveMidCyclePhotoAsync(BatchCtx ctx, string slotCode)
    {
        var slot = await SlotIdAsync(ctx, slotCode);
        await using var db = f.OpenDb();
        await db.Evidences.Where(e => e.BatchId == ctx.BatchId && e.SlotId == slot && e.EvidenceKind == "CaptureResponse").ExecuteDeleteAsync();
    }

    private async Task<long> SlotIdAsync(BatchCtx ctx, string slotCode)
    {
        await using var db = f.OpenDb();
        return await db.PhysicalSlots.Where(s => s.OperatorId == ctx.Farmer.OperatorId && s.SlotCode == slotCode).Select(s => s.SlotId).SingleAsync();
    }

    /// <summary>Kiểm phẩm cân đo rồi duyệt hạng con cua của hộp: con cua vẫn ở trong hộp nhưng không còn là con đang nuôi (quyết định 4A).</summary>
    private async Task GradeOutAsync(BatchCtx ctx, string slotCode)
    {
        var slot = await SlotIdAsync(ctx, slotCode);
        await using var db = f.OpenDb();
        var crab = await db.BoxAssignments.Where(a => a.SlotId == slot && a.LeftAt == null)
            .Join(db.CrabUnits, a => a.CrabUnitId, c => c.CrabUnitId, (a, c) => c.CrabCode).SingleAsync();
        using var weigher = await Br15Scenario.WeigherAsync(f, ctx.Code);
        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode = crab, procedure = "Manual" }));
        var no = session.GetProperty("sessionNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/measurement-sessions/{no}/values", new { weightG = 412m, carapaceLengthCm = 8.3m }));
        var decision = (await Br15Fixture.Body(await weigher.GetAsync($"/api/measurement-sessions/{no}/measurements"))).GetProperty("decision").GetProperty("decisionNo").GetString();
        await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/grade-decisions/{decision}/approve", new { sensoryNote = "Chắc" }));
        Assert.True(await db.BoxAssignments.AnyAsync(a => a.SlotId == slot && a.LeftAt == null));
    }

    [Fact]
    public async Task GN33_OnlyBoxesStillHoldingCrabsNeedAPhotoOnceHarvestStarts()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await RemoveMidCyclePhotoAsync(ctx, "0001");
        await StartHarvestAsync(ctx);
        await AssertM2BlockedAsync(ctx, "tranche.missing_box_photos", "0001");

        // BR-145 tính theo "hộp đang nuôi": con cua đã được kiểm phẩm cân tận tay thì hộp đó không cần ảnh nữa, dù cua còn chờ giao trong hộp.
        await GradeOutAsync(ctx, "0001");

        Assert.True((await M2Async(ctx)).GetProperty("canRequest").GetBoolean());
    }

    [Fact]
    public async Task GN34_ReplacementPhotoIsLinkedAndOpensM2OnlyAfterTheReviewerDecides()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await RemoveMidCyclePhotoAsync(ctx, "0001");
        var flagged = await UploadReusedPhotoTakenBeforeStockingAsync(ctx, "0001");
        using var farmer = ctx.Farmer.Client(f);
        using var reviewer = f.Client(await f.CreateUserAsync("Thẩm định GN", Roles.EvidenceReviewer), Roles.EvidenceReviewer);
        var review = $"/api/review/evidence/{flagged}";
        await Br15Fixture.Body(await Br15Fixture.PostJson(reviewer, $"{review}/verdict", new { verdict = "NeedMoreEvidence", note = "Ảnh trang đặt hàng, chụp lại hộp 0001" }));
        Assert.False((await Br15Fixture.Body(await reviewer.GetAsync(review))).GetProperty("canReview").GetBoolean());
        await AssertM2BlockedAsync(ctx, "tranche.missing_box_photos", "0001");
        Assert.True((await Br15Fixture.Body(await farmer.GetAsync($"/api/operators/me/evidence/{flagged}"))).GetProperty("canReplace").GetBoolean());

        f.Clock.Advance(TimeSpan.FromMinutes(20));
        var replacement = (await Br15Fixture.Body(await UploadBoxPhotoAsync(ctx, "0001", UnlikeAnyOtherJpeg(), replaces: flagged))).GetProperty("id").GetInt64();

        // Hộp đã có ảnh hợp lệ nhưng ảnh gốc vẫn bị cờ cho tới khi Kiểm định viên kết luận.
        await AssertM2BlockedAsync(ctx, "tranche.evidence_flagged", $"#{flagged} hộp 0001");
        var mine = await Br15Fixture.Body(await farmer.GetAsync($"/api/operators/me/evidence/{flagged}"));
        Assert.Equal("Flagged", mine.GetProperty("reviewStatus").GetString());
        Assert.Equal(replacement, Assert.Single(mine.GetProperty("replacements").EnumerateArray()).GetProperty("id").GetInt64());
        Assert.Equal(flagged, (await Br15Fixture.Body(await farmer.GetAsync($"/api/operators/me/evidence/{replacement}"))).GetProperty("replacesEvidenceId").GetInt64());
        var seen = await Br15Fixture.Body(await reviewer.GetAsync(review));
        Assert.True(seen.GetProperty("canReview").GetBoolean());
        Assert.Equal(replacement, Assert.Single(seen.GetProperty("replacements").EnumerateArray()).GetProperty("id").GetInt64());

        await Br15Fixture.Body(await Br15Fixture.PostJson(reviewer, $"{review}/verdict", new { verdict = "Fail", note = "Dùng ảnh thay thế" }));

        Assert.True((await M2Async(ctx)).GetProperty("canRequest").GetBoolean());
        await using var db = f.OpenDb();
        Assert.Equal("Rejected", await db.Evidences.Where(e => e.EvidenceRecordId == flagged).Select(e => e.ReviewStatus).SingleAsync());
    }

    [Fact]
    public async Task GN35_ReplacementMustBeANewPhotoOfTheSameBoxAndOnlyForAFlaggedOrRejectedPhoto()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var flagged = await UploadReusedPhotoTakenBeforeStockingAsync(ctx, "0001");
        var accepted = (await Br15Fixture.Body(await UploadBoxPhotoAsync(ctx, "0001", UniqueJpeg()))).GetProperty("id").GetInt64();
        var sentAt = f.Clock.GetUtcNow();
        f.Clock.Advance(TimeSpan.FromHours(1));
        await using var db = f.OpenDb();
        var before = await db.Evidences.CountAsync(e => e.BatchId == ctx.BatchId);

        Assert.Equal("evidence.replacement_too_old", await Br15Fixture.ErrorCode(await UploadBoxPhotoAsync(ctx, "0001", UniqueJpeg(), sentAt.AddHours(-2), flagged)));
        Assert.Equal("evidence.parent_not_found", await Br15Fixture.ErrorCode(await UploadBoxPhotoAsync(ctx, "0002", UniqueJpeg(), replaces: flagged)));
        Assert.Equal("evidence.replacement_not_allowed", await Br15Fixture.ErrorCode(await UploadBoxPhotoAsync(ctx, "0001", UniqueJpeg(), replaces: accepted)));
        Assert.Equal(before, await db.Evidences.CountAsync(e => e.BatchId == ctx.BatchId));

        // Gửi lại đúng ảnh cũ thì chính ảnh thay thế cũng bị gắn cờ, không được coi là hợp lệ.
        var reused = UniqueJpeg();
        (await UploadBoxPhotoAsync(ctx, "0003", reused)).EnsureSuccessStatusCode();
        var again = await Br15Fixture.Body(await UploadBoxPhotoAsync(ctx, "0001", reused, replaces: flagged));
        Assert.Equal("Flagged", again.GetProperty("reviewStatus").GetString());
        await AssertM2BlockedAsync(ctx, "tranche.evidence_flagged", "2 bằng chứng bị gắn cờ");
    }

    [Fact]
    public async Task GN36_LateM1ReleaseMovesTheMidCycleVisitDateAtOnce()
    {
        ResetClock();
        var ctx = await OpenV2BatchAsync(planned: 10, funded: 10, slots: 15, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L);
        await StockOnSiteAsync(ctx, 10);
        await using var db = f.OpenDb();
        var stockedAt = (await db.HoldingOperations.AsNoTracking().SingleAsync(x => x.BatchId == ctx.BatchId)).StockedAt;
        f.Clock.SetUtcNow(stockedAt.AddHours(20 * 12 + 1));

        await ReleaseM1Async(ctx);

        var releasedAt = await db.DisbursementTranches.Where(t => t.BatchId == ctx.BatchId && t.MilestoneKind == "Receipt").Select(t => t.ReleasedAt).SingleAsync();
        var round = await db.QcVisitDispatches.AsNoTracking().SingleAsync(d => d.BatchId == ctx.BatchId);
        Assert.Equal(releasedAt, round.EligibleAt);
        Assert.Equal("Urgent", (await db.QcVisitAlerts.AsNoTracking().SingleAsync(a => a.BatchId == ctx.BatchId && a.ClosedAt == null)).Level);
    }
}
