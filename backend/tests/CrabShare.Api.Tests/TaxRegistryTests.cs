using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Features.Operators;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Tests;

/// <summary>Tra dữ liệu Thuế: dạng dữ liệu theo trang demo của Casso (open.casso.vn/api-tra-cuu-mst) ngày 2026-12-23, không gọi ra mạng.</summary>
public class TaxRegistryTests
{
    private const string Household = """{"requestId":"a","household":{"taxCode":"080066008592","name":"HỘ KINH DOANH MẪU","address":"Lâm Đồng","taxDepartment":"Thuế cơ sở 1","status":"NNT đang hoạt động","source":"gdt"},"isSample":true}""";
    private const string Business = """{"requestId":"b","business":{"taxCode":"0316794479","name":"CÔNG TY MẪU","address":"TP HCM","taxDepartment":"Sở KH&ĐT","status":"NNT ngừng hoạt động","source":"state-registry"}}""";

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> lookup) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add($"{request.Method} {request.RequestUri}");
            if (request.RequestUri!.AbsolutePath != "/oauth/token") return lookup(request);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal(("id", "secret"), (body.GetProperty("app_id").GetString(), body.GetProperty("app_secret").GetString()));
            return Reply(HttpStatusCode.OK, $$"""{"access_token":"jwt-{{Calls.Count}}"}""");
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static CassoTaxRegistry Casso(Handler handler, CassoTaxCache? cache = null)
        => new(new HttpClient(handler), Options.Create(new TaxRegistryOptions { Mode = "Casso", AppId = "id", AppSecret = "secret" }), cache ?? new(), TimeProvider.System);

    private static TaxRegistryQuery Query(string taxCode) => new(taxCode, "Tên trong hồ sơ", "Địa chỉ trong hồ sơ");

    [Fact]
    public async Task Casso_picks_the_endpoint_by_code_length_sends_only_the_code_and_reuses_token_and_result()
    {
        var handler = new Handler(r => Reply(HttpStatusCode.OK, r.RequestUri!.AbsolutePath.Contains("household") ? Household : Business));
        var casso = Casso(handler);

        var household = await casso.FindAsync(Query("080066008592"), default);
        Assert.Equal(new TaxRegistryRecord("HỘ KINH DOANH MẪU", "Lâm Đồng", "Thuế cơ sở 1", "NNT đang hoạt động", true), household);
        var business = await casso.FindAsync(Query("0316794479"), default);
        Assert.False(business!.Simulated);
        Assert.False(TaxRegistryStatus.IsActive(business.Status));
        await casso.FindAsync(Query("0316794479"), default);

        Assert.Equal([
            "POST https://openapi.casso.vn/oauth/token",
            "GET https://openapi.casso.vn/idkit/v1/household/080066008592",
            "GET https://openapi.casso.vn/idkit/v1/business/0316794479",
        ], handler.Calls);
    }

    [Fact]
    public async Task Casso_refreshes_a_revoked_token_once()
    {
        var handler = new Handler(r => r.Headers.Authorization!.Parameter == "jwt-1" ? Reply(HttpStatusCode.Unauthorized, "{}") : Reply(HttpStatusCode.OK, Business));
        Assert.NotNull(await Casso(handler).FindAsync(Query("0316794479"), default));
        Assert.Equal(4, handler.Calls.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{}")]
    [InlineData(HttpStatusCode.BadGateway, "lỗi")]
    [InlineData(HttpStatusCode.OK, "không phải json")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, Household)] // trả về mã của người khác
    public async Task Casso_failures_are_unavailable_and_never_cached(HttpStatusCode status, string body)
    {
        var handler = new Handler(_ => Reply(status, body));
        var casso = Casso(handler);
        await Assert.ThrowsAsync<TaxRegistryUnavailableException>(() => casso.FindAsync(Query("0316794479"), default));
        await Assert.ThrowsAsync<TaxRegistryUnavailableException>(() => casso.FindAsync(Query("0316794479"), default));
        Assert.Equal(3, handler.Calls.Count);
    }

    [Fact]
    public async Task Casso_not_found_is_null()
        => Assert.Null(await Casso(new Handler(_ => Reply(HttpStatusCode.NotFound, "{}"))).FindAsync(Query("0316794479"), default));

    [Theory]
    [InlineData("096182000103", "Tên trong hồ sơ", true)]
    [InlineData("096182000997", "HỘ KINH DOANH TÊN MẪU KHÁC HỒ SƠ", true)]
    [InlineData("096182000998", "Tên trong hồ sơ", false)]
    [InlineData("096182000999", null, null)]
    public async Task Simulated_codes_cover_each_admin_outcome(string taxCode, string? name, bool? active)
    {
        var record = await new SimulatedTaxRegistry().FindAsync(Query(taxCode), default);
        Assert.Equal(name, record?.Name);
        Assert.Equal(active, TaxRegistryStatus.IsActive(record?.Status));
        Assert.True(record?.Simulated ?? true);
    }
}
