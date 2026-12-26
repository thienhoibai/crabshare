using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace CrabShare.Api.Tests;

/// <summary>
/// TH-08: hợp đồng sinh từ mẫu + ký số. Lô trong fixture theo quy tắc cũ: bên nào ký trước cũng được (chủ hộ nuôi hoặc nhà đầu tư), bên sau ký nối vào file bên trước.
/// Hoàn thành khi: một bên không ký hai lần (409); FullySigned có final_hash; tải được PDF; ghi audit.
/// </summary>
[Trait("Category", "Database")]
public class ContractDatabaseTests(FundingDatabaseFixture fixture) : IClassFixture<FundingDatabaseFixture>
{
    private const string Password = "Test-password-123";

    private async Task<(HttpClient Client, long UserId)> LoginAsync(string email)
    {
        var client = fixture.Factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth.User.UserId);
    }

    private async Task<string> RegisterAsync(string role, string fullName)
    {
        var email = $"th08-{Guid.NewGuid():N}@test.local";
        (await fixture.Factory.CreateClient().PostAsJsonAsync("/api/auth/register", new { email, password = Password, fullName, phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role }))
            .EnsureSuccessStatusCode();
        return email;
    }

    /// <summary>Nhà đầu tư đã eKYC và đã xác nhận bản công bố rủi ro, sẵn sàng giữ chỗ.</summary>
    private async Task<(HttpClient Client, long UserId)> InvestorAsync(string fullName = "Nguyễn Văn Bên B")
    {
        var (client, userId) = await LoginAsync(await RegisterAsync("Investor", fullName));
        await using (var db = fixture.OpenDb())
            await db.Investors.Where(i => i.UserId == userId).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.VerificationStatus, "Verified").SetProperty(i => i.VerifiedAt, DateTimeOffset.UtcNow));
        var rd = (await client.GetFromJsonAsync<RiskDisclosureResponse>("/api/risk-disclosures/active"))!;
        (await client.PostAsJsonAsync("/api/risk-acknowledgements", new { rd.RiskDisclosureId, scrolledToEnd = true })).EnsureSuccessStatusCode();
        return (client, userId);
    }

    /// <summary>Thành viên của hộ nuôi trong fixture (Owner được ký, Staff chỉ xem).</summary>
    private async Task<HttpClient> OperatorMemberAsync(string memberRole)
    {
        var email = await RegisterAsync("Customer", $"Thành viên {memberRole}");
        await using (var db = fixture.OpenDb())
        {
            var userId = await db.AppUsers.Where(u => u.Email == email).Select(u => u.UserId).SingleAsync();
            var now = DateTimeOffset.UtcNow;
            db.AppUserRoles.Add(new AppUserRole { UserId = userId, RoleCode = Roles.OperatorMember, GrantedAt = now, CreatedAt = now });
            db.OperatorMembers.Add(new OperatorMember { UserId = userId, OperatorId = fixture.OperatorId, MemberRole = memberRole, JoinedAt = now, CreatedAt = now });
            await db.SaveChangesAsync();
        }
        return (await LoginAsync(email)).Client;
    }

    private async Task<string> FundingBatchAsync()
    {
        await using var db = fixture.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var code = $"TK-{Guid.NewGuid():N}"[..20];
        db.Batches.Add(new Batch
        {
            BatchCode = code, OperatorId = fixture.OperatorId, CrabType = "FatteningMudCrab", Title = "Lô test hợp đồng",
            SeedQuantity = 1200, ExpectedOutputKg = 400, CycleDays = 90, RestockCutoffDays = 15,
            MinViableCapital = 5_000_000, TargetCapital = 10_000_000, MaxCapital = 10_000_000, MinContribution = 1_000_000,
            OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
            Status = "Funding", FundingOpenAt = now.AddDays(-1), FundingDeadline = now.AddDays(10), CreatedAt = now, UpdatedAt = now,
            BatchAccount = new BatchAccount
            {
                ProviderName = "Sandbox", ProviderAccountNo = "SBX" + code[3..], Status = "Open", OpenedAt = now, CreatedAt = now, UpdatedAt = now,
            },
        });
        await db.SaveChangesAsync();
        return code;
    }

    private static async Task<long> ReserveAsync(HttpClient investor, string code, long amount = 2_000_000)
    {
        var response = await investor.PostAsJsonAsync($"/api/batches/{code}/contributions", new { amount });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ContributionResponse>())!.ContributionId;
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    [Fact]
    public async Task Contract_signed_operator_first_then_investor_keeps_every_version_hash()
    {
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync();
        var contributionId = await ReserveAsync(investor, code);

        // Màn 3: lập hợp đồng; gọi lại trả đúng hợp đồng đó
        var created = await investor.PostAsync($"/api/contributions/{contributionId}/contract", null);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.Draft, draft.Status);
        Assert.Null(draft.NextSigner); // chưa ai ký: bên nào ký trước cũng được
        Assert.True(draft.CanSign);
        Assert.Equal("CT-2026-10", draft.TemplateVersion); // V124: mẫu có điều khoản ký trước trả sau
        Assert.Equal(draft.DraftHash, draft.CurrentHash);
        var again = await investor.PostAsync($"/api/contributions/{contributionId}/contract", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(draft.ContractId, (await again.Content.ReadFromJsonAsync<ContractResponse>())!.ContractId);

        // Bản nháp tải được, đúng mã băm
        var draftPdf = await investor.GetByteArrayAsync($"/api/contracts/{draft.ContractId}/file");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(draftPdf, 0, 4));
        Assert.Equal(draft.DraftHash, Convert.ToHexStringLower(SHA256.HashData(draftPdf)));

        // Nhân viên hộ nuôi xem được nhưng không ký thay
        var staff = await OperatorMemberAsync("Staff");
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/contracts/{draft.ContractId}")).StatusCode);
        var staffSign = await staff.PostAsync($"/api/contracts/{draft.ContractId}/sign", null);
        Assert.Equal(HttpStatusCode.Forbidden, staffSign.StatusCode);
        Assert.Equal("contract.owner_only", await ErrorCode(staffSign));

        // Chủ hộ nuôi thấy hợp đồng chờ ký và ký trước
        var owner = await OperatorMemberAsync("Owner");
        var pending = (await owner.GetFromJsonAsync<List<ContractSummary>>("/api/operator/contracts"))!;
        Assert.Contains(pending, c => c.ContractId == draft.ContractId && c.Status == ContractStatuses.Draft && c.NextSigner == null);
        Assert.True((await owner.GetFromJsonAsync<ContractResponse>($"/api/contracts/{draft.ContractId}"))!.CanSign);
        var operatorSigned = (await (await owner.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.OperatorSigned, operatorSigned.Status);
        Assert.Equal(ContractStatuses.Investor, operatorSigned.NextSigner);
        Assert.False(operatorSigned.CanSign);
        Assert.NotEqual(draft.DraftHash, operatorSigned.CurrentHash);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).StatusCode);

        // Nhà đầu tư ký trên đúng file người nuôi đã ký → FullySigned + final_hash
        Assert.True((await investor.GetFromJsonAsync<ContractResponse>($"/api/contracts/{draft.ContractId}"))!.CanSign);
        var signed = await investor.PostAsync($"/api/contracts/{draft.ContractId}/sign", null);
        Assert.Equal(HttpStatusCode.OK, signed.StatusCode);
        var final = (await signed.Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.FullySigned, final.Status);
        Assert.NotNull(final.FinalHash);
        Assert.NotNull(final.FullySignedAt);
        Assert.Equal(final.FinalHash, final.CurrentHash);
        Assert.Equal([ContractStatuses.Operator, ContractStatuses.Investor], final.Signatures.Select(s => s.Role));
        Assert.Equal(operatorSigned.CurrentHash, final.Signatures[0].SignedHash);
        var finalPdf = await investor.GetByteArrayAsync($"/api/contracts/{draft.ContractId}/file");
        Assert.Equal(final.FinalHash, Convert.ToHexStringLower(SHA256.HashData(finalPdf)));
        // Chữ ký sau nối vào sau, phần người nuôi đã ký giữ nguyên byte
        Assert.Equal(draftPdf, finalPdf[..draftPdf.Length]);

        await using var db = fixture.OpenDb();
        var actions = await db.AuditLogs.Where(a => a.EntityType == "investment_contract" && a.EntityId == draft.ContractId)
            .OrderBy(a => a.AuditId).Select(a => a.ActionType).ToListAsync();
        Assert.Equal(["create", "sign", "sign"], actions);
        var row = await db.InvestmentContracts.SingleAsync(c => c.ContractRecordId == draft.ContractId);
        Assert.Equal(ContractFileStore.UriFor(row.ContractNo, final.FinalHash!), row.FinalFileUri);

        // Người ngoài không thấy hợp đồng
        var (stranger, _) = await InvestorAsync("Người lạ");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/contracts/{draft.ContractId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/contracts/{draft.ContractId}/file")).StatusCode);
    }

    [Fact]
    public async Task Investor_may_sign_first_then_the_farm_owner_completes_on_the_same_file()
    {
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync("Trần Thị Ký Trước");
        var contributionId = await ReserveAsync(investor, code);
        await using (var db = fixture.OpenDb())
        {
            // Tiền đã về trước: chữ ký cuối (của người nuôi) xác nhận khoản góp (BR-072)
            var batchId = await db.Contributions.Where(c => c.ContributionId == contributionId).Select(c => c.BatchId).SingleAsync();
            var accountId = await db.BatchAccounts.Where(a => a.BatchId == batchId).Select(a => a.BatchRecordId).SingleAsync();
            db.PaymentRequests.Add(new PaymentRequest
            {
                ReferenceCode = "GV" + Guid.NewGuid().ToString("N")[..11].ToUpperInvariant(), BatchAccountId = accountId,
                Purpose = "Contribution", Amount = 2_000_000, ContributionId = contributionId,
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), Status = "Paid", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var draft = (await (await investor.PostAsync($"/api/contributions/{contributionId}/contract", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        var draftPdf = await investor.GetByteArrayAsync($"/api/contracts/{draft.ContractId}/file");

        // Nhà đầu tư ký trước → InvestorSigned, chờ người nuôi; bấm lại → 409
        var first = await investor.PostAsync($"/api/contracts/{draft.ContractId}/sign", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var investorSigned = (await first.Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.InvestorSigned, investorSigned.Status);
        Assert.Equal(ContractStatuses.Operator, investorSigned.NextSigner);
        Assert.False(investorSigned.CanSign);
        Assert.NotEqual(draft.DraftHash, investorSigned.CurrentHash);
        var twice = await investor.PostAsync($"/api/contracts/{draft.ContractId}/sign", null);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal("contract.already_signed", await ErrorCode(twice));
        Assert.Equal("Reserved", (await investor.GetFromJsonAsync<List<ContractSummary>>("/api/me/contracts"))!
            .Single(c => c.ContractId == draft.ContractId).ContributionStatus);

        // Người nuôi thấy hợp đồng nhà đầu tư đã ký ở đầu danh sách, chờ mình ký
        var owner = await OperatorMemberAsync("Owner");
        var list = (await owner.GetFromJsonAsync<List<ContractSummary>>("/api/operator/contracts"))!;
        var row = list.Single(c => c.ContractId == draft.ContractId);
        Assert.Equal(ContractStatuses.InvestorSigned, row.Status);
        Assert.Equal(ContractStatuses.Operator, row.NextSigner);
        Assert.Equal(ContractStatuses.InvestorSigned, list[0].Status);
        Assert.True((await owner.GetFromJsonAsync<ContractResponse>($"/api/contracts/{draft.ContractId}"))!.CanSign);

        // Người nuôi ký nối vào đúng file nhà đầu tư đã ký → FullySigned, khoản góp đã trả được xác nhận
        var last = await owner.PostAsync($"/api/contracts/{draft.ContractId}/sign", null);
        Assert.Equal(HttpStatusCode.OK, last.StatusCode);
        var final = (await last.Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.FullySigned, final.Status);
        Assert.Null(final.NextSigner);
        Assert.False(final.CanSign);
        Assert.Equal(final.FinalHash, final.CurrentHash);
        Assert.Equal(investorSigned.CurrentHash, final.Signatures.Single(s => s.Role == ContractStatuses.Investor).SignedHash);
        Assert.Equal(final.FinalHash, final.Signatures.Single(s => s.Role == ContractStatuses.Operator).SignedHash);
        var finalPdf = await owner.GetByteArrayAsync($"/api/contracts/{draft.ContractId}/file");
        Assert.Equal(final.FinalHash, Convert.ToHexStringLower(SHA256.HashData(finalPdf)));
        Assert.Equal(draftPdf, finalPdf[..draftPdf.Length]);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).StatusCode);

        await using var check = fixture.OpenDb();
        Assert.Equal("Confirmed", (await check.Contributions.SingleAsync(c => c.ContributionId == contributionId)).Status);
        var actions = await check.AuditLogs.Where(a => a.EntityType == "investment_contract" && a.EntityId == draft.ContractId)
            .OrderBy(a => a.AuditId).Select(a => a.ActionType).ToListAsync();
        Assert.Equal(["create", "sign", "sign"], actions);
    }

    [Fact]
    public async Task Paid_contribution_is_confirmed_only_when_the_last_signature_lands()
    {
        // BR-072: đủ tiền và đủ chữ ký mới xác nhận; tiền về trước thì chữ ký cuối xác nhận
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync();
        var contributionId = await ReserveAsync(investor, code);
        await using (var db = fixture.OpenDb())
        {
            var batchId = await db.Contributions.Where(c => c.ContributionId == contributionId).Select(c => c.BatchId).SingleAsync();
            var accountId = await db.BatchAccounts.Where(a => a.BatchId == batchId).Select(a => a.BatchRecordId).SingleAsync();
            db.PaymentRequests.Add(new PaymentRequest
            {
                ReferenceCode = "GV" + Guid.NewGuid().ToString("N")[..11].ToUpperInvariant(), BatchAccountId = accountId,
                Purpose = "Contribution", Amount = 2_000_000, ContributionId = contributionId,
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), Status = "Paid", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var draft = (await (await investor.PostAsync($"/api/contributions/{contributionId}/contract", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        var owner = await OperatorMemberAsync("Owner");
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).StatusCode);
        await using (var db = fixture.OpenDb())
            Assert.Equal("Reserved", (await db.Contributions.SingleAsync(c => c.ContributionId == contributionId)).Status);

        Assert.Equal(HttpStatusCode.OK, (await investor.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).StatusCode);

        await using var check = fixture.OpenDb();
        var row = await check.Contributions.SingleAsync(c => c.ContributionId == contributionId);
        Assert.Equal("Confirmed", row.Status);
        Assert.NotNull(row.ConfirmedAt);
        Assert.True(await check.AuditLogs.AnyAsync(a => a.EntityType == "contribution" && a.EntityId == contributionId && a.ActionType == "confirm"));
    }

    [Fact]
    public async Task Fully_signed_but_unpaid_contribution_stays_reserved()
    {
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync();
        var contributionId = await ReserveAsync(investor, code);
        var draft = (await (await investor.PostAsync($"/api/contributions/{contributionId}/contract", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        var owner = await OperatorMemberAsync("Owner");
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await investor.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).StatusCode);
        await using var check = fixture.OpenDb();
        Assert.Equal("Reserved", (await check.Contributions.SingleAsync(c => c.ContributionId == contributionId)).Status);
    }

    [Fact]
    public async Task Expired_reservation_voids_its_unsigned_contract()
    {
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync();
        var contributionId = await ReserveAsync(investor, code);
        var contract = (await (await investor.PostAsync($"/api/contributions/{contributionId}/contract", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        await using (var db = fixture.OpenDb())
            await db.Contributions.Where(c => c.ContributionId == contributionId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<FundingCloseService>().ExpireReservationsAsync(CancellationToken.None);

        var owner = await OperatorMemberAsync("Owner");
        var sign = await owner.PostAsync($"/api/contracts/{contract.ContractId}/sign", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sign.StatusCode);
        Assert.Equal("contract.void", await ErrorCode(sign));
        await using var check = fixture.OpenDb();
        Assert.Equal(ContractStatuses.Void, (await check.InvestmentContracts.SingleAsync(c => c.ContractRecordId == contract.ContractId)).Status);
    }

    [Fact]
    public async Task Investor_identity_and_address_are_printed_and_masked()
    {
        var code = await FundingBatchAsync();
        var (investor, userId) = await InvestorAsync("Lê Thị Địa Chỉ");
        var contributionId = await ReserveAsync(investor, code);

        async Task<Dictionary<string, string>> ValuesAsync()
        {
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
            var contribution = await db.Contributions.AsNoTracking().Include(c => c.Batch).ThenInclude(b => b.Operator)
                .Include(c => c.Investor).ThenInclude(i => i.User).SingleAsync(c => c.ContributionId == contributionId);
            return await scope.ServiceProvider.GetRequiredService<ContractService>()
                .PlaceholdersAsync(contribution.Batch, contribution, "HD-TEST", DateTimeOffset.UtcNow, CancellationToken.None);
        }

        Assert.Equal("Bên B chưa khai địa chỉ trên CrabShare", (await ValuesAsync())["investor.address"]);

        (await investor.PostAsJsonAsync("/api/me/sites", new
        {
            siteType = "DeliveryAddress", name = "Nhà", addressLine = "12 Lê Lợi | phường Sài Gòn", province = "TP.HCM",
            latitude = 10.77m, longitude = 106.70m, contactName = "Lê Thị Địa Chỉ", contactPhone = "0900000001", isDefault = true, deliveryPinConfirmed = true,
        })).EnsureSuccessStatusCode();
        await using (var db = fixture.OpenDb())
        {
            var partyId = await db.AppUsers.Where(u => u.UserId == userId).Select(u => u.PartyId).SingleAsync();
            await db.Parties.Where(p => p.PartyId == partyId).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.RegistrationNo, "079000001234").SetProperty(p => p.Phone, "0900000009"));
        }

        var values = await ValuesAsync();
        Assert.Equal("12 Lê Lợi / phường Sài Gòn, TP.HCM", values["investor.address"]);
        Assert.Equal("0900000009", values["investor.phone"]);
        Assert.StartsWith("CCCD/MST ••••1234, đã xác minh danh tính (eKYC) ngày", values["investor.id_or_tax_code"]);
        Assert.DoesNotContain("079000001234", string.Join(' ', values.Values));

        // Đã xác minh bằng số CCCD thì hợp đồng in đúng số đó, không in số tự khai trong hồ sơ.
        await using (var db = fixture.OpenDb())
            await db.Investors.Where(i => i.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(i => i.IdNumberLast4, "5678"));
        Assert.StartsWith("CCCD/MST ••••5678, đã xác minh danh tính (eKYC) ngày", (await ValuesAsync())["investor.id_or_tax_code"]);
    }

    [Fact]
    public async Task Annex_three_is_shown_after_capital_closes_with_share_and_odd_refund()
    {
        var code = await FundingBatchAsync();
        var (investor, investorId) = await InvestorAsync("Phạm Văn Chốt Vốn");
        var contributionId = await ReserveAsync(investor, code);
        var draft = (await (await investor.PostAsync($"/api/contributions/{contributionId}/contract", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        await investor.PostAsync($"/api/contracts/{draft.ContractId}/sign", null);
        var owner = await OperatorMemberAsync("Owner");
        var signed = (await (await owner.PostAsync($"/api/contracts/{draft.ContractId}/sign", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.FullySigned, signed.Status);
        Assert.Null(signed.CapitalConfirmation); // chưa đóng gọi vốn

        var (_, otherId) = await InvestorAsync("Người góp còn lại");
        var closedAt = DateTimeOffset.UtcNow;
        await using (var db = fixture.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
            // 2.000.000 + 6.000.000 = 8.000.000; 130.000 đ/con → 61 con = 7.930.000; lẻ 70.000, Bên B nhận 17.500
            await db.Contributions.Where(c => c.ContributionId == contributionId).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, "Confirmed").SetProperty(c => c.ConfirmedAt, closedAt.AddMinutes(-5)));
            db.Contributions.Add(new Contribution
            {
                BatchId = batch.BatchId, InvestorId = otherId, Amount = 6_000_000, Status = "Confirmed", ReservedAt = closedAt.AddHours(-1),
                ExpiresAt = closedAt.AddMinutes(-30), ConfirmedAt = closedAt.AddMinutes(-10), CreatedAt = closedAt, UpdatedAt = closedAt,
            });
            db.CapitalShares.AddRange(
                new CapitalShare { BatchId = batch.BatchId, InvestorId = investorId, ConfirmedAmount = 1_982_500, SnapshottedAt = closedAt, CreatedAt = closedAt },
                new CapitalShare { BatchId = batch.BatchId, InvestorId = otherId, ConfirmedAmount = 5_947_500, SnapshottedAt = closedAt, CreatedAt = closedAt });
            batch.CapitalClosedAt = closedAt;
            batch.TotalConfirmedCapital = 7_930_000;
            batch.FundedQuantity = 61;
            await db.SaveChangesAsync();
        }

        foreach (var client in new[] { investor, owner })
        {
            var annex = (await client.GetFromJsonAsync<ContractResponse>($"/api/contracts/{draft.ContractId}"))!.CapitalConfirmation;
            Assert.NotNull(annex);
            Assert.Equal(8_000_000, annex!.ConfirmedCapital);
            Assert.Equal(2_000_000, annex.Amount);
            Assert.Equal(25m, annex.SharePct);
            Assert.Equal(61, annex.FundedQuantity);
            Assert.Equal(17_500, annex.OddRefund);
        }
    }

    private async Task<HttpClient> AdminAsync()
    {
        var email = await RegisterAsync("Customer", "Quản trị TH-09");
        await using (var db = fixture.OpenDb())
        {
            var userId = await db.AppUsers.Where(u => u.Email == email).Select(u => u.UserId).SingleAsync();
            db.AppUserRoles.Add(new AppUserRole { UserId = userId, RoleCode = Roles.PlatformAdmin, GrantedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        return (await LoginAsync(email)).Client;
    }

    private static MultipartFormDataContent Scan(byte[] bytes, string contentType = "application/pdf", bool confirmed = true)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", "ban-scan.pdf" }, { new StringContent(confirmed ? "true" : "false"), "confirmedBothSigned" } };
    }

    /// <summary>TH-09: tải bản ký tay đã scan → FullySigned (OfflineUpload), có audit; NĐT chỉ thấy hợp đồng của mình.</summary>
    [Fact]
    public async Task Admin_uploads_offline_signed_scan_and_investor_sees_only_own_contracts()
    {
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync();
        var contributionId = await ReserveAsync(investor, code);
        var contract = (await (await investor.PostAsync($"/api/contributions/{contributionId}/contract", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        var admin = await AdminAsync();
        var scan = "%PDF-1.4\n% ban scan hop dong ky tay\n%%EOF\n"u8.ToArray();

        // Chưa xác nhận đối chiếu chữ ký, sai loại file, người không phải admin → từ chối
        var unconfirmed = await admin.PostAsync($"/api/contracts/{contract.ContractId}/offline-upload", Scan(scan, confirmed: false));
        Assert.Equal("contract.confirm_signatures", await ErrorCode(unconfirmed));
        var notPdf = await admin.PostAsync($"/api/contracts/{contract.ContractId}/offline-upload", Scan("hello"u8.ToArray(), "image/png"));
        Assert.Equal("contract.file_type", await ErrorCode(notPdf));
        Assert.Equal(HttpStatusCode.Forbidden, (await investor.PostAsync($"/api/contracts/{contract.ContractId}/offline-upload", Scan(scan))).StatusCode);

        var uploaded = await admin.PostAsync($"/api/contracts/{contract.ContractId}/offline-upload", Scan(scan));
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var final = (await uploaded.Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.FullySigned, final.Status);
        Assert.Equal(ContractStatuses.OfflineUpload, final.SigningMethod);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(scan)), final.FinalHash);
        Assert.Null(final.NextSigner);
        Assert.Equal(scan, await investor.GetByteArrayAsync($"/api/contracts/{contract.ContractId}/file"));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/contracts/{contract.ContractId}/offline-upload", Scan(scan))).StatusCode);
        await using (var db = fixture.OpenDb())
            Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "investment_contract" && a.EntityId == contract.ContractId && a.ActionType == "offline_upload"));

        // Kho hợp đồng: admin xem theo lô; nhà đầu tư chỉ thấy hợp đồng của chính mình
        var (other, _) = await InvestorAsync("Nhà đầu tư khác");
        var otherContribution = await ReserveAsync(other, code, 1_000_000);
        (await other.PostAsync($"/api/contributions/{otherContribution}/contract", null)).EnsureSuccessStatusCode();
        var vault = (await admin.GetFromJsonAsync<PagedResult<ContractSummary>>($"/api/admin/batches/{code}/contracts"))!;
        Assert.Equal(2, vault.Total);
        var mine = (await investor.GetFromJsonAsync<List<ContractSummary>>("/api/me/contracts"))!;
        Assert.Equal([contract.ContractId], mine.Select(c => c.ContractId));
        var theirs = (await other.GetFromJsonAsync<List<ContractSummary>>("/api/me/contracts"))!;
        Assert.DoesNotContain(theirs, c => c.ContractId == contract.ContractId);
        Assert.Equal(HttpStatusCode.Forbidden, (await investor.GetAsync($"/api/admin/batches/{code}/contracts")).StatusCode);
    }

    /// <summary>
    /// Ký tay (Điều 24.3): nhà đầu tư tải bản quét → chờ Admin đối chiếu (chưa đủ chữ ký, không ký số được) → rút lại hoặc Admin duyệt.
    /// Đã trả tiền mà chưa đủ chữ ký thì xin mã chuyển khoản lại nhận đúng mã đã trả, không phải trả lần hai; duyệt xong khoản góp được xác nhận.
    /// </summary>
    [Fact]
    public async Task Investor_hand_signed_scan_waits_for_admin_and_a_paid_contribution_never_gets_a_second_payment_code()
    {
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync();
        var contributionId = await ReserveAsync(investor, code);
        string paidReference;
        await using (var db = fixture.OpenDb())
        {
            var batchId = await db.Contributions.Where(c => c.ContributionId == contributionId).Select(c => c.BatchId).SingleAsync();
            var accountId = await db.BatchAccounts.Where(a => a.BatchId == batchId).Select(a => a.BatchRecordId).SingleAsync();
            paidReference = "GV" + Guid.NewGuid().ToString("N")[..11].ToUpperInvariant();
            db.PaymentRequests.Add(new PaymentRequest
            {
                ReferenceCode = paidReference, BatchAccountId = accountId,
                Purpose = "Contribution", Amount = 2_000_000, ContributionId = contributionId,
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), Status = "Paid", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // Đã trả: xin mã lại nhận đúng yêu cầu đã trả (200), danh sách khoản góp báo đã nhận tiền
        var again = await investor.PostAsync($"/api/contributions/{contributionId}/payment-requests", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var payment = await again.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(paidReference, payment.GetProperty("referenceCode").GetString());
        Assert.Equal("Paid", payment.GetProperty("status").GetString());
        var mine = (await investor.GetFromJsonAsync<List<ContributionResponse>>("/api/me/contributions"))!;
        Assert.True(mine.Single(c => c.ContributionId == contributionId).Paid);
        Assert.True((await investor.GetFromJsonAsync<FundingBatchResponse>($"/api/funding/batches/{code}"))!.MyActiveReservation!.Paid);

        var contract = (await (await investor.PostAsync($"/api/contributions/{contributionId}/contract", null)).Content.ReadFromJsonAsync<ContractResponse>())!;
        var owner = await OperatorMemberAsync("Owner");
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync($"/api/contracts/{contract.ContractId}/sign", null)).StatusCode);
        var scan = "%PDF-1.4\n% ban quet hop dong ky tay hai ben\n%%EOF\n"u8.ToArray();

        // Người ngoài và file không phải PDF bị từ chối
        var (stranger, _) = await InvestorAsync("Người lạ");
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsync($"/api/contracts/{contract.ContractId}/scan", Scan(scan))).StatusCode);
        Assert.Equal("contract.file_type", await ErrorCode(await investor.PostAsync($"/api/contracts/{contract.ContractId}/scan", Scan("hello"u8.ToArray(), "image/png"))));

        // Nhà đầu tư tải bản quét: chờ Admin, chưa đủ chữ ký, không ký số được nữa
        var submitted = await investor.PostAsync($"/api/contracts/{contract.ContractId}/scan", Scan(scan));
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var pending = (await submitted.Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.OperatorSigned, pending.Status);
        Assert.Equal(ContractStatuses.OfflineUpload, pending.SigningMethod);
        Assert.Null(pending.NextSigner);
        Assert.False(pending.CanSign);
        Assert.Equal(scan, await investor.GetByteArrayAsync($"/api/contracts/{contract.ContractId}/file"));
        Assert.Equal("contract.not_digital", await ErrorCode(await investor.PostAsync($"/api/contracts/{contract.ContractId}/sign", null)));
        Assert.Null((await investor.GetFromJsonAsync<List<ContractSummary>>("/api/me/contracts"))!.Single().NextSigner);

        // Rút lại: quay về ký số trên bản người nuôi đã ký
        var withdrawn = (await (await investor.DeleteAsync($"/api/contracts/{contract.ContractId}/scan")).Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.DigitalSignature, withdrawn.SigningMethod);
        Assert.Equal(ContractStatuses.Investor, withdrawn.NextSigner);
        Assert.True(withdrawn.CanSign);
        Assert.Null(withdrawn.FinalHash);

        // Tải lại rồi Admin duyệt: cần xác nhận đối chiếu, chỉ Admin duyệt được
        (await investor.PostAsync($"/api/contracts/{contract.ContractId}/scan", Scan(scan))).EnsureSuccessStatusCode();
        var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await investor.PostAsJsonAsync($"/api/contracts/{contract.ContractId}/scan/approve", new { confirmedBothSigned = true })).StatusCode);
        Assert.Equal("contract.confirm_signatures",
            await ErrorCode(await admin.PostAsJsonAsync($"/api/contracts/{contract.ContractId}/scan/approve", new { confirmedBothSigned = false })));
        var approved = await admin.PostAsJsonAsync($"/api/contracts/{contract.ContractId}/scan/approve", new { confirmedBothSigned = true });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var final = (await approved.Content.ReadFromJsonAsync<ContractResponse>())!;
        Assert.Equal(ContractStatuses.FullySigned, final.Status);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(scan)), final.FinalHash);
        Assert.Equal("contract.no_scan", await ErrorCode(await investor.DeleteAsync($"/api/contracts/{contract.ContractId}/scan")));

        await using var check = fixture.OpenDb();
        Assert.Equal("Confirmed", (await check.Contributions.SingleAsync(c => c.ContributionId == contributionId)).Status);
        var actions = await check.AuditLogs.Where(a => a.EntityType == "investment_contract" && a.EntityId == contract.ContractId)
            .Select(a => a.ActionType).ToListAsync();
        Assert.Contains("scan_submit", actions);
        Assert.Contains("scan_withdraw", actions);
        Assert.Contains("scan_approve", actions);
    }

    [Fact]
    public async Task Only_the_contribution_owner_can_create_its_contract()
    {
        var code = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync();
        var contributionId = await ReserveAsync(investor, code);
        var (other, _) = await InvestorAsync("Người khác");
        var response = await other.PostAsync($"/api/contributions/{contributionId}/contract", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("contribution.not_owner", await ErrorCode(response));
    }

    private const string SequentialSigning = "Bên B ký trước, sau đó mới nhận được mã thanh toán. "
        + "Bên B không trả đủ tiền trong thời gian giữ chỗ thì lượt giữ chỗ kết thúc và Hợp đồng chấm dứt. "
        + "Khi tiền đã về, Bên A ký trong 24 giờ và không muộn hơn hạn gọi vốn. "
        + "Quá 24 giờ mà Hợp đồng chưa đủ chữ ký của hai Bên, kể cả khi bản ký tay chưa được đối chiếu xong, Bên B có quyền rút lại khoản góp, "
        + "được hoàn đủ 100% và Hợp đồng chấm dứt. "
        + "Nếu Bên B chưa ký số mà hai Bên ký tay theo khoản 3 Điều 24 trước khi trả tiền thì Bên B nhận được mã thanh toán sau khi quản trị viên đối chiếu xong bản ký tay.";
    private const string ParallelSigning = "Việc ký và chuyển tiền làm song song, không phụ thuộc thứ tự.";

    /// <summary>Bốn chỗ điền của CT-2026-10 với Lô ký trước trả sau.</summary>
    private static void AssertSignFirstTerms(IReadOnlyDictionary<string, string> values, string min, string max)
    {
        Assert.Equal(SequentialSigning, values["batch.signing_order"]);
        Assert.Equal("Bên B ký trước, Bên A ký sau khi khoản góp đã được trả đủ", values["batch.signing_sequence"]);
        Assert.Equal(min, values["batch.min_contribution"]);
        Assert.Equal(max, values["batch.max_contribution"]);
        Assert.Equal("Khi phần vốn còn thiếu nhỏ hơn mức tối thiểu, người góp nhận đúng phần còn thiếu", values["batch.remainder_rule"]);
    }

    private static void AssertParallelTerms(IReadOnlyDictionary<string, string> values)
    {
        Assert.Equal(ParallelSigning, values["batch.signing_order"]);
        Assert.Equal("Bên nào ký trước cũng hợp lệ", values["batch.signing_sequence"]);
        Assert.Equal("không áp dụng", values["batch.max_contribution"]);
        Assert.Equal("Một khoản góp phải lấy hết phần vốn Lô còn nhận, hoặc để lại phần còn lại không nhỏ hơn mức góp tối thiểu", values["batch.remainder_rule"]);
    }

    /// <summary>Khoản 1 Điều 4 và khoản 1 Điều 24 như người đọc hợp đồng thấy.</summary>
    private static void AssertClauses(ContractPreviewContentResponse preview, string order, string sequence)
    {
        var text = ContractTemplateDocuments.Fill(preview.TemplateMarkdown, preview.Values);
        Assert.Contains("1. Khoản góp của Bên B được xác nhận khi đã nhận đủ tiền và Hợp đồng đã đủ chữ ký của hai Bên. " + order, text);
        Assert.Contains($"(file PDF); {sequence} và Bên ký sau ký nối tiếp", text);
    }

    /// <summary>Mọi chỗ điền của mẫu đều có giá trị, điền xong không còn <c>{{</c>.</summary>
    private static void AssertFilled(ContractPreviewContentResponse preview)
    {
        Assert.All(Regex.Matches(preview.TemplateMarkdown, @"\{\{([^}]+)\}\}"), m => Assert.Contains(m.Groups[1].Value.Trim(), preview.Values.Keys));
        Assert.DoesNotContain("{{", ContractTemplateDocuments.Fill(preview.TemplateMarkdown, preview.Values));
    }

    private static async Task<ContractPreviewContentResponse> PreviewAsync(HttpClient client, string code)
    {
        var preview = (await client.GetFromJsonAsync<ContractPreviewContentResponse>($"/api/batches/{code}/contract-preview/content"))!;
        Assert.Equal("CT-2026-10", preview.TemplateVersion);
        AssertFilled(preview);
        return preview;
    }

    /// <summary>Nhà đầu tư mở hợp đồng mẫu của Lô đang gọi vốn: Lô mới in điều khoản ký trước trả sau, Lô cũ giữ câu cũ.</summary>
    [Fact]
    public async Task Ct2026_08_sample_contract_states_the_terms_of_the_batch_kind()
    {
        var newCode = await FundingBatchAsync();
        await using (var db = fixture.OpenDb())
            await db.Batches.Where(b => b.BatchCode == newCode).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.FundingPolicyVersion, FundingPolicy.Version)
                .SetProperty(b => b.TargetCapital, 20_000_000m).SetProperty(b => b.MaxCapital, 20_000_000m)
                .SetProperty(b => b.MinViableCapital, 16_000_000m)
                .SetProperty(b => b.MinContribution, 2_000_000m).SetProperty(b => b.MaxInvestorContribution, 8_000_000m));
        var oldCode = await FundingBatchAsync();
        var (investor, _) = await InvestorAsync("Nhà đầu tư đọc mẫu 08");

        var newPreview = await PreviewAsync(investor, newCode);
        AssertSignFirstTerms(newPreview.Values, "2.000.000", "8.000.000 đ");
        AssertClauses(newPreview, SequentialSigning, "Bên B ký trước, Bên A ký sau khi khoản góp đã được trả đủ");
        var oldPreview = await PreviewAsync(investor, oldCode);
        AssertParallelTerms(oldPreview.Values);
        AssertClauses(oldPreview, ParallelSigning, "Bên nào ký trước cũng hợp lệ");
    }

    /// <summary>Lô chưa duyệt sẽ thành Lô mới khi duyệt: bản nháp in trước đúng mức góp mà lúc duyệt sẽ tính.</summary>
    [Theory]
    [InlineData("Draft")]
    [InlineData("PendingApproval")]
    public async Task Ct2026_08_draft_prints_the_limits_approval_would_compute(string status)
    {
        var code = await DraftBatchAsync();
        var admin = await AdminAsync();
        await using (var db = fixture.OpenDb())
            await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, status).SetProperty(b => b.MinViableCapital, 16_000_000m));

        // Chưa có kế hoạch chi phí thì chưa tính được mức góp: để chấm, không lỗi.
        AssertSignFirstTerms((await PreviewAsync(admin, code)).Values, "…………", "………… đ");

        await AddCostPlanAsync(code, 20_000);
        long min, max;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var parameters = scope.ServiceProvider.GetRequiredService<PlatformParameters>();
            (min, max) = FundingPolicy.Limits(20_000_000, 16_000_000,
                await parameters.GetVndAsync(ParamKeys.MinContributionVnd),
                await parameters.GetIntAsync(ParamKeys.MaxInvestorsPerBatch),
                await parameters.GetAsync(ParamKeys.MaxInvestorPct));
        }
        Assert.Equal(8_000_000, max);
        AssertSignFirstTerms((await PreviewAsync(admin, code)).Values, Money(min), Money(max) + " đ");

        // Vốn mục tiêu nhỏ tới mức không chia được cho nhiều người (Admin sẽ không duyệt được): vẫn xem được bản nháp.
        await using (var db = fixture.OpenDb())
            await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(b => b.MinViableCapital, 1_000_000m));
        AssertSignFirstTerms((await PreviewAsync(admin, code)).Values, "…………", "………… đ");
    }

    private static string Money(long amount) => amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"));

    private async Task AddCostPlanAsync(string code, decimal unitPrice)
    {
        await using var db = fixture.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var batchId = await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync();
        var cost = new StandardCostVersion { BatchId = batchId, VersionNo = 1, Status = "Draft", CreatedAt = now, UpdatedAt = now };
        cost.StandardCostItems.Add(new StandardCostItem
        {
            Category = "Seed", Description = "Cua giống", Quantity = 1000m, Unit = "con", UnitPrice = unitPrice, TrancheNo = 1, CreatedAt = now,
        });
        db.StandardCostVersions.Add(cost);
        await db.SaveChangesAsync();
    }

    /// <summary>Lô nháp chưa duyệt: chưa có Chi phí chuẩn mỗi con, vốn mục tiêu tạm là 1 đồng, chưa có hạn gọi vốn.</summary>
    private async Task<string> DraftBatchAsync(string mode = "P")
    {
        await using var db = fixture.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var code = $"TD-{Guid.NewGuid():N}"[..20];
        db.Batches.Add(new Batch
        {
            BatchCode = code, BatchMode = mode, OperatorId = fixture.OperatorId, CrabType = "FatteningMudCrab", Title = "Lô nháp xem hợp đồng",
            SeedQuantity = 1000, ExpectedOutputKg = 300, CycleDays = 60, RestockCutoffDays = 15,
            MinViableCapital = 5_000_000, TargetCapital = 1, MaxCapital = 1, MinContribution = 1_000_000,
            OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
            Status = "Draft", CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
        return code;
    }

    /// <summary>BR-077: hợp đồng ghi tỷ lệ đặt trước tối thiểu người nuôi khai cho Lô; Lô cũ chưa khai thì ghi tham số nền tảng (30%).</summary>
    [Fact]
    public async Task Contract_states_the_batch_own_minimum_preorder_ratio()
    {
        var withRatio = await DraftBatchAsync();
        var withoutRatio = await DraftBatchAsync();
        await using (var db = fixture.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == withRatio);
            batch.MinPreorderRatioPct = 22.5m;
            await db.SaveChangesAsync();
        }
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db2 = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ContractService>();
        var own = await service.PlaceholdersAsync(await db2.Batches.Include(b => b.Operator).SingleAsync(b => b.BatchCode == withRatio), null, "HD-THU", DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal("22,5", own["param.min_preorder_pct"]);
        var fallback = await service.PlaceholdersAsync(await db2.Batches.Include(b => b.Operator).SingleAsync(b => b.BatchCode == withoutRatio), null, "HD-THU", DateTimeOffset.UtcNow, CancellationToken.None);
        var platform = await scope.ServiceProvider.GetRequiredService<CrabShare.Api.Common.Parameters.PlatformParameters>()
            .GetAsync(CrabShare.Api.Common.Parameters.ParamKeys.MinPreorderRatioPct);
        Assert.Equal(platform.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")), fallback["param.min_preorder_pct"]);
    }

    /// <summary>Bản nháp hợp đồng của Lô trước khi duyệt: người nuôi của trại và Admin mở được PDF, người ngoài bị chặn, lô không phải P thì không có, không lưu gì.</summary>
    [Fact]
    public async Task Batch_contract_draft_opens_for_its_farm_and_admin_only_and_saves_nothing()
    {
        var code = await DraftBatchAsync();
        var owner = await OperatorMemberAsync("Owner");
        var admin = await AdminAsync();
        int contractsBefore;
        await using (var db = fixture.OpenDb())
            contractsBefore = await db.InvestmentContracts.CountAsync();

        foreach (var client in new[] { owner, admin })
        {
            var response = await client.GetAsync($"/api/batches/{code}/contract-preview");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal($"Ban-nhap-hop-dong-{code}.pdf", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await response.Content.ReadAsByteArrayAsync())[..4]));
        }

        var (investor, _) = await InvestorAsync("Người ngoài trại");
        var outsider = await investor.GetAsync($"/api/batches/{code}/contract-preview");
        Assert.Equal(HttpStatusCode.Forbidden, outsider.StatusCode);
        Assert.Equal("batch.not_owner", await ErrorCode(outsider));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/batches/KHONG-CO-LO/contract-preview")).StatusCode);

        var tradeLot = await admin.GetAsync($"/api/batches/{await DraftBatchAsync("T")}/contract-preview");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tradeLot.StatusCode);
        Assert.Equal("contract.preview_p_only", await ErrorCode(tradeLot));

        await using (var db = fixture.OpenDb())
            Assert.Equal(contractsBefore, await db.InvestmentContracts.CountAsync());
    }

    /// <summary>Nhà đầu tư xem được hợp đồng mẫu của Lô đang gọi vốn trước khi giữ chỗ; Lô chưa mở gọi vốn thì vẫn bị chặn. Không lưu hợp đồng nào.</summary>
    [Fact]
    public async Task Investor_opens_batch_contract_draft_only_while_the_lot_is_funding()
    {
        var code = await DraftBatchAsync();
        var (investor, _) = await InvestorAsync("Nhà đầu tư xem mẫu");
        Assert.Equal(HttpStatusCode.Forbidden, (await investor.GetAsync($"/api/batches/{code}/contract-preview")).StatusCode);

        await using (var db = fixture.OpenDb())
            await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Funding"));

        var pdf = await investor.GetAsync($"/api/batches/{code}/contract-preview");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
        var content = (await investor.GetFromJsonAsync<ContractPreviewContentResponse>($"/api/batches/{code}/contract-preview/content"))!;
        Assert.Equal("BẢN NHÁP", content.ContractNo);
        Assert.Contains("contribution.amount", content.InvestorPendingKeys);

        await using (var db = fixture.OpenDb())
            Assert.Equal(0, await db.InvestmentContracts.CountAsync(c => c.Contribution.Batch.BatchCode == code));
    }

    /// <summary>Nội dung bản xem trước hợp đồng Lô P dạng JSON: trả đúng mẫu và giá trị đã điền, cùng quyền truy cập như bản PDF, không lưu hợp đồng.</summary>
    [Fact]
    public async Task Batch_contract_preview_content_returns_filled_values_and_enforces_access()
    {
        var code = await DraftBatchAsync();
        var owner = await OperatorMemberAsync("Owner");
        var admin = await AdminAsync();
        int contractsBefore;
        await using (var db = fixture.OpenDb())
            contractsBefore = await db.InvestmentContracts.CountAsync();

        foreach (var client in new[] { owner, admin })
        {
            var response = await client.GetAsync($"/api/batches/{code}/contract-preview/content");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var preview = (await response.Content.ReadFromJsonAsync<ContractPreviewContentResponse>())!;
            Assert.Equal(code, preview.BatchCode);
            Assert.Equal("BẢN NHÁP", preview.ContractNo);
            Assert.Equal("CT-2026-10", preview.TemplateVersion);
            Assert.Contains("{{batch.title}}", preview.TemplateMarkdown);
            Assert.Contains("[[chu_ky]]", preview.TemplateMarkdown);
            Assert.Equal("Lô nháp xem hợp đồng", preview.Values["batch.title"]);
            Assert.Equal("1.000", preview.Values["batch.planned_quantity"]);
            Assert.Contains("investor.full_name", preview.InvestorPendingKeys);
            Assert.Contains("contribution.amount", preview.InvestorPendingKeys);
        }

        var (investor, _) = await InvestorAsync("Người ngoài trại nội dung");
        var outsider = await investor.GetAsync($"/api/batches/{code}/contract-preview/content");
        Assert.Equal(HttpStatusCode.Forbidden, outsider.StatusCode);
        Assert.Equal("batch.not_owner", await ErrorCode(outsider));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/batches/KHONG-CO-LO/contract-preview/content")).StatusCode);

        var tradeLot = await admin.GetAsync($"/api/batches/{await DraftBatchAsync("T")}/contract-preview/content");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tradeLot.StatusCode);
        Assert.Equal("contract.preview_p_only", await ErrorCode(tradeLot));

        await using (var db = fixture.OpenDb())
            Assert.Equal(contractsBefore, await db.InvestmentContracts.CountAsync());
    }

    [Fact]
    public async Task Ct2026_04_includes_key_facts_removes_operator_self_investment_and_formats_unscheduled_receipt_lead_days()
    {
        var code = await DraftBatchAsync();
        await using (var db = fixture.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
            b.ExpectedReceiptDate = null;
            b.SourcingLeadDays = 4;
            await db.SaveChangesAsync();
        }

        var owner = await OperatorMemberAsync("Owner");
        var preview = await owner.GetFromJsonAsync<ContractPreviewContentResponse>($"/api/batches/{code}/contract-preview/content");
        Assert.NotNull(preview);
        Assert.Equal("CT-2026-10", preview!.TemplateVersion);
        Assert.Contains("TÓM TẮT ĐIỀU KHOẢN THƯƠNG MẠI CỐT LÕI", preview.TemplateMarkdown);
        Assert.DoesNotContain("Bên A được góp thêm tiền như một nhà đầu tư thông thường", preview.TemplateMarkdown);
        Assert.DoesNotContain("Được góp tiền vào Lô và hưởng quyền như nhà đầu tư", preview.TemplateMarkdown);
        Assert.Contains("{{batch.signing_sequence}}", preview.TemplateMarkdown);
        Assert.Contains("phần lợi nhuận dương thực nhận vượt vốn góp gốc", preview.TemplateMarkdown);
        Assert.Equal("4", preview.Values["batch.sourcing_lead_days"]);
        Assert.Equal("Trong vòng 4 ngày sau hạn gọi vốn", preview.Values["batch.expected_receipt_date"]);
        Assert.Equal("Chưa khai tài khoản nhận tiền trên CrabShare (cần bổ sung trước khi giải ngân)", preview.Values["operator.payout_account"]);
    }

    /// <summary>Phụ lục 1 của Lô trả thẳng nhà cung cấp ghi "áp dụng thay khoản 1 Điều 9" và "áp dụng thay khoản 3 Điều 8" cho mọi mẫu: số khoản phải còn đúng ở từng mẫu.</summary>
    [Theory]
    [InlineData("CT-2026-07")]
    [InlineData("CT-2026-10")]
    public async Task Direct_supplier_payment_rows_name_clauses_that_exist_in_the_template(string version)
    {
        await using var db = fixture.OpenDb();
        var template = await db.ContractTemplates.AsNoTracking().SingleAsync(t => t.VersionCode == version);
        var text = new ContractTemplateDocuments(NullLogger<ContractTemplateDocuments>.Instance).Read(version, template.ContentHash).ReplaceLineEndings("\n");
        string Article(int no) => text[text.IndexOf($"\n## Điều {no}. ", StringComparison.Ordinal)..text.IndexOf($"\n## Điều {no + 1}. ", StringComparison.Ordinal)];
        Assert.Contains("\n1. Chi phí chuẩn được giải ngân từ Tài khoản của Lô vào tài khoản nhận tiền đã xác minh của Bên A", Article(9));
        Assert.Contains("\n3. Phần tiết kiệm so với Chi phí chuẩn thuộc Bên A", Article(8));
    }

    [Fact]
    public async Task Ct2026_10_hash_passes_and_formats_ras_v2_tiers_buyer_fallback_crab_type_and_verified_payout()
    {
        long isolatedOperatorId;
        var batchCode = $"TV-{Guid.NewGuid():N}"[..20];
        var now = DateTimeOffset.UtcNow;
        await using (var db = fixture.OpenDb())
        {
            var ct10 = await db.ContractTemplates.SingleAsync(t => t.VersionCode == "CT-2026-10");
            var ct09 = await db.ContractTemplates.SingleAsync(t => t.VersionCode == "CT-2026-09");
            Assert.Equal("Active", ct10.Status);
            Assert.Equal("Retired", ct09.Status);

            var farm = new Operator
            {
                LegalName = "HTX RAS V2 Test", TaxCode = $"03{Random.Shared.NextInt64(10000000, 99999999)}",
                BusinessRegNo = $"RASV2-{Guid.NewGuid():N}"[..16], FarmAddress = "Năm Căn, Cà Mau",
                ApprovedSlotCapacity = 500, Status = "Approved", SubmittedAt = now, ApprovedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.Operators.Add(farm);
            await db.SaveChangesAsync();
            isolatedOperatorId = farm.OperatorId;

            var batch = new Batch
            {
                BatchCode = batchCode, BatchMode = "P", OperatorId = isolatedOperatorId, CrabType = "YoungFemaleCrab",
                Title = "Lô cua cốm RAS 2 đợt", SeedQuantity = 400, ExpectedOutputKg = 120, CycleDays = 25, RestockCutoffDays = 15,
                MinViableCapital = 40_000_000, TargetCapital = 80_000_000, MaxCapital = 80_000_000, MinContribution = 2_000_000,
                StandardCostPerCrab = 200_000, FloorPricePerKg = 420_000, OfftakeBuyerPartyId = null,
                OperatorSharePct = 10, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
                Status = "Draft", CreatedAt = now, UpdatedAt = now,
            };
            db.Batches.Add(batch);
            await db.SaveChangesAsync();

            db.RemunerationTiers.AddRange(
                new RemunerationTier { BatchId = batch.BatchId, TierNo = 1, SurvivalFromPct = 70m, SurvivalToPct = 85m, RatePct = 6m, CreatedAt = now },
                new RemunerationTier { BatchId = batch.BatchId, TierNo = 2, SurvivalFromPct = 85m, SurvivalToPct = 100m, RatePct = 10m, CreatedAt = now });
            db.PayoutAccounts.Add(new PayoutAccount
            {
                OwnerOperatorId = isolatedOperatorId, BankCode = "ACB", AccountNo = $"99{Random.Shared.NextInt64(10000000, 99999999)}",
                AccountHolderName = "HTX RAS V2 UNMATCHED", NameMatchStatus = "Pending", Status = "Active", CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var templates = scope.ServiceProvider.GetRequiredService<ContractTemplateDocuments>();
        var dbScoped = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ContractService>();

        var activeTemplate = await dbScoped.ContractTemplates.AsNoTracking().SingleAsync(t => t.VersionCode == "CT-2026-10");
        var raw = templates.Read(activeTemplate.VersionCode, activeTemplate.ContentHash);
        Assert.Contains("Mẫu: CT-2026-10", raw);
        Assert.DoesNotContain("batch.sale_days", raw);
        Assert.Contains("{{batch.sale_period}}", raw);
        Assert.Contains("Giá sàn xả lô cuối vụ & Đầu ra", raw);
        Assert.Contains("Khi Vốn đã xác nhận đạt 100% Vốn mục tiêu và tỷ lệ đặt trước đạt mức tại điểm (b), Bên A hoặc quản trị viên có thể mở Lô sớm.", raw);
        Assert.Contains("thù lao công nuôi của Bên A chỉ được tính và chi khi quyết toán theo Điều 11.", raw);
        Assert.Contains("### 3. Chào giá và điều kiện bán sỉ", raw);
        Assert.Contains("hoặc tiền đến khi giữ chỗ đã hết hạn, được hoàn lại sau khi đối soát.", raw);
        Assert.DoesNotContain("mà Lô không còn đủ chỗ nhận", raw);
        Assert.Contains("không khớp được khoản thu nào thì không được tính là vốn góp", raw);
        Assert.Contains("Vốn chỉ được hoàn trước khi quyết toán trong các trường hợp nêu tại Điều này, khi Lô không thể triển khai sau chốt vốn và khi thanh lý sớm theo Điều 12.", raw);
        Assert.Contains("a) Khoản góp không được xác nhận trong các trường hợp nêu tại Điều 4;", raw);
        Assert.DoesNotContain("thả bù", raw);
        Assert.DoesNotContain("dự phòng hao hụt", raw);
        Assert.DoesNotContain("Mốc cuối chỉ được chi khi quyết toán.", raw);

        var loadedBatch = await dbScoped.Batches.AsNoTracking().Include(b => b.Operator).SingleAsync(b => b.BatchCode == batchCode);
        var valuesUnmatched = await service.PlaceholdersAsync(loadedBatch, null, "BẢN NHÁP", now, CancellationToken.None);
        Assert.Equal("Sau thu hoạch", valuesUnmatched["batch.sale_period"]);
        Assert.Equal("cua cốm (cái non)", valuesUnmatched["batch.crab_type"]);
        Assert.Equal("Bán sỉ qua nền tảng (không dưới giá sàn)", valuesUnmatched["batch.committed_buyer"]);
        Assert.Equal("sống từ 70% đến dưới 85%: 6% Pool; sống từ 85% đến 100%: 10% Pool", valuesUnmatched["batch.remuneration_tiers"]);
        Assert.DoesNotContain("đến dưới 100%", valuesUnmatched["batch.remuneration_tiers"]);
        Assert.Equal("Chưa khai tài khoản nhận tiền trên CrabShare (cần bổ sung trước khi giải ngân)", valuesUnmatched["operator.payout_account"]);

        await using (var db = fixture.OpenDb())
        {
            var payout = await db.PayoutAccounts.SingleAsync(a => a.OwnerOperatorId == isolatedOperatorId);
            payout.NameMatchStatus = "Matched";
            payout.AccountHolderName = "HTX RAS V2 TEST";
            await db.SaveChangesAsync();
        }

        var valuesMatched = await service.PlaceholdersAsync(loadedBatch, null, "BẢN NHÁP", now, CancellationToken.None);
        Assert.Contains("ACB, số tài khoản ••••", valuesMatched["operator.payout_account"]);
        Assert.Contains("chủ tài khoản HTX RAS V2 TEST", valuesMatched["operator.payout_account"]);
    }

    [Fact]
    public async Task Create_contract_for_paid_reserved_contribution_with_full_terms_succeeds()
    {
        var code = await FundingBatchAsync();
        await using (var db = fixture.OpenDb())
        {
            var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
            var now = DateTimeOffset.UtcNow;
            var buyer = new Party
            {
                LegalName = "Công ty Bao Tiêu Mẫu", PartyType = "Company", VerificationStatus = "Verified",
                VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.Parties.Add(buyer);
            await db.SaveChangesAsync();

            batch.CrabType = "RoeCrab";
            batch.StandardCostPerCrab = 240_000;
            batch.PlatformFeeRatePct = 2m;
            batch.DeliveryRadiusKm = 100m;
            batch.SaleDays = 14;
            batch.FloorPricePerKg = 400_000m;
            batch.OfftakeBuyerPartyId = buyer.PartyId;
            batch.ExpectedReceiptDate = DateOnly.FromDateTime(now.AddDays(14).DateTime);
            batch.TargetCapital = batch.MaxCapital = 240_000m * batch.SeedQuantity;

            var cost = new StandardCostVersion
            {
                BatchId = batch.BatchId, VersionNo = 1, Status = "Approved", SubmittedAt = now.AddDays(-2),
                ApprovedAt = now.AddDays(-1), LockedAt = now.AddDays(-1), CreatedAt = now.AddDays(-2), UpdatedAt = now,
            };
            cost.StandardCostItems.Add(new StandardCostItem
            {
                Category = "Seed", Description = "Cua gạch giống", Quantity = 250m, Unit = "con", UnitPrice = 56_000m, TrancheNo = 1, CreatedAt = now,
            });
            cost.TranchePlans.Add(new StandardCostTranchePlan
            {
                TrancheNo = 1, MilestoneKind = "Receipt", MilestoneName = "Nhận cua xong", Pct = 50m,
                PlannedDate = DateOnly.FromDateTime(now.AddDays(14).DateTime), UnlockCondition = "Đủ phiếu nhận",
            });
            cost.TranchePlans.Add(new StandardCostTranchePlan
            {
                TrancheNo = 2, MilestoneKind = "Settlement", MilestoneName = "Quyết toán", Pct = 50m,
                UnlockCondition = "Bảng quyết toán được duyệt",
            });
            db.StandardCostVersions.Add(cost);
            db.RemunerationTiers.Add(new RemunerationTier
            {
                BatchId = batch.BatchId, TierNo = 1, SurvivalFromPct = 0m, SurvivalToPct = 100m, RatePct = 10m, CreatedAt = now,
            });
            var spec = await db.ProductSpecifications.OrderBy(s => s.OfferRecordId).FirstAsync();
            db.Offers.Add(new Offer
            {
                BatchId = batch.BatchId, SpecId = spec.OfferRecordId, PricePerKg = 500_000m, ConversionWeightG = 270, OfferedQuantity = 70, CreatedAt = now,
            });
            await db.SaveChangesAsync();
            cost.Status = "Locked";
            await db.SaveChangesAsync();
        }

        var (investor, _) = await InvestorAsync("Nhà đầu tư Lô đủ điều kiện");
        var contributionId = await ReserveAsync(investor, code, 1_700_000);
        await using (var db = fixture.OpenDb())
        {
            var batchId = await db.Contributions.Where(c => c.ContributionId == contributionId).Select(c => c.BatchId).SingleAsync();
            var accountId = await db.BatchAccounts.Where(a => a.BatchId == batchId).Select(a => a.BatchRecordId).SingleAsync();
            db.PaymentRequests.Add(new PaymentRequest
            {
                ReferenceCode = "GV" + Guid.NewGuid().ToString("N")[..11].ToUpperInvariant(), BatchAccountId = accountId,
                Purpose = "Contribution", Amount = 1_700_000, ContributionId = contributionId,
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), Status = "Paid", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var created = await investor.PostAsync($"/api/contributions/{contributionId}/contract", null);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var contract = (await created.Content.ReadFromJsonAsync<ContractResponse>())!;
        var pdf = await investor.GetByteArrayAsync($"/api/contracts/{contract.ContractId}/file");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public async Task Create_contract_succeeds_when_payout_account_ciphertext_cannot_be_unprotected()
    {
        var code = await FundingBatchAsync();
        var (investor, userId) = await InvestorAsync("Nhà đầu tư tài khoản cũ");
        await using (var db = fixture.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            db.PayoutAccounts.Add(new PayoutAccount
            {
                OwnerUserId = userId, BankCode = "VCB", AccountNo = "0123456789", AccountHolderName = "Nhà đầu tư tài khoản cũ",
                Status = "Active", CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.user_record SET account_no = {"dp:v1:invalid-ciphertext"} WHERE record_type = {"PayoutAccount"} AND owner_user_id = {userId}");
        }

        var contributionId = await ReserveAsync(investor, code, 1_700_000);
        var created = await investor.PostAsync($"/api/contributions/{contributionId}/contract", null);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var contract = (await created.Content.ReadFromJsonAsync<ContractResponse>())!;
        var pdf = await investor.GetByteArrayAsync($"/api/contracts/{contract.ContractId}/file");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Contract_font_covers_vietnamese_text()
    {
        foreach (var file in new[] { "jakarta-400.ttf", "jakarta-700.ttf" })
        {
            using var typeface = SKTypeface.FromFile(Path.Combine(AppContext.BaseDirectory, "Reference", "Fonts", file));
            Assert.NotNull(typeface);
            Assert.True(typeface.ContainsGlyphs("Hợp đồng góp vốn — Bên A ký trước, Bên B ký sau. Đ đ ă â ê ô ơ ư ạ ả ấ ầ ẩ ẫ ậ ắ ằ ẳ ẵ ặ ẹ ẻ ẽ ế ề ể ễ ệ ỉ ị ọ ỏ ố ồ ổ ỗ ộ ớ ờ ở ỡ ợ ụ ủ ứ ừ ử ữ ự ỳ ỵ ỷ ỹ •"),
                $"{file} thiếu glyph tiếng Việt");
        }
    }
}
