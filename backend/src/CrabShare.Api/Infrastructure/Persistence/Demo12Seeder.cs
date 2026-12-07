using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

/// <summary>
/// Bộ tài khoản demo "sạch" cho buổi bảo vệ (Seed:Demo12 = true): investor12 chưa góp Lô nào, và operator12 làm chủ một trại riêng
/// (HTX Nuôi cua Cần Giờ) chỉ có đúng một Lô P đang gọi vốn CS-2612-CG01: 40 con, mục tiêu 20 triệu, vốn tối thiểu 10 triệu,
/// tỷ lệ cọc tối thiểu 30%, đã có investor7 góp 8 triệu, hạn gọi vốn 17:00 ba ngày sau ngày seed.
/// Nhìn vào là thấy ngay luồng WF-02: investor12 góp vốn, trả tiền, ký; operator12 nhận thông báo và ký.
/// Mật khẩu giống các tài khoản mẫu khác (<see cref="DevDataSeeder.DemoPassword"/>). Đã có thì bỏ qua, không sửa, không xoá dữ liệu đang có.
/// </summary>
public static class Demo12Seeder
{
    public const string OperatorEmail = "operator12@crabshare.local";
    public const string InvestorEmail = "investor12@crabshare.local";
    public const string BatchCode = "CS-2612-CG01";
    private const string FarmTaxCode = "0312121212";
    private const string FarmName = "HTX Nuôi cua Cần Giờ";
    private const string FarmAddress = "Ấp Thạnh Bình, Thạnh An, Cần Giờ, TP. Hồ Chí Minh";
    private const decimal Latitude = 10.411400m, Longitude = 106.954100m;
    private const int Crabs = 40;
    private const long CostPerCrab = 500_000;
    private const long ExistingContribution = 8_000_000;

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(Demo12Seeder));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var parties = scope.ServiceProvider.GetRequiredService<PartyDirectory>();
        try
        {
            for (var attempt = 0; !await db.Database.CanConnectAsync(ct); attempt++)
            {
                if (attempt >= 36)
                {
                    logger.LogWarning("Không kết nối được CSDL nên chưa thêm operator12, investor12. Khởi động lại để thử lại.");
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

            if (!await db.AppUsers.AnyAsync(u => u.Email == InvestorEmail, ct))
            {
                await db.InTransactionAsync(async () =>
                {
                    await DemoAccountsSeeder.AddAsync(db, parties, null,
                        new DemoAccountsSeeder.Account(InvestorEmail, "Ngô Bảo Ngọc", "0909121212", "Investor"), ct);
                    return true;
                }, ct);
                db.ChangeTracker.Clear();
                logger.LogInformation("Đã thêm {Email}.", InvestorEmail);
            }

            if (await db.Operators.AnyAsync(o => o.TaxCode == FarmTaxCode, ct))
                logger.LogInformation("Trại {Farm} của {Email} đã có, không thêm gì.", FarmName, OperatorEmail);
            else if (await db.InTransactionAsync(() => BuildAsync(db, parties, ct), ct) is { } operatorId)
                logger.LogInformation("Đã thêm {Email}: hộ nuôi {OperatorId} {Farm}, Lô {Batch} đang gọi vốn.", OperatorEmail, operatorId, FarmName, BatchCode);
            else
                logger.LogWarning("Chưa có dữ liệu demo nền (admin, investor7 hoặc investor1, quy cách sản phẩm) nên chưa thêm {Email}.", OperatorEmail);
            logger.LogInformation("Seed:Demo12 xong. Hãy gỡ cấu hình Seed:Demo12.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Thêm operator12, investor12 thất bại. Phần đang thêm dở đã hoàn tác.");
        }
    }

    private static async Task<long?> BuildAsync(AppDbContext db, PartyDirectory parties, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var admin = await db.AppUsers.SingleOrDefaultAsync(u => u.Email == "admin@crabshare.local", ct);
        var investor = await db.AppUsers.Where(u => u.Investor != null && (u.Email == "investor7@crabshare.local" || u.Email == "investor1@crabshare.local"))
            .OrderByDescending(u => u.Email).FirstOrDefaultAsync(ct);
        var specs = await db.ProductSpecifications.AsNoTracking().ToDictionaryAsync(s => s.SpecCode, s => s.OfferRecordId, ct);
        if (admin is null || investor is null || specs.Count == 0) return null;
        var ruleSet = await db.GradeRuleSets.Where(s => s.CrabType == "FatteningMudCrab" && s.Status == "Active").Select(s => (long?)s.GradingRuleId).FirstOrDefaultAsync(ct);

        // 1. Chủ trại operator12, hộ nuôi đã duyệt, một dàn 40 hộp, tài khoản nhận tiền đã khớp tên.
        var registered = now.AddDays(-60);
        var owner = new AppUser { Email = OperatorEmail, FullName = "Lê Văn Mười Hai", Phone = "0913121212", Status = "Active", CreatedAt = registered, UpdatedAt = now };
        owner.PasswordHash = new PasswordHasher<AppUser>().HashPassword(owner, DevDataSeeder.DemoPassword);
        owner.AppUserRoles.Add(new AppUserRole { RoleCode = Roles.OperatorMember, GrantedAt = registered, CreatedAt = registered });
        db.AppUsers.Add(owner);
        await db.SaveChangesAsync(ct);

        var farm = new Operator
        {
            LegalName = FarmName, TaxCode = FarmTaxCode, BusinessRegNo = FarmTaxCode, FarmAddress = FarmAddress,
            FarmLatitude = Latitude, FarmLongitude = Longitude,
            ApprovedSlotCapacity = Crabs, Status = "Approved", SubmittedAt = registered.AddDays(1), ApprovedAt = registered.AddDays(4),
            ApprovedBy = admin.UserId, CreatedAt = registered, UpdatedAt = now,
        };
        farm.OperatorMembers.Add(new OperatorMember { UserId = owner.UserId, MemberRole = "Owner", JoinedAt = registered, CreatedAt = registered });
        for (var i = 0; i < Crabs; i++)
            farm.PhysicalSlots.Add(new PhysicalSlot
            {
                SlotCode = (i + 1).ToString("0000"), RackNo = 1, TierNo = (short)(i / 10 + 1), ColumnNo = (short)(i % 10 + 1),
                Status = "Available", CreatedAt = registered.AddDays(4), UpdatedAt = now,
            });
        var payout = new PayoutAccount
        {
            OwnerOperator = farm, BankCode = "VCB", AccountNo = "0011001212121", AccountHolderName = "HTX NUOI CUA CAN GIO",
            NameMatchStatus = "Matched", Status = "Active", CreatedAt = registered.AddDays(4), UpdatedAt = now,
        };
        db.Operators.Add(farm);
        db.PayoutAccounts.Add(payout);
        await db.SaveChangesAsync(ct);

        // 2. Đối tác của trại: địa điểm trại có toạ độ, rồi đồng bộ như khi Admin duyệt thật.
        var farmParty = await parties.PartyIdOfOperatorAsync(farm.OperatorId, ct);
        var site = new PartySite
        {
            PartyId = farmParty, SiteCode = "TRAI-CG-01", SiteType = "Farm", Name = "Trại cua hộp Cần Giờ", AddressLine = FarmAddress, Province = "TP. Hồ Chí Minh",
            Latitude = Latitude, Longitude = Longitude, ContactName = owner.FullName, IsDefault = true, Status = "Active",
            CreatedAt = registered.AddDays(4), UpdatedAt = now,
        };
        db.PartySites.Add(site);
        await db.SaveChangesAsync(ct);
        await parties.SyncFarmDecisionAsync(farm, "approve", null, ct);
        var party = await db.Parties.SingleAsync(p => p.PartyId == farmParty, ct);
        party.PartyType = "Company";
        await db.SaveChangesAsync(ct);

        // 3. Bên cam kết thu mua: dùng lại đối tác mẫu nếu có.
        const string offtakeName = "Công ty TNHH Hải sản Phương Nam";
        var offtake = await db.Parties.Where(p => p.LegalName == offtakeName).Select(p => (long?)p.PartyId).FirstOrDefaultAsync(ct);
        if (offtake is null)
        {
            var org = new Party
            {
                LegalName = offtakeName, PartyType = "Company", VerificationStatus = "Verified", VerifiedAt = now.AddDays(-90), RegisteredAt = now.AddDays(-95),
                CreatedAt = now.AddDays(-95), UpdatedAt = now,
                Roles = { new PartnerRole { RoleType = PartnerRoleTypes.OfftakeBuyer, Status = "Active", ValidFrom = now.AddDays(-90), CreatedAt = now.AddDays(-90), UpdatedAt = now } },
            };
            db.Parties.Add(org);
            await db.SaveChangesAsync(ct);
            offtake = org.PartyId;
        }

        // 4. Lô P đang gọi vốn: hạn 17:00 giờ Việt Nam, ba ngày sau ngày seed; nhận cua năm ngày sau hạn.
        var vn = TimeSpan.FromHours(7);
        var deadline = new DateTimeOffset(now.ToOffset(vn).Date.AddDays(3).AddHours(17), vn);
        var people = new DemoLifecycleSeeder.People(admin, owner, owner, [investor], [], farm, payout);
        var batch = Br15DemoSeeder.NewBatch(BatchCode, "Cua thịt hộp Cần Giờ — gọi vốn tháng 12 (40 con)", people, farmParty, offtake.Value, ruleSet, now);
        batch.DispatchSiteId = site.PartyRecordId;
        batch.BatchMode = "P";
        batch.Status = "Funding";
        batch.SeedQuantity = Crabs;
        batch.ExpectedOutputKg = decimal.Round(Crabs * 0.42m, 0);
        batch.StandardCostPerCrab = CostPerCrab;
        batch.TargetCapital = batch.MaxCapital = Crabs * CostPerCrab;
        batch.MinViableCapital = Crabs * CostPerCrab / 2;
        batch.MinPreorderRatioPct = 30;
        batch.PlatformFeeRatePct = 2;
        batch.MinContribution = 1_000_000;
        batch.CreatedAt = now.AddDays(-3);
        batch.ApprovedAt = now.AddDays(-1);
        batch.FundingOpenAt = now.AddDays(-1);
        batch.FundingDeadline = deadline.ToUniversalTime();
        batch.ExpectedReceiptDate = DateOnly.FromDateTime(deadline.Date.AddDays(5));
        batch.SurvivalThresholdPct = 85;
        batch.BaseRemunerationPct = 10;
        batch.OperatorSharePct = 10;
        db.Batches.Add(batch);
        await db.SaveChangesAsync(ct);
        await Br15DemoSeeder.CostPlanAsync(db, batch, now, withMilestones: true);
        Br15DemoSeeder.AddOffers(db, batch, specs, now);
        db.RemunerationTiers.AddRange(
            new RemunerationTier { BatchId = batch.BatchId, TierNo = 1, SurvivalFromPct = 0, SurvivalToPct = 85, RatePct = 5, CreatedAt = now },
            new RemunerationTier { BatchId = batch.BatchId, TierNo = 2, SurvivalFromPct = 85, SurvivalToPct = 100, RatePct = 10, CreatedAt = now });
        await parties.AddParticipantAsync(batch.BatchId, farmParty, ParticipantRoles.Executor, ct);
        await db.SaveChangesAsync(ct);

        // 5. Một khoản góp đã xác nhận của investor7 (8 triệu), tiền đi qua yêu cầu thanh toán đã trả và giao dịch ngân hàng đã khớp.
        var reserved = now.AddHours(-20);
        var contribution = new Contribution
        {
            BatchId = batch.BatchId, InvestorId = investor.UserId, Amount = ExistingContribution, Status = "Confirmed", ReservedAt = reserved,
            ExpiresAt = reserved.AddMinutes(30), ConfirmedAt = reserved.AddMinutes(12), CreatedAt = reserved, UpdatedAt = now,
        };
        db.Contributions.Add(contribution);
        await db.SaveChangesAsync(ct);
        var request = new PaymentRequest
        {
            ReferenceCode = $"GV{contribution.ContributionId:D11}", BatchAccountId = batch.BatchAccount!.BatchRecordId, Purpose = "Contribution", Amount = ExistingContribution,
            ContributionId = contribution.ContributionId, ExpiresAt = contribution.ExpiresAt, Status = "Paid", CreatedAt = reserved, UpdatedAt = reserved.AddMinutes(12),
        };
        db.PaymentRequests.Add(request);
        await db.SaveChangesAsync(ct);
        db.ProviderTransactions.Add(new ProviderTransaction
        {
            ProviderTxnId = $"SEED-GV-{contribution.ContributionId}", BatchAccountId = batch.BatchAccount!.BatchRecordId, Direction = "In", Amount = ExistingContribution,
            ReferenceCode = request.ReferenceCode, PaymentRequestId = request.PaymentRecordId, MatchStatus = "Matched",
            OccurredAt = reserved.AddMinutes(12), ReceivedAt = reserved.AddMinutes(12),
        });
        await parties.AddParticipantAsync(batch.BatchId, await parties.PartyIdOfUserAsync(investor.UserId, ct), ParticipantRoles.Investor, ct);
        await db.SaveChangesAsync(ct);
        return farm.OperatorId;
    }
}
