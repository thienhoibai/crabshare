using System.Data;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure.Email;

public sealed class DeliveryQuoteEmailDispatcher(AppDbContext db, IEmailSender sender, IOptions<EmailOptions> options,
    TimeProvider clock, ILogger<DeliveryQuoteEmailDispatcher> log)
{
    public async Task DispatchAsync(CancellationToken ct)
    {
        var opt = options.Value;
        // SmtpEmailSender returns silently for missing settings; keep the queue pending in that case.
        if (!opt.Enabled || string.IsNullOrWhiteSpace(opt.SmtpHost) || string.IsNullOrWhiteSpace(opt.Username) ||
            string.IsNullOrWhiteSpace(opt.Password)) return;
        for (var i = 0; i < 20 && !ct.IsCancellationRequested; i++)
        {
            var now = clock.GetUtcNow();
            var item = await db.InTransactionAsync(async () =>
            {
                var next = await db.DeliveryQuoteEmails.FromSqlInterpolated($"""
                    SELECT TOP (1) * FROM dbo.preorder_delivery_quote_email WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                    WHERE ((status IN ('Pending','Retry') AND next_attempt_at <= {now})
                        OR (status = 'Sending' AND lease_until <= {now}))
                    ORDER BY email_id
                    """).FirstOrDefaultAsync(ct);
                if (next is null) return null;
                if (next.Attempts >= 5) next.Status = "Failed";
                else
                {
                    next.Attempts++;
                    next.Status = "Sending";
                    next.LeaseToken = Guid.NewGuid();
                    next.LeaseUntil = now.AddMinutes(2);
                }
                await db.SaveChangesAsync(ct);
                return next;
            }, ct, IsolationLevel.ReadCommitted);
            if (item is null) break;
            if (item.Status == "Failed") continue;
            var status = "Sent";
            string? error = null;
            try
            {
                var quote = await db.PreorderDeliveryQuotes.Include(q => q.Batch).AsNoTracking().SingleAsync(q => q.SalesRecordId == item.QuoteId, ct);
                var obsolete = item.EventType == "Requested" && (quote.Status != "Requested" || !PreorderService.AcceptsPreorders(quote.Batch, now)) ||
                    item.EventType == "Offered" && (quote.Status != "Offered" || quote.ExpiresAt <= now || !PreorderService.AcceptsPreorders(quote.Batch, now));
                if (item.EventType == "Accepted")
                    obsolete = !await db.SalesOrders.AnyAsync(o => o.OrderId == quote.OrderId && o.Status == PreorderStatus.PendingDeposit && o.HoldExpiresAt > now, ct);
                if (obsolete || !await db.AppUsers.AnyAsync(u => u.UserId == item.RecipientUserId && u.Status == "Active", ct) ||
                    SmtpEmailSender.ResolveRecipient(new(item.RecipientEmail, item.Subject, item.HtmlBody, item.TextBody), opt).TargetEmail is null)
                    status = "Skipped";
                else
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    await sender.SendAsync(new(item.RecipientEmail, item.Subject, item.HtmlBody, item.TextBody), timeout.Token);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                status = item.Attempts >= 5 ? "Failed" : "Retry";
                error = ex.GetType().Name; // Never persist SMTP credentials, recipient contents or server responses.
                log.LogWarning("Delivery quote email {EmailId} attempt {Attempt} failed ({ErrorType})", item.EmailId, item.Attempts, error);
            }
            var finishedAt = clock.GetUtcNow();
            await db.DeliveryQuoteEmails.Where(e => e.EmailId == item.EmailId && e.Status == "Sending" && e.LeaseToken == item.LeaseToken)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, status)
                    .SetProperty(e => e.LeaseUntil, (DateTimeOffset?)null).SetProperty(e => e.LeaseToken, (Guid?)null)
                    .SetProperty(e => e.SentAt, status == "Sent" ? (DateTimeOffset?)finishedAt : null)
                    .SetProperty(e => e.LastError, error)
                    .SetProperty(e => e.NextAttemptAt, finishedAt.AddMinutes(Math.Pow(2, item.Attempts - 1))), ct);
            db.Entry(item).State = EntityState.Detached;
        }
    }
}

public sealed class DeliveryQuoteEmailJob(IServiceScopeFactory scopes, ILogger<DeliveryQuoteEmailJob> log, IConfiguration config)
    : RecurringJob(scopes, log, config)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(30);
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<DeliveryQuoteEmailDispatcher>().DispatchAsync(ct);
}
