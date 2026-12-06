using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

/// <summary>
/// Thêm các trại mẫu ở Cà Mau và ở miền Bắc (Quảng Ninh, Hải Phòng, Ninh Bình) lên một CSDL đã có dữ liệu demo (Seed:DemoFarms = true, môi trường nào cũng được).
/// Mỗi trại gồm: tài khoản chủ trại, hộ nuôi đã duyệt, đối tác đã xác minh, địa điểm trại có toạ độ, dàn hộp đánh số,
/// tài khoản nhận tiền và một lô P đang nuôi (vốn đã góp đủ, cua đã xếp hộp, nhật ký chăm sóc từng ngày).
/// Trại nào đã có (so theo mã số thuế) thì bỏ qua, nên chạy lại không thêm gì. Mỗi trại một giao dịch: lỗi ở trại nào
/// thì chỉ trại đó hoàn tác. Không sửa, không xoá dữ liệu đang có.
/// Trang chủ chỉ hiện trại trên bản đồ khi máy chủ khai báo PublicFarmProfiles (xem <see cref="PublicProfileSettings"/> và docs/deploy.md).
/// </summary>
public static class DemoFarmsSeeder
{
    /// <summary>Một trại mẫu và lô đang nuôi của trại đó. Mỗi dàn có 40 hộp (4 tầng × 10 cột).</summary>
    public sealed record DemoFarm(
        string LegalName, string PartyType, string TaxCode, string BusinessRegNo, string Address,
        string OwnerEmail, string OwnerName,
        string SiteCode, string PublicName, string Commune, string Province, decimal Latitude, decimal Longitude,
        string BankCode, string AccountNo, string AccountHolder, int Racks,
        string BatchCode, string BatchTitle, int Crabs, long CostPerCrab, int DaysStocked,
        string SupplierName = "Vựa cua Rạch Gốc", string OriginRegion = "Rạch Gốc, Cà Mau", string OfftakeName = "Công ty TNHH Hải sản Phương Nam")
    {
        public int Boxes => Racks * 40;
        public long Capital => CostPerCrab * Crabs;
    }

    /// <summary>Trại mẫu có sẵn từ DevDataSeeder (HTX Nuôi cua Năm Căn): chỉ dùng để khai báo công khai, không tạo lại.</summary>
    public const string SampleFarmTaxCode = "2001234567";
    /// <summary>Chủ trại mẫu có sẵn (tài khoản operator@crabshare.local của DevDataSeeder).</summary>
    public const string SampleFarmOwnerName = "Trần Văn Nuôi";

