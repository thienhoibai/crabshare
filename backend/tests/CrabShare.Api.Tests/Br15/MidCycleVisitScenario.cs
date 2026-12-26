using System.Collections.Concurrent;
using System.Net.Http.Headers;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>CSDL riêng, đồng hồ giả và hộp thư giả cho lịch thăm trại giữa vụ; tự phân được bật sẵn.</summary>
public sealed class MidCycleVisitFixture : SurvivalVoteFixture, IAsyncLifetime
{
    public CapturingMailbox Mailbox { get; } = new();

    protected override void Configure(IWebHostBuilder builder)
    {
        base.Configure(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IEmailSender>(Mailbox));
    }

    async Task IAsyncLifetime.InitializeAsync()
    {
        await InitializeAsync();
        await SetParameterAsync("MidCycleVisitAutoAssignEnabled", 1);
    }

    /// <summary>Thêm giá trị mới có hiệu lực trước mọi mốc của đồng hồ giả (bảng tham số không cho sửa giá trị cũ).</summary>
    public async Task SetParameterAsync(string key, decimal value)
    {
        await using var db = OpenDb();
        var last = await db.PlatformParameters.Where(p => p.ParamKey == key).MaxAsync(p => (DateTimeOffset?)p.EffectiveFrom);
        db.PlatformParameters.Add(new PlatformParameter
        {
            ParamKey = key, Value = value, EffectiveFrom = (last ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).AddSeconds(1),
            Note = "Kiểm thử lịch thăm trại", CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }
}

public sealed class CapturingMailbox : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    /// <summary>Địa chỉ mà máy chủ thư đang từ chối.</summary>
    public string? FailFor { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (message.To == FailFor) throw new InvalidOperationException("SMTP tạm lỗi");
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Lô CreditA1 chu kỳ 30 ngày, thả chính thức lúc 09:00 ngày 01/03/2027 nên E là 09:00 ngày 16/03/2027.
/// Khung hợp lệ đầu tiên là 10:00–12:00 cùng ngày.
/// </summary>
public sealed class MidCycleVisitScenario
{
    public static readonly TimeSpan Vn = TimeSpan.FromHours(7);
    public static readonly DateTimeOffset StockedAt = new(2027, 3, 1, 9, 0, 0, Vn);
    public static readonly DateTimeOffset E = new(2027, 3, 16, 9, 0, 0, Vn);

    private readonly MidCycleVisitFixture f;

    private MidCycleVisitScenario(MidCycleVisitFixture f, SurvivalVoteScenario.Lot lot, IReadOnlyList<long> qcs, long investorId)
        => (this.f, Lot, Qcs, InvestorId) = (f, lot, qcs, investorId);

    public SurvivalVoteScenario.Lot Lot { get; }
    public IReadOnlyList<long> Qcs { get; }
    public long InvestorId { get; }

    /// <param name="qcs">Số QC hợp lệ; QC của các ca trước bị gỡ quyền để mỗi ca biết chính xác ai có thể được mời.</param>
    /// <param name="receiptReleased">Mốc nhận cua đã giải ngân từ trước (một giờ sau khi thả).</param>
    public static async Task<MidCycleVisitScenario> ArrangeAsync(MidCycleVisitFixture f, int qcs = 2, bool receiptReleased = true)
    {
        f.Clock.SetUtcNow(StockedAt);
        var (lot, investors, _) = await SurvivalVoteScenario.StockedAsync(f, 20);
        await using (var db = f.OpenDb())
            await db.AppUserRoles.Where(r => r.RoleCode == Roles.QcInspector).ExecuteDeleteAsync();
        var ids = new List<long>();
        for (var i = 0; i < qcs; i++) ids.Add(await f.CreateUserAsync("QC thăm trại", Roles.QcInspector));
        var scenario = new MidCycleVisitScenario(f, lot, ids, investors[0]);
        if (receiptReleased) await scenario.ReleaseReceiptAsync(StockedAt.AddHours(1));
        return scenario;
    }

    public async Task ReleaseReceiptAsync(DateTimeOffset at)
    {
        await using var db = f.OpenDb();
        await db.DisbursementTranches.Where(t => t.BatchId == Lot.BatchId && t.MilestoneKind == "Receipt")
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, "Released").SetProperty(t => t.ReleasedAt, at));
    }

    /// <summary>Đặt đồng hồ rồi chạy một lượt điều phối cho riêng Lô này.</summary>
    public async Task SweepAsync(DateTimeOffset? at = null)
    {
        if (at is { } moment) f.Clock.SetUtcNow(moment);
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MidCycleVisitScheduler>().SweepBatchAsync(Lot.BatchId, CancellationToken.None);
    }

    public async Task<List<QcAssignment>> VisitsAsync()
    {
        await using var db = f.OpenDb();
        return await db.QcAssignments.AsNoTracking()
            .Where(a => a.BatchId == Lot.BatchId && a.AssignmentKind == QcAssignmentKinds.SiteVisit && a.TargetType == "Batch")
            .OrderBy(a => a.QcRecordId).ToListAsync();
    }

    public async Task<QcAssignment?> ActiveAsync() => (await VisitsAsync()).SingleOrDefault(a => a.Status == "Assigned");

    public async Task<List<QcVisitDispatch>> RoundsAsync()
    {
        await using var db = f.OpenDb();
        return await db.QcVisitDispatches.AsNoTracking().Where(d => d.BatchId == Lot.BatchId).OrderBy(d => d.RoundNo).ToListAsync();
    }

    public async Task<List<QcVisitAlert>> AlertsAsync(string kind = "NoConfirmedQc")
    {
        await using var db = f.OpenDb();
        return await db.QcVisitAlerts.AsNoTracking().Where(a => a.BatchId == Lot.BatchId && a.Kind == kind).OrderBy(a => a.AlertId).ToListAsync();
    }

    /// <summary>Thông báo lịch QC về Lô này trong chuông của một người.</summary>
    public async Task<List<UserNotification>> BellAsync(long userId)
    {
        await using var db = f.OpenDb();
        return await db.UserNotifications.AsNoTracking()
            .Where(n => n.UserId == userId && n.Category == QcNotices.Category && n.Title.Contains(Lot.Code)).OrderBy(n => n.UserRecordId).ToListAsync();
    }

    /// <summary>Email lịch QC về Lô này. Thao tác của người dùng gửi thư ở nền nên chờ tới khi không còn thư đang gửi.</summary>
    public async Task<List<QcNotice>> MailAsync(long userId)
    {
        for (var i = 0; ; i++)
        {
            await using var db = f.OpenDb();
            var mails = await db.QcNotices.AsNoTracking().Where(n => n.BatchId == Lot.BatchId && n.RecipientUserId == userId).OrderBy(n => n.NoticeId).ToListAsync();
            if (i == 100 || mails.All(n => n.Attempts > 0 && n.ClaimedUntil == null)) return mails;
            await Task.Delay(100);
        }
    }

    /// <summary>Loại sự kiện của một thông báo, đọc từ khoá: "mcv:12:accepted" → "accepted".</summary>
    public static string EventOf(UserNotification n) => n.DedupeKey!.Split(':')[^1];

    /// <summary>Thông báo sự cố (không tính thông báo phân công thường) mà Admin nhận về Lô này.</summary>
    public async Task<List<UserNotification>> AdminIncidentsAsync() => (await BellAsync(f.AdminId)).Where(n => n.Tone == "Danger").ToList();

    /// <summary>Ghi QC đã trả lời mà không qua API, để bài kiểm tra chỉ xét phần điều phối.</summary>
    public async Task AcceptAsync(long assignmentId)
    {
        await using var db = f.OpenDb();
        await db.QcAssignments.Where(a => a.QcRecordId == assignmentId).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.ResponseStatus, "Accepted").SetProperty(a => a.RespondedAt, f.Clock.GetUtcNow()));
    }

    /// <summary>QC đang giữ chỗ khung này vì một đơn mua khác.</summary>
    public async Task OccupyAsync(long qcUserId, DateOnly date, params string[] slots)
    {
        await using var db = f.OpenDb();
        foreach (var slot in slots)
            db.QcAssignments.Add(new QcAssignment
            {
                AssignmentKind = QcAssignmentKinds.IncomingInspection, BatchId = Lot.BatchId, TargetType = "ProcurementOrder",
                TargetId = 9_000_000 + f.Next(), QcUserId = qcUserId, AssignedAt = f.Clock.GetUtcNow(), Status = "Assigned",
                ScheduledDate = date, ScheduledSlotCode = slot, SchedulePurpose = "Initial", ResponseStatus = "Accepted",
            });
        await db.SaveChangesAsync();
    }

    /// <summary>Thêm một lịch tự phân trực tiếp của Lô khác cùng ngày cho QC (để đủ điều kiện ≥2 lô khác nhau khi thử Decline).</summary>
    public async Task<QcAssignment> AddAutoBatchSameDayAsync(long qcUserId, DateOnly date, string slot = "S14_16",
        string kind = QcAssignmentKinds.SiteVisit, string targetType = "Batch", string purpose = "MidCycle",
        string source = QcResponsePolicy.SourceAutoSchedule, string responseStatus = "Pending",
        DateTimeOffset? responseDueAt = null, long? batchId = null, long? targetId = null)
    {
        var savedClock = f.Clock.GetUtcNow();
        List<long> existingQcs;
        await using (var db0 = f.OpenDb())
            existingQcs = await db0.AppUserRoles.Where(r => r.RoleCode == Roles.QcInspector).Select(r => r.UserId).ToListAsync();
        var otherBatchId = batchId ?? (await SurvivalVoteScenario.StockedAsync(f, 20)).Lot.BatchId;
        f.Clock.SetUtcNow(savedClock);
        await using var db = f.OpenDb();
        await db.AppUserRoles.Where(r => r.RoleCode == Roles.QcInspector && !existingQcs.Contains(r.UserId)).ExecuteDeleteAsync();
        var siteId = await db.Batches.Where(b => b.BatchId == otherBatchId).Select(b => b.DispatchSiteId).SingleAsync();
        var a = new QcAssignment
        {
            AssignmentKind = kind, BatchId = otherBatchId, TargetType = targetType,
            TargetId = targetId ?? (targetType == "Batch" ? otherBatchId : 9_100_000 + f.Next()),
            QcUserId = qcUserId, AssignedAt = savedClock, Status = "Assigned",
            ScheduledDate = date, ScheduledSlotCode = slot, SchedulePurpose = purpose,
            AssignmentSource = source, ResponseStatus = responseStatus,
            ResponseDueAt = responseDueAt ?? savedClock.AddHours(2), ScheduleVersion = 1,
            ScheduleSiteId = siteId, ScheduleRoundKey = $"MC-{otherBatchId}-1",
        };
        db.QcAssignments.Add(a);
        await db.SaveChangesAsync();
        return a;
    }

    public async Task AddReportAsync(DateTimeOffset at, int seen = 5, int expected = 5, long? assignmentId = null)
    {
        await using var db = f.OpenDb();
        if (assignmentId is null)
        {
            var visit = new QcAssignment
            {
                AssignmentKind = QcAssignmentKinds.SiteVisit, BatchId = Lot.BatchId, TargetType = "Batch", TargetId = Lot.BatchId,
                QcUserId = Qcs.Count > 0 ? Qcs[0] : f.AdminId, AssignedAt = at, CompletedAt = at, Status = "Completed", SchedulePurpose = "MidCycle",
            };
            db.QcAssignments.Add(visit);
            await db.SaveChangesAsync();
            assignmentId = visit.QcRecordId;
        }
        else
            await db.QcAssignments.Where(a => a.QcRecordId == assignmentId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, "Completed").SetProperty(a => a.CompletedAt, at));
        db.SiteVisitReports.Add(new SiteVisitReport
        {
            ReportNo = $"TT{Guid.NewGuid():N}"[..12].ToUpperInvariant(), BatchId = Lot.BatchId, QcAssignmentId = assignmentId.Value,
            QcUserId = Qcs.Count > 0 ? Qcs[0] : f.AdminId, VisitedAt = at, CreatedAt = at, Latitude = 8.76m, Longitude = 105.05m, BoxCodes = "0001",
            CrabsSeen = seen, ExpectedOccupiedBoxesCount = expected, CheckedBoxesCount = expected, Findings = "Biên bản mẫu", PhotoUri = "test/visit.jpg",
            PhotoSha256 = new string('a', 64), VisitPurpose = "MidCycle", VisitOutcome = seen < expected ? "Anomaly" : "Normal",
        });
        await db.SaveChangesAsync();
    }

    /// <summary>QC trả lời lịch qua API như trên ứng dụng.</summary>
    public async Task<HttpResponseMessage> RespondAsync(QcAssignment visit, string decision, string? reason = null, string? declineScope = null,
        int? version = null, long? asUser = null)
    {
        using var qc = f.Client(asUser ?? visit.QcUserId, Roles.QcInspector);
        return await Br15Fixture.PostJson(qc, $"/api/qc/site-visits/{visit.QcRecordId}/response",
            new { decision, reason, declineScope, scheduleVersion = version ?? visit.ScheduleVersion });
    }

    /// <summary>Mời QC lúc E − 48 giờ rồi để QC đó nhận lịch.</summary>
    public async Task<QcAssignment> AcceptedVisitAsync()
    {
        await SweepAsync(E.AddHours(-48));
        var visit = (await ActiveAsync())!;
        await Br15Fixture.Body(await RespondAsync(visit, "Accept"));
        return visit;
    }

    public async Task<string[]> RequiredBoxesAsync(QcAssignment visit)
    {
        using var qc = f.Client(visit.QcUserId, Roles.QcInspector);
        var tasks = await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"));
        return tasks.EnumerateArray().Single(t => t.GetProperty("assignmentId").GetInt64() == visit.QcRecordId)
            .GetProperty("requiredBoxCodes").EnumerateArray().Select(b => b.GetString()!).ToArray();
    }

    /// <summary>QC nộp biên bản: mặc định kiểm đúng các hộp được giao, đứng tại trại và hộp nào cũng có cua.</summary>
    public async Task<HttpResponseMessage> ReportAsync(QcAssignment visit, string[]? boxes = null, int? seen = null, string latitude = "8.7600",
        string? lateReason = null, long? asUser = null)
    {
        boxes ??= await RequiredBoxesAsync(visit);
        using var qc = f.Client(asUser ?? visit.QcUserId, Roles.QcInspector);
        using var form = new MultipartFormDataContent
        {
            { new StringContent(latitude), "Latitude" }, { new StringContent("105.0500"), "Longitude" },
            { new StringContent(string.Join(',', boxes)), "BoxCodes" }, { new StringContent((seen ?? boxes.Length).ToString()), "CrabsSeen" },
            { new StringContent("Hộp sạch, cua khoẻ"), "Findings" },
        };
        if (lateReason is not null) form.Add(new StringContent(lateReason), "LateReason");
        var photo = new ByteArrayContent(Photo());
        photo.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(photo, "Photo", "visit.png");
        return await qc.PostAsync($"/api/qc/site-visits/{visit.QcRecordId}/report", form);
    }

    private static byte[] Photo()
    {
        using var bitmap = new SkiaSharp.SKBitmap(64, 48);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap)) canvas.Clear(new SkiaSharp.SKColor((uint)Random.Shared.Next()));
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
