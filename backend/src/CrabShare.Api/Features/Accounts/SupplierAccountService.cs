using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Accounts;

/// <param name="AccountNo">Hộ nuôi chỉ thấy bốn số cuối; Admin thấy đủ để đối chiếu.</param>
/// <param name="State">Pending (chờ Admin xác minh), Verified, Rejected.</param>
/// <param name="NameMatches">Tên chủ tài khoản trùng tên nhà cung cấp hoặc người đại diện. Không trùng thì Admin phải ghi căn cứ khi xác minh.</param>
public sealed record SupplierAccountView(long PayoutAccountId, string BankCode, string AccountNo, string AccountHolderName,
    string State, bool NameMatches, string? ReviewNote, DateTimeOffset UpdatedAt);

/// <param name="Verified">Tài khoản đang dùng để nhận tiền cua.</param>
/// <param name="Proposed">Tài khoản vừa khai, chờ Admin xác minh hoặc đã bị từ chối. Tài khoản cũ vẫn dùng cho tới khi tài khoản mới được xác minh.</param>
public sealed record SupplierAccountResponse(long PartyId, string SupplierName, string? Representative,
    SupplierAccountView? Verified, SupplierAccountView? Proposed);

public sealed class SupplierAccountReviewRequest
{
    /// <summary>Tài khoản Admin đang xem, để không duyệt nhầm khi hộ nuôi vừa khai lại số khác.</summary>
    [Range(1, long.MaxValue, ErrorMessage = "Thiếu tài khoản cần xét.")] public long PayoutAccountId { get; set; }
    [StringLength(300, ErrorMessage = "Ghi chú tối đa 300 ký tự.")] public string? Note { get; set; }
}

/// <summary>
/// Tài khoản nhận tiền của nhà cung cấp cua (V117): chủ hộ nuôi khai theo Lô, Admin xác minh, nền tảng trả tiền cua thẳng vào đó.
/// </summary>
public sealed class SupplierAccountService(AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock)
{
    public const string Pending = "Pending", Verified = "Verified", Rejected = "Rejected";

    // ---------- Hộ nuôi ----------

    public async Task<SupplierAccountResponse> GetForBatchAsync(string batchCode, CancellationToken ct)
    {
        var (_, party) = await BatchSupplierAsync(batchCode, ownerOnly: false, ct);
        return await DescribeAsync(party, mask: true, ct);
    }

