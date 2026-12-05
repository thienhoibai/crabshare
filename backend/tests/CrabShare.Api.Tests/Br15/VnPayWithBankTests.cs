using System.Globalization;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Payments.VnPay;
using CrabShare.MockBank;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Cấu hình đúng như hệ thống chạy thật: tiền VÀO Lô đi qua Cổng thanh toán VNPAY (đóng thế bằng kết quả tự ký), tiền RA đi qua
/// ngân hàng giả lập bên ngoài. Ngân hàng không tự "chuyển khoản" thay người trả.
/// </summary>
public sealed class VnPayBankFixture : MockBankFixture
{
    public const string TmnCode = "CRABTEST";
    public const string VnPaySecret = "SECRETKEYFORTESTSONLY0123456789AB";

    protected override bool RegisterPaymentIntents => false;

    protected override void ConfigureMore(IWebHostBuilder builder) => builder
        .UseSetting("Payments:VnPay:TmnCode", TmnCode).UseSetting("Payments:VnPay:HashSecret", VnPaySecret);
}

[Trait("Category", "Database")]
public sealed class VnPayWithBankTests(VnPayBankFixture f) : IClassFixture<VnPayBankFixture>
{
    private const long Target = 200 * Br15Scenario.CostPerCrab; // 100.000.200 đ

    private sealed record Pending(HttpClient Client, long ContributionId, long PaymentRequestId, string Reference, long Amount);

    private async Task<Pending> ReserveAsync(string batchCode, decimal pct)
    {
        var userId = await f.CreateUserAsync("Nhà đầu tư VNPay", Roles.Investor);
        var client = f.Client(userId, Roles.Investor, Roles.Customer);
        var disclosure = await Br15Fixture.Body(await client.GetAsync("/api/risk-disclosures/active"));
        await Br15Fixture.Body(await client.PostAsJsonAsync("/api/risk-acknowledgements",
            new { riskDisclosureId = disclosure.GetProperty("riskDisclosureId").GetInt64(), scrolledToEnd = true }));
        var reserved = await Br15Fixture.Body(await client.PostAsJsonAsync($"/api/batches/{batchCode}/contributions", new { pct }));
        var contributionId = reserved.GetProperty("contributionId").GetInt64();
        // BR-072: khoản góp chỉ xác nhận khi đủ tiền và đủ chữ ký, nên lập sẵn hợp đồng đủ hai chữ ký
        await using (var db = f.OpenDb())
            await SignedContractSeed.AddFullySignedAsync(db, contributionId);
        var payment = await Br15Fixture.Body(await client.PostAsync($"/api/contributions/{contributionId}/payment-requests", null));
        return new Pending(client, contributionId, payment.GetProperty("paymentRequestId").GetInt64(),
            payment.GetProperty("referenceCode").GetString()!, payment.GetProperty("amount").GetInt64());
    }

    private static async Task<string> TxnRefAsync(Pending pending)
        => (await Br15Fixture.Body(await pending.Client.PostAsJsonAsync("/api/payments/vnpay/url", new { referenceCode = pending.Reference })))
            .GetProperty("txnRef").GetString()!;

    /// <summary>Kết quả thành công mà VNPAY gửi về, ký bằng khoá của merchant.</summary>
    private static string Callback(string txnRef, long amount, string transactionNo)
    {
        var parameters = new Dictionary<string, string>
        {
            ["vnp_Amount"] = (amount * 100).ToString(CultureInfo.InvariantCulture), ["vnp_BankCode"] = "NCB", ["vnp_BankTranNo"] = $"VNP{transactionNo}",
            ["vnp_CardType"] = "ATM", ["vnp_OrderInfo"] = "Thanh toan " + txnRef[..^6],
            ["vnp_PayDate"] = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["vnp_ResponseCode"] = "00", ["vnp_TmnCode"] = VnPayBankFixture.TmnCode, ["vnp_TransactionNo"] = transactionNo,
            ["vnp_TransactionStatus"] = "00", ["vnp_TxnRef"] = txnRef,
        };
        var data = VnPaySignature.BuildData(parameters);
        return $"{data}&vnp_SecureHash={VnPaySignature.Sign(VnPayBankFixture.VnPaySecret, data)}";
    }

    private async Task<string> IpnAsync(string callback)
        => (await Br15Fixture.Body(await f.Factory.CreateClient().GetAsync($"/api/webhooks/vnpay-ipn?{callback}"))).GetProperty("RspCode").GetString()!;

