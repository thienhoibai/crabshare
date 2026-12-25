using CrabShare.Api.Features.Batches;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Thông báo của buổi thu hoạch được xếp hàng trong giao dịch và chỉ gửi sau khi đã ghi xong. Cùng khoá sự kiện thì một người
/// chỉ nhận một lần, kể cả khi hai tiến trình nền cùng quét.
/// </summary>
public sealed class HarvestOutbox(AppDbContext db, InboxWriter inbox, IEmailSender email, IOptions<EmailOptions> options, ICurrentUser me,
    ILogger<HarvestOutbox> log)
{
    private enum Audience { Admins, User, Farmer }
    private readonly List<(Audience To, long Id, InboxMessage Message, bool Mail)> pending = [];

    public void ToAdmins(string title, string body, string key, EmailTone tone = EmailTone.Warning, bool mail = true)
        => pending.Add((Audience.Admins, 0, new InboxMessage("Thu hoạch", title, body, "/admin/qc", tone, key), mail));

    public void ToQc(long qcUserId, string batchCode, string title, string body, string key, EmailTone tone = EmailTone.Brand, bool mail = true)
        => pending.Add((Audience.User, qcUserId, new InboxMessage("Thu hoạch", title, body, $"/qc/grading/{Uri.EscapeDataString(batchCode)}", tone, key), mail));

    public void ToFarmer(long operatorId, string batchCode, string title, string body, string key, EmailTone tone = EmailTone.Brand, bool mail = true)
        => pending.Add((Audience.Farmer, operatorId, new InboxMessage("Thu hoạch", title, body, $"/operator/batches/{Uri.EscapeDataString(batchCode)}", tone, key), mail));

    /// <summary>Bỏ thông báo đã xếp khi giao dịch chạy lại.</summary>
    public void Clear() => pending.Clear();

    public async Task FlushAsync(CancellationToken ct)
    {
        var queued = pending.ToList();
        pending.Clear();
        foreach (var (to, id, original, mail) in queued)
        {
            try
            {
                List<long> users = to switch
                {
                    Audience.Admins => await db.AppUserRoles.AsNoTracking().Where(r => r.RoleCode == Roles.PlatformAdmin && r.User.Status == "Active")
                        .Select(r => r.UserId).Distinct().ToListAsync(ct),
                    Audience.Farmer => await db.OperatorMembers.AsNoTracking().Where(m => m.OperatorId == id && m.User.Status == "Active")
                        .Select(m => m.UserId).ToListAsync(ct),
                    _ => [id],
                };
                var fresh = await inbox.PushAsync(me.IsAuthenticated ? users.Where(u => u != me.UserId) : users, original, ct);
                if (!mail || fresh.Count == 0) continue;
                var named = await LotNames.ForAsync(db, [original.Title, original.Body], ct);
                var message = original with { Title = named(original.Title), Body = named(original.Body) };
                var baseUrl = (options.Value.WebBaseUrl ?? "").TrimEnd('/');
                foreach (var u in await db.AppUsers.AsNoTracking().Where(u => fresh.Contains(u.UserId) && u.Status == "Active")
                             .Select(u => new { u.Email, u.FullName }).ToListAsync(ct))
                {
                    var (html, text) = EmailTemplateRenderer.Render(message.Category, message.Tone, message.Category, u.FullName, message.Title,
                        message.Body, "Mở trên web", baseUrl + message.Link);
                    await email.SendAsync(new EmailMessage(u.Email, $"[CrabShare] {message.Title}", html, text), ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Không gửi được thông báo thu hoạch '{Title}'", original.Title);
            }
        }
    }
}
