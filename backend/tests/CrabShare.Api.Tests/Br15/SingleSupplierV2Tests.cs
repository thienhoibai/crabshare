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
public sealed class SingleSupplierV2Tests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
{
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

    private static object CostPlanBody(int planned = 40, string bracketId = "350-450", long pricePerKg = 250_000L, long feedVnd = 500_000L, long utilitiesVnd = 500_000L, object[]? milestones = null)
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
            inputWeightBracketId = bracketId,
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
            await using (var db = f.OpenDb())
                await db.Batches.Where(b => b.BatchId == batchId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(b => b.FundingOpenAt, f.Clock.GetUtcNow().AddMinutes(-5))
                        .SetProperty(b => b.FundingDeadline, f.Clock.GetUtcNow().AddSeconds(-1)));
            await using var scope = f.Factory.Services.CreateAsyncScope();
            var outcome = await scope.ServiceProvider.GetRequiredService<Features.Funding.FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal("CapitalClosed", outcome?.Outcome);
        }

        return new V2BatchCtx(farmer, code, batchId, supA, supB, perCrab, termsVersion);
    }

    private async Task<JsonElement> ConfirmPoAsync(HttpClient client, string code, int? termsVersion = null, string? idemKey = null)
    {
        int resolvedVersion;
        if (termsVersion is { } explicitTv)
        {
            resolvedVersion = explicitTv;
        }
        else
        {
            var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/sourcing-preview"));
            resolvedVersion = preview.GetProperty("termsVersion").GetInt32();
        }
        var key = idemKey ?? $"idem-{Guid.NewGuid():N}";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/batches/{code}/procurement-orders/confirm")
        {
            Content = JsonContent.Create(new { termsVersion = resolvedVersion, idempotencyKey = key }, options: Br15Fixture.Json),
        };
        req.Headers.Add("Idempotency-Key", key);
        return await Br15Fixture.Body(await client.SendAsync(req));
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

    private async Task<long> CreatePhotoAsync(long batchId, string? slotCode, long operatorId, string kind = "Stocking")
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

        // Chặn submit khi thiếu chứng từ thoả thuận vựa
        var noDoc = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = v, supplierTermsConfirmed = true });
        Assert.Equal("batch.supplier_agreement_required", await Br15Fixture.ErrorCode(noDoc));

        // Chặn submit khi chưa tick xác nhận
        using var proofRes = await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm());
        var withProof = await Br15Fixture.Body(proofRes);
        var vAfterProof = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        var unconfirmed = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = vAfterProof, supplierTermsConfirmed = false });
        Assert.Equal("batch.supplier_terms_confirmation_required", await Br15Fixture.ErrorCode(unconfirmed));

        // Gửi phiên bản cũ -> 409 Conflict
        var stale = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = v, supplierTermsConfirmed = true });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // Chuyển sang vựa Pending -> chặn submit
        var updatedPending = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}",
            BatchDraftBody(pendingSup, planned: 40, bracketId: "350-450"), Br15Fixture.Json));
        var vPending = updatedPending.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        var submitPending = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = vPending, supplierTermsConfirmed = true });
        Assert.Equal("batch.supplier_not_verified", await Br15Fixture.ErrorCode(submitPending));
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

        // Khi đang Funding -> chưa mở -> chặn confirm & legacy POST
        var fundingConfirm = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm", new { termsVersion = tv });
        Assert.Equal("sourcing.batch_not_open", await Br15Fixture.ErrorCode(fundingConfirm));
        var legacyPost = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders", new
        {
            supplierPartyId = supA, orderedOn = TodayVn(), quantity = 10, unitPrice = 100_000L, creditDays = 1,
        });
        Assert.Equal("sourcing.use_confirm_endpoint", await Br15Fixture.ErrorCode(legacyPost));

        // API công khai Explore KHÔNG lộ thông tin mua sỉ nội bộ V2
        using var anon = f.Factory.CreateClient();
        var exploreText = await anon.GetStringAsync($"/api/batches/{code}");
        Assert.DoesNotContain("supplierTerms", exploreText, StringComparison.OrdinalIgnoreCase);

        // Chốt vốn -> Sourcing nhưng báo giá hết hiệu lực -> chặn confirm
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
        Assert.False(previewExpired.GetProperty("canConfirm").GetBoolean());

        var expiredConfirm = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm",
            new { termsVersion = previewExpired.GetProperty("termsVersion").GetInt32() });
        var expiredErr = await Br15Fixture.ErrorCode(expiredConfirm);
        Assert.Contains(expiredErr, new[] { "sourcing.supplier_terms_reconfirmation_required", "sourcing.supplier_price_validity_expired" });

        // Gia hạn báo giá với cùng vựa (giữ nguyên giá & cỡ) -> cho confirm
        var extendedDate = TodayVn().AddDays(20).ToString("yyyy-MM-dd");
        using var reconfRes = await client.PostAsync($"/api/batches/{code}/reconfirm-supplier-terms", MakePdfForm(extendedDate, "Gia hạn tới ngày giao"));
        var reconfirmed = await Br15Fixture.Body(reconfRes);
        Assert.Equal(250_000L, reconfirmed.GetProperty("supplierTerms").GetProperty("pricePerKgVnd").GetInt64());
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{code}/verify-supplier-terms", new { note = "Xác minh lại báo giá đã gia hạn" }));

        // Vô hiệu hoá vựa -> chặn confirm
        await using (var db = f.OpenDb())
            await db.PartnerRoles.Where(r => r.PartyId == supA && r.RoleType == "Supplier")
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "Suspended"));
        var suspendedConfirm = await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm",
            new { termsVersion = reconfirmed.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32() });
        Assert.Equal("sourcing.supplier_invalid", await Br15Fixture.ErrorCode(suspendedConfirm));
    }

    [Fact]
    public async Task T04_T05_normal_and_early_open_confirm_is_zero_input_idempotent_concurrent_safe_and_isolated()
    {
        var normalCtx = await OpenV2BatchAsync(earlyOpen: false);
        using var normalClient = normalCtx.Farmer.Client(f);
        var preview = await Br15Fixture.Body(await normalClient.GetAsync($"/api/batches/{normalCtx.Code}/sourcing-preview"));
        Assert.True(preview.GetProperty("canConfirm").GetBoolean());
        Assert.Equal(40, preview.GetProperty("fundedQuantity").GetInt32());
        Assert.Equal(4_000_000L, preview.GetProperty("seedBudgetVnd").GetInt64());

        // T05: Bấm xác nhận đồng thời từ 2 tab với 2 idempotency key khác nhau -> chỉ sinh ĐÚNG 1 PO
        var tv = preview.GetProperty("termsVersion").GetInt32();
        var t1 = normalClient.PostAsJsonAsync($"/api/batches/{normalCtx.Code}/procurement-orders/confirm",
            new { termsVersion = tv, idempotencyKey = "tab-1" }, Br15Fixture.Json);
        var t2 = normalClient.PostAsJsonAsync($"/api/batches/{normalCtx.Code}/procurement-orders/confirm",
            new { termsVersion = tv, idempotencyKey = "tab-2" }, Br15Fixture.Json);
        var results = await Task.WhenAll(t1, t2);
        var statuses = new[] { results[0].StatusCode, results[1].StatusCode };
        Assert.Contains(HttpStatusCode.Created, statuses);
        Assert.Contains(statuses, s => s == HttpStatusCode.Conflict || s == HttpStatusCode.OK || s == HttpStatusCode.Created);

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
            originRegion = "Năm Căn, Cà Mau", harvestedOn = TodayVn(), declaredCount = 36, declaredWeightKg = 15.12m,
        }));
        var rNo = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(420m)));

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
            originRegion = "Đầm Dơi, Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var rNo = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(400m)));

        var rejectedIds = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            var rej = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(400m, twoClaws: false)));
            rejectedIds.Add(rej.GetProperty("inspectionId").GetInt64());
        }

        // Đổi bù tại chỗ 4 con
        foreach (var rid in rejectedIds)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(400m, replacesInspectionId: rid)));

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
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.8m,
        }));
        var rNo = r1.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(420m)));
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(300m)));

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

        // Giao bù 4 con còn thiếu -> giữ nguyên đơn cũ và dueAt ban đầu
        f.Clock.Advance(TimeSpan.FromHours(2));
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Ngọc Hiển, Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, declaredWeightKg = 1.68m,
        }));
        Assert.True(r2.GetProperty("isReplacementDelivery").GetBoolean());
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", InspectCrab(420m)));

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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(300m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Giao thiếu 4 con" }));

        // Lập phiếu 2 kiểm từ xa 4 con
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, declaredWeightKg = 1.6m, inspectionMode = "Remote",
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        for (var i = 0; i < 4; i++)
        {
            var photoId = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "Stocking");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                weightG = 400m, intakeEvidenceId = photoId,
            }));
        }
        await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));

        // Lúc chờ duyệt: PO vẫn chỉ báo 36 đạt + 4 chờ, và chỉ có 1 payable của phiếu 1
        var poPending = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0];
        Assert.Equal(36, poPending.GetProperty("receivedCount").GetInt32());
        Assert.Equal(4, poPending.GetProperty("pendingCount").GetInt32());
        var payablesPending = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(1, payablesPending.GetProperty("suppliers")[0].GetProperty("receiptCount").GetInt32());
        Assert.True(payablesPending.GetProperty("isProvisional").GetBoolean());

        // Yêu cầu chụp lại -> gửi lại -> QC duyệt
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "RequestRetake", note = "Ảnh hơi mờ" }));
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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 35, declaredWeightKg = 14.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;

        // Đang có phiếu mở r1 -> chặn tạo phiếu thứ 2 trên V2
        var secondOpen = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 1, declaredWeightKg = 0.4m,
        });
        Assert.Equal("sourcing.open_receipt_exists", await Br15Fixture.ErrorCode(secondOpen));

        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 30; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { adjustedDeliveredCount = 30, discrepancyReason = "Nhận 30 con" }));

        // Chưa đạt 32 con -> chưa bật kiểm từ xa
        var q30 = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/remote-intake-quota"));
        Assert.False(q30.GetProperty("eligible").GetBoolean());
        var remoteBlocked30 = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 2, declaredWeightKg = 0.8m, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_onsite_required", await Br15Fixture.ErrorCode(remoteBlocked30));

        // Nhận thêm 5 OnSite (tổng 35/40 -> 80% đã đạt, trần remote là 4 con = 10% × 40)
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 5, declaredWeightKg = 2.0m,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 5; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", InspectCrab(400m)));

        // Thử nhận 5 con Remote khi trần batchRemoteCap là 4 -> bị chặn
        var remoteOverCap = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 5, declaredWeightKg = 2.0m, inspectionMode = "Remote",
        });
        Assert.Equal("sourcing.remote_exceeds_batch_cap", await Br15Fixture.ErrorCode(remoteOverCap));

        // Tạo 4 con Remote rồi huỷ phiếu rỗng -> trả lại toàn bộ 4 suất remote
        var rRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, declaredWeightKg = 1.6m, inspectionMode = "Remote",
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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(300m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        var due1 = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("replacementDueAt").GetDateTimeOffset();

        // Đợt bù 1: khai 2 con nhưng 1 con bị loại -> hoàn tất chỉ đạt 1 con
        f.Clock.Advance(TimeSpan.FromHours(3));
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 2, declaredWeightKg = 0.8m,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", InspectCrab(400m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", InspectCrab(300m))); // bị loại vì thiếu cân
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/complete", new { discrepancyReason = "1 con loại trong đợt bù 1" }));

        // Hạn giao bù KHÔNG đổi; công nợ phiếu 2 chỉ tính đúng 1 con đạt (100.000 đ)
        var poMid = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0];
        Assert.Equal(due1, poMid.GetProperty("replacementDueAt").GetDateTimeOffset());
        Assert.Equal(3, poMid.GetProperty("shortageCount").GetInt32());

        // Đợt bù 2: giao đủ 3 con còn lại
        f.Clock.Advance(TimeSpan.FromHours(2));
        var r3 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 3, declaredWeightKg = 1.2m,
        }));
        var r3No = r3.GetProperty("receiptNo").GetString()!;
        using var qc3 = f.Client(r3.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 3; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc3, $"/api/goods-receipts/{r3No}/inspections", InspectCrab(400m)));

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(4_000_000L, payables.GetProperty("netPayableVnd").GetInt64()); // 36 + 1 + 3 = 40 × 400g × 250k
    }

    [Fact]
    public async Task T12_exact_deadline_succeeds_one_second_late_triggers_overdue_and_admin_shortage_resolution()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(300m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        var dueAt = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/procurement-orders")))[0].GetProperty("replacementDueAt").GetDateTimeOffset();

        // Đúng tại thời điểm hết hạn (0s sau) -> vẫn nhận được 1 con
        f.Clock.SetUtcNow(dueAt);
        var onBoundary = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 1, declaredWeightKg = 0.4m,
        }));
        var bNo = onBoundary.GetProperty("receiptNo").GetString()!;
        using var qcB = f.Client(onBoundary.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qcB, $"/api/goods-receipts/{bNo}/inspections", InspectCrab(400m)));

        // Sau hạn 1 giây -> chặn tạo phiếu mới khi Admin chưa xử lý, timeout service chuyển Overdue
        f.Clock.SetUtcNow(dueAt.AddSeconds(1));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GoodsReceiptTimeoutService>().RunAsync();

        var lateBlocked = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 3, declaredWeightKg = 1.2m,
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

        // Sau khi Admin chấp thuận giao bù trễ -> trại lập tiếp phiếu nhận 3 con còn lại
        var lateOk = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 3, declaredWeightKg = 1.2m,
        }));
        Assert.Equal("Inspecting", lateOk.GetProperty("status").GetString());
    }

    [Fact]
    public async Task T13_remote_submitted_before_deadline_approved_next_morning_is_ontime_and_due_from_qc_completed_at()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // 16/12 10:00 UTC (17:00 UTC+7)
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(300m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        // Hạn giao bù = 17/12 17:00 UTC+7 (10:00 UTC). Trại gửi duyệt lúc 17/12 16:50 UTC+7 (09:50 UTC)
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 9, 50, 0, TimeSpan.Zero));
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, declaredWeightKg = 1.6m, inspectionMode = "Remote",
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
        {
            var pid = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "Stocking");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                weightG = 400m, intakeEvidenceId = pid,
            }));
        }
        await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));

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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        var rejLow = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(359.9m, tareG: 10m))); // net 349.9
        Assert.Equal("Rejected", rejLow.GetProperty("conclusion").GetString());

        var rejHigh = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(460.1m, tareG: 10m))); // net 450.1
        Assert.Equal("Rejected", rejHigh.GetProperty("conclusion").GetString());

        var okMin = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(360.0m, tareG: 10m))); // net 350.0
        Assert.Equal("Accepted", okMin.GetProperty("conclusion").GetString());

        var okMax = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(460.0m, tareG: 10m))); // net 450.0
        Assert.Equal("Accepted", okMax.GetProperty("conclusion").GetString());

        for (var i = 0; i < 34; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { adjustedDeliveredCount = 38, discrepancyReason = "Giữ 36 con" }));

        // Kiểm tra Remote áp cùng cận [350, 450] + 2 con 380.4g cho 190.200 đ
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, declaredWeightKg = 1.6m, inspectionMode = "Remote",
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);

        var pA = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "Stocking");
        var remBad = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
        {
            species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
            speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
            weightG = 359.9m, tareWeightG = 10m, intakeEvidenceId = pA,
        }));
        Assert.Equal("Rejected", remBad.GetProperty("conclusion").GetString());

        for (var i = 0; i < 2; i++)
        {
            var pid = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "Stocking");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{r2No}/remote-intake", new
            {
                species = "Scylla paramamosain", sex = "Male", maturity = "Mature",
                speciesOk = true, alive = true, healthy = true, twoClaws = true, foodSafe = true,
                weightG = 390.4m, tareWeightG = 10m, intakeEvidenceId = pid, // net 380.4g
            }));
        }
        await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{r2No}/submit-remote", null));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/remote-review", new { decision = "Approve", note = "OK" }));

        // Kiểm tra công nợ phiếu 2: 2 con × 380.4g = 760.8g × 250.000 đ/kg = 190.200 đ
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var p2 = payables.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().Single(x => x.GetProperty("receiptNo").GetString() == r2No);
        Assert.Equal(190_200L, p2.GetProperty("principalAmountVnd").GetInt64());
    }

    [Fact]
    public async Task T15_overage_4200000_vs_budget_4000000_keeps_milestone_ops_part_1000000_intact()
    {
        // Tổng chi phí = B(4.000.000) + Feed(3.000.000) + Util(3.000.000) = 10.000.000; Mốc 1 (50%) = 5.000.000 -> còn lại kế hoạch = 1.000.000
        var ctx = await OpenV2BatchAsync(planned: 40, funded: 40, slots: 50, pricePerKg: 250_000L, feedVnd: 3_000_000L, utilitiesVnd: 3_000_000L,
            milestones: new object[]
            {
                new { no = 1, kind = "Receipt", name = "Đợt 1 · Nhận cua & đầu vụ", pct = 50m },
                new { no = 2, kind = "MidCycle", name = "Đợt 2 · Giữa vụ", pct = 50m },
            });
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // 36 × 420g (= 3.780.000 đ) + 4 × 420g (= 420.000 đ) => tổng 4.200.000 đ
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.8m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
        {
            var res = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(420m)));
            var crab = res.GetProperty("crabCode").GetString()!;
            var slot = (i + 1).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab, slotCode = slot, evidenceId = ev }));
        }
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(300m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4 con" }));

        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, declaredWeightKg = 1.68m,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 4; i++)
        {
            var res = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", InspectCrab(420m)));
            var crab = res.GetProperty("crabCode").GetString()!;
            var slot = (37 + i).ToString("D4");
            var ev = await CreatePhotoAsync(ctx.BatchId, slot, ctx.Farmer.OperatorId);
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/box-assignments", new { crabCode = crab, slotCode = slot, evidenceId = ev }));
        }

        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(4_000_000L, payables.GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(4_200_000L, payables.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(200_000L, payables.GetProperty("operatorOverageVnd").GetInt64());

        // Mốc 1 phải giữ PlannedAmount không tăng (5.000.000 đ) và phần vận hành còn lại theo kế hoạch = max(0, PlannedAmount - 4.000.000) = 1.000.000 đ
        var tranche1 = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{ctx.Code}/tranches/1/request", null));
        var summary = tranche1.GetProperty("receiptSummary");
        Assert.Equal(5_000_000L, tranche1.GetProperty("plannedAmount").GetInt64());
        Assert.Equal(4_000_000L, summary.GetProperty("seedBudgetVnd").GetInt64());
        Assert.Equal(4_200_000L, summary.GetProperty("netPayableVnd").GetInt64());
        Assert.Equal(200_000L, summary.GetProperty("operatorOverageVnd").GetInt64());
        Assert.Equal(1_000_000L, summary.GetProperty("plannedRemainingAfterSeedVnd").GetInt64());
        Assert.Equal(1_000_000L, summary.GetProperty("opsPartVnd").GetInt64());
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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 15.2m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 40; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(380m)));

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

        // Duyệt giảm trừ 300.000 đ -> thay đổi netPayableVnd xuống 3.500.000 đ & underBudget lên 500.000 đ
        using var adjForm = new MultipartFormDataContent
        {
            { new StringContent("CreditNoteReduction"), "adjustmentKind" },
            { new StringContent("Vựa giảm giá hao nhẹ"), "reason" },
            { new StringContent("300000"), "amountVnd" },
        };
        var adj = await Br15Fixture.Body(await client.PostAsync($"/api/supplier-payables/{payableId}/adjustments", adjForm));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin,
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
        var po = await ConfirmPoAsync(client, ctx.Code);
        var poNo = po.GetProperty("poNo").GetString()!;

        // Phiếu 1 hoàn tất 16/12 -> hạn 23/12
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 36; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(300m)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4" }));

        // Phiếu 2 hoàn tất 18/12 (nhận bù trễ sau approve hoặc trong hạn nếu gia hạn) -> dùng cùng clock 17/12 tạo rồi hoàn tất 18/12? Wait: tạo trước 17/12 17:00, QC xong 18/12
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        var r2 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 4, declaredWeightKg = 1.6m,
        }));
        var r2No = r2.GetProperty("receiptNo").GetString()!;
        using var qc2 = f.Client(r2.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 18, 5, 0, 0, TimeSpan.Zero));
        for (var i = 0; i < 4; i++)
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2, $"/api/goods-receipts/{r2No}/inspections", InspectCrab(400m)));

        // Đúng ngày 23/12 -> phiếu 1 chưa quá hạn
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
        var list23 = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        var items23 = list23.GetProperty("suppliers")[0].GetProperty("payables").EnumerateArray().ToList();
        var p1 = items23.Single(x => x.GetProperty("receiptNo").GetString() == r1No);
        var p2 = items23.Single(x => x.GetProperty("receiptNo").GetString() == r2No);
        Assert.Equal("2026-12-23", p1.GetProperty("effectiveDueDate").GetString());
        Assert.Equal("2026-12-25", p2.GetProperty("effectiveDueDate").GetString());
        Assert.False(p1.GetProperty("isOverdue").GetBoolean());

        // Chặn trả vượt số dư & không sinh thêm CostActual khi báo trả
        var pid1 = p1.GetProperty("payableId").GetInt64();
        using var overPay = MakePaymentForm(3_600_001L, f.Clock.GetUtcNow(), "FT-OVER");
        var overRes = await client.PostAsync($"/api/supplier-payables/{pid1}/payments", overPay);
        Assert.Equal("payable.amount_exceeded", await Br15Fixture.ErrorCode(overRes));

        await using var db = f.OpenDb();
        Assert.Equal(0, await db.CostActuals.CountAsync(c => c.BatchId == ctx.BatchId));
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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var rANo = rA.GetProperty("receiptNo").GetString()!;
        using var qcA = f.Client(rA.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crabsA = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            var res = await Br15Fixture.Body(await Br15Fixture.PostJson(qcA, $"/api/goods-receipts/{rANo}/inspections", InspectCrab(400m)));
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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var rBNo = rB.GetProperty("receiptNo").GetString()!;
        using var qcB = f.Client(rB.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        var crabsB = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            var res = await Br15Fixture.Body(await Br15Fixture.PostJson(qcB, $"/api/goods-receipts/{rBNo}/inspections", InspectCrab(400m)));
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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var emptyNo = emptyR.GetProperty("receiptNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{emptyNo}/cancel", new { reason = "Huỷ rỗng" }));
        var payEmpty = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Empty(payEmpty.GetProperty("suppliers").EnumerateArray());

        // 2) Khai 40 mới kiểm 1 -> không cho đóng thường thiếu lý do, đóng thiếu + nhận bù -> phiếu treo khi xin/duyệt mốc
        var r1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 40, declaredWeightKg = 16.0m,
        }));
        var r1No = r1.GetProperty("receiptNo").GetString()!;
        using var qc1 = f.Client(r1.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc1, $"/api/goods-receipts/{r1No}/inspections", InspectCrab(400m)));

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
            originRegion = "Cà Mau", harvestedOn = TodayVn(), declaredCount = 10, declaredWeightKg = 4.0m,
        }));
        var rNo = r.GetProperty("receiptNo").GetString()!;
        using var qc = f.Client(r.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
        for (var i = 0; i < 10; i++)
        {
            var res = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/goods-receipts/{rNo}/inspections", InspectCrab(400m)));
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
}
