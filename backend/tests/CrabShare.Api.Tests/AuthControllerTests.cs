using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Features.Auth;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CrabShare.Api.Tests;

/// <summary>Các test này dừng ở bước kiểm tra dữ liệu vào nên không cần CSDL.</summary>
public class AuthControllerTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private HttpClient Client() => factory.WithWebHostBuilder(b => b.UseSetting("Seed:Enabled", "false")).CreateClient();

    [Fact]
    public async Task Me_khi_chua_dang_nhap_tra_ve_401()
    {
        var response = await Client().GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_khi_chua_dang_nhap_tra_ve_401()
    {
        var response = await Client().PostAsync("/api/auth/refresh", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Dang_ky_sai_du_lieu_tra_ve_400_kem_loi_tung_truong()
    {
        // role gửi dạng chữ như web đang gửi; lỗi phải nằm ở Email, Password và Phone chứ không phải ở role
        var response = await Client().PostAsJsonAsync("/api/auth/register",
            new { email = "khong-phai-email", password = "ngan", fullName = "A", role = "Investor" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("Email", out _));
        Assert.True(errors.TryGetProperty("Password", out _));
        Assert.True(errors.TryGetProperty("Phone", out _));
        Assert.Equal(3, errors.EnumerateObject().Count());
    }

    [Fact]
    public async Task Dang_ky_vai_tro_khong_hop_le_tra_ve_400()
    {
        var response = await Client().PostAsJsonAsync("/api/auth/register",
            new { email = "a@b.vn", password = "12345678", fullName = "A", phone = "0901234567", role = "PlatformAdmin" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("test@abc", "0901234567", "Email")]
    [InlineData("user@crabshare.demo", "000000000", "Phone")]
    [InlineData("user@crabshare.demo", "123456789", "Phone")]
    public async Task Dang_ky_chan_email_thieu_ten_mien_va_sdt_rac(string email, string phone, string expectedField)
    {
        var response = await Client().PostAsJsonAsync("/api/auth/register",
            new { email, password = "Password123", fullName = "Nguyen Van A", phone, role = "Customer" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty(expectedField, out _), $"Expected validation error on {expectedField}");
    }

    [Theory]
    [InlineData("a@test.local", "0918 881 101")]
    [InlineData("a@b.vn", "+84 918-881-101")]
    [InlineData("user@crabshare.demo", "0901234567")]
    public void Dang_ky_chap_nhan_email_co_ten_mien_va_sdt_vn_dinh_dang(string email, string phone)
    {
        var req = new RegisterRequest
        {
            Email = email,
            Password = "Password123",
            FullName = "Nguyen Van A",
            Phone = phone,
            Role = SelfRegisterRole.Customer,
        };
        var results = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(req, new ValidationContext(req), results, validateAllProperties: true);
        Assert.True(isValid, string.Join("; ", results.Select(r => r.ErrorMessage)));
    }

    [Fact]
    public async Task Google_login_thieu_token_hoac_sai_vai_tro_tra_ve_400()
    {
        using var client = Client();
        var emptyToken = await client.PostAsJsonAsync("/api/auth/google", new { idToken = "" });
        Assert.Equal(HttpStatusCode.BadRequest, emptyToken.StatusCode);

        var badRole = await client.PostAsJsonAsync("/api/auth/google", new { idToken = "abc", role = "PlatformAdmin" });
        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);

        var missingRoleOnComplete = await client.PostAsJsonAsync("/api/auth/google/complete", new { pendingToken = "abc" });
        Assert.Equal(HttpStatusCode.BadRequest, missingRoleOnComplete.StatusCode);

        var invalidCompleteToken = await client.PostAsJsonAsync("/api/auth/google/complete", new { pendingToken = "forged.token", role = "Investor" });
        Assert.Equal(HttpStatusCode.Unauthorized, invalidCompleteToken.StatusCode);
        var problem = await invalidCompleteToken.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.invalid_pending_google_token", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Google_login_chua_cau_hinh_client_id_tra_ve_503()
    {
        var response = await Client().PostAsJsonAsync("/api/auth/google", new { idToken = "any-token" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.google_unconfigured", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Quen_va_dat_lai_mat_khau_sai_du_lieu_tra_ve_400()
    {
        using var client = Client();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "khong-hop-le" })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.GetAsync("/api/auth/reset-password/verify")).StatusCode);

        var badVerify = await client.GetAsync("/api/auth/reset-password/verify?token=invalid-token");
        Assert.Equal(HttpStatusCode.BadRequest, badVerify.StatusCode);
        Assert.Equal("auth.invalid_reset_token", (await badVerify.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/reset-password", new { token = "", newPassword = "123" })).StatusCode);
    }

    [Fact]
    public async Task Ho_so_va_doi_mat_khau_khi_chua_dang_nhap_tra_ve_401()
    {
        using var client = Client();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync("/api/auth/profile", new { fullName = "A" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = "old", newPassword = "new-password-1" })).StatusCode);
    }
}
