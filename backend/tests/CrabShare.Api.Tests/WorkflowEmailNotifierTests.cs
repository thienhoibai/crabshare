using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Tests;

public sealed class EmailOverrideRecipientTests
{
    [Fact]
    public void Masks_long_codes_and_test_emails_cleanly()
    {
        Assert.Equal("B-5DCA…019D", EmailTemplateRenderer.MaskCode("B-5dcae6f02d744b019d"));
        Assert.Equal("CS-2611-P1", EmailTemplateRenderer.MaskCode("CS-2611-P1"));
        Assert.Equal("u12***feb@test.local", EmailTemplateRenderer.MaskEmail("u12-530b3a29fdeb4f7989ff8453892c6feb@test.local"));
        Assert.Equal("Đang gọi vốn", EmailTemplateRenderer.TranslateStatus("Funding"));
    }

    [Fact]
    public void Redirects_local_test_addresses_when_override_configured_and_preserves_real_addresses()
    {
        var opt = new EmailOptions { OverrideRecipient = "demo.crabshare@gmail.com" };

        var (localTarget, localHtml, localText) = SmtpEmailSender.ResolveRecipient(
            new EmailMessage("operator@crabshare.local", "Test", $"<p>Nội dung</p>{EmailTemplateRenderer.SandboxNoteMarker}", "Nội dung"), opt);
        Assert.Equal("demo.crabshare@gmail.com", localTarget);
        Assert.Contains("ope***tor@crabshare.local", localText);
        Assert.Contains("ope***tor@crabshare.local", localHtml);
        Assert.DoesNotContain("operator@crabshare.local", localHtml);

        var (realTarget, realHtml, realText) = SmtpEmailSender.ResolveRecipient(
            new EmailMessage("investor@gmail.com", "Test", "<p>Nội dung</p>", "Nội dung"), opt);
        Assert.Equal("investor@gmail.com", realTarget);
        Assert.Equal("<p>Nội dung</p>", realHtml);
        Assert.Equal("Nội dung", realText);
    }

    [Fact]
    public void Skips_local_test_addresses_when_override_is_empty()
    {
        var opt = new EmailOptions { OverrideRecipient = "" };
        var (target, _, _) = SmtpEmailSender.ResolveRecipient(
            new EmailMessage("qc1@crabshare.test", "Test", "<p>Hi</p>", "Hi"), opt);
        Assert.Null(target);
    }
}

