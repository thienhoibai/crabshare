using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure.Payments;

/// <summary>
/// Chỉ chạy khi dùng ngân hàng giả lập (<c>Payments:Provider = MockBank</c>): mỗi phút báo cho ngân hàng các tài khoản Lô
/// kèm số dư theo đối soát (tiền vào trừ tiền ra đã ghi). Ngân hàng chỉ dùng số này cho tài khoản nó chưa biết, tức các Lô
/// đã có từ trước khi nối ngân hàng (dữ liệu mẫu), để trang ngân hàng hiện đúng số dư; tài khoản mở tại ngân hàng thì nó tự giữ sổ.
/// Tắt bằng <c>Payments:MockBank:SyncAccounts = false</c> hoặc <c>Jobs:Enabled = false</c>.
/// </summary>
public sealed class MockBankAccountSyncJob(IServiceScopeFactory scopes, MockBankPaymentGateway gateway, IOptions<PaymentOptions> options,
    IConfiguration config, ILogger<MockBankAccountSyncJob> log) : BackgroundService
{
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);
    private bool warned;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.MockBank.SyncAccounts || !config.GetValue("Jobs:Enabled", true)) return;
        try
        {
            await Task.Delay(FirstRunDelay, stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do await RunOnceAsync(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // API đang tắt
        }
    }

    /// <summary>Một lượt báo số dư. Để public cho test gọi trực tiếp. Trả về false khi chưa báo được (ngân hàng chưa chạy).</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var accounts = await db.BatchAccounts.AsNoTracking().Select(a => new
            {
                a.ProviderAccountNo,
                a.Batch.BatchCode,
                In = db.ProviderTransactions.Where(t => t.BatchAccountId == a.BatchRecordId && t.Direction == "In").Sum(t => (decimal?)t.Amount) ?? 0,
                Out = db.ProviderTransactions.Where(t => t.BatchAccountId == a.BatchRecordId && t.Direction == "Out").Sum(t => (decimal?)t.Amount) ?? 0,
            }).ToListAsync(ct);
            if (accounts.Count > 0)
                await gateway.SyncAccountsAsync(accounts.Select(a => new MockBankAccountBalance(a.ProviderAccountNo, a.BatchCode, (long)(a.In - a.Out))).ToList(), ct);
            warned = false;
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (!warned) log.LogWarning("Chưa báo được số dư tài khoản Lô cho ngân hàng giả lập, sẽ thử lại: {Error}", e.Message);
            warned = true;
            return false;
        }
    }
}

/// <summary>Một tài khoản Lô và số dư theo đối soát của CrabShare, nguyên đồng.</summary>
public sealed record MockBankAccountBalance(string AccountNo, string BatchCode, long Balance);
