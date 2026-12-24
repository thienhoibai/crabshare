using System.Net;
using System.Text.Json;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Các hàng đợi của quản trị: phân trang, tìm bằng <c>q</c>, lọc, và số tổng tính trên cả hàng đợi chứ không theo trang đang xem.</summary>
[Trait("Category", "Database")]
public sealed class AdminListTests(ListFixture f) : IClassFixture<ListFixture>
{
    private static int Int(JsonElement e, string name) => e.GetProperty(name).GetInt32();
    private static long Long(JsonElement e, string name) => e.GetProperty(name).GetInt64();

    // ---------- Khiếu nại ----------

    [Fact]
    public async Task Claims_are_grouped_by_who_must_act_and_counted_over_the_whole_queue()
    {
        using var admin = f.Admin();
        var before = await ListFixture.GetAsync(admin, "/api/admin/claims?pageSize=1");
        var now = DateTimeOffset.UtcNow;
        var escalated = await f.ClaimAsync("Escalated", now.AddDays(1));
        var overdue = await f.ClaimAsync("Open", now.AddHours(-1));
        var running = await f.ClaimAsync("Open", now.AddDays(1));
        var closed = await f.ClaimAsync("Accepted", now.AddDays(-1));

        var waiting = await ListFixture.GetAsync(admin, "/api/admin/claims?group=Waiting&pageSize=100");
        var numbers = ListFixture.Values(waiting, "claimNo");
        Assert.Contains(escalated.ClaimNo, numbers);
        Assert.Contains(overdue.ClaimNo, numbers);
        Assert.DoesNotContain(running.ClaimNo, numbers);
        Assert.DoesNotContain(closed.ClaimNo, numbers);
        Assert.Contains(running.ClaimNo, ListFixture.Values(await ListFixture.GetAsync(admin, "/api/admin/claims?group=Running&pageSize=100"), "claimNo"));
        Assert.Contains(closed.ClaimNo, ListFixture.Values(await ListFixture.GetAsync(admin, "/api/admin/claims?group=Closed&pageSize=100"), "claimNo"));

        // Hai con số tính trên cả hàng đợi, dù trang chỉ có một dòng và đang lọc nhóm khác.
        var small = await ListFixture.GetAsync(admin, "/api/admin/claims?group=Closed&pageSize=1");
        Assert.Equal(Int(before, "waiting") + 2, Int(small, "waiting"));
        Assert.Equal(Int(before, "running") + 1, Int(small, "running"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/claims?group=Unknown")).StatusCode);
    }

    [Fact]
    public async Task Claims_are_found_by_claim_order_shipment_and_batch_code()
    {
        using var admin = f.Admin();
        var claim = await f.ClaimAsync("Open", DateTimeOffset.UtcNow.AddDays(1));
        await f.ClaimAsync("Open", DateTimeOffset.UtcNow.AddDays(1));
        await using var db = f.OpenDb();
        var order = await db.SalesOrders.Include(o => o.Batch).SingleAsync(o => o.OrderId == claim.OrderId);
        var shipmentNo = await db.Shipments.Where(s => s.DeliveryRecordId == claim.ShipmentId).Select(s => s.ShipmentNo).SingleAsync();
        foreach (var term in new[] { claim.ClaimNo, $"  {order.OrderNo.ToLowerInvariant()} ", shipmentNo, order.Batch.BatchCode })
        {
            var page = await ListFixture.GetAsync(admin, $"/api/admin/claims?q={Uri.EscapeDataString(term)}");
            Assert.Equal([claim.ClaimNo], ListFixture.Values(page, "claimNo"));
            Assert.Equal(1, Int(page, "total"));
        }
        // Ký tự đại diện của LIKE là chữ thường, không phải "tìm tất cả".
        Assert.Equal(0, Int(await ListFixture.GetAsync(admin, "/api/admin/claims?q=%25"), "total"));
    }

    [Fact]
    public async Task Rows_created_at_the_same_moment_are_neither_repeated_nor_lost_between_pages()
    {
        using var admin = f.Admin();
        var farmer = await f.CreateFarmerAsync(1);
        var at = DateTimeOffset.UtcNow.AddDays(-3);
        var expected = new List<string>();
        for (var i = 0; i < 5; i++) expected.Add((await f.ClaimAsync("Rejected", at, at, farmer.OperatorId)).ClaimNo);
        await using var db = f.OpenDb();
        var name = await db.Operators.Where(o => o.OperatorId == farmer.OperatorId).Select(o => o.LegalName).SingleAsync();

        var seen = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await ListFixture.GetAsync(admin, $"/api/admin/claims?q={Uri.EscapeDataString(name)}&pageSize=2&page={page}");
            Assert.Equal(5, Int(result, "total"));
            seen.AddRange(ListFixture.Values(result, "claimNo"));
        }
        Assert.Equal(expected.AsEnumerable().Reverse(), seen);
    }

    // ---------- Lệnh chi, tiền chưa khớp ----------

    [Fact]
    public async Task Payment_instructions_are_searched_and_keep_queue_totals()
    {
        using var admin = f.Admin();
        var before = (await ListFixture.GetAsync(admin, "/api/admin/payment-instructions?pageSize=1")).GetProperty("summary");
        var farmer = await f.CreateFarmerAsync(1);
        var batch = await f.BatchAsync(farmer.OperatorId, "Selling");
        var name = f.Token("Khách ");
        var order = await f.OrderAsync(batch.BatchId, f.AdminId, "Cancelled", edit: o => o.RecipientName = name);
        PaymentInstruction New(string status, long amount, string? note = null) => new()
        {
            BatchAccountId = batch.BatchAccount!.BatchRecordId, InstructionType = "Refund", Amount = amount, OrderId = order.OrderId, Status = status, BeneficiaryNote = note,
        };
        var note = f.Token("GC");
        var created = New("Created", 700_000, note);
        await f.SaveAsync(created, New("Created", 300_000), New("Failed", 50_000), New("Succeeded", 90_000));

        var byName = await ListFixture.GetAsync(admin, $"/api/admin/payment-instructions?q={Uri.EscapeDataString(name)}&pageSize=3");
        Assert.Equal(4, Int(byName, "total"));
        Assert.Equal(3, byName.GetProperty("items").GetArrayLength());
        foreach (var term in new[] { note, created.PaymentRecordId.ToString() })
            Assert.Contains(created.PaymentRecordId.ToString(),
                ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/payment-instructions?batchCode={batch.BatchCode}&q={term}"), "instructionId"));
        Assert.Equal(4, Int(await ListFixture.GetAsync(admin, $"/api/admin/payment-instructions?q={batch.BatchCode}"), "total"));

        var after = (await ListFixture.GetAsync(admin, "/api/admin/payment-instructions?status=Succeeded&pageSize=1")).GetProperty("summary");
        Assert.Equal(Int(before, "waitingCount") + 2, Int(after, "waitingCount"));
        Assert.Equal(Long(before, "waitingAmount") + 1_000_000, Long(after, "waitingAmount"));
        Assert.Equal(Int(before, "failedCount") + 1, Int(after, "failedCount"));
    }

    /// <summary>Trang quyết toán hiện "x/y lệnh thành công": số đếm phải là của mọi lệnh bảng đó lập, không phải của trang đang xem.</summary>
    [Fact]
    public async Task Payment_instructions_of_a_settlement_are_counted_across_pages()
    {
        using var admin = f.Admin();
        var batch = await f.BatchAsync((await f.CreateFarmerAsync(1)).OperatorId, "Settling");
        var approvedAt = DateTimeOffset.UtcNow.AddHours(-1);
        var settlement = new Settlement { BatchId = batch.BatchId, Status = "Approved", ApprovedAt = approvedAt, CreatedAt = approvedAt, UpdatedAt = approvedAt };
        await f.SaveAsync(settlement);
        PaymentInstruction New(string type, string status, DateTimeOffset? createdAt = null) => new()
        {
            BatchAccountId = batch.BatchAccount!.BatchRecordId, InstructionType = type, Amount = 100_000, Status = status, CreatedAt = createdAt ?? approvedAt,
        };
        await f.SaveAsync(New("Payout", "Succeeded"), New("Payout", "Sent"), New("PlatformFee", "Sent"),
            New("Refund", "Succeeded"), New("Payout", "Succeeded", approvedAt.AddDays(-20)));

        var url = $"/api/admin/payment-instructions?settlementId={settlement.SettlementRecordId}";
        var page = await ListFixture.GetAsync(admin, url + "&pageSize=1");
        Assert.Equal(3, Int(page, "total"));
        Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(["Sent:2", "Succeeded:1"], page.GetProperty("statuses").EnumerateArray().Select(s => $"{s.GetProperty("status")}:{s.GetProperty("count")}").Order());
        // Lọc thêm theo trạng thái thì chỉ các dòng thay đổi, số đếm theo trạng thái vẫn đủ.
        var sent = await ListFixture.GetAsync(admin, url + "&status=Succeeded");
        Assert.Equal(1, Int(sent, "total"));
        Assert.Equal(2, sent.GetProperty("statuses").GetArrayLength());
    }

    [Fact]
    public async Task Unmatched_transactions_are_paged_and_searched()
    {
        using var admin = f.Admin();
        var batch = await f.BatchAsync((await f.CreateFarmerAsync(1)).OperatorId, "Selling");
        ProviderTransaction New(string txn, string? content, string status = "Unmatched") => new()
        {
            ProviderTxnId = txn, BatchAccountId = batch.BatchAccount!.BatchRecordId, Direction = "In", Amount = 1_234_000, ReferenceCode = content,
            MatchStatus = status, OccurredAt = DateTimeOffset.UtcNow,
        };
        var txn = f.Token("GD");
        var content = f.Token("ND");
        await f.SaveAsync(New(txn, null), New(f.Token("GD"), content), New(f.Token("GD"), "khớp rồi", "Matched"));

        var all = await ListFixture.GetAsync(admin, $"/api/admin/payments/unmatched?q={batch.BatchCode}&pageSize=1");
        Assert.Equal(2, Int(all, "total"));
        Assert.Single(all.GetProperty("items").EnumerateArray());
        Assert.Equal([txn], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/payments/unmatched?q={txn}"), "providerTxnId"));
        Assert.Equal([content], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/payments/unmatched?q={content}"), "content"));
    }

    // ---------- Giải ngân, quyết toán, vốn ----------

    [Fact]
    public async Task Disbursement_queue_pages_tranches_not_batches()
    {
        using var admin = f.Admin();
        var before = (await ListFixture.GetAsync(admin, "/api/admin/tranches?pageSize=1")).GetProperty("summary");
        var farmer = await f.CreateFarmerAsync(1);
        DisbursementTranche New(byte no, string status, decimal amount) => new()
            { TrancheNo = no, PlannedAmount = amount, Status = status, UnlockCondition = "Đã nhận cua", MilestoneKind = "Setup", RequestedAt = DateTimeOffset.UtcNow };
        var first = await f.BatchAsync(farmer.OperatorId, "InProduction", edit: b =>
        {
            b.DisbursementTranches.Add(New(1, "Requested", 4_000_000));
            b.DisbursementTranches.Add(New(2, "NeedsExplanation", 1_000_000));
            b.DisbursementTranches.Add(New(3, "Planned", 9_000_000));
        });
        var second = await f.BatchAsync(farmer.OperatorId, "InProduction", edit: b => b.DisbursementTranches.Add(New(1, "Requested", 2_000_000)));
        await using var db = f.OpenDb();
        var farm = Uri.EscapeDataString(await db.Operators.Where(o => o.OperatorId == farmer.OperatorId).Select(o => o.LegalName).SingleAsync());

        // Mặc định là các đợt chờ xử lý; đợt chưa tới mốc không tính.
        var seen = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await ListFixture.GetAsync(admin, $"/api/admin/tranches?q={farm}&pageSize=1&page={page}");
            Assert.Equal(3, Int(result, "total"));
            var item = Assert.Single(result.GetProperty("items").EnumerateArray());
            seen.Add($"{item.GetProperty("batchCode").GetString()}/{item.GetProperty("trancheNo").GetInt32()}");
        }
        Assert.Equal(new[] { $"{first.BatchCode}/1", $"{first.BatchCode}/2", $"{second.BatchCode}/1" }.Order(), seen.Order());
        Assert.Equal(["3"], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/tranches?status=Planned&q={first.BatchCode}"), "trancheNo"));

        var after = (await ListFixture.GetAsync(admin, "/api/admin/tranches?status=Released&pageSize=1")).GetProperty("summary");
        Assert.Equal(Int(before, "requestedCount") + 2, Int(after, "requestedCount"));
        Assert.Equal(Long(before, "requestedAmount") + 6_000_000, Long(after, "requestedAmount"));
        Assert.Equal(Int(before, "explanationCount") + 1, Int(after, "explanationCount"));
    }

    [Fact]
    public async Task Settlements_are_grouped_and_searched()
    {
        using var admin = f.Admin();
        var before = await ListFixture.GetAsync(admin, "/api/admin/settlements?pageSize=1");
        var farmer = await f.CreateFarmerAsync(1);
        var settling = await f.BatchAsync(farmer.OperatorId, "Settling");
        var waiting = await f.BatchAsync(farmer.OperatorId, "AwaitingSettlement");
        var selling = await f.BatchAsync(farmer.OperatorId, "Selling");
        var closed = await f.BatchAsync(farmer.OperatorId, "Closed");
        await f.BatchAsync(farmer.OperatorId, "Funding");
        await using var db = f.OpenDb();
        var farm = Uri.EscapeDataString(await db.Operators.Where(o => o.OperatorId == farmer.OperatorId).Select(o => o.LegalName).SingleAsync());

        async Task<List<string>> Codes(string query) => ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/settlements?q={farm}{query}"), "batchCode");
        Assert.Equal([settling.BatchCode, waiting.BatchCode], await Codes("&group=Settling"));
        Assert.Equal([selling.BatchCode], await Codes("&group=Selling"));
        Assert.Equal([closed.BatchCode], await Codes("&group=Closed"));
        Assert.Equal([settling.BatchCode, waiting.BatchCode], await Codes("&pageSize=2"));
        Assert.Equal([closed.BatchCode], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/settlements?q={closed.BatchCode}"), "batchCode"));
        Assert.Equal(Int(before, "settling") + 2, Int(await ListFixture.GetAsync(admin, "/api/admin/settlements?group=Closed&pageSize=1"), "settling"));
    }

    [Fact]
    public async Task Funding_board_filters_by_stage_and_keeps_urgent_batches_first()
    {
        using var admin = f.Admin();
        var before = (await ListFixture.GetAsync(admin, "/api/admin/funding/batches?pageSize=1")).GetProperty("summary");
        var farmer = await f.CreateFarmerAsync(1);
        var now = DateTimeOffset.UtcNow;
        var open = await f.BatchAsync(farmer.OperatorId, "Funding");
        var overdue = await f.BatchAsync(farmer.OperatorId, "Funding", edit: b => b.FundingDeadline = now.AddHours(-2));
        var scheduled = await f.BatchAsync(farmer.OperatorId, "Funding", edit: b => b.FundingOpenAt = now.AddDays(1));
        var closed = await f.BatchAsync(farmer.OperatorId, "Funding", edit: b => b.CapitalClosedAt = now);
        var cancelled = await f.BatchAsync(farmer.OperatorId, "Cancelled");
        await f.SaveAsync(
            new Contribution { BatchId = open.BatchId, InvestorId = f.AdminId, Amount = 2_000_000, Status = "Confirmed", ReservedAt = now, ExpiresAt = now, CreatedAt = now, UpdatedAt = now },
            new Contribution { BatchId = cancelled.BatchId, InvestorId = f.AdminId, Amount = 9_000_000, Status = "Confirmed", ReservedAt = now, ExpiresAt = now, CreatedAt = now, UpdatedAt = now },
            new PaymentInstruction { BatchAccountId = cancelled.BatchAccount!.BatchRecordId, InstructionType = "Refund", Amount = 9_000_000, Status = "Created" });
        await using var db = f.OpenDb();
        var farm = Uri.EscapeDataString(await db.Operators.Where(o => o.OperatorId == farmer.OperatorId).Select(o => o.LegalName).SingleAsync());

        async Task<List<string>> Codes(string query) => ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/funding/batches?q={farm}{query}"), "batchCode");
        Assert.Equal([overdue.BatchCode, open.BatchCode, scheduled.BatchCode, closed.BatchCode, cancelled.BatchCode], await Codes(""));
        Assert.Equal([overdue.BatchCode, open.BatchCode], await Codes("&pageSize=2"));
        foreach (var (stage, code) in new[] { ("AwaitingClose", overdue.BatchCode), ("Open", open.BatchCode), ("Scheduled", scheduled.BatchCode), ("CapitalClosed", closed.BatchCode), ("Cancelled", cancelled.BatchCode) })
            Assert.Equal([code], await Codes($"&stage={stage}"));

        var after = (await ListFixture.GetAsync(admin, "/api/admin/funding/batches?stage=Cancelled&pageSize=1")).GetProperty("summary");
        Assert.Equal(Int(before, "openCount") + 1, Int(after, "openCount"));
        Assert.Equal(Int(before, "awaitingCloseCount") + 1, Int(after, "awaitingCloseCount"));
        // Vốn của Lô đã huỷ không tính vào vốn đã xác nhận.
        Assert.Equal(Long(before, "confirmedCapital") + 2_000_000, Long(after, "confirmedCapital"));
        Assert.Equal(Int(before, "refundOpenCount") + 1, Int(after, "refundOpenCount"));
    }

    // ---------- Mua nguồn ----------

    [Fact]
    public async Task Intake_exceptions_are_searched_and_all_means_every_status()
    {
        using var admin = f.Admin();
        var batch = await f.BatchAsync((await f.CreateFarmerAsync(1)).OperatorId, "InProduction");
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var receipt = new GoodsReceipt { ReceiptNo = f.Token("PN"), BatchId = batch.BatchId, Status = "Completed", CreatedAt = now };
        db.Add(receipt);
        await db.SaveChangesAsync();
        async Task<(IntakeException Row, string CrabCode)> NewAsync(string status)
        {
            var crab = new CrabUnit { CrabCode = f.Token("CU"), BatchId = batch.BatchId, InventoryStatus = "Dead", CreatedAt = now, UpdatedAt = now };
            db.Add(crab);
            await db.SaveChangesAsync();
            var row = new IntakeException { ExceptionNo = f.Token("NL"), ParentSupplyRecordId = receipt.SupplyRecordId, BatchId = batch.BatchId, CrabUnitId = crab.CrabUnitId, Reason = "Chết khi vận chuyển", ReviewStatus = status, SubmittedBy = f.AdminId, CreatedAt = now, UpdatedAt = now };
            db.Add(row);
            await db.SaveChangesAsync();
            return (row, crab.CrabCode);
        }
        var pending = await NewAsync("PendingReview");
        var approved = await NewAsync("Approved");

        async Task<List<string>> Numbers(string query) => ListFixture.Values(await ListFixture.GetAsync(admin, "/api/admin/intake-exceptions?" + query), "exceptionNo");
        Assert.Equal([pending.Row.ExceptionNo], await Numbers($"q={batch.BatchCode}"));
        Assert.Equal([approved.Row.ExceptionNo, pending.Row.ExceptionNo], await Numbers($"q={batch.BatchCode}&status=All"));
        Assert.Equal([approved.Row.ExceptionNo], await Numbers($"q={approved.CrabCode}&status=All"));
        Assert.Equal([approved.Row.ExceptionNo], await Numbers($"q={receipt.ReceiptNo}&status=All&pageSize=1"));
    }

    [Fact]
    public async Task Supplier_payment_queue_pages_reports_and_single_payments_as_one_list()
    {
        using var admin = f.Admin();
        var before = await ListFixture.GetAsync(admin, "/api/admin/supplier-payments?pageSize=1");
        var batch = await f.BatchAsync((await f.CreateFarmerAsync(1)).OperatorId, "InProduction");
        var supplier = await f.PartyIdOfUserAsync(await f.CreateUserAsync(f.Token("Vựa ")));
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var receipt = new GoodsReceipt { ReceiptNo = f.Token("PN"), BatchId = batch.BatchId, Status = "Completed", CreatedAt = now };
        db.Add(receipt);
        await db.SaveChangesAsync();
        var payable = new SupplierPayable { PayableNo = f.Token("CN"), ParentSupplyRecordId = receipt.SupplyRecordId, BatchId = batch.BatchId, SupplierPartyId = supplier, PrincipalAmountVnd = 10_000_000, CreatedAt = now, UpdatedAt = now };
        db.Add(payable);
        await db.SaveChangesAsync();
        SupplierPayment Single(DateTimeOffset at, string status, decimal amount, long? reportId = null) => new()
            { PaymentNo = f.Token("TT"), ParentSupplyRecordId = payable.SupplyRecordId, BatchId = batch.BatchId, SupplierPartyId = supplier, AmountVnd = amount, PaidAt = at, ReviewStatus = status, SubmittedBy = f.AdminId, PaymentReportId = reportId, CreatedAt = at, UpdatedAt = at };
        SupplierPaymentReport Report(DateTimeOffset at, string status, decimal amount) => new()
            { PaymentNo = f.Token("BT"), BatchId = batch.BatchId, SupplierPartyId = supplier, AmountVnd = amount, PaidAt = at, ReviewStatus = status, SubmittedBy = f.AdminId, PaymentReference = f.Token("FT"), CreatedAt = at, UpdatedAt = at };
        var oldest = Single(now.AddHours(-3), "PendingReview", 100_000);
        var middle = Report(now.AddHours(-2), "PendingReview", 200_000);
        var newest = Single(now.AddHours(-1), "PendingReview", 300_000);
        var verified = Report(now, "Verified", 400_000);
        db.AddRange(oldest, middle, newest, verified);
        await db.SaveChangesAsync();
        // Dòng phân bổ nằm trong báo trả tổng, không phải một mục riêng.
        db.Add(Single(now, "PendingReview", 200_000, middle.SupplyRecordId));
        await db.SaveChangesAsync();

        async Task<JsonElement> Page(string query) => await ListFixture.GetAsync(admin, $"/api/admin/supplier-payments?q={batch.BatchCode}{query}");
        Assert.Equal([newest.PaymentNo, middle.PaymentNo], ListFixture.Values(await Page("&pageSize=2"), "paymentNo"));
        var second = await Page("&pageSize=2&page=2");
        Assert.Equal([oldest.PaymentNo], ListFixture.Values(second, "paymentNo"));
        Assert.Equal(3, Int(second, "total"));
        Assert.Equal([verified.PaymentNo, newest.PaymentNo, middle.PaymentNo, oldest.PaymentNo], ListFixture.Values(await Page("&status=All"), "paymentNo"));
        var report = (await Page($"&status=All")).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("paymentNo").GetString() == middle.PaymentNo);
        Assert.Equal(payable.PayableNo, report.GetProperty("allocations")[0].GetProperty("payableNo").GetString());

        foreach (var (term, expected) in new[] { (middle.PaymentReference!, middle.PaymentNo), (oldest.PaymentNo, oldest.PaymentNo) })
            Assert.Equal([expected], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/supplier-payments?q={term}"), "paymentNo"));
        // Hai khoản trả lẻ và một báo trả tổng có phân bổ cho khoản công nợ này.
        Assert.Equal(3, Int(await ListFixture.GetAsync(admin, $"/api/admin/supplier-payments?q={payable.PayableNo}"), "total"));

        var after = await ListFixture.GetAsync(admin, "/api/admin/supplier-payments?status=Rejected&pageSize=1");
        Assert.Equal(Int(before, "pendingCount") + 3, Int(after, "pendingCount"));
        Assert.Equal(Long(before, "pendingAmount") + 600_000, Long(after, "pendingAmount"));
    }

    [Fact]
    public async Task Supplier_adjustments_are_paged_searched_and_counted()
    {
        using var admin = f.Admin();
        var before = await ListFixture.GetAsync(admin, "/api/admin/supplier-adjustments?pageSize=1");
        var batch = await f.BatchAsync((await f.CreateFarmerAsync(1)).OperatorId, "InProduction");
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var payable = new SupplierPayable { PayableNo = f.Token("CN"), BatchId = batch.BatchId, PrincipalAmountVnd = 1_000_000, CreatedAt = now, UpdatedAt = now };
        db.Add(payable);
        await db.SaveChangesAsync();
        PayableAdjustment New(string status) => new() { AdjustmentNo = f.Token("DC"), ParentSupplyRecordId = payable.SupplyRecordId, BatchId = batch.BatchId, AdjustmentKind = "CreditNote", AmountVnd = 1000, Reason = "Giảm giá", ReviewStatus = status, SubmittedBy = f.AdminId, CreatedAt = now, UpdatedAt = now };
        var pending = New("PendingReview");
        var approved = New("Approved");
        db.AddRange(pending, approved);
        await db.SaveChangesAsync();

        Assert.Equal([pending.AdjustmentNo], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/supplier-adjustments?q={payable.PayableNo}"), "adjustmentNo"));
        var all = await ListFixture.GetAsync(admin, $"/api/admin/supplier-adjustments?q={batch.BatchCode}&status=All&pageSize=1");
        Assert.Equal(2, Int(all, "total"));
        Assert.Single(all.GetProperty("items").EnumerateArray());
        Assert.Equal(Int(before, "pendingCount") + 1, Int(all, "pendingCount"));
    }

    // ---------- Gia hạn, thiết bị, hợp đồng ----------

    [Fact]
    public async Task Holding_extensions_are_paged_and_searched()
    {
        using var admin = f.Admin();
        var farmer = await f.CreateFarmerAsync(1);
        var batches = new List<Batch>();
        for (var i = 0; i < 3; i++)
        {
            var batch = await f.BatchAsync(farmer.OperatorId, "InProduction");
            batches.Add(batch);
            await f.SaveAsync(new HoldingScheduleChange { BatchId = batch.BatchId, Kind = "Extension", Status = "Rejected", Days = 5, ReasonCode = "Weather", ReasonNote = "Mưa", PreviousEndDate = new DateOnly(2026, 12, 1), NewEndDate = new DateOnly(2026, 12, 6), RequestedAt = DateTimeOffset.UtcNow });
        }
        await using var db = f.OpenDb();
        var farm = Uri.EscapeDataString(await db.Operators.Where(o => o.OperatorId == farmer.OperatorId).Select(o => o.LegalName).SingleAsync());
        var page = await ListFixture.GetAsync(admin, $"/api/admin/holding-extensions?status=Rejected&q={farm}&pageSize=2");
        Assert.Equal(3, Int(page, "total"));
        Assert.Equal([batches[2].BatchCode, batches[1].BatchCode], ListFixture.Values(page, "batchCode"));
        Assert.Equal([batches[0].BatchCode], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/holding-extensions?q={batches[0].BatchCode}"), "batchCode"));
    }

    [Fact]
    public async Task Devices_are_filtered_searched_and_counted_by_state()
    {
        using var admin = f.Admin();
        var before = (await ListFixture.GetAsync(admin, "/api/admin/devices?pageSize=1")).GetProperty("summary");
        var farmer = await f.CreateFarmerAsync(1);
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var slot = await db.PhysicalSlots.SingleAsync(s => s.OperatorId == farmer.OperatorId);
        Device New(string type, string status, DateTimeOffset? calibrated) => new()
        {
            DeviceCode = f.Token("TB"), DeviceType = type, OperatorId = farmer.OperatorId, ScopeType = type == "Camera" ? "Box" : "Site", ScopeSlotId = type == "Camera" ? slot.SlotId : null,
            ScopeSiteId = farmer.FarmSiteId, KeyHash = new string('0', 64), KeyPrefix = "abc", Status = status, LastCalibratedAt = calibrated, RegisteredBy = f.AdminId, CreatedAt = now, UpdatedAt = now,
        };
        var camera = New("Camera", "Active", now);
        var station = New("Station", "Offline", now.AddDays(-400));
        db.AddRange(camera, station);
        await db.SaveChangesAsync();

        async Task<List<string>> Codes(string query) => ListFixture.Values(await ListFixture.GetAsync(admin, "/api/admin/devices?" + query), "deviceCode");
        Assert.Equal(new[] { camera.DeviceCode, station.DeviceCode }.Order(), await Codes($"operatorId={farmer.OperatorId}"));
        Assert.Equal([camera.DeviceCode], await Codes($"operatorId={farmer.OperatorId}&type=Camera"));
        Assert.Equal([station.DeviceCode], await Codes($"operatorId={farmer.OperatorId}&status=Offline"));
        Assert.Equal([station.DeviceCode], await Codes($"q={station.DeviceCode}"));
        var page = await ListFixture.GetAsync(admin, $"/api/admin/devices?operatorId={farmer.OperatorId}&pageSize=1&type=Camera");
        Assert.Equal(slot.SlotCode, page.GetProperty("items")[0].GetProperty("scope").GetString());
        Assert.False(page.GetProperty("items")[0].GetProperty("calibrationDue").GetBoolean());

        // Chọn một trại thì số liệu là của trại đó, dù đang lọc loại thiết bị.
        Assert.Equal(2, Int(page.GetProperty("summary"), "inUse"));
        Assert.Equal(1, Int(page.GetProperty("summary"), "calibrationDue"));
        var after = (await ListFixture.GetAsync(admin, "/api/admin/devices?status=Removed&pageSize=1")).GetProperty("summary");
        Assert.Equal(Int(before, "inUse") + 2, Int(after, "inUse"));
        Assert.Equal(Int(before, "active") + 1, Int(after, "active"));
        Assert.Equal(Int(before, "offline") + 1, Int(after, "offline"));
        Assert.Equal(Int(before, "calibrationDue") + 1, Int(after, "calibrationDue"));
    }

    // ---------- Hộ nuôi, tài khoản, eKYC ----------

    [Fact]
    public async Task Operator_applications_are_searched_by_farm_tax_code_or_owner()
    {
        using var admin = f.Admin();
        var farmer = await f.CreateFarmerAsync(1);
        await f.CreateFarmerAsync(1);
        await using var db = f.OpenDb();
        var farm = await db.Operators.SingleAsync(o => o.OperatorId == farmer.OperatorId);
        var word = f.Token("Đầm");
        farm.LegalName = $"Trại {word} Dơi";
        await db.SaveChangesAsync();
        var owner = await db.AppUsers.SingleAsync(u => u.UserId == farmer.UserId);

        foreach (var term in new[] { word.Replace("Đầm", "dam"), farm.TaxCode!, owner.Email })
        {
            var page = await ListFixture.GetAsync(admin, $"/api/admin/operators?q={Uri.EscapeDataString(term)}");
            Assert.Equal([farmer.OperatorId.ToString()], ListFixture.Values(page, "operatorId"));
            Assert.Equal(1, Int(page, "total"));
        }
        Assert.Equal(0, Int(await ListFixture.GetAsync(admin, $"/api/admin/operators?status=Submitted&q={Uri.EscapeDataString(farm.TaxCode!)}"), "total"));
    }

    [Fact]
    public async Task Accounts_and_identity_checks_are_searched_without_diacritics()
    {
        using var admin = f.Admin();
        var word = f.Token("Nguyễn");
        var userId = await f.CreateUserAsync(word, Common.Auth.Roles.Investor);
        var checkedAt = DateTimeOffset.UtcNow;
        await f.SaveAsync(
            new KycCheck { UserId = userId, CheckType = "BankNameMatch", Result = "Failed", CheckedAt = checkedAt },
            new KycCheck { UserId = userId, CheckType = "BankNameMatch", Result = "Passed", CheckedAt = checkedAt });
        await using var db = f.OpenDb();
        var email = await db.AppUsers.Where(u => u.UserId == userId).Select(u => u.Email).SingleAsync();

        foreach (var term in new[] { word.Replace("Nguyễn", "nguyen"), email })
        {
            var q = Uri.EscapeDataString(term);
            Assert.Equal([userId.ToString()], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/users?q={q}"), "userId"));
            // Không gửi result thì chỉ hiện các lần chưa đạt như trước.
            Assert.Equal(["Failed"], ListFixture.Values(await ListFixture.GetAsync(admin, $"/api/admin/kyc-checks?q={q}"), "result"));
            Assert.Equal(2, Int(await ListFixture.GetAsync(admin, $"/api/admin/kyc-checks?result=&q={q}"), "total"));
        }
    }

    [Fact]
    public async Task Batch_contract_vault_is_paged_and_searched_by_investor_or_number()
    {
        using var admin = f.Admin();
        var batch = await f.BatchAsync((await f.CreateFarmerAsync(1)).OperatorId, "Funding");
        var contracts = new List<(InvestmentContract Contract, string Investor)>();
        for (var i = 0; i < 3; i++)
        {
            var name = f.Token("Nhà đầu tư ");
            var investor = await f.CreateUserAsync(name, Common.Auth.Roles.Investor);
            var contract = await f.ContractAsync(batch.BatchId, investor);
            contracts.Add((contract, name));
        }
        var page = await ListFixture.GetAsync(admin, $"/api/admin/batches/{batch.BatchCode}/contracts?pageSize=2");
        Assert.Equal(3, Int(page, "total"));
        Assert.Equal([contracts[2].Contract.ContractNo, contracts[1].Contract.ContractNo], ListFixture.Values(page, "contractNo"));
        foreach (var term in new[] { contracts[0].Investor, contracts[0].Contract.ContractNo })
            Assert.Equal([contracts[0].Contract.ContractNo], ListFixture.Values(
                await ListFixture.GetAsync(admin, $"/api/admin/batches/{batch.BatchCode}/contracts?q={Uri.EscapeDataString(term)}"), "contractNo"));
    }

    // ---------- Sự cố buổi thu hoạch ----------

    [Fact]
    public async Task Harvest_incidents_are_filtered_by_task_searched_and_paged()
    {
        using var admin = f.Admin();
        var farmer = await f.CreateFarmerAsync(1);
        var now = DateTimeOffset.UtcNow;
        var word = f.Token("Đầm Dơi ");
        var batch = await f.BatchAsync(farmer.OperatorId, "Harvesting", edit: b => b.Title = word);
        var other = await f.BatchAsync(farmer.OperatorId, "Harvesting", edit: b => b.Title = word);
        var qcName = f.Token("Lê Thanh Tâm ");
        var qcId = await f.CreateUserAsync(qcName);
        var crab = new CrabUnit { CrabCode = f.Token("CU"), BatchId = batch.BatchId, InventoryStatus = "Lost", CreatedAt = now, UpdatedAt = now };
        await f.SaveAsync(crab,
            new HarvestVisit { BatchId = other.BatchId, ScheduledDate = CrabShare.Api.Features.Quality.HarvestQcRules.VnDay(now), CreatedAt = now, UpdatedAt = now },
            new QcAssignment { AssignmentKind = "GradingSession", BatchId = other.BatchId, TargetType = "Batch", TargetId = other.BatchId, QcUserId = qcId, AssignedAt = now, Status = "Assigned" });
        HarvestIncident New(Batch b, string kind, string status = "Open", DateTimeOffset? dueAt = null, string? resolution = null, long? crabId = null) => new()
        {
            BatchId = b.BatchId, Kind = kind, Status = status, Severity = "Normal", ReporterRole = "System", OpenedAt = now, UpdatedAt = now,
            DueAt = dueAt, Resolution = resolution, CrabUnitId = crabId,
        };
        var late = New(batch, "QcNoShow", dueAt: now.AddHours(-1));
        var gps = New(batch, "LocationCheck", dueAt: now.AddHours(5));
        var handover = New(other, "Handover", dueAt: now.AddHours(6));
        var lost = New(batch, "MissingCrab", "Resolved", resolution: "Lost", crabId: crab.CrabUnitId);
        await f.SaveAsync(late, gps, handover, lost);

        async Task<List<long>> Ids(string query)
            => (await ListFixture.GetAsync(admin, "/api/admin/harvest-incidents?" + query)).GetProperty("items").EnumerateArray()
                .Select(i => i.GetProperty("incident").GetProperty("id").GetInt64()).ToList();
        var q = "q=" + Uri.EscapeDataString(word.Replace("Đầm Dơi", "dam doi"));
        Assert.Equal([late.HarvestIncidentId, gps.HarvestIncidentId, handover.HarvestIncidentId], await Ids(q));
        Assert.Equal([late.HarvestIncidentId], await Ids($"{q}&filter=late"));
        Assert.Equal([gps.HarvestIncidentId], await Ids($"{q}&filter=gps"));
        Assert.Equal([handover.HarvestIncidentId], await Ids($"{q}&filter=handover"));
        Assert.Equal([handover.HarvestIncidentId], await Ids($"{q}&filter=today"));
        Assert.Equal([late.HarvestIncidentId], await Ids($"{q}&filter=overdue"));
        Assert.Equal([lost.HarvestIncidentId], await Ids($"{q}&filter=lost"));
        Assert.Equal([lost.HarvestIncidentId], await Ids($"q={crab.CrabCode}&filter=all"));
        Assert.Equal([handover.HarvestIncidentId], await Ids("q=" + Uri.EscapeDataString(qcName.Replace("Lê Thanh Tâm", "le thanh tam"))));
        Assert.Equal([handover.HarvestIncidentId], await Ids($"batchCode={other.BatchCode}"));

        var second = await ListFixture.GetAsync(admin, $"/api/admin/harvest-incidents?{q}&page=2&pageSize=2");
        Assert.Equal((3, 2, 1), (Int(second, "total"), Int(second, "page"), second.GetProperty("items").GetArrayLength()));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/harvest-incidents?filter=Unknown")).StatusCode);
    }
}
