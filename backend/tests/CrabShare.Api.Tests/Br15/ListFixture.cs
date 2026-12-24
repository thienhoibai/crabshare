using System.Text.Json;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// CSDL cho các test danh sách (phân trang, tìm kiếm, số tổng). Danh sách chỉ đọc, nên dữ liệu được ghi thẳng vào bảng và
/// tắt ràng buộc khoá ngoại, CHECK: không phải chạy hết quy trình gọi vốn, mua cua, giao hàng chỉ để có vài dòng.
/// </summary>
public class ListFixture : Br15Fixture, IAsyncLifetime
{
    public new async Task InitializeAsync()
    {
        await base.InitializeAsync();
        await using var db = OpenDb();
        await db.Database.ExecuteSqlRawAsync("EXEC sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL'");
    }

    /// <summary>Chuỗi duy nhất để một test chỉ tìm ra dữ liệu của chính nó.</summary>
    public string Token(string prefix = "T") => $"{prefix}{Next():D4}{Random.Shared.Next(100000, 999999)}";

    public async Task<Batch> BatchAsync(long operatorId, string status, string? code = null, Action<Batch>? edit = null)
    {
        var now = DateTimeOffset.UtcNow;
        code ??= Token("B");
        var batch = new Batch
        {
            BatchCode = code, OperatorId = operatorId, CrabType = "FatteningMudCrab", Title = $"Lô {code}", SeedQuantity = 100, ExpectedOutputKg = 40,
            CycleDays = 30, RestockCutoffDays = 15, MinViableCapital = 5_000_000, TargetCapital = 10_000_000, MaxCapital = 10_000_000,
            MinContribution = 1_000_000, OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
            Status = status, FundingOpenAt = now.AddDays(-10), FundingDeadline = now.AddDays(5), CreatedAt = now, UpdatedAt = now,
            BatchAccount = new BatchAccount { ProviderName = "Sandbox", ProviderAccountNo = "SBX" + code, Status = "Open", OpenedAt = now, CreatedAt = now, UpdatedAt = now },
        };
        edit?.Invoke(batch);
        await using var db = OpenDb();
        db.Batches.Add(batch);
        await db.SaveChangesAsync();
        return batch;
    }

