using System.Net;
using System.Text.Json;

namespace CrabShare.MockBank.Tests;

/// <summary>
/// Ngân hàng giả lập (bên thứ ba ngoài CrabShare): chữ ký hai chiều, chống gửi trùng, tự chuyển tiền vào Lô, tự thực hiện lệnh chi,
/// báo về CrabShare đúng một lần cho mỗi giao dịch, gửi lại khi lỗi, và giữ sổ qua lần khởi động lại.
/// </summary>
public class MockBankTests
{
    private const string PaymentPath = "/api/webhooks/payment-provider";
    private const string PayoutPath = "/api/webhooks/payout-result";

    private static object Intent(string reference, long amount = 3_000_000, string account = "MBCS2612P1", double expiresInMinutes = 30, ManualClock? clock = null)
        => new { accountNo = account, amount, referenceCode = reference, expiresAt = (clock?.GetUtcNow() ?? new ManualClock().GetUtcNow()).AddMinutes(expiresInMinutes) };

    private static object Payout(string reference, long amount = 2_000_000, string account = "MBCS2612P1", long? attempt = 1)
        => new { fromAccountNo = account, toBankCode = "VCB", toAccountNo = "0123456789", toAccountName = "Trại Năm Căn", amount, reference, attempt };

    private static JsonElement Body(StubCrabShare.Received request) => JsonDocument.Parse(request.Body).RootElement;

    // ---------- Chữ ký và dữ liệu vào ----------

    [Fact]
    public async Task System_endpoints_refuse_a_missing_or_wrong_signature_and_change_nothing()
    {
        await using var bank = await BankHost.StartAsync();
        foreach (var path in new[] { "/api/v1/accounts", "/api/v1/accounts/sync", "/api/v1/payment-intents", "/api/v1/payment-intents/pay", "/api/v1/credits", "/api/v1/payouts" })
        {
            var wrong = await bank.SignedAsync(path, new { batchCode = "CS-2612-P1" }, signature: new string('0', 64));
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            Assert.Equal("bank.bad_signature", (await BankHost.ReadAsync(wrong)).GetProperty("code").GetString());
            var none = await bank.Client.PostAsync(path, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        }
        var state = await bank.StateAsync();
        Assert.Equal(0, state.GetProperty("accounts").GetArrayLength());
        Assert.Equal(0, state.GetProperty("payouts").GetArrayLength());
    }

    [Fact]
    public async Task Signature_is_checked_on_the_exact_body_bytes()
    {
        await using var bank = await BankHost.StartAsync();
        var signedFor = """{"batchCode":"CS-2612-P1"}""";
        var tampered = """{"batchCode":"CS-2612-P9"}""";
        var response = await bank.SignedAsync("/api/v1/accounts", tampered, signature: BankSignature.Compute(BankHost.Secret, signedFor));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("""{"accountNo":"MB1","amount":1000.5,"referenceCode":"GV1","expiresAt":"2026-12-02T00:00:00Z"}""")]
    [InlineData("""{"accountNo":"MB1","amount":0,"referenceCode":"GV1","expiresAt":"2026-12-02T00:00:00Z"}""")]
    [InlineData("""{"accountNo":"MB1","amount":-5,"referenceCode":"GV1","expiresAt":"2026-12-02T00:00:00Z"}""")]
    [InlineData("""{"accountNo":"MB1","amount":1000,"referenceCode":"GV01234567890123","expiresAt":"2026-12-02T00:00:00Z"}""")]
    [InlineData("not json")]
    public async Task Money_must_be_whole_positive_dong_and_payload_well_formed(string body)
    {
        await using var bank = await BankHost.StartAsync();
        var response = await bank.SignedAsync("/api/v1/payment-intents", body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("bank.bad_payload", (await BankHost.ReadAsync(response)).GetProperty("code").GetString());
    }

    // ---------- Mở tài khoản Lô ----------

    [Fact]
    public async Task Opening_a_lot_account_is_idempotent_per_batch_code()
    {
        await using var bank = await BankHost.StartAsync();
        var first = await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
        var again = await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "cs-2612-p1" });
        var other = await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P2" });

        Assert.Equal("MBCS2612P1", first.GetProperty("accountNo").GetString());
        Assert.Equal(first.GetProperty("accountNo").GetString(), again.GetProperty("accountNo").GetString());
        Assert.NotEqual(first.GetProperty("accountNo").GetString(), other.GetProperty("accountNo").GetString());
        Assert.Equal(BankLedger.ProviderName, first.GetProperty("providerName").GetString());
        var accounts = (await bank.StateAsync()).GetProperty("accounts");
        Assert.Equal(2, accounts.GetArrayLength());
        Assert.All(accounts.EnumerateArray(), a => Assert.Equal(0, a.GetProperty("balance").GetInt64()));
    }

