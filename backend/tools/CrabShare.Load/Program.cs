using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var options = Options.Parse(args);
        using var http = new HttpClient { BaseAddress = options.BaseUri, Timeout = TimeSpan.FromSeconds(30) };
        var rows = new List<Row> { await CommonRequestsAsync(http, options) };

        if (string.IsNullOrEmpty(options.BatchCode) || string.IsNullOrEmpty(options.AdminToken))
            rows.Add(Row.Skipped("Quyết toán một lô", "Thiếu --batch hoặc token admin."));
        else
            rows.Add(await SettlementAsync(http, options));

        var markdown = Markdown(options.BaseUri, rows);
        Console.WriteLine(markdown);
        if (options.Output is { } path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            await File.WriteAllTextAsync(path, markdown);
        }
        return rows.Any(r => r.Failed) ? 1 : 0;
    }

    /// <summary>
    /// Mỗi người dùng mở các trang công khai hay dùng nhất, nhiều vòng, có nghỉ giữa hai lần gọi như người thật.
    /// p95 tính trên từng request, không tính thời gian nghỉ.
    /// </summary>
    private static async Task<Row> CommonRequestsAsync(HttpClient http, Options options)
    {
        var name = $"{options.Users} người gọi API phổ biến";
        using var list = await http.GetAsync("/api/batches?pageSize=20");
        if (!list.IsSuccessStatusCode)
            return new Row(name, 1, null, null, 1, $"Không đọc được danh sách Lô: HTTP {(int)list.StatusCode}", false);
        var codes = (await list.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray()
            .Select(b => b.GetProperty("batchCode").GetString()!).ToArray();

        var paths = new List<string> { "/api/health/live", "/api/batches?pageSize=20", "/api/public/farms", "/api/specs", "/api/grading/standards" };
        var started = Stopwatch.GetTimestamp();
        var samples = (await Task.WhenAll(Enumerable.Range(0, options.Users).Select(async user =>
        {
            using var client = NewClient(http, null);
            var random = new Random(user);
            var mine = new List<(string Path, bool Ok, double Ms)>();
            await Task.Delay(random.Next(options.PauseMs + 1));
            for (var round = 0; round < options.Rounds; round++)
            {
                var visit = codes.Length == 0 ? paths : [.. paths, $"/api/batches/{codes[random.Next(codes.Length)]}", $"/api/batches/{codes[random.Next(codes.Length)]}/availability"];
                foreach (var path in visit)
                {
                    var watch = Stopwatch.StartNew();
                    var ok = false;
                    try
                    {
                        using var response = await client.GetAsync(path);
                        ok = response.IsSuccessStatusCode;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
                    mine.Add((path, ok, watch.Elapsed.TotalMilliseconds));
                    await Task.Delay(random.Next(options.PauseMs / 2, options.PauseMs * 3 / 2 + 1));
                }
            }
            return mine;
        }))).SelectMany(s => s).ToArray();
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var errors = samples.Count(s => !s.Ok);
        var p95 = Percentile(samples.Select(s => s.Ms), 0.95);
        var slowest = samples.GroupBy(s => Regex.Replace(s.Path, "/api/batches/[^/?]+", "/api/batches/{code}"))
            .Select(g => $"{g.Key} {Percentile(g.Select(s => s.Ms), 0.95):0} ms");
        return new Row(name, samples.Length, p95, elapsed, errors,
            $"{codes.Length} Lô; nghỉ trung bình {options.PauseMs} ms; {samples.Length / (elapsed / 1000):0} request/giây; trung vị {Percentile(samples.Select(s => s.Ms), 0.5):0} ms; p95 từng API: {string.Join("; ", slowest)}",
            errors == 0 && p95 <= 1000);
    }

    private static async Task<Row> SettlementAsync(HttpClient http, Options options)
    {
        using var client = NewClient(http, options.AdminToken);
        var watch = Stopwatch.StartNew();
        using var response = await client.PostAsJsonAsync($"/api/admin/batches/{options.BatchCode}/settlements",
            new { taxWithholdingPct = options.TaxPercent });
        watch.Stop();
        if (!response.IsSuccessStatusCode)
            return new Row("Quyết toán một lô", 1, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds, 1,
                $"HTTP {(int)response.StatusCode}", false);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var investors = body.GetProperty("investorCount").GetInt32();
        var difference = body.GetProperty("reconciliationDifference").GetInt64();
        var note = investors >= 100
            ? $"{investors} nhà đầu tư, lệch đối soát {difference} đồng"
            : $"{investors} nhà đầu tư (ca 100 nhà đầu tư cần một lô đã chốt đủ 100 capital_share), lệch đối soát {difference} đồng";
        return new Row("Quyết toán một lô", 1, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds,
            difference == 0 ? 0 : 1, note, difference == 0);
    }

    private static HttpClient NewClient(HttpClient template, string? token)
    {
        var client = new HttpClient { BaseAddress = template.BaseAddress, Timeout = template.Timeout };
        if (!string.IsNullOrEmpty(token))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static double Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return 0;
        var index = (int)Math.Ceiling(p * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }

    private static string Markdown(Uri baseUri, IReadOnlyList<Row> rows)
    {
        var lines = new List<string>
        {
            "# CS-87 — Kiểm thử tải",
            "",
            $"Máy chủ: `{baseUri}`. Ngưỡng: p95 tối đa 1 giây và không có request lỗi.",
            "",
            "| Ca | Số lần | p95 (ms) | Cả lượt (ms) | Lỗi | Ghi chú | Đạt |",
            "|---|---:|---:|---:|---:|---|---|",
        };
            lines.AddRange(rows.Select(r => $"| {r.Name} | {r.Count?.ToString() ?? "—"} | {Fmt(r.P95)} | {Fmt(r.Elapsed)} | {r.Errors?.ToString() ?? "—"} | {r.Note} | {(r.WasSkipped ? "Bỏ qua" : r.Passed ? "Đạt" : "Không đạt")} |"));
        lines.Add("");
        return string.Join(Environment.NewLine, lines);
    }

    private static string Fmt(double? value) => value is { } n ? n.ToString("0") : "—";

    private sealed record Row(string Name, int? Count, double? P95, double? Elapsed, int? Errors, string Note, bool Passed)
    {
        public bool WasSkipped { get; private init; }
        public bool Failed => !WasSkipped && !Passed;
        public static Row Skipped(string name, string note) => new(name, null, null, null, null, note, false) { WasSkipped = true };
    }

    private sealed record Options(Uri BaseUri, int Users, int Rounds, int PauseMs, string? AdminToken, string? BatchCode, decimal TaxPercent, string? Output)
    {
        public static Options Parse(string[] args)
        {
            string? Value(string name)
            {
                var index = Array.FindIndex(args, a => a == name);
                return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
            }
            var baseUrl = Value("--base-url") ?? "http://localhost:5233";
            return new Options(
                new Uri(baseUrl.TrimEnd('/') + "/"),
                int.Parse(Value("--users") ?? "100"),
                int.Parse(Value("--rounds") ?? "5"),
                int.Parse(Value("--pause") ?? "1000"),
                Value("--admin-token") ?? Environment.GetEnvironmentVariable("CRABSHARE_ADMIN_TOKEN"),
                Value("--batch"),
                decimal.Parse(Value("--tax") ?? "0", CultureInfo.InvariantCulture),
                Value("--output"));
        }
    }
}