    public async Task<SalesOrder> OrderAsync(long batchId, long customerId, string status, DateTimeOffset? placedAt = null, Action<SalesOrder>? edit = null)
    {
        var now = DateTimeOffset.UtcNow;
        var order = new SalesOrder
        {
            OrderNo = Token("DH"), CustomerId = customerId, BatchId = batchId, OrderType = "PreOrder", Status = status, TotalAmount = 1_000_000,
            DepositAmount = 300_000, DepositRatePct = 30, RecipientName = "Người nhận", RecipientPhone = "0900000000", ShippingAddress = "Cà Mau",
            PlacedAt = placedAt ?? now, CreatedAt = now, UpdatedAt = now,
        };
        edit?.Invoke(order);
        await using var db = OpenDb();
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    public async Task<CustomerClaim> ClaimAsync(string status, DateTimeOffset dueAt, DateTimeOffset? createdAt = null, long? operatorId = null)
    {
        var batch = await BatchAsync(operatorId ?? (await CreateFarmerAsync(1)).OperatorId, "Selling");
        var order = await OrderAsync(batch.BatchId, AdminId, "Delivered");
        var now = DateTimeOffset.UtcNow;
        await using var db = OpenDb();
        var spec = await db.ProductSpecifications.Select(s => s.OfferRecordId).FirstAsync();
        var line = new SalesOrderLine { OrderId = order.OrderId, BatchId = batch.BatchId, SpecId = spec, OrderMode = "Crab", QtyCrabs = 1, ConvertedCrabs = 1, CreatedAt = now };
        var shipment = new Shipment { ShipmentNo = Token("CH"), OrderId = order.OrderId, TrancheId = order.OrderId, BatchId = batch.BatchId, ScheduledAt = now, Status = "Accepted", CreatedBy = AdminId, CreatedAt = now, UpdatedAt = now };
        db.AddRange(line, shipment);
        await db.SaveChangesAsync();
        var claim = new CustomerClaim
        {
            ClaimNo = Token("KN"), OrderId = order.OrderId, ShipmentId = shipment.DeliveryRecordId, LineId = line.SalesRecordId, ClaimType = "Refund",
            IssueType = "Dead", AffectedCrabs = 1, Description = "Cua chết khi nhận", PhotoUri = "x.jpg", PhotoSha256 = new string('a', 64), Status = status,
            ResponseDueAt = dueAt, CreatedBy = AdminId, CreatedAt = createdAt ?? now, UpdatedAt = now,
        };
        db.Add(claim);
        await db.SaveChangesAsync();
        return claim;
    }

    public async Task<InvestmentContract> ContractAsync(long batchId, long investorId, string status = "Draft")
    {
        var now = DateTimeOffset.UtcNow;
        var contribution = new Contribution { BatchId = batchId, InvestorId = investorId, Amount = 1_000_000, Status = "Confirmed", ReservedAt = now, ExpiresAt = now, CreatedAt = now, UpdatedAt = now };
        await SaveAsync(contribution);
        var contract = new InvestmentContract
        {
            ContractNo = Token("HD"), ContributionId = contribution.ContributionId, DraftHash = new string('0', 64), Status = status,
            SigningMethod = "DigitalSignature", CreatedAt = now, UpdatedAt = now,
        };
        await SaveAsync(contract);
        return contract;
    }

    /// <summary>Số câu lệnh SQL mà một yêu cầu chạy trên CSDL của bộ test này. Dùng để chặn truy vấn lặp theo từng dòng.</summary>
    public async Task<int> CommandsAsync(HttpClient client, string url)
    {
        using var counter = new CommandCounter(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(ConnectionString).InitialCatalog, "Microsoft.AspNetCore.Hosting.HttpRequestIn");
        await GetAsync(client, url);
        return counter.Count;
    }

    /// <summary>Như trên, cho một dịch vụ gọi thẳng (job chạy nền).</summary>
    public async Task<int> CommandsAsync<TService>(Func<TService, Task> work) where TService : notnull
    {
        const string name = "ListFixture.CommandsAsync";
        using var counter = new CommandCounter(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(ConnectionString).InitialCatalog, name);
        await using var scope = Factory.Services.CreateAsyncScope();
        using var activity = new System.Diagnostics.Activity(name).Start();
        await work(scope.ServiceProvider.GetRequiredService<TService>());
        return counter.Count;
    }

    /// <summary>Danh sách nhiều dòng phải chạy cùng số câu lệnh với danh sách một dòng.</summary>
    public async Task AssertConstantAsync(HttpClient client, string one, string many, int manyRows)
    {
        await GetAsync(client, many); // lần đầu có thể nạp bộ nhớ đệm
        var page = await GetAsync(client, many);
        Assert.Equal(manyRows, page.ValueKind == JsonValueKind.Array ? page.GetArrayLength() : page.GetProperty("items").GetArrayLength());
        var few = await CommandsAsync(client, one);
        var all = await CommandsAsync(client, many);
        Assert.True(few > 0, "Bộ đếm câu lệnh SQL không hoạt động.");
        Assert.True(all <= few + 1, $"{many}: {manyRows} dòng chạy {all} câu lệnh, một dòng chỉ {few}.");
    }

    private sealed class CommandCounter : IObserver<System.Diagnostics.DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string database;
        private readonly string operation;
        private readonly List<IDisposable> subscriptions = [];
        private int count;

        public CommandCounter(string database, string operation)
        {
            this.database = database;
            this.operation = operation;
            subscriptions.Add(System.Diagnostics.DiagnosticListener.AllListeners.Subscribe(this));
        }

        public int Count => Volatile.Read(ref count);

        public void OnNext(System.Diagnostics.DiagnosticListener listener)
        {
            if (listener.Name == DbLoggerCategory.Name) subscriptions.Add(listener.Subscribe(this));
        }

        public void OnNext(KeyValuePair<string, object?> e)
        {
            // Job chạy nền dùng chung CSDL; chỉ đếm lệnh chạy trong thao tác đang đo.
            if (e.Key == Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuted.Name
                && e.Value is Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData { Command.Connection: { } connection }
                && connection.Database == database && System.Diagnostics.Activity.Current?.OperationName == operation)
                Interlocked.Increment(ref count);
        }

        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void Dispose() => subscriptions.ForEach(s => s.Dispose());
    }

    public async Task SaveAsync(params object[] rows)
    {
        await using var db = OpenDb();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    public static async Task<JsonElement> GetAsync(HttpClient client, string url) => await Body(await client.GetAsync(url));

    public static List<string> Values(JsonElement page, string property)
        => page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(property).ToString()).ToList();
}