[Trait("Category", "Database")]
public sealed class WorkflowEmailNotifierTests(OperatorDatabaseFixture fixture) : IClassFixture<OperatorDatabaseFixture>
{
    private sealed class CapturingEmailSender(string? failRecipient = null) : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (failRecipient is not null && message.To.Equals(failRecipient, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("SMTP recipient failed");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed record SeedIds(long OperatorId, string OwnerEmail, long Investor1Id, string Inv1Email,
        long Investor2Id, string Inv2Email, long QcId, string QcEmail, long CustomerId, string CustomerEmail,
        long BatchId, string BatchCode, long OrderId, string OrderNo);

    private async Task<SeedIds> SeedAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var uid = Guid.NewGuid().ToString("N")[..10];
        var ownerEmail = $"op-{uid}@gmail.com";
        var inv1Email = $"inv1-{uid}@gmail.com";
        var inv2Email = $"inv2-{uid}@gmail.com";
        var qcEmail = $"qc-{uid}@gmail.com";
        var customerEmail = $"cus-{uid}@gmail.com";
        var batchCode = $"EM-{uid}".ToUpperInvariant();
        var orderNo = $"DH-{uid}".ToUpperInvariant();

        await using var db = fixture.OpenDb();
        var owner = new AppUser { Email = ownerEmail, FullName = "Nguyễn Văn Nuôi", PasswordHash = "x", Status = "Active" };
        var inv1 = new AppUser { Email = inv1Email, FullName = "Trần Đầu Tư 1", PasswordHash = "x", Status = "Active" };
        var inv2 = new AppUser { Email = inv2Email, FullName = "Lê Đầu Tư 2", PasswordHash = "x", Status = "Active" };
        var qc = new AppUser { Email = qcEmail, FullName = "Phạm Kiểm Phẩm", PasswordHash = "x", Status = "Active" };
        var cus = new AppUser { Email = customerEmail, FullName = "Hoàng Khách Hàng", PasswordHash = "x", Status = "Active" };

        db.AppUsers.AddRange(inv1, inv2, qc, cus);
        var farm = new Operator
        {
            LegalName = "Trại Cua Thử Nghiệm",
            TaxCode = Guid.NewGuid().ToString("N")[..14],
            BusinessRegNo = "EM-" + uid,
            FarmAddress = "Năm Căn, Cà Mau",
            Status = "Approved",
        };
        farm.OperatorMembers.Add(new OperatorMember { User = owner, MemberRole = "Owner", JoinedAt = now });
        db.Operators.Add(farm);
        await db.SaveChangesAsync();

        db.Investors.AddRange(
            new Investor { UserId = inv1.UserId, InvestorKind = "Individual", VerificationStatus = "Verified", CreatedAt = now },
            new Investor { UserId = inv2.UserId, InvestorKind = "Individual", VerificationStatus = "Verified", CreatedAt = now });

        var batch = new Batch
        {
            BatchCode = batchCode, OperatorId = farm.OperatorId, CrabType = "FatteningMudCrab", Title = "Lô Email Test",
            SeedQuantity = 100, ExpectedOutputKg = 45, CycleDays = 90, RestockCutoffDays = 15,
            MinViableCapital = 10_000_000, TargetCapital = 20_000_000, MaxCapital = 20_000_000, MinContribution = 1_000_000,
            OperatorSharePct = 10, FrozenStockCapMonths = 3, OfftakePreorderCapPct = 60, OfftakeDepositPct = 20,
            Status = "Funding", CreatedAt = now, UpdatedAt = now,
        };
        db.Batches.Add(batch);
        await db.SaveChangesAsync();

        db.CapitalShares.AddRange(
            new CapitalShare { BatchId = batch.BatchId, InvestorId = inv1.UserId, ConfirmedAmount = 12_000_000, SnapshottedAt = now, CreatedAt = now },
            new CapitalShare { BatchId = batch.BatchId, InvestorId = inv2.UserId, ConfirmedAmount = 8_000_000, SnapshottedAt = now, CreatedAt = now });

        db.Contributions.Add(new Contribution
        {
            BatchId = batch.BatchId, InvestorId = inv1.UserId, Amount = 12_000_000, Status = "Confirmed",
            ReservedAt = now.AddDays(-2), ExpiresAt = now.AddDays(-1), ConfirmedAt = now.AddDays(-1), CreatedAt = now, UpdatedAt = now,
        });

        var order = new SalesOrder
        {
            OrderNo = orderNo, CustomerId = cus.UserId, BatchId = batch.BatchId, OrderType = "PreOrder", Status = "Confirmed",
            TotalAmount = 5_000_000, DepositAmount = 1_000_000, RecipientName = "Anh Hoàng", RecipientPhone = "0909123456",
            ShippingAddress = "Quận 1, TP.HCM", PlacedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.SalesOrders.Add(order);
        await db.SaveChangesAsync();

        return new SeedIds(farm.OperatorId, ownerEmail, inv1.UserId, inv1Email, inv2.UserId, inv2Email,
            qc.UserId, qcEmail, cus.UserId, customerEmail, batch.BatchId, batchCode, order.OrderId, orderNo);
    }

    [Fact]
    public async Task Notifies_all_selected_workflow_events_to_right_recipients()
    {
        var s = await SeedAsync();
        var fake = new CapturingEmailSender();
        await using var db = fixture.OpenDb();
        var notifier = new WorkflowEmailNotifier(db, fake, Options.Create(new EmailOptions { WebBaseUrl = "https://crabshare.vercel.app" }),
            NullLogger<WorkflowEmailNotifier>.Instance);

        await notifier.NotifyBatchFundingClosedAsync(s.BatchId, s.BatchCode, s.OperatorId, opened: true, 20_000_000m, 100, null, CancellationToken.None);
        await notifier.NotifyBatchFundingClosedAsync(s.BatchId, s.BatchCode, s.OperatorId, opened: false, 5_000_000m, 0, "Thiếu tỷ lệ đặt trước", CancellationToken.None);
        await notifier.NotifyDisbursementToInvestorsAsync(s.BatchId, s.BatchCode, 6_000_000m, "CHI00000010", CancellationToken.None);
        await notifier.NotifySettlementProposedAsync(77, s.BatchId, s.BatchCode, s.OperatorId, 40_000_000m, 35_000_000m, DateTimeOffset.UtcNow.AddDays(3), CancellationToken.None);
        await notifier.NotifyBatchReviewedAsync(s.OperatorId, s.BatchCode, "request_revision", "NeedsRevision", "Cập nhật lại mật độ", CancellationToken.None);
        await notifier.NotifyOperatorReviewedAsync(s.OperatorId, "Trại Cua Thử Nghiệm", "approve", 500, null, CancellationToken.None);
        await notifier.NotifyPreorderDepositedToOperatorAsync(s.OrderId, s.BatchCode, 1_000_000, "COC001", CancellationToken.None);
        await notifier.NotifyEvidenceReviewedAsync(88, s.OperatorId, s.BatchCode, "Flagged", "Ảnh mờ góc hộp", CancellationToken.None);
        await notifier.NotifyIncomingInspectionCompletedAsync(s.OperatorId, s.BatchCode, "GR001", 95, 5, 28_500, CancellationToken.None);
        await notifier.NotifyBatchStartedSellingAsync(s.OperatorId, s.BatchCode, CancellationToken.None);
        await notifier.NotifyQcAssignedAsync(s.QcId, QcAssignmentKinds.SecondReview, s.BatchCode, "Quyết định GD01 (cua CU01)", "Cần kiểm lại càng", CancellationToken.None);
        await notifier.NotifyShipmentDispatchedAsync(s.CustomerId, s.OrderNo, "CG001", s.BatchCode, 10, 4.25m, CancellationToken.None);
        await notifier.NotifyReceiptRecordedForAcceptanceAsync(s.CustomerId, s.OrderNo, "CG001", s.BatchCode, 10, 4.2m, CancellationToken.None);
        await notifier.NotifyClaimUpdatedAsync(s.CustomerId, s.OperatorId, "KN001", s.OrderNo, "admin_decided", true, 350_000m, "Hoàn tiền 1 con yếu", CancellationToken.None);

        // Kiểm tra phân bổ người nhận ở các nhóm chính
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("chốt vốn thành công"));
        Assert.Equal(2, fake.Sent.Count(m => (m.To == s.Inv1Email || m.To == s.Inv2Email) && m.Subject.Contains("góp vốn thành công")));
        Assert.Contains(fake.Sent, m => m.To == s.Inv1Email && m.Subject.Contains("huỷ gọi vốn"));
        Assert.Equal(2, fake.Sent.Count(m => (m.To == s.Inv1Email || m.To == s.Inv2Email) && m.Subject.Contains("giải ngân")));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("bảng quyết toán"));
        Assert.Equal(2, fake.Sent.Count(m => (m.To == s.Inv1Email || m.To == s.Inv2Email) && m.Subject.Contains("góp ý quyết toán")));
        // Doanh thu và phần còn lại là hai số khác nhau, thông báo phải nói rõ từng số.
        Assert.All(fake.Sent.Where(m => m.Subject.Contains("quyết toán")),
            m => Assert.Contains("40.000.000 đ, còn lại sau phí và chi phí 35.000.000 đ", m.TextBody));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("cần chỉnh sửa"));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("đã được duyệt"));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("Đơn đặt mua trước mới"));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("Bằng chứng #88"));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("Hoàn tất kiểm đầu vào"));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("mở bán (Selling)"));
        Assert.Contains(fake.Sent, m => m.To == s.QcEmail && m.Subject.Contains("Kiểm lại lần 2"));
        Assert.Contains(fake.Sent, m => m.To == s.CustomerEmail && m.Subject.Contains("đã xuất kho") && m.TextBody.Contains("4,25 kg cân xuất"));
        Assert.Contains(fake.Sent, m => m.To == s.CustomerEmail && m.Subject.Contains("biên bản nghiệm thu"));
        Assert.Contains(fake.Sent, m => m.To == s.CustomerEmail && m.Subject.Contains("Kết quả xử lý khiếu nại"));
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("Quyết định Admin cho khiếu nại"));
    }

    [Fact]
    public async Task Harvest_schedule_emails_reach_each_audience_with_working_links()
    {
        var s = await SeedAsync();
        var adminEmail = $"admin-{Guid.NewGuid():N}"[..16] + "@gmail.com";
        await using (var seed = fixture.OpenDb())
        {
            var admin = new AppUser { Email = adminEmail, FullName = "Quản Trị", PasswordHash = "x", Status = "Active" };
            seed.AppUsers.Add(admin);
            seed.AppUserRoles.Add(new AppUserRole { User = admin, RoleCode = "PlatformAdmin" });
            await seed.SaveChangesAsync();
        }
        var fake = new CapturingEmailSender();
        await using var db = fixture.OpenDb();
        var notifier = new WorkflowEmailNotifier(db, fake, Options.Create(new EmailOptions { WebBaseUrl = "https://crabshare.vercel.app" }),
            NullLogger<WorkflowEmailNotifier>.Instance);
        var due = new DateOnly(2027, 1, 20);

        await notifier.NotifyHarvestScheduleAsync(new HarvestNotice(s.BatchId, s.BatchCode, s.OperatorId, HarvestNoticeKind.EarlyHarvest, 6, due,
            "Bệnh hoặc dấu hiệu yếu", ToOperator: false, ToAdmins: true, ToInvestors: true, ToBuyers: true), CancellationToken.None);
        await notifier.NotifyHarvestScheduleAsync(new HarvestNotice(s.BatchId, s.BatchCode, s.OperatorId, HarvestNoticeKind.OverdueEscalated, 4, due,
            null, ToOperator: true, ToAdmins: true, ToInvestors: true, ToBuyers: true), CancellationToken.None);
        await notifier.NotifyHarvestScheduleAsync(new HarvestNotice(s.BatchId, s.BatchCode, s.OperatorId, HarvestNoticeKind.ExtensionApproved, 5, due.AddDays(5),
            null, ToOperator: true, ToAdmins: false, ToInvestors: true, ToBuyers: true), CancellationToken.None);

        // Thu hoạch sớm: Admin, hai nhà đầu tư và khách đặt trước; người nuôi tự bấm nên không nhận.
        Assert.Contains(fake.Sent, m => m.To == adminEmail && m.Subject.Contains("thu hoạch sớm 6 ngày") && m.TextBody.Contains("Bệnh hoặc dấu hiệu yếu"));
        Assert.Equal(2, fake.Sent.Count(m => (m.To == s.Inv1Email || m.To == s.Inv2Email) && m.Subject.Contains("bắt đầu thu hoạch")));
        Assert.Contains(fake.Sent, m => m.To == s.CustomerEmail && m.Subject.Contains("sẵn sớm hơn"));
        Assert.DoesNotContain(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("sớm"));

        // Quá hạn hơn ngưỡng: mọi bên đều nhận, người nuôi được dặn gọi bên cam kết thu mua (nếu Lô có).
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("quá hạn 4 ngày, đã báo Admin"));
        Assert.Contains(fake.Sent, m => m.To == adminEmail && m.Subject.Contains("quá hạn thu hoạch 4 ngày"));
        Assert.Equal(2, fake.Sent.Count(m => (m.To == s.Inv1Email || m.To == s.Inv2Email) && m.Subject.Contains("chậm thu hoạch 4 ngày")));
        Assert.Contains(fake.Sent, m => m.To == s.CustomerEmail && m.Subject.Contains("giao trễ"));

        // Gia hạn được duyệt: người nuôi, nhà đầu tư, khách; ngày mới nằm trong thư.
        Assert.Contains(fake.Sent, m => m.To == s.OwnerEmail && m.Subject.Contains("được gia hạn 5 ngày"));
        Assert.Contains(fake.Sent, m => m.To == s.CustomerEmail && m.Subject.Contains("dời ngày") && m.TextBody.Contains("25/01/2027"));
        Assert.DoesNotContain(fake.Sent, m => m.To == adminEmail && m.Subject.Contains("gia hạn"));

        // Liên kết trỏ tới trang có thật của từng bên.
        Assert.All(fake.Sent.Where(m => m.To == s.CustomerEmail), m => Assert.Contains("https://crabshare.vercel.app/customer", m.HtmlBody));
        Assert.All(fake.Sent.Where(m => m.To == s.Inv1Email), m => Assert.Contains($"/investor/portfolio/{s.BatchCode}", m.HtmlBody));
        Assert.All(fake.Sent.Where(m => m.To == s.OwnerEmail), m => Assert.Contains($"/operator/batches/{s.BatchCode}", m.HtmlBody));
    }

    [Fact]
    public async Task Operator_signature_emails_remind_the_owner_then_tell_the_investor_the_choices()
    {
        var s = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        var contractNo = "HD-" + Guid.NewGuid().ToString("N")[..12];
        long contractId;
        await using (var seed = fixture.OpenDb())
        {
            var contract = new InvestmentContract
            {
                ContractNo = contractNo, ContributionId = await seed.Contributions.Where(c => c.BatchId == s.BatchId).Select(c => c.ContributionId).SingleAsync(),
                Template = new ContractTemplate { VersionCode = "EM-" + contractNo[3..], ContentHash = new string('a', 64), Status = "Retired", CreatedAt = now, UpdatedAt = now },
                Status = "InvestorSigned", SigningMethod = "DigitalSignature", DraftHash = new string('b', 64), CreatedAt = now, UpdatedAt = now,
            };
            seed.InvestmentContracts.Add(contract);
            await seed.SaveChangesAsync();
            contractId = contract.ContractRecordId;
        }
        var fake = new CapturingEmailSender();
        await using var db = fixture.OpenDb();
        IWorkflowEmailNotifier notifier = new WorkflowEmailNotifier(db, fake, Options.Create(new EmailOptions { WebBaseUrl = "https://crabshare.vercel.app" }),
            NullLogger<WorkflowEmailNotifier>.Instance);
        var due = new DateTimeOffset(2027, 1, 20, 3, 30, 0, TimeSpan.Zero);

        await notifier.NotifyOperatorSignatureDueAsync(contractId, due, CancellationToken.None);
        await notifier.NotifyOperatorSignatureOverdueAsync(contractId, scanPending: false, CancellationToken.None);
        await notifier.NotifyOperatorSignatureOverdueAsync(contractId, scanPending: true, CancellationToken.None);

        Assert.Equal([s.OwnerEmail, s.Inv1Email, s.Inv1Email], fake.Sent.Select(m => m.To));
        Assert.All(fake.Sent, m => Assert.Contains("12.000.000 đ", m.TextBody));
        Assert.All(fake.Sent, m => Assert.Contains(contractNo, m.TextBody));
        var reminder = fake.Sent[0];
        Assert.Contains("Nhắc bạn ký", reminder.Subject);
        Assert.Contains("20/01/2027 10:30 (UTC+7)", reminder.TextBody);
        Assert.Contains($"https://crabshare.vercel.app/operator/contract?id={contractId}", reminder.TextBody);

        var overdue = fake.Sent[1];
        Assert.Contains("chưa ký hợp đồng", overdue.Subject);
        Assert.Contains("24 giờ", overdue.TextBody);
        Assert.Contains("chờ người nuôi ký", overdue.TextBody);
        Assert.Contains("rút lại và được hoàn đủ 100% số tiền đã chuyển", overdue.TextBody);
        Assert.Contains($"https://crabshare.vercel.app/investor/contribute/{s.BatchCode}", overdue.TextBody);
        Assert.Contains("Xem và rút lại", overdue.TextBody);

        // Bản ký tay còn chờ Admin: không nói người nuôi chưa ký, nhà đầu tư vẫn có đủ hai lựa chọn.
        var waiting = fake.Sent[2];
        Assert.Contains("vẫn chờ Admin đối chiếu", waiting.Subject);
        Assert.DoesNotContain("chưa ký", waiting.Subject + waiting.TextBody);
        Assert.Contains("tiếp tục chờ, hoặc rút lại và được hoàn đủ 100% số tiền đã chuyển", waiting.TextBody);
        Assert.Contains($"https://crabshare.vercel.app/investor/contribute/{s.BatchCode}", waiting.TextBody);
        Assert.Contains("Xem và rút lại", waiting.TextBody);
        // Người đọc thấy tên Lô, mã Lô chỉ còn trong đường dẫn.
        Assert.All(fake.Sent, m => Assert.Contains("hợp đồng Lô Email Test", m.Subject));
        Assert.All(fake.Sent, m => Assert.Contains("cho Lô Email Test", m.TextBody));
        Assert.All(fake.Sent, m => Assert.DoesNotContain(s.BatchCode, m.Subject + m.TextBody.Replace($"/investor/contribute/{s.BatchCode}", "")));
    }

    [Fact]
    public async Task Continues_sending_to_other_investors_even_if_one_recipient_fails()
    {
        var s = await SeedAsync();
        var partiallyFailing = new CapturingEmailSender(failRecipient: s.Inv1Email);
        await using var db = fixture.OpenDb();
        var notifier = new WorkflowEmailNotifier(db, partiallyFailing, Options.Create(new EmailOptions()),
            NullLogger<WorkflowEmailNotifier>.Instance);

        await notifier.NotifyDisbursementToInvestorsAsync(s.BatchId, s.BatchCode, 5_000_000m, "CHI00000077", CancellationToken.None);

        var sent = Assert.Single(partiallyFailing.Sent);
        Assert.Equal(s.Inv2Email, sent.To);
    }

    [Fact]
    public async Task NotifyQcAssignedAsync_includes_farm_location_contact_and_maps_link()
    {
        var s = await SeedAsync();
        var now = DateTimeOffset.UtcNow;
        await using (var setupDb = fixture.OpenDb())
        {
            var party = new Party
            {
                LegalName = "Trại Cua Thử Nghiệm",
                PartyType = "Household",
                Representative = "Nguyễn Văn Nuôi",
                Phone = "0909888777",
                VerificationStatus = "Verified",
                CreatedAt = now,
                UpdatedAt = now,
            };
            setupDb.Parties.Add(party);
            await setupDb.SaveChangesAsync();

            var farm = await setupDb.Operators.SingleAsync(o => o.OperatorId == s.OperatorId);
            farm.PartyId = party.PartyId;
            setupDb.PartySites.Add(new PartySite
            {
                PartyId = party.PartyId,
                SiteCode = "TRAI-EM-01",
                SiteType = "Farm",
                Name = "Trại cua Năm Căn A1",
                AddressLine = "Ấp Chà Là, Xã Tam Giang",
                Province = "Cà Mau",
                Latitude = 8.760100m,
                Longitude = 105.050200m,
                ContactName = "Chú Năm",
                ContactPhone = "0911222333",
                IsDefault = true,
                Status = "Active",
                CreatedAt = now,
                UpdatedAt = now,
            });
            await setupDb.SaveChangesAsync();
        }

        var fake = new CapturingEmailSender();
        await using var db = fixture.OpenDb();
        var notifier = new WorkflowEmailNotifier(db, fake, Options.Create(new EmailOptions { WebBaseUrl = "https://crabshare.vercel.app" }),
            NullLogger<WorkflowEmailNotifier>.Instance);

        await notifier.NotifyQcAssignedAsync(s.QcId, QcAssignmentKinds.SiteVisit, s.BatchCode, $"Thăm trại Lô {s.BatchCode}", null, CancellationToken.None);

        var sent = Assert.Single(fake.Sent);
        Assert.Equal(s.QcEmail, sent.To);
        Assert.Contains("Trại cua Năm Căn A1", sent.TextBody);
        Assert.Contains("Ấp Chà Là, Xã Tam Giang, Cà Mau", sent.TextBody);
        Assert.Contains("Chú Năm (0911222333)", sent.TextBody);
        Assert.Contains("https://www.google.com/maps/search/?api=1&query=8.760100,105.050200", sent.TextBody);
        Assert.Contains("/qc/site-visits", sent.TextBody);
        Assert.DoesNotContain("/qc/tasks", sent.TextBody);
        Assert.Contains("Trại cua Năm Căn A1", sent.HtmlBody);
        Assert.Contains("<br />", sent.HtmlBody);
        Assert.Contains("https://crabshare.vercel.app/qc/site-visits", sent.HtmlBody);
    }
}
