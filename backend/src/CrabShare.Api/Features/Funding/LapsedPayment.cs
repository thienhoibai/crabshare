using CrabShare.Api.Infrastructure.Email;

namespace CrabShare.Api.Features.Funding;

/// <summary>Khoản góp đã trả tiền mà hết hiệu lực khi chưa được xác nhận, không phải do nhà đầu tư tự rút.</summary>
/// <param name="Refunded">Số tiền vừa lập lệnh hoàn, bằng đúng số đã trả.</param>
public sealed record LapsedPayment(long ContributionId, long InvestorId, decimal Refunded);

public static class LapsedPayments
{
    /// <summary>Báo từng nhà đầu tư, mỗi khoản một tin. Chỉ gọi sau khi transaction đã lưu xong: việc hết hạn không lặp lại nên tin không gửi lại được,
    /// vì vậy không dừng theo yêu cầu dừng của bên gọi, và tin của một người lỗi thì vẫn gửi tiếp cho người khác.</summary>
    public static async Task TellInvestorsAsync(this IEnumerable<LapsedPayment> lapsed, IWorkflowEmailNotifier? notifier, ILogger? log)
    {
        if (notifier is null) return;
        foreach (var payment in lapsed)
            try
            {
                await notifier.NotifyContributionLapsedAsync(payment.ContributionId, payment.Refunded, CancellationToken.None);
            }
            catch (Exception ex)
            {
                log?.LogWarning(ex, "Không báo được cho nhà đầu tư là khoản góp #{ContributionId} hết hiệu lực và được hoàn", payment.ContributionId);
            }
    }
}
