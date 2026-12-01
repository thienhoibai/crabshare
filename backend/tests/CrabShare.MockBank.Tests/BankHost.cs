using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.MockBank.Tests;

/// <summary>Đồng hồ chỉnh tay: test tự đẩy thời gian thay vì chờ thật.</summary>
public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 1, 2, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(double seconds) => now = now.AddSeconds(seconds);
}

/// <summary>CrabShare đóng thế: ghi lại mọi webhook ngân hàng gửi về và trả lời theo kịch bản của test.</summary>
public sealed class StubCrabShare : HttpMessageHandler
{
    public sealed record Received(string Path, string Body, string? Signature);

    public List<Received> Requests { get; } = [];

    /// <summary>Trả lời cho từng lần gọi kế tiếp; hết hàng chờ thì trả 200.</summary>
    public Queue<(HttpStatusCode Status, string Body)> Answers { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add(new Received(request.RequestUri!.AbsolutePath, body,
            request.Headers.TryGetValues(BankSignature.Header, out var values) ? values.Single() : null));
        var (status, text) = Answers.Count > 0 ? Answers.Dequeue() : (HttpStatusCode.OK, """{"outcome":"Matched"}""");
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}

/// <summary>Một ngân hàng giả chạy trong bộ nhớ (TestServer), vòng chạy nền tắt: test gọi từng lượt bằng <see cref="RunAsync"/>.</summary>
public sealed class BankHost : IAsyncDisposable
{
    public const string Secret = "test-secret-for-mock-bank";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public required WebApplication App { get; init; }
    public required HttpClient Client { get; init; }
    public required ManualClock Clock { get; init; }
    public required StubCrabShare CrabShare { get; init; }

    public BankLedger Ledger => App.Services.GetRequiredService<BankLedger>();
    public Task<int> RunAsync() => App.Services.GetRequiredService<BankDispatcher>().RunOnceAsync(CancellationToken.None);

    public static async Task<BankHost> StartAsync(Dictionary<string, string?>? settings = null)
    {
        var clock = new ManualClock();
        var crabShare = new StubCrabShare();
        var app = MockBankApp.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bank:CrabShareBaseUrl"] = "http://crabshare.test",
                ["Bank:WebhookSecret"] = Secret,
                ["Bank:OperatorKey"] = "",
                ["Bank:DataFile"] = "",
                ["Bank:AutoPay"] = "true",
                ["Bank:AutoPayDelaySeconds"] = "5",
                ["Bank:AutoPayout"] = "true",
                ["Bank:AutoPayoutDelaySeconds"] = "3",
                ["Bank:BackgroundLoop"] = "false",
            });
            if (settings is not null) builder.Configuration.AddInMemoryCollection(settings);
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddHttpClient(BankDispatcher.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => crabShare);
        });
        await app.StartAsync();
        return new BankHost { App = app, Client = app.GetTestClient(), Clock = clock, CrabShare = crabShare };
    }

    /// <summary>Gọi một endpoint hệ thống như CrabShare: thân JSON kèm chữ ký HMAC đúng.</summary>
    public Task<HttpResponseMessage> SignedAsync(string path, object payload, string? signature = null)
    {
        var body = payload as string ?? JsonSerializer.Serialize(payload, Json);
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add(BankSignature.Header, signature ?? BankSignature.Compute(Secret, body));
        return Client.SendAsync(request);
    }

    public async Task<JsonElement> SignedOkAsync(string path, object payload)
    {
        var response = await SignedAsync(path, payload);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync(response);
    }

    /// <summary>Gọi một endpoint của trang ngân hàng (người demo bấm).</summary>
    public async Task<HttpResponseMessage> OperatorAsync(string path, object? payload = null, string? key = null)
    {
        var request = new HttpRequestMessage(payload is null && path.EndsWith("/state") ? HttpMethod.Get : HttpMethod.Post, "/api/bank" + path);
        if (request.Method == HttpMethod.Post)
            request.Content = new StringContent(JsonSerializer.Serialize(payload ?? new { }, Json), Encoding.UTF8, "application/json");
        if (key is not null) request.Headers.Add("X-Operator-Key", key);
        return await Client.SendAsync(request);
    }

    public async Task<JsonElement> StateAsync() => await ReadAsync(await OperatorAsync("/state"));

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
    }
}
