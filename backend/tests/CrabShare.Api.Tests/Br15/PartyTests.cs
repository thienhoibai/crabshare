using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Accounts;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>G0: đối tác, vai trò, địa điểm, bên liên quan, pool kiểm phẩm, tham số nền tảng (BR-001…017, 217, 218).</summary>
[Trait("Category", "Database")]
public sealed class PartyTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    [Fact]
    public async Task Register_creates_one_party_with_customer_and_investor_roles()
    {
        using var anon = f.Factory.CreateClient();
        var email = $"org-{Guid.NewGuid():N}@test.local";
        var response = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            email, password = "Test-password-123", fullName = "Trần Đại Diện", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Investor",
            partyType = "Company", legalName = "Công ty TNHH Hải Sản Test", registrationNo = $"03{Random.Shared.Next(10000000, 99999999)}",
            customerType = "Wholesaler",
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = f.OpenDb();
        var user = await db.AppUsers.Include(u => u.Investor).Include(u => u.Customer).SingleAsync(u => u.Email == email);
        var party = await db.Parties.Include(p => p.Roles).SingleAsync(p => p.PartyId == user.PartyId);
        Assert.Equal("Company", party.PartyType);
        Assert.Equal("Công ty TNHH Hải Sản Test", party.LegalName);
        Assert.Equal("Trần Đại Diện", party.Representative);
        Assert.Equal(["Customer", "Investor"], party.Roles.Select(r => r.RoleType).Order().ToArray());
        Assert.Equal("Organization", user.Investor!.InvestorKind);
        Assert.Equal("Wholesaler", user.Customer!.CustomerType);
        Assert.StartsWith("DT", party.PartyCode);
    }

    [Fact]
    public async Task Organization_registration_requires_legal_name()
    {
        using var anon = f.Factory.CreateClient();
        var response = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            email = $"x-{Guid.NewGuid():N}@test.local", password = "Test-password-123", fullName = "A", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", partyType = "Household",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("auth.legal_name_required", await Br15Fixture.ErrorCode(response));
    }

    [Fact]
    public async Task Changing_personal_legal_name_requires_new_identity_and_bank_checks()
    {
        var userId = await f.CreateUserAsync("Nguyễn An", Roles.Investor, Roles.Customer);
        using var client = f.Client(userId, Roles.Investor, Roles.Customer);
        var partyId = await f.PartyIdOfUserAsync(userId);
        await using var db = f.OpenDb();
        var party = await db.Parties.AsNoTracking().SingleAsync(p => p.PartyId == partyId);
        var saved = await client.PutAsJsonAsync("/api/me/payout-account", new
        {
            bankCode = "VCB", accountNo = Random.Shared.NextInt64(1000000000, 9999999999).ToString(),
            accountHolderName = party.LegalName,
        });
        saved.EnsureSuccessStatusCode();
        var updated = await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName = party.LegalName + " Mới", partyType = "Individual", registrationNo = party.RegistrationNo,
            representative = party.Representative, phone = party.Phone,
        });
        updated.EnsureSuccessStatusCode();
        Assert.Equal("Unverified", await db.Investors.Where(i => i.UserId == userId).Select(i => i.VerificationStatus).SingleAsync());
        var payout = (await client.GetFromJsonAsync<PayoutProfileResponse>("/api/me/payout-account"))!;
        Assert.False(payout.RecipientVerified);
        Assert.Equal("Pending", payout.Account!.NameMatchStatus);
        Assert.Equal("Locked", payout.Account.Status);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("+84")]
    public async Task A_phone_number_already_in_use_is_refused_in_plain_words(string prefixOfSecondAttempt)
    {
        using var anon = f.Factory.CreateClient();
        var subscriber = $"76{Random.Shared.Next(1000000, 9999999)}";
        object Body(string phone) => new { email = $"p-{Guid.NewGuid():N}@test.local", password = "Test-password-123", fullName = "Người Dùng Số", phone };

        Assert.Equal(HttpStatusCode.OK, (await anon.PostAsJsonAsync("/api/auth/register", Body("+84" + subscriber))).StatusCode);

        // Cùng số đó, gõ lại y hệt hoặc gõ theo kiểu trong nước, đều là trùng
        var second = await anon.PostAsJsonAsync("/api/auth/register", Body(prefixOfSecondAttempt + subscriber));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var problem = await second.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("auth.phone_taken", problem.GetProperty("code").GetString());
        var detail = problem.GetProperty("detail").GetString()!;
        Assert.Equal("Số điện thoại này đã được dùng cho một tài khoản khác.", detail);
        Assert.DoesNotContain(subscriber, detail);
    }

    [Fact]
    public async Task Supplier_recorded_by_farmer_waits_for_admin_then_appears_in_directory()
    {
        var farmer = await f.CreateFarmerAsync();
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/parties/external", new
        {
            legalName = $"Vựa cua Năm Căn {f.Next()}", partyType = "Household", phone = "0912345678", roleType = "Supplier",
        }));
        Assert.Equal("Pending", created.GetProperty("verificationStatus").GetString());
        var partyId = created.GetProperty("partyId").GetInt64();

        var before = await Br15Fixture.Body(await client.GetAsync("/api/parties/directory?roleType=Supplier"));
        Assert.DoesNotContain(before.EnumerateArray(), p => p.GetProperty("partyId").GetInt64() == partyId);

        using var admin = f.Admin();
        var verified = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/parties/{partyId}/verify", null));
        Assert.Equal("Verified", verified.GetProperty("verificationStatus").GetString());
        Assert.Contains(verified.GetProperty("roles").EnumerateArray(),
            r => r.GetProperty("roleType").GetString() == "Supplier" && r.GetProperty("status").GetString() == "Active");

        var after = await Br15Fixture.Body(await client.GetAsync("/api/parties/directory?roleType=Supplier"));
        Assert.Contains(after.EnumerateArray(), p => p.GetProperty("partyId").GetInt64() == partyId);
    }

    [Fact]
    public async Task Reject_needs_reason_and_role_cannot_activate_on_unverified_party()
    {
        var farmer = await f.CreateFarmerAsync();
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/parties/external", new
        {
            legalName = $"Nhà hàng thu mua {f.Next()}", partyType = "Company", phone = "0911111111", roleType = "OfftakeBuyer",
        }));
        var partyId = created.GetProperty("partyId").GetInt64();
        using var admin = f.Admin();
        var noReason = await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/reject", new { });
        Assert.Equal("party.reason_required", await Br15Fixture.ErrorCode(noReason));
        var activate = await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/roles", new { roleType = "OfftakeBuyer", status = "Active" });
        Assert.Equal("party.not_verified", await Br15Fixture.ErrorCode(activate));
        var rejected = await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/reject", new { reason = "Không có giấy phép" }));
        Assert.Equal("Rejected", rejected.GetProperty("verificationStatus").GetString());
        Assert.Contains(rejected.GetProperty("roles").EnumerateArray(), r => r.GetProperty("status").GetString() == "Revoked");
    }

    [Fact]
    public async Task Related_party_keeps_only_last_four_digits_and_rejects_duplicates()
    {
        var farmer = await f.CreateFarmerAsync();
        using var client = farmer.Client(f);
        var body = new { fullName = "Nguyễn Văn Em", relation = "Em ruột", idNumber = "079123456789" };
        var added = await Br15Fixture.Body(await client.PostAsJsonAsync("/api/me/related-parties", body));
        Assert.Equal("6789", added.GetProperty("idNumberLast4").GetString());
        var duplicate = await client.PostAsJsonAsync("/api/me/related-parties", body);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        await using var db = f.OpenDb();
        var row = await db.RelatedParties.SingleAsync(r => r.PartyId == farmer.PartyId);
        Assert.DoesNotContain("079123456789", row.IdNumberDigest);
        Assert.Equal(64, row.IdNumberDigest.Length);
    }

    [Fact]
    public async Task Farm_site_needs_coordinates_and_one_default_per_type()
    {
        var farmer = await f.CreateFarmerAsync();
        using var client = farmer.Client(f);
        var noCoords = await client.PostAsJsonAsync("/api/me/sites", new { siteType = "Farm", name = "Trại 2", addressLine = "Ngọc Hiển" });
        Assert.Equal("party.farm_coordinates", await Br15Fixture.ErrorCode(noCoords));
        var second = await Br15Fixture.Body(await client.PostAsJsonAsync("/api/me/sites", new
        {
            siteType = "Farm", name = "Trại 2", addressLine = "Ngọc Hiển", latitude = 8.65m, longitude = 105.0m, isDefault = true,
        }));
        Assert.True(second.GetProperty("isDefault").GetBoolean());
        var farms = await Br15Fixture.Body(await client.GetAsync("/api/me/sites?siteType=Farm"));
        Assert.Equal(1, farms.EnumerateArray().Count(s => s.GetProperty("isDefault").GetBoolean()));
        Assert.Equal(2, farms.GetArrayLength());
    }

    [Fact]
    public async Task Qc_pool_grant_list_and_operator_conflict()
    {
        var qc = await f.CreateUserAsync("QC", Roles.Customer);
        var farmer = await f.CreateFarmerAsync();
        using var admin = f.Admin();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/qc-inspectors", new { userId = qc })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/admin/qc-inspectors", new { userId = qc })).StatusCode);
        var conflict = await admin.PostAsJsonAsync("/api/admin/qc-inspectors", new { userId = farmer.UserId });
        Assert.Equal("qc.operator_conflict", await Br15Fixture.ErrorCode(conflict));
        var list = await Br15Fixture.Body(await admin.GetAsync("/api/admin/qc-inspectors"));
        Assert.Contains(list.EnumerateArray(), q => q.GetProperty("userId").GetInt64() == qc);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/qc-inspectors/{qc}")).StatusCode);
    }

    [Fact]
    public async Task Parameters_are_append_only_with_future_effective_dates()
    {
        using var admin = f.Admin();
        var past = await admin.PostAsJsonAsync("/api/admin/parameters", new { key = "DepositRatePct", value = 25, effectiveFrom = DateTimeOffset.UtcNow.AddDays(-2) });
        Assert.Equal("parameter.past_effective", await Br15Fixture.ErrorCode(past));
        var range = await admin.PostAsJsonAsync("/api/admin/parameters", new { key = "DepositRatePct", value = 250, effectiveFrom = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.Equal("parameter.out_of_range", await Br15Fixture.ErrorCode(range));
        var future = DateTimeOffset.UtcNow.AddDays(3);
        Assert.Equal(HttpStatusCode.Created,
            (await admin.PostAsJsonAsync("/api/admin/parameters", new { key = "MinOrderCrabs", value = 12, effectiveFrom = future })).StatusCode);

        var publicValues = await Br15Fixture.Body(await f.Factory.CreateClient().GetAsync("/api/parameters"));
        Assert.Equal(10m, publicValues.GetProperty("MinOrderCrabs").GetDecimal()); // giá trị mới chưa tới ngày hiệu lực

        await using var db = f.OpenDb();
        var update = () => db.Database.ExecuteSqlRawAsync("UPDATE dbo.platform_parameter SET value = 1 WHERE param_key = 'MinOrderCrabs'");
        await Assert.ThrowsAnyAsync<Exception>(update);
    }

    [Fact]
    public async Task Farm_approval_verifies_party_and_activates_farmer_role()
    {
        var userId = await f.CreateUserAsync("Người nuôi mới", Roles.Customer);
        using var client = f.Client(userId, Roles.Customer);
        var created = await client.PostAsJsonAsync("/api/operators", new
        {
            legalName = $"Hộ nuôi Cua Đất Mũi {f.Next()}", taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            farmAddress = "Đất Mũi, Cà Mau",
            farmLatitude = 8.609000m,
            farmLongitude = 104.756000m,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using (var db = f.OpenDb())
            await db.Operators.Where(o => o.OperatorMembers.Any(m => m.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.FarmPhotoUri, "test-image.jpg"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);

        await using (var db = f.OpenDb())
        {
            var partyId = await db.AppUsers.Where(u => u.UserId == userId).Select(u => u.PartyId).SingleAsync();
            var role = await db.PartnerRoles.SingleAsync(r => r.PartyId == partyId && r.RoleType == "Farmer");
            Assert.Equal("Pending", role.Status);
        }

        long operatorId;
        await using (var db = f.OpenDb())
            operatorId = await db.OperatorMembers.Where(m => m.UserId == userId).Select(m => m.OperatorId).SingleAsync();
        using var admin = f.Admin();
        var approve = await admin.PostAsJsonAsync($"/api/admin/operators/{operatorId}/approve", new { approvedSlotCapacity = 100 });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        await using (var db = f.OpenDb())
        {
            var partyId = await db.Operators.Where(o => o.OperatorId == operatorId).Select(o => o.PartyId).SingleAsync();
            var party = await db.Parties.Include(p => p.Roles).SingleAsync(p => p.PartyId == partyId);
            Assert.Equal("Verified", party.VerificationStatus);
            Assert.Equal("Individual", party.PartyType);
            Assert.Null(party.RegistrationNo);
            Assert.Contains(party.Roles, r => r.RoleType == "Farmer" && r.Status == "Active");
            Assert.True(await db.PartySites.AnyAsync(s => s.PartyId == partyId && s.SiteType == "Farm"));
        }
    }

    [Fact]
    public async Task Verifying_party_or_activating_farmer_role_syncs_submitted_operator_and_audit_chain()
    {
        var userId = await f.CreateUserAsync("Chủ hộ đồng bộ", Roles.Customer);
        using var client = f.Client(userId, Roles.Customer);
        var created = await client.PostAsJsonAsync("/api/operators", new
        {
            legalName = $"Hộ nuôi Đồng Bộ {f.Next()}", taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            farmAddress = "Năm Căn, Cà Mau",
            farmLatitude = 8.758123m,
            farmLongitude = 104.996456m,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        long operatorId;
        long partyId;
        await using (var db = f.OpenDb())
        {
            var op = await db.Operators.SingleAsync(o => o.OperatorMembers.Any(m => m.UserId == userId));
            operatorId = op.OperatorId;
            partyId = op.PartyId!.Value;
            op.FarmPhotoUri = "test-image.jpg";
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);

        using var admin = f.Admin();
        var dossier = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/parties/{partyId}/dossier"));
        Assert.Equal(operatorId, dossier.GetProperty("operator").GetProperty("operatorId").GetInt64());
        Assert.Equal("Submitted", dossier.GetProperty("operator").GetProperty("status").GetString());

        var opDetail = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/operators/{operatorId}"));
        Assert.Equal(partyId, opDetail.GetProperty("partyId").GetInt64());

        // Admin xác minh trên trang Đối tác -> hộ nuôi đang Submitted phải chuyển Approved và có trại mặc định
        var verified = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/parties/{partyId}/verify", null));
        Assert.Equal("Verified", verified.GetProperty("verificationStatus").GetString());
        Assert.Contains(verified.GetProperty("roles").EnumerateArray(),
            r => r.GetProperty("roleType").GetString() == "Farmer" && r.GetProperty("status").GetString() == "Active");

        var me = await Br15Fixture.Body(await client.GetAsync("/api/operators/me"));
        Assert.Equal("Approved", me.GetProperty("status").GetString());

        // Admin tạm dừng vai trò Người nuôi trên trang Đối tác -> Operator chuyển Suspended; bật lại -> Approved
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/roles",
            new { roleType = "Farmer", status = "Suspended", note = "Tạm dừng kiểm tra" })).StatusCode);
        Assert.Equal("Suspended", (await Br15Fixture.Body(await client.GetAsync("/api/operators/me"))).GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/roles",
            new { roleType = "Farmer", status = "Active", note = "Đủ điều kiện hoạt động lại" })).StatusCode);
        Assert.Equal("Approved", (await Br15Fixture.Body(await client.GetAsync("/api/operators/me"))).GetProperty("status").GetString());

        await using (var db = f.OpenDb())
            Assert.True(await db.PartySites.AnyAsync(s => s.PartyId == partyId && s.SiteType == "Farm" && s.Status == "Active"));
    }

    [Fact]
    public async Task Rejecting_party_also_rejects_submitted_operator_so_owner_can_edit()
    {
        var userId = await f.CreateUserAsync("Chủ hộ bị từ chối", Roles.Customer);
        using var client = f.Client(userId, Roles.Customer);
        var created = await client.PostAsJsonAsync("/api/operators", new
        {
            legalName = $"Hộ nuôi Từ Chối {f.Next()}", taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            farmAddress = "Đất Mũi, Cà Mau",
            farmLatitude = 8.609000m,
            farmLongitude = 104.756000m,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        long partyId;
        await using (var db = f.OpenDb())
        {
            var op = await db.Operators.SingleAsync(o => o.OperatorMembers.Any(m => m.UserId == userId));
            partyId = op.PartyId!.Value;
            op.FarmPhotoUri = "test-image.jpg";
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);

        using var admin = f.Admin();
        var rejected = await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/reject", new { reason = "Ảnh cơ sở không rõ số hộp" });
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

        var me = await Br15Fixture.Body(await client.GetAsync("/api/operators/me"));
        Assert.Equal("Rejected", me.GetProperty("status").GetString());
        Assert.True(me.GetProperty("canEdit").GetBoolean());
        Assert.Equal("Ảnh cơ sở không rõ số hộp", me.GetProperty("rejectionReason").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Farm_approval_verifies_legal_dossier_for_organization_only_when_documents_exist(bool hasDocument)
    {
        var userId = await f.CreateUserAsync("Chủ hộ tổ chức", Roles.Customer);
        var partyId = await f.PartyIdOfUserAsync(userId);
        await using (var db = f.OpenDb())
        {
            var party = await db.Parties.SingleAsync(p => p.PartyId == partyId);
            party.PartyType = "Household";
            party.LegalName = $"Hộ kinh doanh Cua Năm Căn {f.Next()}";
            party.Representative = "Chủ hộ tổ chức";
            await db.SaveChangesAsync();
        }

        using var client = f.Client(userId, Roles.Customer);
        var created = await client.PostAsJsonAsync("/api/operators", new
        {
            legalName = $"Hộ kinh doanh Cua Năm Căn {f.Next()}",
            taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            businessRegNo = $"61A8{Random.Shared.Next(100000, 999999)}",
            farmAddress = "Năm Căn, Cà Mau",
            farmLatitude = 8.758123m,
            farmLongitude = 104.996456m,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        long operatorId;
        await using (var db = f.OpenDb())
        {
            var op = await db.Operators.SingleAsync(o => o.OperatorMembers.Any(m => m.UserId == userId));
            operatorId = op.OperatorId;
            op.FarmPhotoUri = "test-image.jpg";
            if (!hasDocument)
            {
                op.Status = "Submitted";
                op.SubmittedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync();
        }

        if (hasDocument)
        {
            var photo = new ByteArrayContent(Br15Scenario.Jpeg("dkkd"));
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            using var form = new MultipartFormDataContent
            {
                { new StringContent("BusinessRegistration"), "DocType" },
                { new StringContent("Giấy ĐKKD hộ kinh doanh"), "Note" },
                { photo, "File", "dkkd.jpg" },
            };
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsync("/api/me/party/documents", form)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/operators/me/submit", null)).StatusCode);
        }

        using var admin = f.Admin();
        var approve = await admin.PostAsJsonAsync($"/api/admin/operators/{operatorId}/approve", new { approvedSlotCapacity = 1_000_000 });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        var partyDetail = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/parties/{partyId}"));
        Assert.Equal("Verified", partyDetail.GetProperty("verificationStatus").GetString());
        Assert.Equal(hasDocument, partyDetail.GetProperty("legalDossierVerified").GetBoolean());
    }
}
