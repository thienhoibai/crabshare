using System.Text;
using Microsoft.Extensions.Options;

namespace CrabShare.MockBank;

/// <summary>
/// Vòng chạy nền của ngân hàng giả: nửa giây một lần làm các việc tự động đã tới giờ (tự chuyển khoản, tự chi) rồi gửi
/// các lần báo đang chờ về CrabShare, có ký HMAC ở header X-Signature. Gửi lỗi thì sổ tự lên lịch gửi lại.
/// Ngân hàng không bao giờ báo về CrabShare bên trong lúc đang trả lời một lệnh của CrabShare: CrabShare còn đang giữ
/// giao dịch CSDL của lệnh đó, báo chen vào sẽ phải chờ nhau.
/// </summary>
public sealed class BankDispatcher(BankLedger ledger, IHttpClientFactory http, IOptions<BankOptions> options,
    ILogger<BankDispatcher> log) : BackgroundService
{
    public const string HttpClientName = "CrabShareWebhook";
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);
    private readonly SemaphoreSlim sending = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.BackgroundLoop)
        {
            log.LogInformation("Vòng chạy nền của ngân hàng giả đang tắt (Bank:BackgroundLoop = false)");
            return;
        }
        using var timer = new PeriodicTimer(Tick);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.LogError(e, "Vòng chạy nền của ngân hàng giả gặp lỗi, sẽ chạy lại");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // dịch vụ đang tắt
        }
    }

    /// <summary>Một lượt: làm việc tự động tới giờ rồi gửi mọi lần báo tới hạn. Trả về số việc đã làm.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var done = ledger.RunDue();
        await sending.WaitAsync(ct);
        try
        {
            foreach (var delivery in ledger.DueDeliveries())
            {
                await SendAsync(delivery, ct);
                done++;
            }
        }
        finally
        {
            sending.Release();
        }
        return done;
    }

    /// <summary>Gửi ngay một lần báo (chuyển khoản tay, phát lại) và trả về kết quả CrabShare trả lời.</summary>
    public async Task<WebhookDelivery> DeliverNowAsync(long deliveryId, CancellationToken ct)
    {
        await sending.WaitAsync(ct);
        try
        {
            var delivery = ledger.FindDelivery(deliveryId) ?? throw new BankException(404, "bank.delivery_not_found", "Không tìm thấy lần báo này.");
            return delivery.Status == "Pending" ? await SendAsync(delivery, ct) : delivery;
        }
        finally
        {
            sending.Release();
        }
    }

    private async Task<WebhookDelivery> SendAsync(WebhookDelivery delivery, CancellationToken ct)
    {
        var o = options.Value;
        if (!Uri.TryCreate(o.CrabShareBaseUrl, UriKind.Absolute, out var baseUri))
            return ledger.RecordDelivery(delivery.Id, null, null, "Chưa cấu hình địa chỉ CrabShare (Bank:CrabShareBaseUrl).");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, delivery.Path))
            {
                Content = new StringContent(delivery.Body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Add(BankSignature.Header, BankSignature.Compute(o.WebhookSecret, delivery.Body));
            using var response = await http.CreateClient(HttpClientName).SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            var recorded = ledger.RecordDelivery(delivery.Id, (int)response.StatusCode, text, null);
            if (recorded.Status != "Delivered")
                log.LogWarning("CrabShare trả {Status} cho lần báo {Label}: {Response}", (int)response.StatusCode, delivery.Label, recorded.LastResponse);
            return recorded;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Không gửi được lần báo {Label} tới CrabShare: {Error}", delivery.Label, e.Message);
            return ledger.RecordDelivery(delivery.Id, null, null, e.Message);
        }
    }
}
