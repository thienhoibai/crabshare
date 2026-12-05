using System.Net;
using System.Security.Cryptography;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Tests;

public class SecurityTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Only_configured_proxy_network_can_forward_https()
    {
        await using var app = await App("10.1.2.3", "10.1.2.0/24");
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("http://api.test/private", null)).StatusCode);
    }

    [Fact]
    public void Five_failed_or_inflight_attempts_block_then_expire_without_extending_lockout()
    {
        var clock = new Clock(); var limiter = new LoginAttemptLimiter(clock);
        Parallel.For(0, 5, _ => limiter.Begin("one@test.local"));
        Assert.Equal(429, Assert.Throws<AppException>(() => limiter.Begin("one@test.local")).StatusCode);
        clock.Now = clock.Now.AddMinutes(14);
        Assert.Throws<AppException>(() => limiter.Begin("one@test.local"));
        clock.Now = clock.Now.AddMinutes(1);
        limiter.Begin("one@test.local");
        limiter.Success("one@test.local");
        for (var i = 0; i < 5; i++) limiter.Begin("one@test.local");
        limiter.Begin("different@test.local");
    }

    [Fact]
    public void Password_reset_token_is_time_limited_tamper_proof_and_bound_to_password_hash()
    {
        var clock = new Clock();
        var options = Options.Create(new JwtOptions { SigningKey = "test-signing-key-at-least-32-chars-long-012345" });
        var otherOptions = Options.Create(new JwtOptions { SigningKey = "different-signing-key-at-least-32-chars-987654" });
        var tokens = new TokenService(options, clock);
        var otherTokens = new TokenService(otherOptions, clock);
        var hasher = new PasswordHasher<object>();
        var hash1 = hasher.HashPassword(new object(), "same-password-123");
        var hash2 = hasher.HashPassword(new object(), "same-password-123");

        var reset = tokens.CreatePasswordResetToken(42, "user@test.local", hash1);
        Assert.True(tokens.TryReadPasswordResetUserId(reset, out var userId));
        Assert.Equal(42, userId);
        Assert.True(tokens.VerifyPasswordResetToken(reset, 42, "USER@test.local", hash1));

        // Đổi hash (kể cả khi đặt lại cùng mật khẩu cũ) lập tức vô hiệu hoá mã cũ và đổi PasswordStamp.
        Assert.NotEqual(TokenService.PasswordStamp(hash1), TokenService.PasswordStamp(hash2));
        Assert.False(tokens.VerifyPasswordResetToken(reset, 42, "user@test.local", hash2));

        // Sai khoá ký, sửa 1 ký tự hoặc dùng nhầm JWT đều bị từ chối.
        Assert.False(otherTokens.VerifyPasswordResetToken(reset, 42, "user@test.local", hash1));
        var tampered = (reset[0] == 'a' ? 'b' : 'a') + reset[1..];
        Assert.False(tokens.VerifyPasswordResetToken(tampered, 42, "user@test.local", hash1));
        var jwt = tokens.Create(42, "user@test.local", "Test", [Roles.Customer], null, hash1).Token;
        Assert.False(tokens.VerifyPasswordResetToken(jwt, 42, "user@test.local", hash1));

        // Hết hạn sau 30 phút.
        clock.Now = clock.Now.AddMinutes(31);
        Assert.False(tokens.TryReadPasswordResetUserId(reset, out _));
        Assert.False(tokens.VerifyPasswordResetToken(reset, 42, "user@test.local", hash1));
    }

    [Fact]
    public void Reset_limiter_enforces_cooldown_and_window_without_locking_login()
    {
        var clock = new Clock();
        var limiter = new LoginAttemptLimiter(clock);

        Assert.True(limiter.TryBeginReset("victim@test.local"));
        // Trong 60 giây đầu trả false (im lặng bỏ qua gửi trùng, không báo lỗi).
        clock.Now = clock.Now.AddSeconds(30);
        Assert.False(limiter.TryBeginReset("VICTIM@test.local"));

        // Đủ 60 giây lại cho gửi, tối đa 5 lần / 15 phút.
        for (var i = 0; i < 4; i++)
        {
            clock.Now = clock.Now.AddSeconds(61);
            Assert.True(limiter.TryBeginReset("victim@test.local"));
        }
        clock.Now = clock.Now.AddSeconds(61);
        Assert.Equal(429, Assert.Throws<AppException>(() => limiter.TryBeginReset("victim@test.local")).StatusCode);

        // Đăng nhập bình thường của victim không bị khoá bởi spam quên mật khẩu.
        limiter.Begin("victim@test.local");
    }

    [Fact]
    public void Protection_is_randomized_restart_safe_and_tampering_fails_closed()
    {
        var path = Path.Combine(Path.GetTempPath(), "CrabShareSecurityTests", Guid.NewGuid().ToString("N"));
        var first = new PayoutAccountProtection(path);
        var encrypted = first.Protect("001234567890");
        Assert.DoesNotContain("001234567890", encrypted);
        Assert.NotEqual(encrypted, first.Protect("001234567890"));
        var restarted = new PayoutAccountProtection(path);
        Assert.Equal("001234567890", restarted.Unprotect(encrypted));
        Assert.Equal(first.Digest("vcb", "001234567890"), restarted.Digest("VCB", "001234567890"));
        Assert.NotEqual(first.Digest("VCB", "001234567890"), first.Digest("ACB", "001234567890"));
        Assert.ThrowsAny<CryptographicException>(() => first.Unprotect(encrypted[..^10] + "tampered!"));
        Assert.ThrowsAny<CryptographicException>(() => first.Unprotect("001234567890"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Production_rejects_http_and_does_not_trust_arbitrary_forwarded_proto(bool spoof)
    {
        await using var app = await App();
        using var client = app.GetTestClient();
        if (spoof) client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        var response = await client.PostAsync("http://api.test/private", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("security.https_required", await response.Content.ReadAsStringAsync());
        var secure = await client.PostAsync("https://api.test/private", null);
        Assert.Equal(HttpStatusCode.OK, secure.StatusCode);
        Assert.Contains("max-age=", secure.Headers.GetValues("Strict-Transport-Security").Single());
    }

    [Fact]
    public async Task Auth_endpoint_ip_limit_returns_429_with_retry_header()
    {
        await using var app = await App();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("Origin", "https://web.test");
        for (var i = 0; i < 60; i++) Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("https://api.test/login", null)).StatusCode);
        var blocked = await client.PostAsync("https://api.test/login", null);
        Assert.Equal((HttpStatusCode)429, blocked.StatusCode);
        Assert.NotNull(blocked.Headers.RetryAfter);
        Assert.Equal("https://web.test", blocked.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    private static async Task<WebApplication> App(string remoteIp = "198.51.100.20", string? network = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        { ["Security:DataProtectionKeyPath"] = Path.Combine(Path.GetTempPath(), "CrabShareSecurityTests", "middleware") });
        if (network is not null) builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Security:KnownNetworks:0"] = network });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddCors(o => o.AddPolicy("test", p => p.WithOrigins("https://web.test").AllowAnyMethod().AllowAnyHeader()));
        builder.Services.AddAppSecurity(builder.Configuration, builder.Environment);
        // Test the middleware alone; no actual DB, startup upgrade or background job.
        var upgrade = builder.Services.Single(d => d.ImplementationType == typeof(PayoutProtectionUpgrade));
        builder.Services.Remove(upgrade);
        var app = builder.Build();
        app.Use(async (context, next) => { context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp); await next(context); });
        app.UseRouting(); app.UseAppSecurity();
        app.UseCors("test"); app.UseRateLimiter();
        app.MapPost("/private", () => Results.Ok());
        app.MapPost("/login", () => Results.Ok()).RequireRateLimiting("auth-attempts");
        await app.StartAsync(); return app;
    }
}
