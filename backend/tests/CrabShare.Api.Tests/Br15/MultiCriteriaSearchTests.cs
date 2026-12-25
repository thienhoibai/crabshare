using System.Net;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Tìm nhiều tiêu chí cùng lúc: mỗi từ trong <c>q</c> có thể khớp một cột khác nhau, cộng với khoảng ngày và bộ lọc riêng của từng danh sách.
/// </summary>
[Trait("Category", "Database")]
public sealed class MultiCriteriaSearchTests(ListFixture f) : IClassFixture<ListFixture>
{
    private static int Total(JsonElement page) => page.GetProperty("total").GetInt32();
    private static string Esc(string text) => Uri.EscapeDataString(text);
    private static Task<JsonElement> Get(HttpClient client, string url) => ListFixture.GetAsync(client, url);

    private static readonly DateOnly Today = HarvestQcRules.VnDay(DateTimeOffset.UtcNow);
    private static string Day(int offset) => Today.AddDays(offset).ToString("yyyy-MM-dd");
    /// <summary>Khoảng ngày chắc chắn chứa mọi dòng vừa tạo, kể cả khi bộ test chạy qua nửa đêm.</summary>
    private static readonly string Recent = $"&from={Day(0)}&to={Day(1)}";
    private static readonly string Later = $"&from={Day(3)}";

