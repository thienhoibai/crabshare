using System.Net;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Danh sách của hộ nuôi, nhà đầu tư và khách: phân trang, tìm kiếm, số của tab; bản không phân trang mà ứng dụng mobile đang đọc vẫn giữ dạng cũ.</summary>
[Trait("Category", "Database")]
public sealed class PartyListTests(ListFixture f) : IClassFixture<ListFixture>
{
    private static int Int(JsonElement e, string name) => e.GetProperty(name).GetInt32();
    private static int Count(JsonElement page, string status)
        => page.GetProperty("statuses").EnumerateArray().Where(s => s.GetProperty("status").GetString() == status).Sum(s => Int(s, "count"));
    private static Task<JsonElement> Get(HttpClient client, string url) => ListFixture.GetAsync(client, url);

    [Fact]
    public async Task Operator_alerts_page_with_search_and_whole_list_counts()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var other = await f.CreateFarmerAsync(1);
        var batch = await f.BatchAsync(farmer.OperatorId, "InProduction");
        var second = await f.BatchAsync(farmer.OperatorId, "InProduction");
        var foreign = await f.BatchAsync(other.OperatorId, "InProduction");
        var now = DateTimeOffset.UtcNow;
        Alert New(long batchId, string status, int minutes, string message = "Nước đục") => new()
        {
            BatchId = batchId, AlertType = "DataSilence", Severity = "Medium", Message = message, RaisedAt = now.AddMinutes(minutes), AckDeadline = now.AddDays(1),
            Status = status, CreatedAt = now, UpdatedAt = now,
        };
        await f.SaveAsync(New(batch.BatchId, "Open", 1), New(batch.BatchId, "Escalated", 2), New(second.BatchId, "Resolved", 3, "Độ mặn thấp"), New(foreign.BatchId, "Open", 4));
        using var client = farmer.Client(f);

