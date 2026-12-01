using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrabShare.MockBank;

/// <summary>
/// Ngân hàng giả lập: một dịch vụ bên thứ ba chạy riêng, đóng vai tổ chức trung gian thanh toán của CrabShare.
/// Không dùng chung tiến trình hay cơ sở dữ liệu với CrabShare; hai bên chỉ nói chuyện qua HTTP có chữ ký HMAC.
/// CrabShare gọi sang: mở tài khoản Lô, đăng ký mã thu tiền, gửi lệnh chi (/api/v1/...).
/// Ngân hàng gọi về: báo có và báo kết quả lệnh chi (webhook). Người demo xem và bấm tay ở trang / (/api/bank/...).
/// </summary>
public static class MockBankApp
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddOptions<BankOptions>().BindConfiguration(BankOptions.Section);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<BankLedger>();
        builder.Services.AddSingleton<BankDispatcher>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<BankDispatcher>());
        builder.Services.AddHttpClient(BankDispatcher.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        configure?.Invoke(builder);

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            try
            {
                await next();
            }
            catch (BankException e)
            {
                context.Response.StatusCode = e.StatusCode;
                await context.Response.WriteAsJsonAsync(new { code = e.Code, message = e.Message });
            }
        });
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "crabshare-mock-bank" }));
        MapSystemEndpoints(app);
        MapOperatorEndpoints(app);
        return app;
    }

    // ---------- CrabShare gọi sang (bắt buộc có chữ ký) ----------

    private static void MapSystemEndpoints(WebApplication app)
    {
        var api = app.MapGroup("/api/v1");

        api.MapPost("/accounts", async (HttpContext http, BankLedger ledger, IOptions<BankOptions> options) =>
        {
            var req = await ReadSignedAsync<OpenAccountRequest>(http, options.Value);
            var account = ledger.OpenAccount(req.BatchCode);
            return Results.Ok(new { providerName = BankLedger.ProviderName, accountNo = account.AccountNo });
        });

        api.MapPost("/accounts/sync", async (HttpContext http, BankLedger ledger, IOptions<BankOptions> options) =>
        {
            var req = await ReadSignedAsync<SyncAccountsRequest>(http, options.Value);
            var (created, updated) = ledger.SyncAccounts(req.Accounts ?? []);
            return Results.Ok(new { created, updated });
        });

        api.MapPost("/payment-intents", async (HttpContext http, BankLedger ledger, IOptions<BankOptions> options) =>
        {
            var req = await ReadSignedAsync<RegisterIntentRequest>(http, options.Value);
            var intent = ledger.RegisterIntent(req.AccountNo, req.Amount, req.ReferenceCode, req.ExpiresAt);
            return Results.Ok(new { referenceCode = intent.ReferenceCode, status = intent.Status, autoPayAt = intent.PayAt });
        });

        // CrabShare nhờ "người trả chuyển khoản ngay" (nút giả lập trên web CrabShare): ngân hàng ghi tiền vào rồi báo có ngay.
        // Lúc này CrabShare không giữ giao dịch CSDL nào nên báo có trong lúc trả lời là an toàn.
        api.MapPost("/payment-intents/pay", async (HttpContext http, BankLedger ledger, BankDispatcher dispatcher, IOptions<BankOptions> options, CancellationToken ct) =>
        {
            var req = await ReadSignedAsync<PayIntentRequest>(http, options.Value);
            var result = ledger.PayIntent(req.ReferenceCode, req.Amount, req.AccountNo);
            var delivery = await dispatcher.DeliverNowAsync(result.DeliveryId, ct);
            return Results.Ok(Describe(result.Transaction, delivery));
        });

        // Tiền thu qua Cổng VNPAY đã về tài khoản của Lô: ghi có vào sổ ngân hàng, không báo ngược về CrabShare.
        api.MapPost("/credits", async (HttpContext http, BankLedger ledger, IOptions<BankOptions> options) =>
        {
            var req = await ReadSignedAsync<CreditRequest>(http, options.Value);
            var txn = ledger.RecordCredit(req.AccountNo, req.Amount, req.ProviderTxnId, req.Content, req.OccurredAt);
            return Results.Ok(new { txnId = txn.TxnId, accountNo = txn.AccountNo, amount = txn.Amount });
        });

        api.MapPost("/payouts", async (HttpContext http, BankLedger ledger, IOptions<BankOptions> options) =>
        {
            var req = await ReadSignedAsync<PayoutCommand>(http, options.Value);
            var order = ledger.CreatePayout(req);
            return Results.Ok(new { payoutId = order.PayoutId, status = order.Status, providerTxnId = order.TxnId, error = order.Error });
        });
    }

    // ---------- Trang ngân hàng (người demo) ----------

    private static void MapOperatorEndpoints(WebApplication app)
    {
        var bank = app.MapGroup("/api/bank").AddEndpointFilter(async (context, next) =>
        {
            var key = context.HttpContext.RequestServices.GetRequiredService<IOptions<BankOptions>>().Value.OperatorKey;
            if (!string.IsNullOrEmpty(key) && context.HttpContext.Request.Headers["X-Operator-Key"] != key)
                throw new BankException(401, "bank.operator_key_required", "Cần mã vận hành của ngân hàng giả.");
            return await next(context);
        });

        bank.MapGet("/state", (BankLedger ledger, IOptions<BankOptions> options) => Results.Ok(ledger.Snapshot(options.Value.CrabShareBaseUrl)));

        bank.MapPost("/settings", (SettingsRequest req, BankLedger ledger)
            => Results.Ok(ledger.UpdateSettings(req.AutoPay, req.AutoPayDelaySeconds, req.AutoPayout, req.AutoPayoutDelaySeconds, req.RejectNextPayout)));

        bank.MapPost("/transfers", async (TransferRequest req, BankLedger ledger, BankDispatcher dispatcher, CancellationToken ct) =>
        {
            var (accountNo, amount, content) = (req.AccountNo ?? "", req.Amount ?? 0, req.Content);
            if (!string.IsNullOrWhiteSpace(req.Qr))
            {
                // Nội dung QR của CrabShare: VIETQR|SANDBOX|số tài khoản Lô|số tiền|mã đối chiếu
                var parts = req.Qr.Trim().Split('|');
                if (parts.Length != 5 || parts[0] != "VIETQR" || !long.TryParse(parts[3], out amount))
                    throw new BankException(400, "bank.bad_qr", "Nội dung QR không đúng dạng VIETQR|SANDBOX|tài khoản|số tiền|mã.");
                (accountNo, content) = (parts[2], $"{parts[4]} chuyen khoan");
            }
            var result = ledger.Transfer(accountNo, amount, content);
            var delivery = await dispatcher.DeliverNowAsync(result.DeliveryId, ct);
            return Results.Ok(Describe(result.Transaction, delivery));
        });

        bank.MapPost("/intents/{referenceCode}/pay", async (string referenceCode, BankLedger ledger, BankDispatcher dispatcher, CancellationToken ct) =>
        {
            var result = ledger.PayIntent(referenceCode);
            var delivery = await dispatcher.DeliverNowAsync(result.DeliveryId, ct);
            return Results.Ok(Describe(result.Transaction, delivery));
        });

        bank.MapPost("/payouts/{payoutId}/execute", (string payoutId, BankLedger ledger) => Results.Ok(ledger.ExecutePayout(payoutId)));

        bank.MapPost("/payouts/{payoutId}/reject", (string payoutId, RejectRequest? req, BankLedger ledger)
            => Results.Ok(ledger.RejectPayout(payoutId, req?.Reason)));

        bank.MapPost("/deliveries/{id:long}/replay", async (long id, BankLedger ledger, BankDispatcher dispatcher, CancellationToken ct)
            => Results.Ok(await dispatcher.DeliverNowAsync(ledger.Replay(id), ct)));
    }

    private static object Describe(BankTransaction txn, WebhookDelivery delivery) => new
    {
        txnId = txn.TxnId, accountNo = txn.AccountNo, amount = txn.Amount, content = txn.Content,
        delivered = delivery.Status == "Delivered", deliveryStatus = delivery.Status,
        statusCode = delivery.LastStatusCode, response = delivery.LastResponse, error = delivery.LastError,
    };

    /// <summary>Đọc thân request dạng chuỗi thô, kiểm chữ ký HMAC trên đúng từng byte rồi mới giải mã JSON.</summary>
    private static async Task<T> ReadSignedAsync<T>(HttpContext http, BankOptions options)
    {
        string body;
        using (var reader = new StreamReader(http.Request.Body))
            body = await reader.ReadToEndAsync(http.RequestAborted);
        if (!BankSignature.Verify(options.WebhookSecret, body, http.Request.Headers[BankSignature.Header]))
            throw new BankException(401, "bank.bad_signature", "Chữ ký không hợp lệ.");
        try
        {
            return JsonSerializer.Deserialize<T>(body, Json) ?? throw new JsonException("Thân request rỗng.");
        }
        catch (JsonException)
        {
            throw new BankException(400, "bank.bad_payload", "Thân request không đúng định dạng JSON mong đợi.");
        }
    }
}

public sealed record OpenAccountRequest(string BatchCode);
public sealed record SyncAccountsRequest(List<AccountSyncItem>? Accounts);
public sealed record RegisterIntentRequest(string AccountNo, long Amount, string ReferenceCode, DateTimeOffset ExpiresAt);
public sealed record PayIntentRequest(string ReferenceCode, long? Amount, string? AccountNo);
public sealed record CreditRequest(string AccountNo, long Amount, string ProviderTxnId, string? Content, DateTimeOffset? OccurredAt);
public sealed record SettingsRequest(bool? AutoPay, int? AutoPayDelaySeconds, bool? AutoPayout, int? AutoPayoutDelaySeconds, bool? RejectNextPayout);
public sealed record TransferRequest(string? AccountNo, long? Amount, string? Content, string? Qr);
public sealed record RejectRequest(string? Reason);

public static class EntryPoint
{
    public static void Main(string[] args) => MockBankApp.Build(args).Run();
}
