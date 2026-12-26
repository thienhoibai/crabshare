using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Contracts;

/// <summary>
/// Hợp đồng chưa đủ chữ ký của khoản góp không còn hiệu lực (hết hạn giữ chỗ, nhà đầu tư huỷ giữ chỗ, lô huỷ vì thiếu vốn) → Void.
/// Hợp đồng đã FullySigned giữ nguyên làm hồ sơ, trừ khi gọi với <c>includeFullySigned</c>.
/// Gọi BÊN TRONG transaction của module (đã khoá chuỗi audit).
/// </summary>
public static class ContractVoiding
{
    /// <param name="includeFullySigned">Huỷ cả bản đã đủ chữ ký, khi tiền của khoản góp chưa từng về nên hợp đồng không ràng buộc ai.</param>
    public static async Task<int> VoidUnsignedAsync(AppDbContext db, IAuditLog audit, IReadOnlyCollection<long> contributionIds,
        string reason, DateTimeOffset now, CancellationToken ct, bool includeFullySigned = false)
    {
        if (contributionIds.Count == 0) return 0;
        var contracts = await db.InvestmentContracts
            .Where(c => contributionIds.Contains(c.ContributionId)
                        && (c.Status == ContractStatuses.Draft || c.Status == ContractStatuses.OperatorSigned || c.Status == ContractStatuses.InvestorSigned
                            || (includeFullySigned && c.Status == ContractStatuses.FullySigned)))
            .ToListAsync(ct);
        foreach (var contract in contracts)
        {
            var before = contract.Status;
            contract.Status = ContractStatuses.Void;
            contract.UpdatedAt = now;
            await audit.WriteAsync("investment_contract", contract.ContractRecordId, "void", new { status = before },
                new { status = contract.Status, reason, contract.ContributionId }, now, ct);
        }
        return contracts.Count;
    }
}
