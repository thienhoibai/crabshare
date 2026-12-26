using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Tests.Br15;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

/// <summary>Giữ lại mọi thư đã gửi thay vì đưa vào hàng đợi SMTP.</summary>
public sealed class KeptMail : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

public sealed class SignFirstFixture : Br15Fixture
{
    public KeptMail Mail { get; } = new();
    protected override void Configure(IWebHostBuilder builder) => builder.ConfigureTestServices(s => s.AddSingleton<IEmailSender>(Mail));
}

/// <summary>Lô mới: nhà đầu tư ký trước, trả tiền sau, người nuôi ký cuối khi tiền đã về. Lô cũ giữ cách cũ.</summary>
[Trait("Category", "Database")]
public sealed class SignFirstDatabaseTests(SignFirstFixture f) : IClassFixture<SignFirstFixture>
{
    private const long Amount = 12_000_000;

    private sealed record Hold(Br15Scenario.BatchHandle Batch, HttpClient Investor, HttpClient Owner, long ContributionId);

    /// <summary>Một nhà đầu tư vừa giữ chỗ ở một Lô riêng. <paramref name="noPreorders"/>: Lô mở được mà không cần đơn đặt trước.</summary>
    private async Task<Hold> HoldAsync(bool legacy = false, bool noPreorders = false)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: noPreorders, legacyFunding: legacy);
        var (_, investor) = await Br15Scenario.FundingInvestorAsync(f);
        var reserved = await Br15Fixture.Body(await investor.PostAsJsonAsync($"/api/batches/{batch.Code}/contributions", new { amount = Amount }));
        return new Hold(batch, investor, batch.Farmer.Client(f), reserved.GetProperty("contributionId").GetInt64());
    }

    private static async Task<long> DraftAsync(Hold hold)
        => (await Br15Fixture.Body(await hold.Investor.PostAsync($"/api/contributions/{hold.ContributionId}/contract", null)))
            .GetProperty("contractId").GetInt64();

    private static Task<HttpResponseMessage> SignAsync(HttpClient client, long contractId) => client.PostAsync($"/api/contracts/{contractId}/sign", null);

    private static Task<HttpResponseMessage> RequestPaymentAsync(Hold hold)
        => hold.Investor.PostAsync($"/api/contributions/{hold.ContributionId}/payment-requests", null);

    private static async Task<JsonElement> ContractAsync(HttpClient client, long contractId)
        => await Br15Fixture.Body(await client.GetAsync($"/api/contracts/{contractId}"));

    /// <summary>Dòng của hợp đồng trong danh sách của người nuôi.</summary>
    private static async Task<JsonElement> OperatorRowAsync(Hold hold, long contractId)
        => (await Br15Fixture.Body(await hold.Owner.GetAsync("/api/operator/contracts"))).EnumerateArray()
            .Single(c => c.GetProperty("contractId").GetInt64() == contractId);

    /// <summary>Khoản góp như nhà đầu tư thấy ở danh sách của mình; màn góp vốn của Lô phải báo giống hệt khi khoản còn giữ chỗ.</summary>
    private static async Task<JsonElement> ContributionAsync(Hold hold)
    {
        var mine = (await Br15Fixture.Body(await hold.Investor.GetAsync("/api/me/contributions"))).EnumerateArray().Single();
        var active = (await Br15Fixture.Body(await hold.Investor.GetAsync($"/api/funding/batches/{hold.Batch.Code}"))).GetProperty("myActiveReservation");
        if (mine.GetProperty("status").GetString() == "Reserved") Assert.Equal(mine.GetRawText(), active.GetRawText());
        return mine;
    }

    private static bool Flag(JsonElement body, string name) => body.GetProperty(name).GetBoolean();

    private static bool IsNull(JsonElement body, string name) => body.GetProperty(name).ValueKind == JsonValueKind.Null;

    private static async Task<string> RejectedAsync(HttpResponseMessage response, string code, HttpStatusCode status = HttpStatusCode.UnprocessableEntity)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
        return body.RootElement.GetProperty("detail").GetString()!;
    }

    private async Task<Contribution> RowAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return await db.Contributions.AsNoTracking().SingleAsync(c => c.ContributionId == hold.ContributionId);
    }

    private async Task<string> ContractStatusAsync(long contractId)
    {
        await using var db = f.OpenDb();
        return await db.InvestmentContracts.Where(c => c.ContractRecordId == contractId).Select(c => c.Status).SingleAsync();
    }

    private async Task<int> RefundsAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return await db.PaymentInstructions.CountAsync(i => i.ContributionId == hold.ContributionId && i.InstructionType == "Refund" && i.Amount == Amount);
    }

    /// <summary>Đồng hồ 30 phút của khoản giữ chỗ (và mã chuyển khoản của nó) vừa hết.</summary>
    private async Task LapseAsync(Hold hold)
    {
        var end = DateTimeOffset.UtcNow.AddSeconds(-1);
        await using var db = f.OpenDb();
        await db.Contributions.Where(c => c.ContributionId == hold.ContributionId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, end));
        await db.PaymentRequests.Where(r => r.ContributionId == hold.ContributionId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, end));
    }

    private sealed class LaterClock(TimeSpan later) : TimeProvider { public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + later; }

    /// <summary>Chạy job hết hạn giữ chỗ như thể đã qua thêm <paramref name="later"/>.</summary>
    private async Task RunExpiryAsync(TimeSpan later = default)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await ActivatorUtilities.CreateInstance<FundingCloseService>(scope.ServiceProvider, new LaterClock(later))
            .ExpireReservationsAsync(CancellationToken.None);
    }

    private static MultipartFormDataContent Scan()
    {
        var file = new ByteArrayContent("%PDF-1.4\n% ban quet hop dong ky tay hai ben\n%%EOF\n"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", "ban-quet.pdf" }, { new StringContent("true"), "confirmedBothSigned" } };
    }

    /// <summary>Admin nhận bản giấy đã đủ chữ ký hai bên.</summary>
    private async Task AcceptPaperAsync(long contractId)
    {
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsync($"/api/contracts/{contractId}/offline-upload", Scan()));
    }

    // ---------- Thứ tự ký, trả tiền, ký ----------

    [Fact]
    public async Task Payment_code_is_refused_until_the_investor_signs()
    {
        var hold = await HoldAsync();
        Assert.Equal("Bạn cần ký hợp đồng trước khi chuyển khoản.", await RejectedAsync(await RequestPaymentAsync(hold), "contribution.sign_first"));
        var contractId = await DraftAsync(hold);
        await RejectedAsync(await RequestPaymentAsync(hold), "contribution.sign_first");
        await using (var db = f.OpenDb())
            Assert.False(await db.PaymentRequests.AnyAsync(r => r.ContributionId == hold.ContributionId));
        Assert.False(Flag(await ContributionAsync(hold), "investorSigned"));

        await Br15Fixture.Body(await SignAsync(hold.Investor, contractId));

        Assert.True(Flag(await ContributionAsync(hold), "investorSigned"));
        Assert.Equal(HttpStatusCode.Created, (await RequestPaymentAsync(hold)).StatusCode);
    }

    [Fact]
    public async Task Operator_signs_last_once_the_money_is_in()
    {
        var hold = await HoldAsync();
        var contractId = await DraftAsync(hold);

        // Chưa ai ký: người nuôi không ký trước được, danh sách báo đang chờ nhà đầu tư.
        var draft = await ContractAsync(hold.Owner, contractId);
        Assert.False(Flag(draft, "canSign"));
        Assert.False(Flag(draft, "awaitingPayment"));
        Assert.Equal("Investor", draft.GetProperty("nextSigner").GetString());
        Assert.Equal("Investor", (await OperatorRowAsync(hold, contractId)).GetProperty("nextSigner").GetString());
        await RejectedAsync(await SignAsync(hold.Owner, contractId), "contract.payment_pending");

        // Nhà đầu tư đã ký, tiền chưa về.
        await Br15Fixture.Body(await SignAsync(hold.Investor, contractId));
        var waiting = await ContractAsync(hold.Owner, contractId);
        Assert.False(Flag(waiting, "canSign"));
        Assert.True(Flag(waiting, "awaitingPayment"));
        Assert.True(Flag(await OperatorRowAsync(hold, contractId), "awaitingPayment"));
        await RejectedAsync(await SignAsync(hold.Owner, contractId), "contract.payment_pending");
        await using (var db = f.OpenDb())
            Assert.False(await db.UserNotifications.AnyAsync(n => n.UserId == hold.Batch.Farmer.UserId && n.Link == $"/operator/contract?id={contractId}"));

        // Tiền về: khoản vẫn giữ chỗ, tới lượt người nuôi.
        await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId));
        var paid = await RowAsync(hold);
        Assert.Equal("Reserved", paid.Status);
        Assert.NotNull(paid.PaidAt);
        var mine = await ContributionAsync(hold);
        Assert.Equal(paid.PaidAt, mine.GetProperty("paidAt").GetDateTimeOffset());
        Assert.Equal(paid.PaidAt.Value.AddHours(24), mine.GetProperty("operatorSignDueAt").GetDateTimeOffset());
        Assert.False(Flag(mine, "canWithdraw"));
        var ready = await ContractAsync(hold.Owner, contractId);
        Assert.True(Flag(ready, "canSign"));
        Assert.False(Flag(ready, "awaitingPayment"));
        Assert.False(Flag(await OperatorRowAsync(hold, contractId), "awaitingPayment"));

        await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));

        var confirmed = await RowAsync(hold);
        Assert.Equal("Confirmed", confirmed.Status);
        Assert.Equal(paid.PaidAt, confirmed.PaidAt);
        Assert.True(IsNull(await ContributionAsync(hold), "operatorSignDueAt"));
    }

    /// <summary>Thêm một nhà đầu tư giữ chỗ ở cùng Lô.</summary>
    private async Task<Hold> JoinAsync(Hold first)
    {
        var (_, investor) = await Br15Scenario.FundingInvestorAsync(f);
        var reserved = await Br15Fixture.Body(await investor.PostAsJsonAsync($"/api/batches/{first.Batch.Code}/contributions", new { amount = Amount }));
        return first with { Investor = investor, ContributionId = reserved.GetProperty("contributionId").GetInt64() };
    }

    [Fact]
    public async Task Operator_list_puts_contracts_waiting_for_the_investor_below_those_ready_to_sign()
    {
        var first = await HoldAsync();
        var ready = await Br15Scenario.SignAsInvestorAsync(first.Investor, first.ContributionId);
        await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(first.Investor, first.ContributionId));
        var unsigned = await DraftAsync(await JoinAsync(first));
        var second = await JoinAsync(first);
        var unpaid = await Br15Scenario.SignAsInvestorAsync(second.Investor, second.ContributionId);

        var list = await Br15Fixture.Body(await first.Owner.GetAsync("/api/operator/contracts"));

        // Chờ nhà đầu tư ký hay chờ chuyển tiền là cùng một nhóm, mới hơn đứng trước.
        Assert.Equal([ready, unpaid, unsigned], list.EnumerateArray().Select(c => c.GetProperty("contractId").GetInt64()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Investor_signing_twice_is_told_the_real_next_step(bool legacy)
    {
        const string waitForOperator = "Bạn đã ký hợp đồng này, đang chờ người nuôi ký.";
        var hold = await HoldAsync(legacy);
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);

        Assert.Equal(legacy ? waitForOperator : "Bạn đã ký hợp đồng này. Bước tiếp theo là chuyển khoản.",
            await RejectedAsync(await SignAsync(hold.Investor, contractId), "contract.already_signed", HttpStatusCode.Conflict));

        await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId));
        Assert.Equal(waitForOperator,
            await RejectedAsync(await SignAsync(hold.Investor, contractId), "contract.already_signed", HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Signed_hold_that_is_never_paid_expires_with_its_contract()
    {
        var hold = await HoldAsync();
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);
        await LapseAsync(hold);

        // Hết giờ mà job chưa chạy: không trả lại mã cũ, không ai ký được nữa.
        await RejectedAsync(await RequestPaymentAsync(hold), "contribution.not_payable");
        Assert.False(Flag(await ContractAsync(hold.Owner, contractId), "awaitingPayment"));
        Assert.False(Flag(await OperatorRowAsync(hold, contractId), "awaitingPayment"));

        await RunExpiryAsync();

        Assert.Equal("Expired", (await RowAsync(hold)).Status);
        Assert.Equal("Void", await ContractStatusAsync(contractId));
        await RejectedAsync(await RequestPaymentAsync(hold), "contribution.not_payable");
    }

    [Fact]
    public async Task Legacy_batch_keeps_paying_and_signing_in_any_order()
    {
        var hold = await HoldAsync(legacy: true);
        var payment = await RequestPaymentAsync(hold);
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);
        var contractId = await DraftAsync(hold);
        var draft = await ContractAsync(hold.Owner, contractId);
        Assert.True(Flag(draft, "canSign"));
        Assert.True(IsNull(draft, "nextSigner"));
        Assert.True(IsNull(await OperatorRowAsync(hold, contractId), "nextSigner"));
        await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));

        await Br15Scenario.PayAsync(f, (await Br15Fixture.Body(payment)).GetProperty("referenceCode").GetString()!);

        // Giờ tiền về được ghi, nhưng Lô cũ không có hạn ký của người nuôi.
        Assert.NotNull((await RowAsync(hold)).PaidAt);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-30));
        var mine = await ContributionAsync(hold);
        Assert.False(Flag(mine, "investorSigned"));
        Assert.True(IsNull(mine, "operatorSignDueAt"));
        Assert.False(Flag(mine, "canWithdraw"));

        await Br15Fixture.Body(await SignAsync(hold.Investor, contractId));
        Assert.Equal("Confirmed", (await RowAsync(hold)).Status);
    }

    [Fact]
    public async Task Legacy_operator_is_still_told_to_sign_when_the_investor_signs_unpaid()
    {
        var hold = await HoldAsync(legacy: true);
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);

        var contract = await ContractAsync(hold.Owner, contractId);
        Assert.True(Flag(contract, "canSign"));
        Assert.False(Flag(contract, "awaitingPayment"));
        Assert.False(Flag(await OperatorRowAsync(hold, contractId), "awaitingPayment"));
        await using var db = f.OpenDb();
        Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == hold.Batch.Farmer.UserId && n.Link == $"/operator/contract?id={contractId}"));
    }

    // ---------- Hạn ký của người nuôi ----------

    private async Task ShiftPaidAtAsync(Hold hold, TimeSpan by)
    {
        await using var db = f.OpenDb();
        var row = await db.Contributions.SingleAsync(c => c.ContributionId == hold.ContributionId);
        row.PaidAt += by;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Investor_can_withdraw_only_after_the_operator_misses_24_hours()
    {
        var hold = await HoldAsync();
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId));

        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-23 * 60 - 55));
        Assert.False(Flag(await ContributionAsync(hold), "canWithdraw"));
        Assert.False(Flag(await ContractAsync(hold.Investor, contractId), "canWithdraw"));
        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-6));
        Assert.True(Flag(await ContributionAsync(hold), "canWithdraw"));
        // Trang hợp đồng cũng mời rút lại, chỉ với nhà đầu tư.
        Assert.True(Flag(await ContractAsync(hold.Investor, contractId), "canWithdraw"));
        Assert.False(Flag(await ContractAsync(hold.Owner, contractId), "canWithdraw"));

        // Nhà đầu tư không rút thì vẫn giữ chỗ, người nuôi ký muộn vẫn được.
        await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));
        var mine = await ContributionAsync(hold);
        Assert.Equal("Confirmed", mine.GetProperty("status").GetString());
        Assert.False(Flag(mine, "canWithdraw"));
    }

    [Fact]
    public async Task Funding_deadline_cuts_the_operators_24_hours_short()
    {
        var hold = await HoldAsync();
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.FundingDeadline, DateTimeOffset.UtcNow.AddHours(3)));
        await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId));

        var mine = await ContributionAsync(hold);

        await using var check = f.OpenDb();
        var deadline = await check.Batches.Where(b => b.BatchId == hold.Batch.BatchId).Select(b => b.FundingDeadline).SingleAsync();
        Assert.Equal(deadline, mine.GetProperty("operatorSignDueAt").GetDateTimeOffset());
        Assert.Equal(deadline, mine.GetProperty("expiresAt").GetDateTimeOffset());
    }

    // ---------- Bản ký giấy ----------

    [Fact]
    public async Task Scan_counts_as_a_signature_only_after_admin_accepts_it()
    {
        var hold = await HoldAsync();
        var contractId = await DraftAsync(hold);
        await Br15Fixture.Body(await hold.Investor.PostAsync($"/api/contracts/{contractId}/scan", Scan()));
        await RejectedAsync(await RequestPaymentAsync(hold), "contribution.sign_first");
        Assert.False(Flag(await ContributionAsync(hold), "investorSigned"));

        using (var admin = f.Admin())
            await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/contracts/{contractId}/scan/approve", new { confirmedBothSigned = true }));
        Assert.True(Flag(await ContributionAsync(hold), "investorSigned"));
        Assert.False(Flag(await ContractAsync(hold.Owner, contractId), "awaitingPayment"));

        await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId));

        var row = await RowAsync(hold);
        Assert.Equal("Confirmed", row.Status);
        Assert.NotNull(row.PaidAt);
    }

    /// <summary>Đã ký số rồi mới có bản quét: hợp đồng chờ Admin chứ không chờ tiền, còn chữ ký số thì vẫn cho nhà đầu tư chuyển khoản.</summary>
    [Fact]
    public async Task Scan_on_a_signed_contract_waits_for_admin_not_for_money()
    {
        var hold = await HoldAsync();
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        await UploadScanAsync(hold, contractId);

        Assert.False(Flag(await ContractAsync(hold.Investor, contractId), "awaitingPayment"));
        var row = await OperatorRowAsync(hold, contractId);
        Assert.False(Flag(row, "awaitingPayment"));
        Assert.Equal("AwaitingOther", row.GetProperty("group").GetString());
        Assert.True(Flag(await ContributionAsync(hold), "investorSigned"));
        Assert.Equal(HttpStatusCode.Created, (await RequestPaymentAsync(hold)).StatusCode);

        await RejectScanAsync(contractId);
        Assert.True(Flag(await ContractAsync(hold.Investor, contractId), "awaitingPayment"));
    }

    [Theory]
    [InlineData(false, "Void")]
    [InlineData(true, "FullySigned")]
    public async Task Accepted_paper_contract_without_money_is_void_only_on_a_new_batch(bool legacy, string status)
    {
        var hold = await HoldAsync(legacy);
        var contractId = await DraftAsync(hold);
        await AcceptPaperAsync(contractId);
        await LapseAsync(hold);

        await RunExpiryAsync();

        Assert.Equal("Expired", (await RowAsync(hold)).Status);
        Assert.Equal(status, await ContractStatusAsync(contractId));
    }

    /// <summary>Nhà đầu tư huỷ giữ chỗ, hoặc người nuôi huỷ Lô: hợp đồng đủ chữ ký mà chưa có tiền không được sống sót ở Lô mới.</summary>
    [Theory]
    [InlineData(false, false, "Void")]
    [InlineData(false, true, "Void")]
    [InlineData(true, false, "FullySigned")]
    [InlineData(true, true, "FullySigned")]
    public async Task Cancelling_an_unpaid_hold_voids_its_paper_contract_only_on_a_new_batch(bool legacy, bool byOperator, string status)
    {
        var hold = await HoldAsync(legacy);
        var contractId = await DraftAsync(hold);
        await AcceptPaperAsync(contractId);

        if (byOperator) await Br15Fixture.Body(await CancelBatchAsync(hold));
        else Assert.Equal(HttpStatusCode.NoContent, (await hold.Investor.DeleteAsync($"/api/contributions/{hold.ContributionId}")).StatusCode);

        Assert.Equal("Expired", (await RowAsync(hold)).Status);
        Assert.Equal(status, await ContractStatusAsync(contractId));
    }

    private static Task<HttpResponseMessage> CancelBatchAsync(Hold hold)
        => hold.Owner.PostAsJsonAsync($"/api/batches/{hold.Batch.Code}/cancel", new { reason = "Trại gặp sự cố" });

    /// <summary>Đã có khoản góp được xác nhận thì người nuôi không huỷ được Lô, nên hợp đồng của khoản đó và của người khác giữ nguyên.</summary>
    [Fact]
    public async Task Confirmed_contribution_keeps_its_contract_when_the_operator_tries_to_cancel_the_batch()
    {
        var confirmed = await HoldAsync();
        var contractId = await DraftAsync(confirmed);
        await AcceptPaperAsync(contractId);
        await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(confirmed.Investor, confirmed.ContributionId));
        var unpaid = await JoinAsync(confirmed);
        var unpaidContract = await DraftAsync(unpaid);
        await AcceptPaperAsync(unpaidContract);

        await RejectedAsync(await CancelBatchAsync(confirmed), "batch.has_confirmed_capital");

        Assert.Equal("Confirmed", (await RowAsync(confirmed)).Status);
        Assert.Equal("FullySigned", await ContractStatusAsync(contractId));
        Assert.Equal("Reserved", (await RowAsync(unpaid)).Status);
        Assert.Equal("FullySigned", await ContractStatusAsync(unpaidContract));

        // Người chưa trả tiền tự huỷ: chỉ hợp đồng của họ bị huỷ.
        Assert.Equal(HttpStatusCode.NoContent, (await unpaid.Investor.DeleteAsync($"/api/contributions/{unpaid.ContributionId}")).StatusCode);
        Assert.Equal("Void", await ContractStatusAsync(unpaidContract));
        Assert.Equal("FullySigned", await ContractStatusAsync(contractId));
    }

    // ---------- Tiền về cùng lúc với việc khác: khoá audit quyết định thứ tự, thử cả hai ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Money_and_the_end_of_the_hold(bool moneyFirst)
    {
        var hold = await HoldAsync();
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        var reference = await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);

        if (moneyFirst)
        {
            Assert.Equal("Matched", await Br15Scenario.PayAsync(f, reference));
            await RunExpiryAsync(later: TimeSpan.FromMinutes(31));   // đồng hồ giữ chỗ 30 phút đã hết
            var row = await RowAsync(hold);
            Assert.Equal("Reserved", row.Status);
            await using var db = f.OpenDb();
            Assert.Equal(await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId).Select(b => b.FundingDeadline).SingleAsync(), row.ExpiresAt);
            Assert.Equal("InvestorSigned", await ContractStatusAsync(contractId));
            Assert.Equal(0, await RefundsAsync(hold));
        }
        else
        {
            await LapseAsync(hold);
            await RunExpiryAsync();
            Assert.Equal("LatePayment", await Br15Scenario.PayAsync(f, reference));
            var row = await RowAsync(hold);
            Assert.Equal("Expired", row.Status);
            Assert.Null(row.PaidAt);
            Assert.Equal("Void", await ContractStatusAsync(contractId));
            Assert.Equal(1, await RefundsAsync(hold));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Money_and_the_investor_cancelling(bool moneyFirst)
    {
        var hold = await HoldAsync();
        await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        var reference = await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);

        if (moneyFirst) Assert.Equal("Matched", await Br15Scenario.PayAsync(f, reference));
        var cancelled = await hold.Investor.DeleteAsync($"/api/contributions/{hold.ContributionId}");
        if (moneyFirst)
        {
            await RejectedAsync(cancelled, "contribution.not_cancellable");
            Assert.Equal("Reserved", (await RowAsync(hold)).Status);
            Assert.Equal(0, await RefundsAsync(hold));
        }
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
            Assert.Equal("LatePayment", await Br15Scenario.PayAsync(f, reference));
            Assert.Null((await RowAsync(hold)).PaidAt);
            Assert.Equal(1, await RefundsAsync(hold));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Money_and_admin_accepting_the_paper_contract(bool moneyFirst)
    {
        var hold = await HoldAsync();
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        var reference = await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);

        if (moneyFirst) await Br15Scenario.PayAsync(f, reference);
        await AcceptPaperAsync(contractId);
        if (!moneyFirst) await Br15Scenario.PayAsync(f, reference);

        var row = await RowAsync(hold);
        Assert.Equal("Confirmed", row.Status);
        Assert.NotNull(row.PaidAt);
    }

    [Fact]
    public async Task Money_and_the_operators_signature_at_the_same_time()
    {
        var hold = await HoldAsync();
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        var reference = await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);

        var paying = Br15Scenario.PayAsync(f, reference);
        var signing = SignAsync(hold.Owner, contractId);
        await Task.WhenAll(paying, signing);

        Assert.Equal("Matched", await paying);
        if ((await signing).StatusCode != HttpStatusCode.OK)
        {
            // Chữ ký tới trước tiền: bị từ chối và không để lại dấu vết, ký lại thì được.
            await RejectedAsync(await signing, "contract.payment_pending");
            Assert.Equal("InvestorSigned", await ContractStatusAsync(contractId));
            Assert.Equal("Reserved", (await RowAsync(hold)).Status);
            await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));
        }
        Assert.Equal("Confirmed", (await RowAsync(hold)).Status);
        Assert.Equal("FullySigned", await ContractStatusAsync(contractId));
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.EntityType == "contribution" && a.EntityId == hold.ContributionId && a.ActionType == "confirm"));
    }

    // ---------- Nhắc người nuôi ký ----------

    /// <summary>Nhà đầu tư ký rồi chuyển đủ tiền, chờ người nuôi ký. Trả về mã hợp đồng.</summary>
    private async Task<long> SignAndPayAsync(Hold hold)
    {
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        Assert.Equal("Matched", await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId)));
        return contractId;
    }

    /// <summary>Một lượt của job chạy mỗi phút.</summary>
    private Task RunJobAsync() => ActivatorUtilities.CreateInstance<FundingCloseJob>(f.Factory.Services).RunOnceAsync(CancellationToken.None);

    private async Task<int> RemindAsync()
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OperatorSignReminderService>().RunAsync(CancellationToken.None);
    }

    /// <summary>Thông báo về hợp đồng này mà một người đã nhận, cũ trước.</summary>
    private async Task<List<UserNotification>> NoticesAsync(long userId, string link)
    {
        await using var db = f.OpenDb();
        return await db.UserNotifications.AsNoTracking().Where(n => n.UserId == userId && n.Link == link).OrderBy(n => n.UserRecordId).ToListAsync();
    }

    private Task<List<UserNotification>> OperatorNoticesAsync(Hold hold, long contractId)
        => NoticesAsync(hold.Batch.Farmer.UserId, $"/operator/contract?id={contractId}");

    /// <summary>Tin báo quá hạn ký: dẫn tới trang góp vốn, nơi có nút rút lại.</summary>
    private async Task<List<UserNotification>> InvestorNoticesAsync(Hold hold)
        => (await NoticesAsync((await RowAsync(hold)).InvestorId, ContributePage(hold))).Where(n => !n.Title.Contains(Lapsed)).ToList();

    private static string ContributePage(Hold hold) => $"/investor/contribute/{hold.Batch.Code}";

    /// <summary>Có trong tiêu đề của tin báo khoản góp hết hiệu lực, không có trong tin khác.</summary>
    private const string Lapsed = "được hoàn đủ";

    private async Task<List<Alert>> AlertsAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return await db.Alerts.AsNoTracking().Where(a => a.BatchId == hold.Batch.BatchId && a.AlertType == "MilestoneDelay").ToListAsync();
    }

    private async Task<string> ContractNoAsync(long contractId)
    {
        await using var db = f.OpenDb();
        return await db.InvestmentContracts.Where(c => c.ContractRecordId == contractId).Select(c => c.ContractNo).SingleAsync();
    }

    [Fact]
    public async Task Each_reminder_stage_is_sent_once()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);

        // Tin báo tiền về do webhook gửi; job không gửi gì trước mốc 12 giờ.
        await RunJobAsync();
        Assert.Single(await OperatorNoticesAsync(hold, contractId));
        Assert.Equal(0, (await RowAsync(hold)).SignNoticeStage);

        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-11 * 60 - 50));
        await RunJobAsync();
        Assert.Single(await OperatorNoticesAsync(hold, contractId));
        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-15));
        await RunJobAsync();
        await RunJobAsync();
        var both = await OperatorNoticesAsync(hold, contractId);
        Assert.Equal(2, both.Count);
        Assert.Contains("vẫn chờ bạn ký", both[1].Title);
        Assert.Contains(VnTime((await RowAsync(hold)).PaidAt!.Value.AddHours(24)), both[1].Body);
        Assert.Equal(2, (await RowAsync(hold)).SignNoticeStage);
        Assert.Empty(await InvestorNoticesAsync(hold));
        Assert.Empty(await AlertsAsync(hold));

        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-12));
        await RunJobAsync();
        await RunJobAsync();
        Assert.Equal(2, (await OperatorNoticesAsync(hold, contractId)).Count);
        var overdue = Assert.Single(await InvestorNoticesAsync(hold));
        Assert.Contains("chưa ký hợp đồng sau 24 giờ", overdue.Title);
        Assert.Contains("hoàn đủ 100%", overdue.Body);
        var alert = Assert.Single(await AlertsAsync(hold));
        Assert.Equal("Open", alert.Status);
        Assert.Contains(await ContractNoAsync(contractId), alert.Message);
        Assert.Equal(3, (await RowAsync(hold)).SignNoticeStage);
        Assert.Equal("Reserved", (await RowAsync(hold)).Status);
        Assert.True(Flag(await ContributionAsync(hold), "canWithdraw"));
    }

    [Fact]
    public async Task Reminders_stop_once_the_operator_signs()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));

        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-13));
        await RunJobAsync();
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-13));
        await RunJobAsync();

        Assert.Single(await OperatorNoticesAsync(hold, contractId));
        Assert.DoesNotContain(await InvestorNoticesAsync(hold), n => n.Title.Contains("chưa ký"));
        Assert.Empty(await AlertsAsync(hold));
    }

    [Fact]
    public async Task Job_that_slept_for_30_hours_sends_only_the_last_stage()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-30));

        await RunJobAsync();
        await RunJobAsync();

        Assert.DoesNotContain(await OperatorNoticesAsync(hold, contractId), n => n.Title.Contains("vẫn chờ bạn ký"));
        Assert.Single(await InvestorNoticesAsync(hold));
        Assert.Single(await AlertsAsync(hold));
        Assert.Equal(3, (await RowAsync(hold)).SignNoticeStage);
    }

    [Fact]
    public async Task Two_job_runs_at_the_same_time_send_one_message()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-13));

        // Cả hai lượt đều đã thấy khoản này tới mốc trước khi lượt nào ghi được.
        await QueueAsync(RemindAsync, RemindAsync);

        Assert.Single(await OperatorNoticesAsync(hold, contractId), n => n.Title.Contains("vẫn chờ bạn ký"));
    }

    [Fact]
    public async Task Two_late_contributions_in_one_batch_are_both_in_the_admin_alert()
    {
        var first = await HoldAsync();
        var second = await JoinAsync(first);
        var firstNo = await ContractNoAsync(await SignAndPayAsync(first));
        var secondNo = await ContractNoAsync(await SignAndPayAsync(second));

        await ShiftPaidAtAsync(first, TimeSpan.FromHours(-25));
        await RunJobAsync();
        var alert = Assert.Single(await AlertsAsync(first));
        Assert.Contains(firstNo, alert.Message);
        Assert.DoesNotContain(secondNo, alert.Message);

        await ShiftPaidAtAsync(second, TimeSpan.FromHours(-25));
        await RunJobAsync();
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AlertJob>().RunAsync();   // job cảnh báo hằng ngày không đóng cảnh báo này

        alert = Assert.Single(await AlertsAsync(first));
        Assert.Equal("Open", alert.Status);
        Assert.Contains(firstNo, alert.Message);
        Assert.Contains(secondNo, alert.Message);
    }

    /// <summary>Chèn thẳng vào CSDL một khoản đã trả tiền từ 25 giờ trước ở cùng Lô, còn chờ người nuôi ký hoặc chờ Admin đối chiếu bản ký tay.</summary>
    private async Task<string> LateRowAsync(Hold like, int no, bool scanWaiting)
    {
        var investorId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
        await using var db = f.OpenDb();
        var model = await db.InvestmentContracts.AsNoTracking().Include(c => c.Contribution).SingleAsync(c => c.ContributionId == like.ContributionId);
        var paidAt = DateTimeOffset.UtcNow.AddHours(-25).AddMinutes(no);
        var contractNo = $"HD20261223-{900_000 + no}";
        db.InvestmentContracts.Add(new InvestmentContract
        {
            ContractNo = contractNo, TemplateId = model.TemplateId, DraftHash = model.DraftHash, Status = "InvestorSigned",
            SigningMethod = scanWaiting ? "OfflineUpload" : "DigitalSignature", FinalHash = scanWaiting ? new string('c', 64) : null,
            CreatedAt = paidAt, UpdatedAt = paidAt,
            Contribution = new Contribution
            {
                BatchId = like.Batch.BatchId, InvestorId = investorId, Amount = 1_000_000, Status = "Reserved", ReservedAt = paidAt, PaidAt = paidAt,
                ExpiresAt = model.Contribution.ExpiresAt, CreatedAt = paidAt, UpdatedAt = paidAt,
            },
        });
        await db.SaveChangesAsync();
        return contractNo;
    }

    /// <summary>Nội dung cảnh báo dài tối đa 300 ký tự: nêu 10 hợp đồng rồi đếm phần còn lại. Hợp đồng chờ chính Admin đối chiếu luôn được nêu.</summary>
    [Fact]
    public async Task Admin_alert_names_ten_late_contracts_and_counts_the_rest()
    {
        var hold = await HoldAsync();
        await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-26));
        var waiting = new List<string>();
        for (var no = 1; no <= 11; no++)
        {
            var scan = no > 8;   // trả tiền sau cùng, nên xếp theo giờ trả tiền thì không vào được 10 hợp đồng đầu
            var contractNo = await LateRowAsync(hold, no, scan);
            if (scan) waiting.Add(contractNo);
        }

        await RunJobAsync();

        var alert = Assert.Single(await AlertsAsync(hold));
        Assert.StartsWith("12 khoản góp", alert.Message);
        Assert.Equal(10, Regex.Count(alert.Message, @"HD\d{8}-\d{6}"));
        Assert.Contains($"bản ký tay chờ đối chiếu {string.Join(", ", waiting)};", alert.Message);
        Assert.EndsWith("và 2 khoản khác.", alert.Message);
        await using var db = f.OpenDb();
        Assert.Equal(12, await db.Contributions.CountAsync(c => c.BatchId == hold.Batch.BatchId && c.SignNoticeStage == 3));
    }

    /// <summary>Đặt hạn gọi vốn của Lô; khoản đã trả tiền giữ chỗ tới đúng hạn này.</summary>
    private async Task SetDeadlineAsync(Hold hold, DateTimeOffset at)
    {
        await using var db = f.OpenDb();
        await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.FundingDeadline, at));
        await db.Contributions.Where(c => c.ContributionId == hold.ContributionId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, at));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reminder_uses_the_funding_deadline_when_it_comes_first_and_is_not_sent_after_it(bool over)
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-13));
        var deadline = over ? DateTimeOffset.UtcNow.AddSeconds(-1) : DateTimeOffset.UtcNow.AddHours(1);
        await SetDeadlineAsync(hold, deadline);

        await RemindAsync();

        var reminders = (await OperatorNoticesAsync(hold, contractId)).Where(n => n.Title.Contains("vẫn chờ bạn ký")).ToList();
        if (over) Assert.Empty(reminders);
        else Assert.Contains(VnTime(deadline), Assert.Single(reminders).Body);
        Assert.Empty(await InvestorNoticesAsync(hold));
        Assert.Empty(await AlertsAsync(hold));
    }

    /// <summary>Cửa sổ ký ngắn hơn 24 giờ vì Lô sắp đóng: nhắc ở giữa cửa sổ, không phải sau 12 giờ (khi đó có thể đã đóng).</summary>
    [Theory]
    [InlineData(290, false)]
    [InlineData(310, true)]
    public async Task Reminder_comes_at_the_middle_of_a_ten_hour_window(int minutesSincePaid, bool reminded)
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-minutesSincePaid));
        await SetDeadlineAsync(hold, DateTimeOffset.UtcNow.AddMinutes(10 * 60 - minutesSincePaid));

        await RemindAsync();

        Assert.Equal(reminded ? 1 : 0, (await OperatorNoticesAsync(hold, contractId)).Count(n => n.Title.Contains("vẫn chờ bạn ký")));
        Assert.Equal(reminded ? 2 : 0, (await RowAsync(hold)).SignNoticeStage);
    }

    /// <summary>Hạn gọi vốn tới trước 24 giờ: khoản góp hết hạn và được hoàn ngay lúc đó, nên không ai được hứa là rút lại được.</summary>
    [Fact]
    public async Task Funding_deadline_refunds_instead_of_offering_a_withdrawal()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await SetDeadlineAsync(hold, DateTimeOffset.UtcNow.AddSeconds(-1));

        await RemindAsync();   // kể cả khi việc chốt vốn chưa kịp chạy
        await RejectedAsync(await WithdrawAsync(hold), "contribution.not_withdrawable");
        await RunJobAsync();

        Assert.Contains("đã bị huỷ", Assert.Single(await LapseNoticesAsync(hold)).Body);
        Assert.Single(await OperatorNoticesAsync(hold, contractId));   // chỉ có tin báo tiền về
        Assert.Empty(await InvestorNoticesAsync(hold));
        Assert.Empty(await AlertsAsync(hold));
        Assert.Equal("Void", await ContractStatusAsync(contractId));
        Assert.Equal(1, await RefundsAsync(hold));
    }

    /// <summary>Người nuôi ký tay, bản quét đang chờ Admin đối chiếu: họ không ký số được nên không nhắc. Admin trả lại sau giờ nhắc thì tin
    /// "bản ký tay bị trả lại" đã mời ký, nên không nhắc thêm; trả lại sớm hơn thì tới giờ vẫn nhắc.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(13)]
    public async Task Returned_scan_and_the_reminder_never_come_together(int returnedAfterHours)
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await UploadScanAsync(hold, contractId);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-returnedAfterHours));
        await RunJobAsync();
        var before = (await OperatorNoticesAsync(hold, contractId)).Count;

        await RejectScanAsync(contractId);
        Assert.Equal(returnedAfterHours > 12 ? 2 : 0, (await RowAsync(hold)).SignNoticeStage);
        await RunJobAsync();
        Assert.Contains("trả lại bản ký tay", Assert.Single((await OperatorNoticesAsync(hold, contractId)).Skip(before)).Title);

        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(returnedAfterHours - 14));
        await RunJobAsync();
        Assert.Equal(returnedAfterHours > 12 ? 0 : 1, (await OperatorNoticesAsync(hold, contractId)).Count(n => n.Title.Contains("vẫn chờ bạn ký")));
    }

    private static async Task UploadScanAsync(Hold hold, long contractId)
        => await Br15Fixture.Body(await hold.Owner.PostAsync($"/api/contracts/{contractId}/scan", Scan()));

    private async Task RejectScanAsync(long contractId)
    {
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.DeleteAsync($"/api/contracts/{contractId}/scan"));
    }

    private async Task<HttpResponseMessage> ApproveScanAsync(long contractId)
    {
        using var admin = f.Admin();
        return await admin.PostAsJsonAsync($"/api/contracts/{contractId}/scan/approve", new { confirmedBothSigned = true });
    }

    /// <summary>Quá 24 giờ mà bản ký tay vẫn chờ Admin: không ai được bảo là người nuôi chưa ký. Nhà đầu tư vẫn rút lại được.</summary>
    [Fact]
    public async Task Overdue_texts_and_withdrawal_do_not_blame_the_operator_while_a_scan_waits_for_admin()
    {
        var hold = await HoldAsync();
        var unsigned = await JoinAsync(hold);
        var contractId = await SignAndPayAsync(hold);
        var unsignedId = await SignAndPayAsync(unsigned);
        await UploadScanAsync(hold, contractId);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));

        await RunJobAsync();
        var alert = Assert.Single(await AlertsAsync(hold));
        Assert.Contains($"bản ký tay chờ đối chiếu {await ContractNoAsync(contractId)}", alert.Message);
        Assert.DoesNotContain("chưa ký", alert.Message);
        var notice = Assert.Single(await InvestorNoticesAsync(hold));
        var mail = Assert.Single(MailTo(await EmailAsync((await RowAsync(hold)).InvestorId)), m => m.TextBody.Contains($"/investor/contribute/{hold.Batch.Code}"));
        Assert.Contains("Xem và rút lại", mail.TextBody);
        foreach (var text in new[] { notice.Title + notice.Body, mail.Subject + mail.TextBody })
        {
            Assert.Contains("vẫn chờ Admin đối chiếu", text);
            Assert.Contains("hoàn đủ 100%", text);
            Assert.DoesNotContain("chưa ký", text);
        }

        await ShiftPaidAtAsync(unsigned, TimeSpan.FromHours(-25));
        await RunJobAsync();
        alert = Assert.Single(await AlertsAsync(hold));
        Assert.Contains($"bản ký tay chờ đối chiếu {await ContractNoAsync(contractId)}; người nuôi chưa ký {await ContractNoAsync(unsignedId)}.", alert.Message);
        Assert.Contains("Người nuôi chưa ký", Assert.Single(await InvestorNoticesAsync(unsigned)).Title);

        Assert.True(Flag(await ContributionAsync(hold), "canWithdraw"));
        Assert.Equal(HttpStatusCode.NoContent, (await WithdrawAsync(hold)).StatusCode);
        Assert.Equal("Void", await ContractStatusAsync(contractId));
        await using var db = f.OpenDb();
        var refund = await db.PaymentInstructions.SingleAsync(i => i.ContributionId == hold.ContributionId);
        Assert.Equal("Hoàn tiền góp: nhà đầu tư rút lại vì bản ký tay chưa được đối chiếu sau 24 giờ", refund.BeneficiaryNote);
        var audits = await db.AuditLogs.Where(a => (a.EntityType == "contribution" && a.EntityId == hold.ContributionId && a.ActionType == "expire")
            || (a.EntityType == "investment_contract" && a.EntityId == contractId && a.ActionType == "void")).Select(a => a.NewValue!).ToListAsync();
        Assert.Equal(2, audits.Count);
        Assert.All(audits, json => Assert.Equal("Nhà đầu tư rút lại vì bản ký tay chưa được đối chiếu sau 24 giờ",
            JsonDocument.Parse(json).RootElement.GetProperty("reason").GetString()));
    }

    // ---------- Khoản đã trả tiền kết thúc mà chưa được xác nhận ----------

    /// <summary>Tin báo khoản góp đã trả tiền được hoàn đủ vì hết hiệu lực. Tin về tiền khác của người này (đã nhận tiền, đã hoàn xong) không tính.</summary>
    private async Task<List<UserNotification>> LapseNoticesAsync(Hold hold)
    {
        var investorId = (await RowAsync(hold)).InvestorId;
        await using var db = f.OpenDb();
        return await db.UserNotifications.AsNoTracking().Where(n => n.UserId == investorId && n.Title.Contains(Lapsed))
            .OrderBy(n => n.UserRecordId).ToListAsync();
    }

    private async Task<List<EmailMessage>> LapseMailAsync(Hold hold)
        => MailTo(await EmailAsync((await RowAsync(hold)).InvestorId)).Where(m => m.Subject.Contains(Lapsed)).ToList();

    /// <summary>Cách gọi Lô trong thư và trên màn hình.</summary>
    private async Task<string> LotAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return LotNames.Call(await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId).Select(b => b.Title).SingleAsync());
    }

    /// <summary>Đúng một tin và một thư, cùng nội dung: tin lưu mã Lô và được đổi sang tên lúc đọc, thư ghi tên. Trả về phần nội dung người nhận đọc.</summary>
    private async Task<string> SingleLapseMessageAsync(Hold hold)
    {
        var notice = Assert.Single(await LapseNoticesAsync(hold));
        var mail = Assert.Single(await LapseMailAsync(hold));
        var lot = await LotAsync(hold);
        Assert.Contains($"Lô {hold.Batch.Code}", notice.Body);
        var body = notice.Body.Replace($"Lô {hold.Batch.Code}", lot);
        Assert.Contains(body, mail.TextBody);
        Assert.Contains(lot, mail.Subject);
        Assert.Contains("12.000.000 đ", notice.Title);
        Assert.DoesNotContain(hold.Batch.Code, notice.Title + body + mail.Subject);
        return body;
    }

    private async Task<string> BatchStatusAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId).Select(b => b.Status).SingleAsync();
    }

    /// <summary>Người khác góp đủ vốn mục tiêu, nên Lô mở được khi tới hạn hoặc mở sớm.</summary>
    private async Task EnoughCapitalAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        var target = await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId).Select(b => b.TargetCapital).SingleAsync();
        await Br15Scenario.ConfirmedContributionAsync(f, hold.Batch.BatchId, (long)target);
    }

    private async Task<(JsonElement Row, int RefundsOpen)> FundingBoardAsync(Hold hold)
    {
        using var admin = f.Admin();
        var page = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/funding/batches?q={hold.Batch.Code}"));
        return (page.GetProperty("items").EnumerateArray().SingleOrDefault(), page.GetProperty("summary").GetProperty("refundOpenCount").GetInt32());
    }

    private async Task RaiseAsync(Hold hold, string message)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AlertService>().RaiseAsync(hold.Batch.BatchId, AlertType.MilestoneDelay, AlertSeverity.High, message, TimeSpan.FromHours(1));
    }

    /// <summary>Trả tiền 10 giờ trước hạn gọi vốn, người nuôi chưa ký, Lô vẫn mở được: người góp và Admin đều được báo, đúng một lần.</summary>
    [Fact]
    public async Task Paid_contribution_that_lapses_when_the_batch_opens_is_reported_once()
    {
        var hold = await HoldAsync(noPreorders: true);
        var second = await JoinAsync(hold);
        var unpaid = await JoinAsync(hold);
        await SignAndPayAsync(hold);
        await SignAndPayAsync(second);
        await EnoughCapitalAsync(hold);
        foreach (var paid in new[] { hold, second })
        {
            await ShiftPaidAtAsync(paid, TimeSpan.FromHours(-10));
            await SetDeadlineAsync(paid, DateTimeOffset.UtcNow.AddSeconds(-1));
        }
        await SetDeadlineAsync(unpaid, DateTimeOffset.UtcNow.AddSeconds(-1));
        await RaiseAsync(hold, "Đợt 1 trễ hạn.");
        var refundsBefore = (await FundingBoardAsync(hold)).RefundsOpen;

        await RunJobAsync();
        await RunJobAsync();

        Assert.Equal("Sourcing", await BatchStatusAsync(hold));
        foreach (var paid in new[] { hold, second })
        {
            var text = await SingleLapseMessageAsync(paid);
            Assert.Contains("chưa đủ chữ ký hai Bên", text);
            Assert.Contains("Admin", text);
            Assert.DoesNotContain("huỷ", text);
            Assert.DoesNotContain("Hệ thống tự", text);
        }
        Assert.Equal(ContributePage(hold), (await LapseNoticesAsync(hold))[0].Link);   // trang này ghi khoản đang được hoàn
        Assert.Empty(await LapseNoticesAsync(unpaid));

        var alerts = await AlertsAsync(hold);
        var alert = Assert.Single(alerts, a => a.Message.StartsWith("Hoàn tiền góp:"));
        Assert.Contains("2 khoản", alert.Message);
        Assert.Contains("24.000.000 đ", alert.Message);
        Assert.Equal("Đợt 1 trễ hạn.", Assert.Single(alerts, a => a != alert).Message);

        // Lô đã mở mà còn lệnh hoàn chưa gửi thì vẫn thấy ở trang Gọi vốn; hoàn xong thì thôi.
        var (row, refundsOpen) = await FundingBoardAsync(hold);
        Assert.Equal(refundsBefore + 2, refundsOpen);
        Assert.Equal(2, row.GetProperty("refundOpenCount").GetInt32());
        Assert.Equal("CapitalClosed", row.GetProperty("stage").GetString());
        await using (var db = f.OpenDb())
            await db.PaymentInstructions.Where(i => i.Contribution!.BatchId == hold.Batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, "Succeeded"));
        (row, refundsOpen) = await FundingBoardAsync(hold);
        Assert.Equal(refundsBefore, refundsOpen);
        Assert.Equal(JsonValueKind.Undefined, row.ValueKind);
    }

    /// <summary>Cảnh báo hoàn tiền và cảnh báo khác cùng loại của một Lô không ghi đè nhau, dù cái nào tới trước.</summary>
    [Fact]
    public async Task Refund_alert_and_another_open_alert_keep_their_own_text()
    {
        var hold = await HoldAsync(noPreorders: true);
        await SignAndPayAsync(hold);
        await EnoughCapitalAsync(hold);
        await SetDeadlineAsync(hold, DateTimeOffset.UtcNow.AddSeconds(-1));
        await RunJobAsync();
        var refund = Assert.Single(await AlertsAsync(hold)).Message;

        await RaiseAsync(hold, "Đợt 1 trễ hạn.");
        await RaiseAsync(hold, "Đợt 2 trễ hạn.");

        Assert.Equal(new[] { refund, "Đợt 2 trễ hạn." }, (await AlertsAsync(hold)).OrderBy(a => a.CareRecordId).Select(a => a.Message));
    }

    /// <summary>Lô huỷ vì thiếu vốn: tiền tự hoàn. Người còn một khoản đã xác nhận ở Lô này đã có thư "Lô huỷ, hoàn 100% vốn góp" nên không nhận tin thứ hai.</summary>
    [Fact]
    public async Task Paid_contribution_that_lapses_when_the_batch_is_cancelled_is_reported_once()
    {
        var hold = await HoldAsync(noPreorders: true);
        var alsoConfirmed = await JoinAsync(hold);
        await SignAndPayAsync(hold);
        await SignAndPayAsync(alsoConfirmed);
        await Br15Scenario.ConfirmedContributionAsync(f, hold.Batch.BatchId, 1_000_000, (await RowAsync(alsoConfirmed)).InvestorId);
        foreach (var paid in new[] { hold, alsoConfirmed })
        {
            await ShiftPaidAtAsync(paid, TimeSpan.FromHours(-10));
            await SetDeadlineAsync(paid, DateTimeOffset.UtcNow.AddSeconds(-1));
        }

        await RunJobAsync();
        await RunJobAsync();

        Assert.Equal("Cancelled", await BatchStatusAsync(hold));
        var text = await SingleLapseMessageAsync(hold);
        Assert.Contains("đã bị huỷ", text);
        Assert.Contains("Hệ thống tự hoàn", text);
        Assert.DoesNotContain("Admin", text);
        Assert.Empty(await LapseNoticesAsync(alsoConfirmed));
        Assert.Single(MailTo(await EmailAsync((await RowAsync(alsoConfirmed)).InvestorId)), m => m.Subject.Contains("huỷ gọi vốn và đang hoàn tiền"));
        Assert.Equal(1, await RefundsAsync(alsoConfirmed));
        Assert.Empty(await AlertsAsync(hold));
    }

    [Fact]
    public async Task Paid_contribution_that_lapses_when_the_batch_opens_early_is_reported()
    {
        var hold = await HoldAsync(noPreorders: true);
        await SignAndPayAsync(hold);
        await EnoughCapitalAsync(hold);

        await Br15Fixture.Body(await hold.Owner.PostAsync($"/api/batches/{hold.Batch.Code}/open-early", null));

        Assert.Equal("Sourcing", await BatchStatusAsync(hold));
        Assert.Contains("Admin", await SingleLapseMessageAsync(hold));
        Assert.StartsWith("Hoàn tiền góp: 1 khoản", Assert.Single(await AlertsAsync(hold)).Message);
        await RunJobAsync();
        Assert.Single(await LapseNoticesAsync(hold));
    }

    /// <summary>Người nuôi huỷ Lô: người đã trả tiền được báo, người chưa trả thì không có tiền nào để báo.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Paid_contribution_is_reported_when_the_operator_cancels_the_batch(bool legacy)
    {
        var hold = await HoldAsync(legacy);
        var unpaid = await JoinAsync(hold);
        await SignAndPayAsync(hold);

        await Br15Fixture.Body(await CancelBatchAsync(hold));

        var text = await SingleLapseMessageAsync(hold);
        Assert.Contains("đã bị huỷ", text);
        Assert.Contains("Hệ thống tự hoàn", text);
        // Trang góp vốn của Lô cũ không ghi khoản đang hoàn, nên mở danh sách hợp đồng.
        Assert.Equal(legacy ? "/investor/contracts" : ContributePage(hold), (await LapseNoticesAsync(hold))[0].Link);
        Assert.Empty(await LapseNoticesAsync(unpaid));
        await RunJobAsync();
        Assert.Single(await LapseNoticesAsync(hold));
    }

    /// <summary>Tự rút lại thì nhà đầu tư đã biết, không báo.</summary>
    [Fact]
    public async Task Investor_who_withdraws_is_not_told_about_their_own_refund()
    {
        var hold = await HoldAsync();
        await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));
        Assert.Equal(HttpStatusCode.NoContent, (await WithdrawAsync(hold)).StatusCode);
        await RunJobAsync();
        Assert.Empty(await LapseNoticesAsync(hold));
    }

    /// <summary>Bộ gửi tin lỗi ở lần đầu, các lần sau chạy như thật.</summary>
    public class FirstLapseMessageFails : DispatchProxy
    {
        public IWorkflowEmailNotifier Real = null!;
        private bool failed;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(IWorkflowEmailNotifier.NotifyContributionLapsedAsync) || failed) return method.Invoke(Real, args);
            failed = true;
            throw new InvalidOperationException("Không gửi được tin");
        }
    }

    [Fact]
    public async Task Failing_message_stops_neither_the_next_investor_nor_the_closing()
    {
        await RunJobAsync();   // xử lý hết phần tới hạn các test trước để lại
        var hold = await HoldAsync(noPreorders: true);
        var second = await JoinAsync(hold);
        foreach (var paid in new[] { hold, second }) await SignAndPayAsync(paid);
        await EnoughCapitalAsync(hold);
        foreach (var paid in new[] { hold, second }) await SetDeadlineAsync(paid, DateTimeOffset.UtcNow.AddSeconds(-1));

        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var notifier = DispatchProxy.Create<IWorkflowEmailNotifier, FirstLapseMessageFails>();
            ((FirstLapseMessageFails)(object)notifier).Real = scope.ServiceProvider.GetRequiredService<IWorkflowEmailNotifier>();
            var result = await ActivatorUtilities.CreateInstance<FundingCloseService>(scope.ServiceProvider, notifier).RunAsync(CancellationToken.None);
            Assert.Contains(result.Batches, b => b.BatchCode == hold.Batch.Code && b.Outcome == FundingCloseService.OutcomeCapitalClosed);
        }

        Assert.Equal("Sourcing", await BatchStatusAsync(hold));
        Assert.Equal(1, (await LapseNoticesAsync(hold)).Count + (await LapseNoticesAsync(second)).Count);
        Assert.Equal((1, 1), (await RefundsAsync(hold), await RefundsAsync(second)));
    }

    // ---------- Báo chủ hộ nuôi khi tiền về ----------

    /// <summary>Mọi thông báo chủ hộ nuôi đã nhận, cũ trước.</summary>
    private async Task<List<UserNotification>> OwnerInboxAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return await db.UserNotifications.AsNoTracking().Where(n => n.UserId == hold.Batch.Farmer.UserId).OrderBy(n => n.UserRecordId).ToListAsync();
    }

    private async Task<string> EmailAsync(long userId)
    {
        await using var db = f.OpenDb();
        return await db.AppUsers.Where(u => u.UserId == userId).Select(u => u.Email).SingleAsync();
    }

    private List<EmailMessage> MailTo(string address) => f.Mail.Sent.Where(m => m.To == address).ToList();

    private async Task<List<EmailMessage>> OwnerMailAsync(Hold hold) => MailTo(await EmailAsync(hold.Batch.Farmer.UserId));

    private static string VnTime(DateTimeOffset at) => at.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm") + " (UTC+7)";

    public enum Paper { None, Accepted, Waiting }

    /// <summary>Mỗi lần tiền về, chủ hộ nuôi nhận ngay đúng một tin (thư và thông báo web). Nội dung theo việc còn lại của họ.</summary>
    [Theory]
    [InlineData(true, Paper.None)]
    [InlineData(true, Paper.Accepted)]
    [InlineData(true, Paper.Waiting)]
    [InlineData(false, Paper.None)]
    [InlineData(false, Paper.Accepted)]
    [InlineData(false, Paper.Waiting)]
    public async Task One_payment_gives_the_farm_owner_one_message(bool legacy, Paper paper)
    {
        var hold = await HoldAsync(legacy);
        var contractId = paper == Paper.Accepted ? await DraftAsync(hold) : await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        if (paper == Paper.Accepted) await AcceptPaperAsync(contractId);
        var reference = await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);
        if (paper == Paper.Waiting) await UploadScanAsync(hold, contractId);
        var (inbox, mails) = ((await OwnerInboxAsync(hold)).Count, (await OwnerMailAsync(hold)).Count);

        Assert.Equal("Matched", await Br15Scenario.PayAsync(f, reference));
        var message = Assert.Single((await OwnerInboxAsync(hold)).Skip(inbox));   // có ngay, không chờ job
        await RunJobAsync();
        await RunJobAsync();
        Assert.Single((await OwnerInboxAsync(hold)).Skip(inbox));
        var mail = Assert.Single((await OwnerMailAsync(hold)).Skip(mails));

        var row = await RowAsync(hold);
        Assert.Equal(paper == Paper.Accepted ? "Confirmed" : "Reserved", row.Status);
        await using var db = f.OpenDb();
        var investor = await db.AppUsers.Where(u => u.UserId == row.InvestorId).Select(u => u.FullName).SingleAsync();
        Assert.StartsWith($"Nhà đầu tư {investor} đã chuyển 12.000.000 đ", message.Title);
        Assert.StartsWith($"[CrabShare] Nhà đầu tư {investor} đã chuyển 12.000.000 đ", mail.Subject);
        Assert.EndsWith(await LotAsync(hold), mail.Subject);
        var (link, button, body) = (legacy, paper) switch
        {
            (_, Paper.Accepted) => ($"/operator/batches/{hold.Batch.Code}", "Xem Lô", "khoản góp đã được xác nhận"),
            (true, _) => ("/operator/contract", "Xem hợp đồng", "Khoản góp được xác nhận khi hợp đồng đủ chữ ký hai Bên."),
            (false, Paper.Waiting) => ($"/operator/contract?id={contractId}", "Xem hợp đồng", "đang chờ Admin đối chiếu, hiện bạn chưa cần ký gì."),
            _ => ($"/operator/contract?id={contractId}", "Ký hợp đồng", $"Ký trước {VnTime(row.PaidAt!.Value.AddHours(24))}"),
        };
        Assert.Equal(link, message.Link);
        Assert.Contains(body, message.Body);
        Assert.Contains(body, mail.TextBody);
        Assert.Contains(button, mail.TextBody);
        var asksToSign = !legacy && paper == Paper.None;
        Assert.Equal(asksToSign, message.Title.Contains("chỉ còn chữ ký của bạn"));
        Assert.Equal(asksToSign, message.Body.Contains("Ký trước"));
    }

    public enum Later { ScanApproved, PaperAccepted, ScanBeforeFirstRun, ScanRejectedAfter24Hours }

    /// <summary>Bản ký tay đi đường nào sau khi tiền về thì chủ hộ nuôi vẫn có đúng một tin báo tiền; Admin trả bản đó lại thì có thêm tin mời ký.</summary>
    [Theory]
    [InlineData(Later.ScanApproved)]
    [InlineData(Later.PaperAccepted)]
    [InlineData(Later.ScanBeforeFirstRun)]
    [InlineData(Later.ScanRejectedAfter24Hours)]
    public async Task Farm_owner_has_one_money_message_whatever_happens_to_the_paper_contract(Later later)
    {
        var hold = await HoldAsync();
        var contractId = await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        var reference = await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);
        var scanFirst = later is Later.ScanApproved or Later.ScanRejectedAfter24Hours;
        if (scanFirst) await UploadScanAsync(hold, contractId);
        var (inbox, mails) = ((await OwnerInboxAsync(hold)).Count, (await OwnerMailAsync(hold)).Count);
        Assert.Equal("Matched", await Br15Scenario.PayAsync(f, reference));

        if (later == Later.ScanBeforeFirstRun) await UploadScanAsync(hold, contractId);
        if (later == Later.ScanRejectedAfter24Hours) await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));
        await RunJobAsync();
        if (later == Later.ScanApproved) await Br15Fixture.Body(await ApproveScanAsync(contractId));
        if (later == Later.PaperAccepted) await AcceptPaperAsync(contractId);
        if (later == Later.ScanRejectedAfter24Hours) await RejectScanAsync(contractId);
        await RunJobAsync();

        Assert.Equal(later is Later.ScanApproved or Later.PaperAccepted ? "Confirmed" : "Reserved", (await RowAsync(hold)).Status);
        var messages = (await OwnerInboxAsync(hold)).Skip(inbox).ToList();
        var subjects = (await OwnerMailAsync(hold)).Skip(mails).Select(m => m.Subject).ToList();
        Assert.Contains("đã chuyển 12.000.000 đ", messages[0].Title);
        Assert.Contains(scanFirst ? "chờ Admin đối chiếu" : "Ký trước", messages[0].Body);
        Assert.Contains("đã chuyển 12.000.000 đ", subjects[0]);
        if (later == Later.ScanRejectedAfter24Hours)
        {
            Assert.Contains("trả lại bản ký tay", Assert.Single(messages.Skip(1)).Title);
            Assert.Contains("trả lại bản ký tay", Assert.Single(subjects.Skip(1)));
        }
        else
        {
            Assert.Single(messages);
            Assert.Single(subjects);
        }
    }

    // ---------- Bản ký tay bị trả lại khi tiền đã về ----------

    /// <summary>Tin báo tiền về nói "chưa cần ký gì" khi bản ký tay còn chờ Admin. Bản đó bị trả lại thì chủ hộ nuôi phải được mời ký ngay.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 25)]
    [InlineData(false, 1)]
    [InlineData(false, 25)]
    public async Task Owner_is_asked_to_sign_when_a_paid_contract_loses_its_scan(bool byAdmin, int hoursSincePaid)
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await Br15Fixture.Body(await (byAdmin ? hold.Owner : hold.Investor).PostAsync($"/api/contracts/{contractId}/scan", Scan()));
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-hoursSincePaid));
        var (inbox, mails) = ((await OwnerInboxAsync(hold)).Count, (await OwnerMailAsync(hold)).Count);

        if (byAdmin) await RejectScanAsync(contractId);
        else await Br15Fixture.Body(await hold.Investor.DeleteAsync($"/api/contracts/{contractId}/scan"));

        var row = await RowAsync(hold);
        await using var db = f.OpenDb();
        var investor = await db.AppUsers.Where(u => u.UserId == row.InvestorId).Select(u => u.FullName).SingleAsync();
        var message = Assert.Single((await OwnerInboxAsync(hold)).Skip(inbox));
        var mail = Assert.Single((await OwnerMailAsync(hold)).Skip(mails));
        Assert.Equal($"/operator/contract?id={contractId}", message.Link);
        Assert.Contains("Ký hợp đồng", mail.TextBody);
        Assert.Equal((byAdmin ? "Admin đã trả lại bản ký tay" : $"Nhà đầu tư {investor} đã rút bản ký tay") + ", hợp đồng chờ bạn ký", message.Title);
        Assert.Contains("bản ký tay", mail.Subject);
        Assert.EndsWith(await LotAsync(hold), mail.Subject);
        foreach (var text in new[] { message.Body, mail.TextBody })
        {
            Assert.Contains(await ContractNoAsync(contractId), text);
            Assert.Contains("12.000.000 đ", text);
            Assert.Equal(hoursSincePaid < 24, text.Contains($"Ký số trước {VnTime(row.PaidAt!.Value.AddHours(24))}"));
            Assert.Equal(hoursSincePaid > 24, text.Contains("Đã quá 24 giờ từ khi tiền về, nhà đầu tư có thể rút lại tiền"));
        }
    }

    public enum NothingToAsk { OwnerTookItBack, NoMoneyYet, OldBatch, FundingDeadlinePassed }

    /// <summary>Không mời ký khi chính chủ hộ nuôi rút, khi tiền chưa về, ở Lô cũ, hoặc khi khoản góp sắp được hoàn vì hết hạn gọi vốn.</summary>
    [Theory]
    [InlineData(NothingToAsk.OwnerTookItBack)]
    [InlineData(NothingToAsk.NoMoneyYet)]
    [InlineData(NothingToAsk.OldBatch)]
    [InlineData(NothingToAsk.FundingDeadlinePassed)]
    public async Task Owner_is_not_asked_to_sign_when_the_returned_scan_leaves_nothing_to_do(NothingToAsk why)
    {
        var hold = await HoldAsync(legacy: why == NothingToAsk.OldBatch);
        var contractId = why == NothingToAsk.NoMoneyYet
            ? await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId) : await SignAndPayAsync(hold);
        await UploadScanAsync(hold, contractId);
        if (why == NothingToAsk.FundingDeadlinePassed) await SetDeadlineAsync(hold, DateTimeOffset.UtcNow.AddSeconds(-1));
        var (inbox, mails) = ((await OwnerInboxAsync(hold)).Count, (await OwnerMailAsync(hold)).Count);

        if (why == NothingToAsk.OwnerTookItBack) await Br15Fixture.Body(await hold.Owner.DeleteAsync($"/api/contracts/{contractId}/scan"));
        else await RejectScanAsync(contractId);

        Assert.Equal(inbox, (await OwnerInboxAsync(hold)).Count);
        Assert.Equal(mails, (await OwnerMailAsync(hold)).Count);
    }

    /// <summary>Bên gọi webhook ngắt kết nối đúng lúc giao dịch vừa lưu xong. Nó gửi lại thì chỉ còn là giao dịch trùng, nên tin phải đi ngay lần này.</summary>
    private sealed class CallerHangsUp(IPaymentEmailNotifier real, CancellationTokenSource caller) : IPaymentEmailNotifier
    {
        public Task NotifyPaymentMatchedAsync(string purpose, long amount, string referenceCode, string batchCode, long? contributionId, long? orderId, CancellationToken ct)
            => caller.CancelAsync();
        public Task NotifyContributionPaidToOperatorAsync(long contributionId, long amount, CancellationToken ct)
            => real.NotifyContributionPaidToOperatorAsync(contributionId, amount, ct);
        public Task NotifyTrancheDecisionAsync(long operatorId, string batchCode, byte trancheNo, decimal plannedAmount, string newStatus, string? reason,
            DateTimeOffset? explanationDeadline, CancellationToken ct) => Task.CompletedTask;
        public Task NotifyPayoutSucceededAsync(long instructionId, string instructionType, decimal amount, string reference, string batchCode, long? ownerUserId,
            long? ownerOperatorId, long? contributionInvestorId, long? orderCustomerId, CancellationToken ct) => Task.CompletedTask;
        public Task NotifyWrongDepositAsync(long orderId, long received, long expected, DateTimeOffset expiresAt, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public async Task Farm_owner_is_told_even_when_the_webhook_caller_hangs_up()
    {
        var hold = await HoldAsync();
        await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        var reference = await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId);
        var before = (await OwnerInboxAsync(hold)).Count;
        await using var db = f.OpenDb();
        var account = await db.BatchAccounts.Where(a => a.BatchId == hold.Batch.BatchId).Select(a => a.ProviderAccountNo).SingleAsync();
        var transfer = new ProviderPaymentNotification($"HANGUP-{hold.ContributionId}", account, Amount, reference, DateTimeOffset.UtcNow);

        using var caller = new CancellationTokenSource();
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var notifier = new CallerHangsUp(scope.ServiceProvider.GetRequiredService<IPaymentEmailNotifier>(), caller);
        var webhook = ActivatorUtilities.CreateInstance<PaymentWebhookService>(scope.ServiceProvider, notifier);
        Assert.Equal(WebhookResult.Matched, (await webhook.ProcessAsync(transfer, caller.Token)).Outcome);
        Assert.Equal(WebhookResult.Duplicate, (await webhook.ProcessAsync(transfer, CancellationToken.None)).Outcome);

        Assert.True(caller.IsCancellationRequested);
        Assert.Single((await OwnerInboxAsync(hold)).Skip(before));
    }

    // ---------- Một Lô lỗi không chặn Lô khác ----------

    /// <summary>Lô tới hạn mà lượt nào xử lý cũng lỗi: có tiền phải hoàn nhưng Lô không có tài khoản chuyên dùng.</summary>
    private async Task<long> BrokenBatchAsync(Hold like, bool paidOnly)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var deadline = now.AddHours(-1);
        var model = await db.Batches.AsNoTracking().Include(b => b.BatchAccount).SingleAsync(b => b.BatchId == like.Batch.BatchId);
        var contribution = new Contribution
        {
            InvestorId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor), Amount = 2_000_000, Status = paidOnly ? "Reserved" : "Confirmed",
            ReservedAt = now.AddDays(-1), ExpiresAt = deadline, ConfirmedAt = paidOnly ? null : now.AddHours(-2), CreatedAt = now, UpdatedAt = now,
        };
        var batch = new Batch
        {
            BatchCode = $"LOI-{Guid.NewGuid():N}"[..20], OperatorId = model.OperatorId, CrabType = model.CrabType, Title = "Lô không có tài khoản",
            SeedQuantity = 100, ExpectedOutputKg = 40, CycleDays = 90, RestockCutoffDays = 15,
            MinViableCapital = 5_000_000, TargetCapital = 10_000_000, MaxCapital = 10_000_000, MinContribution = 1_000_000,
            OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
            Status = "Funding", FundingOpenAt = now.AddDays(-10), FundingDeadline = deadline, CreatedAt = now, UpdatedAt = now,
        };
        batch.Contributions.Add(contribution);
        db.Batches.Add(batch);
        await db.SaveChangesAsync();
        if (paidOnly)
        {
            db.PaymentRequests.Add(new PaymentRequest
            {
                ReferenceCode = "GV" + Guid.NewGuid().ToString("N")[..11].ToUpperInvariant(), BatchAccountId = model.BatchAccount!.BatchRecordId,
                Purpose = PaymentPurposes.Contribution, Amount = 2_000_000, ContributionId = contribution.ContributionId,
                ExpiresAt = deadline, Status = "Paid", CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        }
        return batch.BatchId;
    }

    /// <param name="whileExpiring">true: lỗi từ bước hết hạn giữ chỗ (khoản đã trả tiền mà không hoàn được); false: lỗi lúc huỷ Lô thiếu vốn.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Batch_that_keeps_failing_to_close_stops_neither_the_next_batch_nor_the_reminders(bool whileExpiring)
    {
        var next = await HoldAsync();
        var reminded = await HoldAsync();
        var contractId = await SignAndPayAsync(reminded);
        await ShiftPaidAtAsync(reminded, TimeSpan.FromHours(-13));
        var broken = await BrokenBatchAsync(next, paidOnly: whileExpiring);
        await SetDeadlineAsync(next, DateTimeOffset.UtcNow.AddSeconds(-1));   // tới hạn sau Lô lỗi nên được xét sau
        try
        {
            await RunJobAsync();
            await RunJobAsync();

            await using var db = f.OpenDb();
            Assert.Equal("Funding", await db.Batches.Where(b => b.BatchId == broken).Select(b => b.Status).SingleAsync());
            Assert.Equal("Cancelled", await db.Batches.Where(b => b.BatchId == next.Batch.BatchId).Select(b => b.Status).SingleAsync());
            Assert.Equal("Expired", (await RowAsync(next)).Status);
            Assert.Single(await OperatorNoticesAsync(reminded, contractId), n => n.Title.Contains("vẫn chờ bạn ký"));
        }
        finally
        {
            // Trả Lô lỗi về chưa tới hạn để các test khác trong bộ không phải xử lý nó
            await using var db = f.OpenDb();
            var later = DateTimeOffset.UtcNow.AddDays(10);
            await db.Batches.Where(b => b.BatchId == broken).ExecuteUpdateAsync(s => s.SetProperty(b => b.FundingDeadline, later));
            await db.Contributions.Where(c => c.BatchId == broken).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, later));
        }
    }

    /// <summary>API đang tắt giữa lúc chốt một Lô: lượt chạy dừng hẳn, không coi đó là lỗi của Lô rồi chạy tiếp.</summary>
    [Fact]
    public async Task Stopping_the_job_is_not_treated_as_a_failing_batch()
    {
        await RunJobAsync();   // xử lý hết phần tới hạn các test trước để lại
        var hold = await HoldAsync();
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.FundingDeadline, DateTimeOffset.UtcNow.AddSeconds(-1)));
        using var stop = new CancellationTokenSource();
        await using var scope = f.Factory.Services.CreateAsyncScope();

        await using (var gate = f.OpenDb())
        await using (await gate.Database.BeginTransactionAsync())
        {
            await AuditChain.LockAndReadTailAsync(gate, CancellationToken.None);
            var running = scope.ServiceProvider.GetRequiredService<FundingCloseService>().RunAsync(stop.Token);
            await WaitForQueueAsync(1);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<Exception>(() => running);
        }

        await using var check = f.OpenDb();
        Assert.Equal("Funding", await check.Batches.Where(b => b.BatchId == hold.Batch.BatchId).Select(b => b.Status).SingleAsync());
        await RunJobAsync();
        Assert.Equal("Cancelled", await check.Batches.Where(b => b.BatchId == hold.Batch.BatchId).Select(b => b.Status).SingleAsync());
    }

    // ---------- Một lệnh hoàn lỗi không chặn lệnh khác và việc nhắc ký ----------

    /// <summary>Cho hai Lô tới hạn khi chưa đủ vốn, mỗi Lô có một khoản đã trả tiền: cả hai bị huỷ. Trả về hai lệnh hoàn chờ gửi, cũ trước.</summary>
    private async Task<(PaymentInstruction First, PaymentInstruction Second)> TwoRefundsToSendAsync()
    {
        var ids = new List<long>();
        foreach (var hold in new[] { await HoldAsync(), await HoldAsync() })
        {
            await SignAndPayAsync(hold);
            await SetDeadlineAsync(hold, DateTimeOffset.UtcNow.AddSeconds(-1));
            ids.Add(hold.ContributionId);
        }
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<FundingCloseService>().RunAsync(CancellationToken.None);
        await using var db = f.OpenDb();
        var refunds = await db.PaymentInstructions.AsNoTracking().Where(i => ids.Contains(i.ContributionId!.Value))
            .OrderBy(i => i.PaymentRecordId).ToListAsync();
        Assert.Equal(["Created", "Created"], refunds.Select(i => i.Status));
        return (refunds[0], refunds[1]);
    }

    private async Task<string> InstructionStatusAsync(PaymentInstruction instruction)
    {
        await using var db = f.OpenDb();
        return await db.PaymentInstructions.Where(i => i.PaymentRecordId == instruction.PaymentRecordId).Select(i => i.Status).SingleAsync();
    }

    /// <summary>Một khoản đã trả tiền 13 giờ, lượt job tới phải nhắc người nuôi ký.</summary>
    private async Task<Func<Task<int>>> PaidThirteenHoursAgoAsync()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-13));
        return async () => (await OperatorNoticesAsync(hold, contractId)).Count(n => n.Title.Contains("vẫn chờ bạn ký"));
    }

    /// <summary>Trung gian đã nhận lệnh nhưng CrabShare không lưu được kết quả: lệnh giữ nguyên Created, lượt sau gửi lại và chỉ ghi chi một lần.</summary>
    [Fact]
    public async Task Refund_that_keeps_failing_stops_neither_the_next_refund_nor_the_reminders()
    {
        var (stuck, next) = await TwoRefundsToSendAsync();
        var remindersAsync = await PaidThirteenHoursAgoAsync();
        long blocker;
        await using (var db = f.OpenDb())
        {
            // Mã giao dịch chi của lệnh này đã có dòng khác giữ, nên lưu kết quả lần nào cũng vỡ ràng buộc duy nhất
            var taken = new ProviderTransaction
            {
                ProviderTxnId = $"FAKE-OUT-CHI{stuck.PaymentRecordId:D8}", BatchAccountId = stuck.BatchAccountId, Direction = "In", Amount = 1,
                MatchStatus = "Unmatched", OccurredAt = DateTimeOffset.UtcNow, ReceivedAt = DateTimeOffset.UtcNow,
            };
            db.ProviderTransactions.Add(taken);
            await db.SaveChangesAsync();
            blocker = taken.PaymentRecordId;
        }

        await RunJobAsync();
        await RunJobAsync();

        Assert.Equal("Created", await InstructionStatusAsync(stuck));
        Assert.Equal("Succeeded", await InstructionStatusAsync(next));
        Assert.Equal(1, await remindersAsync());

        await using var check = f.OpenDb();
        await check.ProviderTransactions.Where(t => t.PaymentRecordId == blocker).ExecuteDeleteAsync();
        await RunJobAsync();
        await RunJobAsync();
        Assert.Equal("Succeeded", await InstructionStatusAsync(stuck));
        foreach (var refund in new[] { stuck, next })
        {
            Assert.Equal(1, await check.ProviderTransactions.CountAsync(t => t.InstructionId == refund.PaymentRecordId && t.Direction == "Out"));
            Assert.Equal(["send"], await check.AuditLogs.Where(a => a.EntityType == "payment_instruction" && a.EntityId == refund.PaymentRecordId
                && a.ActionType != "create").Select(a => a.ActionType).ToListAsync());
        }
    }

    /// <summary>Phạm vi dịch vụ mà bước tự hoàn tiền nhận một kết nối CSDL đã đóng: truy vấn đầu tiên của nó lỗi ngay. Dịch vụ khác là thật.</summary>
    private sealed class RefundStepCannotStart(IServiceProvider app, AppDbContext closed) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new Scope(app.CreateScope(), closed);

        private sealed class Scope(IServiceScope real, AppDbContext closed) : IServiceScope, IServiceProvider, IAsyncDisposable
        {
            public IServiceProvider ServiceProvider => this;
            public object? GetService(Type type) => type == typeof(CancelledBatchRefundService)
                ? ActivatorUtilities.CreateInstance<CancelledBatchRefundService>(real.ServiceProvider, closed) : real.ServiceProvider.GetService(type);
            public void Dispose() => real.Dispose();
            public ValueTask DisposeAsync() => ((IAsyncDisposable)real).DisposeAsync();
        }
    }

    [Fact]
    public async Task Reminders_run_even_when_the_refund_step_cannot_start()
    {
        var remindersAsync = await PaidThirteenHoursAgoAsync();
        var closed = f.OpenDb();
        await closed.DisposeAsync();

        await ActivatorUtilities.CreateInstance<FundingCloseJob>(f.Factory.Services, new RefundStepCannotStart(f.Factory.Services, closed))
            .RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, await remindersAsync());
    }

    /// <summary>API đang tắt giữa lúc gửi một lệnh hoàn: dừng hẳn, không coi đó là lệnh lỗi rồi gửi lệnh kế tiếp.</summary>
    [Fact]
    public async Task Stopping_the_job_is_not_treated_as_a_failing_refund()
    {
        await RunJobAsync();   // gửi hết lệnh các test trước để lại
        var (first, second) = await TwoRefundsToSendAsync();
        using var stop = new CancellationTokenSource();
        await using var scope = f.Factory.Services.CreateAsyncScope();

        await using (var gate = f.OpenDb())
        await using (await gate.Database.BeginTransactionAsync())
        {
            await AuditChain.LockAndReadTailAsync(gate, CancellationToken.None);
            var running = scope.ServiceProvider.GetRequiredService<CancelledBatchRefundService>().RunAsync(stop.Token);
            await WaitForQueueAsync(1);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<Exception>(() => running);
        }

        Assert.Equal("Created", await InstructionStatusAsync(first));
        Assert.Equal("Created", await InstructionStatusAsync(second));
    }

    // ---------- Nhà đầu tư rút lại ----------

    /// <summary>Câu này cũng đúng khi bản ký tay còn chờ Admin đối chiếu, nên không nói người nuôi chưa ký.</summary>
    private const string NotWithdrawable = "Chỉ rút lại được khoản đã chuyển tiền mà hợp đồng chưa đủ chữ ký sau 24 giờ.";

    private static Task<HttpResponseMessage> WithdrawAsync(Hold hold, HttpClient? client = null)
        => (client ?? hold.Investor).PostAsync($"/api/contributions/{hold.ContributionId}/withdraw", null);

    /// <summary>Giữ khoá audit cho tới khi mọi việc đều đang xếp hàng, theo đúng thứ tự gọi, rồi thả: tất cả đã bắt đầu trước khi việc đầu tiên xong.</summary>
    private async Task<T[]> QueueAsync<T>(params Func<Task<T>>[] work)
    {
        await using var gate = f.OpenDb();
        await using var transaction = await gate.Database.BeginTransactionAsync();
        await AuditChain.LockAndReadTailAsync(gate, CancellationToken.None);
        var running = new List<Task<T>>();
        foreach (var start in work)
        {
            running.Add(Task.Run(start));
            await WaitForQueueAsync(running.Count);
        }
        await transaction.CommitAsync();
        return await Task.WhenAll(running);
    }

    /// <summary>Chờ tới khi có đủ số việc đang xếp hàng sau khoá audit.</summary>
    private async Task WaitForQueueAsync(int count)
    {
        await using var watch = f.OpenDb();
        for (var i = 0; await WaitingAsync() < count; i++)
        {
            Assert.True(i < 200, "Việc không xếp hàng sau khoá audit.");
            await Task.Delay(50);
        }

        Task<int> WaitingAsync() => watch.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM sys.dm_tran_locks WHERE resource_database_id = DB_ID() AND resource_type = 'OBJECT' AND request_status = 'WAIT'")
            .SingleAsync();
    }

    [Fact]
    public async Task Withdrawal_after_24_hours_refunds_everything_and_frees_the_place()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        var investorId = (await RowAsync(hold)).InvestorId;

        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-23 * 60 - 55));
        Assert.Equal(NotWithdrawable, await RejectedAsync(await WithdrawAsync(hold), "contribution.not_withdrawable"));
        Assert.Equal("Reserved", (await RowAsync(hold)).Status);
        Assert.Equal(0, await RefundsAsync(hold));

        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-6));
        Assert.Equal(HttpStatusCode.NoContent, (await WithdrawAsync(hold)).StatusCode);

        Assert.Equal("Expired", (await RowAsync(hold)).Status);
        Assert.Equal("Void", await ContractStatusAsync(contractId));
        await using (var db = f.OpenDb())
        {
            var refund = await db.PaymentInstructions.SingleAsync(i => i.ContributionId == hold.ContributionId);
            Assert.Equal(("Refund", (decimal)Amount, "Created"), (refund.InstructionType, refund.Amount, refund.Status));
            Assert.Equal("Hoàn tiền góp: nhà đầu tư rút lại vì người nuôi chưa ký sau 24 giờ", refund.BeneficiaryNote);
            var audit = await db.AuditLogs.SingleAsync(a => a.EntityType == "contribution" && a.EntityId == hold.ContributionId && a.ActionType == "expire");
            Assert.Equal(investorId, audit.ActorUserId);
        }

        // Rút lần nữa, hoặc người nuôi ký sau đó: đều không được, không có lệnh hoàn thứ hai.
        await RejectedAsync(await WithdrawAsync(hold), "contribution.not_withdrawable");
        await RejectedAsync(await SignAsync(hold.Owner, contractId), "contract.void");
        Assert.Equal(1, await RefundsAsync(hold));

        // Chỗ trống lại ngay. Đã bỏ giữ chỗ 2 lần trước đó: nếu lần rút này cũng tính là bỏ thì không giữ chỗ lại được.
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            for (var i = 1; i <= FundingPolicy.MaxAbandonedHolds; i++)
                db.Contributions.Add(new Contribution
                {
                    BatchId = hold.Batch.BatchId, InvestorId = investorId, Amount = Amount, Status = "Expired",
                    ReservedAt = now.AddHours(-i - 1), ExpiresAt = now.AddHours(-i), CreatedAt = now, UpdatedAt = now,
                });
            await db.SaveChangesAsync();
        }
        var batch = await Br15Fixture.Body(await hold.Investor.GetAsync($"/api/funding/batches/{hold.Batch.Code}"));
        Assert.Equal(0, batch.GetProperty("reservedCapital").GetInt64());
        Assert.Equal(HttpStatusCode.Created,
            (await hold.Investor.PostAsJsonAsync($"/api/batches/{hold.Batch.Code}/contributions", new { amount = Amount })).StatusCode);
    }

    [Fact]
    public async Task Only_the_owner_withdraws_an_existing_contribution()
    {
        var hold = await HoldAsync();
        await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));
        var (_, stranger) = await Br15Scenario.FundingInvestorAsync(f);

        await RejectedAsync(await WithdrawAsync(hold, stranger), "contribution.not_owner", HttpStatusCode.Forbidden);
        await RejectedAsync(await WithdrawAsync(hold with { ContributionId = long.MaxValue }), "contribution.not_found", HttpStatusCode.NotFound);

        Assert.Equal("Reserved", (await RowAsync(hold)).Status);
        Assert.Equal(0, await RefundsAsync(hold));
    }

    [Fact]
    public async Task Unpaid_and_confirmed_contributions_cannot_be_withdrawn()
    {
        var hold = await HoldAsync();
        Assert.Equal(NotWithdrawable, await RejectedAsync(await WithdrawAsync(hold), "contribution.not_withdrawable"));

        var contractId = await SignAndPayAsync(hold);
        await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));
        Assert.Equal(NotWithdrawable, await RejectedAsync(await WithdrawAsync(hold), "contribution.not_withdrawable"));

        Assert.Equal("Confirmed", (await RowAsync(hold)).Status);
        Assert.Equal("FullySigned", await ContractStatusAsync(contractId));
        Assert.Equal(0, await RefundsAsync(hold));
    }

    [Fact]
    public async Task Legacy_batch_has_no_reminders_and_no_withdrawal()
    {
        var hold = await HoldAsync(legacy: true);
        var contractId = await SignAndPayAsync(hold);
        var before = (await OperatorNoticesAsync(hold, contractId)).Count;   // Lô cũ mời người nuôi ký ngay khi nhà đầu tư ký
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-30));

        await RunJobAsync();
        Assert.Equal(NotWithdrawable, await RejectedAsync(await WithdrawAsync(hold), "contribution.not_withdrawable"));

        Assert.Equal(before, (await OperatorNoticesAsync(hold, contractId)).Count);
        Assert.Empty(await InvestorNoticesAsync(hold));
        Assert.Empty(await AlertsAsync(hold));
        var row = await RowAsync(hold);
        Assert.Equal(("Reserved", (byte)0), (row.Status, row.SignNoticeStage));
        Assert.Equal(0, await RefundsAsync(hold));
    }

    /// <summary>Người nuôi ký đúng lúc nhà đầu tư rút: chỉ việc tới trước có hiệu lực, không vừa xác nhận vừa hoàn tiền.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Withdrawal_and_the_operators_signature_at_the_same_time(bool withdrawFirst)
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));
        Task<HttpResponseMessage> Withdraw() => WithdrawAsync(hold);
        Task<HttpResponseMessage> Sign() => SignAsync(hold.Owner, contractId);

        var done = withdrawFirst ? await QueueAsync(Withdraw, Sign) : await QueueAsync(Sign, Withdraw);

        var row = await RowAsync(hold);
        if (withdrawFirst)
        {
            Assert.Equal(HttpStatusCode.NoContent, done[0].StatusCode);
            await RejectedAsync(done[1], "contract.void");
            Assert.Equal(("Expired", (DateTimeOffset?)null), (row.Status, row.ConfirmedAt));
            Assert.Equal("Void", await ContractStatusAsync(contractId));
            Assert.Equal(1, await RefundsAsync(hold));
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, done[0].StatusCode);
            await RejectedAsync(done[1], "contribution.not_withdrawable");
            Assert.Equal("Confirmed", row.Status);
            Assert.Equal("FullySigned", await ContractStatusAsync(contractId));
            Assert.Equal(0, await RefundsAsync(hold));
        }
        await using var db = f.OpenDb();
        Assert.Equal(withdrawFirst ? 1 : 0, await db.PaymentInstructions.CountAsync(i => i.ContributionId == hold.ContributionId));
    }

    /// <summary>Admin nhận bản ký tay đúng lúc nhà đầu tư rút: hoặc đã xác nhận và không hoàn, hoặc đã hết hạn và hoàn đúng một lần.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Withdrawal_and_admin_accepting_the_scan_at_the_same_time(bool withdrawFirst)
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await UploadScanAsync(hold, contractId);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));
        Task<HttpResponseMessage> Withdraw() => WithdrawAsync(hold);
        Task<HttpResponseMessage> Accept() => ApproveScanAsync(contractId);

        var done = withdrawFirst ? await QueueAsync(Withdraw, Accept) : await QueueAsync(Accept, Withdraw);

        if (withdrawFirst)
        {
            Assert.Equal(HttpStatusCode.NoContent, done[0].StatusCode);
            await RejectedAsync(done[1], "contract.no_scan");
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, done[0].StatusCode);
            await RejectedAsync(done[1], "contribution.not_withdrawable");
        }
        Assert.Equal(withdrawFirst ? "Expired" : "Confirmed", (await RowAsync(hold)).Status);
        Assert.Equal(withdrawFirst ? "Void" : "FullySigned", await ContractStatusAsync(contractId));
        await using var db = f.OpenDb();
        Assert.Equal(withdrawFirst ? 1 : 0, await db.PaymentInstructions.CountAsync(i => i.ContributionId == hold.ContributionId));
    }

    [Fact]
    public async Task Withdrawing_twice_at_the_same_time_refunds_once()
    {
        var hold = await HoldAsync();
        await SignAndPayAsync(hold);
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-25));

        var done = await QueueAsync(() => WithdrawAsync(hold), () => WithdrawAsync(hold));

        Assert.Equal(HttpStatusCode.NoContent, done[0].StatusCode);
        await RejectedAsync(done[1], "contribution.not_withdrawable");
        Assert.Equal(1, await RefundsAsync(hold));
    }
}
