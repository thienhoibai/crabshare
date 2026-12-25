using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Batches;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Alerts;

public sealed partial class AlertService
{
    public async Task<PagedResult<AlertResponse>> ListAdminAsync(AdminAlertFilter filter, PageQuery paging, CancellationToken ct)
    {
        await RequireRoleAsync(Roles.PlatformAdmin, ct);
        var query = db.Alerts.AsNoTracking();
        if (filter.Status is not null) query = query.Where(a => a.Status == filter.Status);
        if (filter.Severity is not null) query = query.Where(a => a.Severity == filter.Severity);
        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var text = filter.Q.Trim(); var id = long.TryParse(text, out var parsed) ? parsed : -1;
            query = query.Where(a => a.CareRecordId == id || a.Batch.BatchCode.Contains(text) || EF.Functions.Collate(a.Batch.Title, PagingExtensions.NoAccent).Contains(text)
                || a.Batch.Operator.LegalName.Contains(text) || a.Message.Contains(text));
        }
        var page = await query.OrderByDescending(a => a.EscalatedAt).ThenByDescending(a => a.CareRecordId)
            .Select(a => new AlertResponse(a.CareRecordId, a.Batch.BatchCode, a.Batch.Operator.LegalName, a.AlertType, a.Severity,
                a.Message, a.RaisedAt, a.AckDeadline, a.Status, a.AcknowledgedAt, a.AcknowledgedBy, a.ResponseNote, a.EscalatedAt, null, a.ResolutionDecision, a.Batch.Title))
            .ToPagedAsync(paging, ct);
        // Không ghi đè phản hồi hộ nuôi. Kết quả xử lý quản trị được lưu bền trong audit.
        var resolvedIds = page.Items.Where(a => a.Status == "Resolved").Select(a => a.Id).ToArray();
        var decisions = await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == "Alert" && a.ActionType == "ResolveAlert" && resolvedIds.Contains(a.EntityId))
            .OrderByDescending(a => a.AuditId).Select(a => new { a.EntityId, a.NewValue }).ToListAsync(ct);
        var notes = decisions.GroupBy(a => a.EntityId).ToDictionary(g => g.Key, g => ResolutionNote(g.First().NewValue));
        return page with { Items = page.Items.Select(a => a with { ResolutionNote = notes.GetValueOrDefault(a.Id), Message = LotNames.Use(a.Message, a.BatchCode, a.BatchTitle) }).ToList() };
    }

    public Task<AlertResponse> ResolveAsync(long id, string note, CancellationToken ct) => ResolveAsync(id, note, null, ct);

    public Task<AlertResponse> ResolveAsync(long id, string note, string? decision, CancellationToken ct)
    {
        ValidateNote(note);
        if (decision is not null && decision is not ("Continue" or "Stop"))
            throw new BusinessRuleException("alerts.invalid_decision", "Quyết định xử lý cảnh báo chỉ nhận Continue hoặc Stop.");
        return TransactionAsync(async previous =>
        {
            await RequireRoleAsync(Roles.PlatformAdmin, ct);
            var alert = await db.Alerts.Include(a => a.Batch).ThenInclude(b => b.Operator).SingleOrDefaultAsync(a => a.CareRecordId == id, ct) ?? throw Missing();
            // Đã chọn Dừng mà sau đó biểu quyết của nhà đầu tư đã chốt: Admin được đánh giá lại thành nuôi tiếp (WF3).
            var reevaluate = alert.Status == "Resolved" && alert.ResolutionDecision == "Stop" && decision == "Continue" &&
                await db.CollectiveDecisions.AnyAsync(d => d.BatchId == alert.BatchId && d.DecisionKind == "EarlyLiquidation" &&
                    d.Status == "Rejected" && d.DecidedAt > alert.UpdatedAt, ct);
            if (alert.Status == "Resolved" && !reevaluate)
                throw new ConflictException("alerts.status_changed", "Cảnh báo đã được đóng. Vui lòng tải lại.");
            if (decision is null && alert.AlertType == nameof(AlertType.Mortality) && alert.Severity == nameof(AlertSeverity.Critical))
                throw new BusinessRuleException("alerts.decision_required", "Cua chết hàng loạt: chọn nuôi tiếp hoặc dừng trước khi đóng cảnh báo.");
            var old = Snapshot(alert);
            alert.Status = "Resolved";
            alert.ResolutionDecision = decision;
            alert.UpdatedAt = Now();
            AppendAudit(alert, "ResolveAlert", old, previous, note.Trim());
            await db.SaveChangesAsync(ct);
            return Response(alert) with { ResolutionNote = note.Trim(), ResolutionDecision = alert.ResolutionDecision };
        }, ct);
    }

    private static string? ResolutionNote(string? value)
    {
        if (value is null) return null;
        using var json = JsonDocument.Parse(value);
        return json.RootElement.TryGetProperty("resolutionNote", out var note) ? note.GetString() : null;
    }
}
