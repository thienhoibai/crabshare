using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Jobs;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Holding;

/// <summary>Số ngày nuôi tối thiểu và tối đa theo loại cua: dùng khi tạo Lô, khi bắt đầu thu hoạch và khi gia hạn.</summary>
public static class HoldingRules
{
    public static (short Min, short Max) DayBounds(string crabType) =>
        crabType == "FatteningMudCrab" ? ((short)15, (short)45) : ((short)12, (short)35);

    public static readonly TimeSpan VnOffset = TimeSpan.FromHours(7);
    public static DateOnly VnDay(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(VnOffset).DateTime);
}

/// <summary>Lý do được chọn khi thu hoạch sớm hoặc xin gia hạn. "Other" bắt buộc ghi chú.</summary>
public static class HarvestReasons
{
    public static readonly IReadOnlyDictionary<string, string> Early = new Dictionary<string, string>
    {
        ["SizeReached"] = "Cua đã đạt cỡ",
        ["WaterIncident"] = "Sự cố nước hoặc hộp nuôi",
        ["Disease"] = "Dấu hiệu bệnh",
        ["GoodPrice"] = "Giá bán đang tốt",
        ["Other"] = "Lý do khác",
    };

    public static readonly IReadOnlyDictionary<string, string> Extension = new Dictionary<string, string>
    {
        ["Undersized"] = "Cua chưa đạt cỡ",
        ["Molting"] = "Cua đang lột hoặc vỏ chưa chắc",
        ["BuyerSchedule"] = "Chờ lịch nhận hàng của bên mua",
        ["Other"] = "Lý do khác",
    };

    public static string Label(string? code, IReadOnlyDictionary<string, string> map, string? note) =>
        (code is not null && map.TryGetValue(code, out var label) ? label : "") + (string.IsNullOrWhiteSpace(note) ? "" : $": {note.Trim()}");
}

public sealed class StartHarvestRequest
{
    [StringLength(30)] public string? ReasonCode { get; set; }
    [StringLength(300)] public string? ReasonNote { get; set; }
    public long? EvidenceId { get; set; }
}

public sealed class HoldingExtensionRequest
{
    [Range(1, 30)] public int Days { get; set; }
    [Required, StringLength(30)] public string ReasonCode { get; set; } = "";
    [StringLength(300)] public string? ReasonNote { get; set; }
}

