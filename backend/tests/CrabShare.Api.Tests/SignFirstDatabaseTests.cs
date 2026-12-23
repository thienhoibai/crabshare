using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Tests.Br15;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests;

/// <summary>Lô mới: nhà đầu tư ký trước, trả tiền sau, người nuôi ký cuối khi tiền đã về. Lô cũ giữ cách cũ.</summary>
[Trait("Category", "Database")]
public sealed class SignFirstDatabaseTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    private const long Amount = 12_000_000;

    private sealed record Hold(Br15Scenario.BatchHandle Batch, HttpClient Investor, HttpClient Owner, long ContributionId);

    /// <summary>Một nhà đầu tư vừa giữ chỗ ở một Lô riêng.</summary>
    private async Task<Hold> HoldAsync(bool legacy = false)
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, legacyFunding: legacy);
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
        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-6));
        Assert.True(Flag(await ContributionAsync(hold), "canWithdraw"));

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

    private async Task<List<UserNotification>> InvestorNoticesAsync(Hold hold, long contractId)
        => await NoticesAsync((await RowAsync(hold)).InvestorId, $"/investor/contracts?id={contractId}");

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
        Assert.Empty(await OperatorNoticesAsync(hold, contractId));

        await RunJobAsync();
        await RunJobAsync();
        var first = Assert.Single(await OperatorNoticesAsync(hold, contractId));
        Assert.Contains("chỉ còn chữ ký của bạn", first.Title);
        Assert.Contains("12.000.000 đ", first.Title);
        Assert.Contains((await RowAsync(hold)).PaidAt!.Value.AddHours(24).ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm"), first.Body);
        Assert.Equal(1, (await RowAsync(hold)).SignNoticeStage);

        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-11 * 60 - 50));
        await RunJobAsync();
        Assert.Single(await OperatorNoticesAsync(hold, contractId));
        await ShiftPaidAtAsync(hold, TimeSpan.FromMinutes(-15));
        await RunJobAsync();
        await RunJobAsync();
        var both = await OperatorNoticesAsync(hold, contractId);
        Assert.Equal(2, both.Count);
        Assert.Contains("vẫn chờ bạn ký", both[1].Title);
        Assert.Equal(2, (await RowAsync(hold)).SignNoticeStage);
        Assert.Empty(await InvestorNoticesAsync(hold, contractId));
        Assert.Empty(await AlertsAsync(hold));

        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-12));
        await RunJobAsync();
        await RunJobAsync();
        Assert.Equal(2, (await OperatorNoticesAsync(hold, contractId)).Count);
        var overdue = Assert.Single(await InvestorNoticesAsync(hold, contractId));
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
        await RunJobAsync();
        await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));

        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-13));
        await RunJobAsync();
        await ShiftPaidAtAsync(hold, TimeSpan.FromHours(-13));
        await RunJobAsync();

        Assert.Single(await OperatorNoticesAsync(hold, contractId));
        Assert.DoesNotContain(await InvestorNoticesAsync(hold, contractId), n => n.Title.Contains("chưa ký"));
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

        Assert.Empty(await OperatorNoticesAsync(hold, contractId));
        Assert.Single(await InvestorNoticesAsync(hold, contractId));
        Assert.Single(await AlertsAsync(hold));
    }

    [Fact]
    public async Task Two_job_runs_at_the_same_time_send_one_message()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);

        // Cả hai lượt đều đã thấy khoản này tới mốc trước khi lượt nào ghi được.
        await QueueAsync(RemindAsync, RemindAsync);

        Assert.Single(await OperatorNoticesAsync(hold, contractId));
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

    /// <summary>Hạn gọi vốn tới trước 24 giờ: khoản góp hết hạn và được hoàn ngay lúc đó, nên không ai được hứa là rút lại được.</summary>
    [Fact]
    public async Task Funding_deadline_refunds_instead_of_offering_a_withdrawal()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        var end = DateTimeOffset.UtcNow.AddSeconds(-1);
        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == hold.Batch.BatchId).ExecuteUpdateAsync(s => s.SetProperty(b => b.FundingDeadline, end));
            await db.Contributions.Where(c => c.ContributionId == hold.ContributionId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, end));
        }

        await RemindAsync();   // kể cả khi việc chốt vốn chưa kịp chạy
        await RejectedAsync(await WithdrawAsync(hold), "contribution.not_withdrawable");
        await RunJobAsync();

        Assert.Empty(await OperatorNoticesAsync(hold, contractId));
        Assert.Empty(await InvestorNoticesAsync(hold, contractId));
        Assert.Empty(await AlertsAsync(hold));
        Assert.Equal("Void", await ContractStatusAsync(contractId));
        Assert.Equal(1, await RefundsAsync(hold));
    }

    /// <summary>Người nuôi ký tay, bản quét đang chờ Admin đối chiếu: họ không ký số được nên không nhắc; Admin trả lại thì nhắc tiếp.</summary>
    [Fact]
    public async Task Operator_is_not_reminded_while_admin_checks_the_scan()
    {
        var hold = await HoldAsync();
        var contractId = await SignAndPayAsync(hold);
        await Br15Fixture.Body(await hold.Owner.PostAsync($"/api/contracts/{contractId}/scan", Scan()));
        await RunJobAsync();
        Assert.Empty(await OperatorNoticesAsync(hold, contractId));

        using (var admin = f.Admin())
            await Br15Fixture.Body(await admin.DeleteAsync($"/api/contracts/{contractId}/scan"));
        await RunJobAsync();
        Assert.Single(await OperatorNoticesAsync(hold, contractId));
    }

    // ---------- Báo chủ hộ nuôi khi tiền về ----------

    /// <summary>Mọi thông báo chủ hộ nuôi đã nhận, cũ trước.</summary>
    private async Task<List<UserNotification>> OwnerInboxAsync(Hold hold)
    {
        await using var db = f.OpenDb();
        return await db.UserNotifications.AsNoTracking().Where(n => n.UserId == hold.Batch.Farmer.UserId).OrderBy(n => n.UserRecordId).ToListAsync();
    }

    /// <summary>Mỗi lần tiền về, chủ hộ nuôi nhận đúng một tin: Lô mới còn chờ họ ký thì job mời ký kèm hạn ký, còn lại webhook báo ngay.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task One_payment_gives_the_farm_owner_one_message(bool legacy, bool paperAccepted)
    {
        var hold = await HoldAsync(legacy);
        var contractId = paperAccepted ? await DraftAsync(hold) : await Br15Scenario.SignAsInvestorAsync(hold.Investor, hold.ContributionId);
        if (paperAccepted) await AcceptPaperAsync(contractId);
        var before = (await OwnerInboxAsync(hold)).Count;

        Assert.Equal("Matched", await Br15Scenario.PayAsync(f, await Br15Scenario.PaymentReferenceAsync(hold.Investor, hold.ContributionId)));
        await RunJobAsync();
        await RunJobAsync();

        var row = await RowAsync(hold);
        Assert.Equal(paperAccepted ? "Confirmed" : "Reserved", row.Status);
        var message = Assert.Single((await OwnerInboxAsync(hold)).Skip(before));
        Assert.Contains("chuyển 12.000.000 đ", message.Title);
        Assert.Equal(paperAccepted ? $"/operator/batches/{hold.Batch.Code}"
            : legacy ? "/operator/contract" : $"/operator/contract?id={contractId}", message.Link);
        if (!legacy && !paperAccepted)
            Assert.Contains(row.PaidAt!.Value.AddHours(24).ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm"), message.Body);
    }

    /// <summary>Webhook gửi thư chậm: job đã mời ký và người nuôi đã ký trước khi webhook kịp báo, thì webhook không báo lần nữa.</summary>
    [Fact]
    public async Task Slow_webhook_does_not_repeat_the_message_after_the_owner_was_invited_and_signed()
    {
        var hold = await HoldAsync();
        var before = (await OwnerInboxAsync(hold)).Count;
        var contractId = await SignAndPayAsync(hold);
        await RunJobAsync();
        await Br15Fixture.Body(await SignAsync(hold.Owner, contractId));
        Assert.Equal("Confirmed", (await RowAsync(hold)).Status);

        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IPaymentEmailNotifier>()
                .NotifyContributionPaidToOperatorAsync(hold.ContributionId, Amount, CancellationToken.None);

        Assert.Single((await OwnerInboxAsync(hold)).Skip(before));
    }

    // ---------- Nhà đầu tư rút lại ----------

    private const string NotWithdrawable = "Chỉ rút lại được khoản đã chuyển tiền mà người nuôi chưa ký sau 24 giờ.";

    private static Task<HttpResponseMessage> WithdrawAsync(Hold hold, HttpClient? client = null)
        => (client ?? hold.Investor).PostAsync($"/api/contributions/{hold.ContributionId}/withdraw", null);

    /// <summary>Giữ khoá audit cho tới khi mọi việc đều đang xếp hàng, theo đúng thứ tự gọi, rồi thả: tất cả đã bắt đầu trước khi việc đầu tiên xong.</summary>
    private async Task<T[]> QueueAsync<T>(params Func<Task<T>>[] work)
    {
        await using var gate = f.OpenDb();
        await using var transaction = await gate.Database.BeginTransactionAsync();
        await AuditChain.LockAndReadTailAsync(gate, CancellationToken.None);
        await using var watch = f.OpenDb();
        var running = new List<Task<T>>();
        foreach (var start in work)
        {
            running.Add(Task.Run(start));
            for (var i = 0; await WaitingAsync() < running.Count; i++)
            {
                Assert.True(i < 200, "Việc không xếp hàng sau khoá audit.");
                await Task.Delay(50);
            }
        }
        await transaction.CommitAsync();
        return await Task.WhenAll(running);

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
        Assert.Empty(await InvestorNoticesAsync(hold, contractId));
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
