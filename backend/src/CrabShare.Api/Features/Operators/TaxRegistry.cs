using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CrabShare.Api.Common;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Operators;

/// <summary>
/// Tra tên và tình trạng mã số thuế để Admin đối chiếu hồ sơ hộ nuôi. Mode: None (mặc định, Admin tự tra trên trang của Thuế),
/// Simulated (dữ liệu mẫu cho demo, không gọi ra ngoài), Casso (dữ liệu thật, cần AppId và AppSecret riêng).
/// </summary>
public sealed class TaxRegistryOptions
{
    public const string Section = "TaxRegistry";
    public string Mode { get; set; } = "None";
    public string BaseUrl { get; set; } = "https://openapi.casso.vn";
    public string? AppId { get; set; }
    public string? AppSecret { get; set; }
}

/// <summary>Hồ sơ đang khai; chỉ TaxCode được gửi ra ngoài, tên và địa chỉ chỉ dùng cho chế độ mô phỏng.</summary>
public sealed record TaxRegistryQuery(string TaxCode, string LegalName, string Address);

public sealed record TaxRegistryRecord(string Name, string? Address, string? TaxDepartment, string? Status, bool Simulated);

/// <summary>Status: Disabled (chưa bật), Found, NotFound, Unavailable (dịch vụ lỗi hoặc hết lượt). Kết quả chỉ để tham khảo, không tự duyệt hồ sơ.</summary>
public sealed record TaxCheckResponse(string Status, bool Simulated = false, string? RegisteredName = null, string? Address = null,
    string? TaxDepartment = null, string? RegistryStatus = null, bool? Active = null, bool? NameMatches = null);

public interface ITaxRegistry
{
    /// <summary>Trả null khi mã số thuế không có trong dữ liệu; ném <see cref="TaxRegistryUnavailableException"/> khi không tra được.</summary>
    Task<TaxRegistryRecord?> FindAsync(TaxRegistryQuery query, CancellationToken ct);
}

public sealed class TaxRegistryUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Chưa bật tra cứu: Admin tự tra trên trang của Thuế.</summary>
public sealed class UnconfiguredTaxRegistry : ITaxRegistry
{
    public Task<TaxRegistryRecord?> FindAsync(TaxRegistryQuery query, CancellationToken ct)
        => throw new TaxRegistryUnavailableException("Chưa cấu hình TaxRegistry:Mode.");
}

/// <summary>Dữ liệu mẫu cho demo. Ba số cuối của mã số thuế: 997 tên khác, 998 ngừng hoạt động, 999 không tìm thấy; còn lại khớp hồ sơ.</summary>
public sealed class SimulatedTaxRegistry : ITaxRegistry
{
    public Task<TaxRegistryRecord?> FindAsync(TaxRegistryQuery query, CancellationToken ct)
        => Task.FromResult<TaxRegistryRecord?>(query.TaxCode[^3..] switch
        {
            "999" => null,
            "998" => Record(query.LegalName, query.Address, "NNT ngừng hoạt động và đã đóng MST"),
            "997" => Record("HỘ KINH DOANH TÊN MẪU KHÁC HỒ SƠ", "Địa chỉ mẫu", TaxRegistryStatus.ActiveText),
            _ => Record(query.LegalName, query.Address, TaxRegistryStatus.ActiveText),
        });

    private static TaxRegistryRecord Record(string name, string address, string status) => new(name, address, "Cơ quan thuế mẫu", status, true);
}

public static class TaxRegistryStatus
{
    public const string ActiveText = "NNT đang hoạt động";

    /// <summary>Null khi nguồn không ghi tình trạng: không suy đoán.</summary>
    public static bool? IsActive(string? status)
        => string.IsNullOrWhiteSpace(status) ? null : status.Contains("đang hoạt động", StringComparison.OrdinalIgnoreCase);
}

public sealed record CassoToken(string Value, DateTimeOffset Until);