public sealed class HoldingExtensionDecisionRequest
{
    public bool Approve { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

/// <summary>Bộ lọc đề nghị gia hạn. Q tìm theo mã Lô, tên Lô, tên trại.</summary>
public sealed class HoldingExtensionQuery : SearchQuery
{
    [AllowedValues(null, "Pending", "Approved", "Rejected")]
    public string? Status { get; set; }
}

public sealed record HoldingExtensionResponse(long Id, string BatchCode, string BatchTitle, string Status, int Days, string ReasonCode, string Reason,
    DateOnly PreviousEndDate, DateOnly NewEndDate, DateTimeOffset RequestedAt, DateTimeOffset? DecidedAt, string? DecisionNote);

/// <summary>
/// Cửa sổ thu hoạch của Lô lưu nuôi. <c>DaysToDue</c> dương là còn bao nhiêu ngày tới hạn, âm là đã quá hạn bấy nhiêu ngày.
/// </summary>
public sealed record HarvestWindowResponse(DateOnly StockedOn, DateOnly DueDate, DateOnly EarliestDate, DateOnly MaxDate, short MinDays, short MaxDays,
    int ToleranceDays, int EscalateDays, int DaysToDue, bool TooEarly, bool RequiresReason, bool CanRequestExtension, int MaxExtensionDays,
    HoldingExtensionResponse? Extension, string? EarlyHarvestReason);

/// <summary>
/// Thông báo lịch thu hoạch cho khách đặt trước và nhà đầu tư. <c>Kind</c>: None (đúng lịch hoặc lệch ít), EarlyHarvest (thu hoạch sớm
/// hơn ngưỡng), Extended (Admin duyệt gia hạn), Overdue (quá hạn hơn ngưỡng báo các bên). <c>Days</c> là số ngày lệch so với lịch cũ.
/// </summary>
public sealed record HarvestNoticeResponse(string BatchCode, string Kind, DateOnly? OriginalDueDate, DateOnly? DueDate, int Days, string? Reason);

/// <summary>
/// Lịch thu hoạch của Lô có lưu nuôi: chặn thu hoạch trước số ngày tối thiểu, bắt lý do và ảnh khi sớm hơn ngưỡng,
/// nhắc khi đến hạn và quá hạn, báo các bên khi quá ngưỡng, và đề nghị gia hạn do Admin duyệt (mỗi Lô một lần).
/// </summary>
public sealed class HarvestScheduleService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    PlatformParameters parameters, IAlertRaiser alerts, ILogger<HarvestScheduleService> log, HarvestPlanner planner, HarvestOutbox outbox,
    IWorkflowEmailNotifier? mail = null)
{
    private const int DefaultTolerance = 3;
    private const int DefaultEscalate = 3;

    private async Task<(int Tolerance, int Escalate)> ThresholdsAsync(CancellationToken ct) => (
        (int)await parameters.GetOrDefaultAsync(ParamKeys.HarvestEarlyToleranceDays, DefaultTolerance, ct: ct),
        (int)await parameters.GetOrDefaultAsync(ParamKeys.HarvestOverdueEscalateDays, DefaultEscalate, ct: ct));

    // ---------- đọc ----------

    public async Task<HarvestWindowResponse> WindowAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var holding = await db.HoldingOperations.AsNoTracking().SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct)
                      ?? throw new NotFoundException("holding.not_found", "Lô chưa có đợt lưu nuôi.");
        var (tolerance, escalate) = await ThresholdsAsync(ct);
        var changes = await db.HoldingScheduleChanges.AsNoTracking()
            .Where(c => c.BatchId == batch.BatchId && (c.Kind == "Extension" || c.Kind == "EarlyHarvest"))
            .OrderByDescending(c => c.HoldingScheduleChangeId).ToListAsync(ct);
        var extension = changes.FirstOrDefault(c => c.Kind == "Extension");
        var early = changes.FirstOrDefault(c => c.Kind == "EarlyHarvest" && c.ReasonCode != null);