    public static readonly IReadOnlyList<DemoFarm> Farms =
    [
        new("HTX Thủy sản Đất Mũi", "Company", "2001240101", "2001240101", "Ấp Mũi, Đất Mũi, Cà Mau",
            "trai-datmui@crabshare.local", "Lâm Văn Đước",
            "TRAI-DM-01", "Trại cua hộp Đất Mũi", "Đất Mũi", "Cà Mau", 8.609000m, 104.756000m,
            "VCB", "0011004567901", "HTX THUY SAN DAT MUI", 4,
            "CS-2611-P2", "Cua thịt hộp RAS Đất Mũi — 120 hộp", 120, 430_000, 6),
        new("HTX Nuôi cua Đầm Dơi", "Company", "2001240102", "2001240102", "Ấp Tân Long, Đầm Dơi, Cà Mau",
            "trai-damdoi@crabshare.local", "Huỳnh Thị Sáu",
            "TRAI-DD-01", "Trại cua hộp Đầm Dơi", "Đầm Dơi", "Cà Mau", 8.990500m, 105.195500m,
            "MB", "0011004567902", "HTX NUOI CUA DAM DOI", 3,
            "CS-2611-P3", "Cua thịt hộp RAS Đầm Dơi — 80 hộp", 80, 420_000, 16),
        new("Hộ kinh doanh Trại cua Cái Đôi Vàm", "Household", "096182000103", "HKD-CDV-0214", "Khóm 2, Cái Đôi Vàm, Cà Mau",
            "trai-caidoivam@crabshare.local", "Nguyễn Văn Út",
            "TRAI-CDV-01", "Trại cua hộp Cái Đôi Vàm", "Cái Đôi Vàm", "Cà Mau", 8.857200m, 104.813900m,
            "ACB", "0011004567903", "HO KINH DOANH TRAI CUA CAI DOI VAM", 2,
            "CS-2611-P4", "Cua thịt hộp RAS Cái Đôi Vàm — 60 hộp", 60, 425_000, 22),
        new("Hộ kinh doanh Trại cua Gành Hào", "Household", "095179000104", "HKD-GH-0087", "Ấp 3, Gành Hào, Cà Mau",
            "trai-ganhhao@crabshare.local", "Trần Thị Bé Ba",
            "TRAI-GH-01", "Trại cua hộp Gành Hào", "Gành Hào", "Cà Mau", 9.030000m, 105.415000m,
            "TCB", "0011004567904", "HO KINH DOANH TRAI CUA GANH HAO", 3,
            "CS-2611-P5", "Cua thịt hộp RAS Gành Hào — 100 hộp", 100, 435_000, 3),
        new("HTX Cua biển Cái Nước", "Company", "2001240105", "2001240105", "Ấp Cái Nước, Cái Nước, Cà Mau",
            "trai-cainuoc@crabshare.local", "Phạm Minh Kha",
            "TRAI-CN-01", "Trại cua hộp Cái Nước", "Cái Nước", "Cà Mau", 8.940700m, 105.014700m,
            "VCB", "0011004567905", "HTX CUA BIEN CAI NUOC", 2,
            "CS-2611-P6", "Cua thịt hộp RAS Cái Nước — 60 hộp", 60, 425_000, 10),
        // Miền Bắc: cua giống và bên thu mua lấy tại vùng.
        new("HTX Nuôi trồng thủy sản Quảng Yên", "Company", "5701240107", "5701240107", "Khu Phong Cốc, Quảng Yên, Quảng Ninh",
            "trai-quangyen@crabshare.local", "Vũ Văn Hải",
            "TRAI-QY-01", "Trại cua hộp Quảng Yên", "Quảng Yên", "Quảng Ninh", 20.885000m, 106.825000m,
            "VCB", "0011004567907", "HTX NUOI TRONG THUY SAN QUANG YEN", 3,
            "CS-2611-P7", "Cua thịt hộp RAS Quảng Yên — 100 hộp", 100, 440_000, 8,
            "Vựa cua Đồng Rui", "Đồng Rui, Quảng Ninh", "Công ty TNHH Thủy sản Hạ Long"),
        new("Hộ kinh doanh Trại cua Tiên Yên", "Household", "022184000108", "HKD-TY-0131", "Thôn Thượng, Tiên Yên, Quảng Ninh",
            "trai-tienyen@crabshare.local", "Đặng Thị Mơ",
            "TRAI-TY-01", "Trại cua hộp Tiên Yên", "Tiên Yên", "Quảng Ninh", 21.230000m, 107.395000m,
            "MB", "0011004567908", "HO KINH DOANH TRAI CUA TIEN YEN", 2,
            "CS-2611-P8", "Cua thịt hộp RAS Tiên Yên — 60 hộp", 60, 440_000, 13,
            "Vựa cua Đồng Rui", "Đồng Rui, Quảng Ninh", "Công ty TNHH Thủy sản Hạ Long"),
        new("HTX Thủy sản Vinh Quang", "Company", "0201240109", "0201240109", "Thôn Chùa Trên, Vinh Quang, Tiên Lãng, Hải Phòng",
            "trai-tienlang@crabshare.local", "Bùi Văn Sơn",
            "TRAI-TL-01", "Trại cua hộp Tiên Lãng", "Tiên Lãng", "Hải Phòng", 20.655000m, 106.665000m,
            "ACB", "0011004567909", "HTX THUY SAN VINH QUANG", 3,
            "CS-2611-P9", "Cua thịt hộp RAS Tiên Lãng — 80 hộp", 80, 445_000, 19,
            "Vựa cua Đồng Rui", "Đồng Rui, Quảng Ninh", "Công ty TNHH Thủy sản Hạ Long"),
        new("HTX Nuôi cua Kim Sơn", "Company", "2701240110", "2701240110", "Xóm 5, Bình Minh, Kim Sơn, Ninh Bình",
            "trai-kimson@crabshare.local", "Trần Văn Lâm",
            "TRAI-KS-01", "Trại cua hộp Kim Sơn", "Kim Sơn", "Ninh Bình", 19.978000m, 106.085000m,
            "TCB", "0011004567910", "HTX NUOI CUA KIM SON", 2,
            "CS-2611-P10", "Cua thịt hộp RAS Kim Sơn — 60 hộp", 60, 435_000, 5,
            "Vựa cua Kim Sơn", "Kim Sơn, Ninh Bình", "Công ty TNHH Thủy sản Hạ Long"),
    ];

