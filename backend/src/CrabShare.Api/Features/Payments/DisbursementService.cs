using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// UC18 giải ngân theo mốc (TH-10, TL-03 §6.2): chủ hộ nuôi xin đợt <c>no</c> khi điều kiện mốc đạt; admin duyệt → lệnh chi
/// <c>Disbursement</c> tới tài khoản nhận tiền của hộ nuôi, hoặc yêu cầu giải trình (72 giờ), hoặc dừng chi.
/// Áp dụng đồng nhất quyết định 1A (nợ quá hạn giữ M2), 2A (sự cố chết hàng loạt nghiêm trọng giữ M1 &amp; M2),
/// kiểm tra lệnh chi M1 Succeeded trước M2, đối soát ảnh xuyên nguồn, biên bản mẫu hộp và hạn giải trình 72 giờ.
/// </summary>
public sealed partial class DisbursementService(AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock,
    IPaymentEmailNotifier? emailNotifier = null, PlatformParameters? parameters = null)
{
    public const int ExplanationHours = 72;
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);
    private static readonly string[] DisbursableBatchStatuses = ["Funding", "Stocked", "InProduction", "Harvesting"];

    private sealed record GateResult(
        string? Code,
        string? Reason,
        string? Owner,
        SupplierPayableService.BatchPayableGateSummary? Payables = null,
        string? M1InstructionStatus = null,
        ReceiptMilestoneSummary? ReceiptSummary = null,
        HashSet<long>? StockPhotoEvidenceIds = null,
        DossierPlan? Dossier = null);

    // ---------- Người nuôi ----------

    /// <summary>Các đợt giải ngân của lô thuộc hộ nuôi của tôi, kèm lý do chưa xin được. Trang của một lô chỉ cần đợt của lô đó.</summary>
    public async Task<IReadOnlyList<TrancheResponse>> ListForOperatorAsync(string? batchCode, CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        var mine = db.Batches.AsNoTracking().Where(b => b.OperatorId == operatorId);
        if (!string.IsNullOrWhiteSpace(batchCode)) mine = mine.Where(b => b.BatchCode == batchCode);
        var batches = await LoadAsync(mine, ct);
        return await DescribeAsync(batches, null, ct);
    }

    public Task<TrancheResponse> RequestAsync(string batchCode, byte trancheNo, CancellationToken ct)
        => RequestAsync(batchCode, trancheNo, null, ct);

    /// <summary>Chủ hộ nuôi xin giải ngân đợt <paramref name="trancheNo"/>; điều kiện chưa đạt → 422 kèm mã lỗi và lý do.</summary>
    public async Task<TrancheResponse> RequestAsync(string batchCode, byte trancheNo, TrancheRequestPayload? req, CancellationToken ct)
    {
        DateTimeOffset? expiredDeadline = null;
        var result = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var operatorId = me.RequireOperatorId();
            if (!await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == operatorId && m.MemberRole == "Owner", ct))
                throw new ForbiddenException("tranche.owner_only", "Chỉ chủ hộ nuôi mới xin giải ngân được.");
            var batch = (await LoadAsync(db.Batches.Where(b => b.BatchCode == batchCode && b.OperatorId == operatorId), ct)).SingleOrDefault()
                        ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô của hộ nuôi bạn.");
            if (await db.ProcurementOrders.AnyAsync(p => p.BatchId == batch.BatchId &&
                (p.ProcurementCaseStatus == "Reconciliation" || p.ProcurementCaseStatus == "ManualReview" || p.ProcurementCaseStatus == "Closed"), ct))
                throw new BusinessRuleException("tranche.procurement_stopped", "Lô đã dừng mua nguồn để đối soát.");
            var tranche = batch.DisbursementTranches.SingleOrDefault(t => t.TrancheNo == trancheNo)
                          ?? throw new NotFoundException("tranche.not_found", $"Lô {batchCode} không có đợt giải ngân {trancheNo}.");
            var now = Now();

            var isExplanationResubmit = tranche.Status == "NeedsExplanation";
            string? cleanNote = string.IsNullOrWhiteSpace(req?.ExplanationNote) ? null : req.ExplanationNote.Trim();
            long? evidenceId = req?.ExplanationEvidenceId;

            if (isExplanationResubmit)
            {
                if (tranche.ExplanationDeadline is { } dl && now > dl && tranche.ExplanationSubmittedAt is null)
                {
                    tranche.ExplanationExpiredEscalatedAt ??= now;
                    tranche.UpdatedAt = now;
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("disbursement_tranche", tranche.PaymentRecordId, "explanation_expired", null,
                        new { batch.BatchCode, tranche.TrancheNo, tranche.ExplanationDeadline, escalatedAt = now }, now, ct);
                    expiredDeadline = dl;
                    return (TrancheResponse?)null;
                }
                if (cleanNote is null && evidenceId is null)
                    throw new BusinessRuleException("tranche.explanation_required",
                        "Đợt giải ngân đang chờ giải trình; vui lòng nhập nội dung phản hồi hoặc đính kèm bằng chứng mới sau lần yêu cầu.");
                if (evidenceId is { } eid)
                {
                    var ev = await db.Evidences.AsNoTracking()
                        .FirstOrDefaultAsync(e => e.EvidenceRecordId == eid && e.BatchId == batch.BatchId, ct)
                        ?? throw new BusinessRuleException("tranche.explanation_evidence_invalid", "Bằng chứng giải trình không tồn tại hoặc không thuộc lô này.");
                    if (ev.ReviewStatus == "Rejected")
                        throw new BusinessRuleException("tranche.explanation_evidence_invalid", "Không thể dùng bằng chứng đã bị từ chối để giải trình.");
                    if (tranche.ExplanationRequestedAt is { } reqAt && ev.CreatedAt <= reqAt)
                        throw new BusinessRuleException("tranche.explanation_evidence_stale", "Bằng chứng giải trình phải được tải lên sau thời điểm Admin yêu cầu.");
                    if (await db.DisbursementTranches.AsNoTracking().AnyAsync(t => t.ExplanationEvidenceId == eid && t.PaymentRecordId != tranche.PaymentRecordId, ct))
                        throw new BusinessRuleException("tranche.explanation_evidence_reused", "Bằng chứng giải trình đã được gắn cho đợt chi khác.");
                }
            }

            var gate = await GateDetailsAsync(batch, tranche, now, ct);
            if (gate.Reason is not null)
                throw new BusinessRuleException(
                    gate.Code is "tranche.explanation_expired" or "tranche.explanation_required" or "tranche.liquidation_vote_pending" ? gate.Code : "tranche.not_eligible",
                    gate.Reason);

            var before = new { tranche.Status, tranche.ExplanationDeadline, tranche.ExplanationSubmittedAt };
            tranche.Status = "Requested";
            tranche.RequestedAt = now;
            if (isExplanationResubmit)
            {
                tranche.ExplanationSubmittedAt ??= now;
                if (cleanNote is not null) tranche.ExplanationNote = cleanNote;
                if (evidenceId is not null) tranche.ExplanationEvidenceId = evidenceId;
            }
            else
            {
                tranche.ExplanationDeadline = null;
            }
            tranche.UpdatedAt = now;
            if (gate.Dossier is { } plan)
                // Gửi lại giữ mốc ảnh và bộ bằng chứng của lần đầu, chỉ thêm giải trình thành một phiên bản mới.
                StoreDossier(batch, tranche,
                    isExplanationResubmit ? plan with { Snapshot = plan.Snapshot with { ExplanationNote = cleanNote, ExplanationEvidenceId = evidenceId } } : plan,
                    isExplanationResubmit && plan.PreviousVersion == 0 ? "Reconstructed" : "Submitted", now);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("disbursement_tranche", tranche.PaymentRecordId, isExplanationResubmit ? "resubmit_explanation" : "request", before,
                new { tranche.Status, batch.BatchCode, tranche.TrancheNo, plannedAmount = (long)tranche.PlannedAmount, requestedAt = now, tranche.ExplanationSubmittedAt, tranche.ExplanationEvidenceId }, now, ct);
            return (await DescribeAsync([batch], [tranche.PaymentRecordId], ct)).Single();
        }, ct);

        if (expiredDeadline is { } ed)
            throw new BusinessRuleException("tranche.explanation_expired",
                $"Đã quá hạn giải trình 72 giờ ({ed.ToOffset(Vietnam):HH:mm dd/MM/yyyy}); hồ sơ đã chuyển Admin xem xét.");
        return result!;
    }

    // ---------- Admin ----------

    /// <summary>Đợt giải ngân cho admin, mặc định các đợt đang chờ xử lý (Requested, NeedsExplanation).</summary>
    public async Task<TranchePage> ListForAdminAsync(TrancheListQuery filter, PageQuery paging, CancellationToken ct)
    {
        string[] statuses = string.IsNullOrWhiteSpace(filter.Status) ? ["Requested", "NeedsExplanation"] : [filter.Status];
        var query = db.DisbursementTranches.AsNoTracking().Where(t => statuses.Contains(t.Status));
        if (filter.Term() is { } term)
            query = query.Where(t => t.Batch.BatchCode.Contains(term) || EF.Functions.Collate(t.Batch.Title, PagingExtensions.NoAccent).Contains(term)
                || EF.Functions.Collate(t.Batch.Operator.LegalName, PagingExtensions.NoAccent).Contains(term));
        // Xét điều kiện mở mốc tốn nhiều truy vấn, nên chọn xong các đợt của trang rồi mới xét.
        var page = await query.OrderBy(t => t.Batch.BatchCode).ThenBy(t => t.TrancheNo).ThenBy(t => t.PaymentRecordId)
            .Select(t => new { t.PaymentRecordId, t.BatchId }).ToPagedAsync(paging, ct);
        var ids = page.Items.Select(t => t.PaymentRecordId).ToList();
        var batchIds = page.Items.Select(t => t.BatchId).Distinct().ToList();
        IReadOnlyList<TrancheResponse> items = ids.Count == 0 ? []
            : await DescribeAsync(await LoadAsync(db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)), ct), ids, ct);

        var waiting = await db.DisbursementTranches.Where(t => t.Status == "Requested" || t.Status == "NeedsExplanation")
            .GroupBy(t => t.Status).Select(g => new { Status = g.Key, Count = g.Count(), Amount = g.Sum(t => t.PlannedAmount) }).ToListAsync(ct);
        var requested = waiting.SingleOrDefault(w => w.Status == "Requested");
        var requestedAmount = (long)(requested?.Amount ?? 0);
        // Đợt 1 của Lô trả thẳng: phần tiền cua nằm ở mục Trả nhà cung cấp, không tính vào tiền chờ duyệt cho hộ nuôi.
        var direct = await db.DisbursementTranches.AsNoTracking().Include(t => t.Batch)
            .Where(t => t.Status == "Requested" && t.MilestoneKind == "Receipt" && t.Batch.SeedPayoutMode == SeedPayoutModes.Direct).ToListAsync(ct);
        foreach (var t in direct) requestedAmount -= (long)t.PlannedAmount - await DirectSupplierPay.OperatorAmountAsync(db, t.Batch, t, ct);
        return new TranchePage(items, page.Page, page.PageSize, page.Total, new TrancheSummary(
            requested?.Count ?? 0, requestedAmount, waiting.SingleOrDefault(w => w.Status == "NeedsExplanation")?.Count ?? 0));
    }

    /// <summary>Duyệt chi: đợt Requested → Released, lập lệnh chi Disbursement (Created) tới tài khoản nhận tiền đang dùng của hộ nuôi.</summary>
    public async Task<TrancheResponse> ReleaseAsync(long trancheId, CancellationToken ct)
    {
        (long OperatorId, string BatchCode, byte TrancheNo, decimal PlannedAmount)? notify = null;
        var response = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            await db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM dbo.payment_record WITH (UPDLOCK, HOLDLOCK) WHERE payment_record_id = {0}",
                [trancheId], ct);
            var (batch, tranche) = await LoadTrancheAsync(trancheId, ct);
            if (await db.ProcurementOrders.AnyAsync(p => p.BatchId == batch.BatchId &&
                (p.ProcurementCaseStatus == "Reconciliation" || p.ProcurementCaseStatus == "ManualReview" || p.ProcurementCaseStatus == "Closed"), ct))
                throw new BusinessRuleException("tranche.procurement_stopped", "Lô đã dừng mua nguồn để đối soát.");
            if (tranche.Status != "Requested")
                throw new BusinessRuleException("tranche.not_requested", "Chỉ duyệt được đợt người nuôi đang xin giải ngân.");
            if (await db.PaymentInstructions.AsNoTracking()
                    .AnyAsync(i => i.TrancheId == tranche.PaymentRecordId && i.Status != "Failed" && i.Status != "Cancelled", ct))
                throw new ConflictException("tranche.already_released", "Đợt giải ngân này đã có lệnh chi hợp lệ.");
            var now = Now();
            if (tranche.ExplanationRequestedAt is not null && tranche.ExplanationSubmittedAt is null)
                throw new BusinessRuleException("tranche.explanation_required",
                    "Đợt giải ngân chưa có phản hồi giải trình mới sau lần Admin yêu cầu.");
            // Điều kiện mốc có thể đã đổi từ lúc xin (ví dụ bằng chứng mới bị gắn cờ, nợ quá hạn, sự cố chết): kiểm tra lại dưới khoá
            var gate = await GateDetailsAsync(batch, tranche, now, ct, ignoreStatus: true);
            if (gate.Reason is not null)
                throw new BusinessRuleException(
                    gate.Code is "tranche.explanation_expired" or "tranche.explanation_required" or "tranche.liquidation_vote_pending" ? gate.Code : "tranche.not_eligible",
                    gate.Reason);
            if (batch.BatchAccount is not { Status: "Open" } account)
                throw new BusinessRuleException("payment.batch_account_unavailable", $"Tài khoản chuyên dùng của lô {batch.BatchCode} không ở trạng thái mở.");
            var payout = await db.PayoutAccounts.AsNoTracking()
                .Where(p => p.OwnerOperatorId == batch.OperatorId && p.Status == "Active")
                .OrderByDescending(p => p.UserRecordId)
                .FirstOrDefaultAsync(ct)
                ?? throw new BusinessRuleException("payment.no_payout_account", "Hộ nuôi chưa có tài khoản nhận tiền đang dùng.");
            // TH-15: không giải ngân vượt số vốn đã chốt (bỏ qua lệnh Failed và Cancelled)
            var disbursed = await db.PaymentInstructions
                .Where(i => i.BatchAccountId == account.BatchRecordId && i.InstructionType == "Disbursement" && i.Status != "Failed" && i.Status != "Cancelled")
                .SumAsync(i => (decimal?)i.Amount, ct) ?? 0;
            // Lô trả thẳng: tiền cua đi tới nhà cung cấp bằng lệnh riêng, hộ nuôi chỉ nhận phần thức ăn, điện nước.
            var amount = await DirectSupplierPay.OperatorAmountAsync(db, batch, tranche, ct);
            if (disbursed + amount > (batch.TotalConfirmedCapital ?? 0))
                throw new BusinessRuleException("payment.insufficient_capital",
                    $"Tổng giải ngân sẽ vượt số vốn đã chốt ({(batch.TotalConfirmedCapital ?? 0):N0} đ); cần xử lý theo luồng thanh lý hoặc điều chỉnh quy mô (TL-03, TL-17).");

            var instruction = new PaymentInstruction
            {
                BatchAccountId = account.BatchRecordId, InstructionType = "Disbursement", Amount = amount,
                PayoutAccountId = payout.UserRecordId, TrancheId = tranche.PaymentRecordId, Status = "Created",
                BeneficiaryNote = $"Giải ngân đợt {tranche.TrancheNo} lô {batch.BatchCode}", CreatedAt = now, UpdatedAt = now,
            };
            db.PaymentInstructions.Add(instruction);
            if (gate.Dossier is { PreviousVersion: 0 } rebuilt)
                StoreDossier(batch, tranche, rebuilt, "Reconstructed", now);
            tranche.Status = "Released";
            tranche.ReleasedAt = now;
            tranche.UpdatedAt = now;
            if (tranche.MilestoneKind == "Receipt" && gate.StockPhotoEvidenceIds is { Count: > 0 } usedEvIds)
            {
                var usedEvs = await db.Evidences.Where(e => usedEvIds.Contains(e.EvidenceRecordId)).ToListAsync(ct);
                foreach (var ev in usedEvs) ev.ReleasedForTrancheId = tranche.PaymentRecordId;
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("disbursement_tranche", tranche.PaymentRecordId, "release", new { status = "Requested" },
                new { tranche.Status, batch.BatchCode, tranche.TrancheNo, releasedAt = now, InstructionId = instruction.PaymentRecordId }, now, ct);
            await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "create", null,
                new { type = "Disbursement", amount = (long)instruction.Amount, TrancheId = tranche.PaymentRecordId, PayoutAccountId = payout.UserRecordId }, now, ct);
            notify = (batch.OperatorId, batch.BatchCode, tranche.TrancheNo, amount);
            return (await DescribeAsync([batch], [tranche.PaymentRecordId], ct)).Single();
        }, ct);

        if (emailNotifier is not null && notify is { } n)
            await emailNotifier.NotifyTrancheDecisionAsync(n.OperatorId, n.BatchCode, n.TrancheNo, n.PlannedAmount, "Released", null, null, ct);
        return response;
    }

    /// <summary>Yêu cầu giải trình (TL-03 §6.4): Requested → NeedsExplanation, hạn 72 giờ. Người nuôi xin lại sau khi bổ sung.</summary>
    public Task<TrancheResponse> RequestExplanationAsync(long trancheId, string reason, CancellationToken ct)
        => DecideAsync(trancheId, ["Requested"], "NeedsExplanation", "need_explanation", reason, ct);

    /// <summary>Dừng chi đợt này (TL-03 §6.4, không giải trình được).</summary>
    public Task<TrancheResponse> BlockAsync(long trancheId, string reason, CancellationToken ct)
        => DecideAsync(trancheId, ["Requested", "NeedsExplanation"], "Blocked", "block", reason, ct);

    private async Task<TrancheResponse> DecideAsync(long trancheId, string[] from, string to, string action, string reason, CancellationToken ct)
    {
        (long OperatorId, string BatchCode, byte TrancheNo, decimal PlannedAmount, DateTimeOffset? Deadline)? notify = null;
        var response = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (batch, tranche) = await LoadTrancheAsync(trancheId, ct);
            if (!from.Contains(tranche.Status))
                throw new BusinessRuleException("tranche.invalid_transition", $"Đợt đang ở trạng thái {tranche.Status}, không chuyển sang {to} được.");
            var now = Now();
            var before = new { tranche.Status };
            tranche.Status = to;
            if (to == "NeedsExplanation")
            {
                tranche.ExplanationRequestedAt = now;
                tranche.ExplanationDeadline = now.AddHours(ExplanationHours);
                tranche.ExplanationSubmittedAt = null;
                tranche.ExplanationNote = null;
                tranche.ExplanationEvidenceId = null;
                tranche.ExplanationExpiredEscalatedAt = null;
            }
            tranche.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("disbursement_tranche", tranche.PaymentRecordId, action, before,
                new { tranche.Status, batch.BatchCode, tranche.TrancheNo, reason = reason.Trim(), tranche.ExplanationDeadline }, now, ct);
            notify = (batch.OperatorId, batch.BatchCode, tranche.TrancheNo, await DirectSupplierPay.OperatorAmountAsync(db, batch, tranche, ct), tranche.ExplanationDeadline);
            return (await DescribeAsync([batch], [tranche.PaymentRecordId], ct)).Single();
        }, ct);

        if (emailNotifier is not null && notify is { } n)
            await emailNotifier.NotifyTrancheDecisionAsync(n.OperatorId, n.BatchCode, n.TrancheNo, n.PlannedAmount, to, reason.Trim(), n.Deadline, ct);
        return response;
    }

    // ---------- Điều kiện mốc ----------

    /// <summary>Đánh giá điều kiện giải ngân (dùng chung cho danh sách, xin chi, duyệt chi và gửi lệnh chi).</summary>
    private async Task<GateResult> GateDetailsAsync(Batch batch, DisbursementTranche tranche, DateTimeOffset now, CancellationToken ct, bool ignoreStatus = false)
    {
        if (!ignoreStatus && tranche.Status is not ("Planned" or "NeedsExplanation"))
        {
            var msg = tranche.Status switch
            {
                "Requested" => "Đợt này đang chờ quản trị viên duyệt.",
                "Released" => "Đợt này đã được giải ngân.",
                "Blocked" => "Đợt này đã bị dừng chi.",
                "Stopped" => "Đợt này đã dừng do lô chuyển thanh lý hoặc không còn cua sống.",
                _ => $"Đợt đang ở trạng thái {tranche.Status}.",
            };
            return new GateResult("tranche.invalid_status", msg, tranche.Status == "Requested" ? "Admin" : null);
        }
        if (tranche.Status == "NeedsExplanation" && !ignoreStatus && tranche.ExplanationDeadline is { } dl && now > dl && tranche.ExplanationSubmittedAt is null)
            return new GateResult("tranche.explanation_expired",
                $"Đã quá hạn giải trình 72 giờ ({dl.ToOffset(Vietnam):HH:mm dd/MM/yyyy}); hồ sơ đã chuyển Admin xem xét.", "Admin");

        // WF3: đang biểu quyết thanh lý sớm hoặc còn mốc tỷ lệ sống chưa xử lý thì không chi, kể cả mốc đã xin trước đó.
        if (await LiquidationHold.CheckAsync(db, batch, ct) is { } hold)
            return new GateResult("tranche.liquidation_vote_pending", hold, "Admin");

        var previous = batch.DisbursementTranches
            .Where(t => t.TrancheNo < tranche.TrancheNo)
            .OrderByDescending(t => t.TrancheNo)
            .FirstOrDefault();
        var earlierUnreleased = batch.DisbursementTranches
            .Where(t => t.TrancheNo < tranche.TrancheNo && t.Status != "Released")
            .OrderBy(t => t.TrancheNo)
            .FirstOrDefault();
        if (tranche.MilestoneKind is { } kind)
        {
            if (earlierUnreleased is not null)
                return new GateResult("tranche.previous_unreleased", $"Mốc {earlierUnreleased.TrancheNo} chưa được giải ngân.", "Admin");
            return await MilestoneGateAsync(batch, tranche, kind, previous, now, ct);
        }
        if (batch is { BatchMode: "P", HasHolding: true } && batch.IsCreditA1())
            return new GateResult("tranche.invalid_milestone", "Mốc giải ngân không hợp lệ cho lô P nuôi hộp (thiếu loại mốc).", "Admin");
        if (!DisbursableBatchStatuses.Contains(batch.Status))
            return new GateResult("tranche.batch_status", "Lô không còn ở giai đoạn giải ngân.", null);
        if (earlierUnreleased is not null)
            return new GateResult("tranche.previous_unreleased", $"Đợt {earlierUnreleased.TrancheNo} chưa được giải ngân.", "Admin");
        if (tranche.PlannedDate is not { } planned)
            return new GateResult("tranche.no_planned_date", "Chưa xác định ngày giải ngân (chờ mốc thực tế của lô).", null);
        if (planned > DateOnly.FromDateTime(now.ToOffset(Vietnam).DateTime))
            return new GateResult("tranche.before_planned_date", $"Chưa tới ngày dự kiến {planned:dd/MM/yyyy}.", null);
        if (tranche.TrancheNo == 1)
            return FundingReadiness.ReadyAt(batch) is { } ready && ready <= now
                ? new GateResult(null, null, null)
                : new GateResult("tranche.funding_not_ready", "Lô chưa chốt đủ vốn hoặc còn hợp đồng chưa đủ hai chữ ký.", null);

        var fallbackStocked = batch.HasHolding
            ? await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: batch.IsCreditA1(), ct)
              ?? (batch.IsCreditA1() ? null : batch.StockedAt)
            : batch.StockedAt;
        if (fallbackStocked is null)
            return new GateResult("tranche.not_stocked", "Chưa có bằng chứng thả giống (lô chưa ghi nhận thả giống).", "Operator");
        var since = previous?.ReleasedAt ?? fallbackStocked;
        var evidence = await db.Evidences.AsNoTracking().Where(e => e.BatchId == batch.BatchId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Passed = g.Count(e => (e.ReviewStatus == "Accepted" || e.ReviewStatus == "Watch") && e.CapturedAt >= since),
                Flagged = g.Count(e => e.ReviewStatus == "Flagged"),
            })
            .SingleOrDefaultAsync(ct);
        if (evidence is null || evidence.Passed == 0)
            return new GateResult("tranche.evidence_missing", "Chưa có bằng chứng nuôi đạt yêu cầu kể từ đợt trước.", "Operator");
        if (evidence.Flagged > 0)
            return new GateResult("tranche.evidence_flagged", $"Còn {evidence.Flagged} bằng chứng bị gắn cờ, chờ kiểm định viên thẩm định.", "Admin");
        if (tranche.TrancheNo >= 3 && batch.ExpectedHarvestDate is null)
            return new GateResult("tranche.no_harvest_plan", "Chưa khai báo kế hoạch thu hoạch (ngày dự kiến).", "Operator");
        return new GateResult(null, null, null);
    }

    private static readonly string[] MilestoneBatchStatuses = ["Sourcing", "InProduction", "Harvesting", "Selling"];

    private async Task<(string? Code, string? Reason, string? Owner, string? M1Status)> CheckM1PayoutSucceededAsync(
        Batch batch, DisbursementTranche receiptTranche, CancellationToken ct)
    {
        var instructions = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.TrancheId == receiptTranche.PaymentRecordId && i.InstructionType == "Disbursement")
            .OrderByDescending(i => i.PaymentRecordId)
            .Select(i => new { i.PaymentRecordId, i.BatchAccountId, i.Amount, i.Status })
            .ToListAsync(ct);
        if (instructions.Count == 0)
            return ("tranche.m1_instruction_missing", "Cần đối soát lệnh chi mốc 1 (mốc 1 đã duyệt nhưng chưa có lệnh chi).", "Admin", "Missing");
        var succeeded = instructions.FirstOrDefault(i => i.Status == "Succeeded");
        if (succeeded is not null)
        {
            var expectedAccountId = batch.BatchAccount?.BatchRecordId
                ?? await db.BatchAccounts.AsNoTracking().Where(a => a.BatchId == batch.BatchId).Select(a => (long?)a.BatchRecordId).SingleOrDefaultAsync(ct);
            if (expectedAccountId is null || succeeded.BatchAccountId != expectedAccountId.Value
                || succeeded.Amount != await DirectSupplierPay.OperatorAmountAsync(db, batch, receiptTranche, ct))
                return ("tranche.m1_payout_mismatch", "Cần đối soát lệnh chi mốc 1 (tài khoản lô hoặc số tiền đã chuyển không khớp lịch mốc 1).", "Admin", "Mismatch");
            return (null, null, null, "Succeeded");
        }
        var latest = instructions[0];
        return latest.Status switch
        {
            "Created" => ("tranche.m1_payout_pending", "Chưa thể duyệt mốc 2 vì lệnh mốc 1 đã duyệt, chờ chuyển tiền.", "Admin", latest.Status),
            "Sent" => ("tranche.m1_payout_sent", "Chưa thể duyệt mốc 2 vì lệnh mốc 1 đang chờ ngân hàng xác nhận.", "Bank", latest.Status),
            "Failed" => ("tranche.m1_payout_failed", "Chưa thể duyệt mốc 2 vì lệnh mốc 1 chuyển thất bại; cần xử lý lại.", "Admin", latest.Status),
            "Cancelled" => ("tranche.m1_payout_cancelled", "Chưa thể duyệt mốc 2 vì lệnh mốc 1 đã bị huỷ; cần đối soát.", "Admin", latest.Status),
            _ => ("tranche.m1_payout_pending", $"Chưa thể duyệt mốc 2 vì lệnh mốc 1 đang ở trạng thái {latest.Status}.", "Admin", latest.Status),
        };
    }

    private async Task<bool> HasRejectedOrFlaggedM1EvidenceAsync(long batchId, long? receiptTrancheId, CancellationToken ct)
    {
        var stockEvIds = await db.BoxAssignments.AsNoTracking()
            .Where(a => a.BatchId == batchId && a.Reason == "Stock" && a.LeaveReason != "Returned" && a.EvidenceId != null)
            .Select(a => a.EvidenceId!.Value)
            .Distinct()
            .ToListAsync(ct);
        return await db.Evidences.AsNoTracking().AnyAsync(e =>
            e.BatchId == batchId
            && (e.ReviewStatus == "Rejected" || e.ReviewStatus == "Flagged")
            && ((receiptTrancheId != null && e.ReleasedForTrancheId == receiptTrancheId)
                || stockEvIds.Contains(e.EvidenceRecordId)), ct);
    }

    /// <summary>
    /// Cổng bằng chứng của mốc giải ngân theo BR v1.5 (BR-144, BR-145, BR-233) và các quyết định 1A, 2A, GN02–GN13.
    /// </summary>
    private async Task<GateResult> MilestoneGateAsync(Batch batch, DisbursementTranche tranche, string kind, DisbursementTranche? previous,
        DateTimeOffset now, CancellationToken ct)
    {
        if (batch.BatchMode != "P") return new GateResult("tranche.wrong_mode", "Chỉ lô P giải ngân Chi phí chuẩn theo mốc (BR-144).", null);
        if (batch.LiquidationStartedAt is not null) return new GateResult("tranche.liquidating", "Lô đang thanh lý sớm: các mốc chưa giải ngân đã dừng (BR-210).", null);
        // Lô đã vào chờ quyết toán khi mốc giữa vụ còn treo: chỉ mở riêng mốc này, và chỉ khi chưa lập bảng quyết toán.
        var strandedMidCycle = kind == "MidCycle" && batch.Status == "AwaitingSettlement"
            && !await db.Settlements.AnyAsync(s => s.BatchId == batch.BatchId, ct);
        if (!MilestoneBatchStatuses.Contains(batch.Status) && !strandedMidCycle)
            return new GateResult("tranche.batch_status", "Lô không còn ở giai đoạn giải ngân theo mốc.", null);
        var strictCreditA1 = batch.HasHolding && batch.IsCreditA1();
        if (strictCreditA1 && kind == "Custom")
            return new GateResult("tranche.custom_not_allowed", "Kế hoạch mốc tuỳ chỉnh trước nghiệm thu không được phép mở chi trên lô P nuôi hộp (BL-02).", "Admin");

        // Quyết định 2A: tạm dừng duyệt cả M1 và M2 khi còn sự cố chết hàng loạt nghiêm trọng chưa được Admin xử lý.
        if (strictCreditA1 && kind is ("Receipt" or "MidCycle"))
        {
            var (mmBlocking, mmReason, _) = await HoldingService.CheckUnresolvedMassMortalityAsync(db, batch.BatchId, parameters, now, ct);
            if (mmBlocking)
                return new GateResult("tranche.mass_mortality_unresolved", mmReason, "Admin");
        }

        DisbursementTranche? receiptTranche = null;
        string? m1Status = null;
        if (strictCreditA1 && kind != "Receipt")
        {
            receiptTranche = batch.DisbursementTranches.FirstOrDefault(t => t.MilestoneKind == "Receipt");
            if (receiptTranche is not null && receiptTranche.Status != "Released")
                return new GateResult("tranche.previous_unreleased", $"Mốc {receiptTranche.TrancheNo} (nhận cua) chưa được giải ngân.", "Admin");
        }
        switch (kind)
        {
            case "Receipt":
            {
                var (blocked, summary, usedIds) = await EvaluateReceiptGateDetailsAsync(batch, tranche, now, ct);
                return new GateResult(blocked is null ? null : "tranche.receipt_not_eligible", blocked,
                    blocked is null ? null : (summary.OpenReceiptCount > 0 || summary.PendingExceptionCount > 0 ? "Qc" : "Operator"),
                    ReceiptSummary: summary, StockPhotoEvidenceIds: usedIds);
            }
            case "MidCycle":
            {
                SupplierPayableService.BatchPayableGateSummary? payables = null;
                if (strictCreditA1 && receiptTranche is not null)
                {
                    var (m1Code, m1Reason, m1Owner, st) = await CheckM1PayoutSucceededAsync(batch, receiptTranche, ct);
                    m1Status = st;
                    if (m1Reason is not null)
                        return new GateResult(m1Code, m1Reason, m1Owner, M1InstructionStatus: m1Status);
                    if (batch.PaysSupplierDirectly() && (await DirectSupplierPay.EvaluateAsync(db, batch, ct)).PlatformDue > 0)
                        return new GateResult("tranche.supplier_unpaid", "Tiền cua chưa chuyển xong cho nhà cung cấp.", "Admin", M1InstructionStatus: m1Status);
                }

                var stocked = batch.HasHolding
                    ? (strictCreditA1
                        ? await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: true, ct)
                        : await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: false, ct) ?? batch.StockedAt)
                    : batch.StockedAt;
                if (stocked is not { } t0)
                    return new GateResult("tranche.not_stocked", "Lô chưa có lượt thả cua hợp lệ vào hộp (không tính lượt tạm đã trả).", "Operator", M1InstructionStatus: m1Status);

                DateTimeOffset? eligibleAt = null;
                if (strictCreditA1)
                {
                    if (batch.CycleDays <= 0)
                        return new GateResult("tranche.missing_cycle_days", "Thiếu thông tin số ngày chu kỳ nuôi để xét điều kiện giữa vụ.", "Admin", M1InstructionStatus: m1Status);
                    eligibleAt = HoldingStartPolicy.ComputeMidCycleEligibleAt(t0, batch.CycleDays)!.Value;
                    if (now < eligibleAt.Value)
                        return new GateResult("tranche.before_mid_cycle",
                            $"Chưa đủ nửa chu kỳ nuôi; có thể kiểm giữa vụ và xét mốc 2 từ {eligibleAt.Value.ToOffset(Vietnam):HH:mm 'ngày' dd/MM/yyyy}.", null, M1InstructionStatus: m1Status);
                }

                var aliveInBatch = await db.CrabUnits.CountAsync(c =>
                    c.BatchId == batch.BatchId &&
                    c.InventoryStatus != "PendingVerification" &&
                    c.InventoryStatus != "Dead" &&
                    c.InventoryStatus != "Destroyed" &&
                    c.InventoryStatus != "Lost" &&
                    c.InventoryStatus != "Returned", ct);
                if (batch.HasHolding && aliveInBatch == 0)
                    return new GateResult("tranche.no_alive_crabs", "Không còn con cua sống nào đang lưu nuôi trong Lô; cần xử lý sự cố thay vì giải ngân giữa vụ.", "Admin", M1InstructionStatus: m1Status);

                // Quyết định 1A: giữ M2 khi còn bất kỳ khoản công nợ nào quá hạn chưa thanh toán đủ hoặc chưa gia hạn hợp lệ.
                if (strictCreditA1)
                {
                    payables = await SupplierPayableService.EvaluateBatchPayablesAsync(db, batch.BatchId, now, ct);
                    if (payables.HasBlockingOverdue)
                    {
                        var reason = payables.OverdueWithPendingProofCount > 0
                            ? $"Còn {payables.OverdueRemainingVnd:N0} đ công nợ quá hạn, chờ Admin xác minh chứng từ trả vựa."
                            : $"Còn {payables.OverdueRemainingVnd:N0} đ công nợ nhà cung cấp quá hạn chưa thanh toán đủ hoặc gia hạn hợp lệ.";
                        return new GateResult(
                            payables.OverdueWithPendingProofCount > 0 ? "tranche.payable_overdue_pending_proof" : "tranche.payable_overdue",
                            reason,
                            payables.OverdueWithPendingProofCount > 0 ? "Admin" : "Operator",
                            Payables: payables,
                            M1InstructionStatus: m1Status);
                    }

                    // GN13: nếu ảnh thả đã dùng để duyệt M1 bị bác/gắn cờ sau đó → bắt buộc Admin đối soát trước khi xét M2.
                    if (await HasRejectedOrFlaggedM1EvidenceAsync(batch.BatchId, receiptTranche?.PaymentRecordId, ct))
                        return new GateResult("tranche.m1_evidence_rejected",
                            "Bằng chứng ảnh thả đã dùng ở mốc 1 bị từ chối hoặc gắn cờ; cần Admin đối soát trước khi xét mốc 2.",
                            "Admin", Payables: payables, M1InstructionStatus: m1Status);
                }

                DossierPlan? dossier = null;
                if (batch.HasHolding)
                {
                    var checkedEvidence = await CheckMidCycleEvidenceAsync(batch, tranche, t0, now, ct);
                    if (checkedEvidence.Blocked is { } blocked)
                        return blocked with { Payables = payables, M1InstructionStatus = m1Status };
                    dossier = checkedEvidence.Plan;
                }
                else
                {
                    var from = VietnamDate(t0);
                    var until = VietnamDate(now).AddDays(-1);
                    if (until >= from)
                    {
                        var logged = await db.ProductionLogs.Where(l => l.BatchId == batch.BatchId && l.Source == "Manual" && l.LogDate >= from && l.LogDate <= until)
                            .Select(l => l.LogDate).Distinct().CountAsync(ct);
                        var expected = until.DayNumber - from.DayNumber + 1;
                        if (logged < expected)
                            return new GateResult("tranche.missing_logs", $"Thiếu {expected - logged} ngày nhật ký chăm sóc tới mốc (BR-145).", "Operator", Payables: payables, M1InstructionStatus: m1Status);
                    }
                }

                var flagged = await db.Evidences.AsNoTracking()
                    .Where(e => e.BatchId == batch.BatchId && e.ReviewStatus == "Flagged")
                    .OrderBy(e => e.EvidenceRecordId)
                    .Select(e => new { e.EvidenceRecordId, SlotCode = e.Slot == null ? null : e.Slot.SlotCode })
                    .ToListAsync(ct);
                if (flagged.Count > 0)
                    return new GateResult("tranche.evidence_flagged",
                        $"Lô đang có {flagged.Count} bằng chứng bị gắn cờ chờ Kiểm định viên xử lý trước khi giải ngân giữa vụ: "
                        + $"{FirstFew([.. flagged.Select(e => e.SlotCode is null ? $"#{e.EvidenceRecordId}" : $"#{e.EvidenceRecordId} hộp {e.SlotCode}")])}.",
                        "Admin", Payables: payables, M1InstructionStatus: m1Status);

                var visitedAfter = previous?.ReleasedAt ?? t0;
                if (eligibleAt is { } ea && ea > visitedAfter)
                    visitedAfter = ea;

                var midCycleVisits = await db.SiteVisitReports.AsNoTracking()
                    .Where(r => r.BatchId == batch.BatchId
                        && (r.VisitPurpose == "MidCycle" || (r.VisitPurpose == null && r.SiteVisitReceiptId == null)))
                    .Select(r => new { r.ReportNo, r.VisitedAt, r.CreatedAt, r.VisitOutcome, r.CrabsSeen, r.ExpectedOccupiedBoxesCount })
                    .ToListAsync(ct);

                var anomalies = midCycleVisits.Where(r =>
                    r.VisitOutcome == "Anomaly"
                    || r.CrabsSeen == 0
                    || (r.ExpectedOccupiedBoxesCount is { } exp && r.CrabsSeen < exp)).ToList();
                var latestAnomaly = anomalies.OrderByDescending(r => r.VisitedAt).FirstOrDefault();

                var validVisitAt = midCycleVisits
                    .Where(r => (r.VisitOutcome == null || r.VisitOutcome == "Normal")
                        && r.CrabsSeen > 0
                        && (r.ExpectedOccupiedBoxesCount == null || r.CrabsSeen >= r.ExpectedOccupiedBoxesCount.Value)
                        && r.VisitedAt >= visitedAfter
                        && r.CreatedAt >= visitedAfter)
                    .Select(r => (DateTimeOffset?)r.VisitedAt)
                    .Max();
                if (validVisitAt is null)
                {
                    if (latestAnomaly is not null && latestAnomaly.VisitedAt >= visitedAfter)
                    {
                        var anomMsg = latestAnomaly.ExpectedOccupiedBoxesCount is { } exp && latestAnomaly.CrabsSeen > 0
                            ? $"QC ghi nhận {latestAnomaly.CrabsSeen}/{exp} hộp có cua ({latestAnomaly.ReportNo}), cần xác minh {exp - latestAnomaly.CrabsSeen} hộp."
                            : $"Biên bản thăm trại gần nhất ({latestAnomaly.ReportNo}) ghi nhận bất thường (0 con); cần kiểm tra và lập lại biên bản đạt trước khi mở mốc giữa vụ.";
                        return new GateResult("tranche.site_visit_anomaly", anomMsg, "Qc", Payables: payables, M1InstructionStatus: m1Status);
                    }
                    return new GateResult("tranche.site_visit_missing",
                        "Chưa có biên bản thăm trại giữa vụ hợp lệ của Nhân viên kiểm phẩm được phân ngẫu nhiên (BR-233).", "Qc", Payables: payables, M1InstructionStatus: m1Status);
                }
                if (latestAnomaly is not null && latestAnomaly.VisitedAt >= validVisitAt.Value)
                {
                    var anomMsg = latestAnomaly.ExpectedOccupiedBoxesCount is { } exp && latestAnomaly.CrabsSeen > 0
                        ? $"QC ghi nhận {latestAnomaly.CrabsSeen}/{exp} hộp có cua ({latestAnomaly.ReportNo}), cần xác minh {exp - latestAnomaly.CrabsSeen} hộp."
                        : $"Biên bản thăm trại gần nhất ({latestAnomaly.ReportNo}) ghi nhận bất thường; cần kiểm tra và lập lại biên bản đạt trước khi mở mốc giữa vụ.";
                    return new GateResult("tranche.site_visit_anomaly", anomMsg, "Qc", Payables: payables, M1InstructionStatus: m1Status);
                }
                if (dossier is { PreviousVersion: 0 })
                    dossier = dossier with
                    {
                        Snapshot = dossier.Snapshot with
                        {
                            SiteVisits = [.. midCycleVisits.Where(r => r.VisitedAt <= dossier.FirstSubmittedAt).OrderBy(r => r.VisitedAt)
                                .Select(r => new DossierSiteVisit(r.ReportNo, r.VisitedAt, r.VisitOutcome, r.CrabsSeen, r.ExpectedOccupiedBoxesCount))],
                        },
                    };
                return new GateResult(null, null, null, Payables: payables, M1InstructionStatus: m1Status, Dossier: dossier);
            }
            case "Settlement":
                return new GateResult("tranche.settlement_only", "Mốc này giải ngân khi quyết toán (BR-145, BR-207).", null);
            case "Contingency":
                return new GateResult("tranche.contingency_admin_only",
                    "Quỹ dự phòng sự cố bị khoá tại tài khoản Lô; chỉ mở chi khi phát sinh sự cố có bằng chứng và được Admin duyệt riêng (phần chưa dùng hoàn 100% về Nhà đầu tư khi quyết toán).", "Admin");
            default:
                return tranche.PlannedDate is { } planned && planned > DateOnly.FromDateTime(now.ToOffset(Vietnam).DateTime)
                    ? new GateResult("tranche.before_planned_date", $"Chưa tới ngày dự kiến {planned:dd/MM/yyyy}.", null)
                    : new GateResult(null, null, null);
        }
    }

    // ---------- Dùng chung ----------

    /// <summary>Liệt kê vài mục đầu để người dùng biết phải xử lý ở đâu mà câu báo không quá dài.</summary>
    private static string FirstFew(IReadOnlyList<string> items, int max = 10) =>
        string.Join(", ", items.Take(max)) + (items.Count > max ? $" và {items.Count - max} mục khác" : "");

    private static Task<List<Batch>> LoadAsync(IQueryable<Batch> batches, CancellationToken ct) => batches
        .Include(b => b.Operator)
        .Include(b => b.BatchAccount)
        .Include(b => b.DisbursementTranches)
        .Include(b => b.Contributions).ThenInclude(c => c.InvestmentContract)
        .Where(b => b.DisbursementTranches.Any())
        .AsSplitQuery()
        .OrderBy(b => b.BatchCode)
        .ToListAsync(ct);

    private async Task<(Batch Batch, DisbursementTranche Tranche)> LoadTrancheAsync(long trancheId, CancellationToken ct)
    {
        var batch = (await LoadAsync(db.Batches.Where(b => b.DisbursementTranches.Any(t => t.PaymentRecordId == trancheId)), ct)).SingleOrDefault()
                    ?? throw new NotFoundException("tranche.not_found", "Không tìm thấy đợt giải ngân.");
        return (batch, batch.DisbursementTranches.Single(t => t.PaymentRecordId == trancheId));
    }

    private async Task<(string? BlockedReason, ReceiptMilestoneSummary Summary, HashSet<long> StockPhotoEvidenceIds)> EvaluateReceiptGateDetailsAsync(
        Batch batch, DisbursementTranche tranche, DateTimeOffset now, CancellationToken ct)
    {
        var openReceipts = await db.GoodsReceipts.CountAsync(r =>
            r.BatchId == batch.BatchId &&
            (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);

        var funded = batch.FundedQuantity ?? batch.SeedQuantity;

        // A: mã cua đã nghiệm thu chính thức trên các phiếu Completed (bao gồm cua đã chết sau khi nhận).
        var acceptedIds = await db.CrabUnits.AsNoTracking()
            .Where(c => c.BatchId == batch.BatchId
                && c.ReplacesCrabUnitId == null
                && c.InventoryStatus != "PendingVerification"
                && c.InventoryStatus != "Returned"
                && (c.GoodsReceiptId == null || db.GoodsReceipts.Any(r => r.SupplyRecordId == c.GoodsReceiptId && r.Status == "Completed")))
            .Select(c => c.CrabUnitId)
            .Distinct()
            .ToListAsync(ct);

        var stockPhotoSet = new HashSet<long>();
        var approvedExceptionSet = new HashSet<long>();
        var pendingExceptionCount = 0;

        var stockPhotoEvidenceIds = new HashSet<long>();
        if (batch.HasHolding && acceptedIds.Count > 0)
        {
            // B: mã thuộc A có ảnh thả ban đầu (Stock) hợp lệ (không bị gắn cờ/bác bỏ, đúng mục đích Stocking/Restock và đúng lượt ở hộp nếu là ảnh thiết bị).
            var stockRows = await db.BoxAssignments.AsNoTracking()
                .Where(a => a.BatchId == batch.BatchId
                    && acceptedIds.Contains(a.CrabUnitId)
                    && a.Reason == "Stock"
                    && a.LeaveReason != "Returned"
                    && a.EvidenceId != null
                    && db.Evidences.Any(e => e.EvidenceRecordId == a.EvidenceId
                        && e.BatchId == batch.BatchId
                        && (e.ReviewStatus == "Accepted" || e.ReviewStatus == "Watch")
                        && (e.EvidenceKind == null || e.EvidenceKind == "Stocking" || e.EvidenceKind == "Restock")
                        && (e.BoxAssignmentId == null || e.BoxAssignmentId == a.InventoryRecordId)
                        && (e.Source != "FarmApi" || (e.CapturedAt != null && e.CapturedAt >= a.AssignedAt && (a.LeftAt == null || e.CapturedAt < a.LeftAt)))))
                .Select(a => new { a.CrabUnitId, EvidenceId = a.EvidenceId!.Value })
                .ToListAsync(ct);
            stockPhotoSet = stockRows.Select(r => r.CrabUnitId).ToHashSet();
            stockPhotoEvidenceIds = stockRows.Select(r => r.EvidenceId).ToHashSet();

            // C: mã thuộc A \ B có hồ sơ ngoại lệ chết thiếu ảnh thả đã được Admin duyệt (không đếm trùng với B).
            var exRows = await db.IntakeExceptions.AsNoTracking()
                .Where(e => e.BatchId == batch.BatchId && acceptedIds.Contains(e.CrabUnitId))
                .Select(e => new { e.CrabUnitId, e.ReviewStatus })
                .ToListAsync(ct);
            foreach (var ex in exRows)
            {
                if (stockPhotoSet.Contains(ex.CrabUnitId)) continue;
                if (ex.ReviewStatus == "Approved") approvedExceptionSet.Add(ex.CrabUnitId);
                else if (ex.ReviewStatus == "PendingReview") pendingExceptionCount++;
            }
        }

        var missingCount = batch.HasHolding
            ? Math.Max(0, funded - stockPhotoSet.Count - approvedExceptionSet.Count)
            : 0;

        // Tổng hợp công nợ vựa của Lô cho màn Admin trước khi duyệt mốc 1.
        var payables = await db.SupplierPayables.AsNoTracking()
            .Where(p => p.BatchId == batch.BatchId)
            .ToListAsync(ct);
        var byVendor = new List<SupplierPayableTotalByVendor>();
        var totalReductionVnd = 0L;
        if (payables.Count > 0)
        {
            var payableIds = payables.Select(p => p.SupplyRecordId).ToList();
            var supIds = payables.Select(p => p.SupplierPartyId).Distinct().ToList();
            var supNames = await db.Parties.AsNoTracking().Where(p => supIds.Contains(p.PartyId))
                .ToDictionaryAsync(p => p.PartyId, p => p.LegalName, ct);
            var paidRows = await db.SupplierPayments.AsNoTracking()
                .Where(p => payableIds.Contains(p.ParentSupplyRecordId) && p.ReviewStatus == "Verified")
                .Select(p => new { p.ParentSupplyRecordId, p.AmountVnd })
                .ToListAsync(ct);
            var adjRows = await db.PayableAdjustments.AsNoTracking()
                .Where(a => payableIds.Contains(a.ParentSupplyRecordId) && a.ReviewStatus == "Approved")
                .Select(a => new { a.ParentSupplyRecordId, a.AdjustmentKind, a.AmountVnd })
                .ToListAsync(ct);
            totalReductionVnd = (long)adjRows.Where(a => a.AdjustmentKind == "CreditNoteReduction").Sum(a => a.AmountVnd ?? 0m);

            byVendor = payables.GroupBy(p => p.SupplierPartyId).Select(g =>
            {
                var principal = (long)g.Sum(x => x.PrincipalAmountVnd);
                var rem = g.Sum(x =>
                {
                    var pPrin = (long)x.PrincipalAmountVnd;
                    var pVerified = (long)paidRows.Where(r => r.ParentSupplyRecordId == x.SupplyRecordId).Sum(r => r.AmountVnd ?? 0m);
                    var pRev = (long)adjRows.Where(r => r.ParentSupplyRecordId == x.SupplyRecordId && r.AdjustmentKind == "PaymentReversal").Sum(r => r.AmountVnd ?? 0m);
                    var pRed = (long)adjRows.Where(r => r.ParentSupplyRecordId == x.SupplyRecordId && r.AdjustmentKind == "CreditNoteReduction").Sum(r => r.AmountVnd ?? 0m);
                    return Math.Max(0L, Math.Max(0L, pPrin - pRed) - Math.Max(0L, pVerified - pRev));
                });
                return new SupplierPayableTotalByVendor(g.Key, supNames.GetValueOrDefault(g.Key, $"#{g.Key}"), principal, rem);
            }).OrderBy(x => x.SupplierName).ToList();
        }
        var totalPayableVnd = byVendor.Sum(v => v.PrincipalVnd);
        var netPayableVnd = Math.Max(0L, totalPayableVnd - totalReductionVnd);
        var (seedBudgetVnd, isIntakeComplete) = await CrabShare.Api.Features.Sourcing.SupplierPayableService.ComputeBatchSeedBudgetAsync(db, batch, ct);
        var operatorOverageVnd = Math.Max(0L, netPayableVnd - seedBudgetVnd);
        var underBudgetVnd = isIntakeComplete ? Math.Max(0L, seedBudgetVnd - netPayableVnd) : 0L;
        var plannedRemainingAfterSeedVnd = Math.Max(0L, (long)tranche.PlannedAmount - seedBudgetVnd);
        var opsPartVnd = batch.IsSingleSupplierV2()
            ? plannedRemainingAfterSeedVnd
            : Math.Max(0L, (long)tranche.PlannedAmount - totalPayableVnd);

        var summary = new ReceiptMilestoneSummary(
            funded,
            acceptedIds.Count,
            stockPhotoSet.Count,
            approvedExceptionSet.Count,
            pendingExceptionCount,
            missingCount,
            openReceipts,
            totalPayableVnd,
            opsPartVnd,
            byVendor,
            seedBudgetVnd,
            netPayableVnd,
            operatorOverageVnd,
            underBudgetVnd,
            plannedRemainingAfterSeedVnd,
            !isIntakeComplete);

        if (batch.IsSingleSupplierV2() && (batch.FundedQuantity is not > 0))
            return ("Lô chưa chốt số con được cấp vốn hợp lệ để xét giải ngân.", summary, stockPhotoEvidenceIds);

        if (openReceipts > 0)
            return ("Còn phiếu nhận hàng đang kiểm đầu vào hoặc chờ duyệt từ xa.", summary, stockPhotoEvidenceIds);

        if (batch.IsSingleSupplierV2())
        {
            var blockingPo = await db.ProcurementOrders.AsNoTracking()
                .Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled")
                .Select(p => new { p.ShortageIncidentStatus, p.ReplacementDueAt, p.LateDeliveryDueAt })
                .ToListAsync(ct);
            if (blockingPo.Any(p =>
                p.ShortageIncidentStatus is "InfeasibleEscalated" or "Overdue" ||
                (p.ShortageIncidentStatus == "WithinWindow" && p.ReplacementDueAt is { } rd && now > rd) ||
                (p.ShortageIncidentStatus == "AdminLateApproved" && (p.LateDeliveryDueAt is null || now > p.LateDeliveryDueAt))))
                return ("Đơn mua nguồn đang có sự cố thiếu hàng hoặc quá hạn giao bù chưa được xử lý.", summary, stockPhotoEvidenceIds);
        }

        if (batch.IsSingleSupplierV2() && acceptedIds.Count > funded)
            return ($"Số con nghiệm thu ({acceptedIds.Count}) vượt số được cấp vốn ({funded}); cần đối soát trước khi giải ngân.", summary, stockPhotoEvidenceIds);
        if (acceptedIds.Count < funded)
            return ($"Mới nhận {acceptedIds.Count}/{funded} con được cấp vốn (BR-145).", summary, stockPhotoEvidenceIds);

        if (batch.HasHolding)
        {
            if (stockPhotoSet.Count == 0)
                return ("Chưa có lượt thả cua hợp lệ nào kèm ảnh vào hộp nuôi; cần xử lý sự cố thay vì mở mốc bằng hồ sơ chết.", summary, stockPhotoEvidenceIds);

            var aliveInBatch = await db.CrabUnits.CountAsync(c =>
                c.BatchId == batch.BatchId &&
                c.InventoryStatus != "PendingVerification" &&
                c.InventoryStatus != "Dead" &&
                c.InventoryStatus != "Destroyed" &&
                c.InventoryStatus != "Lost" &&
                c.InventoryStatus != "Returned", ct);
            if (aliveInBatch == 0)
                return ("Không còn con cua sống nào đang lưu nuôi; chuyển luồng xử lý sự cố, không mở mốc bằng ngoại lệ.", summary, stockPhotoEvidenceIds);

            if (missingCount > 0)
            {
                var pendingNote = pendingExceptionCount > 0 ? $" (trong đó {pendingExceptionCount} hồ sơ ngoại lệ đang chờ Admin duyệt)" : "";
                return ($"Còn {missingCount} con chưa có ảnh thả cua hoặc ngoại lệ được duyệt{pendingNote} (BR-145).", summary, stockPhotoEvidenceIds);
            }
        }

        return (null, summary, stockPhotoEvidenceIds);
    }

    /// <summary>Mô tả các đợt của các lô đã nạp; <paramref name="onlyTrancheIds"/> null là mọi đợt.</summary>
    private async Task<IReadOnlyList<TrancheResponse>> DescribeAsync(IEnumerable<Batch> batches, IReadOnlyCollection<long>? onlyTrancheIds, CancellationToken ct)
    {
        var list = batches.ToList();
        var trancheIds = list.SelectMany(b => b.DisbursementTranches).Select(t => t.PaymentRecordId).ToList();
        var instructions = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.TrancheId != null && trancheIds.Contains(i.TrancheId.Value))
            .Select(i => new { i.TrancheId, InstructionId = i.PaymentRecordId, i.Status })
            .ToListAsync(ct);
        var dossiers = await db.TrancheDossiers.AsNoTracking().Where(d => trancheIds.Contains(d.PaymentRecordId)).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var rows = new List<TrancheResponse>();
        foreach (var batch in list)
        {
            var authoritativeT0 = batch.HasHolding
                ? await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: batch.IsCreditA1(), ct)
                  ?? (batch.IsCreditA1() ? null : batch.StockedAt)
                : batch.StockedAt;
            var midCycleEligibleAt = HoldingStartPolicy.ComputeMidCycleEligibleAt(authoritativeT0, batch.CycleDays);
            foreach (var t in batch.DisbursementTranches.OrderBy(t => t.TrancheNo))
            {
                if (onlyTrancheIds is not null && !onlyTrancheIds.Contains(t.PaymentRecordId)) continue;
                var gate = await GateDetailsAsync(batch, t, now, ct);
                ReceiptMilestoneSummary? receiptSummary = gate.ReceiptSummary;
                if (t.MilestoneKind == "Receipt" && receiptSummary is null)
                    (_, receiptSummary, _) = await EvaluateReceiptGateDetailsAsync(batch, t, now, ct);
                var instruction = instructions.Where(i => i.TrancheId == t.PaymentRecordId).MaxBy(i => i.InstructionId);
                var explanationExpired = t.Status == "NeedsExplanation" && t.ExplanationDeadline is { } dl && now > dl && t.ExplanationSubmittedAt is null;
                rows.Add(new TrancheResponse(
                    t.PaymentRecordId, batch.BatchCode, batch.Title, batch.Operator.LegalName, t.TrancheNo, (long)t.PlannedAmount, t.PlannedDate,
                    t.UnlockCondition, t.Status, t.RequestedAt, t.ExplanationDeadline, t.ReleasedAt,
                    gate.Reason is null, gate.Reason, instruction?.InstructionId, instruction?.Status, receiptSummary,
                    t.MilestoneKind, t.MilestoneName, authoritativeT0, midCycleEligibleAt,
                    gate.Code, gate.Owner,
                    gate.Payables?.OverdueRemainingVnd, gate.Payables?.OverdueCount,
                    gate.Payables is null ? null : gate.Payables.OverdueWithPendingProofCount > 0,
                    t.ExplanationRequestedAt, t.ExplanationSubmittedAt, t.ExplanationNote, t.ExplanationEvidenceId,
                    explanationExpired ? true : (t.ExplanationDeadline is null ? null : false),
                    gate.M1InstructionStatus,
                    Summarize(dossiers.Where(d => d.PaymentRecordId == t.PaymentRecordId).MaxBy(d => d.VersionNo)),
                    batch.PaysSupplierDirectly(), await DirectSupplierPay.OperatorAmountAsync(db, batch, t, ct)));
            }
        }
        return rows;
    }

    private static MidCycleDossierSummary? Summarize(TrancheDossier? dossier)
    {
        if (dossier is null) return null;
        var snapshot = MidCycleSnapshot.Parse(dossier.SnapshotJson);
        return new(dossier.VersionNo, dossier.FirstSubmittedAt, snapshot.JournalFrom, snapshot.JournalTo, snapshot.Boxes.Count, dossier.Source);
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}