        var page = await Get(client, "/api/operators/me/alerts/paged?pageSize=2");
        Assert.Equal(3, Int(page, "total"));
        Assert.Equal([second.BatchCode, batch.BatchCode], ListFixture.Values(page, "batchCode"));
        Assert.Equal(1, Count(page, "Open"));
        Assert.Equal(1, Count(page, "Escalated"));
        Assert.Equal(1, Count(page, "Resolved"));
        // Nhóm đang mở gồm cả cảnh báo đã chuyển Admin.
        var open = await Get(client, "/api/operators/me/alerts/paged?group=Open");
        Assert.Equal(["Escalated", "Open"], ListFixture.Values(open, "status"));
        Assert.Equal(1, Count(open, "Resolved"));
        Assert.Equal([second.BatchCode], ListFixture.Values(await Get(client, "/api/operators/me/alerts/paged?q=do%20man"), "batchCode"));
        Assert.Equal(2, Int(await Get(client, $"/api/operators/me/alerts/paged?q={batch.BatchCode}"), "total"));
        Assert.Equal(3, (await Get(client, "/api/operators/me/alerts")).GetArrayLength());
    }

    [Fact]
    public async Task Operator_claims_page_only_shows_own_claims()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var due = DateTimeOffset.UtcNow.AddDays(1);
        var open = await f.ClaimAsync("Open", due, operatorId: farmer.OperatorId);
        var answered = await f.ClaimAsync("OperatorAccepted", due, operatorId: farmer.OperatorId);
        await f.ClaimAsync("Open", due);
        using var client = farmer.Client(f);

        var page = await Get(client, "/api/operators/me/claims/paged?pageSize=1");
        Assert.Equal(2, Int(page, "total"));
        Assert.Equal([answered.ClaimNo], ListFixture.Values(page, "claimNo"));
        Assert.Equal(1, Count(page, "Open"));
        Assert.Equal([answered.ClaimNo], ListFixture.Values(await Get(client, "/api/operators/me/claims/paged?group=Answered"), "claimNo"));
        Assert.Equal([open.ClaimNo], ListFixture.Values(await Get(client, $"/api/operators/me/claims/paged?q={open.ClaimNo}"), "claimNo"));
        Assert.Equal(2, (await Get(client, "/api/operators/me/claims")).GetArrayLength());
    }

    [Fact]
    public async Task Contracts_page_puts_the_ones_waiting_for_the_reader_first()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var batch = await f.BatchAsync(farmer.OperatorId, "Funding");
        var name = f.Token("Nguyễn Đặng ");
        var investorId = await f.CreateUserAsync(name, Roles.Investor);
        var investorSigned = await f.ContractAsync(batch.BatchId, investorId, "InvestorSigned");
        var operatorSigned = await f.ContractAsync(batch.BatchId, investorId, "OperatorSigned");
        var done = await f.ContractAsync(batch.BatchId, investorId, "FullySigned");
        await f.ContractAsync(batch.BatchId, await f.CreateUserAsync("Người khác", Roles.Investor), "Void");
        using var client = farmer.Client(f);
        using var investor = f.Client(investorId, Roles.Investor);

        var mine = await Get(client, "/api/operator/contracts/paged?pageSize=2");
        Assert.Equal(4, Int(mine, "total"));
        Assert.Equal(1, Int(mine, "awaitingMe"));
        Assert.Equal([investorSigned.ContractNo, operatorSigned.ContractNo], ListFixture.Values(mine, "contractNo"));
        Assert.Equal(1, Count(mine, "FullySigned"));
        Assert.Equal([investorSigned.ContractNo], ListFixture.Values(await Get(client, "/api/operator/contracts/paged?group=AwaitingMe"), "contractNo"));
        Assert.Equal([operatorSigned.ContractNo], ListFixture.Values(await Get(client, "/api/operator/contracts/paged?group=AwaitingOther"), "contractNo"));
        Assert.Equal([done.ContractNo], ListFixture.Values(await Get(client, "/api/operator/contracts/paged?group=Done"), "contractNo"));
        Assert.Equal(3, Int(await Get(client, $"/api/operator/contracts/paged?q={Uri.EscapeDataString(name.Replace("Nguyễn Đặng", "nguyen dang"))}"), "total"));

        var theirs = await Get(investor, "/api/me/contracts/paged");
        Assert.Equal([operatorSigned.ContractNo, investorSigned.ContractNo, done.ContractNo], ListFixture.Values(theirs, "contractNo"));
        Assert.Equal(1, Int(theirs, "awaitingMe"));
        Assert.Equal([done.ContractNo], ListFixture.Values(await Get(investor, $"/api/me/contracts/paged?q={done.ContractNo}"), "contractNo"));
        Assert.Equal(4, (await Get(client, "/api/operator/contracts")).GetArrayLength());
        Assert.Equal(3, (await Get(investor, "/api/me/contracts")).GetArrayLength());
    }

    [Fact]
    public async Task Settlements_page_hides_drafts_and_filters_by_batch()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var investorId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
        var now = DateTimeOffset.UtcNow;
        var batches = new List<Batch>();
        foreach (var status in new[] { "Proposed", "Approved", "Draft" })
        {
            var batch = await f.BatchAsync(farmer.OperatorId, "Settling");
            batches.Add(batch);
            await f.SaveAsync(
                new Settlement { BatchId = batch.BatchId, Status = status, RevisionNo = 1, ProposedAt = now, FeedbackDeadline = now.AddDays(2), CreatedAt = now, UpdatedAt = now },
                new CapitalShare { BatchId = batch.BatchId, InvestorId = investorId, ConfirmedAmount = 1_000_000, SnapshottedAt = now, CreatedAt = now });
        }
        using var client = farmer.Client(f);
        using var investor = f.Client(investorId, Roles.Investor);

        foreach (var (who, path) in new[] { (client, "/api/operator/settlements"), (investor, "/api/me/settlements") })
        {
            var page = await Get(who, path + "/paged?pageSize=1");
            Assert.Equal(2, Int(page, "total"));
            // Cùng thời điểm công bố thì bảng mới tạo đứng trước, để trang 1 và trang 2 không trùng dòng.
            Assert.Equal([batches[1].BatchCode], ListFixture.Values(page, "batchCode"));
            Assert.Equal([batches[0].BatchCode], ListFixture.Values(await Get(who, path + "/paged?pageSize=1&page=2"), "batchCode"));
            Assert.Equal([batches[0].BatchCode], ListFixture.Values(await Get(who, $"{path}/paged?batchCode={batches[0].BatchCode}"), "batchCode"));
            Assert.Equal([batches[1].BatchCode], ListFixture.Values(await Get(who, $"{path}/paged?q={batches[1].BatchCode}"), "batchCode"));
            Assert.Equal(2, (await Get(who, path)).GetArrayLength());
        }
    }

    [Fact]
    public async Task Batch_lists_are_searchable_and_the_admin_list_honours_phase()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var word = f.Token("Đầm");
        var draft = await f.BatchAsync(farmer.OperatorId, "Draft", edit: b => b.Title = $"Cua {word} Dơi");
        var closed = await f.BatchAsync(farmer.OperatorId, "Closed", edit: b => b.Title = $"Cua {word} Dơi");
        var published = await f.BatchAsync(farmer.OperatorId, "InProduction", edit: b => { b.BatchMode = "P"; b.ApprovedAt = DateTimeOffset.UtcNow; });
        using var client = farmer.Client(f);
        using var admin = f.Admin();
        using var anonymous = f.Factory.CreateClient();
        var term = Uri.EscapeDataString(word.Replace("Đầm", "dam"));

        foreach (var (who, path) in new[] { (client, "/api/operators/me/batches"), (admin, "/api/admin/batches") })
        {
            // Danh sách của Admin bọc Lô trong thuộc tính batch, kèm thông tin trại.
            async Task<List<string?>> Codes(string query) => (await Get(who, $"{path}?{query}")).GetProperty("items").EnumerateArray()
                .Select(i => (i.TryGetProperty("batch", out var inner) ? inner : i).GetProperty("batchCode").GetString()).ToList();
            Assert.Equal([closed.BatchCode, draft.BatchCode], await Codes($"q={term}"));
            Assert.Equal([draft.BatchCode], await Codes($"q={draft.BatchCode}"));
            Assert.Equal([draft.BatchCode], await Codes($"q={term}&phase=Prep"));
        }
        Assert.Equal([published.BatchCode], ListFixture.Values(await Get(anonymous, $"/api/batches?scope=all&q={published.BatchCode}"), "batchCode"));
        Assert.Equal(0, Int(await Get(anonymous, $"/api/batches?scope=all&q={draft.BatchCode}"), "total"));
    }

    /// <summary>Tab "Đang gọi vốn" của trang công khai: máy chủ lọc để số Lô và số trang đúng, không lọc trên từng trang.</summary>
    [Fact]
    public async Task Public_batches_can_be_limited_to_those_still_raising_capital()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var word = f.Token("Vốn");
        var now = DateTimeOffset.UtcNow;
        Task<Batch> New(string status, DateTimeOffset? closedAt = null) => f.BatchAsync(farmer.OperatorId, status, edit: b =>
        {
            b.BatchMode = "P";
            b.Title = word;
            b.ApprovedAt = now;
            b.FundingOpenAt = now.AddDays(-1);
            b.FundingDeadline = now.AddDays(5);
            b.CapitalClosedAt = closedAt;
        });
        var raising = await New("Funding");
        await New("Funding", now);
        await New("InProduction", now);
        using var anonymous = f.Factory.CreateClient();
        var q = Uri.EscapeDataString(word);

        Assert.Equal([raising.BatchCode], ListFixture.Values(await Get(anonymous, $"/api/batches?scope=funding&q={q}"), "batchCode"));
        Assert.Equal(2, Int(await Get(anonymous, $"/api/batches?scope=open&q={q}"), "total"));
        Assert.Equal(3, Int(await Get(anonymous, $"/api/batches?scope=all&q={q}"), "total"));
    }

    /// <summary>Danh sách công khai nạp số cua hao hụt một lần cho cả trang; cua thất thoát cũng không còn để bán như cua chết.</summary>
    [Fact]
    public async Task Public_batches_leave_dead_and_lost_crabs_out_of_what_can_be_sold()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var word = f.Token("Hụt");
        var now = DateTimeOffset.UtcNow;
        async Task<Batch> New(params string[] crabs)
        {
            var batch = await f.BatchAsync(farmer.OperatorId, "InProduction", edit: b =>
            {
                b.BatchMode = "P";
                b.Title = word;
                b.ApprovedAt = now;
                b.FundedQuantity = 10;
            });
            await f.SaveAsync([.. crabs.Select(status => new CrabUnit
            {
                CrabCode = f.Token("CU"), BatchId = batch.BatchId, InventoryStatus = status, CreatedAt = now, UpdatedAt = now,
            })]);
            return batch;
        }
        var full = await New("Holding");
        var short3 = await New("Dead", "Lost", "Lost", "Holding");
        using var anonymous = f.Factory.CreateClient();

        var page = await Get(anonymous, $"/api/batches?scope=all&q={Uri.EscapeDataString(word)}");
        var sellable = page.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("batchCode").GetString()!, i => i.GetProperty("sellableCrabs").GetInt32());

        Assert.Equal(new Dictionary<string, int> { [full.BatchCode] = 10, [short3.BatchCode] = 7 }, sellable);
    }

    [Fact]
    public async Task Customer_orders_split_open_and_closed_over_every_page()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var batch = await f.BatchAsync(farmer.OperatorId, "Selling");
        var otherBatch = await f.BatchAsync(farmer.OperatorId, "Selling");
        var customerId = await f.CreateUserAsync("Khách", Roles.Customer);
        var now = DateTimeOffset.UtcNow;
        var completed = await f.OrderAsync(batch.BatchId, customerId, "Completed", now.AddMinutes(4));
        var confirmed = await f.OrderAsync(batch.BatchId, customerId, "Confirmed", now.AddMinutes(3));
        var deposited = await f.OrderAsync(otherBatch.BatchId, customerId, "Deposited", now.AddMinutes(2));
        // Gói mua trực tiếp hết giờ giữ chỗ thì không còn là đơn đang xử lý.
        await f.OrderAsync(batch.BatchId, customerId, "PendingPayment", now.AddMinutes(1), o =>
        { o.OrderType = "InvoicedSale"; o.SaleReason = "ForfeitResale"; o.DeliverySiteId = farmer.FarmSiteId; o.HoldExpiresAt = now.AddMinutes(-5); });
        using var client = f.Client(customerId, Roles.Customer);

        var page = await Get(client, "/api/preorders?pageSize=1");
        Assert.Equal(4, Int(page, "total"));
        Assert.Equal(2, Int(page, "open"));
        Assert.Equal(2, Int(page, "closed"));
        Assert.Equal([completed.OrderNo], ListFixture.Values(page, "orderNo"));
        Assert.Equal([confirmed.OrderNo, deposited.OrderNo], ListFixture.Values(await Get(client, "/api/preorders?state=Open"), "orderNo"));
        Assert.Equal(2, Int(await Get(client, "/api/preorders?state=Closed"), "total"));
        Assert.Equal([deposited.OrderNo], ListFixture.Values(await Get(client, $"/api/preorders?q={deposited.OrderNo}"), "orderNo"));
        // Lọc theo Lô thì số của tab cũng là của Lô đó.
        var ofBatch = await Get(client, $"/api/preorders?batchCode={otherBatch.BatchCode}");
        Assert.Equal([deposited.OrderNo], ListFixture.Values(ofBatch, "orderNo"));
        Assert.Equal(1, Int(ofBatch, "open"));
        Assert.Equal(0, Int(ofBatch, "closed"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/preorders?state=Unknown")).StatusCode);
    }

    [Fact]
    public async Task Operator_orders_filter_by_status_and_sum_every_page()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var batch = await f.BatchAsync(farmer.OperatorId, "Selling");
        var customerId = await f.CreateUserAsync("Khách", Roles.Customer);
        var now = DateTimeOffset.UtcNow;
        await using var db = f.OpenDb();
        var spec = await db.ProductSpecifications.Select(s => s.OfferRecordId).FirstAsync();
        var orders = new List<SalesOrder>();
        foreach (var (status, crabs) in new[] { ("Confirmed", 5), ("Deposited", 7), ("Cancelled", 100) })
        {
            var order = await f.OrderAsync(batch.BatchId, customerId, status, now.AddMinutes(orders.Count), o => { o.EstimatedValue = crabs * 1000; o.RecipientName = $"Quán {status}"; });
            orders.Add(order);
            await f.SaveAsync(new SalesOrderLine { OrderId = order.OrderId, BatchId = batch.BatchId, SpecId = spec, OrderMode = "Crab", QtyCrabs = crabs, ConvertedCrabs = crabs, CreatedAt = now });
        }
        using var client = farmer.Client(f);

        var page = await Get(client, "/api/operators/me/preorders?status=Confirmed&pageSize=1");
        Assert.Equal([orders[0].OrderNo], ListFixture.Values(page, "orderNo"));
        Assert.Equal(1, Int(page, "total"));
        var summary = page.GetProperty("summary");
        Assert.Equal(3, Int(summary, "orderCount"));
        Assert.Equal(2, Int(summary, "holdingCount"));
        Assert.Equal(12, Int(summary, "holdingCrabs"));
        Assert.Equal(12_000, Int(summary, "holdingValue"));
        Assert.Equal([orders[1].OrderNo], ListFixture.Values(await Get(client, $"/api/operators/me/preorders?q={orders[1].OrderNo}"), "orderNo"));
        Assert.Equal([orders[2].OrderNo], ListFixture.Values(await Get(client, "/api/operators/me/preorders?q=quan%20cancel"), "orderNo"));
    }
}
