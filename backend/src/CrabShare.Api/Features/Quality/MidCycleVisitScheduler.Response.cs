using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public sealed class SiteVisitDecisionRequest
{
    /// <summary>Accept: nhận lịch; Decline: từ chối lời mời; Withdraw: báo bận sau khi đã nhận.</summary>
    [Required, RegularExpression("^(Accept|Decline|Withdraw)$", ErrorMessage = "Quyết định phải là Accept, Decline hoặc Withdraw.")]
    public string Decision { get; set; } = "";
    /// <summary>Bắt buộc khi từ chối hoặc báo bận.</summary>
    [StringLength(300)] public string? Reason { get; set; }
    /// <summary>Slot: chỉ bận khung này; Visit: không nhận cả chuyến. Bỏ trống thì hiểu là bận khung này.</summary>
    [RegularExpression("^(Slot|Visit)$", ErrorMessage = "Phạm vi từ chối phải là Slot hoặc Visit.")]
    public string? DeclineScope { get; set; }
    [Required] public int? ScheduleVersion { get; set; }
}

public sealed record SiteVisitDecisionResponse(long AssignmentId, string BatchCode, string Status, string ResponseStatus, DateTimeOffset? RespondedAt,
    DateOnly ScheduledDate, string ScheduledSlotCode, string ScheduledSlotLabel, int ScheduleVersion);

/// <summary>QC trả lời lịch thăm trại. Đúng thời điểm hết hạn thì không còn nhận được, cùng một luật với tác vụ quét.</summary>
public sealed partial class MidCycleVisitScheduler
{
    public async Task<SiteVisitDecisionResponse> RespondAsync(long assignmentId, SiteVisitDecisionRequest req, CancellationToken ct)
    {
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();
        var (response, refusal, batchId) = await InLockedTransactionAsync(async () =>
        {
            var visit = await db.QcAssignments.SingleOrDefaultAsync(a => a.QcRecordId == assignmentId, ct)
                        ?? throw new NotFoundException("sitevisit.assignment_not_found", "Không tìm thấy việc thăm trại.");
            if (visit.AssignmentKind != QcAssignmentKinds.SiteVisit || visit.TargetType != "Batch" || visit.QcUserId != me.UserId)
                throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công thăm trại này (BR-017, BR-233).");
            if (!IsScheduled(visit))
                throw new BusinessRuleException("sitevisit.response_not_needed", "Việc thăm trại này được giao thủ công, không có bước nhận lịch.");
            if (visit.ScheduleVersion != req.ScheduleVersion)
                throw new ConflictException("qc.schedule_changed", "Lịch đã thay đổi, tải lại để xem lịch mới nhất.");
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == visit.BatchId, ct);
            if (req.Decision == "Withdraw")
                return (null, new BusinessRuleException("sitevisit.withdraw_not_allowed",
                    "Lịch đã nhận không thể tự rút. Nếu có sự cố, liên hệ Admin để điều phối."), batch.BatchId);
            if (IsRepeated(visit, req.Decision)) return (Describe(visit, batch), (AppException?)null, batch.BatchId);

            // Lịch hết hạn hoặc không còn hợp lệ phải được xử lý trước; kết quả đó vẫn được lưu dù câu trả lời bị từ chối.
            await ReconcileAsync(batch.BatchId, ct);
            if (Refusal(visit, req.Decision) is { } refused) return (null, refused, batch.BatchId);

            var now = clock.GetUtcNow();
            if (req.Decision == "Decline")
            {
                var sameDayCount = visit.ScheduledDate is { } d
                    ? (await QcAssignmentService.CountAutoDirectBatchesByDateAsync(db, me.UserId, [d], now, ct)).GetValueOrDefault(d)
                    : 0;
                if (!QcAssignmentService.IsAutoSourced(visit.AssignmentSource) || sameDayCount < 2)
                    return (null, new BusinessRuleException("sitevisit.decline_not_allowed",
                        "Chỉ được từ chối khi hệ thống phân từ hai lô khác nhau cùng ngày. Vui lòng tải lại để xem lịch mới nhất."), batch.BatchId);
                if (reason is null)
                    throw new BusinessRuleException("sitevisit.reason_required", "Cần nêu lý do để Admin theo dõi.");
                await EndVisitAsync(batch, visit, "Declined", req.DeclineScope ?? "Slot", reason, me.UserId, now, ct);
            }
            else
            {
                await AcceptAsync(batch, visit, now, ct);
            }
            await ReconcileAsync(batch.BatchId, ct);
            return (Describe(visit, batch), null, batch.BatchId);
        }, ct);