    /// <summary>Trại có tên riêng; <c>Search</c> là phần tên gõ không dấu.</summary>
    private async Task<(Br15Fixture.Farmer Farmer, string Search)> FarmAsync()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var number = f.Token("");
        await using var db = f.OpenDb();
        await db.Operators.Where(o => o.OperatorId == farmer.OperatorId).ExecuteUpdateAsync(s => s.SetProperty(o => o.LegalName, $"Trại Đầm Dơi {number}"));
        return (farmer, $"dam doi {number}");
    }

    /// <summary>Lô có tên riêng, mã không liên quan tới tên; <c>Search</c> là phần tên gõ không dấu.</summary>
    private async Task<(Batch Batch, string Search)> LotAsync(long operatorId, string status, Action<Batch>? edit = null)
    {
        var number = f.Token("");
        var batch = await f.BatchAsync(operatorId, status, edit: b => { b.Title = $"Cua gạch vụ Tết {number}"; edit?.Invoke(b); });
        return (batch, $"vu tet {number}");
    }

    // ---------- Từ khoá gồm nhiều từ ----------

    [Fact]
    public async Task Lots_are_found_by_name_and_farm_typed_together()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var other = await FarmAsync();
        foreach (var (path, status) in new[] { ("/api/admin/batches", "Draft"), ("/api/admin/funding/batches", "Funding"), ("/api/admin/settlements", "Selling") })
        {
            var lot = await LotAsync(farm.Farmer.OperatorId, status);
            await LotAsync(farm.Farmer.OperatorId, status);
            var page = await Get(admin, $"{path}?q={Esc($"{farm.Search}  {lot.Search}")}");
            Assert.Equal((path, 1), (path, Total(page)));
            var item = page.GetProperty("items")[0];
            Assert.Equal(lot.Batch.BatchCode, (item.TryGetProperty("batch", out var inner) ? inner : item).GetProperty("batchCode").GetString());
            // Mọi từ đều phải khớp: đúng tên Lô nhưng sai trại thì không ra.
            Assert.Equal((path, 0), (path, Total(await Get(admin, $"{path}?q={Esc($"{other.Search} {lot.Search}")}"))));
        }
    }

    [Fact]
    public async Task Claims_combine_lot_customer_farm_issue_and_day()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var claim = await f.ClaimAsync("Open", DateTimeOffset.UtcNow.AddDays(1), operatorId: farm.Farmer.OperatorId);
        await f.ClaimAsync("Open", DateTimeOffset.UtcNow.AddDays(1), operatorId: farm.Farmer.OperatorId);
        var customer = f.Token("");
        var lot = f.Token("");
        await using var db = f.OpenDb();
        var order = await db.SalesOrders.Include(o => o.Batch).SingleAsync(o => o.OrderId == claim.OrderId);
        order.RecipientName = $"Quán Hải Sản {customer}";
        order.RecipientPhone = "0912345678";
        order.Batch.Title = $"Cua gạch vụ Tết {lot}";
        await db.SaveChangesAsync();
        using var farmer = farm.Farmer.Client(f);

        foreach (var (who, path) in new[] { (admin, "/api/admin/claims"), (farmer, "/api/operators/me/claims/paged") })
        {
            foreach (var q in new[] { $"{lot} hai san {customer}", $"{farm.Search} {customer}", $"{customer} 0912 345 678" })
                Assert.Equal([claim.ClaimNo], ListFixture.Values(await Get(who, $"{path}?q={Esc(q)}"), "claimNo"));
            var found = $"{path}?q={lot}";
            Assert.Equal(1, Total(await Get(who, $"{found}&issueType=Dead{Recent}")));
            Assert.Equal(0, Total(await Get(who, $"{found}&issueType=Late")));
            Assert.Equal(0, Total(await Get(who, found + Later)));
            Assert.Equal(HttpStatusCode.BadRequest, (await who.GetAsync($"{path}?issueType=Unknown")).StatusCode);
        }
    }

    [Fact]
    public async Task Alerts_combine_lot_farm_message_type_severity_and_day()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var lot = await LotAsync(farm.Farmer.OperatorId, "InProduction");
        var now = DateTimeOffset.UtcNow;
        Alert New(string type, string severity, string message) => new()
        {
            BatchId = lot.Batch.BatchId, AlertType = type, Severity = severity, Message = message, RaisedAt = now, AckDeadline = now.AddDays(1), Status = "Open", CreatedAt = now, UpdatedAt = now,
        };
        var salty = New("WaterQuality", "High", "Độ mặn thấp");
        await f.SaveAsync(salty, New("DataSilence", "Low", "Chưa ghi nhật ký"));
        using var farmer = farm.Farmer.Client(f);

        foreach (var (who, path) in new[] { (admin, "/api/admin/alerts?status=Open&"), (farmer, "/api/operators/me/alerts/paged?") })
        {
            async Task<List<string>> Ids(string query) => ListFixture.Values(await Get(who, path + query), "id");
            Assert.Equal([salty.CareRecordId.ToString()], await Ids($"q={Esc($"{lot.Search} do man")}"));
            Assert.Equal([salty.CareRecordId.ToString()], await Ids($"q={Esc($"{farm.Search} do man")}"));
            Assert.Equal(2, (await Ids($"q={Esc(lot.Search)}{Recent}")).Count);
            Assert.Empty(await Ids($"q={Esc(lot.Search)}{Later}"));
            Assert.Equal([salty.CareRecordId.ToString()], await Ids($"q={Esc(lot.Search)}&severity=High"));
            Assert.Equal([salty.CareRecordId.ToString()], await Ids($"q={Esc(lot.Search)}&type=WaterQuality"));
        }
    }

    [Fact]
    public async Task Money_queues_combine_lot_farm_person_amount_and_day()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var lot = await LotAsync(farm.Farmer.OperatorId, "Selling");
        var customer = f.Token("");
        var order = await f.OrderAsync(lot.Batch.BatchId, f.AdminId, "Cancelled", edit: o => o.RecipientName = $"Quán Hải Sản {customer}");
        var account = lot.Batch.BatchAccount!.BatchRecordId;
        PaymentInstruction Pay(long amount, long? orderId) => new() { BatchAccountId = account, InstructionType = "Refund", Amount = amount, OrderId = orderId, Status = "Created" };
        var refund = Pay(1_500_000, order.OrderId);
        ProviderTransaction In(long amount, string status) => new()
        {
            ProviderTxnId = f.Token("GD"), BatchAccountId = account, Direction = "In", Amount = amount, ReferenceCode = "Chuyển khoản mua cua", MatchStatus = status, OccurredAt = DateTimeOffset.UtcNow,
        };
        var late = In(1_500_000, "LatePayment");
        await f.SaveAsync(refund, Pay(900_000, null), late, In(900_000, "Unmatched"));

        const string instructions = "/api/admin/payment-instructions?q=", unmatched = "/api/admin/payments/unmatched?q=";
        foreach (var q in new[] { $"{lot.Search} hai san {customer}", $"{farm.Search} 1.500.000", $"{lot.Search} 1500000đ" })
            Assert.Equal([refund.PaymentRecordId.ToString()], ListFixture.Values(await Get(admin, instructions + Esc(q)), "instructionId"));
        Assert.Equal(2, Total(await Get(admin, instructions + Esc(lot.Search) + Recent)));
        Assert.Equal(0, Total(await Get(admin, instructions + Esc(lot.Search) + Later)));

        foreach (var q in new[] { $"{lot.Search} mua cua 1.500.000", $"{farm.Search} 1,500,000" })
            Assert.Equal([late.ProviderTxnId], ListFixture.Values(await Get(admin, unmatched + Esc(q)), "providerTxnId"));
        Assert.Equal([late.ProviderTxnId], ListFixture.Values(await Get(admin, $"{unmatched}{Esc(lot.Search)}&matchStatus=LatePayment"), "providerTxnId"));
        Assert.Equal(2, Total(await Get(admin, unmatched + Esc(lot.Search) + Recent)));
        Assert.Equal(0, Total(await Get(admin, unmatched + Esc(lot.Search) + Later)));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/payments/unmatched?matchStatus=Matched")).StatusCode);
    }

    [Fact]
    public async Task Supplier_queues_combine_lot_supplier_amount_and_day()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var lot = await LotAsync(farm.Farmer.OperatorId, "InProduction");
        var vendor = f.Token("");
        var supplier = await f.PartyIdOfUserAsync(await f.CreateUserAsync($"Vựa Cua Năm Căn {vendor}"));
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var receipt = new GoodsReceipt { ReceiptNo = f.Token("PN"), BatchId = lot.Batch.BatchId, Status = "Completed", CreatedAt = now };
        var crab = new CrabUnit { CrabCode = f.Token("CU"), BatchId = lot.Batch.BatchId, InventoryStatus = "Dead", CreatedAt = now, UpdatedAt = now };
        db.AddRange(receipt, crab);
        await db.SaveChangesAsync();
        var payable = new SupplierPayable { PayableNo = f.Token("CN"), ParentSupplyRecordId = receipt.SupplyRecordId, BatchId = lot.Batch.BatchId, SupplierPartyId = supplier, PrincipalAmountVnd = 10_000_000, CreatedAt = now, UpdatedAt = now };
        db.Add(payable);
        await db.SaveChangesAsync();
        var single = new SupplierPayment { PaymentNo = f.Token("TT"), ParentSupplyRecordId = payable.SupplyRecordId, BatchId = lot.Batch.BatchId, SupplierPartyId = supplier, AmountVnd = 2_500_000, PaidAt = now, ReviewStatus = "PendingReview", SubmittedBy = f.AdminId, CreatedAt = now, UpdatedAt = now };
        var report = new SupplierPaymentReport { PaymentNo = f.Token("BT"), BatchId = lot.Batch.BatchId, SupplierPartyId = supplier, AmountVnd = 3_500_000, PaidAt = now, ReviewStatus = "PendingReview", SubmittedBy = f.AdminId, CreatedAt = now, UpdatedAt = now };
        var adjustment = new PayableAdjustment { AdjustmentNo = f.Token("DC"), ParentSupplyRecordId = payable.SupplyRecordId, BatchId = lot.Batch.BatchId, SupplierPartyId = supplier, AdjustmentKind = "CreditNote", AmountVnd = 1000, Reason = "Giảm giá", ReviewStatus = "PendingReview", SubmittedBy = f.AdminId, CreatedAt = now, UpdatedAt = now };
        var exception = new IntakeException { ExceptionNo = f.Token("NL"), ParentSupplyRecordId = receipt.SupplyRecordId, BatchId = lot.Batch.BatchId, CrabUnitId = crab.CrabUnitId, Reason = "Chết khi vận chuyển", ReviewStatus = "PendingReview", SubmittedBy = f.AdminId, CreatedAt = now, UpdatedAt = now };
        db.AddRange(single, report, adjustment, exception);
        await db.SaveChangesAsync();

        const string payments = "/api/admin/supplier-payments?q=";
        Assert.Equal(2, Total(await Get(admin, payments + Esc($"{lot.Search} nam can {vendor}"))));
        Assert.Equal([single.PaymentNo], ListFixture.Values(await Get(admin, payments + Esc($"{lot.Search} 2.500.000")), "paymentNo"));
        Assert.Equal([report.PaymentNo], ListFixture.Values(await Get(admin, payments + Esc($"{farm.Search} 3.500.000")), "paymentNo"));
        foreach (var (path, property, expected, second) in new[]
        {
            ("/api/admin/supplier-adjustments", "adjustmentNo", adjustment.AdjustmentNo, $"nam can {vendor}"),
            ("/api/admin/intake-exceptions", "exceptionNo", exception.ExceptionNo, crab.CrabCode),
        })
            Assert.Equal([expected], ListFixture.Values(await Get(admin, $"{path}?q={Esc($"{farm.Search} {lot.Search} {second}")}"), property));
        foreach (var path in new[] { "/api/admin/supplier-payments", "/api/admin/supplier-adjustments", "/api/admin/intake-exceptions" })
        {
            Assert.NotEqual((path, 0), (path, Total(await Get(admin, $"{path}?q={Esc(lot.Search)}{Recent}"))));
            Assert.Equal((path, 0), (path, Total(await Get(admin, $"{path}?q={Esc(lot.Search)}{Later}"))));
        }
    }

    [Fact]
    public async Task Care_queues_combine_lot_farm_and_day()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var lot = await LotAsync(farm.Farmer.OperatorId, "Harvesting");
        var now = DateTimeOffset.UtcNow;
        await f.SaveAsync(
            new HoldingScheduleChange { BatchId = lot.Batch.BatchId, Kind = "Extension", Status = "Pending", Days = 5, ReasonCode = "Weather", ReasonNote = "Mưa", PreviousEndDate = Today, NewEndDate = Today.AddDays(5), RequestedAt = now },
            new HarvestIncident { BatchId = lot.Batch.BatchId, Kind = "QcNoShow", Status = "Open", Severity = "Normal", ReporterRole = "System", OpenedAt = now, UpdatedAt = now },
            new Evidence { BatchId = lot.Batch.BatchId, MediaType = "Photo", FileUri = "test/ev.jpg", Sha256 = new string('c', 64), ReceivedAt = now, Source = "InAppCapture", ReviewStatus = "Flagged", CreatedAt = now });
        using var reviewer = f.Client(await f.CreateUserAsync("Kiểm định viên", Roles.EvidenceReviewer), Roles.EvidenceReviewer);
        using var farmer = farm.Farmer.Client(f);
        var both = Esc($"{farm.Search} {lot.Search}");

        Assert.Equal(1, Total(await Get(admin, $"/api/admin/harvest-incidents?q={both}")));
        foreach (var (who, path) in new[] { (admin, "/api/admin/holding-extensions"), (reviewer, "/api/review/evidence"), (farmer, "/api/operators/me/evidence") })
        {
            Assert.Equal((path, 1), (path, Total(await Get(who, $"{path}?q={both}{Recent}"))));
            Assert.Equal((path, 0), (path, Total(await Get(who, $"{path}?q={both}{Later}"))));
        }
    }

    [Fact]
    public async Task Orders_combine_lot_farm_recipient_phone_and_day()
    {
        var farm = await FarmAsync();
        var lot = await LotAsync(farm.Farmer.OperatorId, "Selling");
        var customerId = await f.CreateUserAsync("Khách", Roles.Customer);
        var order = await f.OrderAsync(lot.Batch.BatchId, customerId, "Confirmed", edit: o => { o.RecipientName = "Nguyễn Văn Đăng"; o.RecipientPhone = "0912345678"; });
        await f.OrderAsync(lot.Batch.BatchId, customerId, "Confirmed", edit: o => { o.RecipientName = "Trần Thị Mận"; o.RecipientPhone = "0987654321"; });
        using var farmer = farm.Farmer.Client(f);
        using var customer = f.Client(customerId, Roles.Customer);

        const string incoming = "/api/operators/me/preorders", mine = "/api/preorders";
        foreach (var q in new[] { $"{lot.Search} dang", "nguyen dang 0912 345 678" })
            Assert.Equal([order.OrderNo], ListFixture.Values(await Get(farmer, $"{incoming}?q={Esc(q)}"), "orderNo"));
        Assert.Equal(2, Total(await Get(customer, $"{mine}?q={Esc($"{farm.Search} {lot.Search}")}")));
        foreach (var (who, path) in new[] { (farmer, incoming), (customer, mine) })
        {
            Assert.Equal((path, 2), (path, Total(await Get(who, $"{path}?q={Esc(lot.Search)}{Recent}"))));
            Assert.Equal((path, 0), (path, Total(await Get(who, $"{path}?q={Esc(lot.Search)}{Later}"))));
        }
    }

    [Fact]
    public async Task Investors_find_contracts_and_lots_by_lot_and_farm_without_diacritics()
    {
        var farm = await FarmAsync();
        var lot = await LotAsync(farm.Farmer.OperatorId, "Funding");
        var second = await LotAsync(farm.Farmer.OperatorId, "Funding");
        var investorId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
        var contract = await f.ContractAsync(lot.Batch.BatchId, investorId);
        await f.ContractAsync(second.Batch.BatchId, investorId);
        await using (var db = f.OpenDb())
            await db.Contributions.Where(c => c.InvestorId == investorId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ConfirmedAt, DateTimeOffset.UtcNow));
        using var investor = f.Client(investorId, Roles.Investor);
        var both = Esc($"{farm.Search} {lot.Search}");

        Assert.Equal([contract.ContractNo], ListFixture.Values(await Get(investor, $"/api/me/contracts/paged?q={both}"), "contractNo"));
        var portfolio = await Get(investor, $"/api/investor/portfolio?q={both}");
        Assert.Equal([lot.Batch.BatchCode], portfolio.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("batch").GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Partners_are_found_by_name_without_diacritics_and_phone()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var number = f.Token("");
        var partyId = await f.PartyIdOfUserAsync(await f.CreateUserAsync($"Vựa Cua Năm Căn {number}"));
        var now = DateTimeOffset.UtcNow;
        await using (var db = f.OpenDb())
        {
            await db.Parties.Where(p => p.PartyId == partyId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Phone, "0912345678").SetProperty(p => p.VerificationStatus, "Verified"));
            db.PartnerRoles.Add(new PartnerRole { PartyId = partyId, RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync();
        }
        using var farmer = farm.Farmer.Client(f);

        foreach (var q in new[] { $"nam can {number}", $"{number} 0912 345 678" })
            Assert.Equal([partyId.ToString()], ListFixture.Values(await Get(admin, $"/api/admin/parties?search={Esc(q)}"), "partyId"));
        var directory = await Get(farmer, $"/api/parties/directory?roleType=Supplier&search={Esc($"nam can {number}")}");
        Assert.Equal([partyId], directory.EnumerateArray().Select(p => p.GetProperty("partyId").GetInt64()));
    }

    [Fact]
    public async Task Boxes_are_found_by_number_and_the_lot_inside()
    {
        var farmer = await f.CreateFarmerAsync(3);
        var lot = await LotAsync(farmer.OperatorId, "InProduction");
        await using var db = f.OpenDb();
        var slots = await db.PhysicalSlots.Where(s => s.OperatorId == farmer.OperatorId).OrderBy(s => s.SlotCode).ToListAsync();
        db.AddRange(slots.Take(2).Select(s => new SlotAllocation { BatchId = lot.Batch.BatchId, SlotId = s.SlotId, AllocatedAt = DateTimeOffset.UtcNow }));
        await db.SaveChangesAsync();
        using var client = farmer.Client(f);

        async Task<List<string>> Codes(string search) => ListFixture.Values(await Get(client, $"/api/boxes?search={Esc(search)}"), "slotCode");
        Assert.Equal(["0001", "0002"], await Codes(lot.Batch.BatchCode));
        Assert.Equal(["0002"], await Codes($"{lot.Search[..6]} 0002"));
        Assert.Equal(["0003"], await Codes("0003"));
    }

    /// <summary>"tháng 1" là số trong tên Lô: không ra "tháng 12", cũng không ra Lô hay đơn chỉ vì mã hoặc số điện thoại có số đó.</summary>
    [Fact]
    public async Task A_short_number_typed_with_a_name_only_matches_that_number_in_the_name()
    {
        var farm = await FarmAsync();
        async Task<Batch> Lot(string title) => await f.BatchAsync(farm.Farmer.OperatorId, "Selling", $"B-a12b1c{f.Token("x")}", b => b.Title = title);
        var january = await Lot("Cua gạch tháng 1");
        var december = await Lot("Cua gạch tháng 12");
        await Lot("Cua gạch tháng 3");
        var customerId = await f.CreateUserAsync("Khách", Roles.Customer);
        var early = await f.OrderAsync(january.BatchId, customerId, "Confirmed", edit: o => { o.OrderNo = f.Token("OD12X"); o.RecipientPhone = "0912121212"; });
        var late = await f.OrderAsync(december.BatchId, customerId, "Confirmed", edit: o => o.RecipientPhone = "0987654321");
        using var admin = f.Admin();
        using var farmer = farm.Farmer.Client(f);

        foreach (var (words, lot) in new[] { ("cua gach thang 1", january), ("cua gach thang 12", december) })
            foreach (var path in new[] { "/api/admin/batches", "/api/admin/settlements" })
            {
                var items = (await Get(admin, $"{path}?q={Esc($"{farm.Search} {words}")}")).GetProperty("items").EnumerateArray();
                Assert.Equal([lot.BatchCode], items.Select(i => (i.TryGetProperty("batch", out var inner) ? inner : i).GetProperty("batchCode").GetString()));
            }
        async Task<List<string>> Orders(string q) => ListFixture.Values(await Get(farmer, $"/api/operators/me/preorders?q={Esc(q)}"), "orderNo");
        Assert.Equal([late.OrderNo], await Orders("cua gach thang 12"));
        // Gõ riêng vài số cuối, hoặc số điện thoại có dấu cách, thì vẫn tìm theo số điện thoại.
        Assert.Contains(early.OrderNo, await Orders("212"));
        Assert.Equal([early.OrderNo], await Orders("thang 1 0912 121 212"));
        Assert.Equal([late.OrderNo], await Orders("098 765"));
    }

    // ---------- Khoảng ngày và bộ lọc riêng ----------

    [Fact]
    public async Task A_day_range_covers_whole_days_in_Vietnam()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        var midnight = new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.FromHours(7));
        async Task<string> At(DateTimeOffset at) => (await f.ClaimAsync("Rejected", at, at, farm.Farmer.OperatorId)).ClaimNo;
        await At(midnight.AddSeconds(-1));
        var first = await At(midnight);
        var last = await At(midnight.AddDays(1).AddSeconds(-1));
        await At(midnight.AddDays(1));

        var path = $"/api/admin/claims?q={Esc(farm.Search)}";
        Assert.Equal([last, first], ListFixture.Values(await Get(admin, $"{path}&from=2026-03-10&to=2026-03-10"), "claimNo"));
        Assert.Equal(3, Total(await Get(admin, $"{path}&from=2026-03-10")));
        Assert.Equal(3, Total(await Get(admin, $"{path}&to=2026-03-10")));
        foreach (var bad in new[] { "from=2026-03-11&to=2026-03-10", "from=0001-01-01", "to=9999-12-31" })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/claims?" + bad)).StatusCode);
    }

    [Fact]
    public async Task Lots_are_filtered_by_crab_type_and_receipt_day()
    {
        var farm = await FarmAsync();
        var day = new DateOnly(2026, 3, 10);
        var roe = await LotAsync(farm.Farmer.OperatorId, "Draft", b => { b.CrabType = "RoeCrab"; b.ExpectedReceiptDate = day; });
        var meat = await LotAsync(farm.Farmer.OperatorId, "Draft", b => b.ExpectedReceiptDate = day.AddDays(1));
        await LotAsync(farm.Farmer.OperatorId, "Draft");
        using var admin = f.Admin();
        using var farmer = farm.Farmer.Client(f);

        foreach (var (who, path) in new[] { (admin, $"/api/admin/batches?q={Esc(farm.Search)}&"), (farmer, "/api/operators/me/batches?") })
        {
            async Task<List<string?>> Codes(string query) => (await Get(who, path + query)).GetProperty("items").EnumerateArray()
                .Select(i => (i.TryGetProperty("batch", out var inner) ? inner : i).GetProperty("batchCode").GetString()).ToList();
            Assert.Equal([roe.Batch.BatchCode], await Codes("crabType=RoeCrab"));
            Assert.Equal([meat.Batch.BatchCode, roe.Batch.BatchCode], await Codes("from=2026-03-10"));
            Assert.Equal([roe.Batch.BatchCode], await Codes("from=2026-03-10&to=2026-03-10&phase=Prep"));
            Assert.Empty(await Codes("crabType=RoeCrab&from=2026-03-11"));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/batches?crabType=Unknown")).StatusCode);
    }

    /// <summary>Hai mã trạng thái cùng hiện là "Đang quyết toán": lọc theo mã nào cũng phải ra đủ.</summary>
    [Fact]
    public async Task Lots_being_settled_are_one_status_for_the_filter()
    {
        var farm = await FarmAsync();
        await LotAsync(farm.Farmer.OperatorId, "Settling");
        await LotAsync(farm.Farmer.OperatorId, "Settlement");
        await LotAsync(farm.Farmer.OperatorId, "AwaitingSettlement");
        using var admin = f.Admin();
        foreach (var status in new[] { "Settling", "Settlement" })
            Assert.Equal(2, Total(await Get(admin, $"/api/admin/batches?q={Esc(farm.Search)}&status={status}")));
    }

    [Fact]
    public async Task Identity_checks_combine_name_email_and_day()
    {
        using var admin = f.Admin();
        var name = f.Token("");
        var userId = await f.CreateUserAsync($"Nguyễn Văn Đăng {name}", Roles.Investor);
        await f.SaveAsync(new KycCheck { UserId = userId, CheckType = "BankNameMatch", Result = "Failed", CheckedAt = DateTimeOffset.UtcNow });
        await using var db = f.OpenDb();
        var email = await db.AppUsers.Where(u => u.UserId == userId).Select(u => u.Email).SingleAsync();
        var q = Esc($"dang {name} {email}");

        Assert.Equal([userId.ToString()], ListFixture.Values(await Get(admin, $"/api/admin/users?q={q}"), "userId"));
        Assert.Equal(1, Total(await Get(admin, $"/api/admin/kyc-checks?q={q}{Recent}")));
        Assert.Equal(0, Total(await Get(admin, $"/api/admin/kyc-checks?q={q}{Later}")));
    }

    [Fact]
    public async Task Ten_or_more_words_are_all_required()
    {
        using var admin = f.Admin();
        var farm = await FarmAsync();
        await LotAsync(farm.Farmer.OperatorId, "Draft", b => b.Title = "một hai ba bốn năm sáu bảy tám chín mười");
        async Task<int> Count(string words) => Total(await Get(admin, $"/api/admin/batches?q={Esc($"{farm.Search} {words}")}"));
        Assert.Equal(1, await Count("mot hai ba bon nam sau bay tam chin muoi"));
        Assert.Equal(0, await Count("mot hai ba bon nam sau bay tam chin khongco"));
    }
}
