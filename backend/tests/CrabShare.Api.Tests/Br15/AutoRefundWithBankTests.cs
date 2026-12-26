using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Payments;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Ngân hàng giả lập nhận lệnh chi rồi đường truyền đứt: CrabShare không đọc được câu trả lời và giao dịch CSDL bị huỷ.</summary>
public sealed class LostAnswerBankFixture : MockBankFixture
{
    public int PayoutAnswersToLose;

    protected override void ConfigureMore(IWebHostBuilder builder) => builder.ConfigureTestServices(services => services
        .AddHttpClient(MockBankPaymentGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new LosesAnswers(this)));

    private sealed class LosesAnswers(LostAnswerBankFixture f) : DelegatingHandler(f.Bank.GetTestServer().CreateHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if (request.RequestUri!.AbsolutePath != "/api/v1/payouts" || f.PayoutAnswersToLose == 0) return response;
            f.PayoutAnswersToLose--;
            response.Dispose();
            throw new IOException("Mất kết nối khi đọc câu trả lời.");
        }
    }
}

[Trait("Category", "Database")]
public sealed class AutoRefundWithBankTests(LostAnswerBankFixture f) : IClassFixture<LostAnswerBankFixture>
{
    public enum BankBeforeResend { StillWaiting, PaidNotReported, PaidAndReported }

    private async Task SendRefundsAsync()
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CancelledBatchRefundService>().RunAsync(CancellationToken.None);
    }

    /// <summary>Lần gửi đầu lỗi sau khi ngân hàng đã nhận lệnh. Lệnh còn Created nên lượt sau gửi lại, nhưng ngân hàng chỉ chi đúng một lần.</summary>
    [Theory]
    [InlineData(BankBeforeResend.StillWaiting)]
    [InlineData(BankBeforeResend.PaidNotReported)]
    [InlineData(BankBeforeResend.PaidAndReported)]
    public async Task Refund_sent_again_after_a_lost_answer_is_paid_once(BankBeforeResend bank)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 3_000_000);
        Assert.Equal("Cancelled", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));   // chưa đủ vốn tối thiểu
        await using var db = f.OpenDb();
        var refund = await db.PaymentInstructions.AsNoTracking().Include(i => i.BatchAccount).SingleAsync(i => i.BatchAccount.BatchId == batch.BatchId);
        Task<string> StatusAsync() => db.PaymentInstructions.Where(i => i.PaymentRecordId == refund.PaymentRecordId).Select(i => i.Status).SingleAsync();

        f.PayoutAnswersToLose = 1;
        await SendRefundsAsync();
        Assert.Equal(0, f.PayoutAnswersToLose);
        Assert.Equal("Created", await StatusAsync());

        f.Clock.Advance(4);
        if (bank == BankBeforeResend.PaidNotReported) f.Ledger.RunDue();
        if (bank == BankBeforeResend.PaidAndReported) await f.RunBankAsync();
        await SendRefundsAsync();
        Assert.Equal(bank == BankBeforeResend.StillWaiting ? "Sent" : "Succeeded", await StatusAsync());
        await f.RunBankAsync(4);
        await SendRefundsAsync();
        await f.RunBankAsync(4);

        Assert.Equal("Succeeded", await StatusAsync());
        Assert.Equal("Refunded", await db.Contributions.Where(c => c.BatchId == batch.BatchId).Select(c => c.Status).SingleAsync());
        Assert.Equal(3_000_000, Assert.Single(await db.ProviderTransactions.Where(t => t.InstructionId == refund.PaymentRecordId).ToListAsync()).Amount);
        Assert.Single((await f.BankStateAsync()).GetProperty("transactions").EnumerateArray(),
            t => t.GetProperty("accountNo").GetString() == refund.BatchAccount.ProviderAccountNo && t.GetProperty("direction").GetString() == "Out");
    }
}
