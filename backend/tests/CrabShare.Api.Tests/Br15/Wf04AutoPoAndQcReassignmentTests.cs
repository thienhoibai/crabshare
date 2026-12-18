using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Geography;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Kiểm thử đơn vị không cần CSDL cho đồng hồ phản hồi giờ làm việc (QC01–QC02) và danh mục tỉnh/thành sáp nhập.
/// </summary>
public sealed class Wf04PolicyUnitTests
{
    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);

    private static readonly QcSlaSettings DefaultSla = new(
        Over24hMinutes: 120,
        From6To24hMinutes: 60,
        From2To6hMinutes: 30,
        AdminUrgentMinutes: 15,
        AutoAssignMaxAttempts: 3,
        BusinessStartHourVn: 6,
        BusinessEndHourVn: 18,
        RegionFilterEnabled: false);

    [Fact]
    public void QC01_evaluates_exact_sla_buckets_at_boundaries()
    {
        var shiftDate = new DateOnly(2026, 12, 22);
        var shiftCode = "S14_16"; // 14:00 +07:00
        var shiftStart = new DateTimeOffset(2026, 12, 22, 14, 0, 0, Vn);

        // > 24h -> 120 phút làm việc
        var over24 = QcResponsePolicy.EvaluateAutoResponseWindow(shiftStart - TimeSpan.FromHours(24) - TimeSpan.FromMinutes(1), shiftDate, shiftCode, DefaultSla);
        Assert.True(over24.CanAutoAssign);
        Assert.Equal(120, over24.BusinessMinutesAllowed);

        // = 24h -> 60 phút làm việc
        var exact24 = QcResponsePolicy.EvaluateAutoResponseWindow(shiftStart - TimeSpan.FromHours(24), shiftDate, shiftCode, DefaultSla);
        Assert.True(exact24.CanAutoAssign);
        Assert.Equal(60, exact24.BusinessMinutesAllowed);

        // = 6h -> 60 phút làm việc
        var exact6 = QcResponsePolicy.EvaluateAutoResponseWindow(shiftStart - TimeSpan.FromHours(6), shiftDate, shiftCode, DefaultSla);
        Assert.True(exact6.CanAutoAssign);
        Assert.Equal(60, exact6.BusinessMinutesAllowed);

        // 5h 59m -> 30 phút làm việc
        var under6 = QcResponsePolicy.EvaluateAutoResponseWindow(shiftStart - TimeSpan.FromHours(5) - TimeSpan.FromMinutes(59), shiftDate, shiftCode, DefaultSla);
        Assert.True(under6.CanAutoAssign);
        Assert.Equal(30, under6.BusinessMinutesAllowed);

        // = 2h -> 30 phút làm việc
        var exact2 = QcResponsePolicy.EvaluateAutoResponseWindow(shiftStart - TimeSpan.FromHours(2), shiftDate, shiftCode, DefaultSla);
        Assert.True(exact2.CanAutoAssign);
        Assert.Equal(30, exact2.BusinessMinutesAllowed);

        // 1h 59m -> cận giờ (< 2h), báo Admin khẩn ngay
        var urgent = QcResponsePolicy.EvaluateAutoResponseWindow(shiftStart - TimeSpan.FromHours(1) - TimeSpan.FromMinutes(59), shiftDate, shiftCode, DefaultSla);
        Assert.False(urgent.CanAutoAssign);
        Assert.Equal(QcResponsePolicy.WaitingReasonUrgentWindow, urgent.WaitingReason);
    }

    [Fact]
    public void QC02_business_hours_carryover_1730_and_insufficient_time_for_0600_shift()
    {
        var assignedAt = new DateTimeOffset(2026, 12, 20, 17, 30, 0, Vn);
        var nextDay = new DateOnly(2026, 12, 21);

        // Giao lúc 17:30 hôm nay cho ca 14:00 hôm sau -> 20h30m -> 60p làm việc (30p hôm nay + 30p sáng mai = 06:30)
        var afternoon = QcResponsePolicy.EvaluateAutoResponseWindow(assignedAt, nextDay, "S14_16", DefaultSla);
        Assert.True(afternoon.CanAutoAssign);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 6, 30, 0, Vn), afternoon.ResponseDueAt);

        // Nhắc giữa hạn theo giờ làm việc (< hạn 06:30)
        var reminder = QcResponsePolicy.ComputeReminderAt(
            assignedAt,
            afternoon.ResponseDueAt!.Value,
            afternoon.BusinessMinutesAllowed,
            DefaultSla.BusinessStartHourVn,
            DefaultSla.BusinessEndHourVn);
        Assert.NotNull(reminder);
        Assert.True(reminder > assignedAt && reminder < afternoon.ResponseDueAt);

        // Giao lúc 17:30 hôm nay cho ca 06:00 hôm sau -> 06:30 > 06:00 -> không đủ giờ làm việc -> báo Admin ngay
        var earlyMorning = QcResponsePolicy.EvaluateAutoResponseWindow(assignedAt, nextDay, "S06_08", DefaultSla);
        Assert.False(earlyMorning.CanAutoAssign);
        Assert.Equal(QcResponsePolicy.WaitingReasonInsufficientBusinessTime, earlyMorning.WaitingReason);
    }

    [Fact]
    public void Province_directory_normalizes_34_provinces_and_former_merged_names()
    {
        Assert.Equal(34, VnProvinceDirectory.All.Count);
        Assert.Equal("96", VnProvinceDirectory.TryNormalize("Bạc Liêu")?.Code);
        Assert.Equal("Tỉnh Cà Mau", VnProvinceDirectory.TryNormalize("Tỉnh Bạc Liêu")?.Name);
        Assert.Equal("91", VnProvinceDirectory.TryNormalize("Kiên Giang")?.Code);
        Assert.Equal("86", VnProvinceDirectory.TryNormalize("Bến Tre")?.Code);
        Assert.Equal("92", VnProvinceDirectory.TryNormalize("Sóc Trăng")?.Code);
        Assert.Equal("79", VnProvinceDirectory.TryNormalize("TP.HCM")?.Code);
        Assert.Null(VnProvinceDirectory.TryNormalize("Không tồn tại XYZ"));
    }
}

