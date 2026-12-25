using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Accounts;

public sealed class AdminAccountService(AppDbContext db, ICurrentUser me, TimeProvider clock)
{
    public async Task<PagedResult<AdminUserResponse>> ListUsersAsync(AdminUserQuery filter, PageQuery paging, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var query = db.AppUsers.AsNoTracking();
        if (filter.Role is not null) query = query.Where(u => u.AppUserRoles.Any(r => r.RoleCode == filter.Role));
        if (filter.Status is not null) query = query.Where(u => u.Status == filter.Status);
        foreach (var (word, code) in PagingExtensions.Words(filter.Q))
        {
            var id = PagingExtensions.AsId(code);
            query = query.Where(u => u.UserId == id || EF.Functions.Collate(u.FullName, PagingExtensions.NoAccent).Contains(word) || u.Email.Contains(code) || (u.Phone != null && u.Phone.Contains(code)));
        }
        return await query.OrderByDescending(u => u.UserId).Select(u => new AdminUserResponse(u.UserId, u.FullName, u.Email, u.Phone,
            u.Status, u.AppUserRoles.OrderBy(r => r.RoleCode).Select(r => r.RoleCode).ToList(),
            u.Investor == null ? null : u.Investor.VerificationStatus, u.Investor == null ? null : u.Investor.IdNumberLast4, u.CreatedAt, u.LastLoginAt)).ToPagedAsync(paging, ct);
    }

    public async Task<AdminUserDetailResponse> GetUserAsync(long id, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var user = await db.AppUsers.AsNoTracking().Include(u => u.AppUserRoles).Include(u => u.Investor)
            .SingleOrDefaultAsync(u => u.UserId == id, ct) ?? throw MissingUser();
        var checks = await db.KycChecks.AsNoTracking().Include(c => c.User).ThenInclude(u => u.Investor)
            .Where(c => c.UserId == id).OrderByDescending(c => c.CheckedAt).ThenByDescending(c => c.UserRecordId).ToListAsync(ct);
        var latestId = checks.FirstOrDefault(c => c.CheckType == "EkycIdFace")?.UserRecordId;
        return new(User(user), user.Investor?.VerifiedAt, checks.Select(c => Check(c, latestId)).ToList());
    }

    public async Task<PagedResult<AdminKycResponse>> ListChecksAsync(AdminKycQuery filter, PageQuery paging, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var query = db.KycChecks.AsNoTracking();
        if (filter.Result is not null) query = query.Where(c => c.Result == filter.Result);
        if (filter.CheckType is not null) query = query.Where(c => c.CheckType == filter.CheckType);
        query = query.InDays(filter, c => c.CheckedAt);
        foreach (var (word, code) in filter.Words())
        {
            var id = PagingExtensions.AsId(code);
            query = query.Where(c => c.UserId == id || EF.Functions.Collate(c.User.FullName, PagingExtensions.NoAccent).Contains(word) || c.User.Email.Contains(code) || (c.User.Phone != null && c.User.Phone.Contains(code)));
        }
        return await query.OrderByDescending(c => c.CheckedAt).ThenByDescending(c => c.UserRecordId)
            .Select(c => new AdminKycResponse(c.UserRecordId, c.UserId, c.User.FullName, c.User.Email, c.CheckType, c.Result,
                c.ProviderRef, c.ConsentAt, c.CheckedAt, c.FailureReason, c.ReviewedBy,
                c.UserId != me.UserId && c.CheckType == "EkycIdFace" && c.Result == "Failed" && c.ConsentAt != null && c.User.Status == "Active"
                && c.User.Investor != null && (c.User.Investor.VerificationStatus != "Verified" || c.User.Investor.IdNumberDigest == null)
                && c.UserRecordId == db.KycChecks.Where(k => k.UserId == c.UserId && k.CheckType == "EkycIdFace")
                    .OrderByDescending(k => k.CheckedAt).ThenByDescending(k => k.UserRecordId).Select(k => k.UserRecordId).First()))
            .ToPagedAsync(paging, ct);
    }