    [Fact]
    public async Task Sync_adopts_unknown_accounts_with_their_reconciled_balance_and_leaves_known_ones_alone()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
        var accounts = new[]
        {
            new { accountNo = "SBXCS2609P1", batchCode = "CS-2609-P1", balance = 315_000_000L },
            new { accountNo = "MBCS2612P1", batchCode = "CS-2612-P1", balance = 999L },
        };
        var first = await bank.SignedOkAsync("/api/v1/accounts/sync", new { accounts });
        var second = await bank.SignedOkAsync("/api/v1/accounts/sync", new { accounts });

        Assert.Equal(1, first.GetProperty("created").GetInt32());
        Assert.Equal(0, second.GetProperty("created").GetInt32());
        Assert.Equal(315_000_000, bank.Ledger.BalanceOf("SBXCS2609P1"));
        Assert.True(bank.Ledger.FindAccount("SBXCS2609P1")!.Adopted);
        Assert.Equal(0, bank.Ledger.BalanceOf("MBCS2612P1"));
    }

    [Fact]
    public async Task An_account_first_seen_in_a_payout_gets_its_opening_balance_at_the_next_sync()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000001", amount: 85_000_000, account: "SBXCS2609P1"));
        bank.Clock.Advance(3);
        await bank.RunAsync();
        Assert.False(bank.Ledger.FindAccount("SBXCS2609P1")!.OpeningKnown);

        // CrabShare đã ghi giao dịch chi 85 triệu, số dư theo đối soát còn 230 triệu
        await bank.SignedOkAsync("/api/v1/accounts/sync", new { accounts = new[] { new { accountNo = "SBXCS2609P1", batchCode = "CS-2609-P1", balance = 230_000_000L } } });

        Assert.True(bank.Ledger.FindAccount("SBXCS2609P1")!.OpeningKnown);
        Assert.Equal(230_000_000, bank.Ledger.BalanceOf("SBXCS2609P1"));
    }

    // ---------- Tiền vào Lô ----------

    [Fact]
    public async Task Auto_pay_transfers_exactly_once_after_the_delay_and_reports_with_a_valid_signature()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
        var registered = await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0123456789A", clock: bank.Clock));
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0123456789A", clock: bank.Clock)); // màn hình hỏi lại mã QR
        Assert.Equal("Pending", registered.GetProperty("status").GetString());

        bank.Clock.Advance(4.9);
        await bank.RunAsync();
        Assert.Empty(bank.CrabShare.Requests);

        bank.Clock.Advance(0.2);
        await bank.RunAsync();
        await bank.RunAsync();
        bank.Clock.Advance(60);
        await bank.RunAsync();

        var webhook = Assert.Single(bank.CrabShare.Requests);
        Assert.Equal(PaymentPath, webhook.Path);
        Assert.Equal(BankSignature.Compute(BankHost.Secret, webhook.Body), webhook.Signature);
        var body = Body(webhook);
        Assert.Equal("MBCS2612P1", body.GetProperty("accountNo").GetString());
        Assert.Equal(3_000_000, body.GetProperty("amount").GetInt64());
        Assert.Contains("GV0123456789A", body.GetProperty("content").GetString());
        Assert.StartsWith("MBI-", body.GetProperty("providerTxnId").GetString());
        Assert.Contains("\"amount\":3000000,", webhook.Body); // số nguyên đồng, không có phần thập phân

        var state = await bank.StateAsync();
        Assert.Equal(0, state.GetProperty("intents").GetArrayLength());
        Assert.Equal(1, state.GetProperty("transactions").GetArrayLength());
        Assert.Equal("Delivered", state.GetProperty("deliveries")[0].GetProperty("status").GetString());
        Assert.Equal(3_000_000, bank.Ledger.BalanceOf("MBCS2612P1"));
    }

    [Fact]
    public async Task An_expired_intent_is_closed_and_never_paid()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPayDelaySeconds"] = "120" });
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000B", expiresInMinutes: 1, clock: bank.Clock));

        bank.Clock.Advance(121);
        await bank.RunAsync();

        Assert.Empty(bank.CrabShare.Requests);
        Assert.Equal(0, (await bank.StateAsync()).GetProperty("transactions").GetArrayLength());
        var late = await bank.OperatorAsync("/intents/GV0000000000B/pay");
        Assert.Equal(HttpStatusCode.OK, late.StatusCode); // người trả vẫn có thể chuyển trễ: CrabShare sẽ ghi nhận là trả trễ và hoàn tiền
    }

    [Fact]
    public async Task With_auto_pay_off_money_moves_only_when_the_operator_presses_and_only_once()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPay"] = "false" });
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000C", clock: bank.Clock));
        bank.Clock.Advance(600);
        await bank.RunAsync();
        Assert.Empty(bank.CrabShare.Requests);

        var paid = await BankHost.ReadAsync(await bank.OperatorAsync("/intents/GV0000000000C/pay"));
        var again = await BankHost.ReadAsync(await bank.OperatorAsync("/intents/GV0000000000C/pay"));

        Assert.True(paid.GetProperty("delivered").GetBoolean());
        Assert.Equal(paid.GetProperty("txnId").GetString(), again.GetProperty("txnId").GetString());
        Assert.Single(bank.CrabShare.Requests);
        Assert.Equal(3_000_000, bank.Ledger.BalanceOf("MBCS2612P1"));
    }

    [Fact]
    public async Task Turning_auto_pay_on_schedules_waiting_intents()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPay"] = "false" });
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000D", clock: bank.Clock));

        Assert.Equal(HttpStatusCode.OK, (await bank.OperatorAsync("/settings", new { autoPay = true, autoPayDelaySeconds = 2 })).StatusCode);
        bank.Clock.Advance(2);
        await bank.RunAsync();

        Assert.Single(bank.CrabShare.Requests);
    }

    [Fact]
    public async Task Manual_transfer_from_pasted_qr_content_settles_the_matching_intent()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000E", clock: bank.Clock));

        var transfer = await bank.OperatorAsync("/transfers", new { qr = "VIETQR|SANDBOX|MBCS2612P1|3000000|GV0000000000E" });
        bank.Clock.Advance(30);
        await bank.RunAsync(); // mã đã trả tay: ngân hàng không tự chuyển lần nữa

        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
        var webhook = Assert.Single(bank.CrabShare.Requests);
        Assert.Equal(3_000_000, Body(webhook).GetProperty("amount").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await bank.OperatorAsync("/transfers", new { qr = "VIETQR|SANDBOX|MBCS2612P1|ba trieu|GV1" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bank.OperatorAsync("/transfers", new { accountNo = "KHONG-CO", amount = 1000, content = "x" })).StatusCode);
    }

    [Fact]
    public async Task Pay_now_for_crabshare_delivers_inline_and_returns_crabshare_answer()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPay"] = "false" });
        bank.CrabShare.Answers.Enqueue((HttpStatusCode.OK, """{"outcome":"Matched","referenceCode":"GV0000000000F"}"""));

        var paid = await bank.SignedOkAsync("/api/v1/payment-intents/pay", new { referenceCode = "gv0000000000f", amount = 4_000_000, accountNo = "SBXOLD" });

        Assert.True(paid.GetProperty("delivered").GetBoolean());
        Assert.Contains("Matched", paid.GetProperty("response").GetString());
        Assert.Equal(4_000_000, Body(Assert.Single(bank.CrabShare.Requests)).GetProperty("amount").GetInt64());
        var unknown = await bank.SignedAsync("/api/v1/payment-intents/pay", new { referenceCode = "GVKHONGCO" });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task A_credit_collected_through_vnpay_is_booked_once_and_never_reported_back()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
        var credit = new { accountNo = "MBCS2612P1", amount = 12_000_000, providerTxnId = "VNP14226112", content = "GV0123456789A VNPAY NCB", occurredAt = bank.Clock.GetUtcNow() };

        var first = await bank.SignedOkAsync("/api/v1/credits", credit);
        var again = await bank.SignedOkAsync("/api/v1/credits", credit); // CrabShare báo lại (IPN rồi tới trang trả về)
        bank.Clock.Advance(600);
        await bank.RunAsync();

        Assert.Equal(first.GetProperty("txnId").GetString(), again.GetProperty("txnId").GetString());
        Assert.Equal(12_000_000, bank.Ledger.BalanceOf("MBCS2612P1"));
        var transaction = Assert.Single((await bank.StateAsync()).GetProperty("transactions").EnumerateArray());
        Assert.Equal("In", transaction.GetProperty("direction").GetString());
        Assert.Equal("Cổng thanh toán VNPAY", transaction.GetProperty("counterparty").GetString());
        Assert.Equal("VNP14226112", transaction.GetProperty("externalRef").GetString());
        Assert.Empty(bank.CrabShare.Requests); // CrabShare đã ghi nhận từ VNPAY, ngân hàng không báo có lần nữa
        Assert.Equal(0, (await bank.StateAsync()).GetProperty("deliveries").GetArrayLength());

        var bad = await bank.SignedAsync("/api/v1/credits", new { accountNo = "MBCS2612P1", amount = 0, providerTxnId = "VNP2" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Money_credited_through_vnpay_can_then_be_paid_out_by_the_bank()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
        await bank.SignedOkAsync("/api/v1/credits", new { accountNo = "MBCS2612P1", amount = 6_000_000, providerTxnId = "VNP1" });

        await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000050", amount: 2_000_000));
        bank.Clock.Advance(3);
        await bank.RunAsync();

        Assert.Equal(4_000_000, bank.Ledger.BalanceOf("MBCS2612P1"));
        Assert.Equal(PayoutPath, Assert.Single(bank.CrabShare.Requests).Path);
    }

    // ---------- Báo về CrabShare ----------

    [Fact]
    public async Task A_failed_report_is_retried_with_backoff_until_crabshare_accepts_it()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPayDelaySeconds"] = "0" });
        bank.CrabShare.Answers.Enqueue((HttpStatusCode.InternalServerError, "{}"));
        bank.CrabShare.Answers.Enqueue((HttpStatusCode.ServiceUnavailable, "{}"));
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000G", clock: bank.Clock));

        await bank.RunAsync();   // lần 1: 500
        await bank.RunAsync();   // chưa tới giờ gửi lại
        Assert.Single(bank.CrabShare.Requests);
        bank.Clock.Advance(2);
        await bank.RunAsync();   // lần 2: 503
        bank.Clock.Advance(5);
        await bank.RunAsync();   // lần 3: 200

        Assert.Equal(3, bank.CrabShare.Requests.Count);
        Assert.Single(bank.CrabShare.Requests.Select(r => r.Body).Distinct()); // cùng một thân, cùng mã giao dịch
        var delivery = (await bank.StateAsync()).GetProperty("deliveries")[0];
        Assert.Equal("Delivered", delivery.GetProperty("status").GetString());
        Assert.Equal(3, delivery.GetProperty("attempts").GetInt32());
        Assert.Equal(1, (await bank.StateAsync()).GetProperty("transactions").GetArrayLength());
    }

    [Fact]
    public async Task A_report_crabshare_rejects_is_not_retried_automatically()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPayDelaySeconds"] = "0" });
        bank.CrabShare.Answers.Enqueue((HttpStatusCode.UnprocessableEntity, """{"code":"payment.unknown_account"}"""));
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000H", clock: bank.Clock));

        await bank.RunAsync();
        bank.Clock.Advance(600);
        await bank.RunAsync();

        Assert.Single(bank.CrabShare.Requests);
        Assert.Equal("Rejected", (await bank.StateAsync()).GetProperty("deliveries")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Replay_sends_the_same_signed_body_again()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPayDelaySeconds"] = "0" });
        await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000J", clock: bank.Clock));
        await bank.RunAsync();
        var deliveryId = (await bank.StateAsync()).GetProperty("deliveries")[0].GetProperty("id").GetInt64();
        bank.CrabShare.Answers.Enqueue((HttpStatusCode.OK, """{"outcome":"Duplicate"}"""));

        var replayed = await BankHost.ReadAsync(await bank.OperatorAsync($"/deliveries/{deliveryId}/replay"));

        Assert.Equal(2, bank.CrabShare.Requests.Count);
        Assert.Equal(bank.CrabShare.Requests[0].Body, bank.CrabShare.Requests[1].Body);
        Assert.Equal(bank.CrabShare.Requests[0].Signature, bank.CrabShare.Requests[1].Signature);
        Assert.Contains("Duplicate", replayed.GetProperty("lastResponse").GetString());
        Assert.Equal(1, (await bank.StateAsync()).GetProperty("transactions").GetArrayLength()); // phát lại không sinh thêm tiền
    }

    // ---------- Lệnh chi ----------

    [Fact]
    public async Task A_payout_is_idempotent_by_reference_and_reported_once_when_executed()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
        await bank.OperatorAsync("/transfers", new { accountNo = "MBCS2612P1", amount = 6_000_000, content = "von gop" });
        bank.CrabShare.Requests.Clear();

        var first = await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000012", attempt: 111));
        var again = await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000012", attempt: 222)); // CrabShare gửi lại khi còn chờ
        Assert.Equal("Pending", first.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("payoutId").GetString(), again.GetProperty("payoutId").GetString());

        bank.Clock.Advance(2.9);
        await bank.RunAsync();
        Assert.Empty(bank.CrabShare.Requests);
        bank.Clock.Advance(0.2);
        await bank.RunAsync();
        await bank.RunAsync();

        var webhook = Assert.Single(bank.CrabShare.Requests);
        Assert.Equal(PayoutPath, webhook.Path);
        Assert.Equal(BankSignature.Compute(BankHost.Secret, webhook.Body), webhook.Signature);
        var body = Body(webhook);
        Assert.Equal("Succeeded", body.GetProperty("status").GetString());
        Assert.Equal("CHI00000012", body.GetProperty("reference").GetString());
        Assert.Equal(2_000_000, body.GetProperty("amount").GetInt64());
        Assert.Equal(222, body.GetProperty("attempt").GetInt64()); // dấu của lần gửi mới nhất
        Assert.StartsWith("MBO-", body.GetProperty("providerTxnId").GetString());
        Assert.Equal(4_000_000, bank.Ledger.BalanceOf("MBCS2612P1"));

        // Gửi lại sau khi đã chi: trả lại đúng kết quả cũ, không chi lần hai
        var after = await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000012", attempt: 333));
        Assert.Equal("Succeeded", after.GetProperty("status").GetString());
        Assert.Equal(body.GetProperty("providerTxnId").GetString(), after.GetProperty("providerTxnId").GetString());
        Assert.Equal(4_000_000, bank.Ledger.BalanceOf("MBCS2612P1"));
    }

    [Fact]
    public async Task A_rejected_payout_reports_failure_and_the_resend_is_a_new_attempt()
    {
        await using var bank = await BankHost.StartAsync();
        await bank.OperatorAsync("/settings", new { rejectNextPayout = true });

        await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000020", attempt: 1));
        bank.Clock.Advance(3);
        await bank.RunAsync();
        var failed = Body(Assert.Single(bank.CrabShare.Requests));
        Assert.Equal("Failed", failed.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(failed.GetProperty("error").GetString()));
        Assert.Equal(1, failed.GetProperty("attempt").GetInt64());
        Assert.Equal(0, (await bank.StateAsync()).GetProperty("transactions").GetArrayLength());

        var resent = await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000020", attempt: 2));
        Assert.Equal("Pending", resent.GetProperty("status").GetString());
        bank.Clock.Advance(3);
        await bank.RunAsync();

        var succeeded = Body(bank.CrabShare.Requests[1]);
        Assert.Equal("Succeeded", succeeded.GetProperty("status").GetString());
        Assert.Equal(2, succeeded.GetProperty("attempt").GetInt64());
        Assert.False((await bank.StateAsync()).GetProperty("settings").GetProperty("rejectNextPayout").GetBoolean()); // công tắc chỉ dùng một lần
    }

    [Fact]
    public async Task With_auto_payout_off_the_operator_executes_or_rejects_by_hand()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPayout"] = "false" });
        var one = (await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000030"))).GetProperty("payoutId").GetString();
        var two = (await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000031"))).GetProperty("payoutId").GetString();
        bank.Clock.Advance(600);
        await bank.RunAsync();
        Assert.Empty(bank.CrabShare.Requests);

        Assert.Equal(HttpStatusCode.OK, (await bank.OperatorAsync($"/payouts/{one}/execute")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bank.OperatorAsync($"/payouts/{two}/reject", new { reason = "Sai số tài khoản nhận" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await bank.OperatorAsync($"/payouts/{one}/execute")).StatusCode);
        await bank.RunAsync();

        Assert.Equal(["Succeeded", "Failed"], bank.CrabShare.Requests.Select(r => Body(r).GetProperty("status").GetString()));
        Assert.Equal("Sai số tài khoản nhận", Body(bank.CrabShare.Requests[1]).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Zero_delay_auto_payout_answers_in_the_same_call_without_a_webhook()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:AutoPayoutDelaySeconds"] = "0" });

        var paid = await bank.SignedOkAsync("/api/v1/payouts", Payout("CHI00000040"));
        await bank.RunAsync();

        Assert.Equal("Succeeded", paid.GetProperty("status").GetString());
        Assert.StartsWith("MBO-", paid.GetProperty("providerTxnId").GetString());
        Assert.Empty(bank.CrabShare.Requests);
    }

    // ---------- Sổ và trang ngân hàng ----------

    [Fact]
    public async Task The_ledger_survives_a_restart_and_new_transaction_ids_do_not_collide()
    {
        var file = Path.Combine(Path.GetTempPath(), $"mock-bank-test-{Guid.NewGuid():N}", "bank.json");
        try
        {
            string firstTxn;
            await using (var bank = await BankHost.StartAsync(new() { ["Bank:DataFile"] = file, ["Bank:AutoPayDelaySeconds"] = "0" }))
            {
                await bank.SignedOkAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" });
                await bank.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000K", clock: bank.Clock));
                await bank.RunAsync();
                firstTxn = (await bank.StateAsync()).GetProperty("transactions")[0].GetProperty("txnId").GetString()!;
            }

            await using var restarted = await BankHost.StartAsync(new() { ["Bank:DataFile"] = file, ["Bank:AutoPayDelaySeconds"] = "0" });
            Assert.Equal(3_000_000, restarted.Ledger.BalanceOf("MBCS2612P1"));
            await restarted.SignedOkAsync("/api/v1/payment-intents", Intent("GV0000000000L", clock: restarted.Clock));
            await restarted.RunAsync();

            var transactions = (await restarted.StateAsync()).GetProperty("transactions").EnumerateArray().Select(t => t.GetProperty("txnId").GetString()).ToList();
            Assert.Equal(2, transactions.Distinct().Count());
            Assert.Contains(firstTxn, transactions);
            Assert.Equal(6_000_000, restarted.Ledger.BalanceOf("MBCS2612P1"));
        }
        finally
        {
            if (Directory.Exists(Path.GetDirectoryName(file))) Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public async Task The_bank_page_api_needs_the_operator_key_when_one_is_configured()
    {
        await using var bank = await BankHost.StartAsync(new() { ["Bank:OperatorKey"] = "khoa-van-hanh" });

        Assert.Equal(HttpStatusCode.Unauthorized, (await bank.OperatorAsync("/state")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bank.OperatorAsync("/transfers", new { accountNo = "MB1", amount = 1000 }, key: "sai")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bank.OperatorAsync("/state", key: "khoa-van-hanh")).StatusCode);
        // Lệnh từ CrabShare không dùng khoá vận hành mà dùng chữ ký
        Assert.Equal(HttpStatusCode.OK, (await bank.SignedAsync("/api/v1/accounts", new { batchCode = "CS-2612-P1" })).StatusCode);
    }

    [Fact]
    public async Task Health_endpoint_answers()
    {
        await using var bank = await BankHost.StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await bank.Client.GetAsync("/health")).StatusCode);
    }
}
