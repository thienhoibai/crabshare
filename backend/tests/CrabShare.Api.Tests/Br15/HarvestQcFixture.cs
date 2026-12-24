using System.Net;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Đồng hồ giả: test đặt giờ Việt Nam, không đổi đồng hồ máy.</summary>
public sealed class VisitClock : TimeProvider
{
    private DateTimeOffset? now;
    public override DateTimeOffset GetUtcNow() => now ?? DateTimeOffset.UtcNow;
    public void Set(DateTimeOffset value) => now = value.ToUniversalTime();
    public void Reset() => now = null;
}

public sealed class HarvestQcFixture : Br15Fixture
{
    public VisitClock Clock { get; } = new();

    protected override void Configure(IWebHostBuilder builder)
    {
        // AI đo mai cố định: bản giả lập của ứng dụng sinh chiều dài theo nội dung ảnh nên thỉnh thoảng rơi sát ngưỡng.
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock)
            .AddSingleton<CrabShare.Api.Features.Grading.ICarapaceAi>(new FakeCarapaceAi()));
    }

    /// <summary>Giờ Việt Nam của hôm nay (theo ngày thật lúc dựng dữ liệu, vì ngày thu hoạch dự kiến là hôm đó).</summary>
    public static DateTimeOffset TodayVn(int hour, int minute = 0, int second = 0, int addDays = 0)
    {
        var day = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(addDays);
        return new DateTimeOffset(day.Year, day.Month, day.Day, hour, minute, second, TimeSpan.FromHours(7));
    }

    public async Task SweepAsync()
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<HarvestSweepService>().RunAsync(CancellationToken.None);
    }

    /// <summary>Khoá mọi Nhân viên kiểm phẩm cũ để test chọn người trong đúng nhóm của nó.</summary>
    public async Task<List<long>> OnlyInspectorsAsync(int count)
    {
        await using (var db = OpenDb())
        {
            await db.AppUsers.Where(u => u.AppUserRoles.Any(r => r.RoleCode == Roles.QcInspector))
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, "Locked"));
            // Lô của ca trước không được lần quét sau mời mất người kiểm của ca này.
            await db.Batches.ExecuteUpdateAsync(s => s.SetProperty(b => b.HasHolding, false));
        }
        var ids = new List<long>();
        for (var i = 0; i < count; i++) ids.Add(await CreateUserAsync("Kiểm phẩm", Roles.QcInspector));
        return ids;
    }

    public async Task<QcAssignment?> CurrentAsync(long batchId)
    {
        await using var db = OpenDb();
        return await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(a => a.AssignmentKind == "GradingSession" && a.TargetType == "Batch" &&
            a.TargetId == batchId && a.Status == "Assigned");
    }

    public HttpClient Qc(long userId) => Client(userId, Roles.QcInspector);

    public async Task<JsonElement> VisitAsync(HttpClient client, string batchCode)
        => await Body(await client.GetAsync($"/api/batches/{batchCode}/harvest-visit"));

    public Task<HttpResponseMessage> RespondAsync(HttpClient qc, long assignmentId, string action = "Accept", string? reason = null)
        => PostJson(qc, $"/api/qc/harvest-assignments/{assignmentId}/respond", new { action, reason });

    /// <summary>Điểm danh với vị trí cách trại thử (8.76, 105.05) khoảng <paramref name="metres"/> mét.</summary>
    public async Task<HttpResponseMessage> CheckInAsync(HttpClient qc, string batchCode, double metres = 40, int accuracy = 10,
        bool requestVerification = false, long? assignmentId = null, int? scheduleVersion = null, int sampleAgeSeconds = 3)
    {
        // Chỉ đọc màn hình khi test không tự đưa mã: người đã bị thay không còn quyền xem.
        var view = assignmentId is null || scheduleVersion is null ? await VisitAsync(qc, batchCode) : default;
        return await PostJson(qc, $"/api/qc/batches/{batchCode}/grading/check-in", new
        {
            assignmentId = assignmentId ?? view.GetProperty("assignmentId").GetInt64(),
            scheduleVersion = scheduleVersion ?? view.GetProperty("scheduleVersion").GetInt32(),
            latitude = decimal.Round(8.7600m + (decimal)(metres / 111_195d), 6), longitude = 105.0500m, accuracyM = accuracy,
            sampledAt = Clock.GetUtcNow().AddSeconds(-sampleAgeSeconds), requestVerification,
        });
    }

    public static async Task ExpectAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await ErrorCode(response));
    }

    /// <summary>Lô lưu nuôi đến hạn hôm nay, một người kiểm đã được phân ở khung 08:00 và (tuỳ chọn) đã nhận lịch.</summary>
    public async Task<Planned> PlanAsync(int crabs = 2, int inspectors = 1, bool accept = true, DateTimeOffset? planAt = null)
    {
        Clock.Reset();
        var qcs = await OnlyInspectorsAsync(inspectors);
        var set = await Br15Scenario.CrabsAsync(this, crabs);
        // Đồng hồ giả có thể sớm hơn giờ dựng dữ liệu: lùi giờ vào hộp để đóng hộp khi duyệt không trái ràng buộc thời gian.
        await using (var db = OpenDb())
            await db.BoxAssignments.Where(a => a.BatchId == set.Batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.AssignedAt, TodayVn(0, addDays: -3)));
        Clock.Set(planAt ?? TodayVn(5));
        await SweepAsync();
        var assignment = await CurrentAsync(set.Batch.BatchId) ?? throw new InvalidOperationException("Chưa phân được người kiểm.");
        var qc = Qc(assignment.QcUserId);
        if (accept) await Body(await RespondAsync(qc, assignment.QcRecordId));
        return new Planned(set, assignment.QcRecordId, assignment.QcUserId, qc, set.Batch.Farmer.Client(this), qcs);
    }

    public sealed record Planned(Br15Scenario.CrabSet Set, long AssignmentId, long QcUserId, HttpClient Qc, HttpClient Farmer, List<long> Inspectors)
    {
        public string Code => Set.Batch.Code;
        public long BatchId => Set.Batch.BatchId;
    }
}
