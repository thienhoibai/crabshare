using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Contracts;

/// <summary>
/// Chia hợp đồng thành nhóm theo người xem: chờ tôi, chờ bên kia, đủ chữ ký. Lọc, số của tab, thứ tự sắp xếp và trường <c>group</c> của từng dòng
/// đều lấy từ đây, chạy trong SQL; web và mobile đọc <c>group</c>, không tự suy lại.
/// Lô cũ: bên nào chưa ký thì ký được ngay. Lô ký trước trả sau (có funding_policy_version): nhà đầu tư ký, chuyển tiền, rồi người nuôi ký;
/// khoản góp hết giờ giữ chỗ thì không ai còn việc để làm, hợp đồng nằm ở nhóm chờ bên kia tới khi job huỷ nó.
/// Bản ký tay đang chờ Admin đối chiếu: Lô ký trước trả sau thì cả hai bên thấy ở nhóm chờ bên kia; Lô cũ thì chỉ bên đã ký số thấy ở nhóm đó,
/// bên còn lại không thuộc nhóm nào. Hợp đồng huỷ không thuộc nhóm nào.
/// </summary>
public static class ContractGroups
{
    public const string AwaitingMe = "AwaitingMe";
    public const string AwaitingOther = "AwaitingOther";
    public const string Done = "Done";

    internal sealed class Row
    {
        public required InvestmentContract Contract { get; init; }
        public required string? Group { get; init; }
    }

    /// <param name="viewer">Bên đang xem: <see cref="ContractStatuses.Operator"/> hoặc <see cref="ContractStatuses.Investor"/>.</param>
    /// <param name="now">Giờ của lượt gọi, để biết khoản góp còn giữ chỗ hay không.</param>
    internal static IQueryable<Row> For(string viewer, IQueryable<InvestmentContract> contracts, DateTimeOffset now)
    {
        var investor = viewer == ContractStatuses.Investor;
        var iSigned = investor ? ContractStatuses.InvestorSigned : ContractStatuses.OperatorSigned;
        return contracts.Select(c => new Row
        {
            Contract = c,
            Group = c.Status == ContractStatuses.FullySigned ? Done
                : c.Status == ContractStatuses.Void ? null
                : c.SigningMethod != ContractStatuses.DigitalSignature
                    ? (c.Contribution.Batch.FundingPolicyVersion != null || c.Status == iSigned ? AwaitingOther : null)
                : c.Contribution.Batch.FundingPolicyVersion == null ? (c.Status == iSigned ? AwaitingOther : AwaitingMe)
                : c.Contribution.Status != "Confirmed" && !(c.Contribution.Status == "Reserved" && c.Contribution.ExpiresAt > now) ? AwaitingOther
                // Nhà đầu tư: chưa ký thì ký, ký rồi mà tiền chưa về thì chuyển khoản
                : investor ? (c.Status != ContractStatuses.InvestorSigned || (c.Contribution.Status == "Reserved" && c.Contribution.PaidAt == null) ? AwaitingMe : AwaitingOther)
                // Người nuôi: chỉ ký khi nhà đầu tư đã ký và tiền đã về
                : c.Status == ContractStatuses.InvestorSigned && (c.Contribution.Status == "Confirmed" || c.Contribution.PaidAt != null) ? AwaitingMe
                : AwaitingOther,
        });
    }

    /// <summary>
    /// Việc của người xem đứng trước: chờ tôi ký (bên kia đã ký, rồi chưa ai ký), chờ tôi chuyển khoản, chờ bên kia, đủ chữ ký, đã huỷ; cùng bậc thì mới nhất trước.
    /// Bản ký tay của Lô cũ đứng theo trạng thái chữ ký số như trước.
    /// </summary>
    internal static IQueryable<Row> InTurnOrder(this IQueryable<Row> rows, string viewer)
    {
        var otherSigned = viewer == ContractStatuses.Investor ? ContractStatuses.OperatorSigned : ContractStatuses.InvestorSigned;
        return rows
            .OrderBy(r => r.Contract.Status == ContractStatuses.FullySigned ? 4
                : r.Contract.Status == ContractStatuses.Void ? 5
                : r.Group == AwaitingOther ? 3
                : r.Contract.Status == otherSigned ? 0
                : r.Contract.Status == ContractStatuses.Draft ? 1
                : 2)
            .ThenByDescending(r => r.Contract.ContractRecordId);
    }
}