    public Task<SupplierAccountResponse> DeclareForBatchAsync(string batchCode, PayoutAccountRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (batch, party) = await BatchSupplierAsync(batchCode, ownerOnly: true, ct);
            var bankCode = req.BankCode.Trim().ToUpperInvariant();
            var holder = req.AccountHolderName.Trim();
            var accounts = await db.PayoutAccounts.Where(a => a.OwnerPartyId == party.PartyId).ToListAsync(ct);
            var digest = db.PayoutProtection.Digest(bankCode, req.AccountNo);
            var existing = await db.PayoutAccounts.SingleOrDefaultAsync(a => a.AccountNoDigest == digest, ct);
            if (existing is not null && !accounts.Contains(existing))
            {
                // Số chưa được xác minh của một nhà cung cấp khác không giữ chỗ được.
                if (existing.OwnerPartyId is null || existing.NameMatchStatus == "Matched" ||
                    await db.PaymentInstructions.AnyAsync(p => p.PayoutAccountId == existing.UserRecordId, ct))
                    throw new ConflictException("supplier_account.taken",
                        "Số tài khoản này đang thuộc người khác trên CrabShare. Nhập đúng tài khoản của nhà cung cấp.");
                db.PayoutAccounts.Remove(existing);
                existing = null;
            }
            if (existing is not null && !LegalNames.Match(existing.AccountHolderName, holder) &&
                (existing.Status == "Active" || await db.PaymentInstructions.AnyAsync(p => p.PayoutAccountId == existing.UserRecordId, ct)))
                throw new ConflictException("supplier_account.holder_immutable",
                    $"Tài khoản này đã được dùng với tên {existing.AccountHolderName}, không đổi tên người nhận được.");

            var now = AuditChain.Timestamp(clock.GetUtcNow());
            foreach (var old in accounts.Where(a => a != existing && a.Status == "Locked"))
            {
                old.Status = "Closed";
                old.UpdatedAt = now;
            }
            // Khai lại đúng tài khoản đang dùng thì chỉ bỏ các đề nghị đổi còn treo.
            if (existing is { Status: "Active" })
            {
                await db.SaveChangesAsync(ct);
                return await DescribeAsync(party, mask: true, ct);
            }
            await db.SaveChangesAsync(ct);
            var account = existing ?? new PayoutAccount { OwnerPartyId = party.PartyId, BankCode = bankCode, AccountNo = req.AccountNo, CreatedAt = now };
            if (existing is null) db.PayoutAccounts.Add(account);
            account.AccountHolderName = holder;
            account.Status = "Locked";
            account.NameMatchStatus = "Pending";
            account.ReviewNote = null;
            account.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("supplier_account", account.UserRecordId, "declare", null,
                new { party.PartyId, batch.BatchCode, account.BankCode, state = Pending }, now, ct);
            return await DescribeAsync(party, mask: true, ct);
        }, ct, IsolationLevel.Serializable);

    // ---------- Admin ----------

    public async Task<SupplierAccountResponse> GetForPartyAsync(long partyId, CancellationToken ct)
        => await DescribeAsync(await PartyAsync(partyId, ct), mask: false, ct);

    public Task<SupplierAccountResponse> ReviewAsync(long partyId, SupplierAccountReviewRequest req, bool verify, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var party = await PartyAsync(partyId, ct);
            var accounts = await db.PayoutAccounts.Where(a => a.OwnerPartyId == partyId && a.Status != "Closed").ToListAsync(ct);
            var account = accounts.SingleOrDefault(a => a.UserRecordId == req.PayoutAccountId && a.Status == "Locked")
                ?? throw new ConflictException("supplier_account.changed", "Tài khoản này vừa được thay đổi. Vui lòng tải lại rồi xem lại số mới.");
            var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
            if (!verify && note is null)
                throw new BusinessRuleException("supplier_account.reason_required", "Từ chối phải có lý do để hộ nuôi khai lại cho đúng.");
            if (verify && note is null && !NameMatches(party, account))
                throw new BusinessRuleException("supplier_account.note_required",
                    "Tên chủ tài khoản khác tên nhà cung cấp. Ghi rõ căn cứ xác minh, ví dụ đã gọi điện hỏi vựa.");

            var now = AuditChain.Timestamp(clock.GetUtcNow());
            var before = new { state = StateOf(account) };
            if (verify)
            {
                foreach (var old in accounts.Where(a => a != account))
                {
                    old.Status = "Closed";
                    old.UpdatedAt = now;
                }
                await db.SaveChangesAsync(ct);
                account.Status = "Active";
            }
            account.NameMatchStatus = verify ? "Matched" : "Mismatched";
            account.ReviewNote = note;
            account.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("supplier_account", account.UserRecordId, verify ? "verify" : "reject", before,
                new { partyId, account.BankCode, state = StateOf(account), note }, now, ct);
            return await DescribeAsync(party, mask: false, ct);
        }, ct, IsolationLevel.Serializable);

    // ---------- Dùng chung ----------

    /// <summary>Verified nếu đã có tài khoản dùng được; nếu không thì trạng thái của tài khoản vừa khai; null khi chưa khai.</summary>
    internal static async Task<string?> StateForPartyAsync(AppDbContext db, long partyId, CancellationToken ct)
    {
        var accounts = await db.PayoutAccounts.AsNoTracking().Where(a => a.OwnerPartyId == partyId && a.Status != "Closed")
            .OrderByDescending(a => a.UpdatedAt).Select(a => new { a.Status, a.NameMatchStatus }).ToListAsync(ct);
        return accounts.Any(a => a.Status == "Active") ? Verified
            : accounts.Count == 0 ? null
            : accounts[0].NameMatchStatus == "Mismatched" ? Rejected : Pending;
    }

    private static string StateOf(PayoutAccount a) => a.Status == "Active" ? Verified : a.NameMatchStatus == "Mismatched" ? Rejected : Pending;

    private static bool NameMatches(Party party, PayoutAccount account)
        => LegalNames.Match(party.LegalName, account.AccountHolderName) || LegalNames.Match(party.Representative ?? "", account.AccountHolderName);

    internal static string Mask(string accountNo) => accountNo.Length > 4 ? "••••" + accountNo[^4..] : accountNo;

    private async Task<SupplierAccountResponse> DescribeAsync(Party party, bool mask, CancellationToken ct)
    {
        var accounts = await db.PayoutAccounts.AsNoTracking().Where(a => a.OwnerPartyId == party.PartyId && a.Status != "Closed")
            .OrderByDescending(a => a.UpdatedAt).ThenByDescending(a => a.UserRecordId).ToListAsync(ct);
        SupplierAccountView? View(PayoutAccount? a) => a is null ? null : new(a.UserRecordId, a.BankCode, mask ? Mask(a.AccountNo) : a.AccountNo,
            a.AccountHolderName, StateOf(a), NameMatches(party, a), a.ReviewNote, a.UpdatedAt);
        return new(party.PartyId, party.LegalName, party.Representative,
            View(accounts.FirstOrDefault(a => a.Status == "Active")), View(accounts.FirstOrDefault(a => a.Status == "Locked")));
    }

    private async Task<Party> PartyAsync(long partyId, CancellationToken ct)
        => await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.PartyId == partyId, ct)
           ?? throw new NotFoundException("party.not_found", "Không tìm thấy đối tác.");

    private async Task<(Batch Batch, Party Party)> BatchSupplierAsync(string batchCode, bool ownerOnly, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        if (!await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId
                && (!ownerOnly || m.MemberRole == "Owner") && m.User.Status == "Active", ct))
            throw new ForbiddenException("supplier_account.owner_only", "Chỉ chủ hộ nuôi của Lô khai được tài khoản nhà cung cấp.");
        if (batch.SupplierPartyId is not { } supplierId)
            throw new BusinessRuleException("supplier_account.supplier_required", "Lưu tên và số điện thoại nhà cung cấp trước khi khai tài khoản.");
        return (batch, await PartyAsync(supplierId, ct));
    }
}