    /// <summary>
    /// Cấu hình PublicFarmProfiles để trang chủ hiện trại mẫu có sẵn và các trại ở <see cref="Farms"/> trên bản đồ.
    /// Khoá viết kiểu "PublicFarmProfiles:Profiles:0:TaxCode"; trên Azure đổi dấu hai chấm thành hai gạch dưới.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> PublicProfileSettings(int firstIndex = 0)
    {
        var settings = new List<KeyValuePair<string, string>>();
        var index = firstIndex;
        void Add(string taxCode, string name, string commune, string province, decimal latitude, decimal longitude, string ownerName)
        {
            var prefix = $"{Features.Batches.PublicFarmProfileOptions.Section}:Profiles:{index++}:";
            void Set(string key, string value) => settings.Add(new(prefix + key, value));
            Set("TaxCode", taxCode);
            Set("PublicName", name);
            Set("Commune", commune);
            Set("Province", province);
            Set("Latitude", latitude.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Set("Longitude", longitude.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Set("PublishProduction", "true");
            Set("PublishRatings", "true");
            Set("OwnerName", ownerName);
            Set("OwnerPhotoUrl", OwnerPhotoUrl(commune));
        }

        Add(SampleFarmTaxCode, "Trại cua hộp Năm Căn", "Năm Căn", "Cà Mau", Br15DemoSeeder.FarmLatitude, Br15DemoSeeder.FarmLongitude, SampleFarmOwnerName);
        foreach (var f in Farms) Add(f.TaxCode, f.PublicName, f.Commune, f.Province, f.Latitude, f.Longitude, f.OwnerName);
        return settings;
    }

    /// <summary>
    /// Ảnh minh hoạ của chủ trại mẫu (ảnh Pexels, không phải ảnh thật của chủ trại): tệp trong web/public/landing/chu-trai,
    /// tên tệp là tên xã viết không dấu, ví dụ "Đất Mũi" thành "/landing/chu-trai/dat-mui.jpg".
    /// </summary>
    public static string OwnerPhotoUrl(string commune)
    {
        var plain = commune.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
        var slug = new string(plain.ToArray()).ToLowerInvariant().Replace('đ', 'd').Replace(' ', '-');
        return $"/landing/chu-trai/{slug}.jpg";
    }

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DemoFarmsSeeder));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var parties = scope.ServiceProvider.GetRequiredService<PartyDirectory>();
        try
        {
            // Ngay lúc ứng dụng vừa khởi động CSDL có thể chưa sẵn sàng: chờ tối đa khoảng 3 phút.
            for (var attempt = 0; !await db.Database.CanConnectAsync(ct); attempt++)
            {
                if (attempt >= 36)
                {
                    logger.LogWarning("Không kết nối được CSDL nên chưa thêm trại mẫu. Khởi động lại để thử lại.");
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

            var added = 0;
            foreach (var farm in Farms)
            {
                if (await db.Operators.AnyAsync(o => o.TaxCode == farm.TaxCode, ct)) continue;
                try
                {
                    var operatorId = await db.InTransactionAsync(() => BuildAsync(db, parties, farm, ct), ct);
                    if (operatorId is null)
                    {
                        logger.LogWarning("Chưa có dữ liệu demo nền (tài khoản quản trị, nhà đầu tư mẫu, quy cách sản phẩm) nên không thêm trại mẫu. " +
                                          "Chạy Seed:DemoTopUp trước rồi bật lại Seed:DemoFarms.");
                        return;
                    }
                    added++;
                    logger.LogInformation("Đã thêm trại mẫu {Farm}: hộ nuôi {OperatorId}, lô {Batch} đang nuôi {Crabs} con trong {Boxes} hộp.",
                        farm.LegalName, operatorId, farm.BatchCode, farm.Crabs, farm.Boxes);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "Thêm trại mẫu {Farm} thất bại. Đã hoàn tác riêng trại này, các trại khác không bị ảnh hưởng.", farm.LegalName);
                }
            }
            logger.LogInformation("Trại mẫu: thêm {Added}, đã có sẵn {Existing}. Hãy gỡ cấu hình Seed:DemoFarms. " +
                                  "Để trang chủ hiện bản đồ trại, khai báo PublicFarmProfiles (docs/deploy.md).", added, Farms.Count - added);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Thêm trại mẫu thất bại.");
        }
    }

