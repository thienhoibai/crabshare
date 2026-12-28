using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Accounts;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>G0: đối tác, vai trò, địa điểm, bên liên quan, pool kiểm phẩm, tham số nền tảng (BR-001…017, 217, 218).</summary>
[Trait("Category", "Database")]
public sealed class PartyTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    [Fact]
    public async Task Register_creates_one_party_with_customer_and_investor_roles()
    {
        using var anon = f.Factory.CreateClient();
        var rejectedOrgInvestor = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            email = $"org-inv-{Guid.NewGuid():N}@test.local", password = "Test-password-123", fullName = "Trần Đại Diện",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Investor",
            partyType = "Company", legalName = "Công ty TNHH Hải Sản Test", registrationNo = $"03{Random.Shared.Next(10000000, 99999999)}",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejectedOrgInvestor.StatusCode);
        Assert.Equal("auth.investor_must_be_individual", await Br15Fixture.ErrorCode(rejectedOrgInvestor));

        var investorEmail = $"inv-{Guid.NewGuid():N}@test.local";
        var invResponse = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            email = investorEmail, password = "Test-password-123", fullName = "Nguyễn Nhà Đầu Tư",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Investor", partyType = "Individual",
        });
        Assert.Equal(HttpStatusCode.OK, invResponse.StatusCode);

        var customerEmail = $"b2b-{Guid.NewGuid():N}@test.local";
        var custResponse = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            email = customerEmail, password = "Test-password-123", fullName = "Trần Đại Diện",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Customer",
            partyType = "Company", legalName = "Công ty TNHH Hải Sản Test", registrationNo = $"03{Random.Shared.Next(10000000, 99999999)}",
            customerType = "Wholesaler",
        });
        Assert.Equal(HttpStatusCode.OK, custResponse.StatusCode);

        await using var db = f.OpenDb();
        var invUser = await db.AppUsers.Include(u => u.Investor).Include(u => u.Customer).SingleAsync(u => u.Email == investorEmail);
        var invParty = await db.Parties.Include(p => p.Roles).SingleAsync(p => p.PartyId == invUser.PartyId);
        Assert.Equal("Individual", invParty.PartyType);
        Assert.Equal("Individual", invUser.Investor!.InvestorKind);
        Assert.Equal(["Customer", "Investor"], invParty.Roles.Select(r => r.RoleType).Order().ToArray());
        Assert.StartsWith("DT", invParty.PartyCode);

        var custUser = await db.AppUsers.Include(u => u.Investor).Include(u => u.Customer).SingleAsync(u => u.Email == customerEmail);
        var custParty = await db.Parties.Include(p => p.Roles).SingleAsync(p => p.PartyId == custUser.PartyId);
        Assert.Equal("Company", custParty.PartyType);
        Assert.Equal("Công ty TNHH Hải Sản Test", custParty.LegalName);
        Assert.Equal("Trần Đại Diện", custParty.Representative);
        Assert.Null(custUser.Investor);
        Assert.Equal("Wholesaler", custUser.Customer!.CustomerType);
        Assert.Equal(["Customer"], custParty.Roles.Select(r => r.RoleType).ToArray());
        Assert.StartsWith("DT", custParty.PartyCode);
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
    public async Task Supplier_proposed_by_farmer_requires_admin_verification_before_appearing_in_directory()
    {
        var farmer = await f.CreateFarmerAsync();
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/parties/external", new
        {
            legalName = $"Vựa cua Năm Căn {f.Next()}", partyType = "Household", phone = "0912345678", roleType = "Supplier",
        }));
        Assert.Equal("Pending", created.GetProperty("verificationStatus").GetString());
        Assert.Contains(created.GetProperty("roles").EnumerateArray(),
            r => r.GetProperty("roleType").GetString() == "Supplier" && r.GetProperty("status").GetString() == "Pending");
        var partyId = created.GetProperty("partyId").GetInt64();

        // Trước khi Admin duyệt -> chưa xuất hiện trong danh sách chọn nhà cung cấp.
        var beforeVerify = await Br15Fixture.Body(await client.GetAsync("/api/parties/directory?roleType=Supplier"));
        Assert.DoesNotContain(beforeVerify.EnumerateArray(), p => p.GetProperty("partyId").GetInt64() == partyId);

        using var admin = f.Admin();
        var verified = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/parties/{partyId}/verify", null));
        Assert.Equal("Verified", verified.GetProperty("verificationStatus").GetString());
        Assert.Contains(verified.GetProperty("roles").EnumerateArray(),
            r => r.GetProperty("roleType").GetString() == "Supplier" && r.GetProperty("status").GetString() == "Active");

        var afterVerify = await Br15Fixture.Body(await client.GetAsync("/api/parties/directory?roleType=Supplier"));
        Assert.Contains(afterVerify.EnumerateArray(), p => p.GetProperty("partyId").GetInt64() == partyId);

        // Admin tự ghi nhận qua POST /api/admin/parties vẫn được xác minh ngay.
        var adminCreated = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parties", new
        {
            legalName = $"Vựa cua Admin tạo {f.Next()}", partyType = "Household", phone = "0912345679", roleType = "Supplier",
        }));
        Assert.Equal("Verified", adminCreated.GetProperty("verificationStatus").GetString());
        Assert.Contains(adminCreated.GetProperty("roles").EnumerateArray(),
            r => r.GetProperty("roleType").GetString() == "Supplier" && r.GetProperty("status").GetString() == "Active");
    }

    [Fact]
    public async Task Reject_needs_reason_and_role_cannot_activate_on_unverified_party()
    {
        var userId = await f.CreateUserAsync($"Nhà hàng thu mua {f.Next()}", CrabShare.Api.Common.Auth.Roles.Customer);
        var partyId = await f.PartyIdOfUserAsync(userId);
        await using (var db = f.OpenDb())
        {
            await db.Parties.Where(p => p.PartyId == partyId).ExecuteUpdateAsync(x => x.SetProperty(p => p.VerificationStatus, "Pending").SetProperty(p => p.VerifiedAt, (DateTimeOffset?)null));
            await db.PartnerRoles.Where(r => r.PartyId == partyId).ExecuteUpdateAsync(x => x.SetProperty(r => r.RoleType, "OfftakeBuyer").SetProperty(r => r.Status, "Pending"));
        }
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
    public async Task Related_party_declared_without_code_is_blocked_by_the_tax_number_of_the_household()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        var related = await Br15Scenario.CustomerAsync(f);
        var stranger = await Br15Scenario.CustomerAsync(f);
        const string idNumber = "079123450001";
        await using (var db = f.OpenDb())
        {
            (await db.Parties.SingleAsync(p => p.PartyId == related.PartyId)).RegistrationNo = idNumber;
            (await db.Parties.SingleAsync(p => p.PartyId == stranger.PartyId)).RegistrationNo = "079123450002";
            await db.SaveChangesAsync();
        }
        using var farmer = batch.Farmer.Client(f);
        var added = await Br15Fixture.Body(await farmer.PostAsJsonAsync("/api/me/related-parties", new { fullName = "Nguyễn Văn Em", relation = "Em ruột", idNumber }));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, added.GetProperty("linkedPartyCode").ValueKind);

        var lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 15 } };
        using var relatedBuyer = related.Client(f);
        var blocked = await Br15Fixture.PostJson(relatedBuyer, "/api/preorders", new { batchCode = batch.Code, deliverySiteId = related.SiteId, lines });
        Assert.Equal("preorder.related_party", await Br15Fixture.ErrorCode(blocked));
        using var strangerBuyer = stranger.Client(f);
        var allowed = await Br15Fixture.PostJson(strangerBuyer, "/api/preorders", new { batchCode = batch.Code, deliverySiteId = stranger.SiteId, lines });
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
    }

    [Fact]
    public async Task Investor_is_related_to_the_farmer_by_the_verified_id_number()
    {
        const string ownNumber = "079123450011", siblingNumber = "079123450012", strangerNumber = "079123450013";
        var farmer = await f.CreateFarmerAsync();
        await using (var db = f.OpenDb())
            await db.Operators.Where(o => o.OperatorId == farmer.OperatorId).ExecuteUpdateAsync(s => s.SetProperty(o => o.TaxCode, ownNumber));
        async Task<long> InvestorPartyAsync(string? idNumber)
        {
            var userId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
            if (idNumber is not null) await f.GiveIdNumberAsync(userId, idNumber);
            return await f.PartyIdOfUserAsync(userId);
        }
        var own = await InvestorPartyAsync(ownNumber);
        var sibling = await InvestorPartyAsync(siblingNumber);
        long[] candidates = [own, sibling, await InvestorPartyAsync(strangerNumber), await InvestorPartyAsync(null)];
        async Task<IEnumerable<long>> RelatedAsync()
        {
            await using var scope = f.Factory.Services.CreateAsyncScope();
            var directory = scope.ServiceProvider.GetRequiredService<PartyDirectory>();
            return (await directory.RelatedAmongAsync([farmer.PartyId], candidates, CancellationToken.None)).Order();
        }

        // Người nuôi chưa khai ai: vẫn nhận ra tài khoản nhà đầu tư mang đúng mã số thuế của hộ nuôi.
        Assert.Equal([own], await RelatedAsync());

        using var client = farmer.Client(f);
        await Br15Fixture.Body(await client.PostAsJsonAsync("/api/me/related-parties", new { fullName = "Nguyễn Văn Em", relation = "Em ruột", idNumber = siblingNumber }));
        Assert.Equal([own, sibling], await RelatedAsync());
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
        // Form tạo Lô cần đủ ba số này để báo sớm khi vốn chưa chia được cho nhiều nhà đầu tư.
        Assert.Equal(1_000_000m, publicValues.GetProperty("MinContributionVnd").GetDecimal());
        Assert.Equal(10m, publicValues.GetProperty("MaxInvestorsPerBatch").GetDecimal());
        Assert.Equal(40m, publicValues.GetProperty("MaxInvestorPct").GetDecimal());

        await using var db = f.OpenDb();
        var update = () => db.Database.ExecuteSqlRawAsync("UPDATE dbo.platform_parameter SET value = 1 WHERE param_key = 'MinOrderCrabs'");
        await Assert.ThrowsAnyAsync<Exception>(update);
    }

    private static async Task UploadOperatorCertificateAsync(HttpClient client)
    {
        var doc = new ByteArrayContent(Br15Scenario.Jpeg("gpkd"));
        doc.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        using var form = new MultipartFormDataContent
        {
            { new StringContent("BusinessRegistration"), "DocType" },
            { new StringContent("Giấy chứng nhận đăng ký"), "Note" },
            { doc, "File", "gpkd.jpg" },
        };
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync("/api/me/party/documents", form)).StatusCode);
    }

    [Fact]
    public async Task Farm_approval_verifies_party_and_activates_farmer_role()
    {
        var userId = await f.CreateUserAsync("Người nuôi mới", Roles.Customer);
        using var client = f.Client(userId, Roles.Customer);
        var businessRegNo = $"61A8{Random.Shared.Next(100000, 999999)}";
        var created = await client.PostAsJsonAsync("/api/operators", new
        {
            partyType = "Household",
            legalName = $"Hộ nuôi Cua Đất Mũi {f.Next()}",
            taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            businessRegNo,
            farmAddress = "Đất Mũi, Cà Mau",
            farmLatitude = 8.609000m,
            farmLongitude = 104.756000m,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using (var db = f.OpenDb())
            await db.Operators.Where(o => o.OperatorMembers.Any(m => m.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.FarmPhotoUri, "test-image.jpg"));
        await UploadOperatorCertificateAsync(client);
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
            Assert.Equal("Household", party.PartyType);
            Assert.Equal(businessRegNo, party.RegistrationNo);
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
            partyType = "Household",
            legalName = $"Hộ nuôi Đồng Bộ {f.Next()}",
            taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            businessRegNo = $"61A8{Random.Shared.Next(100000, 999999)}",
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
        await UploadOperatorCertificateAsync(client);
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
            partyType = "Household",
            legalName = $"Hộ nuôi Từ Chối {f.Next()}",
            taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            businessRegNo = $"61A8{Random.Shared.Next(100000, 999999)}",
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
        await UploadOperatorCertificateAsync(client);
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

    [Theory]
    [InlineData("Household", "Hộ kinh doanh Hải Sản Miền Tây", "079190000123", "Trader", "Tư Mười")]
    [InlineData("Company", "Công ty TNHH Thủy Sản Sạch", "0312345678", "Wholesaler", "Nguyễn Giám Đốc")]
    public async Task Customer_b2b_onboarding_needs_phone_pin_tax_code_and_certificate_then_waits_for_admin(
        string partyType, string legalName, string taxCode, string customerType, string representative)
    {
        var userId = await f.CreateUserAsync("Khách mới", Roles.Customer);
        var partyId = await f.PartyIdOfUserAsync(userId);
        await using (var db = f.OpenDb())
        {
            var party = await db.Parties.SingleAsync(p => p.PartyId == partyId);
            party.VerificationStatus = "Unverified";
            party.VerifiedAt = null;
            await db.SaveChangesAsync();
        }
        using var client = f.Client(userId, Roles.Customer);
        var validPhone = $"09{Random.Shared.NextInt64(10000000, 99999999)}";

        // 1. Chưa có số điện thoại -> 422 party.phone_required
        var noPhone = await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName, partyType, registrationNo = taxCode, representative, completeCustomerProfile = true, customerType,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noPhone.StatusCode);
        Assert.Equal("party.phone_required", await Br15Fixture.ErrorCode(noPhone));

        // 2. Chưa có điểm giao đã ghim GPS -> 422 party.delivery_site_required
        var noPin = await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName, partyType, registrationNo = taxCode, representative, phone = validPhone, completeCustomerProfile = true, customerType,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noPin.StatusCode);
        Assert.Equal("party.delivery_site_required", await Br15Fixture.ErrorCode(noPin));

        // Điểm giao có tọa độ nhưng deliveryPinConfirmed = false vẫn bị chặn
        (await client.PostAsJsonAsync("/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Kho chưa ghim", addressLine = "12 Lê Lợi",
            latitude = 10.77m, longitude = 106.70m, deliveryPinConfirmed = false,
        })).EnsureSuccessStatusCode();
        var unconfirmedPin = await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName, partyType, registrationNo = taxCode, representative, phone = validPhone, completeCustomerProfile = true, customerType,
        });
        Assert.Equal("party.delivery_site_required", await Br15Fixture.ErrorCode(unconfirmedPin));

        // Thêm điểm giao đã ghim GPS
        (await client.PostAsJsonAsync("/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Điểm giao chính", addressLine = "45 Nguyễn Huệ",
            latitude = 10.774m, longitude = 106.703m, isDefault = true, deliveryPinConfirmed = true,
        })).EnsureSuccessStatusCode();

        // 3. Mã số thuế sai chuẩn -> 422 party.invalid_tax_code
        var badTax = await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName, partyType, registrationNo = "12345", representative, phone = validPhone, completeCustomerProfile = true, customerType,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badTax.StatusCode);
        Assert.Equal("party.invalid_tax_code", await Br15Fixture.ErrorCode(badTax));

        // 4. Khách cá nhân, thiếu mã số thuế hoặc thiếu giấy chứng nhận thì chưa hoàn tất được
        var effectiveTax = partyType == "Company" ? $"03{f.Next():D8}"[..10] : $"079{f.Next():D9}"[..12];
        Task<HttpResponseMessage> Save(string type, string? tax, bool complete) => client.PutAsJsonAsync("/api/me/party", new
        {
            legalName, partyType = type, registrationNo = tax, representative, phone = validPhone, completeCustomerProfile = complete, customerType,
        });
        Assert.Equal("party.customer_business_required", await Br15Fixture.ErrorCode(await Save("Individual", null, complete: true)));
        Assert.Equal("party.tax_code_required", await Br15Fixture.ErrorCode(await Save(partyType, "   ", complete: true)));
        Assert.Equal("party.documents_required", await Br15Fixture.ErrorCode(await Save(partyType, effectiveTax, complete: true)));

        // Lưu thông tin trước để nhận được giấy tờ của tổ chức, rồi gửi giấy và hoàn tất
        (await Save(partyType, effectiveTax, complete: false)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Created, (await UploadCertificateAsync(client)).StatusCode);
        var saved = await Br15Fixture.Body(await Save(partyType, effectiveTax, complete: true));
        Assert.Equal(partyType, saved.GetProperty("partyType").GetString());
        Assert.Equal(legalName, saved.GetProperty("legalName").GetString());
        Assert.Equal(effectiveTax, saved.GetProperty("registrationNo").GetString());
        Assert.Equal("Pending", saved.GetProperty("verificationStatus").GetString());
        Assert.False(saved.GetProperty("canBuyWholesale").GetBoolean());

        await using (var db = f.OpenDb())
        {
            var user = await db.AppUsers.Include(u => u.Customer).SingleAsync(u => u.UserId == userId);
            var party = await db.Parties.SingleAsync(p => p.PartyId == partyId);
            Assert.NotNull(user.CustomerProfileCompletedAt);
            Assert.Equal(validPhone, user.Phone);
            Assert.Equal(validPhone, party.Phone);
            Assert.Equal(legalName, user.Customer!.DisplayName);
            Assert.Equal(customerType, user.Customer.CustomerType);
        }

        // 5. Trùng mã số thuế với đối tác khác -> 409 party.registration_taken
        var secondUser = await f.CreateUserAsync("Khách trùng MST", Roles.Customer);
        using var second = f.Client(secondUser, Roles.Customer);
        var dup = await second.PutAsJsonAsync("/api/me/party", new
        {
            legalName = "Đơn vị trùng MST", partyType, registrationNo = effectiveTax, representative = "B",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}",
        });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal("party.registration_taken", await Br15Fixture.ErrorCode(dup));

        // 6. Chờ duyệt hoặc bị từ chối thì chưa mua được; gửi lại hồ sơ thì chờ duyệt tiếp; Admin xác minh xong mới mua được
        await AssertBuyingAsync(client, allowed: false);
        using var admin = f.Admin();
        (await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/reject", new { reason = "Ảnh giấy chứng nhận bị mờ" })).EnsureSuccessStatusCode();
        await AssertBuyingAsync(client, allowed: false);
        var resent = await Br15Fixture.Body(await Save(partyType, effectiveTax, complete: true));
        Assert.Equal("Pending", resent.GetProperty("verificationStatus").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, resent.GetProperty("rejectReason").ValueKind);
        (await admin.PostAsJsonAsync($"/api/admin/parties/{partyId}/verify", new { })).EnsureSuccessStatusCode();
        await AssertBuyingAsync(client, allowed: true);
    }

    [Theory]
    [InlineData("Individual")]
    [InlineData("Household")]
    public async Task Buyer_who_completed_the_profile_before_the_dossier_rule_keeps_buying(string partyType)
    {
        var userId = await UnverifiedUserAsync(Roles.Customer);
        await using (var db = f.OpenDb())
        {
            var user = await db.AppUsers.SingleAsync(u => u.UserId == userId);
            user.CustomerProfileCompletedAt = DateTimeOffset.UtcNow.AddDays(-10);
            (await db.Parties.SingleAsync(p => p.PartyId == user.PartyId)).PartyType = partyType;
            db.PartySites.Add(new PartySite
            {
                PartyId = user.PartyId!.Value, SiteCode = "DC-01", SiteType = "DeliveryAddress", Name = "Quán cũ", AddressLine = "45 Nguyễn Huệ",
                Latitude = 10.774m, Longitude = 106.703m, DeliveryPinConfirmed = true, IsDefault = true, Status = "Active",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        using var client = f.Client(userId, Roles.Customer);
        await AssertBuyingAsync(client, allowed: true);

        // Sửa hồ sơ không bị đòi giấy tờ, và tự gửi giấy tờ sau này cũng không làm mất quyền mua
        (await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName = "Quán cua Tư Mười", partyType, representative = "Tư Mười", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", completeCustomerProfile = true,
        })).EnsureSuccessStatusCode();
        if (partyType != "Individual") Assert.Equal(HttpStatusCode.Created, (await UploadCertificateAsync(client)).StatusCode);
        await AssertBuyingAsync(client, allowed: true);
    }

    [Fact]
    public async Task Unverified_investor_cannot_skip_the_buyer_review_by_completing_the_buyer_profile()
    {
        var userId = await UnverifiedUserAsync(Roles.Investor, Roles.Customer);
        using var client = f.Client(userId, Roles.Investor, Roles.Customer);
        (await client.PostAsJsonAsync("/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Nhà riêng", addressLine = "10 Nguyễn Trãi", latitude = 10.76m, longitude = 106.68m, isDefault = true, deliveryPinConfirmed = true,
        })).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName = "Quán A", partyType = "Individual", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", completeCustomerProfile = true,
        })).EnsureSuccessStatusCode();
        await AssertBuyingAsync(client, allowed: false);
    }

    private async Task<long> UnverifiedUserAsync(params string[] roles)
    {
        var userId = await f.CreateUserAsync("Khách", roles);
        var partyId = await f.PartyIdOfUserAsync(userId);
        await using var db = f.OpenDb();
        await db.Parties.Where(p => p.PartyId == partyId)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.VerificationStatus, "Unverified").SetProperty(p => p.VerifiedAt, (DateTimeOffset?)null));
        return userId;
    }

    private static async Task<HttpResponseMessage> UploadCertificateAsync(HttpClient client)
    {
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("dkkd"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        using var form = new MultipartFormDataContent { { new StringContent("BusinessRegistration"), "DocType" }, { photo, "File", "dkkd.jpg" } };
        return await client.PostAsync("/api/me/party/documents", form);
    }

    /// <summary>Hai cửa mua (cua sỉ, gói bán lại) và cờ gửi cho giao diện phải cùng một kết quả. Được mua thì lỗi kế tiếp là Lô, gói không có thật.</summary>
    private static async Task AssertBuyingAsync(HttpClient client, bool allowed)
    {
        var mine = await Br15Fixture.Body(await client.GetAsync("/api/me/party"));
        Assert.Equal(allowed, mine.GetProperty("canBuyWholesale").GetBoolean());
        var order = await Br15Fixture.PostJson(client, "/api/wholesale/orders", new
        {
            batchCode = "KHONG-CO", deliverySiteId = 1, receiveAt = DateTimeOffset.UtcNow.AddDays(1), lines = new[] { new { specCode = "FAT-L-G1", crabs = 10 } },
        });
        Assert.Equal(allowed ? "batch.not_found" : "customer.not_approved", await Br15Fixture.ErrorCode(order));
        var resale = await Br15Fixture.PostJson(client, "/api/customer/resales/KHONG-CO",
            new { siteId = 1, expectedTotal = 1, acceptFreshnessRisk = true, packages = Array.Empty<object>() });
        Assert.Equal(allowed ? "resale.package" : "customer.not_approved", await Br15Fixture.ErrorCode(resale));
    }

    [Fact]
    public async Task Investor_customer_locks_party_type_to_individual_and_preserves_verified_status()
    {
        var userId = await f.CreateUserAsync("Nguyễn Văn Nhà Đầu Tư", Roles.Investor, Roles.Customer);
        var partyId = await f.PartyIdOfUserAsync(userId);
        using var client = f.Client(userId, Roles.Investor, Roles.Customer);

        var wrongType = await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName = "Quán ăn A", partyType = "Household", representative = "Nguyễn Văn A",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongType.StatusCode);
        Assert.Equal("party.investor_must_be_individual", await Br15Fixture.ErrorCode(wrongType));

        (await client.PostAsJsonAsync("/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Quán ăn", addressLine = "10 Nguyễn Trãi",
            latitude = 10.76m, longitude = 106.68m, isDefault = true, deliveryPinConfirmed = true,
        })).EnsureSuccessStatusCode();

        var ok = await client.PutAsJsonAsync("/api/me/party", new
        {
            legalName = "Quán Hải Sản A", partyType = "Individual",
            phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}",
            completeCustomerProfile = true, customerType = "Restaurant",
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        await using var db = f.OpenDb();
        var user = await db.AppUsers.Include(u => u.Customer).Include(u => u.Investor).SingleAsync(u => u.UserId == userId);
        var party = await db.Parties.SingleAsync(p => p.PartyId == partyId);
        Assert.Equal("Individual", party.PartyType);
        Assert.Equal("Verified", party.VerificationStatus);
        Assert.Equal("Verified", user.Investor!.VerificationStatus);
        Assert.StartsWith("Nguyễn Văn Nhà Đầu Tư", party.LegalName);
        Assert.Equal("Quán Hải Sản A", user.Customer!.DisplayName);
        Assert.Equal("Restaurant", user.Customer.CustomerType);
        Assert.NotNull(user.CustomerProfileCompletedAt);
    }

    [Fact]
    public async Task Cross_role_separation_blocks_operator_funding_and_admin_cross_grants_and_other_farm_preorders()
    {
        var batchOwn = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var batchOther = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batchOwn.BatchId, 100 * Br15Scenario.CostPerCrab);
        await Br15Scenario.ConfirmedContributionAsync(f, batchOther.BatchId, 100 * Br15Scenario.CostPerCrab);

        // 1. Chủ trại không được góp vốn kể cả trên Lô của trại KHÁC (BR-076 bị gỡ)
        using (var opWithInvestorClaim = f.Client(batchOwn.Farmer.UserId, batchOwn.Farmer.OperatorId, Roles.OperatorMember, Roles.Investor, Roles.Customer))
        {
            var reserveOther = await Br15Fixture.PostJson(opWithInvestorClaim, $"/api/batches/{batchOther.Code}/contributions", new { amount = 5_000_000L });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, reserveOther.StatusCode);
            Assert.Equal("funding.operator_cannot_invest", await Br15Fixture.ErrorCode(reserveOther));
        }

        // 2. Admin gán chéo vai trò Investor <-> Farmer bị chặn 422 party.cross_role_conflict
        using var admin = f.Admin();
        var grantInvestorToOperator = await admin.PostAsJsonAsync($"/api/admin/parties/{batchOwn.Farmer.PartyId}/roles",
            new { roleType = "Investor", status = "Active" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, grantInvestorToOperator.StatusCode);
        Assert.Equal("party.cross_role_conflict", await Br15Fixture.ErrorCode(grantInvestorToOperator));

        var investorUserId = await f.CreateUserAsync("Nhà đầu tư thuần", Roles.Investor, Roles.Customer);
        var investorPartyId = await f.PartyIdOfUserAsync(investorUserId);
        var grantFarmerToInvestor = await admin.PostAsJsonAsync($"/api/admin/parties/{investorPartyId}/roles",
            new { roleType = "Farmer", status = "Active" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, grantFarmerToInvestor.StatusCode);
        Assert.Equal("party.cross_role_conflict", await Br15Fixture.ErrorCode(grantFarmerToInvestor));

        // 3. Operator + Customer bị chặn ở Lô của chính mình (BR-094), và ở Lô gọi vốn của trại khác vì không phải nhà đầu tư của Lô đó
        using var farmerBuyer = batchOwn.Farmer.Client(f);
        var site = await Br15Fixture.Body(await Br15Fixture.PostJson(farmerBuyer, "/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Điểm nhận của hộ", addressLine = "Phường 5, Cà Mau",
            latitude = 9.1769m, longitude = 105.1509m, isDefault = true, deliveryPinConfirmed = true,
            contactName = "Chủ hộ", contactPhone = "0912345678",
        }));
        var siteId = site.GetProperty("siteId").GetInt64();
        var lines = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 15 } };

        var ownOrder = await Br15Fixture.PostJson(farmerBuyer, "/api/preorders", new { batchCode = batchOwn.Code, deliverySiteId = siteId, lines });
        Assert.Equal(HttpStatusCode.Forbidden, ownOrder.StatusCode);
        Assert.Equal("preorder.related_party", await Br15Fixture.ErrorCode(ownOrder));

        var otherOrder = await Br15Fixture.PostJson(farmerBuyer, "/api/preorders", new { batchCode = batchOther.Code, deliverySiteId = siteId, lines });
        Assert.Equal("preorder.investor_only", await Br15Fixture.ErrorCode(otherOrder));
    }
}