    public Task<AdminUserResponse> SetLockedAsync(long id, bool locked, string reason, CancellationToken ct)
        => TransactionAsync(async previousHash =>
        {
            await RequireAdminAsync(ct);
            if (id == me.UserId) throw new ForbiddenException("users.cannot_lock_self", "Không thể khoá hoặc mở khoá chính tài khoản đang quản trị.");
            var user = await db.AppUsers.FromSqlInterpolated($"SELECT * FROM dbo.app_user WITH (UPDLOCK, HOLDLOCK) WHERE user_id = {id}")
                .Include(u => u.AppUserRoles).Include(u => u.Investor).SingleOrDefaultAsync(ct) ?? throw MissingUser();
            if (locked == (user.Status == "Locked"))
                throw new ConflictException("users.status_changed", "Trạng thái tài khoản đã thay đổi. Vui lòng tải lại.");
            var old = AuditChain.Snapshot(new { user.Status });
            var target = "Locked";
            if (!locked)
            {
                // Khôi phục PendingVerification nếu lần khoá trước bắt đầu từ trạng thái này.
                var previous = await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == "AppUser" && a.EntityId == id && a.ActionType == "LockUser")
                    .OrderByDescending(a => a.AuditId).Select(a => a.OldValue).FirstOrDefaultAsync(ct);
                if (previous is not null)
                {
                    using var snapshot = JsonDocument.Parse(previous);
                    var root = snapshot.RootElement;
                    var status = root.TryGetProperty("status", out var currentStatus) ? currentStatus : root.GetProperty("Status");
                    target = status.GetString() == "PendingVerification" ? "PendingVerification" : "Active";
                }
                else target = "Active";
            }
            var now = Now();
            user.Status = target; user.UpdatedAt = now;
            AppendAudit("AppUser", id, locked ? "LockUser" : "UnlockUser", old, AuditChain.Snapshot(new { user.Status, Reason = reason.Trim() }), now, previousHash);
            await db.SaveChangesAsync(ct);
            return User(user);
        }, ct);

    /// <summary>Duyệt ngoại lệ cũng gắn số CCCD, nếu không thì tài khoản bị từ chối vì trùng lọt qua được lối này.</summary>
    public async Task<AdminKycResponse> ApproveExceptionAsync(long id, string idNumber, string reason, CancellationToken ct)
    {
        var number = InvestorIdNumbers.Normalize(idNumber)!; // DTO đã kiểm dạng
        try { return await ApproveAsync(); }
        catch (DbUpdateException e) when (InvestorIdNumbers.IsAlreadyUsed(e)) { throw InvestorIdNumbers.AlreadyUsed(); }

        Task<AdminKycResponse> ApproveAsync() => TransactionAsync(async previousHash =>
        {
            await RequireAdminAsync(ct);
            if (InvestorIdNumbers.AppearsIn(reason, number)) throw InvestorIdNumbers.InReason();
            var candidate = await db.KycChecks.AsNoTracking().SingleOrDefaultAsync(c => c.UserRecordId == id, ct)
                ?? throw new NotFoundException("kyc.check_not_found", "Không tìm thấy lần xác minh.");
            if (candidate.UserId == me.UserId) throw new ForbiddenException("kyc.cannot_approve_self", "Không được tự duyệt ngoại lệ danh tính của mình.");
            if (candidate.CheckType != "EkycIdFace") throw InvalidCheck();
            var investor = await db.Investors.FromSqlInterpolated($"SELECT * FROM dbo.investor WITH (UPDLOCK, HOLDLOCK) WHERE user_id = {candidate.UserId}")
                .Include(i => i.User).SingleOrDefaultAsync(ct) ?? throw InvalidCheck();
            var checks = await db.KycChecks.Include(c => c.User).Where(c => c.UserId == candidate.UserId && c.CheckType == "EkycIdFace")
                .OrderByDescending(c => c.CheckedAt).ThenByDescending(c => c.UserRecordId).ToListAsync(ct);
            var check = checks.First();
            if (check.UserRecordId != id || check.Result != "Failed" || check.ConsentAt is null || HasProvenIdentity(investor) || investor.User.Status != "Active")
                throw InvalidCheck();
            if (await db.AppUserRoles.AnyAsync(r => r.UserId == candidate.UserId && r.RoleCode == Roles.OperatorMember, ct)
                || await db.OperatorMembers.AnyAsync(m => m.UserId == candidate.UserId, ct))
                throw new BusinessRuleException("kyc.individual_only", "Chỉ tài khoản cá nhân (Nhà đầu tư) mới thực hiện eKYC CCCD.");
            var party = await db.Parties.SingleOrDefaultAsync(p => p.PartyId == investor.User.PartyId, ct);
            if (party is not null && party.PartyType != "Individual")
                throw new BusinessRuleException("kyc.individual_only", "Chỉ tài khoản cá nhân (Nhà đầu tư) mới thực hiện eKYC CCCD.");
            if (await InvestorIdNumbers.FindConflictAsync(db, investor, number, ct) is { } conflict) throw conflict;
            var old = AuditChain.Snapshot(new { check.Result, check.ReviewedBy, investor.VerificationStatus, investor.VerifiedAt, HasIdNumber = investor.IdNumberDigest != null });
            var now = Now();
            InvestorIdNumbers.Assign(db, investor, number);
            check.Result = "ExceptionApproved"; check.ReviewedBy = me.UserId;
            investor.VerificationStatus = "Verified"; investor.VerifiedAt = now;
            if (party is { PartyType: "Individual" })
            {
                party.VerificationStatus = "Verified";
                party.VerifiedAt = now;
                party.VerifiedBy = me.UserId;
                party.RejectReason = null;
                party.UpdatedAt = now;
            }
            AppendAudit("KycCheck", id, "ApproveKycException", old,
                AuditChain.Snapshot(new { check.Result, check.ReviewedBy, investor.VerificationStatus, investor.VerifiedAt, HasIdNumber = true, Reason = reason.Trim() }), now, previousHash);
            await db.SaveChangesAsync(ct);
            return Check(check, check.UserRecordId);
        }, ct);
    }

    /// <summary>Tìm cả tài khoản bị khoá: tài khoản đó vẫn giữ số.</summary>
    public async Task<AdminUserResponse> FindByIdNumberAsync(string idNumber, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var owner = await InvestorIdNumbers.OwnerIdAsync(db, InvestorIdNumbers.Normalize(idNumber)!, ct)
            ?? throw new NotFoundException("kyc.id_number_not_found", "Không tìm thấy tài khoản nhà đầu tư nào đang giữ số CCCD này.");
        return User(await db.AppUsers.AsNoTracking().Include(u => u.AppUserRoles).Include(u => u.Investor)
            .SingleAsync(u => u.UserId == owner, ct));
    }

    /// <summary>Gỡ số CCCD bị tranh chấp và đưa danh tính về chưa xác minh, như khi đổi tên pháp lý. Khoản đã góp giữ nguyên.</summary>
    public Task<AdminUserResponse> ReleaseIdNumberAsync(long userId, string reason, CancellationToken ct)
        => TransactionAsync(async previousHash =>
        {
            await RequireAdminAsync(ct);
            var investor = await db.Investors.FromSqlInterpolated($"SELECT * FROM dbo.investor WITH (UPDLOCK, HOLDLOCK) WHERE user_id = {userId}")
                .Include(i => i.User).ThenInclude(u => u.AppUserRoles).SingleOrDefaultAsync(ct) ?? throw MissingUser();
            if (investor.IdNumberDigest is null)
                throw new BusinessRuleException("kyc.id_number_missing", "Tài khoản này không giữ số CCCD nào.");
            if (InvestorIdNumbers.HeldNumberAppearsIn(db, reason, investor.IdNumberDigest)) throw InvestorIdNumbers.InReason();
            var old = AuditChain.Snapshot(new { investor.VerificationStatus, investor.VerifiedAt, HasIdNumber = true });
            var now = Now();
            investor.IdNumberDigest = null; investor.IdNumberLast4 = null;
            investor.VerificationStatus = "Unverified"; investor.VerifiedAt = null;
            var party = await db.Parties.SingleOrDefaultAsync(p => p.PartyId == investor.User.PartyId, ct);
            if (party is { PartyType: "Individual", VerificationStatus: "Verified" })
            {
                party.VerificationStatus = "Pending";
                party.VerifiedAt = null;
                party.VerifiedBy = null;
                party.UpdatedAt = now;
            }
            AppendAudit("Investor", userId, "ReleaseIdNumber", old,
                AuditChain.Snapshot(new { investor.VerificationStatus, investor.VerifiedAt, HasIdNumber = false, Reason = reason.Trim() }), now, previousHash);
            await db.SaveChangesAsync(ct);
            return User(investor.User);
        }, ct);

    private async Task RequireAdminAsync(CancellationToken ct)
    {
        if (!me.IsInRole(Roles.PlatformAdmin) || !await db.AppUsers.AnyAsync(u => u.UserId == me.UserId && u.Status == "Active"
            && u.AppUserRoles.Any(r => r.RoleCode == Roles.PlatformAdmin), ct))
            throw new ForbiddenException("users.admin_required", "Chỉ quản trị viên đang có quyền được quản lý người dùng và ngoại lệ KYC.");
    }
    private Task<T> TransactionAsync<T>(Func<string?, Task<T>> action, CancellationToken ct) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var previousHash = await AuditChain.LockAndReadTailAsync(db, ct);
        var value = await action(previousHash); await tx.CommitAsync(ct); return value;
    });
    private void AppendAudit(string entityType, long entityId, string action, string old, string next, DateTimeOffset now, string? previous)
    {
        var audit = new AuditLog { EntityType = entityType, EntityId = entityId, ActionType = action,
            OldValue = old, NewValue = next, ActorUserId = me.UserId, OccurredAt = now, PrevHash = previous };
        audit.RowHash = AuditChain.Hash(audit);
        db.AuditLogs.Add(audit);
    }
    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
    private AdminKycResponse Check(KycCheck c, long? latestId) => new(c.UserRecordId, c.UserId, c.User.FullName, c.User.Email,
        c.CheckType, c.Result, c.ProviderRef, c.ConsentAt, c.CheckedAt, c.FailureReason, c.ReviewedBy,
        c.UserId != me.UserId && c.CheckType == "EkycIdFace" && c.Result == "Failed" && c.ConsentAt != null && c.UserRecordId == latestId
        && c.User.Status == "Active" && c.User.Investor is { } investor && !HasProvenIdentity(investor));
    /// <summary>Đã xác minh và đã lưu số CCCD. Người xác minh từ trước khi hệ thống lưu số phải làm lại, nên lần làm lại bị lỗi vẫn duyệt ngoại lệ được.
    /// Câu truy vấn ở <see cref="ListChecksAsync"/> viết lại cùng điều kiện này.</summary>
    private static bool HasProvenIdentity(Investor investor) => investor.VerificationStatus == "Verified" && investor.IdNumberDigest is not null;
    private static AdminUserResponse User(AppUser u) => new(u.UserId, u.FullName, u.Email, u.Phone, u.Status,
        u.AppUserRoles.Select(r => r.RoleCode).Order().ToList(), u.Investor?.VerificationStatus, u.Investor?.IdNumberLast4, u.CreatedAt, u.LastLoginAt);
    private static NotFoundException MissingUser() => new("users.not_found", "Không tìm thấy người dùng.");
    private static BusinessRuleException InvalidCheck() => new("kyc.exception_not_allowed", "Chỉ được duyệt lần eKYC thất bại mới nhất, có đồng ý điều khoản, của nhà đầu tư đang hoạt động và chưa xác minh hoặc chưa có số CCCD.");
}
