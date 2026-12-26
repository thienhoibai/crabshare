using System.Text.RegularExpressions;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Accounts;

/// <summary>
/// Một số CCCD chỉ thuộc một tài khoản nhà đầu tư; mọi nơi nhận số CCCD của nhà đầu tư đều đi qua đây.
/// Số đầy đủ chỉ sống trong bộ nhớ lúc xử lý: CSDL giữ mã băm có khoá và 4 số cuối, không đưa số vào log, audit hay câu báo lỗi.
/// Trừ <see cref="Normalize"/>, các hàm nhận số đã qua <see cref="Normalize"/>.
/// </summary>
public static class InvestorIdNumbers
{
    private const string UniqueIndex = "ux_investor_id_number_digest";

    /// <summary>Số định danh 12 chữ số đã bỏ khoảng trắng hai đầu; null nếu không đúng dạng (kể cả CMND 9 số).</summary>
    public static string? Normalize(string? idNumber)
        => VnTaxRules.Is12DigitPersonalTaxId(idNumber) ? idNumber!.Trim() : null;

    /// <summary>Tài khoản nhà đầu tư đang giữ số này, kể cả tài khoản bị khoá.</summary>
    public static Task<long?> OwnerIdAsync(AppDbContext db, string idNumber, CancellationToken ct)
    {
        var digest = PartyDirectory.RelatedIdDigest(db, idNumber);
        return db.Investors.Where(i => i.IdNumberDigest == digest).Select(i => (long?)i.UserId).SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// Lý do không gắn được số này cho <paramref name="investor"/>; null là gắn được.
    /// Gọi trong transaction đã khoá chuỗi audit, để hai tài khoản nộp cùng một số được xét lần lượt.
    /// </summary>
    public static async Task<AppException?> FindConflictAsync(AppDbContext db, Investor investor, string idNumber, CancellationToken ct)
    {
        // Đổi số phải qua Admin xem giấy tờ và gỡ số cũ. Xét trước phần trùng để không lộ số mới đã có tài khoản khác dùng hay chưa.
        if (investor.IdNumberDigest is { } current && current != PartyDirectory.RelatedIdDigest(db, idNumber))
            return new BusinessRuleException("kyc.id_number_changed",
                "Số CCCD này khác số đã xác minh trước đó của tài khoản. Hãy liên hệ hỗ trợ để đổi giấy tờ.");
        if (await OwnerIdAsync(db, idNumber, ct) is { } owner && owner != investor.UserId) return AlreadyUsed();
        // Người nuôi không được góp vốn (quyết định 2026-12-06): mã số thuế hộ nuôi 12 số chính là số định danh của chủ hộ.
        return await db.Operators.AnyAsync(o => o.Status == "Approved" && o.TaxCode == idNumber, ct)
            ? new BusinessRuleException("kyc.id_belongs_to_operator",
                "Giấy tờ này thuộc một người nuôi trên CrabShare. Người nuôi không được góp vốn đầu tư.")
            : null;
    }

    /// <summary>Gắn số cho nhà đầu tư. Chỉ gọi khi danh tính đã được chấp nhận: gắn sớm hơn thì người lạ khoá được số của người khác.</summary>
    public static void Assign(AppDbContext db, Investor investor, string idNumber)
    {
        investor.IdNumberDigest = PartyDirectory.RelatedIdDigest(db, idNumber);
        investor.IdNumberLast4 = idNumber[^4..];
    }

    /// <summary>
    /// Lý do của Quản trị ghi nguyên văn vào audit_log, bảng chỉ thêm và được băm chuỗi: số lọt vào đó thì không gỡ được nữa.
    /// Vì vậy lý do chứa số phải bị từ chối trước khi ghi, kể cả khi số được viết cách bằng khoảng trắng, dấu chấm hay gạch nối.
    /// </summary>
    public static bool AppearsIn(string reason, string idNumber) => Squash(reason).Contains(idNumber, StringComparison.Ordinal);

    /// <summary>Như <see cref="AppearsIn"/> khi chỉ còn mã băm: thử mọi đoạn 12 chữ số, nên số tham chiếu khác không bị chặn nhầm.</summary>
    public static bool HeldNumberAppearsIn(AppDbContext db, string reason, string digest)
        => Regex.Matches(Squash(reason), "[0-9]{12,}").Any(run => Enumerable.Range(0, run.Length - 11)
            .Any(start => PartyDirectory.RelatedIdDigest(db, run.Value.Substring(start, 12)) == digest));

    private static string Squash(string text) => Regex.Replace(text, @"[\s.\p{Pd}]", "");

    public static AppException InReason() => new BusinessRuleException("kyc.reason_contains_id_number", "Lý do không được chứa số CCCD.");

    public static AppException AlreadyUsed() => new ConflictException("kyc.id_already_used",
        "Giấy tờ này đã được dùng cho một tài khoản nhà đầu tư. Hãy đăng nhập tài khoản đó hoặc liên hệ hỗ trợ.");

    /// <summary>CSDL báo số này vừa được tài khoản khác nhận.</summary>
    public static bool IsAlreadyUsed(DbUpdateException e)
        => e.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains(UniqueIndex);
}
