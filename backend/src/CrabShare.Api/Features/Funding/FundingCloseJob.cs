using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Features.Payments;

namespace CrabShare.Api.Features.Funding;

/// <summary>
/// Mỗi phút: chốt vốn hoặc huỷ lô tới hạn gọi vốn (TH-07), hết hạn giữ chỗ, tự gửi lệnh hoàn của Lô không mở (BR-079), rồi nhắc người nuôi ký
/// hợp đồng đã có tiền (ở giữa khoảng từ khi tiền về tới hạn ký) và báo khoản đã quá hạn ký.
/// Việc thật nằm ở <see cref="FundingCloseService"/> và <see cref="OperatorSignReminderService"/>.
/// Tắt riêng job này bằng <c>Funding:CloseJob:Enabled = false</c> (biến môi trường <c>Funding__CloseJob__Enabled</c>;
/// test đặt trong TestBackgroundJobs); tắt mọi job bằng <c>Jobs:Enabled</c>.
/// </summary>
public sealed class FundingCloseJob(IServiceScopeFactory scopes, ILogger<FundingCloseJob> logger, IConfiguration config)
    : RecurringJob(scopes, logger, config)
{
    public const string EnabledKey = "Funding:CloseJob:Enabled";

    private readonly bool enabled = config.GetValue(EnabledKey, true);

    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (enabled) return base.ExecuteAsync(stoppingToken);
        Logger.LogInformation("Job {Job} đang tắt ({Key} = false)", nameof(FundingCloseJob), EnabledKey);
        return Task.CompletedTask;
    }

    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var result = await services.GetRequiredService<FundingCloseService>().RunAsync(ct);
        if (result.ExpiredReservations > 0)
            Logger.LogInformation("Đã hết hạn {Count} khoản giữ chỗ", result.ExpiredReservations);
        foreach (var batch in result.Batches)
            Logger.LogInformation("Lô {BatchCode}: {Outcome}, vốn xác nhận {Capital:N0} đ, {Investors} nhà đầu tư, {Refunds} lệnh hoàn",
                batch.BatchCode, batch.Outcome, batch.ConfirmedCapital, batch.InvestorCount, batch.RefundCount);
        try
        {
            var refunds = await services.GetRequiredService<CancelledBatchRefundService>().RunAsync(ct);
            if (refunds.Sent + refunds.Failed > 0)
                Logger.LogInformation("Tự hoàn tiền Lô không mở: đã gửi {Sent} lệnh, {Failed} lệnh lỗi chờ Admin", refunds.Sent, refunds.Failed);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Logger.LogError(ex, "Bước tự hoàn tiền Lô không mở lỗi, sẽ chạy lại ở lượt sau; vẫn nhắc ký như thường");
        }
        // Sau khi chốt vốn: khoản tới hạn gọi vốn đã hết hạn và được hoàn, không nhắc ký nữa
        var reminded = await services.GetRequiredService<OperatorSignReminderService>().RunAsync(ct);
        if (reminded > 0)
            Logger.LogInformation("Đã nhắc ký hoặc báo quá hạn ký {Count} khoản góp", reminded);
    }
}