/// <summary>Token (sống 15 phút) và kết quả tìm thấy (24 giờ) dùng chung cho mọi request để tiết kiệm lượt gọi.</summary>
public sealed class CassoTaxCache
{
    // shortcut: nhớ trong bộ nhớ một máy chủ, tối đa 1.000 mã; chuyển sang bảng CSDL khi chạy nhiều máy chủ hoặc cần giữ lịch sử tra cứu.
    private const int MaxEntries = 1000;
    private readonly ConcurrentDictionary<string, (TaxRegistryRecord Record, DateTimeOffset Until)> found = new();
    public CassoToken? Token { get; set; }

    public TaxRegistryRecord? Get(string taxCode, DateTimeOffset now)
        => found.TryGetValue(taxCode, out var hit) && hit.Until > now ? hit.Record : null;

    public void Set(string taxCode, TaxRegistryRecord record, DateTimeOffset now)
    {
        if (found.Count >= MaxEntries) found.Clear();
        found[taxCode] = (record, now.AddHours(24));
    }
}

/// <summary>
/// Casso IDKit (https://open.casso.vn/api-tra-cuu-mst): POST /oauth/token đổi app_id + app_secret lấy JWT, rồi
/// GET /idkit/v1/business/{10 số} hoặc /idkit/v1/household/{12 số}. Key dùng thử công khai trả isSample = true nên coi là mô phỏng.
/// </summary>
public sealed class CassoTaxRegistry(HttpClient http, IOptions<TaxRegistryOptions> options, CassoTaxCache cache, TimeProvider clock) : ITaxRegistry
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<TaxRegistryRecord?> FindAsync(TaxRegistryQuery query, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (cache.Get(query.TaxCode, now) is { } hit) return hit;
        try
        {
            using var response = await SendAsync(query.TaxCode, now, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode)
                throw new TaxRegistryUnavailableException($"Casso trả mã {(int)response.StatusCode}.");
            var body = await response.Content.ReadFromJsonAsync<LookupBody>(Json, ct);
            var entry = body?.Household ?? body?.Business;
            // Trả về mã khác với mã đã hỏi thì không dùng: thà báo không tra được còn hơn đưa Admin thông tin của người khác.
            if (string.IsNullOrWhiteSpace(entry?.Name) || entry.TaxCode != query.TaxCode)
                throw new TaxRegistryUnavailableException("Casso trả dữ liệu không đúng định dạng.");
            var record = new TaxRegistryRecord(entry.Name.Trim(), entry.Address, entry.TaxDepartment, entry.Status, body!.IsSample);
            cache.Set(query.TaxCode, record, now);
            return record;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new TaxRegistryUnavailableException("Không gọi được Casso.", e);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string taxCode, DateTimeOffset now, CancellationToken ct)
    {
        var path = VnTaxRules.Is12DigitPersonalTaxId(taxCode) ? "household" : "business";
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{options.Value.BaseUrl.TrimEnd('/')}/idkit/v1/{path}/{taxCode}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(now, ct));
            var response = await http.SendAsync(request, ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0) return response;
            // Token bị thu hồi trước hạn: lấy token mới rồi thử lại đúng một lần.
            response.Dispose();
            cache.Token = null;
        }
    }

    private async Task<string> TokenAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (cache.Token is { } saved && saved.Until > now) return saved.Value;
        using var response = await http.PostAsJsonAsync($"{options.Value.BaseUrl.TrimEnd('/')}/oauth/token",
            new Dictionary<string, string?> { ["app_id"] = options.Value.AppId, ["app_secret"] = options.Value.AppSecret }, ct);
        if (!response.IsSuccessStatusCode)
            throw new TaxRegistryUnavailableException($"Casso từ chối đăng nhập (mã {(int)response.StatusCode}).");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (body.RootElement.ValueKind != JsonValueKind.Object || !body.RootElement.TryGetProperty("access_token", out var token) ||
            token.GetString() is not { Length: > 0 } value)
            throw new TaxRegistryUnavailableException("Casso không trả access_token.");
        cache.Token = new(value, now.AddMinutes(14));
        return value;
    }

    private sealed record LookupBody(LookupEntry? Business, LookupEntry? Household, bool IsSample);
    private sealed record LookupEntry(string? TaxCode, string? Name, string? Address, string? TaxDepartment, string? Status);
}
