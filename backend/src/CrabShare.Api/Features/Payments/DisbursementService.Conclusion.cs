using System.Text.Json;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// Mốc giữa vụ bị vướng (bị dừng chi, quá hạn giải trình, ảnh bị bác, thiếu nhật ký, chưa gửi trước khi thu hoạch) thì Admin kết luận theo hồ sơ:
/// đủ căn cứ trở về hàng chờ duyệt, không đạt thì dừng hẳn. Không có nhánh nào tự duyệt hay tự dừng khi hết hạn.
/// </summary>
public sealed partial class DisbursementService
{
    private const string TrancheEntity = "disbursement_tranche";
    private const string Conclude = "conclude";

    private static readonly string[] HarvestedStatuses = ["Harvesting", "Selling", NoStockClosure.Status, "AwaitingSettlement", "Settling"];

    /// <summary>
    /// Mốc giữa vụ không còn ai khác xử lý được: bị dừng chi hoặc chưa gửi mà Lô đã thu hoạch, và lệnh chi thất bại khi Lô đã dừng nuôi.
    /// </summary>
    private IQueryable<DisbursementTranche> AwaitingConclusion() => db.DisbursementTranches.Where(t =>
        t.MilestoneKind == "MidCycle" && t.Batch.BatchMode == "P" && t.Batch.HasHolding
        && !db.Settlements.Any(s => s.BatchId == t.BatchId && SettlementService.LockedStatuses.Contains(s.Status))
        && !t.PaymentInstructions.Any(i => i.Status != "Failed" && i.Status != "Cancelled")
        && (((t.Status == "Planned" || t.Status == "Blocked") && HarvestedStatuses.Contains(t.Batch.Status)
                && t.Batch.LiquidationStartedAt == null && t.Batch.StockDepletedAt == null)
            || (t.Status == "Released" && t.PaymentInstructions.Any(i => i.Status == "Failed")
                && (t.Batch.LiquidationStartedAt != null || t.Batch.StockDepletedAt != null))));

    /// <summary>Kết luận được gì lúc này; null khi mốc còn đường xử lý chuẩn (hộ nuôi gửi hoặc giải trình, Admin duyệt) hoặc tiền đang đi, đã đi.</summary>
    private async Task<(TrancheConclusionCase Case, GateResult Gate)?> ConclusionAsync(Batch batch, DisbursementTranche tranche, DateTimeOffset now, CancellationToken ct)
    {
        if (tranche.MilestoneKind != "MidCycle" || batch is not { BatchMode: "P", HasHolding: true }) return null;
        var farmStopped = MidCycleObligation.FarmStopped(batch);
        var waiting = tranche.Status switch
        {
            "Requested" => true,
            "NeedsExplanation" => tranche.ExplanationDeadline < now && tranche.ExplanationSubmittedAt is null,
            "Blocked" => !farmStopped,
            "Planned" => !farmStopped && HarvestedStatuses.Contains(batch.Status),
            "Released" => true,
            _ => false,
        };
        if (!waiting) return null;
        var sent = await db.PaymentInstructions.AsNoTracking().Where(i => i.TrancheId == tranche.PaymentRecordId).Select(i => i.Status).ToListAsync(ct);
        if (sent.Any(s => s is not ("Created" or "Failed" or "Cancelled"))
            || await db.Settlements.AnyAsync(s => s.BatchId == batch.BatchId && SettlementService.LockedStatuses.Contains(s.Status), ct))
            return null;
        if (tranche.Status == "Released" && farmStopped)
        {
            const string onlyStop = "Lô đã dừng nuôi nên không gửi lại lệnh chi thất bại. Đối soát với ngân hàng rồi kết luận dừng mốc này.";
            return sent.Contains("Failed") ? (new([], onlyStop, false), new GateResult(null, onlyStop, "Admin")) : null;
        }
        // Đã duyệt mà lệnh chưa đi thì ảnh thả của mốc 1 bị bác: lệnh đang bị giữ lại, chỉ Admin gỡ được.
        if (tranche.Status == "Released" && (!batch.IsCreditA1() || sent.All(s => s == "Cancelled")
            || (await BadM1EvidenceAsync(db, batch.BatchId, batch.DisbursementTranches.FirstOrDefault(t => t.MilestoneKind == "Receipt")?.PaymentRecordId,
                tranche.PaymentRecordId, ct)).Count == 0))
            return null;
        if (tranche.Status == "Planned" && (await GateDetailsAsync(batch, tranche, now, ct)).Reason is null) return null;

        var gate = await GateDetailsAsync(batch, tranche, now, ct, ignoreStatus: true, concluding: true);
        var issues = gate.Issues ?? [];
        if (tranche.Status == "Requested" && gate.Reason is null && issues.Count == 0) return null;
        var explained = tranche.ExplanationEvidenceId is { } evidenceId
            && await db.Evidences.AnyAsync(e => e.EvidenceRecordId == evidenceId && e.ReviewStatus != "Rejected" && e.ReviewStatus != "Flagged", ct);
        return (new([.. issues.Select(i => i.Reason)], gate.Reason, issues.Count > 0 && !explained), gate);
    }