        notices.SendSoon(batchId);
        return refusal is null ? response! : throw refusal;
    }

    private async Task AcceptAsync(Batch batch, QcAssignment visit, DateTimeOffset now, CancellationToken ct)
    {
        visit.ResponseStatus = "Accepted";
        visit.RespondedAt = now;
        visit.RespondedBy = me.UserId;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("qc_assignment", visit.QcRecordId, "visit_accepted", null,
            new { batch.BatchCode, visit.ScheduleRoundKey, visit.QcUserId, visit.ScheduledDate, visit.ScheduledSlotCode }, ct);

        var name = await NameAsync(visit.QcUserId, ct);
        var place = await PlaceAsync(visit.ScheduleSiteId!.Value, ct);
        var key = $"mcv:{visit.QcRecordId}:accepted";
        await notices.ToAdminsAsync(key, new QcNoticeContent(QcNoticeKinds.VisitAccepted, $"QC đã nhận lịch thăm trại Lô {batch.BatchCode}",
            $"{name}, {Slot(visit)}, {place}.", AdminLink(batch.BatchCode), batch.BatchId, visit.QcRecordId), ct);
        await notices.AddAsync(key, await OwnersAsync(batch, ct), [QcNotices.Web, QcNotices.Email], new QcNoticeContent(QcNoticeKinds.VisitAccepted,
            $"Lịch QC thăm trại Lô {batch.BatchCode}",
            $"Thời gian: {Slot(visit)} (giờ Việt Nam)\nĐịa điểm: {place}\nNhân viên kiểm phẩm: {name}\n" +
            "Vui lòng có người ở trại, chuẩn bị lối vào khu hộp nuôi và nhật ký nuôi. Nếu trại không thể tiếp đón, báo CrabShare trước giờ hẹn.",
            FarmerLink(batch.BatchCode), batch.BatchId, visit.QcRecordId), ct);
    }

    private static bool IsRepeated(QcAssignment visit, string decision) => decision switch
    {
        "Accept" => visit is { ResponseStatus: "Accepted", Status: "Assigned" or "Completed" },
        "Decline" => visit.ResponseStatus == "Declined",
        _ => false,
    };

    private AppException? Refusal(QcAssignment visit, string decision)
    {
        if (visit.ResponseStatus == "TimedOut")
            return new ConflictException("qc.response_expired", "Đã hết hạn trả lời, hệ thống đang mời QC khác.");
        if (visit.ResponseStatus == "Declined" || (visit is { ResponseStatus: "Accepted", Status: "Assigned" } && decision == "Decline"))
            return new ConflictException("qc.already_responded", "Bạn đã trả lời lịch này. Nếu đã nhận mà có sự cố, liên hệ Admin để điều phối.");
        if (visit.Status != "Assigned")
            return new ConflictException("qc.schedule_changed", "Lịch này không còn hiệu lực, tải lại để xem lịch mới nhất.");
        return null;
    }

    private static SiteVisitDecisionResponse Describe(QcAssignment visit, Batch batch) => new(visit.QcRecordId, batch.BatchCode, visit.Status,
        visit.ResponseStatus!, visit.RespondedAt, visit.ScheduledDate!.Value, visit.ScheduledSlotCode!, QcScheduleSlots.Label(visit.ScheduledSlotCode)!,
        visit.ScheduleVersion ?? 0);

    /// <summary>
    /// Ghi nhận biên bản vừa nộp trong cùng giao dịch với biên bản: đóng vòng thăm, báo Admin. Bất thường có cảnh báo riêng.
    /// </summary>
    internal async Task ReportedAsync(SiteVisitReport report, CancellationToken ct)
    {
        await ReconcileAsync(report.BatchId, ct);
        if (report.VisitOutcome == "Anomaly") return;
        var code = await db.Batches.AsNoTracking().Where(b => b.BatchId == report.BatchId).Select(b => b.BatchCode).SingleAsync(ct);
        await notices.ToAdminsAsync($"mcv:{report.QcAssignmentId}:reported", new QcNoticeContent(QcNoticeKinds.VisitReported,
            $"Đã có biên bản thăm trại Lô {code}",
            $"Biên bản {report.ReportNo}: thấy cua ở {report.CrabsSeen}/{report.CheckedBoxesCount} hộp đã kiểm" +
            (report.LateReason is null ? "." : $". Nộp muộn: {report.LateReason}."),
            AdminLink(code), report.BatchId, report.QcAssignmentId), ct);
    }

    /// <summary>Endpoint giao việc cũ của Admin khi chính sách mới đang bật: đi qua điều phối, không tạo lịch song song.</summary>
    public async Task<QcAssignment> EnsureVisitAsync(long batchId, CancellationToken ct)
    {
        await ReconcileBatchAsync(batchId, ct);
        if (await ActiveVisitAsync(batchId, ct) is { } visit) return visit;
        var round = await CurrentRoundAsync(batchId, ct);
        throw new ConflictException("sitevisit.no_schedule", VisitReasons.Describe(round?.Reason)
            ?? "Chưa tới kỳ mời QC. Hệ thống tự mời từ 48 giờ trước mốc giữa vụ.");
    }

    public async Task<bool> IsAutoAssignOnAsync(CancellationToken ct)
        => await parameters.GetOrDefaultAsync(Common.Parameters.ParamKeys.MidCycleVisitAutoAssignEnabled, 0, ct: ct) == 1;
}
