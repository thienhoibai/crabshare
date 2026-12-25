using System.Threading.Channels;

namespace CrabShare.Api.Infrastructure.Email;

/// <summary>
/// Hàng đợi gửi email. Người bấm nút không phải chờ máy chủ SMTP: thư vào hàng rồi được gửi nền, lỗi mạng thì thử lại.
/// Hàng nằm trong bộ nhớ; thông báo trên web đã lưu trong CSDL nên tắt máy chủ giữa chừng không làm mất nội dung.
/// </summary>
public sealed class EmailQueue(SmtpEmailSender smtp, ILogger<EmailQueue> log) : BackgroundService, IEmailSender
{
    private const int Capacity = 2000;
    private const int Workers = 3;
    private const int Attempts = 3;

    private readonly Channel<EmailMessage> queue = Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(Capacity)
        { FullMode = BoundedChannelFullMode.Wait });

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message.To)) return Task.CompletedTask;
        if (!queue.Writer.TryWrite(message))
            log.LogError("Hàng đợi email đầy ({Capacity} thư), bỏ qua thư gửi {To}: {Subject}", Capacity, message.To, message.Subject);
        return Task.CompletedTask;
    }

    public Task SendNowAsync(EmailMessage message, CancellationToken ct) => smtp.SendAsync(message, ct);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => DrainAsync()));

    /// <summary>Ngừng nhận thư mới rồi gửi nốt phần còn trong hàng, tối đa bằng thời gian tắt của máy chủ.</summary>
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        queue.Writer.TryComplete();
        return ExecuteTask is null ? Task.CompletedTask : Task.WhenAny(ExecuteTask, Task.Delay(Timeout.Infinite, cancellationToken));
    }

    private async Task DrainAsync()
    {
        await foreach (var message in queue.Reader.ReadAllAsync())
            for (var attempt = 1; attempt <= Attempts; attempt++)
                try
                {
                    await smtp.SendAsync(message, CancellationToken.None);
                    break;
                }
                catch (Exception ex) when (attempt < Attempts)
                {
                    log.LogInformation(ex, "Gửi email tới {To} lỗi lần {Attempt}, sẽ thử lại", message.To, attempt);
                    await Task.Delay(TimeSpan.FromSeconds(5 * attempt));
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Không gửi được email '{Subject}' tới {To}", message.Subject, message.To);
                }
    }
}
