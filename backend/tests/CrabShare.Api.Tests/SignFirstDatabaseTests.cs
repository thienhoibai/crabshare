using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Features.Funding;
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
}
