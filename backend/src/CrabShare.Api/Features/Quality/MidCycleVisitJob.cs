using CrabShare.Api.Common.Jobs;

namespace CrabShare.Api.Features.Quality;

/// <summary>Quét lịch thăm trại giữa vụ mỗi 5 phút. Ngừng tạo lời mời mới: tham số MidCycleVisitAutoAssignEnabled = 0; ngừng cả job: Quality:MidCycleVisitJob:Enabled = false.</summary>
public sealed class MidCycleVisitJob(IServiceScopeFactory scopes, ILogger<MidCycleVisitJob> logger, IConfiguration config) : RecurringJob(scopes, logger, config)
{
    private readonly bool enabled = config.GetValue("Quality:MidCycleVisitJob:Enabled", true);

    protected override TimeSpan Interval => TimeSpan.FromMinutes(5);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => enabled ? base.ExecuteAsync(stoppingToken) : Task.CompletedTask;

    protected override Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<MidCycleVisitScheduler>().RunAsync(ct);
}