    private static string NewTransactionNo() => Random.Shared.NextInt64(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task Money_comes_in_through_vnpay_and_goes_out_through_the_bank_with_both_ledgers_in_step()
    {
        // ---------- Duyệt Lô: ngân hàng mở tài khoản của Lô ----------
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        string accountNo;
        long accountId;
        await using (var db = f.OpenDb())
        {
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId);
            (accountNo, accountId) = (account.ProviderAccountNo, account.BatchRecordId);
        }
        Assert.StartsWith("MB", accountNo);

        // ---------- Tiền vào: ngân hàng không tự chuyển; người trả đi qua VNPAY ----------
        var a = await ReserveAsync(batch.Code, 60m);
        var b = await ReserveAsync(batch.Code, 40m);
        await f.RunBankAsync(120); // quá mọi độ trễ tự động của ngân hàng: không có gì xảy ra
        Assert.Empty((await f.BankStateAsync()).GetProperty("intents").EnumerateArray());
        Assert.Equal("Pending", (await Br15Fixture.Body(await a.Client.GetAsync($"/api/payment-requests/{a.PaymentRequestId}"))).GetProperty("status").GetString());
        Assert.Equal(0, f.Ledger.BalanceOf(accountNo));

        var callbackA = Callback(await TxnRefAsync(a), a.Amount, NewTransactionNo());
        Assert.Equal("00", await IpnAsync(callbackA));
        Assert.Equal("02", await IpnAsync(callbackA)); // VNPAY gọi lại: đã ghi rồi
        var shownB = await Br15Fixture.Body(await f.Factory.CreateClient().GetAsync(
            $"/api/payments/vnpay/return?{Callback(await TxnRefAsync(b), b.Amount, NewTransactionNo())}"));
        Assert.True(shownB.GetProperty("paid").GetBoolean());

        await using (var db = f.OpenDb())
        {
            Assert.Equal(["Confirmed", "Confirmed"], await db.Contributions.Where(c => c.BatchId == batch.BatchId).Select(c => c.Status).ToListAsync());
            var incoming = await db.ProviderTransactions.Where(t => t.BatchAccountId == accountId && t.Direction == "In").ToListAsync();
            Assert.Equal(2, incoming.Count);
            Assert.All(incoming, t => Assert.StartsWith("VNP", t.ProviderTxnId));
            Assert.Equal(Target, (long)incoming.Sum(t => t.Amount));
        }
        // Ngân hàng được báo có đúng một lần cho mỗi giao dịch VNPAY, và không báo ngược về CrabShare
        Assert.Equal(Target, f.Ledger.BalanceOf(accountNo));
        var state = await f.BankStateAsync();
        var credits = state.GetProperty("transactions").EnumerateArray().Where(t => t.GetProperty("accountNo").GetString() == accountNo).ToList();
        Assert.Equal(2, credits.Count);
        Assert.All(credits, t => Assert.Equal("Cổng thanh toán VNPAY", t.GetProperty("counterparty").GetString()));
        Assert.DoesNotContain(state.GetProperty("deliveries").EnumerateArray(), d => d.GetProperty("body").GetString()!.Contains(accountNo));

        // ---------- Tiền ra: một khoản trả trùng qua VNPAY được hoàn bằng lệnh chi qua ngân hàng ----------
        Assert.Equal("00", await IpnAsync(Callback(await TxnRefAsyncAfterPaid(a), a.Amount, NewTransactionNo())));
        long refundId;
        await using (var db = f.OpenDb())
            refundId = await db.PaymentInstructions.Where(i => i.ContributionId == a.ContributionId && i.InstructionType == "Refund")
                .Select(i => i.PaymentRecordId).SingleAsync();
        Assert.Equal(Target + a.Amount, f.Ledger.BalanceOf(accountNo));

        using var admin = f.Admin();
        var sent = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{refundId}/send", null));
        Assert.Equal("Sent", sent.GetProperty("status").GetString());
        await f.RunBankAsync(3.5);

        await using (var db = f.OpenDb())
        {
            Assert.Equal("Succeeded", await db.PaymentInstructions.Where(i => i.PaymentRecordId == refundId).Select(i => i.Status).SingleAsync());
            var outgoing = await db.ProviderTransactions.SingleAsync(t => t.InstructionId == refundId);
            Assert.StartsWith("MBO-", outgoing.ProviderTxnId);
            Assert.Equal(a.Amount, (long)outgoing.Amount);
        }
        Assert.Equal(Target, f.Ledger.BalanceOf(accountNo)); // sổ ngân hàng khớp sổ CrabShare tới từng đồng
    }

    /// <summary>
    /// Yêu cầu đã Paid thì không tạo URL mới được nữa; khoản trả trùng ngoài đời là người trả dùng lại trang VNPAY đã mở,
    /// nên ở đây dựng mã vnp_TxnRef cùng dạng (mã đối chiếu + 6 chữ số) cho một giao dịch VNPAY mới.
    /// </summary>
    private static Task<string> TxnRefAsyncAfterPaid(Pending pending) => Task.FromResult(pending.Reference + "235959");
}
