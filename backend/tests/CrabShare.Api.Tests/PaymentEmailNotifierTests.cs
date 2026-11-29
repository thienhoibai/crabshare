using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Tests;

public sealed class SmtpEmailSenderTests
{
    [Fact]
    public async Task Disabled_smtp_sender_skips_network_without_throwing()
    {
        var sender = new SmtpEmailSender(
            Options.Create(new EmailOptions { Enabled = false, SmtpHost = "invalid.local", Username = "", Password = "" }),
            NullLogger<SmtpEmailSender>.Instance);

        await sender.SendAsync(new EmailMessage("owner@crabshare.local", "Test", "<p>Hi</p>", "Hi"), CancellationToken.None);
    }

    [Fact]
    public async Task Enabled_smtp_sender_missing_credentials_skips_safely()
    {
        var sender = new SmtpEmailSender(
            Options.Create(new EmailOptions { Enabled = true, SmtpHost = "smtp.gmail.com", Username = "", Password = "" }),
            NullLogger<SmtpEmailSender>.Instance);

        await sender.SendAsync(new EmailMessage("owner@crabshare.local", "Test", "<p>Hi</p>", "Hi"), CancellationToken.None);
    }
}

[Trait("Category", "Database")]
public sealed class PaymentEmailNotifierTests(OperatorDatabaseFixture fixture) : IClassFixture<OperatorDatabaseFixture>
{
    private sealed class CapturingEmailSender(bool fail = false) : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (fail) throw new InvalidOperationException("SMTP down");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Notifies_owner_and_investor_for_disbursement_payout_and_matched_payment()
    {
        var now = DateTimeOffset.UtcNow;
        long operatorId;
        long investorId;
        string ownerEmail = $"owner-{Guid.NewGuid():N}@test.local";
        string investorEmail = $"inv-{Guid.NewGuid():N}@test.local";

        await using (var db = fixture.OpenDb())
        {
            var owner = new AppUser { Email = ownerEmail, FullName = "Nguyễn Văn Nuôi", PasswordHash = "x", Status = "Active" };
            var inv = new AppUser { Email = investorEmail, FullName = "Trần Thị Vốn", PasswordHash = "x", Status = "Active" };
            var farm = new Operator
            {
                LegalName = "Trại Email Test",
                TaxCode = Guid.NewGuid().ToString("N")[..14],
                BusinessRegNo = "EM01",
                FarmAddress = "Cà Mau",
                Status = "Approved",
            };
            farm.OperatorMembers.Add(new OperatorMember { User = owner, MemberRole = "Owner", JoinedAt = now });
            db.Operators.Add(farm);
            db.AppUsers.Add(inv);
            await db.SaveChangesAsync();
            operatorId = farm.OperatorId;
            investorId = inv.UserId;
        }

        var fake = new CapturingEmailSender();
        await using (var db = fixture.OpenDb())
        {
            var notifier = new PaymentEmailNotifier(
                db,
                fake,
                Options.Create(new EmailOptions { WebBaseUrl = "https://crabshare.vercel.app" }),
                NullLogger<PaymentEmailNotifier>.Instance);

            await notifier.NotifyTrancheDecisionAsync(operatorId, "CS-2611-P1", 1, 15_000_000m, "Released", null, null, CancellationToken.None);
            await notifier.NotifyTrancheDecisionAsync(operatorId, "CS-2611-P1", 2, 10_000_000m, "NeedsExplanation", "Thiếu ảnh hộp 0102", now.AddHours(72), CancellationToken.None);
            await notifier.NotifyPayoutSucceededAsync(42, "Disbursement", 15_000_000m, "CHI00000042", "CS-2611-P1", null, operatorId, null, null, CancellationToken.None);
            await notifier.NotifyPayoutSucceededAsync(43, "Payout", 5_500_000m, "CHI00000043", "CS-2611-P1", investorId, null, null, null, CancellationToken.None);
        }

        Assert.Equal(4, fake.Sent.Count);
        Assert.Equal(ownerEmail, fake.Sent[0].To);
        Assert.Contains("Đã duyệt giải ngân đợt 1", fake.Sent[0].Subject);
        Assert.Equal(ownerEmail, fake.Sent[1].To);
        Assert.Contains("Yêu cầu giải trình", fake.Sent[1].Subject);
        Assert.Contains("Thiếu ảnh hộp 0102", fake.Sent[1].TextBody);
        Assert.Equal(ownerEmail, fake.Sent[2].To);
        Assert.Contains("CHI00000042", fake.Sent[2].TextBody);
        Assert.Equal(investorEmail, fake.Sent[3].To);
        Assert.Contains("Chi trả quyết toán", fake.Sent[3].Subject);
    }

    [Fact]
    public async Task Swallows_smtp_failure_so_financial_flows_never_break()
    {
        var failing = new CapturingEmailSender(fail: true);
        await using var db = fixture.OpenDb();
        var notifier = new PaymentEmailNotifier(
            db,
            failing,
            Options.Create(new EmailOptions()),
            NullLogger<PaymentEmailNotifier>.Instance);

        await notifier.NotifyPayoutSucceededAsync(99, "Refund", 1_000_000m, "CHI00000099", "CS-2611-P1", -1, null, null, null, CancellationToken.None);
        Assert.Empty(failing.Sent);
    }
}