        var (min, max) = HoldingRules.DayBounds(batch.CrabType);
        var stockedOn = HoldingRules.VnDay(holding.StockedAt);
        var today = HoldingRules.VnDay(clock.GetUtcNow());
        var due = holding.ExpectedEndDate;
        var maxDate = stockedOn.AddDays(max);
        var daysToDue = due.DayNumber - today.DayNumber;
        var hasOpenOrApproved = changes.Any(c => c.Kind == "Extension" && c.Status is "Pending" or "Approved");
        var maxExtension = Math.Max(0, maxDate.DayNumber - due.DayNumber);
        return new HarvestWindowResponse(stockedOn, due, stockedOn.AddDays(min), maxDate, min, max, tolerance, escalate, daysToDue,
            today < stockedOn.AddDays(min), daysToDue > tolerance,
            batch.Status == "InProduction" && holding.Status == "Active" && !hasOpenOrApproved && maxExtension > 0, Math.Min(30, maxExtension),
            extension is null ? null : ToResponse(extension, batch),
            early is null ? null : HarvestReasons.Label(early.ReasonCode, HarvestReasons.Early, early.ReasonNote));
    }

    /// <summary>Bản tóm tắt cho người ngoài trại: chỉ những thay đổi đủ lớn để báo khách (lệch quá ngưỡng), không lộ số liệu vận hành.</summary>
    public async Task<HarvestNoticeResponse> NoticeAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().Where(b => b.BatchCode == code)
                        .Select(b => new { b.BatchId, b.BatchCode, b.Status }).SingleOrDefaultAsync(ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        var none = new HarvestNoticeResponse(batch.BatchCode, "None", null, null, 0, null);
        if (batch.Status is not ("InProduction" or "Harvesting" or "Selling")) return none;
        var holding = await db.HoldingOperations.AsNoTracking().Where(h => h.BatchId == batch.BatchId)
            .Select(h => new { h.ExpectedEndDate }).SingleOrDefaultAsync(ct);
        if (holding is null) return none;
        var changes = await db.HoldingScheduleChanges.AsNoTracking()
            .Where(c => c.BatchId == batch.BatchId && ((c.Kind == "EarlyHarvest" && c.ReasonCode != null) || (c.Kind == "Extension" && c.Status == "Approved")))
            .OrderByDescending(c => c.HoldingScheduleChangeId).ToListAsync(ct);
        var early = changes.FirstOrDefault(c => c.Kind == "EarlyHarvest");
        if (early is not null)
            return new HarvestNoticeResponse(batch.BatchCode, "EarlyHarvest", early.PreviousEndDate, HoldingRules.VnDay(early.RequestedAt), early.Days,
                HarvestReasons.Label(early.ReasonCode, HarvestReasons.Early, null));
        if (batch.Status != "InProduction") return none;
        var (_, escalate) = await ThresholdsAsync(ct);
        var overdue = HoldingRules.VnDay(clock.GetUtcNow()).DayNumber - holding.ExpectedEndDate.DayNumber;
        if (overdue > escalate)
            return new HarvestNoticeResponse(batch.BatchCode, "Overdue", holding.ExpectedEndDate, null, overdue, null);
        var extension = changes.FirstOrDefault(c => c.Kind == "Extension");
        if (extension is not null)
            return new HarvestNoticeResponse(batch.BatchCode, "Extended", extension.PreviousEndDate, extension.NewEndDate, extension.Days,
                HarvestReasons.Label(extension.ReasonCode, HarvestReasons.Extension, null));
        return none;
    }

    public async Task<PagedResult<HoldingExtensionResponse>> ListExtensionsAsync(HoldingExtensionQuery filter, PageQuery paging, CancellationToken ct)
    {
        var changes = db.HoldingScheduleChanges.AsNoTracking().Where(c => c.Kind == "Extension");
        if (!string.IsNullOrWhiteSpace(filter.Status)) changes = changes.Where(c => c.Status == filter.Status);
        var query = changes.Join(db.Batches.AsNoTracking(), c => c.BatchId, b => b.BatchId, (c, b) => new { c, b });
        if (filter.Term() is { } term)
            query = query.Where(x => x.b.BatchCode.Contains(term) || EF.Functions.Collate(x.b.Title, PagingExtensions.NoAccent).Contains(term)
                || EF.Functions.Collate(x.b.Operator.LegalName, PagingExtensions.NoAccent).Contains(term));
        var page = await query.OrderByDescending(x => x.c.HoldingScheduleChangeId).ToPagedAsync(paging, ct);
        return page.With(page.Items.Select(x => ToResponse(x.c, x.b)).ToList());
    }

    // ---------- thu hoạch sớm ----------

    /// <summary>
    /// Gọi trong giao dịch bắt đầu thu hoạch, trước khi Lô đổi trạng thái. Chưa đủ số ngày nuôi tối thiểu thì chặn;
    /// sớm hơn ngưỡng cho phép thì bắt lý do và ảnh. Trả về bản ghi để báo các bên sau khi giao dịch xong.
    /// </summary>
    public async Task<HoldingScheduleChange?> CheckEarlyHarvestAsync(Batch batch, StartHarvestRequest? req, DateTimeOffset now, CancellationToken ct)
    {
        var holding = await db.HoldingOperations.AsNoTracking().SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);
        if (holding is null) return null;
        var (min, _) = HoldingRules.DayBounds(batch.CrabType);
        var stockedOn = HoldingRules.VnDay(holding.StockedAt);
        var today = HoldingRules.VnDay(now);
        var earliest = stockedOn.AddDays(min);
        if (today < earliest)
            throw new BusinessRuleException("harvest.too_early",
                $"Lô mới nuôi {today.DayNumber - stockedOn.DayNumber} ngày; loại cua này phải nuôi tối thiểu {min} ngày (thu hoạch từ {earliest:dd/MM/yyyy}). " +
                "Nếu có bệnh hoặc sự cố, hãy đề nghị thanh lý sớm để nhà đầu tư biểu quyết.");

        var daysEarly = holding.ExpectedEndDate.DayNumber - today.DayNumber;
        if (daysEarly <= 0) return null;
        var (tolerance, _) = await ThresholdsAsync(ct);
        var change = new HoldingScheduleChange
        {
            BatchId = batch.BatchId, Kind = "EarlyHarvest", Status = "Recorded", Days = daysEarly, PreviousEndDate = holding.ExpectedEndDate,
            NoticeDate = today, RequestedBy = me.UserId, RequestedAt = now,
        };
        if (daysEarly > tolerance)
        {
            var reason = req?.ReasonCode?.Trim();
            if (reason is null || !HarvestReasons.Early.ContainsKey(reason))
                throw new BusinessRuleException("harvest.early_reason_required",
                    $"Thu hoạch sớm {daysEarly} ngày so với dự kiến ({holding.ExpectedEndDate:dd/MM/yyyy}): chọn lý do thu hoạch sớm.");
            if (reason == "Other" && string.IsNullOrWhiteSpace(req!.ReasonNote))
                throw new BusinessRuleException("harvest.early_note_required", "Ghi rõ lý do khác khi thu hoạch sớm.");
            if (req!.EvidenceId is not { } evidenceId || !await db.Evidences.AnyAsync(e => e.EvidenceRecordId == evidenceId && e.BatchId == batch.BatchId, ct))
                throw new BusinessRuleException("harvest.early_photo_required", "Chụp ảnh cua tại hộp làm bằng chứng khi thu hoạch sớm.");
            change.ReasonCode = reason;
            change.ReasonNote = string.IsNullOrWhiteSpace(req.ReasonNote) ? null : req.ReasonNote.Trim();
            change.EvidenceId = evidenceId;
        }
        db.HoldingScheduleChanges.Add(change);
        return change;
    }

    /// <summary>Gửi thông báo thu hoạch sớm sau khi giao dịch đã lưu.</summary>
    public async Task NotifyEarlyHarvestAsync(Batch batch, HoldingScheduleChange change, CancellationToken ct)
    {
        if (mail is null) return;
        var (tolerance, _) = await ThresholdsAsync(ct);
        var significant = change.Days > tolerance;
        await mail.NotifyHarvestScheduleAsync(new HarvestNotice(batch.BatchId, batch.BatchCode, batch.OperatorId, HarvestNoticeKind.EarlyHarvest,
            change.Days, change.PreviousEndDate ?? HoldingRules.VnDay(change.RequestedAt),
            significant ? HarvestReasons.Label(change.ReasonCode, HarvestReasons.Early, change.ReasonNote) : null,
            ToOperator: false, ToAdmins: significant, ToInvestors: true, ToBuyers: significant), ct);
    }

    // ---------- gia hạn ----------

    public async Task<HoldingExtensionResponse> RequestExtensionAsync(string code, HoldingExtensionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var reason = req.ReasonCode.Trim();
        if (!HarvestReasons.Extension.ContainsKey(reason))
            throw new BusinessRuleException("holding.extension_reason_invalid", "Chọn lý do gia hạn trong danh sách.");
        if (reason == "Other" && string.IsNullOrWhiteSpace(req.ReasonNote))
            throw new BusinessRuleException("holding.extension_note_required", "Ghi rõ lý do khác khi xin gia hạn.");
        Batch? batch = null;
        var change = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            batch = await access.OperateAsync(code, ct, lockRow: true);
            var holding = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);
            if (!batch.HasHolding || batch.Status != "InProduction" || holding is null || holding.Status != "Active")
                throw new BusinessRuleException("holding.extension_not_allowed", "Chỉ xin gia hạn khi Lô đang lưu nuôi.");
            if (await db.HoldingScheduleChanges.AnyAsync(c => c.BatchId == batch.BatchId && c.Kind == "Extension" && (c.Status == "Pending" || c.Status == "Approved"), ct))
                throw new ConflictException("holding.extension_exists", "Lô đã có đề nghị gia hạn đang chờ duyệt hoặc đã được gia hạn một lần.");
            var (_, max) = HoldingRules.DayBounds(batch.CrabType);
            var maxDate = HoldingRules.VnDay(holding.StockedAt).AddDays(max);
            var room = maxDate.DayNumber - holding.ExpectedEndDate.DayNumber;
            if (req.Days > room)
                throw new BusinessRuleException("holding.extension_too_long", room <= 0
                    ? $"Lô đã ở số ngày nuôi tối đa ({max} ngày) của loại cua này."
                    : $"Chỉ gia hạn thêm tối đa {room} ngày để không vượt {max} ngày nuôi.");
            var now = clock.GetUtcNow();
            var row = new HoldingScheduleChange
            {
                BatchId = batch.BatchId, Kind = "Extension", Status = "Pending", Days = req.Days, ReasonCode = reason,
                ReasonNote = string.IsNullOrWhiteSpace(req.ReasonNote) ? null : req.ReasonNote.Trim(),
                PreviousEndDate = holding.ExpectedEndDate, NewEndDate = holding.ExpectedEndDate.AddDays(req.Days),
                RequestedBy = me.UserId, RequestedAt = now,
            };
            db.HoldingScheduleChanges.Add(row);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("holding_schedule_change", row.HoldingScheduleChangeId, "request_extension", null,
                new { row.Days, row.ReasonCode, row.ReasonNote, row.PreviousEndDate, row.NewEndDate }, ct);
            return row;
        }, ct);
        if (mail is not null)
            await mail.NotifyHarvestScheduleAsync(new HarvestNotice(batch!.BatchId, batch.BatchCode, batch.OperatorId, HarvestNoticeKind.ExtensionRequested,
                change.Days, change.NewEndDate!.Value, HarvestReasons.Label(change.ReasonCode, HarvestReasons.Extension, change.ReasonNote),
                ToOperator: false, ToAdmins: true, ToInvestors: false, ToBuyers: false), ct);
        return ToResponse(change, batch!);
    }

    public async Task<HoldingExtensionResponse> DecideExtensionAsync(long id, HoldingExtensionDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!req.Approve && string.IsNullOrWhiteSpace(req.Note))
            throw new BusinessRuleException("holding.extension_reject_note", "Ghi lý do từ chối để người nuôi biết.");
        Batch? batch = null;
        var change = await db.InTransactionAsync(async () =>
        {
            outbox.Clear();
            await audit.LockAsync(ct);
            var row = await db.HoldingScheduleChanges.SingleOrDefaultAsync(c => c.HoldingScheduleChangeId == id && c.Kind == "Extension", ct)
                      ?? throw new NotFoundException("holding.extension_not_found", "Không tìm thấy đề nghị gia hạn.");
            if (row.Status != "Pending")
                throw new ConflictException("holding.extension_decided", "Đề nghị gia hạn này đã được xử lý.");
            batch = await db.Batches.SingleAsync(b => b.BatchId == row.BatchId, ct);
            var holding = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == row.BatchId, ct);
            var now = clock.GetUtcNow();
            if (req.Approve)
            {
                if (batch.Status != "InProduction" || holding is null || holding.Status != "Active")
                    throw new BusinessRuleException("holding.extension_not_allowed", "Lô không còn ở giai đoạn lưu nuôi nên không gia hạn được.");
                var (_, max) = HoldingRules.DayBounds(batch.CrabType);
                var maxDate = HoldingRules.VnDay(holding.StockedAt).AddDays(max);
                // Ngày mới tính lại từ ngày đến hạn hiện tại, không vượt số ngày nuôi tối đa.
                var newEnd = holding.ExpectedEndDate.AddDays(row.Days);
                if (newEnd > maxDate) newEnd = maxDate;
                row.PreviousEndDate = holding.ExpectedEndDate;
                row.NewEndDate = newEnd;
                holding.ExpectedEndDate = newEnd;
            }
            row.Status = req.Approve ? "Approved" : "Rejected";
            row.DecidedBy = me.UserId;
            row.DecidedAt = now;
            row.DecisionNote = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("holding_schedule_change", row.HoldingScheduleChangeId, req.Approve ? "approve_extension" : "reject_extension",
                new { status = "Pending" }, new { row.Status, row.NewEndDate, row.DecisionNote }, ct);
            // Lịch buổi kiểm đi theo ngày thu hoạch mới trong cùng giao dịch.
            if (req.Approve) await planner.MoveForExtensionAsync(batch, row.NewEndDate!.Value, me.UserId, ct);
            return row;
        }, ct);
        await outbox.FlushAsync(ct);
        if (mail is not null)
            await mail.NotifyHarvestScheduleAsync(new HarvestNotice(batch!.BatchId, batch.BatchCode, batch.OperatorId,
                req.Approve ? HarvestNoticeKind.ExtensionApproved : HarvestNoticeKind.ExtensionRejected, change.Days, change.NewEndDate!.Value,
                change.DecisionNote, ToOperator: true, ToAdmins: false, ToInvestors: req.Approve, ToBuyers: req.Approve), ct);
        return ToResponse(change, batch!);
    }

    // ---------- việc định kỳ ----------

    /// <summary>
    /// Mỗi chu kỳ: Lô đến hạn hôm nay thì nhắc người nuôi; quá hạn thì cảnh báo người nuôi mỗi ngày; quá ngưỡng thì báo Admin,
    /// nhà đầu tư và khách đặt trước một lần; chạm số ngày nuôi tối đa thì cảnh báo khẩn để Admin yêu cầu thu hoạch.
    /// </summary>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = HoldingRules.VnDay(now);
        var (_, escalate) = await ThresholdsAsync(ct);
        var rows = await db.Batches.AsNoTracking().Where(b => b.HasHolding && b.Status == "InProduction")
            .Join(db.HoldingOperations.AsNoTracking().Where(h => h.Status == "Active"), b => b.BatchId, h => h.BatchId,
                (b, h) => new { b.BatchId, b.BatchCode, b.OperatorId, b.CrabType, h.StockedAt, h.ExpectedEndDate })
            .ToListAsync(ct);
        var changed = 0;
        foreach (var r in rows)
        {
            try
            {
                var notices = await db.HoldingScheduleChanges.AsNoTracking()
                    .Where(c => c.BatchId == r.BatchId && c.Status == "Recorded" && c.Kind != "EarlyHarvest")
                    .Select(c => new { c.Kind, c.NoticeDate }).ToListAsync(ct);
                var (_, max) = HoldingRules.DayBounds(r.CrabType);
                var maxDate = HoldingRules.VnDay(r.StockedAt).AddDays(max);
                var overdue = today.DayNumber - r.ExpectedEndDate.DayNumber;
                var due = r.ExpectedEndDate;
                var sends = new List<HarvestNotice>();

                if (overdue == 0 && !notices.Any(n => n.Kind == "DueNotice"))
                {
                    Record(r.BatchId, "DueNotice", 0, today, now);
                    await db.SaveChangesAsync(ct);
                    await alerts.RaiseAsync(r.BatchId, AlertType.HarvestDue, AlertSeverity.Low,
                        $"Lô {r.BatchCode} đến hạn thu hoạch hôm nay ({due:dd/MM/yyyy}). Bắt đầu thu hoạch hoặc xin gia hạn.", TimeSpan.FromHours(24), ct);
                    sends.Add(new HarvestNotice(r.BatchId, r.BatchCode, r.OperatorId, HarvestNoticeKind.DueToday, 0, due, null,
                        ToOperator: true, ToAdmins: false, ToInvestors: false, ToBuyers: false));
                    changed++;
                }
                if (overdue > 0 && !notices.Any(n => n.Kind == "OverdueNotice" && n.NoticeDate == today))
                {
                    Record(r.BatchId, "OverdueNotice", overdue, today, now);
                    await db.SaveChangesAsync(ct);
                    await alerts.RaiseAsync(r.BatchId, AlertType.HarvestOverdue, overdue > escalate ? AlertSeverity.High : AlertSeverity.Medium,
                        $"Lô {r.BatchCode} quá hạn thu hoạch {overdue} ngày (đến hạn {due:dd/MM/yyyy}). Bắt đầu thu hoạch hoặc xin gia hạn.", TimeSpan.FromHours(24), ct);
                    sends.Add(new HarvestNotice(r.BatchId, r.BatchCode, r.OperatorId, HarvestNoticeKind.Overdue, overdue, due, null,
                        ToOperator: true, ToAdmins: false, ToInvestors: false, ToBuyers: false));
                    changed++;
                }
                if (overdue > escalate && !notices.Any(n => n.Kind == "OverdueEscalated"))
                {
                    Record(r.BatchId, "OverdueEscalated", overdue, today, now);
                    await db.SaveChangesAsync(ct);
                    sends.Add(new HarvestNotice(r.BatchId, r.BatchCode, r.OperatorId, HarvestNoticeKind.OverdueEscalated, overdue, due, null,
                        ToOperator: true, ToAdmins: true, ToInvestors: true, ToBuyers: true));
                    changed++;
                }
                if (today >= maxDate && !notices.Any(n => n.Kind == "MaxReached"))
                {
                    Record(r.BatchId, "MaxReached", max, today, now);
                    await db.SaveChangesAsync(ct);
                    await alerts.RaiseAsync(r.BatchId, AlertType.HarvestOverdue, AlertSeverity.Critical,
                        $"Lô {r.BatchCode} đã nuôi {max} ngày, chạm số ngày nuôi tối đa của loại cua. Phải bắt đầu thu hoạch ngay.", TimeSpan.FromHours(12), ct);
                    sends.Add(new HarvestNotice(r.BatchId, r.BatchCode, r.OperatorId, HarvestNoticeKind.MaxReached, max, maxDate, null,
                        ToOperator: true, ToAdmins: true, ToInvestors: true, ToBuyers: false));
                    changed++;
                }
                if (mail is not null)
                    foreach (var notice in sends) await mail.NotifyHarvestScheduleAsync(notice, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                log.LogWarning(ex, "Không xử lý được lịch thu hoạch của Lô {BatchCode}", r.BatchCode);
            }
        }
        return changed;
    }

    private void Record(long batchId, string kind, int days, DateOnly today, DateTimeOffset now) =>
        db.HoldingScheduleChanges.Add(new HoldingScheduleChange
        {
            BatchId = batchId, Kind = kind, Status = "Recorded", Days = days, NoticeDate = today, RequestedAt = now,
        });

    private static HoldingExtensionResponse ToResponse(HoldingScheduleChange c, Batch b) => new(c.HoldingScheduleChangeId, b.BatchCode, b.Title, c.Status,
        c.Days, c.ReasonCode ?? "", HarvestReasons.Label(c.ReasonCode, HarvestReasons.Extension, c.ReasonNote),
        c.PreviousEndDate ?? default, c.NewEndDate ?? default, c.RequestedAt, c.DecidedAt, c.DecisionNote);
}

/// <summary>Chạy mỗi 15 phút; tắt bằng Holding:HarvestScheduleJob:Enabled = false.</summary>
public sealed class HarvestScheduleJob(IServiceScopeFactory scopes, ILogger<HarvestScheduleJob> logger, IConfiguration config) : RecurringJob(scopes, logger, config)
{
    public const string EnabledKey = "Holding:HarvestScheduleJob:Enabled";
    private readonly bool enabled = config.GetValue(EnabledKey, true);
    protected override TimeSpan Interval => TimeSpan.FromMinutes(15);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => enabled ? base.ExecuteAsync(stoppingToken) : Task.CompletedTask;

    protected override Task RunAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<HarvestScheduleService>().RunAsync(ct);
}
