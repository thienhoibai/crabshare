using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Payments;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure.Payments;

/// <summary>
/// Cổng thanh toán nối với ngân hàng giả lập chạy riêng bên ngoài (backend/tools/CrabShare.MockBank), bật bằng
/// <c>Payments:Provider = MockBank</c>. Ngân hàng đóng vai tổ chức trung gian thanh toán (BR-053, BR-067, BR-207, BR-213):
/// mở tài khoản của Lô, nhận mã thu tiền, thực hiện lệnh chi; tiền vào và kết quả lệnh chi báo về qua webhook có chữ ký.
/// Mọi lệnh gửi sang đều ký HMAC-SHA256 bằng <c>Payments:WebhookSecret</c> ở header X-Signature, số tiền là số nguyên VND.
/// </summary>
public sealed class MockBankPaymentGateway(IHttpClientFactory http, IOptions<PaymentOptions> options, TimeProvider clock,
    ILogger<MockBankPaymentGateway> log) : IPaymentGateway, IBatchAccountProvisioner, IExternalPaymentSimulator, IIncomingCreditSink
{
    public const string HttpClientName = "MockBank";
    private const string Unavailable = "payment.provider_unavailable";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan RegisterBackoff = TimeSpan.FromSeconds(10);

    /// <summary>Mã thu tiền đã đăng ký với ngân hàng: màn hình hỏi lại mã QR 3 giây một lần, không gọi ngân hàng mỗi lần.</summary>
    private readonly ConcurrentDictionary<string, bool> registered = new();
    private long retryRegisterAfterTicks;

    public async Task<(string ProviderName, string AccountNo)> OpenBatchAccountAsync(string batchCode, CancellationToken ct)
    {
        try
        {
            var opened = await PostAsync("/api/v1/accounts", new { batchCode }, ct);
            return (opened.GetProperty("providerName").GetString()!, opened.GetProperty("accountNo").GetString()!);
        }
        catch (Exception e) when (IsBankFailure(e, ct))
        {
            log.LogError(e, "Không mở được tài khoản Lô {BatchCode} tại ngân hàng giả lập", batchCode);
            throw new BusinessRuleException(Unavailable, "Chưa mở được tài khoản của Lô vì không kết nối được ngân hàng. Kiểm tra ngân hàng giả lập rồi thử lại.");
        }
    }

    /// <summary>
    /// Nội dung QR tính tại chỗ (cùng dạng với bản giả lập trong API) nên màn hình thanh toán không phụ thuộc ngân hàng.
    /// Mặc định KHÔNG đăng ký mã thu tiền với ngân hàng: tiền vào Lô đi qua Cổng thanh toán VNPAY. Khi bật
    /// Payments:MockBank:RegisterPaymentIntents thì lần đầu thấy một mã đối chiếu sẽ đăng ký để ngân hàng tự chuyển khoản;
    /// đăng ký lỗi chỉ ghi log (vẫn chuyển khoản tay được trên trang ngân hàng) và thử lại sau ít giây.
    /// </summary>
    public async Task<VietQrPayment> CreateVietQrAsync(VietQrRequest r, CancellationToken ct)
    {
        var content = $"VIETQR|SANDBOX|{r.BatchAccountNo}|{r.Amount:0}|{r.ReferenceCode}";
        var now = clock.GetUtcNow();
        if (options.Value.MockBank.RegisterPaymentIntents && !registered.ContainsKey(r.ReferenceCode)
            && now.UtcTicks >= Interlocked.Read(ref retryRegisterAfterTicks))
        {
            try
            {
                await PostAsync("/api/v1/payment-intents", new
                {
                    accountNo = r.BatchAccountNo, amount = ToDong(r.Amount), referenceCode = r.ReferenceCode, expiresAt = r.ExpiresAt,
                }, ct);
                if (registered.Count > 20_000) registered.Clear();
                registered[r.ReferenceCode] = true;
            }
            catch (Exception e) when (IsBankFailure(e, ct))
            {
                Interlocked.Exchange(ref retryRegisterAfterTicks, now.Add(RegisterBackoff).UtcTicks);
                log.LogWarning("Chưa đăng ký được mã thu tiền {ReferenceCode} với ngân hàng giả lập: {Error}", r.ReferenceCode, e.Message);
            }
        }
        return new VietQrPayment(r.ReferenceCode, content, r.Amount, r.ExpiresAt);
    }

    /// <summary>
    /// Gửi lệnh chi sang ngân hàng. Ngân hàng trả Pending (sẽ báo kết quả qua webhook), Succeeded (đã chi ngay) hoặc Failed.
    /// Không gọi được ngân hàng thì coi là bị từ chối: lệnh sang Failed và gửi lại được với cùng mã tham chiếu (BR-208);
    /// nếu thật ra ngân hàng đã nhận thì lần gửi lại nhận về đúng lệnh cũ, và kết quả vẫn về qua webhook.
    /// </summary>
    public async Task<PayoutResult> SendPayoutAsync(PayoutRequest r, CancellationToken ct)
    {
        try
        {
            var sent = await PostAsync("/api/v1/payouts", new
            {
                fromAccountNo = r.FromBatchAccountNo, toBankCode = r.ToBankCode, toAccountNo = r.ToAccountNo, toAccountName = r.ToAccountName,
                amount = ToDong(r.Amount), reference = r.Reference, attempt = r.RequestedAt?.ToUnixTimeMilliseconds(),
            }, ct);
            return sent.GetProperty("status").GetString() switch
            {
                "Succeeded" => new PayoutResult(true, sent.GetProperty("providerTxnId").GetString()!, null),
                "Pending" => new PayoutResult(true, sent.GetProperty("payoutId").GetString()!, null, Pending: true),
                _ => new PayoutResult(false, "", Text(sent, "error") ?? "Ngân hàng từ chối lệnh chi."),
            };
        }
        catch (Exception e) when (IsBankFailure(e, ct))
        {
            log.LogWarning("Không gửi được lệnh chi {Reference} sang ngân hàng giả lập: {Error}", r.Reference, e.Message);
            return new PayoutResult(false, "", "Không kết nối được ngân hàng giả lập.");
        }
    }

    public async Task<string> PayNowAsync(string batchAccountNo, string referenceCode, long amount, CancellationToken ct)
    {
        JsonElement paid;
        try
        {
            paid = await PostAsync("/api/v1/payment-intents/pay", new { referenceCode, amount, accountNo = batchAccountNo }, ct);
        }
        catch (Exception e) when (IsBankFailure(e, ct))
        {
            log.LogWarning("Không nhờ được ngân hàng giả lập chuyển khoản cho mã {ReferenceCode}: {Error}", referenceCode, e.Message);
            throw new BusinessRuleException(Unavailable, "Không kết nối được ngân hàng giả lập.");
        }
        if (!paid.GetProperty("delivered").GetBoolean() || Text(paid, "response") is not { } response)
            throw new BusinessRuleException(Unavailable, "Ngân hàng đã ghi nhận chuyển khoản nhưng chưa báo được về CrabShare. Ngân hàng sẽ tự báo lại.");
        return response;
    }

    /// <summary>Tiền thu qua Cổng VNPAY đã về tài khoản của Lô: ngân hàng ghi có, không báo ngược lại. Lỗi thì ném ra cho nơi gọi ghi log.</summary>
    public Task RecordCreditAsync(string batchAccountNo, long amount, string providerTxnId, string content, DateTimeOffset occurredAt, CancellationToken ct)
        => PostAsync("/api/v1/credits", new { accountNo = batchAccountNo, amount, providerTxnId, content, occurredAt }, ct);

    /// <summary>Báo cho ngân hàng các tài khoản Lô đã có từ trước kèm số dư theo đối soát. Lỗi thì ném ra cho job tự thử lại.</summary>
    public Task SyncAccountsAsync(IReadOnlyList<MockBankAccountBalance> accounts, CancellationToken ct)
        => PostAsync("/api/v1/accounts/sync", new { accounts }, ct);

    private async Task<JsonElement> PostAsync(string path, object payload, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(payload, Json);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add(WebhookSignature.Header, WebhookSignature.Compute(options.Value.WebhookSecret, body));
        using var response = await http.CreateClient(HttpClientName).SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Ngân hàng giả lập trả {(int)response.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static long ToDong(decimal amount) => amount == decimal.Truncate(amount)
        ? (long)amount
        : throw new ArgumentOutOfRangeException(nameof(amount), amount, "Số tiền phải là số nguyên đồng.");

    private static string? Text(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Lỗi do ngân hàng hoặc đường truyền (không tính việc request của chính mình bị huỷ).</summary>
    private static bool IsBankFailure(Exception e, CancellationToken ct)
        => e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException
           || (e is OperationCanceledException && !ct.IsCancellationRequested);
}
