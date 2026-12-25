using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

/// <summary>
/// Điều kiện dùng chung cho mọi đường ghi của buổi QC thu hoạch. Gọi trong giao dịch của bên ghi, sau khi đã khoá kiểm toán,
/// để người vừa bị thay hoặc buổi vừa tạm dừng không ghi thêm được.
/// </summary>
public static class HarvestQcGate
{
    /// <summary>Lô không lưu nuôi (cân sau nhập nguồn) và Lô thử trạm không qua lịch thu hoạch.</summary>
    public static bool Applies(Batch batch) => batch.HasHolding && batch.Status != "GradingTest";

    /// <summary>
    /// Buổi kiểm đang diễn ra, kể cả lúc tạm dừng. Lô thanh lý tính từ khi bắt đầu cân tới khi chốt xong; trước và sau đó cua chết ghi ngay.
    /// </summary>
    public static async Task<bool> SessionOpenAsync(AppDbContext db, Batch batch, CancellationToken ct)
        => Applies(batch) && (batch.Status == "Harvesting" || batch is { Status: "Liquidating", HarvestStartedAt: not null } &&
            await db.HoldingOperations.AnyAsync(h => h.BatchId == batch.BatchId && h.Status != "Closed", ct));

    /// <summary>
    /// Lô còn cua cần người kiểm: cua ở hộp, cua đang chờ kết luận; Lô thanh lý sớm tính cả cua chưa xếp hộp vì những con đó cân thẳng.
    /// </summary>
    public static async Task<bool> HasCrabAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        var stock = batch.Status == "Liquidating" ? Grading.MeasurementSessionService.WaitingStock(batch) : ["Holding"];
        return await db.CrabUnits.AnyAsync(c => c.BatchId == batch.BatchId && stock.Contains(c.InventoryStatus), ct) ||
               await CrabsUnderVerification(db, batch.BatchId).AnyAsync(ct);
    }

    public static Task<QcAssignment?> CurrentAsync(AppDbContext db, long batchId, CancellationToken ct)
        => Current(db).SingleOrDefaultAsync(a => a.TargetId == batchId, ct);

    /// <summary>Phân công buổi cân đang hiệu lực của mọi Lô; <c>TargetId</c> là mã Lô.</summary>
    public static IQueryable<QcAssignment> Current(AppDbContext db)
        => db.QcAssignments.Where(a => a.AssignmentKind == QcAssignmentKinds.GradingSession && a.TargetType == "Batch" && a.Status == "Assigned");

    /// <summary>Cua đang chờ kết luận: không cân, không duyệt, không chuyển hộp, không phân bổ, không xuất.</summary>
    public static IQueryable<long> CrabsUnderVerification(AppDbContext db, long batchId)
        => UnderVerification(db).Where(i => i.BatchId == batchId).Select(i => i.CrabUnitId!.Value);

    /// <summary>Hộp trống hoặc báo cáo cua chết chưa kết luận của mọi Lô.</summary>
    public static IQueryable<HarvestIncident> UnderVerification(AppDbContext db)
        => db.HarvestIncidents.Where(i => (i.Kind == HarvestIncidentKinds.MissingCrab || i.Kind == HarvestIncidentKinds.DeathReport) &&
            (i.Status == "Open" || i.Status == "AwaitingDeathRecord") && i.CrabUnitId != null);

    /// <summary>Lý do con cua đang bị khoá; hộp trống và cua chết là hai việc khác nhau, do hai người kết luận.</summary>
    public static string PendingMessage(string kind) => kind == HarvestIncidentKinds.DeathReport
        ? "Người nuôi đã báo con cua này chết. Chờ người kiểm xác nhận hoặc bác báo cáo."
        : "Con cua đang được xác minh hộp trống. Chờ người nuôi giải trình trên trang Lô và Quản trị viên kết luận.";

    /// <summary>Chặn thao tác trên con đang chờ kết luận. Gọi trong giao dịch của bên ghi, sau khi đã khoá kiểm toán.</summary>
    public static async Task RequireSettledAsync(AppDbContext db, long crabUnitId, string errorCode, CancellationToken ct)
    {
        if (await UnderVerification(db).Where(i => i.CrabUnitId == crabUnitId).Select(i => i.Kind).FirstOrDefaultAsync(ct) is { } kind)
            throw new BusinessRuleException(errorCode, PendingMessage(kind));
    }

    public static bool ArrivedToday(QcAssignment? assignment, DateTimeOffset now)
        => assignment?.ArrivedAt is { } at && HarvestQcRules.VnDay(at) == HarvestQcRules.VnDay(now);

    private static readonly string[] BlockingKinds =
    [
        HarvestIncidentKinds.SiteNotReady, HarvestIncidentKinds.FarmerAbsent, HarvestIncidentKinds.Handover,
        HarvestIncidentKinds.Interruption, HarvestIncidentKinds.VisitMissed,
    ];

    /// <summary>Lý do chưa bắt đầu thu hoạch được, hoặc null khi đủ điều kiện.</summary>
    public static async Task<(string Code, string Message)?> StartBlockerAsync(
        AppDbContext db, long batchId, HarvestVisit? visit, QcAssignment? assignment, DateTimeOffset now, CancellationToken ct)
    {
        if (visit is null || assignment is null || assignment.ResponseStatus != "Accepted" || assignment.ArrivedAt is null)
            return ("harvest.qc_not_ready", "Chưa có người kiểm phẩm điểm danh tại trại. Chỉ bắt đầu thu hoạch sau khi người kiểm đã có mặt.");
        if (!ArrivedToday(assignment, now) ||
            (visit.SlotCode is { } slot && (HarvestQcRules.VnDay(now) != visit.ScheduledDate || QcScheduleSlots.HasSlotEnded(visit.ScheduledDate, slot, now))))
            return ("harvest.visit_expired", "Buổi hẹn đã qua khung giờ. Đề nghị đổi lịch hoặc liên hệ Quản trị viên điều phối lại.");
        if (visit.PausedAt is not null)
            return ("harvest.blocked_by_incident", "Buổi kiểm đang tạm dừng.");
        var open = await db.HarvestIncidents.Where(i => i.BatchId == batchId && i.Status == "Open" && BlockingKinds.Contains(i.Kind))
            .Select(i => i.Kind).FirstOrDefaultAsync(ct);
        return open is null ? null
            : ("harvest.blocked_by_incident", $"Đang có sự cố chưa xử lý: {HarvestIncidentKinds.Label(open)}.");
    }

    /// <summary>Gọi trong giao dịch bắt đầu thu hoạch; ghi giờ bắt đầu vào kế hoạch buổi.</summary>
    public static async Task RequireStartAsync(AppDbContext db, Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        var visit = await db.HarvestVisits.SingleOrDefaultAsync(v => v.BatchId == batch.BatchId, ct);
        var assignment = await CurrentAsync(db, batch.BatchId, ct);
        if (await StartBlockerAsync(db, batch.BatchId, visit, assignment, now, ct) is { } blocker)
            throw new BusinessRuleException(blocker.Code, blocker.Message);
        visit!.StartedAt ??= now;
        visit.UpdatedAt = now;
        // Lời xin đổi lịch gửi trước buổi không còn tác dụng khi đã bắt đầu.
        var asked = await db.HarvestIncidents.Where(i => i.BatchId == batch.BatchId && i.Kind == HarvestIncidentKinds.RescheduleRequest && i.Status == "Open")
            .ToListAsync(ct);
        foreach (var incident in asked) HarvestPlanner.Close(incident, "Superseded", null, null, null, now, "Cancelled");
    }

    /// <summary>Mở lượt, ghi số, duyệt, giữ, loại và điều khiển trạm của người kiểm đang được phân.</summary>
    public static async Task RequireWriteAsync(AppDbContext db, Batch batch, QcAssignment assignment, DateTimeOffset now, bool allowPaused, CancellationToken ct)
    {
        var holding = Applies(batch);
        if (holding ? !ArrivedToday(assignment, now) : assignment.ArrivedAt is null)
            throw new BusinessRuleException("grading.checkin_required", "Điểm danh có mặt tại trại trước khi cân phân hạng.");
        // Lô đang thu hoạch thì trạng thái đã nói rõ; Lô thanh lý có thể chưa bấm bắt đầu.
        if (holding && batch.Status == "Liquidating" && batch.HarvestStartedAt is null)
            throw new BusinessRuleException("harvest.not_started", "Chưa bắt đầu thu hoạch. Người nuôi bấm Bắt đầu thu hoạch rồi mới cân được.");
        if (holding && !allowPaused && await db.HarvestVisits.AsNoTracking().AnyAsync(v => v.BatchId == batch.BatchId && v.PausedAt != null, ct))
            throw new BusinessRuleException("harvest.session_paused", "Buổi kiểm đang tạm dừng. Bấm Tiếp tục trước khi ghi thêm.");
    }
}
