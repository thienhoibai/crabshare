using System.Collections.Concurrent;
using System.Net.Http.Json;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Tests.Br15;

public sealed class DeliveryQuoteEmailFixture : Br15Fixture
{
    protected override void Configure(IWebHostBuilder builder)
        => builder.UseSetting("Jobs:Enabled", "false").UseSetting("Email:Enabled", "false");
}

[Trait("Category", "Database")]
public sealed class DeliveryQuoteEmailTests(DeliveryQuoteEmailFixture f) : IClassFixture<DeliveryQuoteEmailFixture>
{
    private sealed record Scenario(Br15Scenario.BatchHandle Batch, Br15Scenario.Customer Buyer, PreorderRequest Draft, long QuoteId);
    private async Task<Scenario> RequestAsync()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 100 * Br15Scenario.CostPerCrab);
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.DeliveryRadiusKm, 50m));
        var buyer = await Br15Scenario.CustomerAsync(f, 9.282m, 105.625m);
        var draft = new PreorderRequest
        {
            BatchCode = batch.Code, DeliverySiteId = buyer.SiteId,
            Lines = [new() { SpecCode = "FAT-L-SPECIAL", Mode = "ByCount", QtyCrabs = 20 }],
            Tranches = [
                new() { Seq = 1, DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(76)), Lines = [new() { SpecCode = "FAT-L-SPECIAL", QtyCrabs = 10 }] },
                new() { Seq = 2, DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(83)), Lines = [new() { SpecCode = "FAT-L-SPECIAL", QtyCrabs = 10 }] },
            ],
        };
        using var client = buyer.Client(f);
        var quote = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/preorders/delivery-quotes", draft));
        return new(batch, buyer, draft, quote.GetProperty("quoteId").GetInt64());
    }

    private async Task DecideAsync(Scenario s, bool accept = true)
    {
        using var farmer = s.Batch.Farmer.Client(f);
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/operators/me/preorder-delivery-quotes/{s.QuoteId}/decision", new
        {
            accept, terms = "Giao tại bến <script>alert('x')</script>",
            fees = new[] { new { seq = 1, deliveryFee = 150_000L }, new { seq = 2, deliveryFee = 100_000L } },
        }));
    }

    [Theory]
    [InlineData("address", "preorder.quote_changed")]
    [InlineData("quantity", "preorder.quote_changed")]
    [InlineData("schedule", "preorder.quote_changed")]
    [InlineData("expiry", "preorder.quote_unavailable")]
    public async Task Changed_or_expired_quote_cannot_create_order_or_acceptance_email(string change, string errorCode)
    {
        var s = await RequestAsync();
        await DecideAsync(s);
        s.Draft.DeliveryQuoteId = s.QuoteId;
        s.Draft.AcceptDeliveryTerms = true;
        s.Draft.AcceptFreshnessRisk = true;
        await using (var db = f.OpenDb())
        {
            if (change == "address")
                await db.PartySites.Where(p => p.PartyRecordId == s.Buyer.SiteId).ExecuteUpdateAsync(x => x.SetProperty(p => p.AddressLine, "Đã đổi địa chỉ nhận"));
            if (change == "expiry")
                await db.PreorderDeliveryQuotes.Where(q => q.SalesRecordId == s.QuoteId).ExecuteUpdateAsync(x => x.SetProperty(q => q.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }
        if (change == "quantity")
        {
            s.Draft.Lines[0].QtyCrabs = 21;
            s.Draft.Tranches![0].Lines[0].QtyCrabs = 11;
        }
        if (change == "schedule") s.Draft.Tranches![0].DueDate = s.Draft.Tranches[0].DueDate.AddDays(1);
        using var buyer = s.Buyer.Client(f);
        Assert.Equal(errorCode, await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, "/api/preorders", s.Draft)));
        await using var check = f.OpenDb();
        Assert.False(await check.SalesOrders.AnyAsync(o => o.BatchId == s.Batch.BatchId));
        Assert.False(await check.DeliveryQuoteEmails.AnyAsync(e => e.QuoteId == s.QuoteId && e.EventType == "Accepted"));
    }

    [Fact]
    public async Task Offered_quote_does_not_reserve_stock_and_acceptance_rechecks_availability()
    {
        var s = await RequestAsync();
        await DecideAsync(s);
        var otherBuyer = await Br15Scenario.CustomerAsync(f);
        using var other = otherBuyer.Client(f);
        await Br15Fixture.Body(await Br15Fixture.PostJson(other, "/api/preorders", new
        {
            batchCode = s.Batch.Code, deliverySiteId = otherBuyer.SiteId,
            lines = new[] { new { specCode = "FAT-L-SPECIAL", mode = "ByCount", qtyCrabs = 100 } },
        }));
        s.Draft.DeliveryQuoteId = s.QuoteId;
        s.Draft.AcceptDeliveryTerms = true;
        s.Draft.AcceptFreshnessRisk = true;
        using var buyer = s.Buyer.Client(f);
        Assert.Equal("preorder.exceeds_sellable", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, "/api/preorders", s.Draft)));
        await using var db = f.OpenDb();
        Assert.Equal("Offered", (await db.PreorderDeliveryQuotes.SingleAsync(q => q.SalesRecordId == s.QuoteId)).Status);
        Assert.False(await db.DeliveryQuoteEmails.AnyAsync(e => e.QuoteId == s.QuoteId && e.EventType == "Accepted"));
    }

    [Fact]
    public async Task Request_emails_owner_once_without_creating_order_or_payment()
    {
        var s = await RequestAsync();
        using var buyer = s.Buyer.Client(f);
        var repeat = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders/delivery-quotes", s.Draft));
        Assert.Equal(s.QuoteId, repeat.GetProperty("quoteId").GetInt64());
        await using var db = f.OpenDb();
        var email = Assert.Single(await db.DeliveryQuoteEmails.Where(e => e.QuoteId == s.QuoteId).ToListAsync());
        var owner = await db.OperatorMembers.Where(m => m.OperatorId == s.Batch.Farmer.OperatorId && m.MemberRole == "Owner").Select(m => m.UserId).FirstAsync();
        Assert.Equal(owner, email.RecipientUserId);
        Assert.Equal("Requested", email.EventType);
        Assert.Contains("/operator/preorders", email.HtmlBody);
        Assert.False(await db.SalesOrders.AnyAsync(o => o.BatchId == s.Batch.BatchId));
        Assert.False(await db.PaymentRequests.AnyAsync(p => p.Order != null && p.Order.BatchId == s.Batch.BatchId));
    }

    [Theory]
    [InlineData(true, "Offered")]
    [InlineData(false, "Declined")]
    public async Task Decision_emails_buyer_with_encoded_terms_and_correct_fee_details(bool accept, string eventType)
    {
        var s = await RequestAsync();
        await DecideAsync(s, accept);
        await using var db = f.OpenDb();
        var email = await db.DeliveryQuoteEmails.SingleAsync(e => e.QuoteId == s.QuoteId && e.EventType == eventType);
        Assert.Equal(s.Buyer.UserId, email.RecipientUserId);
        Assert.Contains($"/khach/dat-truoc/{s.Batch.Code}", email.HtmlBody);
        Assert.DoesNotContain("<script>", email.HtmlBody);
        Assert.Contains("&lt;script&gt;", email.HtmlBody);
        if (accept)
        {
            Assert.Contains("150.000 đ", email.TextBody);
            Assert.Contains("100.000 đ", email.TextBody);
            Assert.Contains("250.000 đ", email.TextBody);
            Assert.Contains("(UTC+7)", email.TextBody);
            Assert.Contains("chấp nhận trên web trước khi đặt cọc", email.TextBody);
        }
        else Assert.Contains("chưa có đơn hoặc khoản cọc", email.TextBody);
    }

    [Fact]
    public async Task Acceptance_emails_both_parties_as_pending_deposit_and_rejected_repeat_does_not_duplicate()
    {
        var s = await RequestAsync();
        await DecideAsync(s);
        s.Draft.DeliveryQuoteId = s.QuoteId;
        s.Draft.AcceptDeliveryTerms = true;
        s.Draft.AcceptFreshnessRisk = true;
        using var buyer = s.Buyer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders", s.Draft));
        Assert.Equal("PendingDeposit", order.GetProperty("status").GetString());
        Assert.Equal(810_000L, order.GetProperty("depositAmount").GetInt64());
        Assert.Equal("preorder.quote_unavailable", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, "/api/preorders", s.Draft)));
        await using var db = f.OpenDb();
        var emails = await db.DeliveryQuoteEmails.Where(e => e.QuoteId == s.QuoteId && e.EventType == "Accepted").ToListAsync();
        Assert.Equal(2, emails.Count);
        Assert.Equal(2, emails.Select(e => e.RecipientUserId).Distinct().Count());
        Assert.All(emails, e =>
        {
            Assert.Contains("đơn chờ cọc", e.Subject);
            Assert.Contains("810.000 đ", e.TextBody);
            Assert.Contains("chưa xác nhận đã nhận cọc", e.TextBody);
        });
        Assert.Contains("/khach/don/" + order.GetProperty("orderNo").GetString(), emails.Single(e => e.RecipientUserId == s.Buyer.UserId).HtmlBody);
    }

    [Fact]
    public async Task Failed_order_rolls_back_quote_usage_and_does_not_enqueue_acceptance()
    {
        var s = await RequestAsync();
        await DecideAsync(s);
        await using (var db = f.OpenDb())
            await db.BatchAccounts.Where(a => a.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(x => x.SetProperty(a => a.Status, "Closed"));
        s.Draft.DeliveryQuoteId = s.QuoteId;
        s.Draft.AcceptDeliveryTerms = true;
        s.Draft.AcceptFreshnessRisk = true;
        using var buyer = s.Buyer.Client(f);
        Assert.Equal("preorder.batch_account_unavailable", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, "/api/preorders", s.Draft)));
        await using var check = f.OpenDb();
        Assert.False(await check.DeliveryQuoteEmails.AnyAsync(e => e.QuoteId == s.QuoteId && e.EventType == "Accepted"));
        Assert.Equal("Offered", (await check.PreorderDeliveryQuotes.SingleAsync(q => q.SalesRecordId == s.QuoteId)).Status);
        Assert.False(await check.SalesOrders.AnyAsync(o => o.BatchId == s.Batch.BatchId));
    }

    private sealed class CapturingSender : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Sent { get; } = new();
        public bool Throw { get; set; }
        public async Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            await Task.Delay(30, ct);
            if (Throw) throw new InvalidOperationException("fake SMTP failure");
            Sent.Enqueue(message);
        }
    }
    private static EmailOptions Options(bool enabled = true) => new()
    {
        Enabled = enabled, SmtpHost = "example.invalid", Username = "fake", Password = "fake", OverrideRecipient = "test@example.com",
    };
    private static DeliveryQuoteEmailDispatcher Dispatcher(AppDbContext db, CapturingSender sender, EmailOptions? options = null)
        => new(db, sender, Microsoft.Extensions.Options.Options.Create(options ?? Options()), TimeProvider.System, NullLogger<DeliveryQuoteEmailDispatcher>.Instance);

    [Fact]
    public async Task Dispatcher_retries_smtp_failure_then_sends_once()
    {
        var s = await RequestAsync();
        var sender = new CapturingSender { Throw = true };
        await using var db = f.OpenDb();
        await Dispatcher(db, sender).DispatchAsync(default);
        var email = await db.DeliveryQuoteEmails.AsNoTracking().SingleAsync(e => e.QuoteId == s.QuoteId);
        Assert.Equal("Retry", email.Status);
        Assert.Equal(1, email.Attempts);
        Assert.Equal(nameof(InvalidOperationException), email.LastError);
        Assert.True(email.NextAttemptAt > email.CreatedAt);
        await db.DeliveryQuoteEmails.Where(e => e.EmailId == email.EmailId).ExecuteUpdateAsync(x => x.SetProperty(e => e.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        sender.Throw = false;
        await Dispatcher(db, sender).DispatchAsync(default);
        await Dispatcher(db, sender).DispatchAsync(default);
        var sent = await db.DeliveryQuoteEmails.AsNoTracking().SingleAsync(e => e.EmailId == email.EmailId);
        Assert.Equal("Sent", sent.Status);
        Assert.Equal(2, sent.Attempts);
        Assert.NotNull(sent.SentAt);
        Assert.Null(sent.LastError);
        Assert.Contains(sender.Sent, m => m.Subject == email.Subject);
        Assert.Single(sender.Sent, m => m.Subject == email.Subject);
    }

    [Fact]
    public async Task Disabled_mail_stays_pending_and_concurrent_workers_claim_once()
    {
        var s = await RequestAsync();
        var sender = new CapturingSender();
        await using var db1 = f.OpenDb();
        await Dispatcher(db1, sender, Options(false)).DispatchAsync(default);
        Assert.Equal("Pending", (await db1.DeliveryQuoteEmails.AsNoTracking().SingleAsync(e => e.QuoteId == s.QuoteId)).Status);
        Assert.Empty(sender.Sent);
        await using var db2 = f.OpenDb();
        await Task.WhenAll(Dispatcher(db1, sender).DispatchAsync(default), Dispatcher(db2, sender).DispatchAsync(default));
        Assert.Single(sender.Sent, m => m.Subject.EndsWith($"#{s.QuoteId}"));
    }

    [Fact]
    public async Task Abandoned_lease_recovers_and_fifth_failure_stops_retrying()
    {
        var s = await RequestAsync();
        var sender = new CapturingSender { Throw = true };
        await using var db = f.OpenDb();
        await db.DeliveryQuoteEmails.Where(e => e.QuoteId == s.QuoteId).ExecuteUpdateAsync(x => x
            .SetProperty(e => e.Status, "Sending").SetProperty(e => e.Attempts, 4)
            .SetProperty(e => e.LeaseUntil, DateTimeOffset.UtcNow.AddMinutes(-1)).SetProperty(e => e.LeaseToken, Guid.NewGuid()));
        await Dispatcher(db, sender).DispatchAsync(default);
        var email = await db.DeliveryQuoteEmails.AsNoTracking().SingleAsync(e => e.QuoteId == s.QuoteId);
        Assert.Equal("Failed", email.Status);
        Assert.Equal(5, email.Attempts);
        Assert.Null(email.LeaseToken);
        sender.Throw = false;
        await Dispatcher(db, sender).DispatchAsync(default);
        Assert.DoesNotContain(sender.Sent, m => m.Subject == email.Subject);
    }

    [Fact]
    public async Task Expired_offer_and_superseded_request_are_skipped_even_with_configured_recipient()
    {
        var s = await RequestAsync();
        await DecideAsync(s);
        await using var db = f.OpenDb();
        await db.PreorderDeliveryQuotes.Where(q => q.SalesRecordId == s.QuoteId)
            .ExecuteUpdateAsync(x => x.SetProperty(q => q.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        var sender = new CapturingSender();
        await Dispatcher(db, sender).DispatchAsync(default);
        var emails = await db.DeliveryQuoteEmails.AsNoTracking().Where(e => e.QuoteId == s.QuoteId).ToListAsync();
        Assert.All(emails, e => Assert.Equal("Skipped", e.Status));
        Assert.DoesNotContain(sender.Sent, m => m.Subject.Contains($"#{s.QuoteId}"));
    }

    [Fact]
    public async Task Test_recipient_without_override_is_skipped_and_missing_credentials_leave_pending()
    {
        var s = await RequestAsync();
        await using var db = f.OpenDb();
        var sender = new CapturingSender();
        var options = Options();
        options.Password = "";
        await Dispatcher(db, sender, options).DispatchAsync(default);
        Assert.Equal("Pending", (await db.DeliveryQuoteEmails.AsNoTracking().SingleAsync(e => e.QuoteId == s.QuoteId)).Status);
        options.Password = "fake";
        options.OverrideRecipient = "";
        await Dispatcher(db, sender, options).DispatchAsync(default);
        Assert.Equal("Skipped", (await db.DeliveryQuoteEmails.AsNoTracking().SingleAsync(e => e.QuoteId == s.QuoteId)).Status);
        Assert.Empty(sender.Sent);
    }
}
