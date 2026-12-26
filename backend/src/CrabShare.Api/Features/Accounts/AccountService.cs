using System.Data;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Ekyc;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Accounts;

public sealed class AccountService(AppDbContext db, ICurrentUser me, IEkycProvider ekyc, TimeProvider clock)
{
    public async Task<KycStatusResponse> GetKycAsync(CancellationToken ct)
    {
        var investor = await GetInvestorAsync(tracking: false, ct);
        var check = await db.KycChecks.AsNoTracking()
            .Where(c => c.UserId == investor.UserId && c.CheckType == "EkycIdFace")
            .OrderByDescending(c => c.CheckedAt).ThenByDescending(c => c.UserRecordId)
            .FirstOrDefaultAsync(ct);
        return ToResponse(investor, check);
    }

    public async Task<KycStatusResponse> VerifyIdentityAsync(EkycRequest req, CancellationToken ct)
    {
        if (!req.Consent)
            throw BadRequest("kyc.consent_required", "Bạn cần đồng ý xác minh danh tính trước khi gửi ảnh.");

        ValidateImage(req.IdCardFront);
        ValidateImage(req.IdCardBack);
        ValidateImage(req.Selfie);
        var investor = await GetInvestorAsync(tracking: false, ct);
        var isOperator = me.IsInRole(Roles.OperatorMember)
            || await db.AppUserRoles.AnyAsync(r => r.UserId == investor.UserId && r.RoleCode == Roles.OperatorMember, ct)
            || await db.OperatorMembers.AnyAsync(m => m.UserId == investor.UserId, ct);
        var partyType = investor.User.PartyId is { } pid
            ? await db.Parties.AsNoTracking().Where(p => p.PartyId == pid).Select(p => p.PartyType).SingleOrDefaultAsync(ct)
            : null;
        if (isOperator || (partyType is not null && partyType != "Individual") || investor.InvestorKind != "Individual")
            throw new BusinessRuleException("kyc.individual_only", "Chỉ tài khoản cá nhân (Nhà đầu tư) mới thực hiện eKYC CCCD.");
        RequireCanVerify(investor);
        var expectedName = await VerificationNameAsync(investor, ct);
        var consentAt = UtcNow();

        // Không dùng IFileStorage, không lưu tên file, ảnh, FullNameOnCard hoặc số CCCD đầy đủ vào CSDL/log.
        await using var front = req.IdCardFront!.OpenReadStream();
        await using var back = req.IdCardBack!.OpenReadStream();
        await using var selfie = req.Selfie!.OpenReadStream();
        await ValidateImageHeaderAsync(front, req.IdCardFront.ContentType, ct);
        await ValidateImageHeaderAsync(back, req.IdCardBack.ContentType, ct);
        await ValidateImageHeaderAsync(selfie, req.Selfie.ContentType, ct);
        // Gọi provider một lần, ngoài transaction và ngoài vòng retry của SQL Server.
        var result = await ekyc.VerifyAsync(front, back, selfie, expectedName, ct);
        var idNumber = InvestorIdNumbers.Normalize(result.IdNumber);
        var cardFailure = !result.Passed ? result.FailureReason ?? "Xác minh danh tính không đạt."
            : string.IsNullOrWhiteSpace(result.FullNameOnCard) ? "Chưa có tên trên giấy tờ từ nhà cung cấp để đối chiếu hồ sơ."
            : !LegalNames.Match(expectedName, result.FullNameOnCard) ? "Họ tên trên giấy tờ không khớp tên pháp lý trong hồ sơ."
            : idNumber is null ? "Không đọc được số CCCD 12 chữ số trên giấy tờ."
            : null;
        var checkedAt = UtcNow();

        (KycStatusResponse Response, AppException? Refusal) saved;
        try { saved = await SaveAsync(alreadyUsed: false); }
        catch (DbUpdateException e) when (InvestorIdNumbers.IsAlreadyUsed(e)) { saved = await SaveAsync(alreadyUsed: true); }
        // Lần kiểm không đạt đã được lưu; giờ mới báo lỗi cho người dùng.
        return saved.Refusal is null ? saved.Response : throw saved.Refusal;

        Task<(KycStatusResponse, AppException?)> SaveAsync(bool alreadyUsed) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Một lần retry bắt đầu với dữ liệu đọc lại từ DB, không giữ entity của lần bị rollback.
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var previousHash = await AuditChain.LockAndReadTailAsync(db, ct);
            var current = await GetInvestorAsync(tracking: true, ct);
            RequireCanVerify(current);
            if (await VerificationNameAsync(current, ct) != expectedName)
                throw new ConflictException("kyc.profile_changed", "Tên trong hồ sơ đã thay đổi. Vui lòng xác minh lại.");
            var oldValue = AuditChain.Snapshot(new { current.VerificationStatus, current.VerifiedAt, HasIdNumber = current.IdNumberDigest != null });

            // Thẻ không đạt thì không xét trùng: người cầm thẻ của người khác không dò được số đó đã có tài khoản hay chưa.
            var refusal = cardFailure is not null ? null
                : alreadyUsed ? InvestorIdNumbers.AlreadyUsed()
                : await InvestorIdNumbers.FindConflictAsync(db, current, idNumber!, ct);
            var failureReason = cardFailure ?? refusal?.Message;
            var passed = failureReason is null;

            // Người đã xác minh từ trước mà lần này không đạt thì giữ nguyên trạng thái: các khoản đã góp không bị ảnh hưởng.
            if (passed || current.VerificationStatus != "Verified")
            {
                current.VerificationStatus = passed ? "Verified" : "Rejected";
                current.VerifiedAt = passed ? checkedAt : null;
                var party = await db.Parties.SingleOrDefaultAsync(p => p.PartyId == current.User.PartyId, ct);
                if (party is { PartyType: "Individual" })
                {
                    party.VerificationStatus = current.VerificationStatus;
                    party.VerifiedAt = current.VerifiedAt;
                    party.VerifiedBy = null;
                    party.RejectReason = failureReason is null ? null : Truncate(failureReason, 300);
                    party.UpdatedAt = checkedAt;
                }
            }
            if (passed) InvestorIdNumbers.Assign(db, current, idNumber!);
            var check = new KycCheck
            {
                UserId = current.UserId,
                CheckType = "EkycIdFace",
                ProviderRef = result.ProviderReference,
                ConsentAt = consentAt,
                Result = passed ? "Passed" : "Failed",
                FailureReason = failureReason is null ? null : Truncate(failureReason, 300),
                CheckedAt = checkedAt,
                CreatedAt = checkedAt,
            };
            db.KycChecks.Add(check);

            var newValue = AuditChain.Snapshot(new
            {
                current.VerificationStatus,
                current.VerifiedAt,
                check.Result,
                check.ProviderRef,
                HasIdNumber = current.IdNumberDigest != null,
            });
            AppendAudit(current.UserId, oldValue, newValue, checkedAt, previousHash);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return (ToResponse(current, check), refusal);
        });
    }

    private async Task<string> VerificationNameAsync(Investor investor, CancellationToken ct)
    {
        var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.PartyId == investor.User.PartyId, ct);
        return party is { PartyType: "Individual" } ? party.LegalName : investor.User.FullName;
    }

    private async Task<Investor> GetInvestorAsync(bool tracking, CancellationToken ct)
    {
        if (!me.IsInRole(Roles.Investor))
            throw new ForbiddenException("auth.investor_only", "Chỉ nhà đầu tư mới có thể xác minh danh tính.");

        var query = db.Investors.Include(i => i.User).AsQueryable();
        if (!tracking) query = query.AsNoTracking();
        var investor = await query.SingleOrDefaultAsync(i => i.UserId == me.UserId, ct)
                       ?? throw new NotFoundException("kyc.investor_not_found", "Không tìm thấy hồ sơ nhà đầu tư.");
        if (investor.User.Status == "Locked")
            throw new ForbiddenException("auth.locked", "Tài khoản đã bị khoá.");
        return investor;
    }

    /// <summary>Đã xác minh nhưng chưa có số CCCD (xác minh trước khi hệ thống ghi nhận số này) thì được xác minh lại.</summary>
    private static bool NeedsIdNumber(Investor investor)
        => investor is { VerificationStatus: "Verified", IdNumberDigest: null };

    private static void RequireCanVerify(Investor investor)
    {
        if (investor.VerificationStatus == "Verified" && !NeedsIdNumber(investor))
            throw new ConflictException("kyc.already_verified", "Danh tính của bạn đã được xác minh.");
    }

    private static void ValidateImage(IFormFile? image)
    {
        if (image is null || image.Length == 0)
            throw BadRequest("kyc.image_required", "Cần gửi đủ ảnh CCCD mặt trước, mặt sau và ảnh khuôn mặt.");
        if (image.Length > EkycUploadLimits.MaxImageBytes)
            throw BadRequest("kyc.image_too_large", "Mỗi ảnh xác minh không được vượt quá 5 MB.");
        if (image.ContentType is not ("image/jpeg" or "image/png" or "image/webp"))
            throw BadRequest("kyc.image_format", "Ảnh xác minh phải có định dạng JPEG, PNG hoặc WebP.");
    }

    private static async Task ValidateImageHeaderAsync(Stream image, string contentType, CancellationToken ct)
    {
        var header = new byte[12];
        var length = await image.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        var matches = contentType switch
        {
            "image/jpeg" => length >= 3 && header[0] == 0xff && header[1] == 0xd8 && header[2] == 0xff,
            "image/png" => length >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "image/webp" => length == 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false,
        };
        if (!matches)
            throw BadRequest("kyc.image_format", "Nội dung ảnh không khớp định dạng JPEG, PNG hoặc WebP.");
        image.Position = 0;
    }

    private void AppendAudit(long userId, string oldValue, string newValue, DateTimeOffset now, string? previousHash)
    {
        var audit = new AuditLog
        {
            EntityType = "Investor",
            EntityId = userId,
            ActionType = "VerifyIdentity",
            OldValue = oldValue,
            NewValue = newValue,
            ActorUserId = userId,
            OccurredAt = now,
            PrevHash = previousHash,
        };
        audit.RowHash = AuditChain.Hash(audit);
        db.AuditLogs.Add(audit);
    }

    private static AppException BadRequest(string code, string message)
        => new(StatusCodes.Status400BadRequest, code, message);

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    // SQL dùng DATETIMEOFFSET(3). Băm timestamp ở cùng độ chính xác để đọc lại vẫn khớp audit.
    private DateTimeOffset UtcNow() => AuditChain.Timestamp(clock.GetUtcNow());

    private static KycStatusResponse ToResponse(Investor investor, KycCheck? check)
        => new(investor.VerificationStatus, investor.VerifiedAt, check is null ? null : new(
            check.UserRecordId, check.CheckType, check.Result, check.ProviderRef,
            check.ConsentAt, check.CheckedAt, check.FailureReason), NeedsIdNumber(investor));
}
