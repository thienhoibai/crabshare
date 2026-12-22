using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CrabShare.Api.Tests;

[Trait("Category", "Database"), Collection("KycDatabase")]
public sealed class PasswordResetDatabaseTests(KycDatabaseFixture fixture) : IClassFixture<KycDatabaseFixture>
{
    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private WebApplicationFactory<Program> App(IEmailSender sender) =>
        fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton(sender));
            s.AddAuthentication(o =>
            {
                o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                o.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
            });
        }));

    [Fact]
    public async Task Quen_mat_khau_gui_mail_dat_lai_mot_lan_va_thu_hoi_jwt_cu()
    {
        var sender = new CapturingEmailSender();
        using var app = App(sender);
        using var client = app.CreateClient();

        var email = $"reset-{Guid.NewGuid():N}@gmail.com";
        var reg = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password = "old-password-123",
            fullName = "Nguyễn Văn An",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}",
            role = "Customer",
        });
        reg.EnsureSuccessStatusCode();
        var oldSession = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;

        // JWT cũ hoạt động bình thường trước khi đổi mật khẩu
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldSession.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;

        // Email không tồn tại vẫn trả 200 giống hệt (chống dò tài khoản) và không gửi mail
        var unknown = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = $"none-{Guid.NewGuid():N}@gmail.com" });
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Empty(sender.Sent);

        // Origin giả mạo bị bỏ qua (chống Host/Origin poisoning), rơi về WebBaseUrl mặc định
        using var poisonedReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password")
        {
            Content = JsonContent.Create(new { email }),
        };
        poisonedReq.Headers.Add("Origin", "https://evil.example");
        var forgot = await client.SendAsync(poisonedReq);
        Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);
        var mail = Assert.Single(sender.Sent);
        Assert.Equal(email, mail.To);
        Assert.DoesNotContain("evil.example", mail.TextBody);
        var match = Regex.Match(mail.TextBody, @"/reset-password\?token=([A-Za-z0-9_-]+)");
        Assert.True(match.Success, "Email phải chứa liên kết đặt lại mật khẩu có tham số token.");
        var token = match.Groups[1].Value;

        // Kiểm tra token trước khi nhập mật khẩu mới
        var verify = await client.GetAsync($"/api/auth/reset-password/verify?token={Uri.EscapeDataString(token)}");
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        var verified = (await verify.Content.ReadFromJsonAsync<VerifyResetTokenResponse>())!;
        Assert.Contains("***", verified.MaskedEmail);
        Assert.EndsWith("@gmail.com", verified.MaskedEmail);

        // Đặt lại mật khẩu mới thành công và gửi email cảnh báo bảo mật thứ 2
        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = "new-password-456" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(2, sender.Sent.Count);
        Assert.Contains("vừa được thay đổi", sender.Sent[1].Subject);

        // JWT cấp trước khi đổi mật khẩu lập tức bị thu hồi (401)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldSession.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;

        // Tái sử dụng cùng token đặt lại mật khẩu bị từ chối (dùng 1 lần)
        var reuse = await client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = "another-password-789" });
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
        Assert.Equal("auth.invalid_reset_token", (await reuse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // Mật khẩu cũ không đăng nhập được nữa, mật khẩu mới đăng nhập thành công
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/login", new { email, password = "old-password-123" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { email, password = "new-password-456" })).StatusCode);
    }

    /// <summary>Tài khoản từng tạo bằng Google có PasswordHash rỗng; đặt lại mật khẩu qua email là đường vào lại duy nhất.</summary>
    [Fact]
    public async Task Tai_khoan_chua_co_mat_khau_dat_mat_khau_qua_email_roi_dang_nhap_duoc()
    {
        var sender = new CapturingEmailSender();
        using var app = App(sender);
        using var client = app.CreateClient();

        var email = $"nopass-{Guid.NewGuid():N}@gmail.com";
        var reg = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password = "unused-password-123",
            fullName = "Phạm Minh Tuấn",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}",
            role = "Customer",
        });
        reg.EnsureSuccessStatusCode();
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.AppUsers.Where(u => u.Email == email)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, "")));
        }

        // Chưa có mật khẩu: trả đúng lỗi như sai mật khẩu, không 500 và không lộ trạng thái tài khoản
        var before = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "any-password-123" });
        Assert.Equal(HttpStatusCode.Unauthorized, before.StatusCode);
        Assert.Equal("auth.invalid_credentials", (await before.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email })).EnsureSuccessStatusCode();
        var mail = Assert.Single(sender.Sent);
        Assert.Equal(email, mail.To);
        var token = Regex.Match(mail.TextBody, @"/reset-password\?token=([A-Za-z0-9_-]+)").Groups[1].Value;
        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = "first-password-456" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        var after = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "first-password-456" });
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        var session = (await after.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        Assert.True((await client.GetFromJsonAsync<AccountProfileResponse>("/api/auth/profile"))!.HasPassword);
    }

    [Fact]
    public async Task Tai_khoan_chua_co_mat_khau_dang_con_phien_dat_mat_khau_khong_can_mat_khau_hien_tai()
    {
        using var app = App(new CapturingEmailSender());
        using var client = app.CreateClient();
        var email = $"nopass-session-{Guid.NewGuid():N}@gmail.com";
        var reg = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password = "unused-password-123",
            fullName = "Lê Hoàng",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}",
            role = "Customer",
        });
        reg.EnsureSuccessStatusCode();
        var user = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!.User;

        string sessionToken;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, await db.AppUsers.Where(u => u.UserId == user.UserId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, "")));
            sessionToken = scope.ServiceProvider.GetRequiredService<TokenService>()
                .Create(user.UserId, user.Email, user.FullName, user.Roles, null, "").Token;
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
        Assert.False((await client.GetFromJsonAsync<AccountProfileResponse>("/api/auth/profile"))!.HasPassword);
        var set = await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = (string?)null, newPassword = "first-password-456" });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/login", new { email, password = "first-password-456" })).StatusCode);
    }

    [Fact]
    public async Task Cap_nhat_ho_so_va_doi_mat_khau_cap_jwt_moi_va_thu_hoi_jwt_cu()
    {
        var sender = new CapturingEmailSender();
        using var app = App(sender);
        using var client = app.CreateClient();

        var email = $"profile-{Guid.NewGuid():N}@gmail.com";
        var phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}";
        var reg = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email,
            password = "old-password-123",
            fullName = "Nguyễn Văn Bình",
            phone,
            role = "Customer",
        });
        reg.EnsureSuccessStatusCode();
        var session = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        var profileRes = await client.GetAsync("/api/auth/profile");
        profileRes.EnsureSuccessStatusCode();
        var profile = (await profileRes.Content.ReadFromJsonAsync<AccountProfileResponse>())!;
        Assert.Equal(email, profile.Email);
        Assert.True(profile.HasPassword);
        Assert.Contains(profile.RoleGrants, r => r.RoleCode == "Customer");

        var updatedPhone = $"09{Random.Shared.NextInt64(10000000, 99999999)}";
        var updateRes = await client.PutAsJsonAsync("/api/auth/profile", new { fullName = "Nguyễn Văn Bình (Mới)", phone = updatedPhone });
        updateRes.EnsureSuccessStatusCode();
        var updatedSession = (await updateRes.Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.Equal("Nguyễn Văn Bình (Mới)", updatedSession.User.FullName);
        Assert.Equal(updatedPhone, updatedSession.User.Phone);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", updatedSession.AccessToken);

        var wrongPwd = await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = "sai-mat-khau", newPassword = "new-password-999" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongPwd.StatusCode);
        Assert.Equal("auth.wrong_password", (await wrongPwd.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var changeRes = await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = "old-password-123", newPassword = "new-password-999" });
        changeRes.EnsureSuccessStatusCode();
        var rotatedSession = (await changeRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        // JWT cũ lập tức bị thu hồi (401), JWT mới hoạt động bình thường (200)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", updatedSession.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotatedSession.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
}
