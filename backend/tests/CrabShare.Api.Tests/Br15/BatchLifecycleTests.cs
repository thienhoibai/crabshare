using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>G1: thiết lập Lô, chào giá, kế hoạch chi phí, mốc giải ngân, duyệt, gọi vốn và mở Lô (BR-018…083, BR-145, BR-146).</summary>
[Trait("Category", "Database")]
public sealed class BatchLifecycleTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    /// <summary>Bên cam kết thu mua đã xác minh, vai trò đang hoạt động.</summary>
    private async Task<long> OfftakeBuyerAsync()
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var party = new Party
        {
            LegalName = $"Nhà hàng thu mua {f.Next()}", PartyType = "Company", VerificationStatus = "Verified", VerifiedAt = now,
            RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        party.Roles.Add(new PartnerRole { RoleType = "OfftakeBuyer", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return party.PartyId;
    }

    private static object Terms(long buyerId, int planned = 200, string crabType = "FatteningMudCrab", long floor = 300_000) => new
    {
        title = "Lô vỗ béo cua thịt tháng 12", crabType, plannedQuantity = planned, hasHolding = true, holdingDays = 35,
        expectedAvgWeightG = 420, expectedGrade = "Cấp 1", saleDays = 14, deliveryRadiusKm = 100,
        expectedReceiptDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(40)),
        minViableCapital = 50_000_000, minViableBasis = "Chi phí cố định: điện, lọc nước, nhân công 50 triệu", minPreorderRatioPct = 30m,
        survivalThresholdPct = 85m, baseRemunerationPct = 10m,
        remunerationTiers = new[]
        {
            new { survivalFromPct = 0m, survivalToPct = 85m, ratePct = 5m },
            new { survivalFromPct = 85m, survivalToPct = 100m, ratePct = 10m },
        },
        floorPricePerKg = floor, offtakeBuyerPartyId = buyerId, settlementBasis = "StandardCost",
        offers = new[]
        {
            new { specCode = "FAT-L-G1", pricePerKg = 450_000L, conversionWeightG = 450, offeredQuantity = 120 },
            new { specCode = "FAT-M-G1", pricePerKg = 380_000L, conversionWeightG = 350, offeredQuantity = 80 },
        },
    };

    /// <summary>Tổng 100.000.001 đ cho 200 con: Chi phí chuẩn mỗi con làm tròn lên 500.001 đ (BR-033).</summary>
    private static object CostPlan() => new
    {
        items = new object[]
        {
            new { category = "Seed", description = "Cua giống 200 con", quantity = 200m, unit = "con", unitPrice = 250_000L },
            new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "gói", unitPrice = 20_000_001L, basis = "Khoán thức ăn tươi trọn vụ theo hợp đồng cung ứng" },
            new { category = "Utilities", description = "Điện nước", quantity = 1m, unit = "gói", unitPrice = 10_000_000L, basis = "Khoán điện bơm, lọc sinh học và xử lý nước RAS trọn vụ" },
            new { category = "Labour", description = "Nhân công", quantity = 1m, unit = "gói", unitPrice = 10_000_000L },
            new { category = "MortalityReserve", description = "Dự phòng hao hụt", quantity = 1m, unit = "gói", unitPrice = 10_000_000L },
        },
    };

    private async Task<(Br15Fixture.Farmer Farmer, string Code)> DraftAsync(bool legacy = true)
    {
        var farmer = await f.CreateFarmerAsync();
        var buyer = await OfftakeBuyerAsync();
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Terms(buyer)));
        var code = created.GetProperty("batchCode").GetString()!;
        if (legacy)
        {
            await using var dbLegacy = f.OpenDb();
            await dbLegacy.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));
        }
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(), Br15Fixture.Json));
        return (farmer, code);
    }

    private async Task<string> FundingBatchAsync()
    {
        var (farmer, code) = await DraftAsync();
        using var client = farmer.Client(f);
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1), fundingDeadline = DateTimeOffset.UtcNow.AddDays(10),
        }));
        return code;
    }

    [Fact]
    public async Task Cost_plan_rounds_cost_per_crab_up_and_builds_default_milestones()
    {
        var (farmer, code) = await DraftAsync();
        using var client = farmer.Client(f);
        var batch = await Br15Fixture.Body(await client.GetAsync($"/api/operators/me/batches/{code}"));
        var plan = batch.GetProperty("costPlan");
        Assert.Equal(100_000_001, plan.GetProperty("total").GetInt64());
        Assert.Equal(500_001, plan.GetProperty("costPerCrab").GetInt64());
        Assert.Equal(100_000_200, batch.GetProperty("targetCapital").GetInt64());
        var milestones = plan.GetProperty("milestones").EnumerateArray().ToList();
        Assert.Equal(["Receipt", "MidCycle", "Settlement"], milestones.Select(m => m.GetProperty("kind").GetString()));
        Assert.Equal(100m, milestones.Sum(m => m.GetProperty("pct").GetDecimal()));
        Assert.Equal("P", batch.GetProperty("batchMode").GetString());
        Assert.Equal(2, batch.GetProperty("offers").GetArrayLength());
    }

    [Fact]
    public async Task Offer_price_order_floor_and_tier_rules_are_enforced()
    {
        var farmer = await f.CreateFarmerAsync();
        var buyer = await OfftakeBuyerAsync();
        using var client = farmer.Client(f);

        var json = JsonSerializer.SerializeToNode(Terms(buyer), Br15Fixture.Json)!;
        json["offers"]![1]!["pricePerKg"] = 460_000; // Cấp 1 đắt hơn Đặc cấp cùng size
        var badOrder = await client.PostAsJsonAsync("/api/batches", json, Br15Fixture.Json);
        Assert.Equal("batch.offer_price_order", await Br15Fixture.ErrorCode(badOrder));

        var floor = await Br15Fixture.PostJson(client, "/api/batches", Terms(buyer, floor: 390_000));
        Assert.Equal("batch.floor_above_offer", await Br15Fixture.ErrorCode(floor));

        json = JsonSerializer.SerializeToNode(Terms(buyer), Br15Fixture.Json)!;
        json["remunerationTiers"]![0]!["survivalToPct"] = 80; // hở từ 80 tới 85
        var gap = await client.PostAsJsonAsync("/api/batches", json, Br15Fixture.Json);
        Assert.Equal("batch.tier_coverage", await Br15Fixture.ErrorCode(gap));

        json = JsonSerializer.SerializeToNode(Terms(buyer), Br15Fixture.Json)!;
        json["remunerationTiers"]![0]!["ratePct"] = 12; // sống thấp hơn mà thù lao cao hơn
        var order = await client.PostAsJsonAsync("/api/batches", json, Br15Fixture.Json);
        Assert.Equal("batch.tier_order", await Br15Fixture.ErrorCode(order));

        var softShell = await Br15Fixture.PostJson(client, "/api/batches", Terms(buyer, crabType: "SoftShellCrab"));
        Assert.Equal(HttpStatusCode.BadRequest, softShell.StatusCode);
    }

    [Fact]
    public async Task Cost_plan_allows_omitting_mortality_reserve_validates_seed_unit_and_milestones_sum_to_100()
    {
        var (farmer, code) = await DraftAsync();
        using var client = farmer.Client(f);
        var badSeedUnit = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new[]
            {
                new { category = "Seed", description = "Cua", quantity = 200m, unit = "lô", unitPrice = 100_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "gói", unitPrice = 5_000_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.seed_unit_invalid", await Br15Fixture.ErrorCode(badSeedUnit));

        var noReserveSaved = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 200m, unit = "con", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "gói", unitPrice = 20_000_000L, basis = "Khoán thức ăn tươi trọn vụ theo báo giá vựa" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "gói", unitPrice = 10_000_000L, basis = "Khoán điện nước hệ thống RAS 24/7" },
            },
        }, Br15Fixture.Json));
        var twoStage = noReserveSaved.GetProperty("costPlan").GetProperty("milestones").EnumerateArray().ToList();
        Assert.Equal(["Receipt", "MidCycle"], twoStage.Select(m => m.GetProperty("kind").GetString()));
        Assert.Equal(100m, twoStage.Sum(m => m.GetProperty("pct").GetDecimal()));

        var badMilestones = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống", quantity = 200m, unit = "con", unitPrice = 50_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "gói", unitPrice = 1_000_000L, basis = "Khoán thức ăn viên tiết kiệm cho cua giống nhỏ" },
                new { category = "MortalityReserve", description = "Dự phòng", quantity = 1m, unit = "gói", unitPrice = 500_000L },
            },
            milestones = new[]
            {
                new { no = 1, kind = "Receipt", name = "Nhận cua", pct = 60m },
                new { no = 2, kind = "Settlement", name = "Quyết toán", pct = 30m },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.milestone_total", await Br15Fixture.ErrorCode(badMilestones));
    }

    [Fact]
    public async Task Revision_creates_new_cost_version_and_approval_locks_terms_and_fee_rate()
    {
        var (farmer, code) = await DraftAsync();
        using var client = farmer.Client(f);
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        using var admin = f.Admin();
        var revision = await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/request-revision", new { reason = "Thêm chi phí vận chuyển" }));
        Assert.Equal("NeedsRevision", revision.GetProperty("batch").GetProperty("status").GetString());

        var saved = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(), Br15Fixture.Json));
        Assert.Equal(2, saved.GetProperty("costPlan").GetProperty("versionNo").GetInt32());
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));

        var pastOpen = await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddDays(-1), fundingDeadline = DateTimeOffset.UtcNow.AddDays(7),
        });
        Assert.Equal("batch.funding_open_in_past", await Br15Fixture.ErrorCode(pastOpen));

        var lateDeadline = await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow, fundingDeadline = DateTimeOffset.UtcNow.AddDays(60), expectedReceiptDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(40)),
        });
        Assert.Equal("batch.deadline_after_receipt", await Br15Fixture.ErrorCode(lateDeadline));

        var approved = await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow, fundingDeadline = DateTimeOffset.UtcNow.AddDays(7),
        }));
        var batch = approved.GetProperty("batch");
        Assert.Equal("Funding", batch.GetProperty("status").GetString());
        Assert.Equal(2m, batch.GetProperty("platformFeeRatePct").GetDecimal());
        var (minContribution, _) = FundingPolicy.Limits(batch.GetProperty("targetCapital").GetInt64(),
            batch.GetProperty("minViableCapital").GetInt64(), 1_000_000, 10, 40m);
        Assert.Equal(minContribution, batch.GetProperty("minContribution").GetInt64());
        Assert.Equal("Locked", batch.GetProperty("costPlan").GetProperty("status").GetString());
        Assert.False(batch.GetProperty("canEdit").GetBoolean());

        var edit = await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { });
        Assert.Equal("batch.invalid_transition", await Br15Fixture.ErrorCode(edit));
        await using var db = f.OpenDb();
        var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();
        Assert.True(await db.BatchAccounts.AnyAsync(a => a.BatchId == batchId && a.Status == "Open"));
        Assert.True(await db.BatchParticipants.AnyAsync(p => p.BatchId == batchId && p.ParticipantRole == "OfftakeBuyer"));
    }

    [Fact]
    public async Task Admin_marks_which_sections_are_wrong_and_resubmitting_clears_them()
    {
        var (farmer, code) = await DraftAsync();
        using var client = farmer.Client(f);
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        using var admin = f.Admin();
        var url = $"/api/admin/batches/{code}/request-revision";

        foreach (var bad in new object[]
        {
            new { },
            new { issues = Array.Empty<object>() },
            new { issues = new[] { new { section = "Unknown", note = "Sai" } } },
            new { issues = new[] { new { section = "Costs", note = " " } } },
            new { issues = new[] { new { section = "Costs", note = "Sai" }, new { section = "Costs", note = "Sai nữa" } } },
        })
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(url, bad)).StatusCode);

        var longNote = new string('a', 300);
        var revision = (await Br15Fixture.Body(await admin.PostAsJsonAsync(url, new
        {
            issues = new[] { new { section = "Costs", note = " Giá thức ăn cao hơn mặt bằng " }, new { section = "Prices", note = longNote }, new { section = "Other", note = "Thiếu giấy kiểm dịch" } },
        }))).GetProperty("batch");
        Assert.StartsWith("Chi phí: Giá thức ăn cao hơn mặt bằng", revision.GetProperty("rejectionReason").GetString());
        Assert.True(revision.GetProperty("rejectionReason").GetString()!.Length <= 300);

        var seen = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}"))).GetProperty("reviewIssues").EnumerateArray()
            .Select(i => (i.GetProperty("section").GetString(), i.GetProperty("note").GetString())).ToList();
        Assert.Equal([("Costs", "Giá thức ăn cao hơn mặt bằng"), ("Prices", longNote), ("Other", "Thiếu giấy kiểm dịch")], seen);

        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(), Br15Fixture.Json));
        var resubmitted = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        Assert.Equal(0, resubmitted.GetProperty("reviewIssues").GetArrayLength());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, resubmitted.GetProperty("rejectionReason").ValueKind);
    }

    [Fact]
    public async Task Farmer_cancelling_a_funding_batch_refunds_investors_who_paid_before_signing()
    {
        var code = await FundingBatchAsync();
        var investor = await f.CreateUserAsync("NĐT đã trả chưa ký", Roles.Investor);
        long batchId, contributionId;
        var now = DateTimeOffset.UtcNow;
        long farmerUserId;
        await using (var db = f.OpenDb())
        {
            var batch = await db.Batches.Include(b => b.BatchAccount).SingleAsync(b => b.BatchCode == code);
            batchId = batch.BatchId;
            farmerUserId = await db.OperatorMembers.Where(m => m.OperatorId == batch.OperatorId && m.MemberRole == "Owner").Select(m => m.UserId).FirstAsync();
            var contribution = new Contribution { BatchId = batchId, InvestorId = investor, Amount = 3_000_000, Status = "Reserved",
                ReservedAt = now, ExpiresAt = now.AddHours(1), CreatedAt = now, UpdatedAt = now };
            db.Contributions.Add(contribution);
            await db.SaveChangesAsync();
            contributionId = contribution.ContributionId;
            db.PaymentRequests.Add(new PaymentRequest { ReferenceCode = "GV" + Guid.NewGuid().ToString("N")[..11].ToUpperInvariant(),
                BatchAccountId = batch.BatchAccount!.BatchRecordId, Purpose = "Contribution", Amount = 3_000_000, ContributionId = contributionId,
                ExpiresAt = now.AddHours(1), Status = "Paid", CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync();
        }
        using var farmer = f.Client(farmerUserId, Roles.OperatorMember);
        var cancelled = await Br15Fixture.Body(await farmer.PostAsJsonAsync($"/api/batches/{code}/cancel", new { reason = "Trại gặp sự cố" }));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<Features.Payments.CancelledBatchRefundService>().RunAsync(CancellationToken.None);
        await using var check = f.OpenDb();
        var refund = await check.PaymentInstructions.SingleAsync(i => i.ContributionId == contributionId);
        Assert.Equal(("Refund", 3_000_000m, "Succeeded"), (refund.InstructionType, refund.Amount, refund.Status));
        Assert.Equal("Refunded", (await check.Contributions.SingleAsync(c => c.ContributionId == contributionId)).Status);
    }

    [Fact]
    public async Task Funding_close_opens_batch_with_funded_crabs_odd_capital_refund_and_milestone_tranches()
    {
        var code = await FundingBatchAsync();
        var investors = new[] { await f.CreateUserAsync("NĐT A", Roles.Investor), await f.CreateUserAsync("NĐT B", Roles.Investor),
            await f.CreateUserAsync("NĐT C", Roles.Investor) };
        long batchId;
        await using (var db = f.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
            batchId = batch.BatchId;
            var now = DateTimeOffset.UtcNow;
            // 50 + 30 + 20,3 triệu = 100,3 triệu > vốn mục tiêu cũng không sao vì dữ liệu ghi thẳng; số con được cấp vốn chặn ở 200.
            long[] amounts = [40_000_000, 30_000_000, 20_300_000];
            for (var i = 0; i < 3; i++)
                db.Contributions.Add(new Contribution
                {
                    BatchId = batchId, InvestorId = investors[i], Amount = amounts[i], Status = "Confirmed", ReservedAt = now, ExpiresAt = now,
                    ConfirmedAt = now, CreatedAt = now, UpdatedAt = now,
                });
            batch.FundingDeadline = now.AddSeconds(-1);
            // Lô này chưa có đơn đặt trước: hạ tỷ lệ đặt trước tối thiểu của chính Lô về 0 (BR-077, người nuôi khai cho từng Lô).
            batch.MinPreorderRatioPct = 0;
            await db.SaveChangesAsync();
        }

        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal(FundingCloseService.OutcomeCapitalClosed, outcome!.Outcome);
        }

        await using (var db = f.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchId == batchId);
            // 90.300.000 ÷ 500.001 = 180 con; giữ 90.000.180 đ, hoàn 299.820 đ chia theo tỷ lệ vốn.
            Assert.Equal("Sourcing", batch.Status);
            Assert.Equal(180, batch.FundedQuantity);
            Assert.Equal(90_000_180m, batch.TotalConfirmedCapital);
            var shares = await db.CapitalShares.Where(s => s.BatchId == batchId).ToListAsync();
            Assert.Equal(90_000_180m, shares.Sum(s => s.ConfirmedAmount));
            var refunds = await db.PaymentInstructions.Where(p => p.InstructionType == "Refund" && p.Contribution != null && p.Contribution.BatchId == batchId).ToListAsync();
            Assert.Equal(299_820m, refunds.Sum(r => r.Amount));
            var tranches = await db.DisbursementTranches.Where(t => t.BatchId == batchId).OrderBy(t => t.TrancheNo).ToListAsync();
            Assert.Equal(["Receipt", "MidCycle", "Settlement"], tranches.Select(t => t.MilestoneKind));
            Assert.Equal(90_000_180m, tranches.Sum(t => t.PlannedAmount));
            Assert.Equal(3, await db.BatchParticipants.CountAsync(p => p.BatchId == batchId && p.ParticipantRole == "Investor"));
        }
    }

    [Fact]
    public async Task Funding_close_cancels_when_preorder_ratio_is_below_minimum()
    {
        var code = await FundingBatchAsync();
        var investor = await f.CreateUserAsync("NĐT", Roles.Investor);
        long batchId;
        await using (var db = f.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
            batchId = batch.BatchId;
            var now = DateTimeOffset.UtcNow;
            db.Contributions.Add(new Contribution
            {
                BatchId = batchId, InvestorId = investor, Amount = 90_000_000, Status = "Confirmed", ReservedAt = now, ExpiresAt = now,
                ConfirmedAt = now, CreatedAt = now, UpdatedAt = now,
            });
            batch.FundingDeadline = now.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal(FundingCloseService.OutcomeCancelled, outcome!.Outcome);
        }
        await using (var db = f.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchId == batchId);
            Assert.Equal("Cancelled", batch.Status);
            Assert.Contains("đặt trước", batch.CancelReason);
            Assert.Equal(90_000_000m, await db.PaymentInstructions.Where(p => p.InstructionType == "Refund" && p.Contribution!.BatchId == batchId).SumAsync(p => p.Amount));
            // Ghi chú lệnh hoàn nêu đúng lý do: Lô đủ vốn, chỉ thiếu đặt trước
            var note = await db.PaymentInstructions.Where(p => p.InstructionType == "Refund" && p.Contribution!.BatchId == batchId).Select(p => p.BeneficiaryNote).SingleAsync();
            Assert.Contains("huỷ vì tỷ lệ đặt trước", note);
            Assert.DoesNotContain("vốn tối thiểu", note);
        }
    }

    [Fact]
    public async Task Funding_close_uses_the_batch_own_minimum_preorder_ratio()
    {
        // Lô tự khai tỷ lệ đặt trước tối thiểu 0%: đủ vốn mà chưa có đơn đặt trước nào vẫn mở (tham số nền tảng 30% thì đã huỷ, xem test trên)
        var code = await FundingBatchAsync();
        var investor = await f.CreateUserAsync("NĐT tỷ lệ riêng", Roles.Investor);
        long batchId;
        await using (var db = f.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
            Assert.Equal(30m, batch.MinPreorderRatioPct);
            batchId = batch.BatchId;
            var now = DateTimeOffset.UtcNow;
            db.Contributions.Add(new Contribution
            {
                BatchId = batchId, InvestorId = investor, Amount = 90_000_000, Status = "Confirmed", ReservedAt = now, ExpiresAt = now,
                ConfirmedAt = now, CreatedAt = now, UpdatedAt = now,
            });
            batch.MinPreorderRatioPct = 0;
            batch.FundingDeadline = now.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var outcome = await scope.ServiceProvider.GetRequiredService<FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
            Assert.Equal(FundingCloseService.OutcomeCapitalClosed, outcome!.Outcome);
        }
        await using (var check = f.OpenDb())
            Assert.Equal("Sourcing", (await check.Batches.SingleAsync(b => b.BatchId == batchId)).Status);
    }

    [Fact]
    public async Task P_batch_defaults_minimum_preorder_ratio_to_zero_and_persists_explicit_value()
    {
        var farmer = await f.CreateFarmerAsync();
        var buyer = await OfftakeBuyerAsync();
        using var client = farmer.Client(f);

        var json = JsonSerializer.SerializeToNode(Terms(buyer), Br15Fixture.Json)!;
        json.AsObject().Remove("minPreorderRatioPct");
        var defaulted = await Br15Fixture.Body(await client.PostAsJsonAsync("/api/batches", json, Br15Fixture.Json));
        Assert.Equal(0m, defaulted.GetProperty("minPreorderRatioPct").GetDecimal());

        json["minPreorderRatioPct"] = 101;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/batches", json, Br15Fixture.Json)).StatusCode);

        json["minPreorderRatioPct"] = 20;
        var created = await Br15Fixture.Body(await client.PostAsJsonAsync("/api/batches", json, Br15Fixture.Json));
        Assert.Equal(20m, created.GetProperty("minPreorderRatioPct").GetDecimal());
    }

    [Fact]
    public async Task Contribution_by_percentage_converts_to_amount_of_target()
    {
        var code = await FundingBatchAsync();
        var investor = await f.CreateUserAsync("NĐT góp %", Roles.Investor);
        await f.GiveIdNumberAsync(investor);
        using var client = f.Client(investor, Roles.Investor, Roles.Customer);
        var rd = await Br15Fixture.Body(await client.GetAsync("/api/risk-disclosures/active"));
        await Br15Fixture.Body(await client.PostAsJsonAsync("/api/risk-acknowledgements", new { riskDisclosureId = rd.GetProperty("riskDisclosureId").GetInt64(), scrolledToEnd = true }));
        var reserved = await Br15Fixture.Body(await client.PostAsJsonAsync($"/api/batches/{code}/contributions", new { pct = 12.5m }));
        // 12,5% × 100.000.200 = 12.500.025 đ
        Assert.Equal(12_500_025, reserved.GetProperty("amount").GetInt64());
        var both = await client.PostAsJsonAsync($"/api/batches/{code}/contributions", new { pct = 5m, amount = 5_000_000 });
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
    }

    [Fact]
    public async Task Admin_t_batch_goes_to_sourcing_with_planned_quantity_and_no_funding()
    {
        var farmer = await f.CreateFarmerAsync();
        var buyer = await OfftakeBuyerAsync();
        using var admin = f.Admin();
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/batches", new
        {
            batchMode = "T", operatorId = farmer.OperatorId, terms = Terms(buyer),
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        Assert.Equal("T", created.GetProperty("batchMode").GetString());
        Assert.Equal(0, created.GetProperty("remunerationTiers").GetArrayLength());
        await Br15Fixture.Body(await admin.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(), Br15Fixture.Json));
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{code}/submit", null));
        var approved = await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            preorderDeadline = DateTimeOffset.UtcNow.AddDays(10),
        }));
        var batch = approved.GetProperty("batch");
        Assert.Equal("Sourcing", batch.GetProperty("status").GetString());
        Assert.Equal(200, batch.GetProperty("fundedQuantity").GetInt32());
        Assert.Equal("CrabShare", batch.GetProperty("executor").GetProperty("legalName").GetString());

        // Người nuôi không sửa được lô T.
        using var farmerClient = farmer.Client(f);
        var edit = await farmerClient.PutAsJsonAsync($"/api/batches/{code}", Terms(buyer), Br15Fixture.Json);
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
    }

    [Fact]
    public async Task Farmer_cancels_funding_batch_without_confirmed_capital()
    {
        var code = await FundingBatchAsync();
        await using var db = f.OpenDb();
        var operatorId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.OperatorId).SingleAsync();
        var owner = await db.OperatorMembers.Where(m => m.OperatorId == operatorId).Select(m => m.UserId).SingleAsync();
        using var client = f.Client(owner, operatorId, Roles.OperatorMember);
        var cancelled = await Br15Fixture.Body(await client.PostAsJsonAsync($"/api/batches/{code}/cancel", new { reason = "Thời tiết xấu" }));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.Equal("Thời tiết xấu", cancelled.GetProperty("cancelReason").GetString());
    }

    [Fact]
    public async Task Explore_lists_open_batches_and_filters_by_delivery_radius()
    {
        var code = await FundingBatchAsync();
        using var anon = f.Factory.CreateClient();
        // Trại ở Năm Căn (8,76; 105,05). Điểm nhận tại Cà Mau nằm trong 100 km; Hà Nội ngoài giới hạn.
        var nearby = await Br15Fixture.Body(await anon.GetAsync("/api/batches?latitude=9.1769&longitude=105.1509&pageSize=100"));
        var item = nearby.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("batchCode").GetString() == code);
        Assert.InRange(item.GetProperty("distanceKm").GetDecimal(), 45m, 50m);
        Assert.Equal(450_000, item.GetProperty("offers").EnumerateArray()
            .Single(o => o.GetProperty("specCode").GetString() == "FAT-L-G1").GetProperty("pricePerKg").GetInt64());
        Assert.Equal(300_000, item.GetProperty("floorPricePerKg").GetInt64());
        var hanoi = await Br15Fixture.Body(await anon.GetAsync("/api/batches?latitude=21.0285&longitude=105.8542&pageSize=100"));
        Assert.DoesNotContain(hanoi.GetProperty("items").EnumerateArray(), i => i.GetProperty("batchCode").GetString() == code);
        var detail = await Br15Fixture.Body(await anon.GetAsync($"/api/batches/{code}"));
        Assert.NotEqual(0, detail.GetProperty("costByCategory").GetArrayLength());
        var text = detail.GetRawText().ToLowerInvariant();
        Assert.DoesNotContain("roi", text.Replace("receipt", ""));
        Assert.DoesNotContain("yield", text);
    }

    [Fact]
    public async Task Holding_batch_enforces_free_box_capacity_and_snapshots_reference_price_range()
    {
        var farmer = await f.CreateFarmerAsync(slots: 40);
        var buyer = await OfftakeBuyerAsync();
        using var client = farmer.Client(f);

        var specs = await Br15Fixture.Body(await client.GetAsync("/api/specs?crabType=FatteningMudCrab"));
        var lG1 = specs.EnumerateArray().Single(s => s.GetProperty("specCode").GetString() == "FAT-L-G1");
        Assert.Equal(300m, lG1.GetProperty("weightFromG").GetDecimal());
        Assert.Equal(350m, lG1.GetProperty("weightToG").GetDecimal());
        Assert.Equal(325, lG1.GetProperty("conversionWeightG").GetInt32());
        Assert.Equal("LowerInclusive", lG1.GetProperty("weightBoundary").GetString());
        Assert.True(lG1.GetProperty("refMinPricePerKg").GetInt64() > 0);
        Assert.True(lG1.GetProperty("refMaxPricePerKg").GetInt64() > lG1.GetProperty("refMinPricePerKg").GetInt64());

        var overBoxes = await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: 41, holding: true));
        Assert.Equal("batch.exceeds_free_boxes", await Br15Fixture.ErrorCode(overBoxes));

        var noHolding = await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: 100, holding: false));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noHolding.StatusCode);
        Assert.Equal("batch.mode_p_requires_holding", await Br15Fixture.ErrorCode(noHolding));

        using var admin = f.Admin();
        var adminNoHolding = await Br15Fixture.PostJson(admin, "/api/admin/batches", new
        {
            batchMode = "T", operatorId = farmer.OperatorId, terms = Br15Scenario.Terms(buyer, planned: 100, holding: false),
        });
        Assert.Equal(HttpStatusCode.Created, adminNoHolding.StatusCode);

        var withinBoxes = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Br15Scenario.Terms(buyer, planned: 40, holding: true)));
        Assert.Equal(1_000_000, withinBoxes.GetProperty("minContribution").GetInt64());
        var snapOffer = withinBoxes.GetProperty("offers").EnumerateArray().Single(o => o.GetProperty("specCode").GetString() == "FAT-L-G1");
        Assert.Equal(lG1.GetProperty("refMinPricePerKg").GetInt64(), snapOffer.GetProperty("refMinPricePerKg").GetInt64());
        Assert.Equal(lG1.GetProperty("refMaxPricePerKg").GetInt64(), snapOffer.GetProperty("refMaxPricePerKg").GetInt64());
    }

    [Fact]
    public async Task New_cost_plans_cannot_include_a_contingency_fund()
    {
        var farmer = await f.CreateFarmerAsync(slots: 300);
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Terms(await OfftakeBuyerAsync())));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));
        var plan = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(CostPlan(), Br15Fixture.Json))!.AsObject();
        plan["contingencyAmountVnd"] = 1_000_000;
        Assert.Equal("batch.contingency_disabled", await Br15Fixture.ErrorCode(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", plan)));
        plan["contingencyAmountVnd"] = 0;
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", plan));
    }

    /// <summary>Trại 300 hộp, Lô 200 con: Lô đầu giữ hộp từ lúc gửi duyệt, Lô sau chỉ gửi được khi đủ hộp còn lại.</summary>
    [Fact]
    public async Task Submitted_batch_reserves_boxes_until_returned_or_funded_lower()
    {
        var farmer = await f.CreateFarmerAsync(slots: 300);
        var buyer = await OfftakeBuyerAsync();
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        async Task<string> Draft()
        {
            var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Terms(buyer)));
            var code = created.GetProperty("batchCode").GetString()!;
            await using (var db = f.OpenDb())
                await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));
            await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(), Br15Fixture.Json));
            return code;
        }
        Task<HttpResponseMessage> Submit(string code) => client.PostAsync($"/api/batches/{code}/submit", null);

        // Bản nháp không giữ hộp: lưu được cả hai.
        var first = await Draft();
        var second = await Draft();
        await Br15Fixture.Body(await Submit(first));
        var blocked = await Submit(second);
        var text = await blocked.Content.ReadAsStringAsync();
        Assert.Contains("batch.boxes_reserved", text);
        using (var problem = JsonDocument.Parse(text))
            Assert.Contains(problem.RootElement.EnumerateObject(), p => p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Contains("tối đa 100 con"));

        // Trả về sửa thì nhả hộp; đổi lại Lô đầu không gửi lại được khi Lô sau đã giữ.
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{first}/request-revision", new { reason = "Thêm chi phí vận chuyển" }));
        await Br15Fixture.Body(await Submit(second));
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{first}/cost-plan", CostPlan(), Br15Fixture.Json));
        Assert.Equal("batch.boxes_reserved", await Br15Fixture.ErrorCode(await Submit(first)));

        // Đang gọi vốn vẫn giữ đủ; chốt vốn cho 100 con thì nhả 100 hộp.
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{second}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1), fundingDeadline = DateTimeOffset.UtcNow.AddDays(10),
        }));
        Assert.Equal("batch.boxes_reserved", await Br15Fixture.ErrorCode(await Submit(first)));
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchCode == second)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.FundedQuantity, 100).SetProperty(b => b.Status, "Sourcing"));
        await Br15Fixture.Body(await Submit(first));
    }

    [Fact]
    public async Task Mode_p_derives_weights_full_offer_capacity_two_tiers_and_approval_receipt_date_without_blocking_20_of_40_preorder()
    {
        var farmer = await f.CreateFarmerAsync(slots: 40);
        var buyer = await OfftakeBuyerAsync();
        using var client = farmer.Client(f);

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô RAS cua thịt 40 hộp",
            crabType = "FatteningMudCrab",
            plannedQuantity = 40,
            hasHolding = true,
            holdingDays = 30,
            sourcingLeadDays = 4,
            expectedAvgWeightG = (int?)null,
            saleDays = 14,
            deliveryRadiusKm = 100,
            expectedReceiptDate = (DateOnly?)null,
            minViableCapital = 10_000_000L,
            minViableBasis = "20 hộp tối thiểu vận hành RAS",
            minPreorderRatioPct = 30m,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 10m,
            remunerationTiers = Array.Empty<object>(),
            floorPricePerKg = 350_000L,
            offtakeBuyerPartyId = buyer,
            settlementBasis = "StandardCost",
            offers = new[]
            {
                new { specCode = "FAT-M-G1", pricePerKg = 380_000L, conversionWeightG = (int?)null, offeredQuantity = (int?)null },
                new { specCode = "FAT-L-G1", pricePerKg = 440_000L, conversionWeightG = (int?)null, offeredQuantity = (int?)null },
                new { specCode = "FAT-XL-G1", pricePerKg = 520_000L, conversionWeightG = (int?)null, offeredQuantity = (int?)null },
            },
        }));

        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbLegacy = f.OpenDb())
            await dbLegacy.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));
        Assert.Equal(15, created.GetProperty("restockCutoffDays").GetInt32());
        Assert.Equal(3, created.GetProperty("sourcingLeadDays").GetInt32());
        Assert.Equal(3, created.GetProperty("remunerationTiers").GetArrayLength());

        var offers = created.GetProperty("offers").EnumerateArray().ToDictionary(o => o.GetProperty("specCode").GetString()!);
        Assert.Equal(275, offers["FAT-M-G1"].GetProperty("conversionWeightG").GetInt32()); // điểm giữa của size M 250–<300 g
        Assert.Equal(325, offers["FAT-L-G1"].GetProperty("conversionWeightG").GetInt32());
        Assert.Equal(375, offers["FAT-XL-G1"].GetProperty("conversionWeightG").GetInt32());
        Assert.All(offers.Values, o => Assert.Equal(40, o.GetProperty("offeredQuantity").GetInt32()));

        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống 40 con", quantity = 40m, unit = "con", unitPrice = 300_000L },
                new { category = "Feed", description = "Thức ăn 30 ngày", quantity = 25m, unit = "kg", unitPrice = 40_000L, basis = "Cá tạp tươi vựa Năm Căn theo định mức 6,4%/ngày" },
                new { category = "Utilities", description = "Điện nước RAS 30 ngày", quantity = 1m, unit = "gói", unitPrice = 1_200_000L, basis = "Định mức điện nước vận hành RAS 1.000 đ/hộp/ngày" },
                new { category = "Labour", description = "Nhân công chăm sóc 30 ngày", quantity = 1m, unit = "gói", unitPrice = 3_800_000L },
                new { category = "MortalityReserve", description = "Dự phòng hao hụt", quantity = 1m, unit = "gói", unitPrice = 2_000_000L },
            },
        }, Br15Fixture.Json));
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));

        var deadline = DateTimeOffset.UtcNow.AddDays(12);
        using var admin = f.Admin();
        var approved = await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            fundingDeadline = deadline,
        }));
        var expectedReceipt = DateOnly.FromDateTime(deadline.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(3);
        Assert.Equal(expectedReceipt.ToString("yyyy-MM-dd"), approved.GetProperty("batch").GetProperty("expectedReceiptDate").GetString());

        await using var db = f.OpenDb();
        var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, 20_000_000L);

        var customer = await Br15Scenario.CustomerAsync(f);
        using var customerClient = customer.Client(f);
        var preorder = await Br15Fixture.PostJson(customerClient, "/api/preorders", new
        {
            batchCode = code,
            deliverySiteId = customer.SiteId,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 20 } },
        });
        Assert.Equal(HttpStatusCode.Created, preorder.StatusCode);
    }

    [Fact]
    public async Task Mode_p_enforces_biological_economic_and_cost_sanity_bounds()
    {
        var farmer = await f.CreateFarmerAsync(slots: 40);
        var buyer = await OfftakeBuyerAsync();
        using var client = farmer.Client(f);

        object ValidDraft(
            short holdingDays = 30,
            decimal survivalThresholdPct = 85m,
            decimal baseRemunerationPct = 10m,
            long floorPricePerKg = 350_000L,
            object[]? offers = null,
            decimal? grade2DiscountPct = null) => new
        {
            grade2DiscountPct,
            title = "Lô RAS kiểm tra hợp lệ",
            crabType = "FatteningMudCrab",
            plannedQuantity = 40,
            hasHolding = true,
            holdingDays,
            sourcingLeadDays = 3,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = 10_000_000L,
            minViableBasis = "20 hộp tối thiểu",
            minPreorderRatioPct = 30m,
            survivalThresholdPct,
            baseRemunerationPct,
            remunerationTiers = Array.Empty<object>(),
            floorPricePerKg,
            offtakeBuyerPartyId = buyer,
            settlementBasis = "StandardCost",
            offers = offers ??
            [
                new { specCode = "FAT-L-G1", pricePerKg = 440_000L, conversionWeightG = (int?)null, offeredQuantity = (int?)null },
            ],
        };

        var badHolding = await Br15Fixture.PostJson(client, "/api/batches", ValidDraft(holdingDays: 365));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badHolding.StatusCode);
        Assert.Equal("batch.invalid_holding_days", await Br15Fixture.ErrorCode(badHolding));

        var outOnly = await Br15Fixture.PostJson(client, "/api/batches", ValidDraft(
            floorPricePerKg: 200_000L,
            offers: [new { specCode = "FAT-OUT-G1", pricePerKg = 250_000L, conversionWeightG = (int?)null, offeredQuantity = (int?)null }]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, outOnly.StatusCode);
        Assert.Equal("batch.commercial_offer_required", await Br15Fixture.ErrorCode(outOnly));

        var lowPrice = await Br15Fixture.PostJson(client, "/api/batches", ValidDraft(
            floorPricePerKg: 1_000L,
            offers: [new { specCode = "FAT-L-G1", pricePerKg = 1_000L, conversionWeightG = (int?)null, offeredQuantity = (int?)null }]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lowPrice.StatusCode);
        Assert.Equal("batch.offer_price_out_of_range", await Br15Fixture.ErrorCode(lowPrice));

        // Giảm giá cua loại 2: Admin cho từ 10 % đến 20 %.
        foreach (var outside in new[] { 9.99m, 20.01m, 15.123m })
            Assert.Equal("batch.grade2_discount_out_of_range", await Br15Fixture.ErrorCode(
                await Br15Fixture.PostJson(client, "/api/batches", ValidDraft(grade2DiscountPct: outside))));

        var overOffered = await Br15Fixture.PostJson(client, "/api/batches", ValidDraft(
            offers: [new { specCode = "FAT-L-G1", pricePerKg = 440_000L, conversionWeightG = (int?)null, offeredQuantity = (int?)500 }]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overOffered.StatusCode);
        Assert.Equal("batch.offer_exceeds_planned", await Br15Fixture.ErrorCode(overOffered));

        var badSurvival = await Br15Fixture.PostJson(client, "/api/batches", ValidDraft(survivalThresholdPct: 1m));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badSurvival.StatusCode);
        Assert.Equal("batch.invalid_survival_threshold", await Br15Fixture.ErrorCode(badSurvival));

        var badRemuneration = await Br15Fixture.PostJson(client, "/api/batches", ValidDraft(baseRemunerationPct: 99m));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badRemuneration.StatusCode);
        Assert.Equal("batch.invalid_remuneration_rate", await Br15Fixture.ErrorCode(badRemuneration));

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", ValidDraft()));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbLegacy = f.OpenDb())
            await dbLegacy.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));

        var badSeedQty = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống", quantity = 500m, unit = "con", unitPrice = 300_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 40m, unit = "con", unitPrice = 150_000L },
                new { category = "MortalityReserve", description = "Dự phòng", quantity = 1m, unit = "gói", unitPrice = 2_000_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badSeedQty.StatusCode);
        Assert.Equal("batch.seed_quantity_mismatch", await Br15Fixture.ErrorCode(badSeedQty));

        var zeroUnitPrice = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống", quantity = 40m, unit = "con", unitPrice = 300_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 40m, unit = "con", unitPrice = 0L },
                new { category = "MortalityReserve", description = "Dự phòng", quantity = 1m, unit = "gói", unitPrice = 2_000_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, zeroUnitPrice.StatusCode);
        Assert.Equal("batch.cost_item_zero", await Br15Fixture.ErrorCode(zeroUnitPrice));

        var missingMidCycle = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống", quantity = 40m, unit = "con", unitPrice = 300_000L },
                new { category = "MortalityReserve", description = "Dự phòng", quantity = 1m, unit = "gói", unitPrice = 2_000_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missingMidCycle.StatusCode);
        Assert.Equal("batch.midcycle_cost_required", await Br15Fixture.ErrorCode(missingMidCycle));

        var lowReserve = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua giống", quantity = 40m, unit = "con", unitPrice = 300_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 40m, unit = "con", unitPrice = 150_000L },
                new { category = "MortalityReserve", description = "Dự phòng", quantity = 1m, unit = "gói", unitPrice = 100_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lowReserve.StatusCode);
        Assert.Equal("batch.reserve_below_one_crab", await Br15Fixture.ErrorCode(lowReserve));
    }

    [Fact]
    public async Task Ras_v2_mode_p_defaults_floor_85pct_optional_offtake_buyer_kg_seed_two_fair_milestones_and_three_tiers()
    {
        var farmer = await f.CreateFarmerAsync(slots: 50);
        using var client = farmer.Client(f);

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô RAS v2 cua gạch 40 hộp không bên thu mua",
            crabType = "RoeCrab",
            plannedQuantity = 40,
            hasHolding = true,
            holdingDays = 22,
            sourcingLeadDays = 15,
            saleDays = 14,
            deliveryRadiusKm = 120,
            minViableCapital = 4_000_000L,
            minViableBasis = "25 hộp tối thiểu vận hành hệ lọc RAS",
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            offers = new[]
            {
                new { specCode = "ROE-L-G1", pricePerKg = 520_000L },
                new { specCode = "ROE-XL-G1", pricePerKg = 620_000L },
            },
        }));

        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        Assert.Equal(11, created.GetProperty("restockCutoffDays").GetInt32());
        Assert.Equal(3, created.GetProperty("sourcingLeadDays").GetInt32());
        Assert.Equal(0m, created.GetProperty("minPreorderRatioPct").GetDecimal());
        // 85% × 520.000 = 442.000 đ/kg
        Assert.Equal(442_000L, created.GetProperty("floorPricePerKg").GetInt64());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("offtakeBuyer").ValueKind);

        var tiers = created.GetProperty("remunerationTiers").EnumerateArray().ToList();
        Assert.Equal(3, tiers.Count);
        Assert.Equal((0m, 70m, 0m), (tiers[0].GetProperty("survivalFromPct").GetDecimal(), tiers[0].GetProperty("survivalToPct").GetDecimal(), tiers[0].GetProperty("ratePct").GetDecimal()));
        Assert.Equal((70m, 85m, 10m), (tiers[1].GetProperty("survivalFromPct").GetDecimal(), tiers[1].GetProperty("survivalToPct").GetDecimal(), tiers[1].GetProperty("ratePct").GetDecimal()));
        Assert.Equal((85m, 100m, 20m), (tiers[2].GetProperty("survivalFromPct").GetDecimal(), tiers[2].GetProperty("survivalToPct").GetDecimal(), tiers[2].GetProperty("ratePct").GetDecimal()));

        // Kiểm tra chặn khối lượng cua đầu vào bình quân < 80g/con khi khai theo kg.
        var badSeedWeight = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào quá nhẹ", quantity = 2m, unit = "kg", unitPrice = 500_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 10m, unit = "kg", unitPrice = 60_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.seed_weight_out_of_range", await Br15Fixture.ErrorCode(badSeedWeight));

        // 40 con × 0,3 kg/con = 12 kg × 350.000 đ/kg = 4.200.000 đ (105.000 đ/con);
        // Thức ăn 1.200.000 đ + Điện nước RAS 600.000 đ = 1.800.000 đ -> tổng 6.000.000 đ (150.000 đ/con).
        // Đợt 1 = 4.200.000 + 900.000 = 5.100.000 (85%), Đợt 2 = 900.000 (15%).
        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào 12 kg (~300g/con)", quantity = 12m, unit = "kg", unitPrice = 350_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 20m, unit = "kg", unitPrice = 60_000L, basis = "Cá tạp tươi và sò huyết vỗ béo theo báo giá vựa Năm Căn" },
                new { category = "Utilities", description = "Điện, nước vận hành RAS 24/7", quantity = 880m, unit = "hộp-ngày", unitPrice = 682L, basis = "Bơm và sục khí chạy 24/7 theo hoá đơn điện vụ trước" },
            },
        }, Br15Fixture.Json));
        var plan = withCost.GetProperty("costPlan");
        var milestones = plan.GetProperty("milestones").EnumerateArray().ToList();
        Assert.Equal(2, milestones.Count);
        Assert.Equal("Receipt", milestones[0].GetProperty("kind").GetString());
        Assert.Equal("MidCycle", milestones[1].GetProperty("kind").GetString());
        Assert.Equal(100m, milestones[0].GetProperty("pct").GetDecimal() + milestones[1].GetProperty("pct").GetDecimal());
        Assert.InRange(milestones[0].GetProperty("pct").GetDecimal(), 84.9m, 85.1m);

        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));

        var deadline = DateTimeOffset.UtcNow.AddDays(7);
        var overrideDate = DateOnly.FromDateTime(deadline.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(9);
        using var admin = f.Admin();
        var approved = await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            fundingDeadline = deadline,
            expectedReceiptDate = overrideDate,
        }));
        Assert.Equal("Funding", approved.GetProperty("batch").GetProperty("status").GetString());
        Assert.Equal(overrideDate.ToString("yyyy-MM-dd"), approved.GetProperty("batch").GetProperty("expectedReceiptDate").GetString());
        await using var db = f.OpenDb();
        var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();
        Assert.False(await db.BatchParticipants.AnyAsync(p => p.BatchId == batchId && p.ParticipantRole == "OfftakeBuyer"));
    }

    [Fact]
    public async Task Mode_p_submit_requires_active_matched_operator_payout_account()
    {
        var farmer = await f.CreateFarmerAsync(slots: 30);
        using var client = farmer.Client(f);

        await using (var db = f.OpenDb())
            await db.PayoutAccounts.Where(a => a.OwnerOperatorId == farmer.OperatorId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.NameMatchStatus, "Pending"));

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô kiểm tra bắt buộc tài khoản ngân hàng Bên A",
            crabType = "FatteningMudCrab",
            plannedQuantity = 20,
            hasHolding = true,
            holdingDays = 30,
            sourcingLeadDays = 5,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = 2_000_000L,
            minViableBasis = "15 hộp tối thiểu",
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            offers = new[] { new { specCode = "FAT-L-G1", pricePerKg = 420_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 6m, unit = "kg", unitPrice = 300_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 10m, unit = "kg", unitPrice = 50_000L, basis = "Cá tạp tươi theo báo giá vựa địa phương" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 600m, unit = "hộp-ngày", unitPrice = 700L, basis = "Bơm và sục khí chạy 24/7 theo hoá đơn điện vụ trước" },
            },
        }, Br15Fixture.Json));

        var blocked = await client.PostAsync($"/api/batches/{code}/submit", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        Assert.Equal("batch.payout_account_required", await Br15Fixture.ErrorCode(blocked));

        await using (var db = f.OpenDb())
            await db.PayoutAccounts.Where(a => a.OwnerOperatorId == farmer.OperatorId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.NameMatchStatus, "Matched"));

        var submitted = await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        Assert.Equal("PendingApproval", submitted.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ras_v2_early_open_production_preorder_size_grade_allocation_mortality_guard_and_direct_surplus_sale()
    {
        await f.CreateUserAsync("Kiểm phẩm RAS v2", Roles.QcInspector);
        var farmer = await f.CreateFarmerAsync(slots: 40);
        using var farmerClient = farmer.Client(f);

        // 1) Tạo Lô P RAS v2 không có OfftakeBuyer, không có MortalityReserve, chỉ chào giá 1 dòng theo Size FAT-L-G1 (400.000 đ/kg -> sàn 85% = 340.000 đ/kg).
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, "/api/batches", new
        {
            title = "Lô RAS v2 cua thịt đầu-cuối",
            crabType = "FatteningMudCrab",
            plannedQuantity = 30,
            hasHolding = true,
            holdingDays = 30,
            sourcingLeadDays = 5,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = 2_000_000L,
            minViableBasis = "20 hộp tối thiểu",
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            offers = new[] { new { specCode = "FAT-L-G1", pricePerKg = 400_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        Assert.Equal(340_000L, created.GetProperty("floorPricePerKg").GetInt64());
        Assert.Equal(15m, created.GetProperty("grade2DiscountPct").GetDecimal()); // không gửi thì lấy mức mặc định

        var withCost = await Br15Fixture.Body(await farmerClient.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua thịt đầu vào 9 kg", quantity = 9m, unit = "kg", unitPrice = 300_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 15m, unit = "kg", unitPrice = 60_000L, basis = "Thức ăn tươi chọn lọc kèm báo giá vựa Cà Mau" },
                new { category = "Utilities", description = "Điện nước RAS 24/7", quantity = 900m, unit = "hộp-ngày", unitPrice = 1_000L, basis = "Bơm và sục khí chạy 24/7 theo hoá đơn điện vụ trước" },
            },
        }, Br15Fixture.Json));
        var targetCapital = withCost.GetProperty("targetCapital").GetInt64(); // 4.500.000 đ (150.000 đ/con × 30 con)
        Assert.Equal(4_500_000L, targetCapital);
        Assert.Equal(3_600_000L, withCost.GetProperty("minViableCapital").GetInt64());
        Assert.Equal(14, withCost.GetProperty("saleDays").GetInt32());

        await Br15Fixture.Body(await farmerClient.PostAsync($"/api/batches/{code}/submit", null));
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            fundingDeadline = DateTimeOffset.UtcNow.AddDays(10),
        }));

        long batchId;
        await using (var db = f.OpenDb())
            batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();

        // 2) Chưa đủ 100% vốn mục tiêu -> chặn mở Lô sớm (422 funding.not_full).
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, 3_000_000L); // mới đủ 20/30 con
        var prematureOpen = await farmerClient.PostAsync($"/api/batches/{code}/open-early", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, prematureOpen.StatusCode);
        Assert.Equal("funding.not_full", await Br15Fixture.ErrorCode(prematureOpen));

        // Một khách tạo đơn giữ chỗ QR đang bay (PendingDeposit) ngay trước lúc mở Lô sớm.
        var customer1 = await Br15Scenario.CustomerAsync(f);
        using var buyer1 = customer1.Client(f);
        var inFlightOrder = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer1, "/api/preorders", new
        {
            batchCode = code,
            deliverySiteId = customer1.SiteId,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } },
        }));
        var inFlightOrderNo = inFlightOrder.GetProperty("orderNo").GetString()!;
        var inFlightRef = inFlightOrder.GetProperty("deposit").GetProperty("referenceCode").GetString()!;

        // Góp nốt 1.500.000 đ đạt đủ 100% vốn mục tiêu -> money-summary báo đủ 100% trước khi chốt -> Chủ hộ mở Lô sớm thành công.
        await Br15Scenario.ConfirmedContributionAsync(f, batchId, 1_500_000L);
        var fundingMoney = await Br15Fixture.Body(await farmerClient.GetAsync($"/api/batches/{code}/money-summary"));
        Assert.Equal(4_500_000L, fundingMoney.GetProperty("batch").GetProperty("contributed").GetInt64());
        var earlyOpened = await Br15Fixture.Body(await farmerClient.PostAsync($"/api/batches/{code}/open-early", null));
        Assert.Equal("CapitalClosed", earlyOpened.GetProperty("outcome").GetString());
        Assert.Equal(4_500_000L, earlyOpened.GetProperty("confirmedCapital").GetInt64());

        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchId == batchId);
            Assert.Equal("Sourcing", b.Status);
            Assert.Equal(30, b.FundedQuantity);
            var expectedEarlyReceipt = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(3);
            Assert.Equal(expectedEarlyReceipt, b.ExpectedReceiptDate);
            var tranches = await db.DisbursementTranches.Where(t => t.BatchId == batchId).OrderBy(t => t.TrancheNo).ToListAsync();
            Assert.Equal(["Receipt", "MidCycle"], tranches.Select(t => t.MilestoneKind));
            Assert.Equal(4_500_000m, tranches.Sum(t => t.PlannedAmount));
        }

        // Đơn giữ chỗ QR chưa hết hạn không bị huỷ khi Lô mở; khách quét QR sau khi Lô sang Sourcing được xác nhận thẳng (Confirmed).
        var stillPending = await Br15Fixture.Body(await buyer1.GetAsync($"/api/preorders/{inFlightOrderNo}"));
        Assert.Equal("PendingDeposit", stillPending.GetProperty("status").GetString());
        await Br15Scenario.PayAsync(f, inFlightRef);
        var confirmedInSourcing = await Br15Fixture.Body(await buyer1.GetAsync($"/api/preorders/{inFlightOrderNo}"));
        Assert.Equal("Confirmed", confirmedInSourcing.GetProperty("status").GetString());

        // 3) Nhận và thả hộp 30 con cua để Lô chuyển InProduction; ghi 1 con chết kèm ảnh hộp -> không báo động giả MassMortality, còn sống 29 con.
        var crabCodes = new List<string>();
        long slot1Id;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var supplier = new Party
            {
                LegalName = $"Vựa cua RAS {f.Next()}", PartyType = "Household", VerificationStatus = "Verified",
                VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
            };
            supplier.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
            db.Parties.Add(supplier);
            await db.SaveChangesAsync();
            var po = new ProcurementOrder
            {
                PoNo = $"PO{Guid.NewGuid():N}"[..12], BatchId = batchId, SupplierPartyId = supplier.PartyId,
                OrderedOn = DateOnly.FromDateTime(now.UtcDateTime), AgreedSpec = "Cua thịt", Quantity = 30, UnitPrice = 150_000,
                Status = "Received", CreatedBy = farmer.UserId, CreatedAt = now, UpdatedAt = now,
            };
            db.ProcurementOrders.Add(po);
            await db.SaveChangesAsync();
            var lot = new SupplyLot
            {
                LotCode = $"LN{Guid.NewGuid():N}"[..12], ProcurementOrderId = po.SupplyRecordId, BatchId = batchId,
                OriginRegion = "Năm Căn, Cà Mau", HarvestedOn = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1)),
                DeclaredSpecies = "Scylla paramamosain", DeclaredCount = 30, DeclaredWeightKg = 9m, CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync();
            var receipt = new GoodsReceipt
            {
                ReceiptNo = $"GR{Guid.NewGuid():N}"[..12], SupplyLotId = lot.SupplyRecordId, BatchId = batchId,
                ReceivedAt = now, ReceivedBy = farmer.UserId, AcceptedCount = 30, AcceptedWeightG = 9_000,
                Status = "Completed", CompletedAt = now, CreatedAt = now,
            };
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync();
            var slots = await db.PhysicalSlots.Where(s => s.OperatorId == farmer.OperatorId).OrderBy(s => s.SlotCode).Take(30).ToListAsync();
            slot1Id = slots[0].SlotId;
            for (var i = 0; i < 30; i++)
            {
                var crab = new CrabUnit
                {
                    CrabCode = $"CU{Guid.NewGuid():N}"[..10].ToUpperInvariant(), BatchId = batchId,
                    SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
                    Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = 300,
                    InventoryStatus = "Holding", ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
                };
                db.CrabUnits.Add(crab);
                await db.SaveChangesAsync();
                crabCodes.Add(crab.CrabCode);
                db.SlotAllocations.Add(new SlotAllocation { BatchId = batchId, SlotId = slots[i].SlotId, AllocatedAt = now, CreatedAt = now });
                slots[i].Status = "Occupied";
                db.BoxAssignments.Add(new BoxAssignment
                {
                    CrabUnitId = crab.CrabUnitId, BatchId = batchId, SlotId = slots[i].SlotId,
                    AssignedAt = now, Reason = "Stock", ActorId = farmer.UserId, CreatedAt = now,
                });
            }
            db.HoldingOperations.Add(new HoldingOperation
            {
                HoldingCode = $"HO{Guid.NewGuid():N}"[..12], BatchId = batchId, Method = "Hộp RAS", StockedAt = now.AddDays(-Br15Scenario.HoldingDaysElapsed),
                ExpectedEndDate = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime), ResponsibleUserId = farmer.UserId, Status = "Active", CreatedAt = now,
            });
            await db.Batches.Where(b => b.BatchId == batchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "InProduction").SetProperty(b => b.StockedAt, now));
            await db.SaveChangesAsync();
        }

        // Ghi nhận 1/30 con chết (~3,3% < ngưỡng MassMortalityPct): maxRestock == 0 nên không được phát cảnh báo khẩn Mortality giả.
        long deathEvidenceId;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var ev = new Evidence
            {
                BatchId = batchId, SlotId = slot1Id, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg",
                Sha256 = new string('d', 64), CapturedAt = now, ReceivedAt = now, Source = "InAppCapture", ReviewStatus = "Accepted", CreatedAt = now,
            };
            db.Evidences.Add(ev);
            await db.SaveChangesAsync();
            deathEvidenceId = ev.EvidenceRecordId;
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, $"/api/crab-units/{crabCodes[0]}/events", new
        {
            eventType = "Died", evidenceId = deathEvidenceId, note = "1 con yếu chết lẻ",
        }));
        await using (var db = f.OpenDb())
            Assert.False(await db.Alerts.AnyAsync(a => a.BatchId == batchId && a.AlertType == "Mortality"));

        // 4) Lô đã mở thì ngừng nhận bao tiêu, kể cả nhà đầu tư của Lô.
        var customer2 = await Br15Scenario.CustomerAsync(f);
        using var buyer2 = customer2.Client(f);
        var availInProd = await Br15Fixture.Body(await buyer2.GetAsync($"/api/batches/{code}/availability"));
        Assert.False(availInProd.GetProperty("acceptingPreorders").GetBoolean());
        Assert.Equal(29, availInProd.GetProperty("sellableCrabs").GetInt32());
        Assert.Equal(5, availInProd.GetProperty("remainingCrabs").GetInt32());

        var lateOrder = await Br15Fixture.PostJson(buyer2, "/api/preorders", new
        {
            batchCode = code, deliverySiteId = customer2.SiteId,
            lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } },
        });
        Assert.Equal("preorder.not_open", await Br15Fixture.ErrorCode(lateOrder));

        // 5) Thu hoạch & phân hạng: cua đạt FAT-L-G1 (320g, CL 7.5cm) tự động phân bổ vào đơn Size L (FAT-L-G1), còn cua BELOW bị chặn!
        // Để kiểm cả bán phần dư ở bước 6 mà không phải đo đủ 29 con, hạ đợt giao còn 1 con, rồi duyệt 3 con (1 SPECIAL -> Allocated, 1 G1 dư -> Graded, 1 BELOW -> Graded).
        await using (var db = f.OpenDb())
        {
            var tranches = await db.DeliveryTranches.Include(t => t.Lines)
                .Where(t => db.SalesOrders.Any(o => o.OrderId == t.OrderId && o.BatchId == batchId))
                .OrderBy(t => t.DeliveryRecordId).ToListAsync();
            tranches[0].Lines.First().ConvertedCrabs = 1;
            tranches[0].Lines.First().QtyCrabs = 1;
            // Đưa các con còn lại (crabCodes[4..29]) sang Sold trước để duyệt xong 3 con là Lô vào Selling.
            var skipCodes = crabCodes.Skip(4).ToList();
            await db.CrabUnits.Where(c => c.BatchId == batchId && skipCodes.Contains(c.CrabCode))
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Sold"));
            await db.BoxAssignments.Where(a => a.BatchId == batchId && a.LeftAt == null && db.CrabUnits.Any(c => c.CrabUnitId == a.CrabUnitId && skipCodes.Contains(c.CrabCode)))
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.LeftAt, DateTimeOffset.UtcNow).SetProperty(a => a.LeaveReason, "Harvested"));
            await db.SaveChangesAsync();
        }

        await Br15Scenario.ArriveInspectorAsync(f, code);
        await Br15Fixture.Body(await farmerClient.PostAsync($"/api/batches/{code}/start-harvest", null));
        using var weigher = await Br15Scenario.WeigherAsync(f, code);
        async Task ApproveManualGradeAsync(string crabCode, decimal weightG, decimal clCm)
        {
            var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode, procedure = "Manual" }));
            var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher,
                $"/api/measurement-sessions/{session.GetProperty("sessionNo").GetString()}/values", new { weightG, carapaceLengthCm = clCm }));
            long qcUserId;
            await using (var db = f.OpenDb())
                qcUserId = await db.QcAssignments.Where(a => a.BatchId == batchId && a.AssignmentKind == "GradingSession")
                    .OrderByDescending(a => a.QcRecordId).Select(a => a.QcUserId).FirstAsync();
            using var qc = f.Client(qcUserId, Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{measured.GetProperty("decision").GetProperty("decisionNo").GetString()}/approve", new { }));
        }

        await ApproveManualGradeAsync(crabCodes[1], 320m, 8.2m);  // FAT-L BELOW (isSubstandard = true) -> không phân bổ vào PreOrder
        await ApproveManualGradeAsync(crabCodes[2], 320m, 7.5m);  // Đạt (FAT-L-G1) -> tự động phân bổ vào đơn FAT-L-G1!
        await ApproveManualGradeAsync(crabCodes[3], 320m, 7.95m); // FAT-L-G1 -> đơn đã đủ 1/1 nên ở lại tồn Graded để bán phần dư!

        await using (var db = f.OpenDb())
        {
            Assert.Equal("Selling", await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.Status).SingleAsync());
            var cBelow = await db.CrabUnits.SingleAsync(c => c.CrabCode == crabCodes[1]);
            var cSpecial = await db.CrabUnits.SingleAsync(c => c.CrabCode == crabCodes[2]);
            var cSurplus = await db.CrabUnits.SingleAsync(c => c.CrabCode == crabCodes[3]);
            Assert.Equal("Graded", cBelow.InventoryStatus);
            Assert.Equal("Allocated", cSpecial.InventoryStatus);
            Assert.Equal("Graded", cSurplus.InventoryStatus);
            var alloc = await db.InventoryAllocations.SingleAsync(a => a.CrabUnitId == cSpecial.CrabUnitId && a.ReleasedAt == null);
            Assert.False(alloc.IsSubstitution); // chỉ còn hạng Đạt: cua đạt vào đúng quy cách của dòng, không phải thay thế
        }

        // 6) Phần dư tự lên trang mua sỉ theo giá đã khoá; còn trong kỳ bán sỉ 14 ngày thì người nuôi không tự gõ tên khách và giá để bán, dù giá cao hơn giá sàn.
        var typedByHand = await Br15Fixture.PostJson(farmerClient, $"/api/batches/{code}/invoiced-sales", new
        {
            saleReason = "Surplus",
            buyerName = "Nhà hàng Hải Sản Cà Mau",
            crabCodes = new[] { crabCodes[3] },
            kg = 0.32m,
            pricePerKg = 350_000L,
        });
        Assert.Equal("sale.sales_window_open", await Br15Fixture.ErrorCode(typedByHand));
        using var customerClient = (await Br15Scenario.CustomerAsync(f)).Client(f);
        var listed = (await Br15Fixture.Body(await customerClient.GetAsync("/api/wholesale"))).EnumerateArray()
            .Single(l => l.GetProperty("batchCode").GetString() == code);
        Assert.Equal(2, listed.GetProperty("available").GetInt32()); // 1 con Đạt dư và 1 con loại 2
    }

    [Fact]
    public async Task Mode_p_uses_platform_terms_and_derives_minimum_from_whole_crabs()
    {
        var farmer = await f.CreateFarmerAsync();
        using var client = farmer.Client(f);

        // 1) Lô P gửi minViableBasis = null phải được chấp nhận và lưu null.
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô cua nuôi — đợt tháng 12",
            crabType = "FatteningMudCrab",
            plannedQuantity = 40,
            hasHolding = true,
            holdingDays = 25,
            sourcingLeadDays = 3,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = 3_000_000L,
            minViableBasis = (string?)null,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            remunerationTiers = Array.Empty<object>(),
            settlementBasis = "StandardCost",
            offers = new[] { new { specCode = "FAT-M-G1", pricePerKg = 400_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        Assert.Equal(JsonValueKind.Null, created.GetProperty("minViableBasis").ValueKind);

        // 2) Cập nhật với minViableBasis toàn khoảng trắng cũng chuẩn hoá về null.
        var updated = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}", new
        {
            title = "Lô cua nuôi — đợt tháng 12",
            crabType = "FatteningMudCrab",
            plannedQuantity = 40,
            hasHolding = true,
            holdingDays = 25,
            sourcingLeadDays = 3,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = 3_200_000L,
            minViableBasis = "   ",
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            remunerationTiers = Array.Empty<object>(),
            settlementBasis = "StandardCost",
            offers = new[] { new { specCode = "FAT-M-G1", pricePerKg = 400_000L } },
        }, Br15Fixture.Json));
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("minViableBasis").ValueKind);

        // 3) Trình duyệt mới không gửi các điều khoản do hệ thống quản lý.
        var missingMinCap = await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô theo quy tắc hệ thống",
            crabType = "FatteningMudCrab",
            plannedQuantity = 41,
            hasHolding = true,
            holdingDays = 25,
            deliveryRadiusKm = 100,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            remunerationTiers = Array.Empty<object>(),
            settlementBasis = "StandardCost",
            offers = new[] { new { specCode = "FAT-M-G1", pricePerKg = 400_000L } },
        });
        var draft = await Br15Fixture.Body(missingMinCap);
        Assert.Equal(3, draft.GetProperty("sourcingLeadDays").GetInt32());
        Assert.Equal(14, draft.GetProperty("saleDays").GetInt32());
        var draftCode = draft.GetProperty("batchCode").GetString();
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == draftCode).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        var plan = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{draftCode}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 9.225m, unit = "kg", unitPrice = 320_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "vụ", unitPrice = 400_001L },
                new { category = "Utilities", description = "Điện nước", quantity = 1m, unit = "vụ", unitPrice = 1_000_000L, basis = "Bơm và sục khí chạy 24/7 theo hoá đơn điện vụ trước" },
            },
        }, Br15Fixture.Json));
        Assert.Equal(33 * ((4_352_001L + 40) / 41), plan.GetProperty("minViableCapital").GetInt64());
    }

    [Fact]
    public async Task Cost_norms_endpoint_and_three_tier_cost_plan_validation()
    {
        var farmer = await f.CreateFarmerAsync(slots: 50);
        using var client = farmer.Client(f);

        // 1) Đọc cấu hình định mức chi phí từ API
        var normsRes = await client.GetAsync("/api/batches/cost-norms");
        normsRes.EnsureSuccessStatusCode();
        var norms = await Br15Fixture.Body(normsRes);
        Assert.Equal(4.5m, norms.GetProperty("feedPctDefaultPerDay").GetDecimal());
        Assert.Equal(15m, norms.GetProperty("feedPctHardCapPerDay").GetDecimal());
        Assert.Equal(70_000L, norms.GetProperty("feedUnitPriceHardMaxVnd").GetInt64());
        Assert.Equal((14, 7), (norms.GetProperty("saleDays").GetInt32(), norms.GetProperty("investorSaleDays").GetInt32()));
        Assert.Equal(5000L, norms.GetProperty("utilitiesRateHardMaxVnd").GetInt64());

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô kiểm tra định mức 3 tầng",
            crabType = "FatteningMudCrab",
            plannedQuantity = 40,
            hasHolding = true,
            holdingDays = 25,
            sourcingLeadDays = 3,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = 3_000_000L,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            offers = new[] { new { specCode = "FAT-M-G1", pricePerKg = 400_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));

        // 2) Vượt trần sinh học thức ăn (> 15%/ngày: 9kg × 15% × 28,5 ngày quy đổi = 38,5kg) => 422 batch.feed_exceeds_biological_cap
        var bioBlocked = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 9m, unit = "kg", unitPrice = 320_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 45m, unit = "kg", unitPrice = 35_000L, basis = "Cố tình vượt trần sinh học" },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 1_000_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.feed_exceeds_biological_cap", await Br15Fixture.ErrorCode(bioBlocked));

        // 3) Vượt trần điện nước (> 5.000 đ/hộp/ngày) => 422 batch.utilities_exceeds_cap
        var utilBlocked = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 9m, unit = "kg", unitPrice = 320_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 11.5m, unit = "kg", unitPrice = 35_000L },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 6_500_000L, basis = "Giải trình dài nhưng vượt trần" },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.utilities_exceeds_cap", await Br15Fixture.ErrorCode(utilBlocked));

        // 4) Điện nước cao hơn mức chuẩn nhưng thiếu lý do => 422 batch.cost_basis_required
        var missingBasis = await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 9m, unit = "kg", unitPrice = 320_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 11.5m, unit = "kg", unitPrice = 48_000L },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 1_900_000L },
            },
        }, Br15Fixture.Json);
        Assert.Equal("batch.cost_basis_required", await Br15Fixture.ErrorCode(missingBasis));

        // 5) Có Basis đầy đủ => 200 OK và trả về Assessment để Admin xem
        var saved = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 9m, unit = "kg", unitPrice = 320_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 11.5m, unit = "kg", unitPrice = 48_000L },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 1_900_000L, basis = "Chạy thêm chiller làm mát nước mùa nắng nóng" },
            },
        }, Br15Fixture.Json));
        var plan = saved.GetProperty("costPlan");
        Assert.Equal("HighRisk", plan.GetProperty("assessment").GetProperty("overallLevel").GetString());
        Assert.Equal(0, plan.GetProperty("assessment").GetProperty("warningCount").GetInt32());
        Assert.Equal(1, plan.GetProperty("assessment").GetProperty("highRiskCount").GetInt32());

        // 6) Mở thêm Lô B chạy trùng kỳ trên cùng trại => API trả farmUtilitiesOverlap để Admin đối chiếu toàn trại
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        var batchBCreated = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = "Lô B chạy song song kiểm tra trùng kỳ điện nước",
            crabType = "FatteningMudCrab",
            plannedQuantity = 10,
            hasHolding = true,
            holdingDays = 25,
            sourcingLeadDays = 3,
            saleDays = 14,
            deliveryRadiusKm = 100,
            minViableCapital = 1_000_000L,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            offers = new[] { new { specCode = "FAT-M-G1", pricePerKg = 400_000L } },
        }));
        var codeB = batchBCreated.GetProperty("batchCode").GetString()!;
        await using (var dbV1 = f.OpenDb())
            await dbV1.Batches.Where(x => x.BatchCode == codeB).ExecuteUpdateAsync(s => s.SetProperty(x => x.SourcingTermsVersion, 1));
        var savedB = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{codeB}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 2.25m, unit = "kg", unitPrice = 320_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity = 5m, unit = "kg", unitPrice = 35_000L },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 112_000L }, // đúng chuẩn 350 đ × 10 hộp × 32 ngày
            },
        }, Br15Fixture.Json));
        var overlap = savedB.GetProperty("costPlan").GetProperty("assessment").GetProperty("farmUtilitiesOverlap");
        Assert.Equal("HighRisk", overlap.GetProperty("level").GetString()); // Lô A đang thu 1.484 đ/hộp/ngày so với mức tham chiếu 350 đ/hộp/ngày
        Assert.Equal(1, overlap.GetProperty("concurrentBatches").GetArrayLength());
        Assert.Equal(code, overlap.GetProperty("concurrentBatches")[0].GetProperty("batchCode").GetString());
    }

    [Fact]
    public async Task Feed_cost_uses_price_per_kg_server_computes_kg_and_admin_sets_the_maximum_price()
    {
        var farmer = await f.CreateFarmerAsync(slots: 120);
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        object Terms(int qty) => new
        {
            title = "Lô nhập giá một kg thức ăn", crabType = "FatteningMudCrab", plannedQuantity = qty, hasHolding = true, holdingDays = 30,
            inputAvgWeightG = 225, deliveryRadiusKm = 100, survivalThresholdPct = 85m, baseRemunerationPct = 20m, settlementBasis = "StandardCost",
            supplierName = "Vựa cua Năm Căn", supplierPhone = "0912345678",
            offers = new[] { new { specCode = "FAT-L-G1", pricePerKg = 420_000L } },
        };
        Task<HttpResponseMessage> Save(string code, string unit, decimal quantity, long unitPrice, string? feedBasis = null) => client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = 22.5m, unit = "kg", unitPrice = 300_000L },
                new { category = "Feed", description = "Thức ăn cả vụ", quantity, unit, unitPrice, basis = feedBasis },
                new { category = "Utilities", description = "Điện nước RAS", quantity = 1m, unit = "vụ", unitPrice = 1_295_000L },
            },
        }, Br15Fixture.Json);

        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Terms(100)));
        var code = created.GetProperty("batchCode").GetString()!;
        Assert.Equal(14, created.GetProperty("saleDays").GetInt32());

        // Gửi cờ "auto" thì máy chủ bỏ qua số kg gửi lên (1 kg) và tự tính: 22,5 kg cua × 4,5% × (30 + 7×0,5) ngày = 33,9 kg × 30.000 đ = 1.017.000 đ.
        var saved = await Br15Fixture.Body(await Save(code, "kg", 1m, 30_000L, "auto"));
        var feed = saved.GetProperty("costPlan").GetProperty("items").EnumerateArray().Single(i => i.GetProperty("category").GetString() == "Feed");
        Assert.Equal(33.9m, feed.GetProperty("quantity").GetDecimal());
        Assert.Equal(1_017_000L, feed.GetProperty("amount").GetInt64());
        var feedPlan = saved.GetProperty("capitalPlanSummary").GetProperty("feedPlan");
        // Tiền mỗi con và %/ngày chia theo 33,5 ngày quy đổi, nên khớp mức 4,5%/ngày hiện lúc soạn Lô.
        Assert.Equal((4.5m, 20m), (feedPlan.GetProperty("dailyPct").GetDecimal(), feedPlan.GetProperty("estimateTolerancePct").GetDecimal()));
        Assert.Equal((30_000L, 304L, 37), (feedPlan.GetProperty("unitPriceVnd").GetInt64(),
            feedPlan.GetProperty("perCrabPerDayVnd").GetInt64(), feedPlan.GetProperty("fundedDays").GetInt32()));

        // Đổi số cua thì số kg tự đổi theo: 50 con = 11,25 kg -> 17,0 kg.
        var resized = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}", Terms(50), Br15Fixture.Json));
        Assert.Equal(17.0m, resized.GetProperty("costPlan").GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("category").GetString() == "Feed").GetProperty("quantity").GetDecimal());
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}", Terms(100), Br15Fixture.Json));

        // Giá quá mức tối đa bị chặn, kể cả khi gửi tổng tiền thay cho giá 1 kg.
        Assert.Equal("batch.feed_price_too_high", await Br15Fixture.ErrorCode(await Save(code, "kg", 33.9m, 300_000L)));
        Assert.Equal("batch.feed_price_too_high", await Br15Fixture.ErrorCode(await Save(code, "vụ", 1m, 5_000_000L)));

        // Quản trị đổi mức tối đa thì có hiệu lực ngay, không sửa code.
        Task<HttpResponseMessage> SetParam(string key, decimal value) =>
            admin.PostAsJsonAsync("/api/admin/parameters", new { key, value, effectiveFrom = DateTimeOffset.UtcNow });
        Assert.Equal(HttpStatusCode.Created, (await SetParam("FeedUnitPriceHardMaxVnd", 25_000)).StatusCode);
        try
        {
            Assert.Equal("batch.feed_price_too_high", await Br15Fixture.ErrorCode(await Save(code, "kg", 33.9m, 30_000L)));
        }
        finally
        {
            Assert.Equal(HttpStatusCode.Created, (await SetParam("FeedUnitPriceHardMaxVnd", 70_000)).StatusCode);
        }
        await Br15Fixture.Body(await Save(code, "kg", 33.9m, 30_000L));

        var outOfSource = await SetParam("FeedPctDefaultPerDay", 12);
        Assert.Contains("nằm ngoài khoảng 2–10% theo tài liệu nuôi cua RAS và FAO/Đại học Cần Thơ",
            JsonDocument.Parse(await outOfSource.Content.ReadAsStringAsync()).RootElement.GetProperty("detail").GetString());
    }
}
