using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Accounts;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

/// <summary>
/// Thêm tài khoản mẫu cho từng vai trò lên một CSDL đã có dữ liệu demo (Seed:DemoAccounts = true), để nhiều người tập demo cùng lúc.
/// Mật khẩu giống các tài khoản mẫu khác (<see cref="DevDataSeeder.DemoPassword"/>). Email nào đã có thì bỏ qua, nên chạy lại không thêm gì;
/// không sửa, không xoá dữ liệu đang có.
/// Riêng nhà đầu tư mẫu đã xác minh mà chưa có số CCCD (tạo trước V114) thì được gắn số giả, để góp được vào Lô mới.
/// Nhà đầu tư mới vào là góp vốn được ngay: đã qua eKYC (có lượt kiểm đạt, có số CCCD giả), đã xác nhận bản công bố rủi ro đang hiệu lực,
/// có tài khoản nhận tiền đã khớp tên và địa chỉ nhận hàng có toạ độ.
/// Cố ý không thêm Nhân viên kiểm phẩm: hệ thống bốc ngẫu nhiên người kiểm trong mọi tài khoản kiểm phẩm (BR-017), thêm người thì việc kiểm
/// của buổi demo có thể rơi vào tài khoản không ai đăng nhập.
/// </summary>
public static class DemoAccountsSeeder
{
    public sealed record Account(string Email, string FullName, string? Phone, string Kind);

    public static readonly IReadOnlyList<Account> Accounts =
    [
        new("admin2@crabshare.local", "Quản trị viên Hai", null, "Admin"),
        new("admin3@crabshare.local", "Quản trị viên Ba", null, "Admin"),
        new("reviewer2@crabshare.local", "Kiểm định viên Hai", null, "Reviewer"),
        new("staff2@crabshare.local", "Phan Văn Trại", "0913000333", "Staff"),
        new("staff3@crabshare.local", "Đinh Thị Lưu", "0913000444", "Staff"),
        new("investor7@crabshare.local", "Trịnh Minh Châu", "0909111999", "Investor"),
        new("investor8@crabshare.local", "Lý Thanh Tâm", "0909222888", "Investor"),
        new("customer2@crabshare.local", "Bùi Ngọc Ánh", "0901555777", "Customer"),
        new("customer3@crabshare.local", "Tô Gia Huy", "0901666888", "Customer"),
    ];

    /// <summary>Nhà đầu tư mẫu của mọi bộ dữ liệu demo.</summary>
    private static readonly string[] InvestorEmails =
        [.. DevDataSeeder.InvestorEmails, .. Accounts.Where(a => a.Kind == "Investor").Select(a => a.Email), Demo12Seeder.InvestorEmail];

