using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Tests;

[Trait("Category", "Database")]
public sealed class InboxTests(OperatorDatabaseFixture fixture) : IClassFixture<OperatorDatabaseFixture>
{
    private sealed class FakeUser(long id) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public long UserId => id;
        public long? OperatorId => null;
        public bool IsInRole(string role) => false;
        public long RequireOperatorId() => throw new InvalidOperationException();
    }

    private sealed class Mailbox : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct) { Sent.Add(message); return Task.CompletedTask; }
    }

    private sealed class Warnings : ILogger<WorkflowNotices>
    {
        public List<string> Items { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (level >= LogLevel.Warning) Items.Add($"{format(state, ex)} {ex?.Message}");
        }
    }

    private InboxWriter Writer() => new(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<InboxWriter>.Instance);

    private WorkflowNotices Notices(AppDbContext db, ICurrentUser me, Mailbox mail, Warnings log) =>
        new(db, Writer(), mail, Options.Create(new EmailOptions { WebBaseUrl = "https://web.test" }), me, TimeProvider.System, new CrabShare.Api.Common.Parameters.PlatformParameters(db, TimeProvider.System), log);

    private async Task<long> UserAsync(string? role = null)
    {
        await using var db = fixture.OpenDb();
        var user = new AppUser { Email = $"in-{Guid.NewGuid():N}@gmail.com", FullName = "Người Thử", PasswordHash = "x", Status = "Active" };
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();
        if (role is not null)
        {
            db.AppUserRoles.Add(new AppUserRole { UserId = user.UserId, RoleCode = role });
            await db.SaveChangesAsync();
        }
        return user.UserId;
    }

    [Fact]
    public async Task Each_event_reaches_a_person_once_and_only_the_owner_can_read_it()
    {
        long an = await UserAsync(), binh = await UserAsync();
        var message = new InboxMessage("Duyệt Lô", "Lô chờ duyệt", "Kiểm tra rồi duyệt.", "/admin/batches/A1", EmailTone.Warning, $"k-{an}");
        Assert.Equal([an], await Writer().PushAsync([an, an], message, default));
        Assert.Equal([binh], await Writer().PushAsync([an, binh], message, default));

        await using var db = fixture.OpenDb();
        var mine = new InboxController(db, new FakeUser(an), TimeProvider.System);
        var pulse = Value(await mine.Pulse(default));
        Assert.Equal(1, pulse.Unread);
        var item = Assert.Single(Value(await mine.List(null, 15, default)).Items);
        Assert.Equal(("Lô chờ duyệt", "/admin/batches/A1", false), (item.Title, item.Link, item.Read));

        // Người khác đánh dấu đã đọc bằng id của An thì thông báo của An không đổi.
        await new InboxController(db, new FakeUser(binh), TimeProvider.System).Read(new InboxReadRequest(item.Id, null), default);
        Assert.Equal(1, Value(await mine.Pulse(default)).Unread);
        await mine.Read(new InboxReadRequest(null, pulse.LatestId), default);
        Assert.Equal(0, Value(await mine.Pulse(default)).Unread);
        Assert.True(Assert.Single(Value(await mine.List(null, 15, default)).Items).Read);
    }

    [Fact]
    public async Task Older_pages_continue_from_the_last_item()
    {
        var user = await UserAsync();
        for (var i = 1; i <= 5; i++) await Writer().PushAsync([user], new InboxMessage("Thử", $"Tin {i}", "Nội dung", null), default);
        await using var db = fixture.OpenDb();
        var inbox = new InboxController(db, new FakeUser(user), TimeProvider.System);
        var first = Value(await inbox.List(null, 3, default));
        Assert.Equal(["Tin 5", "Tin 4", "Tin 3"], first.Items.Select(i => i.Title));
        Assert.True(first.HasMore);
        var second = Value(await inbox.List(first.Items[^1].Id, 3, default));
        Assert.Equal(["Tin 2", "Tin 1"], second.Items.Select(i => i.Title));
        Assert.False(second.HasMore);
    }

    [Fact]
    public async Task Every_notice_query_runs_on_the_real_schema()
    {
        await using var db = fixture.OpenDb();
        var log = new Warnings();
        var notices = Notices(db, new FakeUser(await UserAsync()), new Mailbox(), log);
        foreach (var notice in Enum.GetValues<Notice>()) await notices.SendAsync(notice, "999999", default);
        await notices.SweepAsync(TimeSpan.FromHours(1), default);
        Assert.Empty(log.Items);
    }

    [Fact]
    public async Task Farm_submission_reaches_admins_by_web_and_email_but_not_the_sender()
    {
        var admin = await UserAsync(Roles.PlatformAdmin);
        var owner = await UserAsync();
        await using var db = fixture.OpenDb();
        var farm = new Operator { LegalName = "Trại Báo Tin", TaxCode = Guid.NewGuid().ToString("N")[..14], BusinessRegNo = "IN-1", FarmAddress = "Cà Mau", Status = "Submitted", SubmittedAt = DateTimeOffset.UtcNow };
        farm.OperatorMembers.Add(new OperatorMember { UserId = owner, MemberRole = "Owner", JoinedAt = DateTimeOffset.UtcNow });
        db.Operators.Add(farm);
        await db.SaveChangesAsync();
        var mail = new Mailbox();
        var log = new Warnings();
        var notices = Notices(db, new FakeUser(owner), mail, log);
        await notices.SendAsync(Notice.OperatorSubmitted, "", default);
        await notices.SendAsync(Notice.OperatorSubmitted, "", default); // gửi lại cùng lần nộp

        Assert.Empty(log.Items);
        var got = await db.UserNotifications.AsNoTracking().SingleAsync(n => n.UserId == admin);
        Assert.Equal($"/admin/operators/{farm.OperatorId}", got.Link);
        Assert.False(await db.UserNotifications.AnyAsync(n => n.UserId == owner));
        var address = await db.AppUsers.Where(u => u.UserId == admin).Select(u => u.Email).SingleAsync();
        Assert.Contains($"https://web.test/admin/operators/{farm.OperatorId}", Assert.Single(mail.Sent, m => m.To == address).HtmlBody);
    }

    private static T Value<T>(ActionResult<T> result) => (T)((OkObjectResult)result.Result!).Value!;
}
