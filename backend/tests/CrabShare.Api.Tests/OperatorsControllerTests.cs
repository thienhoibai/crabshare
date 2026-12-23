using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests;

public class OperatorsAuthenticationTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("POST", "/api/operators")]
    [InlineData("GET", "/api/operators/me")]
    [InlineData("PUT", "/api/operators/me")]
    [InlineData("POST", "/api/operators/me/submit")]
    [InlineData("GET", "/api/operators/me/members")]
    [InlineData("GET", "/api/admin/operators")]
    [InlineData("POST", "/api/admin/operators/1/approve")]
    [InlineData("POST", "/api/admin/operators/1/reject")]
    [InlineData("POST", "/api/admin/operators/1/suspend")]
    public async Task Anonymous_is_rejected(string method, string path)
    {
        using var client = factory.WithWebHostBuilder(b => b.UseSetting("Seed:Enabled", "false")).CreateClient();
        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

[Trait("Category", "Database")]
public class OperatorsControllerTests(OperatorDatabaseFixture fixture) : IClassFixture<OperatorDatabaseFixture>
{
    private static object Profile(string? taxCode = null, string partyType = "Household", string? businessRegNo = null) => new
    {
        partyType,
        legalName = "  HTX Cua Việt  ",
        taxCode = taxCode ?? Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
        businessRegNo = businessRegNo ?? $"61A8{Random.Shared.Next(100000, 999999)}",
        farmAddress = "  Năm Căn, Cà Mau  ",
        farmLatitude = 8.758123m,
        farmLongitude = 104.996456m,
    };

    private static async Task UploadCertificateAsync(HttpClient client)
    {
        using var bitmap = new SkiaSharp.SKBitmap(12, 12);
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var content = new MultipartFormDataContent();
        var image = new ByteArrayContent(png.ToArray());
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(new StringContent("BusinessRegistration"), "DocType");
        content.Add(image, "File", "gpkd.png");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync("/api/me/party/documents", content)).StatusCode);
    }

    private async Task<(HttpClient Client, AuthResponse Auth, string Password)> UserAsync()
    {
        var client = fixture.Factory.CreateClient();
        const string password = "Test-password-123";
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        { email = $"{Guid.NewGuid():N}@test.local", password, fullName = "Người đăng ký", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Customer" });
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth, password);
    }

    private static async Task<JsonElement> CreateAsync(HttpClient client, object? profile = null)
    {
        var response = await client.PostAsJsonAsync("/api/operators", profile ?? Profile());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.EndsWith("/api/operators/me", response.Headers.Location!.ToString());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Theory]
    [InlineData("Individual", "07900000001", null)]
    [InlineData("Individual", "079000000001", "DK-123")]
    [InlineData("Household", "079000000001", null)]
    [InlineData("Household", "079000000001", "HKD-2026-0001")]
    [InlineData("Household", "079000000001", "61A7000214")]
    [InlineData("Household", "079000000001", "079000000002")]
    [InlineData("Household", "1234567890", "DK-123")]
    [InlineData("Company", "1234567890-001", "DK-123")]
    [InlineData("Company", "1234567890", "9999999999")]
    public async Task Create_rejects_invalid_legal_details(string partyType, string taxCode, string? businessRegNo)
    {
        var (client, _, _) = await UserAsync();
        var party = await client.PutAsJsonAsync("/api/me/party", new
        { partyType, legalName = "Trại thử", representative = "Chủ trại" });
        party.EnsureSuccessStatusCode();
        var response = await client.PostAsJsonAsync("/api/operators", new
        { legalName = "Trại thử", taxCode, businessRegNo, farmAddress = "Cà Mau" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Theory]
    [InlineData("61a8 000301", "61A8000301")]
    [InlineData("2001234301", "2001234301")]
    [InlineData("079000000301", "079000000301")]
    public async Task Household_registration_number_is_normalized_and_unique(string typed, string stored)
    {
        var (first, _, _) = await UserAsync();
        var created = await CreateAsync(first, Profile("079000000301", businessRegNo: typed));
        Assert.Equal(stored, created.GetProperty("businessRegNo").GetString());
        await using var db = fixture.OpenDb();
        // Trả lại mã số thuế để các dòng dữ liệu khác của ca kiểm tra này dùng tiếp; số giấy vẫn giữ.
        var id = created.GetProperty("operatorId").GetInt64();
        await db.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.TaxCode, $"T{id}"));
        var (second, _, _) = await UserAsync();
        var duplicate = await second.PostAsJsonAsync("/api/operators", Profile("079000000301", businessRegNo: typed));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("operator.business_reg_taken", (await duplicate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("0123456789", HttpStatusCode.UnprocessableEntity, null)]
    [InlineData("0972 345 678", HttpStatusCode.OK, "0972345678")]
    public async Task Contact_phone_must_be_a_vietnam_number(string typed, HttpStatusCode expected, string? stored)
    {
        var (client, auth, _) = await UserAsync();
        var response = await client.PutAsJsonAsync("/api/me/party", new { partyType = "Household", legalName = "Trại thử", representative = "Chủ trại", phone = typed });
        Assert.Equal(expected, response.StatusCode);
        if (stored is null) return;
        await using var db = fixture.OpenDb();
        Assert.Equal(stored, (await db.AppUsers.SingleAsync(u => u.UserId == auth.User.UserId)).Phone);
    }

    [Fact]
    public async Task Create_persists_owner_role_and_login_claim_and_supports_original_token()
    {
        var (client, auth, password) = await UserAsync();
        Assert.Null(auth.User.OperatorId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/operators/me")).StatusCode);
        var created = await CreateAsync(client);
        var id = created.GetProperty("operatorId").GetInt64();
        Assert.Equal("Draft", created.GetProperty("status").GetString());
        Assert.Equal("HTX Cua Việt", created.GetProperty("legalName").GetString());
        await using var db = fixture.OpenDb();
        var member = await db.OperatorMembers.SingleAsync(m => m.UserId == auth.User.UserId);
        Assert.Equal(id, member.OperatorId);
        Assert.Equal("Owner", member.MemberRole);
        Assert.Equal(1, await db.AppUserRoles.CountAsync(r => r.UserId == member.UserId && r.RoleCode == Roles.OperatorMember));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/operators/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/operators", Profile())).StatusCode);
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = auth.User.Email, password });
        var loggedIn = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.Contains(Roles.OperatorMember, loggedIn.User.Roles);
        Assert.Equal(id, loggedIn.User.OperatorId);
        Assert.Equal(id.ToString(), new JwtSecurityTokenHandler().ReadJwtToken(loggedIn.AccessToken).Claims.Single(c => c.Type == "operator_id").Value);
        var refresh = await client.PostAsync("/api/auth/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var refreshed = (await refresh.Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.Contains(Roles.OperatorMember, refreshed.User.Roles);
        Assert.Equal(id, refreshed.User.OperatorId);
        Assert.Equal(id.ToString(), new JwtSecurityTokenHandler().ReadJwtToken(refreshed.AccessToken).Claims.Single(c => c.Type == "operator_id").Value);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);
        using var bitmap = new SkiaSharp.SKBitmap(12, 12);
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var content = new MultipartFormDataContent();
        var image = new ByteArrayContent(png.ToArray());
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(image, "file", "farm.png");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/operators/me/farm-photo", content)).StatusCode);
        Assert.Equal(png.ToArray(), await client.GetByteArrayAsync("/api/operators/me/farm-photo"));
        await UploadCertificateAsync(client);
        var submitted = await client.PostAsync("/api/operators/me/submit", null);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var result = await submitted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Submitted", result.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, result.GetProperty("submittedAt").ValueKind);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PutAsJsonAsync("/api/operators/me", Profile())).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);
    }

    [Theory]
    [InlineData("Draft", HttpStatusCode.OK)]
    [InlineData("Rejected", HttpStatusCode.OK)]
    [InlineData("Submitted", HttpStatusCode.UnprocessableEntity)]
    [InlineData("Approved", HttpStatusCode.UnprocessableEntity)]
    [InlineData("Suspended", HttpStatusCode.UnprocessableEntity)]
    public async Task Edit_and_submit_follow_state_rules(string status, HttpStatusCode expected)
    {
        var (client, _, _) = await UserAsync();
        var created = await CreateAsync(client);
        await UploadCertificateAsync(client);
        await using var db = fixture.OpenDb();
        var op = await db.Operators.FindAsync(created.GetProperty("operatorId").GetInt64());
        op!.Status = status;
        op.FarmPhotoUri = "test-image.jpg";
        await db.SaveChangesAsync();
        Assert.Equal(expected, (await client.PutAsJsonAsync("/api/operators/me", Profile())).StatusCode);
        var submit = await client.PostAsync("/api/operators/me/submit", null);
        Assert.Equal(status is "Draft" or "Rejected" ? HttpStatusCode.OK : HttpStatusCode.UnprocessableEntity, submit.StatusCode);
    }

    [Fact]
    public async Task Staff_can_view_and_edit_but_cannot_submit_and_revoked_role_is_rejected()
    {
        var (owner, _, _) = await UserAsync();
        var op = await CreateAsync(owner);
        var (staff, auth, _) = await UserAsync();
        await using var db = fixture.OpenDb();
        db.OperatorMembers.Add(new OperatorMember { UserId = auth.User.UserId, OperatorId = op.GetProperty("operatorId").GetInt64(), MemberRole = "Staff", JoinedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
        var role = new AppUserRole { UserId = auth.User.UserId, RoleCode = Roles.OperatorMember, GrantedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        db.AppUserRoles.Add(role);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/operators/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.PutAsJsonAsync("/api/operators/me", Profile())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync("/api/operators/me/submit", null)).StatusCode);
        db.AppUserRoles.Remove(role);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/operators/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync("/api/operators/me", Profile())).StatusCode);
    }

    [Fact]
    public async Task Client_cannot_select_another_operator_or_grant_permissions()
    {
        var (owner, _, _) = await UserAsync();
        var op = await CreateAsync(owner);
        var (stranger, _, _) = await UserAsync();
        var forged = new { operatorId = op.GetProperty("operatorId").GetInt64(), memberRole = "Owner", role = "OperatorMember", legalName = "Attack", taxCode = "999", businessRegNo = "1", farmAddress = "1" };
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/operators/me?operatorId={forged.operatorId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PutAsJsonAsync("/api/operators/me", forged)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsJsonAsync("/api/operators/me/submit", forged)).StatusCode);
        Assert.Equal("HTX Cua Việt", (await owner.GetFromJsonAsync<JsonElement>("/api/operators/me")).GetProperty("legalName").GetString());
    }

    [Fact]
    public async Task Duplicate_tax_code_rolls_back_operator_membership_and_role()
    {
        var taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString();
        var (first, _, _) = await UserAsync();
        await CreateAsync(first, Profile(taxCode));
        var (second, auth, _) = await UserAsync();
        await using var db = fixture.OpenDb();
        var before = await db.Operators.CountAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await second.PostAsJsonAsync("/api/operators", Profile(taxCode))).StatusCode);
        Assert.Equal(before, await db.Operators.CountAsync());
        Assert.False(await db.OperatorMembers.AnyAsync(m => m.UserId == auth.User.UserId));
        Assert.False(await db.AppUserRoles.AnyAsync(r => r.UserId == auth.User.UserId && r.RoleCode == Roles.OperatorMember));
    }

    [Fact]
    public async Task Concurrent_creation_and_submission_only_succeed_once()
    {
        var (client, auth, _) = await UserAsync();
        await using var db = fixture.OpenDb();
        var before = await db.Operators.CountAsync();
        var results = await Task.WhenAll(
            client.PostAsJsonAsync("/api/operators", Profile()),
            client.PostAsJsonAsync("/api/operators", Profile()));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(before + 1, await db.Operators.CountAsync());
        Assert.Equal(1, await db.OperatorMembers.CountAsync(m => m.UserId == auth.User.UserId));
        Assert.Equal(1, await db.AppUserRoles.CountAsync(r => r.UserId == auth.User.UserId && r.RoleCode == Roles.OperatorMember));
        var operatorCount = await db.Operators.CountAsync();
        await db.Operators.Where(o => o.OperatorMembers.Any(m => m.UserId == auth.User.UserId))
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.FarmPhotoUri, "test-image.jpg"));
        await UploadCertificateAsync(client);
        var submissions = await Task.WhenAll(
            client.PostAsync("/api/operators/me/submit", null),
            client.PostAsync("/api/operators/me/submit", null));
        Assert.Single(submissions, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(submissions, r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        Assert.Equal(operatorCount, await db.Operators.CountAsync());
    }

    [Fact]
    public async Task Existing_role_is_not_duplicated_and_invalid_input_is_rejected()
    {
        var (client, auth, _) = await UserAsync();
        await using var db = fixture.OpenDb();
        db.AppUserRoles.Add(new AppUserRole { UserId = auth.User.UserId, RoleCode = Roles.OperatorMember, GrantedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/operators", new { legalName = "  ", taxCode = new string('1', 15) })).StatusCode);
        var created = await CreateAsync(client);
        Assert.Equal(1, await db.AppUserRoles.CountAsync(r => r.UserId == auth.User.UserId && r.RoleCode == Roles.OperatorMember));
        var op = await db.Operators.FindAsync(created.GetProperty("operatorId").GetInt64());
        op!.FarmAddress = " ";
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);
    }

    [Fact]
    public async Task Submit_requires_coordinates_and_supports_up_to_five_farm_photos()
    {
        var (client, _, _) = await UserAsync();
        var taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString();
        await CreateAsync(client, new { partyType = "Household", legalName = "Trại ảnh nhiều", taxCode, businessRegNo = "61A8000501", farmAddress = "Năm Căn, Cà Mau" });

        using var bitmap = new SkiaSharp.SKBitmap(12, 12);
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var bytes = png.ToArray();

        HttpContent PhotoForm()
        {
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "file", "farm.png");
            return form;
        }

        var photoIds = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            using var form = PhotoForm();
            var res = await client.PostAsync("/api/operators/me/farm-photos", form);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            photoIds.Add(body.GetProperty("photoId").GetInt64());
        }

        // Ảnh thứ 6 bị từ chối.
        using (var sixth = PhotoForm())
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync("/api/operators/me/farm-photos", sixth)).StatusCode);

        // Chưa có tọa độ → không cho submit.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);

        // Xóa 1 ảnh và xem ảnh còn lại theo photoId.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/operators/me/farm-photos/{photoIds[0]}")).StatusCode);
        Assert.Equal(bytes, await client.GetByteArrayAsync($"/api/operators/me/farm-photos/{photoIds[1]}"));

        var me = await client.GetFromJsonAsync<JsonElement>("/api/operators/me");
        Assert.Equal(4, me.GetProperty("farmPhotos").GetArrayLength());

        // Ảnh cơ sở nuôi (record_type = 'FarmPhoto') không được lẫn vào danh sách giấy tờ pháp lý (record_type = 'Document').
        var partyDocs = await client.GetFromJsonAsync<JsonElement>("/api/me/party/documents");
        Assert.Equal(0, partyDocs.GetArrayLength());

        // Bổ sung tọa độ + giấy ĐKKD -> submit thành công.
        await UploadCertificateAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/operators/me", new
        {
            partyType = "Household",
            legalName = "Trại ảnh nhiều",
            taxCode,
            businessRegNo = "61A8000501",
            farmAddress = "Năm Căn, Cà Mau",
            farmLatitude = 8.758123m,
            farmLongitude = 104.996456m,
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);
    }

    [Fact]
    public async Task Company_auto_syncs_business_reg_no_and_rejects_individual_or_cooperative_types()
    {
        var (client, auth, _) = await UserAsync();

        foreach (var forbiddenType in new[] { "Individual", "Cooperative" })
        {
            var bad = await client.PostAsJsonAsync("/api/operators", new
            {
                partyType = forbiddenType,
                legalName = "Trại không hợp lệ",
                taxCode = "079000000001",
                farmAddress = "Cà Mau",
            });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
            Assert.Equal("operator.party_type_not_allowed", (await bad.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        var taxCode10 = Random.Shared.NextInt64(1000000000, 9999999999).ToString();
        var created = await CreateAsync(client, new
        {
            partyType = "Company",
            legalName = "Công ty TNHH Nuôi Cua Biển",
            taxCode = taxCode10,
            farmAddress = "Năm Căn, Cà Mau",
            farmLatitude = 8.758123m,
            farmLongitude = 104.996456m,
        });
        Assert.Equal(taxCode10, created.GetProperty("businessRegNo").GetString());
        await using (var db = fixture.OpenDb())
        {
            var party = await db.Parties.SingleAsync(p => p.PartyId == db.AppUsers.Where(u => u.UserId == auth.User.UserId).Select(u => u.PartyId).Single());
            Assert.Equal("Company", party.PartyType);
        }

        var mismatch = await client.PutAsJsonAsync("/api/operators/me", new
        {
            partyType = "Company",
            legalName = "Công ty TNHH Nuôi Cua Biển",
            taxCode = taxCode10,
            businessRegNo = "9999999999",
            farmAddress = "Năm Căn, Cà Mau",
            farmLatitude = 8.758123m,
            farmLongitude = 104.996456m,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
        Assert.Equal("operator.company_msdn_must_match_tax_code", (await mismatch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Investor_cannot_register_as_operator()
    {
        var client = fixture.Factory.CreateClient();
        var reg = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = $"inv-op-{Guid.NewGuid():N}@test.local",
            password = "Test-password-123",
            fullName = "Nhà đầu tư cá nhân",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}",
            role = "Investor",
            partyType = "Individual",
        });
        reg.EnsureSuccessStatusCode();
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var response = await client.PostAsJsonAsync("/api/operators", Profile());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("operator.investor_role_conflict", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