    /// <summary>
    /// Admin kết luận mốc giữa vụ bị vướng. Đủ căn cứ: trở về hàng chờ duyệt, giữ giờ gửi và hồ sơ gốc, chưa lập lệnh chi; mốc đã duyệt thì
    /// giữ nguyên lệnh cũ để gửi tiếp. Không đạt: dừng hẳn; lệnh chưa đi hoặc đã thất bại bị huỷ để không ai gửi lại.
    /// </summary>
    public async Task<TrancheResponse> ConcludeAsync(long trancheId, ConcludeTrancheRequest req, CancellationToken ct)
    {
        var accepted = req.Accepted!.Value;
        var reason = req.Reason.Trim();
        (string Uri, string ContentType, string Sha256)? proof = null;
        if (req.File is { } file)
        {
            var (bytes, type, extension, digest) = await SupplierPayableService.ReadDocumentFileAsync(images, file, ct);
            await using var content = new MemoryStream(bytes, writable: false);
            proof = ((await files.SaveAsync(content, $"conclusion{extension}", type, "tranche-conclusions", ct)).Uri, type, digest);
        }

        (long OperatorId, string BatchCode, byte TrancheNo, decimal PlannedAmount, string Status) notify = default;
        TrancheResponse response;
        try
        {
            response = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var (batch, tranche) = await LoadTrancheAsync(trancheId, ct);
                var now = Now();
                if (await ConclusionAsync(batch, tranche, now, ct) is not var (found, gate))
                    throw new BusinessRuleException("tranche.not_concludable", "Mốc này không chờ kết luận. Tải lại trang để xem trạng thái hiện tại.");
                var before = new { tranche.Status };
                List<(PaymentInstruction Instruction, string Before)> cancelled = [];
                if (accepted)
                {
                    if (found.CannotAccept is { } unmet)
                        throw new BusinessRuleException("tranche.not_eligible", unmet);
                    if (found.EvidenceRequired && proof is null)
                        throw new BusinessRuleException("tranche.conclusion_evidence_required", "Hồ sơ còn chỗ vướng: đính kèm ảnh hoặc PDF đối soát để kết luận đủ căn cứ.");
                    var plan = gate.Dossier!;
                    var conclusion = new DossierConclusion(now, me.UserId, reason,
                        [.. plan.Snapshot.Conclusion?.Accepted ?? [], .. gate.Issues!.Select(i => new AcceptedIssue(i.Code, i.Items))]);
                    StoreDossier(batch, tranche, plan with { Snapshot = plan.Snapshot with { Conclusion = conclusion } }, plan.Source ?? "Reconstructed", now);
                    if (tranche.Status != "Released") tranche.Status = "Requested";
                    tranche.RequestedAt ??= now;
                }
                else
                {
                    tranche.Status = "Stopped";
                    foreach (var i in await db.PaymentInstructions.Where(i => i.TrancheId == trancheId && (i.Status == "Created" || i.Status == "Failed")).ToListAsync(ct))
                    {
                        cancelled.Add((i, i.Status));
                        i.Status = "Cancelled";
                        i.CancelledAt = i.UpdatedAt = now;
                        i.CancelReason = reason;
                    }
                }
                tranche.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync(TrancheEntity, trancheId, Conclude, before, new
                {
                    tranche.Status, batch.BatchCode, tranche.TrancheNo, accepted, reason, issues = gate.Issues?.Select(i => new { i.Code, i.Items }),
                    fileUri = proof?.Uri, contentType = proof?.ContentType, sha256 = proof?.Sha256,
                }, now, ct);
                foreach (var (i, was) in cancelled)
                    await audit.WriteAsync("payment_instruction", i.PaymentRecordId, "cancel", new { status = was }, new { i.Status, i.CancelReason, trancheId }, now, ct);
                notify = (batch.OperatorId, batch.BatchCode, tranche.TrancheNo, tranche.PlannedAmount, tranche.Status);
                return (await DescribeAsync([batch], [trancheId], ct)).Single();
            }, ct);
        }
        catch
        {
            if (proof is { } unused) await files.DeleteAsync(unused.Uri, CancellationToken.None);
            throw;
        }

        if (emailNotifier is not null && notify.Status != "Released")
            await emailNotifier.NotifyTrancheDecisionAsync(notify.OperatorId, notify.BatchCode, notify.TrancheNo, notify.PlannedAmount, notify.Status, reason, null, ct);
        return response;
    }

    /// <summary>Tệp chứng cứ của một lần kết luận. Chỉ Admin đọc: tệp không thành bằng chứng của Lô nên không hiện cho nhà đầu tư.</summary>
    public async Task<(Stream Content, string ContentType)> ConclusionFileAsync(long trancheId, long auditId, CancellationToken ct)
    {
        var row = await db.AuditLogs.AsNoTracking()
            .SingleOrDefaultAsync(a => a.AuditId == auditId && a.EntityType == TrancheEntity && a.EntityId == trancheId && a.ActionType == Conclude, ct);
        return StepOf(row?.NewValue) is { FileUri: { } uri } step
            ? (await files.OpenReadAsync(uri, ct), step.ContentType!)
            : throw new NotFoundException("tranche.conclusion_file_not_found", "Không tìm thấy tệp chứng cứ.");
    }

    // ---------- Lịch sử ----------

    private static readonly string[] HistoryActions = ["request", "need_explanation", "resubmit_explanation", "explanation_expired", "block", Conclude, "release"];

    private sealed record AuditedStep(string? Reason = null, bool? Accepted = null, string? FileUri = null, string? ContentType = null);

    private static AuditedStep StepOf(string? json) => json is null ? new() : JsonSerializer.Deserialize<AuditedStep>(json, JsonSerializerOptions.Web) ?? new();

    /// <summary>Các bước đã qua của từng đợt, cũ trước. Hộ nuôi đọc được lý do nhưng không thấy tên người duyệt và tệp chứng cứ nội bộ.</summary>
    private async Task<ILookup<long, TrancheHistoryStep>> HistoryAsync(IReadOnlyCollection<long> trancheIds, CancellationToken ct)
    {
        var forAdmin = me.IsInRole(Common.Auth.Roles.PlatformAdmin);
        var rows = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == TrancheEntity && trancheIds.Contains(a.EntityId) && HistoryActions.Contains(a.ActionType))
            .OrderBy(a => a.AuditId)
            .Select(a => new { a.AuditId, a.EntityId, a.ActionType, a.OccurredAt, a.NewValue, ByName = a.ActorUser == null ? null : a.ActorUser.FullName })
            .ToListAsync(ct);
        return rows.ToLookup(r => r.EntityId, r =>
        {
            var step = StepOf(r.NewValue);
            return new TrancheHistoryStep(r.ActionType, r.OccurredAt, step.Reason, step.Accepted, forAdmin ? r.ByName : null,
                forAdmin && step.FileUri is not null ? $"/api/admin/tranches/{r.EntityId}/conclusions/{r.AuditId}/file" : null);
        });
    }

    /// <summary>Đợt bị dừng thì nói rõ vì sao, theo quyết định gần nhất của Admin.</summary>
    private static string? StoppedReason(DisbursementTranche tranche, IReadOnlyList<TrancheHistoryStep> steps) => (tranche.Status, steps.LastOrDefault()) switch
    {
        ("Blocked", { Action: "block", Reason: { } why }) => $"Đợt này đã bị dừng chi. Lý do: {why}",
        ("Stopped", { Action: Conclude, Reason: { } why }) => $"Quản trị viên đã kết luận dừng hẳn đợt này. Lý do: {why}",
        _ => null,
    };
}
