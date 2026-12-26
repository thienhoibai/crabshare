using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Kiểm thử chấp nhận quy trình mua nguồn WF-02 v2.0 (TC01–TC28, TC35–TC44).
/// Dùng DB cô lập và đồng hồ điều khiển được (<see cref="SingleSupplierV2Fixture"/>).
/// </summary>
[Trait("Category", "Database")]
public sealed class ProcurementWorkflowTests : IClassFixture<SingleSupplierV2Fixture>
{
    private readonly SingleSupplierV2Fixture f;

    public ProcurementWorkflowTests(SingleSupplierV2Fixture f)
    {
        this.f = f;
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero)); // 09:00 UTC+7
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

    private static MultipartFormDataContent MakePdfForm(string field = "file", string? note = "Thoả thuận vựa", long? supplierId = null)
    {
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj <<>> endobj\ntrailer <<>>\n%%EOF\n");
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdfBytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        form.Add(file, field, "agreement.pdf");
        if (note != null) form.Add(new StringContent(note), "note");
        if (supplierId != null) form.Add(new StringContent(supplierId.Value.ToString()), "supplierId");
        return form;
    }

    private static int _paramSeq;

    private async Task SetParamAsync(string key, decimal value)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var seq = Interlocked.Increment(ref _paramSeq);
        db.PlatformParameters.Add(new PlatformParameter
        {
            ParamKey = key,
            Value = value,
            EffectiveFrom = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(seq),
            Note = key,
            CreatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private sealed record Ctx(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierAId, long SupplierBId, string PoNo, long PoId, long CostPerCrab, DateTimeOffset DueAt, DateTimeOffset? ScheduleDueAt);

    private async Task<Ctx> OpenV2BatchAsync(bool earlyOpen = false, int planned = 40, int funded = 40, long pricePerKg = 250_000L, bool autoReconcileAllowed = false)
    {
        var farmer = await f.CreateFarmerAsync(slots: Math.Max(55, planned + 10));
        await f.CreateUserAsync("QC Proc", Roles.QcInspector);
        var supA = await CreateSupplierAsync($"Vựa A Proc {f.Next()}");
        var supB = await CreateSupplierAsync($"Vựa B Proc {f.Next()}");

        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô Proc {f.Next()}",
            crabType = "FatteningMudCrab",
            plannedQuantity = planned,
            hasHolding = true,
            holdingDays = 30,
            inputAvgWeightG = 400m,
            inputWeightBracketId = "350-450",
            deliveryRadiusKm = 50,
            survivalThresholdPct = 85m,
            minPreorderRatioPct = 0m,
            baseRemunerationPct = 10m,
            remunerationTiers = Array.Empty<object>(),
            supplierPartyId = supA,
            settlementBasis = "StandardCost",
            offers = new[]
            {
                new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L },
            },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        var seedKg = decimal.Round(planned * 400m / 1000m, 3);
        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m,
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = seedKg, unit = "kg", unitPrice = pricePerKg },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Định mức thức ăn" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Định mức điện nước" },
            },
        }, Br15Fixture.Json));
        var perCrab = withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();
        var withProof = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm()));
        var tv = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();
        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { termsVersion = tv, supplierTermsConfirmed = true }));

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
            b.ProcAutoReconcileAllowed = autoReconcileAllowed;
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

        await using (var db = f.OpenDb())
        {
            var po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.BatchId == batchId);
            return new Ctx(farmer, code, batchId, supA, supB, po.PoNo, po.SupplyRecordId, perCrab, po.InitialDeliveryDueAt!.Value, po.ScheduleDueAt);
        }
    }

    private async Task<bool> RunCheckAsync(long poId)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SourcingService>().CheckInitialProcurementAsync(poId, CancellationToken.None);
    }

    private async Task<long> UploadBatchEvidenceAsync(Br15Fixture.Farmer farmer, string code)
    {
        await using var db = f.OpenDb();
        var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
        var now = f.Clock.GetUtcNow();
        var ev = new Evidence
        {
            BatchId = batch.BatchId,
            MediaType = "Invoice",
            FileUri = $"/evidence/test-{f.Next()}.jpg",
            Sha256 = (Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"))[..64],
            CapturedAt = now,
            ReceivedAt = now,
            Source = "DocumentUpload",
            ReviewStatus = "Accepted",
            CreatedAt = now,
        };
        db.Evidences.Add(ev);
        await db.SaveChangesAsync();
        return ev.EvidenceRecordId;
    }

    [Fact]
    public void TC05_PureEvaluator_ComputeReminders_DeduplicatesAndOrders()
    {
        var start = new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero);
        // 48h window -> S+24 and H-6 (42h) both present
        var r1 = InitialProcurement.ComputeReminders(start, start.AddHours(48));
        Assert.Equal(2, r1.Count);
        Assert.Equal(start.AddHours(24), r1[0]);
        Assert.Equal(start.AddHours(42), r1[1]);

        // 30h window -> S+24 and H-6 (24h) overlap (<60m) -> deduplicated to 1
        var r2 = InitialProcurement.ComputeReminders(start, start.AddHours(30));
        Assert.Single(r2);

        // Null H -> empty
        Assert.Empty(InitialProcurement.ComputeReminders(start, null));
    }

    [Fact]
    public async Task TC01_TC02_CloseSnapshotsPolicyAndCreatesImmutableV1TermsHistory()
    {
        var early = await OpenV2BatchAsync(earlyOpen: true);
        var onTime = await OpenV2BatchAsync(earlyOpen: false);

        await using var db = f.OpenDb();
        foreach (var ctx in new[] { early, onTime })
        {
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == ctx.BatchId);
            Assert.Equal(1, batch.ProcPolicyVersion);
            Assert.Equal(48, batch.ProcScheduleHours);
            Assert.Equal(7, batch.ProcDeliveryDays);
            Assert.Equal(3, batch.ProcExtensionDays);
            Assert.Equal(12, batch.ProcAdminRemindHours);
            Assert.Equal(24, batch.ProcAdminReviewHours);
            Assert.Equal(48, batch.ProcAdminFallbackHours);

            var po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == ctx.PoId);
            Assert.NotNull(po.OriginalInitialDeliveryDueAt);
            Assert.Equal(po.OriginalInitialDeliveryDueAt, po.InitialDeliveryDueAt);
            Assert.Equal(po.OriginalInitialDeliveryDueAt!.Value.AddDays(3), po.ExtensionLimitAt);

            var hist = await db.ProcurementTermsHistories.AsNoTracking().Where(h => h.PoId == ctx.PoId).ToListAsync();
            Assert.Single(hist);
            Assert.Equal(batch.SupplierTermsVersion, hist[0].TermsVersionNo);
            Assert.True(hist[0].IsActive);
            Assert.Equal(ctx.SupplierAId, hist[0].SupplierPartyId);
        }
    }

    [Fact]
    public async Task TC03_TC04_ScheduleDeadlineBoundaryAndDelayReasonEnforcement()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        Assert.NotNull(ctx.ScheduleDueAt);
        var origNow = f.Clock.GetUtcNow();
        try
        {
            // H + 1s requires delayReason on schedule API
            f.Clock.SetUtcNow(ctx.ScheduleDueAt!.Value.AddSeconds(1));
            var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/sourcing-preview"));
            var slotCode = preview.GetProperty("recommendedSlotCode").GetString();
            var expDate = preview.GetProperty("expectedDeliveryDate").GetString();
            Assert.True(preview.GetProperty("scheduleOverdue").GetBoolean());

            var missingReason = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = slotCode,
                expectedScheduleVersion = preview.GetProperty("scheduleVersion").GetInt32(),
            });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, missingReason.StatusCode);

            // Job marks SchedulingOverdueAt
            var changed = await RunCheckAsync(ctx.PoId);
            await using (var db = f.OpenDb())
            {
                var po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == ctx.PoId);
                Assert.True(po.SchedulingOverdueAt != null,
                    $"changed={changed}, status={po.Status}, schedDate={po.ScheduledDate}, schedSlot={po.ScheduledSlotCode}, schedStatus={po.ScheduleStatus}, caseStatus={po.ProcurementCaseStatus}, due={po.InitialDeliveryDueAt}, schedDue={po.ScheduleDueAt}, now={f.Clock.GetUtcNow()}");
            }

            // Providing delayReason succeeds
            var ok = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/schedule", new
            {
                scheduledDate = expDate,
                scheduledSlotCode = slotCode,
                expectedScheduleVersion = preview.GetProperty("scheduleVersion").GetInt32(),
                delayReason = "Vựa báo lại giờ giao muộn",
            });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
        finally { f.Clock.SetUtcNow(origNow); }
    }

    [Fact]
    public async Task TC11_TC14_PastDeadlineBlocksNewReceiptExceptVerifiedArrival()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var origNow = f.Clock.GetUtcNow();
        try
        {
            await using (var db = f.OpenDb())
            {
                var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == ctx.PoId);
                po.Status = "Ordered";
                await db.SaveChangesAsync();
            }
            f.Clock.SetUtcNow(ctx.DueAt.AddHours(1));
            var blocked = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = TodayVn().ToString("yyyy-MM-dd"),
                declaredSpecies = "Scylla paramamosain",
                declaredCount = 40,
                inspectionMode = "OnSite",
            });
            Assert.Equal("sourcing.initial_delivery_deadline_passed", await Br15Fixture.ErrorCode(blocked));

            // Simulate evidence timestamp BEFORE D, then Admin VerifyArrival
            await using (var db = f.OpenDb())
            {
                var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == ctx.PoId);
                po.ScheduleIncidentNote = "[GoodsArrivedQcAbsent] Xe giao tới cổng";
                po.ScheduleIncidentAt = ctx.DueAt.AddMinutes(-15);
                await db.SaveChangesAsync();
            }
            var verifiedVer = (await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{ctx.PoNo}/decisions", new
            {
                action = "VerifyArrival",
                version = 0,
                reason = "Đã xác minh ảnh xe hàng tới trước hạn",
            }))).GetInt32();
            Assert.True(verifiedVer > 0);
            await using (var db = f.OpenDb())
            {
                var po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == ctx.PoId);
                Assert.Equal("VerifyArrival", po.ProcurementCaseStatus);
                Assert.StartsWith("[GoodsArrivedQcAbsentVerified]", po.ScheduleIncidentNote);
            }
        }
        finally { f.Clock.SetUtcNow(origNow); }
    }

    [Fact]
    public async Task TC18_TC23_ReplaceSupplier_Validation_ImmutableHistory_AndAtomicExtend()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var unverifiedSup = await CreateSupplierAsync($"Vựa Chưa Duyệt {f.Next()}", verified: false);

        // Upload valid replacement agreement proof for supplier B
        var proofRes = await client.PostAsync($"/api/procurement-orders/{ctx.PoNo}/replacement-proof", MakePdfForm(supplierId: ctx.SupplierBId));
        var evidenceId = (await Br15Fixture.Body(proofRes)).GetInt64();
        var validUntil = TodayVn().AddDays(15).ToString("yyyy-MM-dd");

        // Reject unverified supplier
        var badSup = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/cases", new
        {
            kind = "ReplaceSupplier",
            reason = "Đổi vựa dự phòng",
            version = 0,
            supplierId = unverifiedSup,
            pricePerKg = 260_000,
            validUntil,
            evidenceId,
            acceptOverrun = true,
        });
        Assert.True(badSup.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);

        // Reject without acceptOverrun when price exceeds planned
        var badOverrun = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/cases", new
        {
            kind = "ReplaceSupplier",
            reason = "Đổi vựa dự phòng giá cao hơn",
            version = 0,
            supplierId = ctx.SupplierBId,
            pricePerKg = 270_000,
            validUntil,
            evidenceId,
            acceptOverrun = false,
        });
        Assert.True(badOverrun.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);

        // Valid atomic ReplaceSupplier + Extend
        var v1 = (await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/cases", new
        {
            kind = "ReplaceSupplier",
            reason = "Vựa A hết hàng, đổi sang Vựa B kèm gia hạn",
            version = 0,
            supplierId = ctx.SupplierBId,
            pricePerKg = 270_000,
            validUntil,
            evidenceId,
            acceptOverrun = true,
            extend = true,
        }))).GetInt32();

        // Supplement & verify version increments
        var v2 = (await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/cases/supplement", new
        {
            action = "Supplement",
            reason = "Đã gửi thêm biên bản xác nhận",
            version = v1,
        }))).GetInt32();
        Assert.True(v2 > v1);

        // Approve atomic ReplaceSupplier + Extend
        var v3 = (await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{ctx.PoNo}/decisions", new
        {
            action = "Approve",
            version = v2,
            reason = "Đủ hồ sơ thay vựa và gia hạn đến D10",
        }))).GetInt32();
        Assert.True(v3 > v2);

        await using var db = f.OpenDb();
        var po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == ctx.PoId);
        Assert.Equal(ctx.SupplierBId, po.SupplierPartyId);
        Assert.Equal(270_000L, (long)po.UnitPrice);
        Assert.Equal("AwaitingSchedule", po.Status);
        Assert.Equal(po.ExtensionLimitAt, po.InitialDeliveryDueAt);
        Assert.NotNull(po.ExtensionApprovedAt);
        Assert.NotNull(po.SupplierChangedAt);

        var hist = await db.ProcurementTermsHistories.AsNoTracking().Where(h => h.PoId == ctx.PoId).OrderBy(h => h.TermsVersionNo).ToListAsync();
        Assert.Equal(2, hist.Count);
        Assert.False(hist[0].IsActive);
        Assert.Equal(ctx.SupplierAId, hist[0].SupplierPartyId);
        Assert.True(hist[1].IsActive);
        Assert.Equal(ctx.SupplierBId, hist[1].SupplierPartyId);
        Assert.Equal(270_000L, (long)hist[1].UnitPrice);

        // Second replacement rejected
        var secondReplace = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/cases", new
        {
            kind = "ReplaceSupplier",
            reason = "Thay lần 2",
            version = v3,
            supplierId = ctx.SupplierAId,
            pricePerKg = 250_000,
            validUntil,
            evidenceId,
            acceptOverrun = true,
        });
        Assert.Equal("sourcing.supplier_change_already_used", await Br15Fixture.ErrorCode(secondReplace));
    }

    [Fact]
    public async Task TC26_TC27_TC28_DryRun_SlaEscalation_AndAutoVsManualReconcile()
    {
        var manualCtx = await OpenV2BatchAsync(autoReconcileAllowed: false);
        var autoCtx = await OpenV2BatchAsync(autoReconcileAllowed: true);
        var origNow = f.Clock.GetUtcNow();
        try
        {
            // TC27: DryRun makes zero changes past D
            await SetParamAsync(ParamKeys.ProcurementDryRunMode, 1m);
            f.Clock.SetUtcNow(manualCtx.DueAt.AddHours(50));
            var dryChanged = await RunCheckAsync(manualCtx.PoId);
            Assert.False(dryChanged);
            await using (var db = f.OpenDb())
            {
                var po = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == manualCtx.PoId);
                Assert.Null(po.ProcurementCaseStatus);
            }

            // TC28: Turn off DryRun -> manualCtx enters ManualReview; autoCtx enters Reconciliation once investor has payout account & Paid request matching bank txn
            await SetParamAsync(ParamKeys.ProcurementDryRunMode, 0m);
            await using (var db = f.OpenDb())
            {
                var acct = await db.BatchAccounts.SingleAsync(a => a.BatchId == autoCtx.BatchId);
                var contribs = await db.Contributions.Where(c => c.BatchId == autoCtx.BatchId).ToListAsync();
                var inTxns = await db.ProviderTransactions.Where(t => t.BatchAccountId == acct.BatchRecordId && t.Direction == "In").ToListAsync();
                foreach (var c in contribs)
                {
                    if (!await db.PayoutAccounts.AnyAsync(p => p.OwnerUserId == c.InvestorId && p.Status == "Active" && p.NameMatchStatus == "Matched"))
                    {
                        db.PayoutAccounts.Add(new PayoutAccount
                        {
                            OwnerUserId = c.InvestorId,
                            BankCode = "VCB",
                            AccountNo = $"009900{f.Next():D6}",
                            AccountHolderName = "INVESTOR AUTO",
                            NameMatchStatus = "Matched",
                            Status = "Active",
                            CreatedAt = origNow,
                            UpdatedAt = origNow,
                        });
                    }
                    if (!await db.PaymentRequests.AnyAsync(r => r.BatchAccountId == acct.BatchRecordId && r.ContributionId == c.ContributionId && r.Status == "Paid"))
                    {
                        var pr = new PaymentRequest
                        {
                            ReferenceCode = $"GV{f.Next():D10}",
                            BatchAccountId = acct.BatchRecordId,
                            ContributionId = c.ContributionId,
                            Purpose = "Contribution",
                            Amount = inTxns.Sum(t => t.Amount),
                            Status = "Paid",
                            ExpiresAt = origNow.AddDays(1),
                            CreatedAt = origNow,
                            UpdatedAt = origNow,
                        };
                        db.PaymentRequests.Add(pr);
                        await db.SaveChangesAsync();
                        foreach (var t in inTxns.Where(t => t.PaymentRequestId == null))
                        {
                            t.PaymentRequestId = pr.PaymentRecordId;
                            t.MatchStatus = "Matched";
                        }
                    }
                }
                await db.SaveChangesAsync();
            }
            await RunCheckAsync(manualCtx.PoId);
            await RunCheckAsync(autoCtx.PoId);

            await using (var db = f.OpenDb())
            {
                var poManual = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == manualCtx.PoId);
                Assert.Equal("ManualReview", poManual.ProcurementCaseStatus);
                Assert.NotNull(poManual.ProcurementEscalatedAt);

                var poAuto = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == autoCtx.PoId);
                Assert.True(poAuto.ProcurementCaseStatus == "Reconciliation",
                    $"actual={poAuto.ProcurementCaseStatus}, blocked={poAuto.ProcurementBlockedReason}");
                Assert.NotNull(poAuto.ProcurementEscalatedAt);
            }
        }
        finally
        {
            f.Clock.SetUtcNow(origNow);
            await SetParamAsync(ParamKeys.ProcurementDryRunMode, 0m);
        }
    }

    [Fact]
    public async Task TC35_TC37_FarmFaultRestrictsNewBatch_ObjectiveCauseExempts_AndLiftRestores()
    {
        var ctx = await OpenV2BatchAsync(autoReconcileAllowed: true);
        using var farmerClient = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        var evId = await UploadBatchEvidenceAsync(ctx.Farmer, ctx.Code);
        var origNow = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(ctx.DueAt.AddHours(50));
            await RunCheckAsync(ctx.PoId);
            int curVer;
            await using (var db = f.OpenDb())
                curVer = (await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == ctx.PoId)).CaseVersion;

            // Confirm farm fault
            var v1 = (await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{ctx.PoNo}/decisions", new
            {
                action = "ConfirmFarmFault",
                version = curVer,
                reason = "Trại từ chối nhận cua dù vựa giao đúng hẹn",
                evidenceId = evId,
            }))).GetInt32();

            var myRes = await Br15Fixture.Body(await farmerClient.GetAsync("/api/operators/me/restrictions"));
            Assert.True(myRes.GetArrayLength() >= 1);
            var restrictionId = myRes[0].GetProperty("restrictionId").GetInt64();
            Assert.Equal("Active", myRes[0].GetProperty("status").GetString());

            // Creating a new batch is blocked while restriction is Active
            var createBlocked = await Br15Fixture.PostJson(farmerClient, "/api/batches", new
            {
                title = "Lô bị chặn",
                crabType = "FatteningMudCrab",
                plannedQuantity = 20,
                hasHolding = true,
                holdingDays = 30,
                inputAvgWeightG = 400m,
                inputWeightBracketId = "350-450",
                deliveryRadiusKm = 50,
                survivalThresholdPct = 85m,
                minPreorderRatioPct = 0m,
                baseRemunerationPct = 10m,
                remunerationTiers = Array.Empty<object>(),
                supplierPartyId = ctx.SupplierAId,
                supplierName = "Vựa A",
                supplierPhone = "0901234567",
                settlementBasis = "StandardCost",
                offers = new[] { new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L } },
            });
            Assert.True(createBlocked.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict or HttpStatusCode.Forbidden,
                $"actual={(int)createBlocked.StatusCode} {await createBlocked.Content.ReadAsStringAsync()}");

            // Objective cause recorded as Exempt
            var v2 = (await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{ctx.PoNo}/decisions", new
            {
                action = "RecordObjectiveCause",
                version = v1,
                reason = "Ghi nhận bổ sung nguyên nhân khách quan",
                faultCategory = "SupplierFault",
            }))).GetInt32();
            Assert.True(v2 > v1);

            // Lift restriction via admin review endpoint
            var lifted = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/operator-restrictions/{restrictionId}/review", new
            {
                decision = "Lift",
                reason = "Trại đã khắc phục xong",
            }));
            Assert.Equal("Lifted", lifted.GetProperty("status").GetString());
        }
        finally { f.Clock.SetUtcNow(origNow); }
    }

    [Fact]
    public async Task TC43_TC44_IdempotencyConflict_AndCaseVersionConflict()
    {
        var ctx = await OpenV2BatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var req1 = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{ctx.PoNo}/cases")
        {
            Content = JsonContent.Create(new { kind = "ScheduleSupport", reason = "Cần hỗ trợ lịch QC", version = 0 }),
        };
        req1.Headers.Add("Idempotency-Key", "idem-proc-tc44-1");
        var res1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, res1.StatusCode);

        // Same key, different payload -> 409 sourcing.idempotency_conflict
        using var req2 = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{ctx.PoNo}/cases")
        {
            Content = JsonContent.Create(new { kind = "UnableToSource", reason = "Payload khác", version = 0 }),
        };
        req2.Headers.Add("Idempotency-Key", "idem-proc-tc44-1");
        var res2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.Conflict, res2.StatusCode);
        Assert.Equal("sourcing.idempotency_conflict", await Br15Fixture.ErrorCode(res2));

        // Stale version -> 409 sourcing.case_version_conflict
        var stale = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{ctx.PoNo}/cases/supplement", new
        {
            action = "Supplement",
            reason = "Gửi bản cũ",
            version = 0,
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("sourcing.case_version_conflict", await Br15Fixture.ErrorCode(stale));
    }

    [Fact]
    public async Task TC38_RBAC_InvestorAndOperatorCannotCallAdminProcurementEndpoints()
    {
        var ctx = await OpenV2BatchAsync();
        using var farmerClient = ctx.Farmer.Client(f);
        var investor = await f.CreateUserAsync("Investor RBAC", Roles.Investor);
        using var invClient = f.Client(investor, Roles.Investor);

        Assert.Equal(HttpStatusCode.Forbidden, (await farmerClient.GetAsync("/api/admin/procurement-cases")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await invClient.GetAsync("/api/admin/procurement-cases")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(invClient, $"/api/procurement-orders/{ctx.PoNo}/cases", new
        {
            kind = "Extend",
            reason = "Không đủ quyền",
            version = 0,
        })).StatusCode);
    }
}