    /// <summary>Tạo một trại và lô đang nuôi của trại. Trả về mã hộ nuôi, hoặc null khi CSDL chưa có dữ liệu demo nền.</summary>
    private static async Task<long?> BuildAsync(AppDbContext db, PartyDirectory parties, DemoFarm f, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var admin = await db.AppUsers.SingleOrDefaultAsync(u => u.Email == "admin@crabshare.local", ct);
        var investorEmails = new[] { "investor1@crabshare.local", "investor2@crabshare.local", "investor3@crabshare.local", "investor4@crabshare.local" };
        var investors = (await db.AppUsers.Where(u => investorEmails.Contains(u.Email) && u.Investor != null).ToListAsync(ct)).OrderBy(u => u.Email).ToList();
        var specs = await db.ProductSpecifications.AsNoTracking().ToDictionaryAsync(s => s.SpecCode, s => s.OfferRecordId, ct);
        if (admin is null || investors.Count < 2 || specs.Count == 0) return null;
        var ruleSet = await db.GradeRuleSets.Where(s => s.CrabType == "FatteningMudCrab" && s.Status == "Active").Select(s => (long?)s.GradingRuleId).FirstOrDefaultAsync(ct);

        // 1. Tài khoản chủ trại, hộ nuôi đã duyệt, dàn hộp, tài khoản nhận tiền.
        var registered = now.AddDays(-90);
        var owner = await db.AppUsers.Include(u => u.AppUserRoles).SingleOrDefaultAsync(u => u.Email == f.OwnerEmail, ct);
        if (owner is null)
        {
            owner = new AppUser { Email = f.OwnerEmail, FullName = f.OwnerName, Status = "Active", CreatedAt = registered, UpdatedAt = now };
            owner.PasswordHash = new PasswordHasher<AppUser>().HashPassword(owner, DevDataSeeder.DemoPassword);
            db.AppUsers.Add(owner);
        }
        if (owner.AppUserRoles.All(r => r.RoleCode != Roles.OperatorMember))
            owner.AppUserRoles.Add(new AppUserRole { RoleCode = Roles.OperatorMember, GrantedAt = registered, CreatedAt = registered });
        await db.SaveChangesAsync(ct);

        var farm = new Operator
        {
            LegalName = f.LegalName, TaxCode = f.TaxCode, BusinessRegNo = f.BusinessRegNo, FarmAddress = f.Address,
            FarmLatitude = f.Latitude, FarmLongitude = f.Longitude,
            ApprovedSlotCapacity = f.Boxes, Status = "Approved", SubmittedAt = registered.AddDays(1), ApprovedAt = registered.AddDays(4),
            ApprovedBy = admin.UserId, CreatedAt = registered, UpdatedAt = now,
        };
        farm.OperatorMembers.Add(new OperatorMember { UserId = owner.UserId, MemberRole = "Owner", JoinedAt = registered, CreatedAt = registered });
        var stocked = now.AddDays(-f.DaysStocked);
        var slots = new List<PhysicalSlot>();
        for (var i = 0; i < f.Boxes; i++)
            slots.Add(new PhysicalSlot
            {
                SlotCode = (i + 1).ToString("0000"), RackNo = (short)(i / 40 + 1), TierNo = (short)(i % 40 / 10 + 1), ColumnNo = (short)(i % 10 + 1),
                Status = i < f.Crabs ? "Occupied" : "Available", CreatedAt = registered.AddDays(4), UpdatedAt = now,
            });
        foreach (var slot in slots) farm.PhysicalSlots.Add(slot);
        var payout = new PayoutAccount
        {
            OwnerOperator = farm, BankCode = f.BankCode, AccountNo = f.AccountNo, AccountHolderName = f.AccountHolder,
            NameMatchStatus = "Matched", Status = "Active", CreatedAt = registered.AddDays(4), UpdatedAt = now,
        };
        db.Operators.Add(farm);
        db.PayoutAccounts.Add(payout);
        await db.SaveChangesAsync(ct);

        // 2. Đối tác của trại: địa điểm trại có toạ độ, rồi đồng bộ như khi Admin duyệt thật (đã xác minh, vai trò người nuôi).
        var farmParty = await parties.PartyIdOfOperatorAsync(farm.OperatorId, ct);
        var site = new PartySite
        {
            PartyId = farmParty, SiteCode = f.SiteCode, SiteType = "Farm", Name = f.PublicName, AddressLine = f.Address, Province = f.Province,
            Latitude = f.Latitude, Longitude = f.Longitude, ContactName = f.OwnerName, IsDefault = true, Status = "Active",
            CreatedAt = registered.AddDays(4), UpdatedAt = now,
        };
        db.PartySites.Add(site);
        await db.SaveChangesAsync(ct);
        await parties.SyncFarmDecisionAsync(farm, "approve", null, ct);
        var party = await db.Parties.SingleAsync(p => p.PartyId == farmParty, ct);
        party.PartyType = f.PartyType;
        await db.SaveChangesAsync(ct);

        // 3. Nhà cung cấp cua giống và bên cam kết thu mua: dùng lại đối tác mẫu, thiếu thì tạo.
        async Task<long> OrgAsync(string name, string type, string role)
        {
            var found = await db.Parties.Where(p => p.LegalName == name).Select(p => (long?)p.PartyId).FirstOrDefaultAsync(ct);
            if (found is { } id) return id;
            var org = new Party
            {
                LegalName = name, PartyType = type, VerificationStatus = "Verified", VerifiedAt = now.AddDays(-90), RegisteredAt = now.AddDays(-95),
                CreatedAt = now.AddDays(-95), UpdatedAt = now,
                Roles = { new PartnerRole { RoleType = role, Status = "Active", ValidFrom = now.AddDays(-90), CreatedAt = now.AddDays(-90), UpdatedAt = now } },
            };
            db.Parties.Add(org);
            await db.SaveChangesAsync(ct);
            return org.PartyId;
        }
        var supplier = await OrgAsync(f.SupplierName, "Household", PartnerRoleTypes.Supplier);
        var offtake = await OrgAsync(f.OfftakeName, "Company", PartnerRoleTypes.OfftakeBuyer);

        // 4. Lô P đang nuôi, cùng khuôn với lô CS-2611-P1 của trại mẫu (Br15DemoSeeder).
        var people = new DemoLifecycleSeeder.People(admin, owner, owner, investors, [], farm, payout);
        var batch = Br15DemoSeeder.NewBatch(f.BatchCode, f.BatchTitle, people, farmParty, offtake, ruleSet, now);
        batch.DispatchSiteId = site.PartyRecordId;
        batch.BatchMode = "P";
        batch.Status = "InProduction";
        batch.SeedQuantity = f.Crabs;
        batch.FundedQuantity = f.Crabs;
        batch.ExpectedOutputKg = decimal.Round(f.Crabs * 0.38m, 0);
        batch.StandardCostPerCrab = f.CostPerCrab;
        batch.TargetCapital = batch.MaxCapital = f.Capital;
        batch.MinViableCapital = f.Capital / 2;
        batch.MinPreorderRatioPct = 30;
        batch.TotalConfirmedCapital = f.Capital;
        batch.PlatformFeeRatePct = 2;
        batch.MinContribution = 1_000_000;
        batch.FundingOpenAt = now.AddDays(-40);
        var closed = stocked.AddDays(-8);
        batch.FundingDeadline = closed;
        batch.CapitalClosedAt = closed;
        batch.SourcingStartedAt = closed;
        batch.StockedAt = stocked;
        batch.ExpectedReceiptDate = DateOnly.FromDateTime(stocked.AddDays(-1).UtcDateTime);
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

        // Vốn góp đủ: hai nhà đầu tư mẫu, 60% và 40%, xoay vòng theo trại để mỗi nhà đầu tư có vài lô.
        var first = Farms.ToList().IndexOf(f) % investors.Count;
        var bigger = f.Capital * 60 / 100;
        var reserved = batch.FundingOpenAt.Value.AddDays(2);
        foreach (var (investor, amount) in new[] { (investors[first], bigger), (investors[(first + 1) % investors.Count], f.Capital - bigger) })
        {
            var contribution = new Contribution
            {
                BatchId = batch.BatchId, InvestorId = investor.UserId, Amount = amount, Status = "Confirmed", ReservedAt = reserved,
                ExpiresAt = reserved.AddMinutes(30), ConfirmedAt = reserved.AddMinutes(12), CreatedAt = reserved, UpdatedAt = now,
            };
            db.Contributions.Add(contribution);
            db.CapitalShares.Add(new CapitalShare { BatchId = batch.BatchId, InvestorId = investor.UserId, ConfirmedAmount = amount, SnapshottedAt = closed, CreatedAt = closed });
            await db.SaveChangesAsync(ct);
            // Tiền góp đi qua yêu cầu thanh toán đã trả và giao dịch ngân hàng đã khớp (BR-213, BR-232).
            var request = new PaymentRequest
            {
                ReferenceCode = $"GV{contribution.ContributionId:D11}", BatchAccountId = batch.BatchAccount!.BatchRecordId, Purpose = "Contribution", Amount = amount,
                ContributionId = contribution.ContributionId, ExpiresAt = contribution.ExpiresAt, Status = "Paid", CreatedAt = reserved, UpdatedAt = reserved.AddMinutes(12),
            };
            db.PaymentRequests.Add(request);
            await db.SaveChangesAsync(ct);
            db.ProviderTransactions.Add(new ProviderTransaction
            {
                ProviderTxnId = $"SEED-GV-{contribution.ContributionId}", BatchAccountId = batch.BatchAccount!.BatchRecordId, Direction = "In", Amount = amount,
                ReferenceCode = request.ReferenceCode, PaymentRequestId = request.PaymentRecordId, MatchStatus = "Matched",
                OccurredAt = reserved.AddMinutes(12), ReceivedAt = reserved.AddMinutes(12),
            });
            await parties.AddParticipantAsync(batch.BatchId, await parties.PartyIdOfUserAsync(investor.UserId, ct), ParticipantRoles.Investor, ct);
            reserved = reserved.AddDays(1);
        }
        await parties.AddParticipantAsync(batch.BatchId, farmParty, ParticipantRoles.Executor, ct);
        await db.SaveChangesAsync(ct);

        // 5. Đơn mua nguồn, lô nguồn, phiếu nhận đã kiểm, đợt lưu nuôi và cua đã xếp hộp (WF-04, WF-05).
        var suffix = f.BatchCode[3..];
        var order = new ProcurementOrder
        {
            PoNo = $"PO-{suffix}-01", BatchId = batch.BatchId, SupplierPartyId = supplier, OrderedOn = DateOnly.FromDateTime(stocked.AddDays(-3).UtcDateTime),
            AgreedSpec = "Cua thịt Scylla paramamosain 280–320 g, còn sống, đủ càng", Quantity = f.Crabs, UnitPrice = 250_000, Status = "Received",
            CreatedBy = owner.UserId, CreatedAt = stocked.AddDays(-3), UpdatedAt = now,
        };
        db.ProcurementOrders.Add(order);
        await db.SaveChangesAsync(ct);
        var lot = new SupplyLot
        {
            LotCode = $"LN-{suffix}-01", ProcurementOrderId = order.SupplyRecordId, BatchId = batch.BatchId, OriginRegion = f.OriginRegion,
            HarvestedOn = DateOnly.FromDateTime(stocked.AddDays(-1).UtcDateTime), DeclaredSpecies = "Scylla paramamosain", DeclaredCount = f.Crabs,
            DeclaredWeightKg = decimal.Round(f.Crabs * 0.3m, 1), CreatedAt = stocked.AddHours(-6),
        };
        db.SupplyLots.Add(lot);
        await db.SaveChangesAsync(ct);
        var weights = Enumerable.Range(0, f.Crabs).Select(i => 280 + i * 7 % 45).ToArray();
        var receipt = new GoodsReceipt
        {
            ReceiptNo = $"GR-{suffix}-01", SupplyLotId = lot.SupplyRecordId, BatchId = batch.BatchId, ReceivedAt = stocked.AddHours(-3), ReceivedBy = owner.UserId,
            AcceptedCount = f.Crabs, AcceptedWeightG = weights.Sum(), Status = "Completed", CompletedAt = stocked.AddHours(-1), CreatedAt = stocked.AddHours(-3),
        };
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        db.HoldingOperations.Add(new HoldingOperation
        {
            HoldingCode = $"HO-{suffix}", BatchId = batch.BatchId, Method = "Hộp RAS tuần hoàn, nước lợ 15‰", StockedAt = stocked,
            ExpectedEndDate = DateOnly.FromDateTime(stocked.AddDays(35).UtcDateTime), ResponsibleUserId = owner.UserId, Status = "Active", CreatedAt = stocked,
        });
        var used = slots.Take(f.Crabs).ToList();
        db.SlotAllocations.AddRange(used.Select(s => new SlotAllocation { BatchId = batch.BatchId, SlotId = s.SlotId, AllocatedAt = stocked, CreatedAt = stocked }));
        var crabs = weights.Select((weight, i) => new CrabUnit
        {
            CrabCode = $"CU{suffix.Replace("-", "")}{i + 1:D3}", BatchId = batch.BatchId, SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
            Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = weight, InventoryStatus = "Holding",
            ReceivedAt = stocked.AddHours(-2), CreatedAt = stocked.AddHours(-2), UpdatedAt = now,
        }).ToList();
        db.CrabUnits.AddRange(crabs);
        await db.SaveChangesAsync(ct);
        for (var i = 0; i < crabs.Count; i++)
        {
            db.BoxAssignments.Add(new BoxAssignment
            {
                CrabUnitId = crabs[i].CrabUnitId, BatchId = batch.BatchId, SlotId = used[i].SlotId, AssignedAt = stocked, Reason = "Stock", ActorId = owner.UserId, CreatedAt = stocked,
            });
            db.InventoryEvents.Add(new InventoryEvent { CrabUnitId = crabs[i].CrabUnitId, BatchId = batch.BatchId, EventType = "Received", OccurredAt = stocked.AddHours(-2), Source = "Qc", ActorId = owner.UserId, CreatedAt = stocked });
            db.InventoryEvents.Add(new InventoryEvent { CrabUnitId = crabs[i].CrabUnitId, BatchId = batch.BatchId, EventType = "Boxed", OccurredAt = stocked, Source = "App", SlotId = used[i].SlotId, ActorId = owner.UserId, CreatedAt = stocked });
        }
        // Nhật ký chăm sóc mỗi ngày từ lúc thả (BR-111): thức ăn theo số con; chỉ số nước chỉ để vẽ biểu đồ (BR-115).
        for (var d = 1; d <= f.DaysStocked; d++)
        {
            var day = DateOnly.FromDateTime(stocked.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(d - 1);
            db.ProductionLogs.Add(new ProductionLog
            {
                BatchId = batch.BatchId, LogDate = day, Source = "Manual", Ph = 7.8m + d % 3 * 0.1m, WaterTempC = 27.5m + d % 4 * 0.4m, SalinityPpt = 15.0m + d % 2 * 0.5m,
                FeedKg = decimal.Round(f.Crabs * 0.015m + d * 0.01m, 2), PlausibilityFlag = "Ok", RecordedBy = owner.UserId,
                ReceivedAt = stocked.AddDays(d - 1).AddHours(18), CreatedAt = stocked.AddDays(d - 1).AddHours(18),
            });
        }
        await db.SaveChangesAsync(ct);
        return farm.OperatorId;
    }
}
