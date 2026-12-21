using System.Net;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Kiểm thử đối soát chấm dứt mua nguồn sau chốt vốn (TC29–TC34).
/// Đảm bảo công thức A / B / C / A-B-C chính xác tuyệt đối, không hoàn trùng, không gán Refunded sớm.
/// </summary>
[Trait("Category", "Database")]
public sealed class ProcurementReconciliationTests : IClassFixture<SingleSupplierV2Fixture>
{
    private readonly SingleSupplierV2Fixture f;

    public ProcurementReconciliationTests(SingleSupplierV2Fixture f)
    {
        this.f = f;
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero));
    }

    private async Task EnsureActivePayoutAccountAsync(long userId)
    {
        await using var db = f.OpenDb();
        if (await db.PayoutAccounts.AnyAsync(p => p.OwnerUserId == userId && p.Status == "Active" && p.NameMatchStatus == "Matched"))
            return;
        var now = f.Clock.GetUtcNow();
        db.PayoutAccounts.Add(new PayoutAccount
        {
            OwnerUserId = userId,
            BankCode = "VCB",
            AccountNo = $"001100{f.Next():D6}",
            AccountHolderName = "NGUOI THU HUONG",
            NameMatchStatus = "Matched",
            Status = "Active",
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private async Task<(long BatchId, string Code, string PoNo, long AccountId, long InvestorId, long CustomerId, long ContributionId, long OrderId)> SeedReconciliationScenarioAsync(
        long contributionPaid = 5_050_000L,
        long refundedSucceededOdd = 50_000L,
        long inFlightRefund = 0L,
        long depositPaid = 400_000L,
        bool includeCustomerPayout = true,
        bool includeUnpaidDeposit = false,
        bool includeOpenReceipt = false,
        bool includeFailedRefund = false)
    {
        var farmer = await f.CreateFarmerAsync(slots: 55);
        var investorId = await f.CreateUserAsync("NĐT Recon", Roles.Investor);
        var customerId = await f.CreateUserAsync("Khách Recon", Roles.Customer);
        await EnsureActivePayoutAccountAsync(investorId);
        if (includeCustomerPayout) await EnsureActivePayoutAccountAsync(customerId);

        var now = f.Clock.GetUtcNow();
        await using var db = f.OpenDb();
        var sup = new Party
        {
            LegalName = $"Vựa Recon {f.Next()}",
            PartyType = "Household",
            VerificationStatus = "Verified",
            VerifiedAt = now,
            RegisteredAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        sup.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(sup);
        await db.SaveChangesAsync();

        var code = $"CS-RC-{f.Next()}";
        var batch = new Batch
        {
            BatchCode = code,
            Title = $"Lô Recon {code}",
            OperatorId = farmer.OperatorId,
            CrabType = "FatteningMudCrab",
            BatchMode = "P",
            Status = "Sourcing",
            SeedQuantity = 40,
            ExpectedOutputKg = 16m,
            HasHolding = true,
            CycleDays = 30,
            RestockCutoffDays = 15,
            SurvivalThresholdPct = 85m,
            BaseRemunerationPct = 10m,
            OperatorSharePct = 10m,
            OfftakePreorderCapPct = 0m,
            OfftakeDepositPct = 0m,
            MinContribution = 100_000L,
            SupplierPartyId = sup.PartyId,
            SourcingTermsVersion = 2,
            ProcPolicyVersion = 1,
            ProcScheduleHours = 48,
            ProcDeliveryDays = 7,
            ProcExtensionDays = 3,
            ProcAdminRemindHours = 12,
            ProcAdminReviewHours = 24,
            ProcAdminFallbackHours = 48,
            ProcAutoReconcileAllowed = true,
            MinViableCapital = contributionPaid,
            TargetCapital = contributionPaid,
            MaxCapital = contributionPaid,
            SourcingStartedAt = now.AddDays(-8),
            CreatedAt = now.AddDays(-10),
            UpdatedAt = now,
        };
        db.Batches.Add(batch);
        await db.SaveChangesAsync();

        var account = new BatchAccount
        {
            BatchId = batch.BatchId,
            ProviderName = "MockBank",
            ProviderAccountNo = $"ACC-{code}",
            Status = "Open",
            OpenedAt = now.AddDays(-9),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.BatchAccounts.Add(account);
        await db.SaveChangesAsync();

        var poNo = $"PO-RC-{f.Next()}";
        var po = new ProcurementOrder
        {
            BatchId = batch.BatchId,
            PoNo = poNo,
            SupplierPartyId = sup.PartyId,
            OrderedOn = DateOnly.FromDateTime(now.UtcDateTime),
            AgreedSpec = "FatteningMudCrab · 350–450 g/con",
            Quantity = 40,
            UnitPrice = 250_000m,
            Status = "AwaitingSchedule",
            CreatedBy = farmer.UserId,
            OriginalInitialDeliveryDueAt = now.AddDays(-2),
            InitialDeliveryDueAt = now.AddDays(-2),
            ExtensionLimitAt = now.AddDays(1),
            ProcurementCaseStatus = "Reconciliation",
            ProcurementCaseAt = now.AddDays(-2),
            ReconciliationVersion = 1,
            CreatedAt = now.AddDays(-8),
            UpdatedAt = now,
        };
        db.ProcurementOrders.Add(po);

        var contrib = new Contribution
        {
            BatchId = batch.BatchId,
            InvestorId = investorId,
            Amount = contributionPaid,
            Status = "Confirmed",
            ReservedAt = now.AddDays(-9),
            ExpiresAt = now.AddDays(-8),
            ConfirmedAt = now.AddDays(-9),
            CreatedAt = now.AddDays(-9),
            UpdatedAt = now,
        };
        db.Contributions.Add(contrib);

        var order = new SalesOrder
        {
            OrderNo = $"SO-RC-{f.Next()}",
            BatchId = batch.BatchId,
            CustomerId = customerId,
            OrderType = "PreOrder",
            TotalAmount = depositPaid * 2,
            DepositAmount = depositPaid,
            RecipientName = "Khách Recon",
            RecipientPhone = "0901234567",
            ShippingAddress = "TP HCM",
            PlacedAt = now.AddDays(-7),
            Status = "DepositPaid",
            CreatedAt = now.AddDays(-7),
            UpdatedAt = now,
        };
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync();

        var prContrib = new PaymentRequest
        {
            ReferenceCode = $"GV{f.Next():D10}",
            BatchAccountId = account.BatchRecordId,
            ContributionId = contrib.ContributionId,
            Purpose = "Contribution",
            Amount = contributionPaid,
            Status = "Paid",
            ExpiresAt = now.AddDays(-8),
            CreatedAt = now.AddDays(-9),
            UpdatedAt = now,
        };
        db.PaymentRequests.Add(prContrib);
        await db.SaveChangesAsync();

        db.ProviderTransactions.Add(new ProviderTransaction
        {
            ProviderTxnId = $"TXN-IN-C-{f.Next()}",
            BatchAccountId = account.BatchRecordId,
            Direction = "In",
            Amount = contributionPaid,
            ReferenceCode = prContrib.ReferenceCode,
            PaymentRequestId = prContrib.PaymentRecordId,
            MatchStatus = "Matched",
            OccurredAt = now.AddDays(-9),
            ReceivedAt = now.AddDays(-9),
        });

        if (depositPaid > 0)
        {
            var prDep = new PaymentRequest
            {
                ReferenceCode = $"OD{f.Next():D10}",
                BatchAccountId = account.BatchRecordId,
                OrderId = order.OrderId,
                Purpose = "PreOrderDeposit",
                Amount = depositPaid,
                Status = "Paid",
                ExpiresAt = now.AddDays(-6),
                CreatedAt = now.AddDays(-7),
                UpdatedAt = now,
            };
            db.PaymentRequests.Add(prDep);
            await db.SaveChangesAsync();

            db.ProviderTransactions.Add(new ProviderTransaction
            {
                ProviderTxnId = $"TXN-IN-D-{f.Next()}",
                BatchAccountId = account.BatchRecordId,
                Direction = "In",
                Amount = depositPaid,
                ReferenceCode = prDep.ReferenceCode,
                PaymentRequestId = prDep.PaymentRecordId,
                MatchStatus = "Matched",
                OccurredAt = now.AddDays(-7),
                ReceivedAt = now.AddDays(-7),
            });
        }

        if (includeUnpaidDeposit)
        {
            var unpaidOrder = new SalesOrder
            {
                OrderNo = $"SO-UN-{f.Next()}",
                BatchId = batch.BatchId,
                CustomerId = customerId,
                OrderType = "PreOrder",
                TotalAmount = 200_000L,
                DepositAmount = 100_000L,
                RecipientName = "Khách Chưa Cọc",
                RecipientPhone = "0909876543",
                ShippingAddress = "TP HCM",
                PlacedAt = now.AddDays(-6),
                Status = "PendingDeposit",
                CreatedAt = now.AddDays(-6),
                UpdatedAt = now,
            };
            db.SalesOrders.Add(unpaidOrder);
            await db.SaveChangesAsync();
            db.PaymentRequests.Add(new PaymentRequest
            {
                ReferenceCode = $"UP{f.Next():D10}",
                BatchAccountId = account.BatchRecordId,
                OrderId = unpaidOrder.OrderId,
                Purpose = "PreOrderDeposit",
                Amount = 100_000L,
                Status = "Pending",
                ExpiresAt = now.AddDays(1),
                CreatedAt = now.AddDays(-6),
                UpdatedAt = now,
            });
        }

        if (refundedSucceededOdd > 0)
        {
            var oddInst = new PaymentInstruction
            {
                BatchAccountId = account.BatchRecordId,
                InstructionType = "Refund",
                ContributionId = contrib.ContributionId,
                Amount = refundedSucceededOdd,
                Status = "Succeeded",
                BeneficiaryNote = "Hoàn phần góp lẻ",
                SentAt = now.AddDays(-8),
                CompletedAt = now.AddDays(-8),
                CreatedAt = now.AddDays(-8),
                UpdatedAt = now.AddDays(-8),
            };
            db.PaymentInstructions.Add(oddInst);
            await db.SaveChangesAsync();

            db.ProviderTransactions.Add(new ProviderTransaction
            {
                ProviderTxnId = $"TXN-OUT-ODD-{f.Next()}",
                BatchAccountId = account.BatchRecordId,
                Direction = "Out",
                Amount = refundedSucceededOdd,
                InstructionId = oddInst.PaymentRecordId,
                MatchStatus = "Matched",
                OccurredAt = now.AddDays(-8),
                ReceivedAt = now.AddDays(-8),
            });
        }

        if (inFlightRefund > 0)
        {
            db.PaymentInstructions.Add(new PaymentInstruction
            {
                BatchAccountId = account.BatchRecordId,
                InstructionType = "Refund",
                ContributionId = contrib.ContributionId,
                Amount = inFlightRefund,
                Status = "Sent",
                BeneficiaryNote = "Lệnh hoàn đang chạy",
                SentAt = now.AddDays(-1),
                CreatedAt = now.AddDays(-1),
                UpdatedAt = now,
            });
        }

        if (includeFailedRefund)
        {
            db.PaymentInstructions.Add(new PaymentInstruction
            {
                BatchAccountId = account.BatchRecordId,
                InstructionType = "Refund",
                ContributionId = contrib.ContributionId,
                Amount = 100_000L,
                Status = "Failed",
                BeneficiaryNote = "Lệnh hoàn lỗi",
                CreatedAt = now.AddDays(-1),
                UpdatedAt = now,
            });
        }

        if (includeOpenReceipt)
        {
            var lot = new SupplyLot
            {
                LotCode = $"LOT-{f.Next()}",
                ProcurementOrderId = po.SupplyRecordId,
                BatchId = batch.BatchId,
                OriginRegion = "Cà Mau",
                HarvestedOn = DateOnly.FromDateTime(now.UtcDateTime),
                DeclaredSpecies = "Scylla paramamosain",
                DeclaredCount = 10,
                DeclaredWeightKg = 4.0m,
                CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync();

            db.GoodsReceipts.Add(new GoodsReceipt
            {
                BatchId = batch.BatchId,
                SupplyLotId = lot.SupplyRecordId,
                ReceiptNo = $"GR-RC-{f.Next()}",
                ReceivedAt = now,
                ReceivedBy = farmer.UserId,
                Status = "Inspecting",
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync();
        return (batch.BatchId, code, poNo, account.BatchRecordId, investorId, customerId, contrib.ContributionId, order.OrderId);
    }

    [Fact]
    public async Task TC29_ExactFormula_5050000Minus50000Plus400000_Creates5400000ObligationsWithoutPrematureRefunded()
    {
        var s = await SeedReconciliationScenarioAsync(
            contributionPaid: 5_050_000L,
            refundedSucceededOdd: 50_000L,
            depositPaid: 400_000L,
            includeUnpaidDeposit: true);

        using var admin = f.Admin();
        var preview = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/procurement-cases/{s.PoNo}/reconciliation-preview"));
        Assert.True(preview.GetProperty("canApproveRefunds").GetBoolean());
        Assert.Equal(5_450_000L, preview.GetProperty("totalCollectedA").GetInt64());
        Assert.Equal(50_000L, preview.GetProperty("totalRefundedB").GetInt64());
        Assert.Equal(0L, preview.GetProperty("totalInFlightC").GetInt64());
        Assert.Equal(5_400_000L, preview.GetProperty("totalCanCreateMore").GetInt64());

        var closeVer = (await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{s.PoNo}/reconcile", new
        {
            action = "ApproveRefunds",
            version = 0,
            reason = "Duyệt đối soát chấm dứt mua nguồn",
            expectedReconciliationVersion = 1,
        }))).GetInt32();
        Assert.Equal(1, closeVer);

        await using var db = f.OpenDb();
        var obligations = await db.ProcurementRefundObligations.AsNoTracking().Where(o => o.BatchId == s.BatchId).ToListAsync();
        Assert.Equal(2, obligations.Count);
        Assert.Equal(5_400_000L, obligations.Sum(o => o.Amount));

        // Contribution and Order must NOT be marked Refunded before bank confirms Succeeded
        var contrib = await db.Contributions.AsNoTracking().SingleAsync(c => c.ContributionId == s.ContributionId);
        Assert.NotEqual("Refunded", contrib.Status);
        var order = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderId == s.OrderId);
        Assert.Equal("Cancelled", order.Status);

        // Unpaid pending request was cancelled without creating refund obligation
        var pendingReqs = await db.PaymentRequests.AsNoTracking().Where(r => r.BatchAccountId == s.AccountId && r.Status == "Pending").ToListAsync();
        Assert.Empty(pendingReqs);
    }

    [Fact]
    public async Task TC30_InFlightRefund_IsNotDuplicated()
    {
        var s = await SeedReconciliationScenarioAsync(
            contributionPaid: 5_050_000L,
            refundedSucceededOdd: 50_000L,
            inFlightRefund: 50_000L,
            depositPaid: 400_000L);

        using var admin = f.Admin();
        var preview = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/procurement-cases/{s.PoNo}/reconciliation-preview"));
        Assert.True(preview.GetProperty("canApproveRefunds").GetBoolean());
        Assert.Equal(50_000L, preview.GetProperty("totalInFlightC").GetInt64());
        Assert.Equal(5_350_000L, preview.GetProperty("totalCanCreateMore").GetInt64());
    }

    [Fact]
    public async Task TC31_TC32_Blockers_PreventClose_WhenOpenReceiptOrMissingPayout()
    {
        var withOpenGr = await SeedReconciliationScenarioAsync(includeOpenReceipt: true);
        var missingPayout = await SeedReconciliationScenarioAsync(includeCustomerPayout: false);
        using var admin = f.Admin();

        var p1 = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/procurement-cases/{withOpenGr.PoNo}/reconciliation-preview"));
        Assert.False(p1.GetProperty("canApproveRefunds").GetBoolean());

        var blocked1 = await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{withOpenGr.PoNo}/reconcile", new
        {
            action = "ApproveRefunds",
            version = 0,
            reason = "Cố gắng đóng khi có phiếu mở",
        });
        Assert.Equal("sourcing.reconciliation_required", await Br15Fixture.ErrorCode(blocked1));

        var p2 = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/procurement-cases/{missingPayout.PoNo}/reconciliation-preview"));
        Assert.False(p2.GetProperty("canApproveRefunds").GetBoolean());
    }

    [Fact]
    public async Task TC33_TC34_ReconcileIdempotent_AndObligationsWaitForBankConfirmation()
    {
        var s = await SeedReconciliationScenarioAsync(
            contributionPaid: 5_050_000L,
            refundedSucceededOdd: 50_000L,
            depositPaid: 400_000L);
        using var admin = f.Admin();

        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{s.PoNo}/reconcile", new
        {
            action = "ApproveRefunds",
            version = 0,
            reason = "Duyệt lần 1",
            idempotencyKey = "recon-tc33-key",
        }));
        var second = await Br15Fixture.PostJson(admin, $"/api/admin/procurement-cases/{s.PoNo}/reconcile", new
        {
            action = "ApproveRefunds",
            version = 0,
            reason = "Duyệt lần 1",
            idempotencyKey = "recon-tc33-key",
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        await using var db = f.OpenDb();
        var obligations = await db.ProcurementRefundObligations.AsNoTracking().Where(o => o.BatchId == s.BatchId).ToListAsync();
        Assert.Equal(2, obligations.Count);
        Assert.Equal(5_400_000L, obligations.Sum(o => o.Amount));

        var instIds = obligations.Select(o => o.InstructionId).ToArray();
        var insts = await db.PaymentInstructions.AsNoTracking().Where(i => instIds.Contains(i.PaymentRecordId)).ToListAsync();
        Assert.All(insts, i => Assert.NotEqual("Succeeded", i.Status));
    }
}
