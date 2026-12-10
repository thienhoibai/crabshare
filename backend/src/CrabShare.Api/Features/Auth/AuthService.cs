using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Auth;

/// <summary>
/// UC01 Đăng ký tài khoản, đăng nhập, xem thông tin bản thân.
/// Đây là TÍNH NĂNG MẪU: các tính năng khác làm theo cùng cấu trúc
/// (Dtos → Service chứa nghiệp vụ → Controller chỉ nhận/trả HTTP).
/// </summary>
public sealed class AuthService(
    AppDbContext db,
    TokenService tokens,
    TimeProvider clock,
    LoginAttemptLimiter limiter,
    IGoogleTokenVerifier googleTokens,
    IEmailSender emailSender,
    IOptions<EmailOptions> emailOptions,
    IConfiguration config,
    IAuditLog audit,
    ILogger<AuthService> log)
{
    private const string GenericResetMessage =
        "Nếu email này đã đăng ký trên CrabShare, chúng tôi đã gửi liên kết đặt lại mật khẩu. Vui lòng kiểm tra hộp thư đến và mục Thư rác.";

    private static readonly PasswordHasher<AppUser> Hasher = new();
    private static readonly AppUser DummyUser = new();
    private static readonly string DummyHash = Hasher.HashPassword(DummyUser, Guid.NewGuid().ToString());

    public async Task<AuthResponse> RegisterAsync(RegisterRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (await db.AppUsers.AnyAsync(u => u.Email == email, ct))
            throw new ConflictException("auth.email_taken", "Email này đã được đăng ký.");

        // Mỗi số điện thoại chỉ gắn với một tài khoản; "0767…" và "+84767…" là cùng một số.
        var phone = req.Phone.Trim();
        if (string.IsNullOrWhiteSpace(phone))
            throw new BusinessRuleException("auth.phone_required", "Vui lòng nhập số điện thoại.");
        var variants = PhoneNumbers.Variants(phone);
        if (await db.AppUsers.AnyAsync(u => u.Phone != null && variants.Contains(u.Phone), ct))
            throw new ConflictException("auth.phone_taken", "Số điện thoại này đã được dùng cho một tài khoản khác.");

        var now = clock.GetUtcNow();
        var user = new AppUser
        {
            Email = email,
            FullName = req.FullName.Trim(),
            Phone = phone,
            Status = "Active",
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.PasswordHash = Hasher.HashPassword(user, req.Password);

        if (req.Role == SelfRegisterRole.Investor && req.PartyType != "Individual")
            throw new BusinessRuleException("auth.investor_must_be_individual", "Nhà đầu tư chỉ hỗ trợ tài khoản cá nhân.");

        var organization = req.Role != SelfRegisterRole.Investor && req.PartyType != "Individual";
        if (organization && string.IsNullOrWhiteSpace(req.LegalName))
            throw new BusinessRuleException("auth.legal_name_required", "Đối tác tổ chức phải khai tên pháp lý.");
        var legalName = organization ? req.LegalName!.Trim() : user.FullName;
        var registrationNo = req.Role == SelfRegisterRole.Investor ? null : VnTaxRules.NormalizeBlankToNull(req.RegistrationNo);
        if (registrationNo is not null && await db.Parties.AnyAsync(p => p.RegistrationNo == registrationNo, ct))
            throw new ConflictException("auth.registration_taken", "Số đăng ký này đã có đối tác trên nền tảng.");

        await CreateUserWithPartyAsync(user, req.Role, req.PartyType, legalName, registrationNo, req.CustomerType, now, ct);
        return await IssueTokenAsync(user, ct);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        limiter.Begin(email);
        var user = await db.AppUsers.Include(u => u.AppUserRoles).FirstOrDefaultAsync(u => u.Email == email, ct);

        // Tài khoản tạo qua Google chưa có mật khẩu (PasswordHash rỗng): vẫn băm giả để giữ thời gian phản hồi đồng nhất
        var hasPassword = !string.IsNullOrEmpty(user?.PasswordHash);
        var verification = Hasher.VerifyHashedPassword(hasPassword ? user! : DummyUser, hasPassword ? user!.PasswordHash : DummyHash, req.Password);
        if (user is null || !hasPassword || verification == PasswordVerificationResult.Failed)
            throw new AppException(StatusCodes.Status401Unauthorized, "auth.invalid_credentials", "Email hoặc mật khẩu không đúng.");
        EnsureCanSignIn(user);

        limiter.Success(email);

        user.LastLoginAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return await IssueTokenAsync(user, ct);
    }

    public async Task<GoogleAuthResponse> LoginWithGoogleAsync(GoogleLoginRequest req, CancellationToken ct)
    {
        var google = await googleTokens.VerifyAsync(req.IdToken, ct);
        var email = google.Email.Trim().ToLowerInvariant();
        var now = clock.GetUtcNow();

        var existing = await FindOrLinkExistingGoogleUserAsync(google, email, now, ct);
        if (existing is not null)
            return ToGoogleAuthResponse(await IssueTokenAsync(existing, ct));

        if (req.Role is null)
        {
            var pendingToken = tokens.CreateGoogleSignupToken(google.Subject, email, google.FullName);
            return new GoogleAuthResponse(
                null,
                null,
                null,
                RequiresRoleSelection: true,
                PendingToken: pendingToken,
                Email: email,
                FullName: google.FullName);
        }

        return ToGoogleAuthResponse(await CreateGoogleAccountIdempotentAsync(google, email, req.Role.Value, now, ct));
    }

    public async Task<AuthResponse> CompleteGoogleSignupAsync(CompleteGoogleSignupRequest req, CancellationToken ct)
    {
        if (req.Role is null)
            throw new BusinessRuleException("auth.role_required", "Vui lòng chọn vai trò tài khoản.");
        if (!tokens.TryReadGoogleSignupToken(req.PendingToken, out var pending))
            throw new AppException(StatusCodes.Status401Unauthorized, "auth.invalid_pending_google_token",
                "Phiên xác nhận Google không hợp lệ hoặc đã hết hạn. Vui lòng đăng nhập lại bằng Google.");

        var google = new GoogleIdentity(pending.Subject, pending.Email, pending.FullName);
        var email = google.Email.Trim().ToLowerInvariant();
        var now = clock.GetUtcNow();

        var existing = await FindOrLinkExistingGoogleUserAsync(google, email, now, ct);
        if (existing is not null)
            return await IssueTokenAsync(existing, ct);

        return await CreateGoogleAccountIdempotentAsync(google, email, req.Role.Value, now, ct);
    }

    private async Task<AppUser?> FindOrLinkExistingGoogleUserAsync(GoogleIdentity google, string email, DateTimeOffset now, CancellationToken ct)
    {
        var user = await db.AppUsers.Include(u => u.AppUserRoles)
            .FirstOrDefaultAsync(u => u.GoogleSubject == google.Subject, ct);

        if (user is null)
        {
            user = await db.AppUsers.Include(u => u.AppUserRoles)
                .FirstOrDefaultAsync(u => u.Email == email, ct);
            if (user is not null)
            {
                EnsureCanSignIn(user);
                if (user.GoogleSubject is not null && user.GoogleSubject != google.Subject)
                    throw new ConflictException("auth.google_conflict", "Email này đã gắn với một tài khoản Google khác.");
                if (user.AppUserRoles.Any(r => r.RoleCode is Roles.PlatformAdmin or Roles.EvidenceReviewer))
                    throw new ForbiddenException("auth.google_privileged_account", "Tài khoản quản trị không hỗ trợ tự động liên kết Google.");
                user.GoogleSubject = google.Subject;
                user.UpdatedAt = now;
            }
        }

        if (user is null) return null;

        EnsureCanSignIn(user);
        user.LastLoginAt = now;
        await db.SaveChangesAsync(ct);
        return user;
    }

    private async Task<AuthResponse> CreateGoogleAccountIdempotentAsync(
        GoogleIdentity google, string email, SelfRegisterRole role, DateTimeOffset now, CancellationToken ct)
    {
        var created = new AppUser
        {
            Email = email,
            FullName = google.FullName,
            PasswordHash = "",
            GoogleSubject = google.Subject,
            Status = "Active",
            LastLoginAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        try
        {
            await CreateUserWithPartyAsync(created, role, "Individual", google.FullName, null, null, now, ct);
            return await IssueTokenAsync(created, ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var concurrent = await FindOrLinkExistingGoogleUserAsync(google, email, now, ct);
            if (concurrent is not null)
                return await IssueTokenAsync(concurrent, ct);
            throw;
        }
    }

    private static GoogleAuthResponse ToGoogleAuthResponse(AuthResponse auth)
        => new(auth.AccessToken, auth.ExpiresAt, auth.User);

    public async Task<MeResponse> GetMeAsync(long userId, CancellationToken ct)
    {
        var user = await db.AppUsers.Include(u => u.AppUserRoles).FirstOrDefaultAsync(u => u.UserId == userId, ct)
                   ?? throw new NotFoundException("auth.user_not_found", "Không tìm thấy tài khoản.");
        return await ToMeAsync(user, ct);
    }

    public async Task<AuthResponse> RefreshAsync(long userId, CancellationToken ct)
    {
        var user = await db.AppUsers.Include(u => u.AppUserRoles).FirstOrDefaultAsync(u => u.UserId == userId, ct)
                   ?? throw new NotFoundException("auth.user_not_found", "Không tìm thấy tài khoản.");
        EnsureCanSignIn(user);
        return await IssueTokenAsync(user, ct);
    }

    public async Task<AccountProfileResponse> GetProfileAsync(long userId, CancellationToken ct)
    {
        var user = await db.AppUsers.AsNoTracking().Include(u => u.AppUserRoles)
                       .FirstOrDefaultAsync(u => u.UserId == userId, ct)
                   ?? throw new NotFoundException("auth.user_not_found", "Không tìm thấy tài khoản.");

        string? partyCode = null;
        if (user.PartyId is { } pid)
        {
            partyCode = await db.Parties.AsNoTracking()
                .Where(p => p.PartyId == pid)
                .Select(p => p.PartyCode)
                .SingleOrDefaultAsync(ct);
        }

        var grants = user.AppUserRoles
            .OrderBy(r => r.GrantedAt)
            .ThenBy(r => r.RoleCode)
            .Select(r => new RoleGrantResponse(r.RoleCode, r.GrantedAt))
            .ToList();

        QcProfileSummary? qcSummary = null;
        var qcGrant = user.AppUserRoles.FirstOrDefault(r => r.RoleCode == Roles.QcInspector);
        if (qcGrant is not null)
        {
            var stats = await QcStats.LoadAsync(db, [userId], ct);
            var (approved, acceptedClaims) = stats.GetValueOrDefault(userId);
            var pendingTasks = await db.QcAssignments.AsNoTracking()
                .CountAsync(a => a.QcUserId == userId && a.Status == "Assigned", ct);
            var incomingInspected = await db.QcInspections.AsNoTracking()
                .CountAsync(i => i.InspectorId == userId && i.InspectionKind == "Incoming", ct);
            var siteVisits = await db.SiteVisitReports.AsNoTracking()
                .CountAsync(r => r.QcUserId == userId, ct);
            qcSummary = new QcProfileSummary(qcGrant.GrantedAt, pendingTasks, incomingInspected, approved, acceptedClaims, siteVisits);
        }

        ReviewerProfileSummary? reviewerSummary = null;
        var reviewerGrant = user.AppUserRoles.FirstOrDefault(r => r.RoleCode == Roles.EvidenceReviewer);
        if (reviewerGrant is not null)
        {
            var verdictCounts = await db.EvidenceReviews.AsNoTracking()
                .Where(r => r.ReviewerId == userId)
                .GroupBy(r => r.Verdict)
                .Select(g => new { Verdict = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            var passCount = verdictCounts.FirstOrDefault(v => v.Verdict == "Pass")?.Count ?? 0;
            var needMoreCount = verdictCounts.FirstOrDefault(v => v.Verdict == "NeedMoreEvidence")?.Count ?? 0;
            var failCount = verdictCounts.FirstOrDefault(v => v.Verdict == "Fail")?.Count ?? 0;
            var pendingFlagged = await db.Evidences.AsNoTracking()
                .CountAsync(e => e.ReviewStatus == "Flagged"
                    && !db.CapitalShares.Any(s => s.BatchId == e.BatchId && s.InvestorId == userId)
                    && !db.Contributions.Any(c => c.BatchId == e.BatchId && c.InvestorId == userId && (c.Status == "Confirmed" || c.ConfirmedAt != null)), ct);
            reviewerSummary = new ReviewerProfileSummary(
                reviewerGrant.GrantedAt,
                pendingFlagged,
                passCount + needMoreCount + failCount,
                passCount,
                needMoreCount,
                failCount);
        }

        AdminProfileSummary? adminSummary = null;
        var adminGrant = user.AppUserRoles.FirstOrDefault(r => r.RoleCode == Roles.PlatformAdmin);
        if (adminGrant is not null)
        {
            var auditActions = await db.AuditLogs.AsNoTracking().CountAsync(a => a.ActorUserId == userId, ct);
            var verifiedParties = await db.Parties.AsNoTracking()
                .CountAsync(p => p.VerifiedBy == userId && p.VerificationStatus == "Verified", ct);
            var approvedOperators = await db.Operators.AsNoTracking()
                .CountAsync(o => o.ApprovedBy == userId && (o.Status == "Approved" || o.Status == "Suspended"), ct);
            adminSummary = new AdminProfileSummary(adminGrant.GrantedAt, auditActions, verifiedParties, approvedOperators);
        }

        return new AccountProfileResponse(
            user.UserId,
            user.Email,
            user.FullName,
            user.Phone,
            user.Status,
            !string.IsNullOrEmpty(user.PasswordHash),
            user.GoogleSubject is not null,
            user.CreatedAt,
            user.LastLoginAt,
            partyCode,
            grants,
            qcSummary,
            reviewerSummary,
            adminSummary);
    }

    public async Task<AuthResponse> UpdateProfileAsync(long userId, UpdateAccountProfileRequest req, CancellationToken ct)
    {
        var fullName = req.FullName.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
            throw new BusinessRuleException("auth.full_name_required", "Vui lòng nhập họ và tên.");
        var phone = string.IsNullOrWhiteSpace(req.Phone) ? null : req.Phone.Trim();

        var updatedUser = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var user = await db.AppUsers.Include(u => u.AppUserRoles)
                           .SingleOrDefaultAsync(u => u.UserId == userId, ct)
                       ?? throw new NotFoundException("auth.user_not_found", "Không tìm thấy tài khoản.");
            EnsureCanSignIn(user);
            if (user.Phone is not null && phone is null)
                throw new BusinessRuleException("auth.phone_required", "Không thể xoá trắng số điện thoại liên hệ.");
            if (phone is not null)
            {
                var variants = PhoneNumbers.Variants(phone);
                if (await db.AppUsers.AnyAsync(u => u.UserId != userId && u.Phone != null && variants.Contains(u.Phone), ct))
                    throw new ConflictException("auth.phone_taken", "Số điện thoại này đã được dùng cho một tài khoản khác.");
            }

            var before = new { user.FullName, user.Phone };
            var now = clock.GetUtcNow();
            user.FullName = fullName;
            user.Phone = phone;
            user.UpdatedAt = now;

            if (user.PartyId is { } pid && phone is not null)
            {
                var party = await db.Parties.SingleOrDefaultAsync(p => p.PartyId == pid, ct);
                if (party is not null && string.IsNullOrWhiteSpace(party.Phone))
                {
                    party.Phone = phone;
                    party.UpdatedAt = now;
                }
            }

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("app_user", user.UserId, "update_profile", before, new { user.FullName, user.Phone }, ct);
            return user;
        }, ct);

        return await IssueTokenAsync(updatedUser, ct);
    }

    public async Task<AuthResponse> ChangePasswordAsync(long userId, ChangePasswordRequest req, CancellationToken ct)
    {
        var updatedUser = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var user = await db.AppUsers.Include(u => u.AppUserRoles)
                           .SingleOrDefaultAsync(u => u.UserId == userId, ct)
                       ?? throw new NotFoundException("auth.user_not_found", "Không tìm thấy tài khoản.");
            EnsureCanSignIn(user);

            var hasPassword = !string.IsNullOrEmpty(user.PasswordHash);
            if (hasPassword)
            {
                if (string.IsNullOrEmpty(req.CurrentPassword))
                    throw new BusinessRuleException("auth.current_password_required", "Vui lòng nhập mật khẩu hiện tại.");
                var check = Hasher.VerifyHashedPassword(user, user.PasswordHash, req.CurrentPassword);
                if (check == PasswordVerificationResult.Failed)
                    throw new BusinessRuleException("auth.wrong_password", "Mật khẩu hiện tại không đúng.");
                if (req.CurrentPassword == req.NewPassword)
                    throw new BusinessRuleException("auth.same_password", "Mật khẩu mới phải khác mật khẩu hiện tại.");
            }

            user.PasswordHash = Hasher.HashPassword(user, req.NewPassword);
            user.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("app_user", user.UserId, hasPassword ? "change_password" : "set_password", null, new { method = "self_service" }, ct);
            return user;
        }, ct);

        log.LogInformation("Tài khoản #{UserId} đã cập nhật mật khẩu.", userId);
        return await IssueTokenAsync(updatedUser, ct);
    }

    public async Task<ForgotPasswordResponse> ForgotPasswordAsync(ForgotPasswordRequest req, string? requestOrigin, CancellationToken ct)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        if (!limiter.TryBeginReset(email))
            return new ForgotPasswordResponse(GenericResetMessage);

        var user = await db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || user.Status != "Active")
        {
            // Giữ tương đương thao tác băm/ký CPU giữa email có thật và không tồn tại.
            _ = tokens.CreatePasswordResetToken(0, email, DummyHash);
            return new ForgotPasswordResponse(GenericResetMessage);
        }

        var rawToken = tokens.CreatePasswordResetToken(user.UserId, user.Email, user.PasswordHash);
        var baseUrl = ResolveTrustedWebBaseUrl(requestOrigin);
        var resetUrl = $"{baseUrl}/dat-lai-mat-khau?token={Uri.EscapeDataString(rawToken)}";
        var (html, text) = EmailTemplateRenderer.Render(
            "Bảo mật tài khoản",
            EmailTone.Brand,
            "Đặt lại mật khẩu",
            user.FullName,
            "Yêu cầu đặt lại mật khẩu CrabShare",
            "Chúng tôi nhận được yêu cầu đặt lại mật khẩu cho tài khoản này. Liên kết bên dưới chỉ dùng được một lần và sẽ hết hạn sau 30 phút. Nếu bạn không yêu cầu, hãy bỏ qua email này — mật khẩu hiện tại vẫn an toàn.",
            "Đặt lại mật khẩu",
            resetUrl);

        try
        {
            // Không gắn RequestAborted để người dùng di động chuyển sang app Mail không làm huỷ lệnh gửi SMTP giữa chừng.
            using var smtpCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await emailSender.SendAsync(new EmailMessage(user.Email, "[CrabShare] Đặt lại mật khẩu tài khoản của bạn", html, text), smtpCts.Token);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email đặt lại mật khẩu tới {Email}", EmailTemplateRenderer.MaskEmail(user.Email));
        }

        return new ForgotPasswordResponse(GenericResetMessage);
    }

    public async Task<VerifyResetTokenResponse> VerifyResetTokenAsync(string token, CancellationToken ct)
    {
        var user = await LoadValidResetTargetAsync(token, ct);
        return new VerifyResetTokenResponse(EmailTemplateRenderer.MaskEmail(user.Email));
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest req, string? requestOrigin, CancellationToken ct)
    {
        var user = await LoadValidResetTargetAsync(req.Token, ct);
        var oldHash = user.PasswordHash;
        var newHash = Hasher.HashPassword(user, req.NewPassword);
        var now = clock.GetUtcNow();

        var updated = await db.AppUsers
            .Where(u => u.UserId == user.UserId && u.Status == "Active" && u.PasswordHash == oldHash)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.PasswordHash, newHash)
                .SetProperty(u => u.UpdatedAt, now), ct);
        if (updated != 1)
            throw InvalidResetToken();

        limiter.Success(user.Email);
        log.LogInformation("Đã đặt lại mật khẩu cho tài khoản #{UserId}", user.UserId);

        var (html, text) = EmailTemplateRenderer.Render(
            "Bảo mật tài khoản",
            EmailTone.Warning,
            "Mật khẩu đã thay đổi",
            user.FullName,
            "Mật khẩu CrabShare của bạn vừa được đặt lại",
            "Mật khẩu đăng nhập đã được cập nhật và các phiên đăng nhập trước đó đã bị thu hồi. Nếu chính bạn vừa thực hiện, không cần làm gì thêm. Nếu không phải bạn, hãy đặt lại mật khẩu ngay để bảo vệ tài khoản.",
            "Kiểm tra tài khoản",
            $"{ResolveTrustedWebBaseUrl(requestOrigin)}/quen-mat-khau");
        try
        {
            using var smtpCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await emailSender.SendAsync(new EmailMessage(user.Email, "[CrabShare] Mật khẩu tài khoản của bạn vừa được thay đổi", html, text), smtpCts.Token);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email cảnh báo đổi mật khẩu tới {Email}", EmailTemplateRenderer.MaskEmail(user.Email));
        }
    }

    private async Task<AppUser> LoadValidResetTargetAsync(string token, CancellationToken ct)
    {
        if (!tokens.TryReadPasswordResetUserId(token, out var userId))
            throw InvalidResetToken();

        var user = await db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId, ct);
        if (user is null || user.Status != "Active" || !tokens.VerifyPasswordResetToken(token, user.UserId, user.Email, user.PasswordHash))
            throw InvalidResetToken();

        return user;
    }

    private string ResolveTrustedWebBaseUrl(string? requestOrigin)
    {
        var fallback = (emailOptions.Value.WebBaseUrl ?? "https://crabshare.vercel.app").TrimEnd('/');
        if (string.IsNullOrWhiteSpace(requestOrigin)) return fallback;

        var trimmed = requestOrigin.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http")
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.PathAndQuery != "/")
            return fallback;

        var matcher = CorsOrigins.Matcher(
            ReadConfigList(config, "Cors:Origins"),
            ReadConfigList(config, "Cors:OriginPatterns"));
        return matcher(trimmed) ? trimmed : fallback;
    }

    private static string[] ReadConfigList(IConfiguration config, string key)
        => config.GetSection(key).Get<string[]>() is { Length: > 0 } list
            ? list
            : config[key] is { Length: > 0 } raw ? [raw] : [];

    private static AppException InvalidResetToken()
        => new(StatusCodes.Status400BadRequest, "auth.invalid_reset_token", "Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn.");

    private static void EnsureCanSignIn(AppUser user)
    {
        if (user.Status == "Locked")
            throw new ForbiddenException("auth.locked", "Tài khoản đã bị khoá.");
        if (user.Status != "Active")
            throw new ForbiddenException("auth.inactive", "Tài khoản chưa sẵn sàng để đăng nhập.");
    }

    private async Task CreateUserWithPartyAsync(
        AppUser user,
        SelfRegisterRole role,
        string partyType,
        string legalName,
        string? registrationNo,
        string? customerType,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var organization = partyType != "Individual";
        // Ai cũng mua hàng được (khách B2B, BR-014); nhà đầu tư có thêm vai trò Investor và phải eKYC trước khi góp vốn (BR-009)
        user.AppUserRoles.Add(new AppUserRole { RoleCode = Roles.Customer, GrantedAt = now, CreatedAt = now });
        user.Customer = new Customer { DisplayName = legalName, CustomerType = customerType, CreatedAt = now };
        if (role == SelfRegisterRole.Investor)
        {
            user.AppUserRoles.Add(new AppUserRole { RoleCode = Roles.Investor, GrantedAt = now, CreatedAt = now });
            user.Investor = new Investor
            {
                InvestorKind = "Individual",
                OrganizationName = null,
                TaxCode = null,
                VerificationStatus = "Unverified",
                CreatedAt = now,
            };
        }

        // Mỗi tài khoản thuộc đúng một đối tác (BR-001, BR-003); tổ chức dùng tài khoản do người đại diện đứng tên.
        await db.InTransactionAsync(async () =>
        {
            var party = new Party
            {
                LegalName = legalName,
                PartyType = partyType,
                RegistrationNo = registrationNo,
                Representative = organization ? user.FullName : null,
                Phone = user.Phone,
                VerificationStatus = "Unverified",
                RegisteredAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            party.Roles.Add(new PartnerRole { RoleType = "Customer", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
            if (role == SelfRegisterRole.Investor)
                party.Roles.Add(new PartnerRole { RoleType = "Investor", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
            else if (role == SelfRegisterRole.Operator)
                party.Roles.Add(new PartnerRole { RoleType = PartnerRoleTypes.Farmer, Status = "Pending", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
            db.Parties.Add(party);
            await db.SaveChangesAsync(ct);
            user.PartyId = party.PartyId;
            db.AppUsers.Add(user);
        }, ct);
    }

    private async Task<AuthResponse> IssueTokenAsync(AppUser user, CancellationToken ct)
    {
        var me = await ToMeAsync(user, ct);
        var (token, expires) = tokens.Create(user.UserId, user.Email, user.FullName, me.Roles, me.OperatorId, user.PasswordHash);
        return new AuthResponse(token, expires, me);
    }

    private async Task<MeResponse> ToMeAsync(AppUser user, CancellationToken ct)
    {
        var roles = user.AppUserRoles.Select(r => r.RoleCode).OrderBy(r => r).ToList();
        var operatorId = await db.OperatorMembers.Where(m => m.UserId == user.UserId)
            .Select(m => (long?)m.OperatorId).FirstOrDefaultAsync(ct);
        var operatorOnboardingPending = operatorId is null && user.PartyId is { } partyId
            && await db.PartnerRoles.AnyAsync(r => r.PartyId == partyId
                && r.RoleType == PartnerRoleTypes.Farmer && r.ValidTo == null && r.Status != "Revoked", ct);
        var customerProfileRequired = !operatorOnboardingPending
            && roles.Count == 1 && roles[0] == Roles.Customer && user.CustomerProfileCompletedAt is null;
        return new MeResponse(user.UserId, user.Email, user.FullName, user.Phone, user.Status, roles, operatorId, customerProfileRequired, operatorOnboardingPending);
    }
}
