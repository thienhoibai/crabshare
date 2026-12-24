using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Grading;

/// <summary>
/// Ai được cân phân hạng: chỉ Nhân viên kiểm phẩm được phân cho buổi đo của Lô, đã điểm danh tại trại và buổi không tạm dừng.
/// Người nuôi chỉ bắt cua và xem kết quả. Lô thử trạm (GradingTest) không bán nên người nuôi vẫn tự cân để thử thiết bị.
/// </summary>
public sealed class GradingWeigherAccess(AppDbContext db, ICurrentUser me, TimeProvider clock, BatchAccess access)
{
    public const string TestStatus = "GradingTest";

    /// <param name="allowPaused">Cho huỷ lượt dở khi buổi đang tạm dừng.</param>
    public async Task RequireAsync(Batch batch, CancellationToken ct, bool allowPaused = false)
    {
        var assignment = me.IsInRole(Roles.QcInspector) ? await MineAsync(batch.BatchId, ct) : null;
        if (batch.Status == TestStatus)
        {
            if (assignment is null) await access.RequireOperatorAsync(batch, ct);
            return;
        }
        if (assignment is null)
            throw new ForbiddenException("grading.assigned_qc_only", "Chỉ Nhân viên kiểm phẩm được phân cho Lô này mới được cân phân hạng.");
        await HarvestQcGate.RequireWriteAsync(db, batch, assignment, clock.GetUtcNow(), allowPaused, ct);
    }

    /// <summary>
    /// Hộ nuôi mà người gọi đang dùng trạm thay mặt: đường dẫn của người nuôi thì là hộ của chính họ;
    /// đường dẫn của Nhân viên kiểm phẩm thì là hộ của Lô đang được phân.
    /// </summary>
    /// <param name="allowPaused">Đọc trạng thái trạm hoặc trả trạm khi buổi đang tạm dừng.</param>
    public async Task<long> StationUserAsync(string? batchCode, CancellationToken ct, bool allowPaused = false)
    {
        if (batchCode is null) return me.RequireOperatorId();
        if (!me.IsInRole(Roles.QcInspector))
            throw new ForbiddenException("grading.assigned_qc_only", "Chỉ Nhân viên kiểm phẩm được phân cho Lô này mới được cân phân hạng.");
        var batch = await BatchAsync(batchCode, ct);
        await RequireAsync(batch, ct, allowPaused);
        return batch.OperatorId;
    }

    private async Task<Batch> BatchAsync(string code, CancellationToken ct)
        => await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
           ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");

    private Task<QcAssignment?> MineAsync(long batchId, CancellationToken ct)
        => db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == QcAssignmentKinds.GradingSession &&
            a.TargetType == "Batch" && a.TargetId == batchId && a.Status == "Assigned" && a.QcUserId == me.UserId, ct);
}

/// <summary>Buổi cân phân hạng của Nhân viên kiểm phẩm tại trại.</summary>
[ApiController, Authorize(Policy = Policies.Qc), Route("api/qc/batches/{batchCode}")]
public sealed class QcGradingVisitController(GradingWeigherAccess weigher, Devices.DeviceAdminService devices, HarvestVisitService visits) : ControllerBase
{
    [HttpPost("grading/check-in")]
    [EndpointSummary("Nhân viên kiểm phẩm điểm danh có mặt tại trại trước khi cân phân hạng")]
    public async Task<ActionResult<GradingCheckInResult>> CheckIn(string batchCode,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] HarvestCheckInRequest? request, CancellationToken ct)
        => Ok(await visits.CheckInAsync(batchCode, request, ct));

    [HttpGet("devices")]
    [EndpointSummary("Trạm cân của trại mà Nhân viên kiểm phẩm được dùng cho Lô đang phân hạng")]
    public async Task<ActionResult<IReadOnlyList<Devices.DeviceResponse>>> Stations(string batchCode, CancellationToken ct)
        => Ok(await devices.StationsOfAsync(await weigher.StationUserAsync(batchCode, ct, allowPaused: true), ct));
}
