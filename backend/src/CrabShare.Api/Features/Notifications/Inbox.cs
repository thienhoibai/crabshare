using CrabShare.Api.Features.Batches;
using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Notifications;

public sealed record InboxMessage(string Category, string Title, string Body, string? Link, EmailTone Tone = EmailTone.Brand, string? Key = null);

/// <summary>Ghi thông báo web. Dùng scope riêng nên không đụng dữ liệu đang theo dõi của nghiệp vụ; lỗi chỉ ghi log.</summary>
public sealed class InboxWriter(IServiceScopeFactory scopes, TimeProvider clock, ILogger<InboxWriter> log)
{
    /// <summary>Trả về những người vừa được báo; người đã nhận sự kiện này rồi (cùng Key) thì bỏ qua.</summary>
    public async Task<IReadOnlyList<long>> PushAsync(IEnumerable<long> userIds, InboxMessage message, CancellationToken ct)
    {
        var targets = userIds.Distinct().ToList();
        if (targets.Count == 0) return [];
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (message.Key is { } key)
            {
                var done = await db.UserNotifications.Where(n => targets.Contains(n.UserId) && n.DedupeKey == key).Select(n => n.UserId).ToListAsync(ct);
                targets = targets.Except(done).ToList();
                if (targets.Count == 0) return [];
            }
            var now = clock.GetUtcNow();
            db.UserNotifications.AddRange(targets.Select(id => new UserNotification
            {
                UserId = id, Category = Cut(message.Category, 60), Title = Cut(message.Title, 250), Body = Cut(message.Body, 1500),
                Link = message.Link is { Length: <= 300 } link && link.StartsWith('/') ? link : null,
                Tone = message.Tone.ToString(), DedupeKey = message.Key, CreatedAt = now,
            }));
            await db.SaveChangesAsync(ct);
            return targets;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return []; // lượt chạy song song đã báo sự kiện này
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không ghi được thông báo web '{Title}'", message.Title);
            return [];
        }
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

public sealed record InboxItem(long Id, string? Category, string Title, string Body, string? Link, string Tone, DateTimeOffset At, bool Read);
public sealed record InboxPage(IReadOnlyList<InboxItem> Items, bool HasMore);
/// <summary>Nhịp hỏi của màn hình: thông báo mới nhất và số chưa đọc.</summary>
public sealed record InboxPulse(long LatestId, int Unread);
/// <summary>Id: đánh dấu một thông báo; UpTo: đánh dấu mọi thông báo tới mốc này.</summary>
public sealed record InboxReadRequest(long? Id, long? UpTo);

[ApiController, Route("api/me/inbox"), Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class InboxController(AppDbContext db, ICurrentUser me, TimeProvider clock) : ControllerBase
{
    [HttpGet("pulse")]
    [EndpointSummary("Thông báo mới nhất và số chưa đọc; màn hình gọi mỗi 10 giây")]
    public async Task<ActionResult<InboxPulse>> Pulse(CancellationToken ct)
    {
        var mine = db.UserNotifications.AsNoTracking().Where(n => n.UserId == me.UserId);
        var latest = await mine.OrderByDescending(n => n.UserRecordId).Select(n => n.UserRecordId).FirstOrDefaultAsync(ct);
        return Ok(new InboxPulse(latest, latest == 0 ? 0 : await mine.CountAsync(n => n.ReadAt == null, ct)));
    }

    [HttpGet]
    [EndpointSummary("Danh sách thông báo của tôi, mới nhất trước; before = id nhỏ nhất đang có để tải tiếp")]
    public async Task<ActionResult<InboxPage>> List([FromQuery] long? before, [FromQuery, Range(1, 50)] int take = 15, CancellationToken ct = default)
    {
        var rows = await db.UserNotifications.AsNoTracking().Where(n => n.UserId == me.UserId && (before == null || n.UserRecordId < before))
            .OrderByDescending(n => n.UserRecordId).Take(take + 1)
            .Select(n => new InboxItem(n.UserRecordId, n.Category, n.Title, n.Body, n.Link, n.Tone ?? "Brand", n.CreatedAt, n.ReadAt != null)).ToListAsync(ct);
        // Thông báo cũ còn ghi mã Lô: đổi sang tên lúc đọc.
        var named = await LotNames.ForAsync(db, rows.SelectMany(r => new[] { r.Title, r.Body }), ct);
        return Ok(new InboxPage(rows.Take(take).Select(r => r with { Title = named(r.Title), Body = named(r.Body) }).ToList(), rows.Count > take));
    }

    [HttpPost("read")]
    [EndpointSummary("Đánh dấu đã đọc một thông báo hoặc mọi thông báo tới một mốc")]
    public async Task<IActionResult> Read(InboxReadRequest req, CancellationToken ct)
    {
        if (req.Id is null && req.UpTo is null) return NoContent();
        var now = clock.GetUtcNow();
        await db.UserNotifications.Where(n => n.UserId == me.UserId && n.ReadAt == null && (n.UserRecordId == req.Id || n.UserRecordId <= req.UpTo))
            .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now), ct);
        return NoContent();
    }
}
