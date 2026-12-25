using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public static class QcNoticeKinds
{
    public const string Assigned = "Assigned";
    public const string VisitInvited = "VisitInvited";
    public const string VisitReminder = "VisitReminder";
    public const string VisitAccepted = "VisitAccepted";
    public const string VisitCancelled = "VisitCancelled";
    public const string VisitReported = "VisitReported";
    public const string VisitIncident = "VisitIncident";
}

public sealed record QcNoticeContent(string Kind, string Title, string Body, string Link, long? BatchId, long? AssignmentId, bool High = false);

/// <summary>
/// Thông báo lịch QC. Thông báo trên web (chuông của từng người) và email chờ gửi được ghi trong cùng giao dịch với nghiệp vụ;
/// email chỉ gửi sau khi giao dịch đã commit. Khoá sự kiện là duy nhất với mỗi người nhận ở mỗi kênh, nên phát lại sự kiện không báo
/// lần thứ hai và gửi lỗi chỉ gửi lại đúng thư đó.
/// </summary>
public sealed class QcNotices(AppDbContext db, TimeProvider clock, IWorkflowEmailNotifier email, IServiceScopeFactory scopes, ILogger<QcNotices> log)
{
    public const string Web = "Web";
    public const string Email = "Email";
    public const string Category = "Lịch QC";
    public const int MaxAttempts = 10;
    private const int SendBatch = 50;
    /// <summary>Dài hơn mọi lần gửi thật, để tiến trình khác không gửi trùng thư đang gửi.</summary>
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    public async Task AddAsync(string eventKey, IReadOnlyCollection<long> recipients, IReadOnlyCollection<string> channels, QcNoticeContent content, CancellationToken ct)
    {
        if (recipients.Count == 0) return;
        var now = clock.GetUtcNow();
        if (channels.Contains(Web))
        {
            var told = await db.UserNotifications.AsNoTracking().Where(n => recipients.Contains(n.UserId) && n.DedupeKey == eventKey)
                .Select(n => n.UserId).ToListAsync(ct);
            db.UserNotifications.AddRange(recipients.Distinct().Except(told).Select(userId => new UserNotification
            {
                UserId = userId, Category = Category, Title = Cut(content.Title, 200), Body = Cut(content.Body, 1500), Link = content.Link,
                Tone = (content.High ? EmailTone.Danger : EmailTone.Brand).ToString(), DedupeKey = eventKey, CreatedAt = now,
            }));
        }
        if (channels.Contains(Email))
        {
            var queued = await db.QcNotices.AsNoTracking().Where(n => n.EventKey == eventKey).Select(n => n.RecipientUserId).ToListAsync(ct);
            db.QcNotices.AddRange(recipients.Distinct().Except(queued).Select(userId => new QcNotice
            {
                EventKey = eventKey, RecipientUserId = userId, Kind = content.Kind, BatchId = content.BatchId, AssignmentId = content.AssignmentId,
                Title = Cut(content.Title, 200), Body = Cut(content.Body, 1500), Link = content.Link,
                Severity = content.High ? "High" : "Info", CreatedAt = now,
            }));
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Báo trên web cho mọi tài khoản Admin đang hoạt động; mỗi người một dòng để đọc riêng.</summary>
    public async Task ToAdminsAsync(string eventKey, QcNoticeContent content, CancellationToken ct)
    {
        var admins = await db.AppUserRoles.AsNoTracking()
            .Where(r => r.RoleCode == Roles.PlatformAdmin && r.User.Status == "Active").Select(r => r.UserId).ToListAsync(ct);
        await AddAsync(eventKey, admins, [Web], content, ct);
    }

    /// <summary>
    /// Gửi ngay ở nền sau khi thao tác của người dùng đã commit, để người bấm nút không phải chờ máy chủ thư.
    /// Tiến trình tắt giữa chừng thì lượt quét định kỳ gửi nốt.
    /// </summary>
    public void SendSoon(long batchId) => _ = Task.Run(async () =>
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<QcNotices>().SendPendingAsync(CancellationToken.None, batchId);
        }
        catch (Exception ex) { log.LogWarning(ex, "Chưa gửi được email lịch QC của Lô #{BatchId}, lượt quét sau sẽ gửi", batchId); }
    });

    /// <summary>Gửi các email còn chờ. Mỗi thư được giữ chỗ trước khi gửi nên hai tiến trình chạy cùng lúc không gửi trùng.</summary>
    public async Task SendPendingAsync(CancellationToken ct, long? batchId = null)
    {
        var now = clock.GetUtcNow();
        var due = await db.QcNotices.AsNoTracking()
            .Where(n => n.SentAt == null && n.Attempts < MaxAttempts && (n.ClaimedUntil == null || n.ClaimedUntil < now) && (batchId == null || n.BatchId == batchId))
            .OrderBy(n => n.NoticeId).Take(SendBatch).ToListAsync(ct);
        foreach (var notice in due)
        {
            var row = db.QcNotices.Where(n => n.NoticeId == notice.NoticeId && n.SentAt == null && n.Attempts == notice.Attempts);
            // Lời mời hoặc lời nhắc gửi trễ mà lịch đã đổi thì bỏ, tránh gọi QC tới một lịch không còn.
            if (notice.Kind is QcNoticeKinds.VisitInvited or QcNoticeKinds.VisitReminder &&
                !await db.QcAssignments.AnyAsync(a => a.QcRecordId == notice.AssignmentId && a.Status == "Assigned" && a.ResponseStatus == "Pending", ct))
            {
                await row.ExecuteUpdateAsync(s => s.SetProperty(n => n.Attempts, MaxAttempts).SetProperty(n => n.LastError, "Bỏ qua vì lịch đã đổi"), ct);
                continue;
            }
            var until = clock.GetUtcNow() + Lease;
            if (await row.ExecuteUpdateAsync(s => s.SetProperty(n => n.Attempts, n => n.Attempts + 1).SetProperty(n => n.ClaimedUntil, until), ct) == 0) continue;

            var error = await email.TrySendQcNoticeAsync(notice.RecipientUserId, notice.Title, notice.Body, notice.Link, notice.Severity == "High", ct);
            var claimed = db.QcNotices.Where(n => n.NoticeId == notice.NoticeId);
            if (error is null)
                await claimed.ExecuteUpdateAsync(s => s.SetProperty(n => n.SentAt, clock.GetUtcNow()).SetProperty(n => n.ClaimedUntil, (DateTimeOffset?)null)
                    .SetProperty(n => n.LastError, (string?)null), ct);
            else
            {
                log.LogWarning("Chưa gửi được email lịch QC #{NoticeId}, sẽ thử lại: {Error}", notice.NoticeId, error);
                await claimed.ExecuteUpdateAsync(s => s.SetProperty(n => n.ClaimedUntil, (DateTimeOffset?)null).SetProperty(n => n.LastError, Cut(error, 300)), ct);
            }
        }
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}