    /// <summary>Chủ trại mẫu của <see cref="DevDataSeeder"/>; nhân viên mới vào làm ở trại của người này.</summary>
    private const string SampleFarmOwnerEmail = "operator@crabshare.local";

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DemoAccountsSeeder));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var parties = scope.ServiceProvider.GetRequiredService<PartyDirectory>();
        try
        {
            for (var attempt = 0; !await db.Database.CanConnectAsync(ct); attempt++)
            {
                if (attempt >= 36)
                {
                    logger.LogWarning("Không kết nối được CSDL nên chưa thêm tài khoản mẫu. Khởi động lại để thử lại.");
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }

            // Trại mẫu: trại do operator@ làm chủ (dữ liệu demo đã nạp trên máy chủ), không có thì tìm theo mã số thuế của bản seed mới.
            var farmId = await db.OperatorMembers.Where(m => m.MemberRole == "Owner" && m.User.Email == SampleFarmOwnerEmail)
                             .OrderBy(m => m.OperatorId).Select(m => (long?)m.OperatorId).FirstOrDefaultAsync(ct)
                         ?? await db.Operators.Where(o => o.TaxCode == DemoFarmsSeeder.SampleFarmTaxCode)
                             .Select(o => (long?)o.OperatorId).FirstOrDefaultAsync(ct);

            var added = new List<string>();
            var skipped = new List<string>();
            foreach (var account in Accounts)
            {
                if (await db.AppUsers.AnyAsync(u => u.Email == account.Email, ct)) continue;
                if (account.Kind == "Staff" && farmId is null)
                {
                    skipped.Add(account.Email);
                    continue;
                }
                await db.InTransactionAsync(async () =>
                {
                    await AddAsync(db, parties, farmId, account, ct);
                    return true;
                }, ct);
                db.ChangeTracker.Clear();
                added.Add(account.Email);
            }
            var filled = await db.InTransactionAsync(async () =>
            {
                var missing = await db.Investors.Include(i => i.User)
                    .Where(i => InvestorEmails.Contains(i.User.Email) && i.VerificationStatus == "Verified" && i.IdNumberDigest == null).ToListAsync(ct);
                foreach (var investor in missing) InvestorIdNumbers.Assign(db, investor, DemoIdNumber(investor.User.Email));
                return missing.Count;
            }, ct);
            if (filled > 0) logger.LogInformation("Đã gắn số CCCD giả cho {Count} nhà đầu tư mẫu.", filled);
            if (skipped.Count > 0)
                logger.LogWarning("Chưa có trại mẫu (chủ trại {Owner}) nên chưa thêm nhân viên: {Emails}.", SampleFarmOwnerEmail, string.Join(", ", skipped));
            logger.LogInformation(added.Count == 0
                ? "Tài khoản mẫu bổ sung đã có đủ, không thêm gì."
                : $"Đã thêm {added.Count} tài khoản mẫu: {string.Join(", ", added)}.");
        }
        catch (Exception e)
        {
            logger.LogError(e, "Thêm tài khoản mẫu thất bại. Tài khoản đang thêm dở đã hoàn tác.");
        }
    }

    /// <summary>
    /// Số CCCD giả, cố định theo email. Mã tỉnh "000" không tồn tại (<see cref="Ekyc.CccdQr"/> từ chối) nên không chiếm số của người thật.
    /// </summary>
    internal static string DemoIdNumber(string email)
        => $"000{BinaryPrimitives.ReadUInt32BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(email.ToLowerInvariant()))) % 1_000_000_000:D9}";

    internal static async Task AddAsync(AppDbContext db, PartyDirectory parties, long? farmId, Account a, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var user = new AppUser { Email = a.Email, FullName = a.FullName, Phone = a.Phone, Status = "Active", CreatedAt = now.AddDays(-30), UpdatedAt = now };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, DevDataSeeder.DemoPassword);
        void Role(string code) => user.AppUserRoles.Add(new AppUserRole { RoleCode = code, GrantedAt = user.CreatedAt, CreatedAt = user.CreatedAt });

        switch (a.Kind)
        {
            case "Admin": Role(Roles.PlatformAdmin); break;
            case "Reviewer": Role(Roles.EvidenceReviewer); break;
            case "Staff": Role(Roles.OperatorMember); break;
            case "Investor":
                Role(Roles.Investor);
                Role(Roles.Customer);
                user.Investor = new Investor { InvestorKind = "Individual", VerificationStatus = "Verified", VerifiedAt = now.AddDays(-25), CreatedAt = user.CreatedAt };
                InvestorIdNumbers.Assign(db, user.Investor, DemoIdNumber(user.Email));
                user.Customer = new Customer { DisplayName = user.FullName, CreatedAt = user.CreatedAt };
                break;
            case "Customer":
                Role(Roles.Customer);
                user.Customer = new Customer { DisplayName = user.FullName, CreatedAt = user.CreatedAt };
                user.CustomerProfileCompletedAt = user.CreatedAt; // Khách mẫu mua được ngay, không phải chờ duyệt hồ sơ.
                break;
        }
        db.AppUsers.Add(user);
        await db.SaveChangesAsync(ct);
        // Nhà đầu tư đã Verified nên đối tác cá nhân cũng được lập ở trạng thái đã xác minh, tên pháp lý = họ tên.
        var party = await parties.EnsureForUserAsync(user.UserId, ct);

        if (a.Kind == "Staff")
            db.OperatorMembers.Add(new OperatorMember { OperatorId = farmId!.Value, UserId = user.UserId, MemberRole = "Staff", JoinedAt = now, CreatedAt = now });

        if (a.Kind == "Investor")
        {
            var localPart = a.Email[..a.Email.IndexOf('@')].ToUpperInvariant();
            // Lượt eKYC đã đạt (giống kết quả của trang Xác minh danh tính), để trang này hiện ngày và mã lượt kiểm.
            db.KycChecks.Add(new KycCheck
            {
                UserId = user.UserId, CheckType = "EkycIdFace", ProviderRef = $"SEED-EKYC-{localPart}", ConsentAt = now.AddDays(-25),
                Result = "Passed", CheckedAt = now.AddDays(-25), CreatedAt = now.AddDays(-25),
            });
            // Đã đọc hết và xác nhận bản công bố rủi ro đang hiệu lực.
            var disclosure = await db.RiskDisclosures.AsNoTracking()
                .Where(r => r.Status == "Active" && r.EffectiveFrom <= now).OrderByDescending(r => r.EffectiveFrom).FirstOrDefaultAsync(ct);
            if (disclosure is not null)
                db.RiskAcknowledgements.Add(new RiskAcknowledgement
                {
                    InvestorId = user.UserId, RiskDisclosureId = disclosure.ContractRecordId, AcknowledgedAt = now.AddDays(-20), ScrolledToEnd = true, CreatedAt = now.AddDays(-20),
                });
            // Tài khoản nhận tiền (hoàn tiền, chi trả quyết toán) đã khớp tên chủ tài khoản; số tài khoản được mã hoá khi lưu.
            db.PayoutAccounts.Add(new PayoutAccount
            {
                OwnerUserId = user.UserId, BankCode = "VPB", AccountNo = $"31{a.Phone![^6..]}",
                AccountHolderName = user.FullName.ToUpperInvariant(), NameMatchStatus = "Matched", Status = "Active", CreatedAt = now.AddDays(-20), UpdatedAt = now,
            });
            db.KycChecks.Add(new KycCheck
            {
                UserId = user.UserId, CheckType = "BankNameMatch", ProviderRef = $"SEED-BANK-{localPart}",
                Result = "Passed", CheckedAt = now.AddDays(-20), CreatedAt = now.AddDays(-20),
            });
        }

        if (a.Kind is "Investor" or "Customer")
        {
            // Địa chỉ nhận hàng có toạ độ (đặt trước được ngay) và địa chỉ mặc định trong hồ sơ.
            db.PartySites.Add(new PartySite
            {
                PartyId = party.PartyId, SiteCode = $"GIAO-{a.Email[..a.Email.IndexOf('@')].ToUpperInvariant()}", SiteType = "DeliveryAddress",
                DeliveryPinConfirmed = true, Name = $"Nhà {user.FullName}", AddressLine = Br15DemoSeeder.BuyerAddressLine,
                Province = Br15DemoSeeder.City, Latitude = 10.840900m, Longitude = 106.836100m,
                ContactName = user.FullName, ContactPhone = user.Phone, IsDefault = true, Status = "Active", CreatedAt = now, UpdatedAt = now,
            });
            db.CustomerAddresses.Add(new CustomerAddress
            {
                CustomerId = user.UserId, RecipientName = user.FullName, RecipientPhone = user.Phone!,
                AddressLine = Br15DemoSeeder.BuyerAddressLine, Province = Br15DemoSeeder.City, IsDefault = true, CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
