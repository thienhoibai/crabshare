using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>V117 — nền tảng trả tiền cua thẳng cho nhà cung cấp trong 24 giờ sau khi QC nhận xong cua.</summary>
public sealed partial class Wf04DisbursementM1M2Tests
{
    private static object Bank(string accountNo, string holder) => new { bankCode = "VCB", accountNo, accountHolderName = holder };

    private string NextAccountNo() => $"97{f.Next():D8}";

    private async Task<string> PartyNameAsync(long partyId)
    {
        await using var db = f.OpenDb();
        return await db.Parties.Where(p => p.PartyId == partyId).Select(p => p.LegalName).SingleAsync();
    }

    /// <summary>Hộ nuôi khai tài khoản đứng tên nhà cung cấp rồi Admin xác minh.</summary>
    private async Task DeclareAndVerifyAsync(Br15Fixture.Farmer farmer, string code, long supplierId)
    {
        using var client = farmer.Client(f);
        var declared = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/supplier-account", Bank(NextAccountNo(), await PartyNameAsync(supplierId))));
        using var admin = f.Admin();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/parties/{supplierId}/payout-account/verify",
            new { payoutAccountId = declared.GetProperty("proposed").GetProperty("payoutAccountId").GetInt64() }));
    }

    /// <summary>Lô 10 con trả thẳng: tiền cua 1.000.000 đ, thức ăn và điện nước 1.000.000 đ.</summary>
    private async Task<BatchCtx> OpenDirectBatchAsync(int planned = 10, Func<Br15Fixture.Farmer, string, long, Task>? beforeSubmit = null)
    {
        await f.SeedPayAsync(direct: true);
        try { return await OpenV2BatchAsync(planned: planned, funded: planned, slots: planned + 5, holdingDays: 20, feedVnd: 400_000L, utilitiesVnd: 600_000L, beforeSubmit: beforeSubmit ?? DeclareAndVerifyAsync); }
        finally { await f.SeedPayAsync(direct: false); }
    }

    private async Task<JsonElement> SupplierPayoutAsync(BatchCtx ctx)
    {
        using var client = ctx.Farmer.Client(f);
        return await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payout"));
    }

    private static MultipartFormDataContent PaymentReport(long amountVnd, DateTimeOffset paidAt)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(amountVnd.ToString()), "amountVnd" }, { new StringContent(paidAt.ToString("O")), "paidAt" },
            { new StringContent("BankTransfer"), "paymentMethod" }, { new StringContent("false"), "isOperatorAdvance" },
        };
        var proof = new ByteArrayContent(UniqueJpeg());
        proof.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
        form.Add(proof, "proof", "slip.jpg");
        return form;
    }

    private async Task PaidOutAsync(long instructionId)
    {
        await using var db = f.OpenDb();
        Assert.Equal("Succeeded", await db.PaymentInstructions.Where(i => i.PaymentRecordId == instructionId).Select(i => i.Status).SingleAsync());
    }

    [Fact]
    public async Task DP01_SupplierAccountIsDeclaredByTheFarmerAndVerifiedByAdminBeforeTheBatchIsApproved()
    {
        ResetClock();
        await OpenDirectBatchAsync(beforeSubmit: async (farmer, code, supplierId) =>
        {
            using var client = farmer.Client(f);
            using var admin = f.Admin();
            var url = $"/api/batches/{code}/supplier-account";
            var review = $"/api/admin/parties/{supplierId}/payout-account";
            var name = await PartyNameAsync(supplierId);
            await using (var db = f.OpenDb())
            {
                var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchCode == code);
                Assert.Equal("DirectToSupplier", batch.SeedPayoutMode);
                Assert.Equal((byte)1, (byte)batch.SupplierCreditDays!);
            }

            // Chưa khai tài khoản thì chưa gửi duyệt được.
            Assert.Equal("batch.supplier_account_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { supplierTermsConfirmed = true })));

            // Người ngoài hộ nuôi không khai hộ được.
            var other = await f.CreateFarmerAsync(slots: 5);
            using var stranger = other.Client(f);
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PutAsJsonAsync(url, Bank(NextAccountNo(), name))).StatusCode);

            // Khai với tên người khác: hộ nuôi chỉ thấy bốn số cuối, Admin thấy đủ số và phải ghi căn cứ mới xác minh được.
            var no = NextAccountNo();
            var declared = (await Br15Fixture.Body(await client.PutAsJsonAsync(url, Bank(no, "Nguyen Thi Khac Ten")))).GetProperty("proposed");
            Assert.Equal("Pending", declared.GetProperty("state").GetString());
            Assert.False(declared.GetProperty("nameMatches").GetBoolean());
            Assert.Equal("••••" + no[^4..], declared.GetProperty("accountNo").GetString());
            var id = declared.GetProperty("payoutAccountId").GetInt64();
            Assert.Equal(no, (await Br15Fixture.Body(await admin.GetAsync(review))).GetProperty("proposed").GetProperty("accountNo").GetString());
            Assert.Equal("supplier_account.note_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, $"{review}/verify", new { payoutAccountId = id })));

            // Từ chối phải có lý do, hộ nuôi thấy lý do và phải khai lại mới gửi duyệt được.
            Assert.Equal("supplier_account.reason_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, $"{review}/reject", new { payoutAccountId = id })));
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"{review}/reject", new { payoutAccountId = id, note = "Tài khoản không phải của vựa" }));
            var rejected = (await Br15Fixture.Body(await client.GetAsync(url))).GetProperty("proposed");
            Assert.Equal("Rejected", rejected.GetProperty("state").GetString());
            Assert.Equal("Tài khoản không phải của vựa", rejected.GetProperty("reviewNote").GetString());
            Assert.Equal("batch.supplier_account_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { supplierTermsConfirmed = true })));

            // Khai lại đúng tên. Admin đang mở số cũ thì không xác minh nhầm được.
            var second = (await Br15Fixture.Body(await client.PutAsJsonAsync(url, Bank(NextAccountNo(), name)))).GetProperty("proposed");
            Assert.True(second.GetProperty("nameMatches").GetBoolean());
            Assert.Equal("supplier_account.changed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, $"{review}/verify", new { payoutAccountId = id, note = "ok" })));

            // Đã gửi duyệt nhưng tài khoản chưa xác minh thì Admin chưa duyệt Lô được.
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new { supplierTermsConfirmed = true }));
            var now = f.Clock.GetUtcNow();
            Assert.Equal("batch.supplier_account_unverified", await Br15Fixture.ErrorCode(
                await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new { fundingOpenAt = now, fundingDeadline = now.AddDays(5) })));
            var verified = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"{review}/verify", new { payoutAccountId = second.GetProperty("payoutAccountId").GetInt64() }));
            Assert.Equal("Verified", verified.GetProperty("verified").GetProperty("state").GetString());
            Assert.Equal(JsonValueKind.Null, verified.GetProperty("proposed").ValueKind);

            // Đổi sang tài khoản khác: số cũ vẫn dùng cho tới khi Admin xác minh số mới. Người khác không nhận trùng số đang dùng.
            var swap = await Br15Fixture.Body(await client.PutAsJsonAsync(url, Bank(NextAccountNo(), name)));
            Assert.Equal("Verified", swap.GetProperty("verified").GetProperty("state").GetString());
            Assert.Equal("Pending", swap.GetProperty("proposed").GetProperty("state").GetString());

            await using (var db = f.OpenDb())
                await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Draft"));
            await using (var db = f.OpenDb())
                await db.StandardCostVersions.Where(v => v.Batch.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, "Draft"));
        });
    }

    [Fact]
    public async Task DP02_CrabMoneyGoesToTheSupplier_FarmerGetsOnlyOperatingMoney_AndTheSettlementNeedsNoRefund()
    {
        ResetClock();
        var ctx = await OpenDirectBatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        Assert.Equal("WaitingIntake", (await SupplierPayoutAsync(ctx)).GetProperty("status").GetString());
        await StockOnSiteAsync(ctx, 10, weightG: 380m); // 3,8 kg x 250.000 = 950.000 đ, ngân sách 1.000.000 đ

        var ready = await SupplierPayoutAsync(ctx);
        Assert.Equal("Ready", ready.GetProperty("status").GetString());
        Assert.Equal(950_000L, ready.GetProperty("amountVnd").GetInt64());
        Assert.Equal(50_000L, ready.GetProperty("underBudgetVnd").GetInt64());
        Assert.Equal(ready.GetProperty("intakeFinalizedAt").GetDateTimeOffset().AddHours(24), ready.GetProperty("dueAt").GetDateTimeOffset());
        Assert.StartsWith("••••", ready.GetProperty("accountNo").GetString());
        var poNo = ready.GetProperty("poNo").GetString()!;

        // Hộ nuôi không phải trả và cũng không báo trả khoản nền tảng sẽ chuyển.
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.False(payables.GetProperty("canReportPayment").GetBoolean());
        Assert.Contains("thẳng cho nhà cung cấp", payables.GetProperty("blockedReason").GetString());
        using (var report = PaymentReport(100_000L, f.Clock.GetUtcNow()))
            Assert.Equal("payable.platform_pays_supplier", await Br15Fixture.ErrorCode(await client.PostAsync($"/api/batches/{ctx.Code}/supplier-payment-reports", report)));

        // Tổng tiền chờ duyệt cho hộ nuôi ở đầu trang Duyệt giải ngân không gồm tiền cua trả vựa.
        async Task<long> WaitingAsync() => (await Br15Fixture.Body(await admin.GetAsync("/api/admin/tranches"))).GetProperty("summary").GetProperty("requestedAmount").GetInt64();
        async Task SetM1Async(string status)
        {
            await using var db = f.OpenDb();
            await db.DisbursementTranches.Where(t => t.BatchId == ctx.BatchId && t.TrancheNo == 1).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, status));
        }
        var waitingBefore = await WaitingAsync();
        await SetM1Async("Requested");
        Assert.Equal(500_000L, await WaitingAsync() - waitingBefore);
        await SetM1Async("Planned");

        // Hộ nuôi chỉ nhận nửa tiền thức ăn, điện nước ở đợt 1; tiền cua chưa trả vựa thì đợt 2 chờ.
        var (_, operatorInstruction) = await ReleaseM1Async(ctx);
        await using (var db = f.OpenDb())
            Assert.Equal(500_000m, await db.PaymentInstructions.Where(i => i.PaymentRecordId == operatorInstruction).Select(i => i.Amount).SingleAsync());
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{operatorInstruction}/send", null));
        await PaidOutAsync(operatorInstruction);
        Assert.Equal("tranche.supplier_unpaid", (await TrancheAsync(ctx, 2)).GetProperty("blockerCode").GetString());

        // Chưa trả vựa thì chưa quyết toán được, kể cả khi mọi thứ khác đã xong.
        await FinishSaleAsync(ctx);
        Assert.Equal("settlement.supplier_unpaid", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{ctx.Code}/settlements", new { taxWithholdingPct = 0m })));

        // Chỉ Admin duyệt chi; bấm hai lần cũng chỉ một lệnh.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/admin/supplier-payouts/{poNo}/pay", null)).StatusCode);
        var queue = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/supplier-payouts?q={ctx.Code}"));
        Assert.Equal(poNo, Assert.Single(queue.GetProperty("items").EnumerateArray()).GetProperty("poNo").GetString());
        // Gõ nhiều từ: mã Lô và tên nhà cung cấp nằm ở hai cột khác nhau vẫn ra; thừa một từ không khớp thì không ra.
        var words = Uri.EscapeDataString($"{ctx.Code} {ready.GetProperty("supplierName").GetString()}");
        Assert.Single((await Br15Fixture.Body(await admin.GetAsync($"/api/admin/supplier-payouts?q={words}"))).GetProperty("items").EnumerateArray());
        Assert.Empty((await Br15Fixture.Body(await admin.GetAsync($"/api/admin/supplier-payouts?q={words}%20khongcovuanay"))).GetProperty("items").EnumerateArray());
        var paid = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/supplier-payouts/{poNo}/pay", null));
        Assert.Equal("Paid", paid.GetProperty("status").GetString());
        Assert.Equal(950_000L, paid.GetProperty("amountVnd").GetInt64());
        Assert.Equal("supplier_payout.already_sent", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/supplier-payouts/{poNo}/pay", null)));
        Assert.Empty((await Br15Fixture.Body(await admin.GetAsync($"/api/admin/supplier-payouts?q={ctx.Code}"))).GetProperty("items").EnumerateArray());
        Assert.Single((await Br15Fixture.Body(await admin.GetAsync($"/api/admin/supplier-payouts?q={ctx.Code}&status=Paid"))).GetProperty("items").EnumerateArray());

        // Công nợ tự khép bằng chính lệnh chi, không cần ai nộp chứng từ.
        payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal(0L, payables.GetProperty("totalRemainingVnd").GetInt64());
        Assert.Equal(950_000L, payables.GetProperty("totalVerifiedPaidVnd").GetInt64());
        await using (var db = f.OpenDb())
        {
            var payment = await db.SupplierPayments.SingleAsync(p => p.BatchId == ctx.BatchId);
            Assert.Equal((f.AdminId, "Verified", $"CHI{paid.GetProperty("instructionId").GetInt64():D8}"), (payment.SubmittedBy, payment.ReviewStatus, payment.PaymentReference));
        }

        // Tiền cua không dùng hết vẫn nằm trong tài khoản Lô nên hộ nuôi không phải hoàn, và được tính vào phần chia chung.
        var settlement = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{ctx.Code}/settlements", new { taxWithholdingPct = 0m }));
        var breakdown = settlement.GetProperty("breakdown");
        Assert.Equal(50_000L, breakdown.GetProperty("seedSavingsVnd").GetInt64());
        Assert.Equal(0L, breakdown.GetProperty("seedRecoveryRequiredVnd").GetInt64());
        Assert.Equal(1_950_000L, settlement.GetProperty("lockedStandardCost").GetInt64());
    }

    [Fact]
    public async Task DP03_PlatformPaysUpToTheCrabBudget_FarmerPaysTheRest()
    {
        ResetClock();
        var ctx = await OpenDirectBatchAsync();
        using var client = ctx.Farmer.Client(f);
        using var admin = f.Admin();
        await StockOnSiteAsync(ctx, 10, weightG: 440m); // 4,4 kg x 250.000 = 1.100.000 đ, vượt ngân sách 100.000 đ

        var ready = await SupplierPayoutAsync(ctx);
        Assert.Equal((1_000_000L, 100_000L), (ready.GetProperty("amountVnd").GetInt64(), ready.GetProperty("operatorOverageVnd").GetInt64()));
        var url = $"/api/batches/{ctx.Code}/supplier-payment-reports";
        using (var tooMuch = PaymentReport(100_001L, f.Clock.GetUtcNow()))
            Assert.Equal("payable.platform_pays_supplier", await Br15Fixture.ErrorCode(await client.PostAsync(url, tooMuch)));
        long reportId;
        using (var overage = PaymentReport(100_000L, f.Clock.GetUtcNow()))
            reportId = (await Br15Fixture.Body(await client.PostAsync(url, overage))).GetProperty("reportId").GetInt64();

        // Chứng từ của hộ nuôi chưa xét xong thì số phải trả còn đổi, nên chờ.
        var pay = $"/api/admin/supplier-payouts/{ready.GetProperty("poNo").GetString()}/pay";
        Assert.Equal("Blocked", (await SupplierPayoutAsync(ctx)).GetProperty("status").GetString());
        Assert.Equal("supplier_payout.not_ready", await Br15Fixture.ErrorCode(await admin.PostAsync(pay, null)));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/supplier-payment-reports/{reportId}/review", new { decision = "Verify" }));
        Assert.Equal(1_000_000L, (await Br15Fixture.Body(await admin.PostAsync(pay, null))).GetProperty("amountVnd").GetInt64());
        var payables = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{ctx.Code}/supplier-payables"));
        Assert.Equal((0L, 0L), (payables.GetProperty("totalRemainingVnd").GetInt64(), payables.GetProperty("totalOverpaidVnd").GetInt64()));
    }

    [Fact]
    public async Task DP04_SupplierIsPaidOnlyAfterTheWholeIntakeAndStillPaidWhenTheFarmStopsLater()
    {
        ResetClock();
        var ctx = await OpenDirectBatchAsync();
        using var admin = f.Admin();
        await StockOnSiteAsync(ctx, 10, completeReceipt: false);
        await using (var db = f.OpenDb())
        {
            // Chưa nhận đủ cua của cả Lô thì chưa trả, dù đã có phiếu nhận một phần.
            var po = await db.ProcurementOrders.SingleAsync(p => p.BatchId == ctx.BatchId);
            if (po.DueDateStatus == "Locked")
            {
                po.DueDateStatus = "Provisional";
                await db.SaveChangesAsync();
                Assert.Equal("supplier_payout.not_ready", await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/supplier-payouts/{po.PoNo}/pay", null)));
                po.DueDateStatus = "Locked";
            }
            // Lô dừng nuôi sau khi đã nhận hàng.
            var b = await db.Batches.SingleAsync(x => x.BatchId == ctx.BatchId);
            b.Status = "Liquidating";
            b.LiquidationStartedAt = f.Clock.GetUtcNow();
            await db.SaveChangesAsync();
        }
        var ready = await SupplierPayoutAsync(ctx);
        Assert.Equal("Ready", ready.GetProperty("status").GetString());
        Assert.Equal("Paid", (await Br15Fixture.Body(await admin.PostAsync($"/api/admin/supplier-payouts/{ready.GetProperty("poNo").GetString()}/pay", null))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task DP05_AdminIsRemindedWhenThePaymentIsDueAndWhenItIsLate_FarmerHearsWhenItIsPaid()
    {
        ResetClock();
        var ctx = await OpenDirectBatchAsync();
        using var admin = f.Admin();
        await StockOnSiteAsync(ctx, 10);
        async Task<List<string>> TitlesAsync(long userId)
        {
            await using (var scope = f.Factory.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<WorkflowNotices>().SweepAsync(TimeSpan.FromHours(1), CancellationToken.None);
            await using var db = f.OpenDb();
            return await db.UserNotifications.Where(n => n.UserId == userId && n.Title!.Contains(ctx.Code) && n.Title.Contains("nhà cung cấp")).Select(n => n.Title!).ToListAsync();
        }

        Assert.Equal([$"Cần trả tiền cua cho nhà cung cấp, Lô {ctx.Code}"], await TitlesAsync(f.AdminId));
        Assert.Single(await TitlesAsync(f.AdminId));
        f.Clock.Advance(TimeSpan.FromHours(25));
        Assert.Contains($"Quá hạn trả tiền cua cho nhà cung cấp, Lô {ctx.Code}", await TitlesAsync(f.AdminId));
        var late = await SupplierPayoutAsync(ctx);
        Assert.True(late.GetProperty("isLate").GetBoolean());
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/supplier-payouts/{late.GetProperty("poNo").GetString()}/pay", null));
        Assert.Contains($"Đã trả tiền cua cho nhà cung cấp, Lô {ctx.Code}", await TitlesAsync(ctx.Farmer.UserId));
    }

    [Fact]
    public async Task DP06_ContractTellsTheInvestorThatCrabMoneyGoesStraightToTheSupplier()
    {
        ResetClock(day: 24);
        await OpenDirectBatchAsync(beforeSubmit: async (farmer, code, supplierId) =>
        {
            using var client = farmer.Client(f);
            var text = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/contract-preview/content"))).GetRawText();
            text = System.Text.RegularExpressions.Regex.Unescape(text);
            Assert.Contains("Tiền cua, chuyển thẳng cho nhà cung cấp cua", text);
            Assert.Contains("Trong 24 giờ sau khi nhận xong cua", text);
            Assert.Contains("áp dụng thay khoản 3 Điều 8 cho phần tiền cua", text);
            await DeclareAndVerifyAsync(farmer, code, supplierId);
        });
    }

    private async Task<JsonElement> TrancheAsync(BatchCtx ctx, int no)
    {
        using var client = ctx.Farmer.Client(f);
        return (await Br15Fixture.Body(await client.GetAsync("/api/operator/tranches"))).EnumerateArray()
            .Single(t => t.GetProperty("batchCode").GetString() == ctx.Code && t.GetProperty("trancheNo").GetInt32() == no);
    }

    /// <summary>Đưa Lô tới bước chờ quyết toán: đợt 2 đã trả, cua đã bán hết 3.000.000 đ.</summary>
    private async Task FinishSaleAsync(BatchCtx ctx)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var accountId = await db.BatchAccounts.Where(a => a.BatchId == ctx.BatchId).Select(a => a.BatchRecordId).SingleAsync();
        var second = await db.DisbursementTranches.SingleAsync(t => t.BatchId == ctx.BatchId && t.TrancheNo == 2);
        second.Status = "Released";
        second.ReleasedAt = now;
        db.PaymentInstructions.Add(new PaymentInstruction
        {
            BatchAccountId = accountId, InstructionType = "Disbursement", Amount = second.PlannedAmount, TrancheId = second.PaymentRecordId, Status = "Succeeded",
            PayoutAccountId = await db.PayoutAccounts.Where(p => p.OwnerOperatorId == ctx.Farmer.OperatorId && p.Status == "Active").Select(p => p.UserRecordId).FirstAsync(),
            SentAt = now, CompletedAt = now, CreatedAt = now, UpdatedAt = now,
        });
        var batch = await db.Batches.SingleAsync(b => b.BatchId == ctx.BatchId);
        batch.Status = "AwaitingSettlement";
        batch.PlatformFeeRatePct = 5m;
        batch.AwaitingSettlementAt = now;
        await db.CrabUnits.Where(c => c.BatchId == ctx.BatchId).ExecuteUpdateAsync(s => s.SetProperty(c => c.InventoryStatus, "Sold"));
        var order = new SalesOrder
        {
            OrderNo = $"DHDP{f.Next()}", BatchId = ctx.BatchId, CustomerId = await f.CreateUserAsync("Khách DP", Roles.Customer), OrderType = "InvoicedSale", SaleReason = "Surplus",
            BuyerPartyId = ctx.SupplierId, Status = "Completed", TotalAmount = 3_000_000m, RecipientName = "Khách", RecipientPhone = "0900000000", ShippingAddress = "Cà Mau",
            PlacedAt = now, PaidAt = now, CompletedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync();
        db.RevenueLines.Add(new RevenueLine { BatchId = ctx.BatchId, OrderId = order.OrderId, SourceType = "InvoicedSale", Amount = 3_000_000m, RecognizedAt = now });
        await db.SaveChangesAsync();
    }
}
