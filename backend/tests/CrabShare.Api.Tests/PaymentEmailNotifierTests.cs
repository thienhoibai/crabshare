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

    /// <summary>Mỗi khi một nhà đầu tư chuyển đủ tiền góp, chủ hộ nuôi được báo; khoản đã hết hạn (tiền sẽ hoàn) thì không báo.</summary>
    [Fact]
    public async Task Tells_the_farm_owner_each_time_an_investor_pays_a_contribution()
    {
        var now = DateTimeOffset.UtcNow;
        var ownerEmail = $"owner-{Guid.NewGuid():N}@test.local";
        var batchCode = $"TN-{Guid.NewGuid():N}"[..20];
        long waitingId, confirmedId, expiredId;

        await using (var db = fixture.OpenDb())
        {
            var owner = new AppUser { Email = ownerEmail, FullName = "Nguyễn Văn Nuôi", PasswordHash = "x", Status = "Active" };
            var inv = new AppUser { Email = $"inv-{Guid.NewGuid():N}@test.local", FullName = "Trần Thị Vốn", PasswordHash = "x", Status = "Active" };
            inv.Investor = new Investor { InvestorKind = "Individual", VerificationStatus = "Verified", VerifiedAt = now, CreatedAt = now };
            var farm = new Operator
            {
                LegalName = "Trại báo góp vốn", TaxCode = Guid.NewGuid().ToString("N")[..14], BusinessRegNo = "GV01", FarmAddress = "Cà Mau", Status = "Approved",
            };
            farm.OperatorMembers.Add(new OperatorMember { User = owner, MemberRole = "Owner", JoinedAt = now });
            db.Operators.Add(farm);
            db.AppUsers.Add(inv);
            await db.SaveChangesAsync();
            var batch = new Batch
            {
                BatchCode = batchCode, OperatorId = farm.OperatorId, CrabType = "FatteningMudCrab", Title = "Lô báo góp vốn",
                SeedQuantity = 100, ExpectedOutputKg = 40, CycleDays = 90, RestockCutoffDays = 15,
                MinViableCapital = 5_000_000, TargetCapital = 10_000_000, MaxCapital = 10_000_000, MinContribution = 1_000_000,
                OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
                Status = "Funding", FundingOpenAt = now.AddDays(-1), FundingDeadline = now.AddDays(10), CreatedAt = now, UpdatedAt = now,
            };
            db.Batches.Add(batch);
            await db.SaveChangesAsync();
            Contribution Row(long amount, string status) => new()
            {
                BatchId = batch.BatchId, InvestorId = inv.UserId, Amount = amount, Status = status,
                ReservedAt = now, ExpiresAt = now.AddDays(10), ConfirmedAt = status == "Confirmed" ? now : null, CreatedAt = now, UpdatedAt = now,
            };
            var waiting = Row(2_000_000, "Reserved");
            var confirmed = Row(3_000_000, "Confirmed");
            var expired = Row(1_000_000, "Expired");
            db.Contributions.AddRange(waiting, confirmed, expired);
            await db.SaveChangesAsync();
            (waitingId, confirmedId, expiredId) = (waiting.ContributionId, confirmed.ContributionId, expired.ContributionId);
        }

        var fake = new CapturingEmailSender();
        await using (var db = fixture.OpenDb())
        {
            var notifier = new PaymentEmailNotifier(db, fake,
                Options.Create(new EmailOptions { WebBaseUrl = "https://crabshare.vercel.app" }), NullLogger<PaymentEmailNotifier>.Instance);

            await notifier.NotifyContributionPaidToOperatorAsync(waitingId, 2_000_000, CancellationToken.None);
            await notifier.NotifyContributionPaidToOperatorAsync(confirmedId, 3_000_000, CancellationToken.None);
            await notifier.NotifyContributionPaidToOperatorAsync(expiredId, 1_000_000, CancellationToken.None);
            await notifier.NotifyContributionPaidToOperatorAsync(long.MaxValue, 1_000_000, CancellationToken.None);
        }

        Assert.Equal(2, fake.Sent.Count);
        Assert.All(fake.Sent, m => Assert.Equal(ownerEmail, m.To));
        Assert.Contains("Trần Thị Vốn đã chuyển 2.000.000 đ góp vốn", fake.Sent[0].Subject);
        Assert.Contains("hợp đồng đủ chữ ký", fake.Sent[0].TextBody);
        Assert.Contains("/operator/contract", fake.Sent[0].TextBody);
        Assert.Contains("Trần Thị Vốn đã chuyển 3.000.000 đ góp vốn", fake.Sent[1].Subject);
        Assert.Contains("Vốn đã xác nhận 3.000.000 đ trên 10.000.000 đ", fake.Sent[1].TextBody);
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