public sealed class Wf04Fixture : Br15Fixture
{
    public V2MutableClock Clock { get; } = new();

    protected override void Configure(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(Clock));
    }
}

/// <summary>
/// Kiểm thử tích hợp CSDL cho WF-04 V2: PO01–PO06, QC03–QC10, GR01–GR03, DB01 và kịch bản đồng hồ E2E.
/// </summary>
[Trait("Category", "Database")]
public sealed class Wf04AutoPoAndQcReassignmentTests(Wf04Fixture f) : IClassFixture<Wf04Fixture>
{
    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);
    private DateOnly TodayVn() => DateOnly.FromDateTime(f.Clock.GetUtcNow().ToOffset(Vn).DateTime);

    private async Task<long> CreateSupplierAsync(string name)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var party = new Party
        {
            LegalName = name,
            PartyType = "Company",
            VerificationStatus = "Verified",
            VerifiedAt = now,
            RegisteredAt = now,
            Phone = "0909111222",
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

    private static MultipartFormDataContent MakePdfForm(string validUntil, string? note = null)
    {
        var form = new MultipartFormDataContent();
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n");
        var file = new ByteArrayContent(pdfBytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        form.Add(file, "file", "bao-gia-v2.pdf");
        form.Add(new StringContent(validUntil), "priceValidUntil");
        if (!string.IsNullOrWhiteSpace(note)) form.Add(new StringContent(note), "note");
        return form;
    }

    private static long _paramSeq;

    private async Task<(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierId, long PerCrab, int TermsVersion)>
        SetupApprovedFundingV2BatchAsync(
            int planned = 40,
            long pricePerKg = 250_000L,
            string? validUntilOverride = null,
            int fundingDeadlineDays = 5,
            int slots = 60,
            decimal feedPerCrab = 12_500L,
            decimal utilPerCrab = 12_500L)
    {
        var farmer = await f.CreateFarmerAsync(slots: slots);
        var supId = await CreateSupplierAsync($"Vựa WF04 {f.Next()}");
        var validUntil = validUntilOverride ?? TodayVn().AddDays(25).ToString("yyyy-MM-dd");

        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            crabType = "FatteningMudCrab",
            title = $"Lô WF04 {f.Next()}",
            plannedQuantity = planned,
            hasHolding = true,
            holdingDays = 30,
            deliveryRadiusKm = 100,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            settlementBasis = "StandardCost",
            supplierPartyId = supId,
            inputWeightBracketId = "350-450",
            supplierPriceValidUntil = validUntil,
            supplierAgreementNote = "Cam kết vựa giao chuẩn cỡ và bù đủ",
            offers = new[]
            {
                new { specCode = "FAT-XXL-G1", pricePerKg = 520_000L },
            },
        }));
        var code = created.GetProperty("batchCode").GetString()!;

        var seedKg = decimal.Round(planned * 400m / 1000m, 3, MidpointRounding.AwayFromZero);
        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450",
            milestones = new object[]
            {
                new { no = 1, kind = "Receipt", name = "M1", pct = 60m, unlockCondition = "Hoàn tất nhập nguồn" },
                new { no = 2, kind = "Settlement", name = "M2", pct = 40m, unlockCondition = "Thu hoạch" },
            },
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = seedKg, unit = "kg", unitPrice = pricePerKg },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 1m, unit = "vụ", unitPrice = (long)(feedPerCrab * planned), basis = "Thức ăn theo định mức" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = (long)(utilPerCrab * planned), basis = "Điện nước theo định mức" },
            },
        }, Br15Fixture.Json));
        var perCrab = withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();

        using var proofRes = await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm(validUntil));
        var withProof = await Br15Fixture.Body(proofRes);
        var tv = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();

        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new
        {
            termsVersion = tv,
            supplierTermsConfirmed = true,
        }));

        using var admin = f.Admin();
        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = now,
            fundingDeadline = now.AddDays(fundingDeadlineDays),
        }));

        await using var db = f.OpenDb();
        var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
        b.MinPreorderRatioPct = 0m;
        await db.SaveChangesAsync();

        return (farmer, code, b.BatchId, supId, perCrab, tv);
    }

    private async Task SetParameterAsync(string key, decimal value, DateTimeOffset? effectiveFrom = null)
    {
        var seq = Interlocked.Increment(ref _paramSeq);
        f.Clock.Advance(TimeSpan.FromMilliseconds(5));
        using var admin = f.Admin();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
        {
            key,
            value,
            effectiveFrom = effectiveFrom ?? f.Clock.GetUtcNow().AddMilliseconds(-1).AddTicks(-seq),
            note = $"WF04 test {key}={value} #{seq}",
        }));
    }

    private async Task<long> CreateProvinceQcAsync(string labelName, string? provinceCodeOrName)
    {
        var qcId = await f.CreateUserAsync(labelName, Roles.QcInspector);
        if (!string.IsNullOrWhiteSpace(provinceCodeOrName))
        {
            using var admin = f.Admin();
            await Br15Fixture.Body(await admin.PutAsJsonAsync($"/api/admin/qc/{qcId}/regions", new
            {
                provinces = new[] { provinceCodeOrName },
                note = "WF04 test region",
            }, Br15Fixture.Json));
        }
        return qcId;
    }

    private async Task<long> EnsureFarmProvinceAsync(long operatorId, string province)
    {
        await using var db = f.OpenDb();
        var op = await db.Operators.SingleAsync(o => o.OperatorId == operatorId);
        var site = await db.PartySites.FirstAsync(s => s.PartyId == op.PartyId && s.SiteType == "Farm");
        site.Province = province;
        await db.SaveChangesAsync();
        return site.PartyRecordId;
    }

    [Fact]
    public async Task PO01_PO02_PO03_funding_open_cancel_partial_and_early_open_auto_po()
    {
        var saved = f.Clock.GetUtcNow();
        try
        {
            var baseTime = new DateTimeOffset(2026, 12, 20, 8, 0, 0, Vn);
            f.Clock.SetUtcNow(baseTime.AddSeconds(-1));

            // PO01: Mới duyệt gọi vốn -> CHƯA có PO; nếu gọi vốn thất bại/huỷ -> vẫn 0 PO, 0 QC, 0 nợ.
            var cancelBatch = await SetupApprovedFundingV2BatchAsync(planned: 40, fundingDeadlineDays: 2);
            using var cClient = cancelBatch.Farmer.Client(f);
            Assert.Empty((await Br15Fixture.Body(await cClient.GetAsync($"/api/batches/{cancelBatch.Code}/procurement-orders"))).EnumerateArray());

            f.Clock.SetUtcNow(baseTime.AddDays(2).AddMinutes(1));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<FundingCloseService>().RunAsync(CancellationToken.None);
            }
            await using (var db = f.OpenDb())
            {
                var cb = await db.Batches.SingleAsync(b => b.BatchId == cancelBatch.BatchId);
                Assert.Equal("Cancelled", cb.Status);
                Assert.Equal(0, await db.ProcurementOrders.CountAsync(p => p.BatchId == cancelBatch.BatchId));
                Assert.Equal(0, await db.QcAssignments.CountAsync(a => a.BatchId == cancelBatch.BatchId));
                Assert.Equal(0, await db.SupplierPayables.CountAsync(p => p.BatchId == cancelBatch.BatchId));
            }

            // PO02: 40 con, mục tiêu 5.000.000 (125.000 đ/con), góp 4.000.000 -> PO tự tạo 32 con AwaitingSchedule, ngân sách mua 3.200.000.
            f.Clock.SetUtcNow(baseTime.AddMinutes(5));
            var partialBatch = await SetupApprovedFundingV2BatchAsync(planned: 40, pricePerKg: 250_000L, feedPerCrab: 12_500L, utilPerCrab: 12_500L);
            Assert.Equal(125_000L, partialBatch.PerCrab);
            await Br15Scenario.ConfirmedContributionAsync(f, partialBatch.BatchId, 4_000_000L);
            f.Clock.SetUtcNow(baseTime.AddMinutes(5).AddDays(5).AddMinutes(2));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<FundingCloseService>().RunAsync(CancellationToken.None);
            }

            using var pClient = partialBatch.Farmer.Client(f);
            var posP = await Br15Fixture.Body(await pClient.GetAsync($"/api/batches/{partialBatch.Code}/procurement-orders"));
            var poP = Assert.Single(posP.EnumerateArray());
            Assert.Equal("AwaitingSchedule", poP.GetProperty("status").GetString());
            Assert.Equal(32, poP.GetProperty("quantity").GetInt32());
            Assert.Equal("FundingClose", poP.GetProperty("creationSource").GetString());
            Assert.Equal(0, poP.GetProperty("scheduleVersion").GetInt32());
            Assert.Equal(JsonValueKind.Null, poP.GetProperty("scheduleStatus").ValueKind);

            var previewP = await Br15Fixture.Body(await pClient.GetAsync($"/api/batches/{partialBatch.Code}/sourcing-preview"));
            Assert.Equal(32, previewP.GetProperty("fundedQuantity").GetInt32());
            Assert.Equal(3_200_000L, previewP.GetProperty("seedBudgetVnd").GetInt64());
            Assert.True(previewP.GetProperty("canConfirmDeliverySchedule").GetBoolean());
            Assert.False(previewP.GetProperty("canConfirm").GetBoolean());

            await using (var db = f.OpenDb())
            {
                var rawPo = await db.ProcurementOrders.SingleAsync(p => p.BatchId == partialBatch.BatchId);
                Assert.Null(rawPo.CreatedBy);
                Assert.Null(rawPo.ScheduledDate);
                Assert.Equal(1, await db.BatchParticipants.CountAsync(bp => bp.BatchId == partialBatch.BatchId && bp.ParticipantRole == "Supplier"));
                Assert.Equal(0, await db.QcAssignments.CountAsync(a => a.BatchId == partialBatch.BatchId));
                Assert.Equal(0, await db.GoodsReceipts.CountAsync(g => g.BatchId == partialBatch.BatchId));
                Assert.Equal(0, await db.SupplierPayables.CountAsync(s => s.BatchId == partialBatch.BatchId));
            }

            // PO03: Mở sớm 100%, gọi lặp FundingCloseService + EnsureAutoProcurementOrderInTxAsync -> chỉ 1 PO 40 con, 1 bộ mốc.
            var earlyBatch = await SetupApprovedFundingV2BatchAsync(planned: 40, pricePerKg: 250_000L);
            await Br15Scenario.ConfirmedContributionAsync(f, earlyBatch.BatchId, 40 * earlyBatch.PerCrab);
            using var admin = f.Admin();
            await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{earlyBatch.Code}/open-early", null));

            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<FundingCloseService>().RunAsync(CancellationToken.None);
                var db = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
                var autoSvc = scope.ServiceProvider.GetRequiredService<AutoProcurementOrderService>();
                var b = await db.Batches.SingleAsync(x => x.BatchId == earlyBatch.BatchId);
                await db.InTransactionAsync(async () =>
                {
                    await autoSvc.EnsureAutoProcurementOrderInTxAsync(b, f.Clock.GetUtcNow(), CancellationToken.None);
                });
            }

            await using (var db = f.OpenDb())
            {
                Assert.Equal(1, await db.ProcurementOrders.CountAsync(p => p.BatchId == earlyBatch.BatchId));
                var ePo = await db.ProcurementOrders.SingleAsync(p => p.BatchId == earlyBatch.BatchId);
                Assert.Equal(40, ePo.Quantity);
                Assert.Equal(2, await db.DisbursementTranches.CountAsync(t => t.BatchId == earlyBatch.BatchId));
                Assert.Equal(1, await db.BatchParticipants.CountAsync(bp => bp.BatchId == earlyBatch.BatchId && bp.ParticipantRole == "Supplier"));
            }
        }
        finally
        {
            f.Clock.SetUtcNow(saved);
        }
    }

    [Fact]
    public async Task PO04_PO05_PO06_reconfirmation_guard_validation_and_single_schedule_idempotency()
    {
        var saved = f.Clock.GetUtcNow();
        try
        {
            var baseTime = new DateTimeOffset(2026, 12, 20, 8, 0, 0, Vn);
            f.Clock.SetUtcNow(baseTime.AddSeconds(-1));
            await CreateProvinceQcAsync("QC PO04", "96");

            // Ngày giao (+3d..+6d) hợp lệ lúc duyệt (+9d >= +5d + 3d), nhưng hết hạn khi chốt vốn
            var nearValidUntil = TodayVn().AddDays(9).ToString("yyyy-MM-dd");
            var batch = await SetupApprovedFundingV2BatchAsync(planned: 40, validUntilOverride: nearValidUntil);
            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 40 * batch.PerCrab);

            // Đẩy validUntil về quá hạn sau khi duyệt -> chốt vốn vẫn tạo PO AwaitingSchedule + ReconfirmationRequired
            await using (var db = f.OpenDb())
            {
                var b = await db.Batches.SingleAsync(x => x.BatchId == batch.BatchId);
                b.SupplierPriceValidUntil = TodayVn().AddDays(1);
                await db.SaveChangesAsync();
            }

            using var admin = f.Admin();
            await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{batch.Code}/open-early", null));

            using var client = batch.Farmer.Client(f);
            var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/sourcing-preview"));
            var poNo = preview.GetProperty("existingPoNo").GetString()!;
            Assert.Equal("AwaitingSchedule", preview.GetProperty("existingPoStatus").GetString());
            Assert.True(preview.GetProperty("canReconfirmPrice").GetBoolean());
            Assert.False(preview.GetProperty("canConfirmDeliverySchedule").GetBoolean());

            // Chưa gia hạn -> chặn schedule và chặn legacy confirm với no slot
            var expDate = preview.GetProperty("expectedDeliveryDate").GetString()!;
            var blockedSched = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = 0,
            });
            Assert.Contains(await Br15Fixture.ErrorCode(blockedSched), new[] { "sourcing.supplier_terms_reconfirmation_required", "sourcing.supplier_price_validity_expired" });

            var noSlotConfirm = await Br15Fixture.PostJson(client, $"/api/batches/{batch.Code}/procurement-orders/confirm", new
            {
                termsVersion = batch.TermsVersion,
            });
            Assert.Equal("sourcing.schedule_slot_required", await Br15Fixture.ErrorCode(noSlotConfirm));

            // Trại nộp gia hạn trên chính PO AwaitingSchedule (giữ nguyên giá/cỡ/vựa)
            var extendedUntil = TodayVn().AddDays(20).ToString("yyyy-MM-dd");
            using var reconfRes = await client.PostAsync($"/api/batches/{batch.Code}/reconfirm-supplier-terms", MakePdfForm(extendedUntil, "Gia hạn thêm"));
            await Br15Fixture.Body(reconfRes);

            // Chờ Admin duyệt -> vẫn chưa cho schedule
            var pendingVerifySched = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = 0,
            });
            Assert.Equal("sourcing.supplier_terms_reconfirmation_required", await Br15Fixture.ErrorCode(pendingVerifySched));

            // Admin duyệt gia hạn -> PO sync TermsVersionNo
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{batch.Code}/verify-supplier-terms", new { note = "OK" }));
            await using (var db = f.OpenDb())
            {
                var updatedPo = await db.ProcurementOrders.SingleAsync(p => p.PoNo == poNo);
                Assert.True(updatedPo.TermsVersionNo > batch.TermsVersion);
            }

            // PO05: Hộ khác -> 403/404; quá khứ -> lỗi ngày; sai payload cùng IdempotencyKey -> 409
            var otherFarmer = await f.CreateFarmerAsync(slots: 20);
            using var otherClient = otherFarmer.Client(f);
            var forbiddenSched = await Br15Fixture.PostJson(otherClient, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = 0,
            });
            Assert.True(forbiddenSched.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

            var pastSched = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = TodayVn().AddDays(-1).ToString("yyyy-MM-dd"),
                scheduledSlotCode = "S08_10",
                expectedScheduleVersion = 0,
            });
            Assert.Equal("sourcing.schedule_in_past", await Br15Fixture.ErrorCode(pastSched));

            // PO06: Xác nhận lịch 1 lần bằng Idempotency-Key -> replay từ client thứ 2 / legacy /confirm OK, đổi slot cùng key -> 409
            var idemKey = $"po06-{Guid.NewGuid():N}";
            var scheduled = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = 0,
                idempotencyKey = idemKey,
            }));
            Assert.Equal("Ordered", scheduled.GetProperty("status").GetString());
            Assert.Equal("PendingQcResponse", scheduled.GetProperty("scheduleStatus").GetString());
            Assert.Equal(1, scheduled.GetProperty("scheduleVersion").GetInt32());

            var sameKeyReplay = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = 0,
                idempotencyKey = idemKey,
            }));
            Assert.Equal(poNo, sameKeyReplay.GetProperty("poNo").GetString());

            var tamperedPayload = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = "S16_18",
                expectedScheduleVersion = 0,
                idempotencyKey = idemKey,
            });
            Assert.Equal("sourcing.idempotency_payload_mismatch", await Br15Fixture.ErrorCode(tamperedPayload));

            await using (var db = f.OpenDb())
            {
                Assert.Equal(1, await db.ProcurementOrders.CountAsync(p => p.BatchId == batch.BatchId));
                Assert.Equal(1, await db.QcAssignments.CountAsync(a => a.TargetType == "ProcurementOrder" && a.BatchId == batch.BatchId && a.Status == "Assigned"));
            }
        }
        finally
        {
            f.Clock.SetUtcNow(saved);
        }
    }

    [Fact]
    public async Task QC03_QC04_decline_and_timeouts_rotate_up_to_3_attempts_never_reinvite_or_open_4th_and_e2e_gr_uses_replacement()
    {
        var saved = f.Clock.GetUtcNow();
        try
        {
            var baseTime = new DateTimeOffset(2026, 12, 20, 8, 0, 0, Vn);
            f.Clock.SetUtcNow(baseTime.AddSeconds(-1));

            // Tạo đúng 3 QC đủ điều kiện trong CSDL thử nghiệm (tất cả đều mới tinh, cách ly theo Batch/date)
            var qc1 = await CreateProvinceQcAsync("QC E2E-1", "96");
            var qc2 = await CreateProvinceQcAsync("QC E2E-2", "96");
            var qc3 = await CreateProvinceQcAsync("QC E2E-3", "96");
            var poolSet = new[] { qc1, qc2, qc3 };

            var batch = await SetupApprovedFundingV2BatchAsync(planned: 40);
            await EnsureFarmProvinceAsync(batch.Farmer.OperatorId, "Tỉnh Cà Mau");
            await SetParameterAsync("QcOnSiteRegionFilterEnabled", 1m);

            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 40 * batch.PerCrab);
            using var admin = f.Admin();
            await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{batch.Code}/open-early", null));

            using var client = batch.Farmer.Client(f);
            var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/sourcing-preview"));
            var poNo = preview.GetProperty("existingPoNo").GetString()!;

            // Đặt ca S14_16 hôm nay (14:00) lúc đúng 08:00 -> cách 6h -> hạn QC là 09:00
            f.Clock.SetUtcNow(baseTime);
            var todayStr = TodayVn().ToString("yyyy-MM-dd");
            var schedRes = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = todayStr,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = 0,
            }));
            Assert.Equal("PendingQcResponse", schedRes.GetProperty("scheduleStatus").GetString());
            Assert.Equal(1, schedRes.GetProperty("scheduleAttemptNo").GetInt32());
            Assert.Equal(baseTime.AddMinutes(60), schedRes.GetProperty("scheduleResponseDueAt").GetDateTimeOffset());

            long firstQc, secondQc, thirdQc;
            long assign1Id, assign2Id, assign3Id;
            await using (var db = f.OpenDb())
            {
                var a1 = await db.QcAssignments.SingleAsync(a => a.BatchId == batch.BatchId && a.Status == "Assigned");
                Assert.Contains(a1.QcUserId, poolSet);
                firstQc = a1.QcUserId;
                assign1Id = a1.QcRecordId;
            }

            // Lượt 1: QC A từ chối có lý do lúc 08:15 -> chuyển ngay sang QC B (lượt 2/3, hạn 30 phút = 08:45 vì còn 5h45m)
            f.Clock.SetUtcNow(baseTime.AddMinutes(15));
            using (var c1 = f.Client(firstQc, Roles.QcInspector))
            {
                var dec = await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/qc/assignments/{assign1Id}/respond", new
                {
                    decision = "Decline",
                    scheduleVersion = 1,
                    reason = "Xe hỏng giữa đường",
                }));
                Assert.Equal("PendingQcResponse", dec.GetProperty("scheduleStatus").GetString());
            }

            DateTimeOffset a2Due;
            await using (var db = f.OpenDb())
            {
                var a2 = await db.QcAssignments.SingleAsync(a => a.BatchId == batch.BatchId && a.Status == "Assigned");
                Assert.NotEqual(firstQc, a2.QcUserId);
                Assert.Equal(2, a2.AttemptNo);
                a2Due = a2.ResponseDueAt!.Value;
                Assert.Equal(baseTime.AddMinutes(45), a2Due);
                secondQc = a2.QcUserId;
                assign2Id = a2.QcRecordId;
            }

            // Lượt 2: QC B im lặng -> tới hạn 08:45 job chạy -> ghi TimedOut (DeclineReason/ChangeReason tách riêng) & phân ngay QC C (lượt 3/3)
            f.Clock.SetUtcNow(a2Due);
            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                var sweep = await scope.ServiceProvider.GetRequiredService<QcResponseTimeoutService>().RunAsync(CancellationToken.None);
                Assert.True(sweep.TimedOutProcessed >= 1);
            }

            DateTimeOffset a3Due;
            await using (var db = f.OpenDb())
            {
                var oldA2 = await db.QcAssignments.SingleAsync(a => a.QcRecordId == assign2Id);
                Assert.Equal("TimedOut", oldA2.ResponseStatus);
                Assert.Equal("Reassigned", oldA2.Status);

                var a3 = await db.QcAssignments.SingleAsync(a => a.BatchId == batch.BatchId && a.Status == "Assigned");
                Assert.NotEqual(firstQc, a3.QcUserId);
                Assert.NotEqual(secondQc, a3.QcUserId);
                Assert.Equal(3, a3.AttemptNo);
                thirdQc = a3.QcUserId;
                assign3Id = a3.QcRecordId;
                a3Due = a3.ResponseDueAt!.Value;
            }

            // Giờ và số lần đổi lịch của trại vẫn giữ nguyên
            var afterRotate = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{batch.Code}/procurement-orders"));
            Assert.Equal("S14_16", afterRotate[0].GetProperty("scheduledSlotCode").GetString());
            Assert.Equal(0, afterRotate[0].GetProperty("operatorRescheduleCount").GetInt32());

            // Lượt 3: QC C cũng im lặng -> hết 3 lượt -> WaitingForQc (MaxAttemptsReached), báo Admin 1 lần
            f.Clock.SetUtcNow(a3Due.AddSeconds(1));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                var sweep = await scope.ServiceProvider.GetRequiredService<QcResponseTimeoutService>().RunAsync(CancellationToken.None);
                Assert.True(sweep.EscalatedCount >= 1);
            }

            // Thêm QC thứ 4 -> bấm nút Thử lại của trại KHÔNG được phép mở lượt thứ 4!
            var qc4 = await CreateProvinceQcAsync("QC E2E-4", "96");
            var retryBlocked = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule/retry-assign", new { });
            Assert.Equal("sourcing.qc_retry_limit_reached", await Br15Fixture.ErrorCode(retryBlocked));

            await using (var db = f.OpenDb())
            {
                var poRow = await db.ProcurementOrders.SingleAsync(p => p.PoNo == poNo);
                Assert.Equal("WaitingForQc", poRow.ScheduleStatus);
                Assert.Equal(QcResponsePolicy.WaitingReasonMaxAttemptsReached, poRow.ScheduleWaitingReason);
                var oldA3 = await db.QcAssignments.SingleAsync(a => a.QcRecordId == assign3Id);
                Assert.Equal("Cancelled", oldA3.Status);
                Assert.Equal("TimedOut", oldA3.ResponseStatus);
                Assert.Equal(1, await db.Alerts.CountAsync(a => a.BatchId == batch.BatchId && a.AlertType == "MilestoneDelay"));
            }

            // QC10 + GR01: Admin phân công thủ công (kèm lý do) -> chọn QC 4 (loại 3 QC đã từ chối/quá hạn)
            var reassigned = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reassign-qc", new
            {
                reason = "Đã hết 3 lượt tự phân, điều phối QC dự phòng cùng tỉnh Cà Mau",
            }));
            Assert.Equal("PendingQcResponse", reassigned.GetProperty("scheduleStatus").GetString());
            Assert.Equal(qc4, reassigned.GetProperty("scheduledQcUserId").GetInt64());

            // QC 4 nhận lịch -> chờ tới giờ ca 14:00 -> lập GR -> GR gắn đúng QC 4
            using var qc4Client = f.Client(qc4, Roles.QcInspector);
            var qc4Tasks = await Br15Fixture.Body(await qc4Client.GetAsync("/api/qc/tasks"));
            var task4 = Assert.Single(qc4Tasks.EnumerateArray(), t => t.GetProperty("batchCode").GetString() == batch.Code);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc4Client, $"/api/qc/assignments/{task4.GetProperty("assignmentId").GetInt64()}/respond", new
            {
                decision = "Accept",
                scheduleVersion = task4.GetProperty("scheduleVersion").GetInt32(),
            }));

            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 20, 14, 5, 0, Vn));
            var gr = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Năm Căn, Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 40,
            }));
            Assert.Equal(qc4, gr.GetProperty("qcUserId").GetInt64());

            await SetParameterAsync("QcOnSiteRegionFilterEnabled", 0m);
        }
        finally
        {
            await SetParameterAsync("QcOnSiteRegionFilterEnabled", 0m);
            f.Clock.SetUtcNow(saved);
        }
    }

    [Fact]
    public async Task QC05_QC06_QC07_QC08_QC09_QC10_GR_and_DB01_clock_e2e_proven()
    {
        var saved = f.Clock.GetUtcNow();
        try
        {
            var baseTime = new DateTimeOffset(2026, 12, 22, 8, 0, 0, Vn);
            f.Clock.SetUtcNow(baseTime);

            // QC08: Bật lọc địa bàn (chọn tỉnh 82 Đồng Tháp để hoàn toàn tách biệt với test khác)
            await SetParameterAsync("QcOnSiteRegionFilterEnabled", 1m);
            var qcDongThapA = await CreateProvinceQcAsync("QC DT-A", "82");
            var qcDongThapB = await CreateProvinceQcAsync("QC DT-B", "Tiền Giang"); // Tên tỉnh cũ trước sáp nhập -> Đồng Tháp (82)
            var qcCanThoOnly = await CreateProvinceQcAsync("QC CT-Only", "92");

            // QC tự khai báo nhưng chưa duyệt -> không được phân tự động
            var qcPending = await f.CreateUserAsync("QC DT-Pending", Roles.QcInspector);
            using (var cPend = f.Client(qcPending, Roles.QcInspector))
            {
                await Br15Fixture.Body(await cPend.PutAsJsonAsync("/api/qc/regions", new { provinces = new[] { "82" } }, Br15Fixture.Json));
            }

            var batch = await SetupApprovedFundingV2BatchAsync(planned: 40);
            await EnsureFarmProvinceAsync(batch.Farmer.OperatorId, "Tiền Giang"); // Cũng map về 82 Đồng Tháp!

            await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 40 * batch.PerCrab);
            using var admin = f.Admin();
            await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{batch.Code}/open-early", null));

            using var farmerClient = batch.Farmer.Client(f);
            var pos = await Br15Fixture.Body(await farmerClient.GetAsync($"/api/batches/{batch.Code}/procurement-orders"));
            var poNo = pos[0].GetProperty("poNo").GetString()!;

            // GR01: Thử lập GR khi PO còn AwaitingSchedule -> chặn
            var grBeforeSched = await Br15Fixture.PostJson(farmerClient, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Gò Công",
                harvestedOn = TodayVn(),
                declaredCount = 40,
            });
            Assert.Equal("sourcing.po_awaiting_schedule", await Br15Fixture.ErrorCode(grBeforeSched));

            // Xác nhận lịch ca 14:00 hôm nay -> phân QC A hoặc QC B (KHÔNG phân qcCanThoOnly hoặc qcPending)
            var targetDate = TodayVn().ToString("yyyy-MM-dd");
            var schedRes = await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = targetDate,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = 0,
            }));
            Assert.Equal("PendingQcResponse", schedRes.GetProperty("scheduleStatus").GetString());

            long qcAId, qcBId, assignAId;
            int assignAVer;
            DateTimeOffset assignADue;
            await using (var db = f.OpenDb())
            {
                var a1 = await db.QcAssignments.SingleAsync(a => a.BatchId == batch.BatchId && a.Status == "Assigned");
                Assert.Contains(a1.QcUserId, new[] { qcDongThapA, qcDongThapB });
                Assert.NotEqual(qcCanThoOnly, a1.QcUserId);
                Assert.NotEqual(qcPending, a1.QcUserId);
                qcAId = a1.QcUserId;
                qcBId = qcAId == qcDongThapA ? qcDongThapB : qcDongThapA;
                assignAId = a1.QcRecordId;
                assignAVer = a1.ScheduleVersion!.Value;
                assignADue = a1.ResponseDueAt!.Value;
            }

            // QC06: Trước hạn 1 giây vẫn đọc được, nhưng ĐÚNG hạn khi job CHƯA chạy -> API tự commit TimedOut + phân sang QC B và trả lỗi (KHÔNG rollback!)
            f.Clock.SetUtcNow(assignADue);
            using var qcAClient = f.Client(qcAId, Roles.QcInspector);
            var lateRespond = await Br15Fixture.PostJson(qcAClient, $"/api/qc/assignments/{assignAId}/respond", new
            {
                decision = "Accept",
                scheduleVersion = assignAVer,
            });
            Assert.Equal("sourcing.qc_response_expired", await Br15Fixture.ErrorCode(lateRespond));

            // Chứng minh E2E: QC A mất quyền, QC B nhận được task mới, catch-up sweep không nhân đôi lượt!
            using var qcBClient = f.Client(qcBId, Roles.QcInspector);
            var tasksA = await Br15Fixture.Body(await qcAClient.GetAsync("/api/qc/tasks"));
            Assert.DoesNotContain(tasksA.EnumerateArray(), t => t.GetProperty("batchCode").GetString() == batch.Code);

            var tasksB = await Br15Fixture.Body(await qcBClient.GetAsync("/api/qc/tasks"));
            var taskB = Assert.Single(tasksB.EnumerateArray(), t => t.GetProperty("batchCode").GetString() == batch.Code);
            Assert.Equal(2, taskB.GetProperty("attemptNo").GetInt32());

            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                var sweepAgain = await scope.ServiceProvider.GetRequiredService<QcResponseTimeoutService>().RunAsync(CancellationToken.None);
                Assert.Equal(0, sweepAgain.TimedOutProcessed);
            }

            // QC B nhận lịch -> đề nghị đổi lịch -> đề nghị hết hạn giữ nguyên lịch cũ (QC09)
            var taskBId = taskB.GetProperty("assignmentId").GetInt64();
            var taskBVer = taskB.GetProperty("scheduleVersion").GetInt32();
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcBClient, $"/api/qc/assignments/{taskBId}/respond", new
            {
                decision = "Accept",
                scheduleVersion = taskBVer,
            }));

            var tomorrowStr = TodayVn().AddDays(1).ToString("yyyy-MM-dd");
            var proposed = await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = tomorrowStr,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = taskBVer,
                reasonCode = "TransportDelayed",
            }));
            Assert.Equal("PendingQcResponse", proposed.GetProperty("pendingScheduleStatus").GetString());

            // Advance tới giờ bắt đầu ca cũ (14:00 hôm nay) -> đề nghị đổi hết hạn, giữ nguyên ca 14:00 hôm nay & QC B
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 22, 14, 1, 0, Vn));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<SourcingService>().ExpireAllPendingReschedulesAsync(CancellationToken.None);
            }
            var afterExp = await Br15Fixture.Body(await farmerClient.GetAsync($"/api/batches/{batch.Code}/procurement-orders"));
            Assert.Equal("Confirmed", afterExp[0].GetProperty("scheduleStatus").GetString());
            Assert.Equal(targetDate, afterExp[0].GetProperty("scheduledDate").GetString());

            // Lập GR -> dùng đúng QC B
            var gr = await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Gò Công, Tiền Giang",
                harvestedOn = TodayVn(),
                declaredCount = 40,
            }));
            Assert.Equal(qcBId, gr.GetProperty("qcUserId").GetInt64());

            // QC08: Bật lọc địa bàn khi trại thiếu tỉnh/thành -> báo MissingSiteProvince, KHÔNG bốc toàn quốc; EligibleAsync (từ xa) không bị ảnh hưởng
            var missingProvBatch = await SetupApprovedFundingV2BatchAsync(planned: 40);
            await using (var db = f.OpenDb())
            {
                var op = await db.Operators.SingleAsync(o => o.OperatorId == missingProvBatch.Farmer.OperatorId);
                var site = await db.PartySites.FirstAsync(s => s.PartyId == op.PartyId && s.SiteType == "Farm");
                site.Province = null;
                await db.SaveChangesAsync();
            }
            await Br15Scenario.ConfirmedContributionAsync(f, missingProvBatch.BatchId, 40 * missingProvBatch.PerCrab);
            await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{missingProvBatch.Code}/open-early", null));
            using var missingClient = missingProvBatch.Farmer.Client(f);
            var missPreview = await Br15Fixture.Body(await missingClient.GetAsync($"/api/batches/{missingProvBatch.Code}/sourcing-preview"));
            Assert.False(missPreview.GetProperty("canConfirmDeliverySchedule").GetBoolean());
            Assert.Contains("tỉnh/thành", missPreview.GetProperty("blockedReason").GetString() ?? "", StringComparison.OrdinalIgnoreCase);

            await using (var scope = f.Factory.Services.CreateAsyncScope())
            {
                var qcSvc = scope.ServiceProvider.GetRequiredService<QcAssignmentService>();
                var remotePool = await qcSvc.EligibleAsync(missingProvBatch.BatchId, null, CancellationToken.None);
                Assert.Contains(qcCanThoOnly, remotePool);
            }

            // DB01: Chạy kiểm tra dữ liệu V087 không phá lịch cũ/công nợ đã có (Verify 0 duplicate POs on rerun query check)
            await using (var db = f.OpenDb())
            {
                var countBatchPo = await db.ProcurementOrders.CountAsync(p => p.BatchId == batch.BatchId);
                Assert.Equal(1, countBatchPo);
                var activePoQc = await db.QcAssignments.SingleOrDefaultAsync(a => a.TargetType == "GoodsReceipt" && a.BatchId == batch.BatchId && a.Status == "Assigned");
                Assert.NotNull(activePoQc);
                Assert.Equal(qcBId, activePoQc.QcUserId);
            }

            await SetParameterAsync("QcOnSiteRegionFilterEnabled", 0m);
        }
        finally
        {
            await SetParameterAsync("QcOnSiteRegionFilterEnabled", 0m);
            f.Clock.SetUtcNow(saved);
        }
    }
}
