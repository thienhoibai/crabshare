using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed record ProcurementCaseRequest(
    [Required] string Kind,
    [Required, StringLength(300, MinimumLength = 3)] string Reason,
    int Version,
    long? SupplierId = null,
    [Range(1, 100000000)] int? PricePerKg = null,
    DateOnly? ValidUntil = null,
    long? EvidenceId = null,
    bool AcceptOverrun = false,
    bool Extend = false,
    int? CreditDays = null,
    int? ReplacementWindowHours = null,
    int? MinWeightG = null,
    int? MaxWeightG = null,
    string? IdempotencyKey = null);

public sealed record ProcurementSupplementRequest(
    [Required, RegularExpression("^(Supplement|Withdraw)$")] string Action,
    [Required, StringLength(300, MinimumLength = 3)] string Reason,
    int Version,
    long? EvidenceId = null,
    string? IdempotencyKey = null);

public sealed record ProcurementDecision(
    string Action,
    int Version,
    [Required, StringLength(300, MinimumLength = 3)] string Reason,
    long? EvidenceId = null,
    string? FaultCategory = null,
    int? ExpectedReconciliationVersion = null,
    string? IdempotencyKey = null);

public sealed record OperatorRestrictionReviewRequest(
    [Required, RegularExpression("^(Keep|Lift)$")] string Decision,
    [Required, StringLength(300, MinimumLength = 3)] string Reason);

public sealed record ProcurementTermsHistoryItem(
    int TermsVersionNo,
    long SupplierPartyId,
    string SupplierName,
    long UnitPrice,
    int CreditDays,
    int ReplacementWindowHours,
    int? MinWeightG,
    int? MaxWeightG,
    DateOnly? PriceValidUntil,
    long? AgreementDocId,
    string? Reason,
    DateTimeOffset EffectiveAt,
    bool IsActive);

public sealed record OperatorRestrictionItem(
    long RestrictionId,
    long OperatorId,
    string BatchCode,
    string PoNo,
    string Status,
    string FaultCategory,
    string Reason,
    long? EvidenceId,
    long DecidedBy,
    DateTimeOffset DecidedAt,
    long? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? ReviewNote);

public sealed record ProcurementRefundObligationRow(
    string ObligationKind,
    long SourceRecordId,
    long BeneficiaryUserId,
    long CollectedA,
    long RefundedConfirmedB,
    long InFlightC,
    long RemainingToReceive,
    long CanCreateMore,
    bool HasVerifiedPayoutAccount);

public sealed record ProcurementReconciliationPreview(
    string BatchCode,
    string PoNo,
    int ReconciliationVersion,
    bool CanApproveRefunds,
    long TotalCollectedA,
    long TotalRefundedB,
    long TotalInFlightC,
    long TotalCanCreateMore,
    IReadOnlyList<ProcurementRefundObligationRow> Obligations,
    IReadOnlyList<string> Blockers);

public sealed record ProcurementCaseSummaryDto(
    string BatchCode,
    string PoNo,
    string? ProcurementCaseStatus,
    DateTimeOffset? ProcurementCaseAt,
    DateTimeOffset? ProcurementReviewDueAt,
    DateTimeOffset? ProcurementEscalatedAt,
    long? ProcurementCaseOwnerId,
    string? ProcurementBlockedReason,
    string? ProcurementRequest,
    DateTimeOffset? ScheduleDueAt,
    DateTimeOffset? SchedulingOverdueAt,
    DateTimeOffset? OriginalInitialDeliveryDueAt,
    DateTimeOffset? InitialDeliveryDueAt,
    DateTimeOffset? ExtensionLimitAt,
    DateTimeOffset? FirstDeliveryEvidenceAt,
    int CaseVersion,
    DateTimeOffset? SupplierChangedAt,
    DateTimeOffset? ExtensionApprovedAt,
    bool FarmRestricted,
    string WaitingFor,
    IReadOnlyList<string> AllowedActions,
    IReadOnlyList<string> BlockedReasons);

public sealed record ProcurementCaseDetailDto(
    ProcurementCaseSummaryDto Summary,
    ProcurementEvaluation Evaluation,
    IReadOnlyList<ProcurementTermsHistoryItem> TermsHistory,
    IReadOnlyList<OperatorRestrictionItem> Restrictions,
    ProcurementReconciliationPreview? ReconciliationPreview);

public sealed partial class SourcingService
{
    private static string HashPayload(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private async Task<(bool Hit, string? ResponseJson)> CheckIdempotencyAsync(
        string scope, string targetKey, string? idemKey, string payloadHash, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idemKey)) return (false, null);
        var key = idemKey.Trim();
        var existing = await db.ProcurementIdempotencies.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Scope == scope && x.TargetKey == targetKey && x.IdempotencyKey == key, ct);
        if (existing is null) return (false, null);
        if (!string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
            throw new ConflictException("sourcing.idempotency_conflict",
                "Khoá chống trùng (Idempotency-Key) đã được dùng cho một nội dung yêu cầu khác.");
        return (true, existing.ResponseJson);
    }

    private async Task SaveIdempotencyAsync(
        string scope, string targetKey, string? idemKey, string payloadHash, object response, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idemKey)) return;
        db.ProcurementIdempotencies.Add(new ProcurementIdempotency
        {
            Scope = scope,
            TargetKey = targetKey,
            IdempotencyKey = idemKey.Trim(),
            PayloadHash = payloadHash,
            ResponseJson = JsonSerializer.Serialize(response),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task<(ProcurementOrder Po, Batch Batch)> LoadCaseLockedAsync(string number, CancellationToken ct)
    {
        var po = await db.ProcurementOrders
                     .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {number}")
                     .SingleOrDefaultAsync(ct)
                 ?? throw new NotFoundException("sourcing.case_not_found", "Đơn mua chưa áp dụng chính sách này.");
        if (po.InitialDeliveryDueAt is null)
            throw new NotFoundException("sourcing.case_not_found", "Đơn mua chưa áp dụng chính sách này.");
        var batch = await db.Batches
            .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {po.BatchId}")
            .SingleAsync(ct);
        return (po, batch);
    }

    private async Task<(ProcurementOrder Po, Batch Batch)> LoadCaseAsync(string number, CancellationToken ct)
    {
        var po = await db.ProcurementOrders.SingleOrDefaultAsync(p => p.PoNo == number && p.InitialDeliveryDueAt != null, ct)
            ?? throw new NotFoundException("sourcing.case_not_found", "Đơn mua chưa áp dụng chính sách này.");
        return (po, await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct));
    }

    private async Task<ProcurementEvaluation> EvaluatePoAsync(Batch batch, ProcurementOrder po, DateTimeOffset now, CancellationToken ct)
    {
        var hasOpenReceipt = await db.GoodsReceipts.AsNoTracking().AnyAsync(r =>
            r.BatchId == batch.BatchId && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
        var hasActiveRestriction = await db.OperatorCreationRestrictions.AsNoTracking()
            .AnyAsync(r => r.OperatorId == batch.OperatorId && r.Status == "Active", ct);
        return EvaluatePo(batch, po, now, hasOpenReceipt, hasActiveRestriction);
    }

    private static ProcurementEvaluation EvaluatePo(Batch batch, ProcurementOrder po, DateTimeOffset now, bool hasOpenReceipt, bool hasActiveRestriction)
    {
        var hasPendingArrival = po.ScheduleIncidentNote?.StartsWith("[GoodsArrivedQcAbsent", StringComparison.Ordinal) == true;
        return InitialProcurement.Evaluate(batch, po, now, hasOpenReceipt, hasPendingArrival, hasActiveRestriction);
    }

    private async Task<IReadOnlyList<ProcurementTermsHistoryItem>> LoadTermsHistoryAsync(long poId, CancellationToken ct)
    {
        return await (from h in db.ProcurementTermsHistories.AsNoTracking()
                      join p in db.Parties.AsNoTracking() on h.SupplierPartyId equals p.PartyId
                      where h.PoId == poId
                      orderby h.TermsVersionNo
                      select new ProcurementTermsHistoryItem(
                          h.TermsVersionNo, h.SupplierPartyId, p.LegalName, (long)h.UnitPrice,
                          h.CreditDays, h.ReplacementWindowHours, h.MinWeightG, h.MaxWeightG,
                          h.PriceValidUntil, h.AgreementDocId, h.Reason, h.EffectiveAt, h.IsActive))
            .ToListAsync(ct);
    }

    private async Task<IReadOnlyList<OperatorRestrictionItem>> LoadRestrictionsAsync(long? operatorId, long? poId, CancellationToken ct)
    {
        return await (from r in db.OperatorCreationRestrictions.AsNoTracking()
                      join b in db.Batches.AsNoTracking() on r.BatchId equals b.BatchId
                      join p in db.ProcurementOrders.AsNoTracking() on r.PoId equals p.SupplyRecordId
                      where (operatorId == null || r.OperatorId == operatorId) && (poId == null || r.PoId == poId)
                      orderby r.DecidedAt descending, r.RestrictionId descending
                      select new OperatorRestrictionItem(
                          r.RestrictionId, r.OperatorId, b.BatchCode, p.PoNo, r.Status, r.FaultCategory,
                          r.Reason, r.EvidenceId, r.DecidedBy, r.DecidedAt, r.ReviewedBy, r.ReviewedAt, r.ReviewNote))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<OperatorRestrictionItem>> MyRestrictionsAsync(CancellationToken ct)
    {
        var opId = me.OperatorId ?? throw new ForbiddenException("operator.required", "Bạn chưa thuộc hộ nuôi nào.");
        return await LoadRestrictionsAsync(opId, null, ct);
    }

    public Task<IReadOnlyList<OperatorRestrictionItem>> AdminRestrictionsAsync(long? operatorId, CancellationToken ct)
        => LoadRestrictionsAsync(operatorId, null, ct);

    public Task<OperatorRestrictionItem> ReviewOperatorRestrictionAsync(
        long restrictionId, OperatorRestrictionReviewRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var row = await db.OperatorCreationRestrictions
                          .FromSqlInterpolated($"SELECT * FROM dbo.operator_creation_restriction WITH (UPDLOCK, HOLDLOCK) WHERE restriction_id = {restrictionId}")
                          .SingleOrDefaultAsync(ct)
                      ?? throw new NotFoundException("sourcing.restriction_not_found", "Không tìm thấy hồ sơ hạn chế tạo lô.");
            var now = clock.GetUtcNow();
            var before = new { row.Status, row.ReviewNote };
            row.ReviewedBy = me.UserId;
            row.ReviewedAt = now;
            row.ReviewNote = req.Reason.Trim();
            if (req.Decision == "Lift" && row.Status == "Active")
                row.Status = "Lifted";
            await db.SaveChangesAsync(ct);

            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == row.PoId, ct);
            po.FarmRestricted = await db.OperatorCreationRestrictions.AnyAsync(r => r.PoId == po.SupplyRecordId && r.Status == "Active", ct);
            po.CaseVersion++;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("operator_creation_restriction", row.RestrictionId, "review_restriction",
                before, new { row.Status, row.ReviewNote, po.FarmRestricted }, now, ct);
            var list = await LoadRestrictionsAsync(row.OperatorId, row.PoId, ct);
            return list.Single(x => x.RestrictionId == row.RestrictionId);
        }, ct, IsolationLevel.Serializable);

    public async Task<IReadOnlyList<ProcurementCaseSummaryDto>> ProcurementCasesAsync(
        string? batchCode, string? status = null, bool overdueOnly = false, long? ownerId = null, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var rows = await (from p in db.ProcurementOrders.AsNoTracking()
                          join b in db.Batches.AsNoTracking() on p.BatchId equals b.BatchId
                          where (p.ProcurementCaseStatus != null || p.ProcurementRequest != null || p.InitialDeliveryDueAt != null)
                                && (batchCode == null || b.BatchCode == batchCode)
                                && (status == null || p.ProcurementCaseStatus == status)
                                && (ownerId == null || p.ProcurementCaseOwnerId == ownerId)
                          orderby p.ProcurementCaseAt, p.InitialDeliveryDueAt, p.SupplyRecordId
                          select new { Po = p, Batch = b }).ToListAsync(ct);

        var batchIds = rows.Select(r => r.Batch.BatchId).Distinct().ToList();
        var operatorIds = rows.Select(r => r.Batch.OperatorId).Distinct().ToList();
        var openReceipts = (await db.GoodsReceipts.AsNoTracking()
            .Where(r => batchIds.Contains(r.BatchId) && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"))
            .Select(r => r.BatchId).Distinct().ToListAsync(ct)).ToHashSet();
        var restricted = (await db.OperatorCreationRestrictions.AsNoTracking()
            .Where(r => operatorIds.Contains(r.OperatorId) && r.Status == "Active").Select(r => r.OperatorId).Distinct().ToListAsync(ct)).ToHashSet();

        var result = new List<ProcurementCaseSummaryDto>(rows.Count);
        foreach (var r in rows)
        {
            var eval = EvaluatePo(r.Batch, r.Po, now, openReceipts.Contains(r.Batch.BatchId), restricted.Contains(r.Batch.OperatorId));
            if (overdueOnly && !eval.ScheduleOverdue && !eval.DeliveryOverdue && r.Po.ProcurementCaseStatus is not ("DeliveryOverdue" or "Reconciliation" or "ManualReview" or "SchedulingOverdue"))
                continue;
            result.Add(ToCaseSummary(r.Batch.BatchCode, r.Po, eval));
        }
        return result;
    }

    public async Task<ProcurementCaseDetailDto> ProcurementCaseDetailAsync(string poNo, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var (po, batch) = await LoadCaseAsync(poNo, ct);
        var eval = await EvaluatePoAsync(batch, po, now, ct);
        var history = await LoadTermsHistoryAsync(po.SupplyRecordId, ct);
        var restrictions = await LoadRestrictionsAsync(null, po.SupplyRecordId, ct);
        var recon = po.ProcurementCaseStatus is "Reconciliation" or "ManualReview" or "Closed" || eval.DeliveryOverdue
            ? await BuildReconciliationPreviewAsync(po, batch, ct)
            : null;
        return new ProcurementCaseDetailDto(ToCaseSummary(batch.BatchCode, po, eval), eval, history, restrictions, recon);
    }

    public async Task<ProcurementReconciliationPreview> ReconciliationPreviewAsync(string poNo, CancellationToken ct)
    {
        var (po, batch) = await LoadCaseAsync(poNo, ct);
        return await BuildReconciliationPreviewAsync(po, batch, ct);
    }

    private static ProcurementCaseSummaryDto ToCaseSummary(string batchCode, ProcurementOrder po, ProcurementEvaluation eval) => new(
        batchCode, po.PoNo, po.ProcurementCaseStatus, po.ProcurementCaseAt,
        eval.ReviewDueAt, po.ProcurementEscalatedAt, po.ProcurementCaseOwnerId,
        po.ProcurementBlockedReason, po.ProcurementRequest,
        po.ScheduleDueAt, po.SchedulingOverdueAt,
        eval.OriginalInitialDeliveryDueAt, po.InitialDeliveryDueAt, po.ExtensionLimitAt,
        po.FirstDeliveryEvidenceAt, po.CaseVersion, po.SupplierChangedAt,
        po.ExtensionApprovedAt, po.FarmRestricted, eval.WaitingFor,
        eval.AllowedActions, eval.BlockedReasons);

    private async Task<ProcurementReconciliationPreview> BuildReconciliationPreviewAsync(
        ProcurementOrder po, Batch batch, CancellationToken ct)
    {
        var id = batch.BatchId;
        var blockers = new List<string>();
        if (InitialProcurement.HasRealDelivery(po) || await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.BatchId == id, ct))
            blockers.Add("Có dấu hiệu giao hàng hoặc phiếu nhận cua trên lô.");
        if (po.ScheduleIncidentNote?.StartsWith("[GoodsArrivedQcAbsent", StringComparison.Ordinal) == true)
            blockers.Add("Đang có báo cáo hàng tới khi QC vắng cần xác minh.");
        if (await db.CrabUnits.AsNoTracking().AnyAsync(c => c.BatchId == id, ct))
            blockers.Add("Đã có bản ghi cua nhập trong tồn kho.");
        if (await db.SupplierPayables.AsNoTracking().AnyAsync(p => p.BatchId == id, ct))
            blockers.Add("Đã phát sinh công nợ nhà cung cấp.");
        if (await db.CostActuals.AsNoTracking().AnyAsync(c => c.BatchId == id, ct))
            blockers.Add("Đã phát sinh chi phí thực tế trên lô.");
        if (await db.CollectiveDecisions.AsNoTracking().AnyAsync(d => d.BatchId == id && (d.Status == "Open" || d.Status == "Passed"), ct))
            blockers.Add("Đang có biểu quyết thanh lý sớm đang mở hoặc đã thông qua.");
        if (await db.Settlements.AsNoTracking().AnyAsync(s => s.BatchId == id, ct))
            blockers.Add("Đã có bảng quyết toán cho lô.");
        if (await db.CustomerClaims.AsNoTracking().AnyAsync(c => db.SalesOrders.Any(o => o.BatchId == id && o.OrderId == c.OrderId), ct))
            blockers.Add("Đang có khiếu nại khách hàng.");
        if (await db.DisbursementTranches.AsNoTracking().AnyAsync(t => t.BatchId == id && t.Status == "Released", ct))
            blockers.Add("Đã giải ngân mốc vốn sản xuất.");

        var account = await db.BatchAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.BatchId == id, ct);
        var obligations = new List<ProcurementRefundObligationRow>();
        if (account is null)
        {
            blockers.Add("Không tìm thấy tài khoản chuyên dùng của lô.");
            return new ProcurementReconciliationPreview(batch.BatchCode, po.PoNo, po.ReconciliationVersion, false, 0, 0, 0, 0, obligations, blockers);
        }
        if (account.Status != "Open")
            blockers.Add($"Tài khoản lô đang ở trạng thái {account.Status}.");

        var requests = await db.PaymentRequests.AsNoTracking().Where(r => r.BatchAccountId == account.BatchRecordId).ToListAsync(ct);
        var moves = await db.ProviderTransactions.AsNoTracking().Where(t => t.BatchAccountId == account.BatchRecordId).ToListAsync(ct);
        var instructions = await db.PaymentInstructions.AsNoTracking().Where(i => i.BatchAccountId == account.BatchRecordId).ToListAsync(ct);

        if (moves.Any(m => m.MatchStatus != "Matched"))
            blockers.Add("Còn giao dịch ngân hàng chưa đối soát (MatchStatus != Matched).");
        if (instructions.Any(i => i.InstructionType != "Refund" && i.Status is not ("Cancelled" or "Stopped")))
            blockers.Add("Có lệnh chi không phải hoàn tiền đang mở hoặc đã thực hiện.");
        if (instructions.Any(i => i.InstructionType == "Refund" && i.Status == "Failed"))
            blockers.Add("Có lệnh hoàn tiền thất bại cần kiểm tra retry.");

        var paid = requests.Where(r => r.Status == "Paid").ToList();
        if (paid.Count == 0)
            blockers.Add("Không tìm thấy khoản thu hợp lệ (Paid) để đối soát hoàn.");
        if (paid.Any(r => !(r.Purpose == "Contribution" && r.ContributionId != null && r.OrderId == null ||
                            (r.Purpose is "PreOrderDeposit" or "OfftakeDeposit") && r.OrderId != null && r.ContributionId == null) ||
                          r.Amount != moves.Where(m => m.Direction == "In" && m.PaymentRequestId == r.PaymentRecordId).Sum(m => m.Amount)))
            blockers.Add("Số tiền yêu cầu thanh toán đã Paid không khớp giao dịch ngân hàng chiều vào.");
        if (moves.Where(m => m.Direction == "In").Sum(m => m.Amount) != paid.Sum(r => r.Amount))
            blockers.Add("Tổng tiền vào sổ ngân hàng không khớp tổng yêu cầu đã Paid.");
        if (moves.Where(m => m.Direction == "Out").Sum(m => m.Amount) !=
            instructions.Where(i => i.InstructionType == "Refund" && i.Status == "Succeeded").Sum(i => i.Amount))
            blockers.Add("Tổng tiền ra sổ ngân hàng không khớp tổng lệnh hoàn Succeeded.");

        var contributions = await db.Contributions.AsNoTracking().Where(c => c.BatchId == id).ToListAsync(ct);
        var orders = await db.SalesOrders.AsNoTracking().Where(o => o.BatchId == id).ToListAsync(ct);
        if (orders.Any(o => o.OrderType != "PreOrder" || o.SaleReason == Features.Delivery.Wholesale.SaleReason))
            blockers.Add("Có đơn bán hàng ngoài PreOrder cần đối soát riêng.");
        if (await db.OfftakeCommitments.AsNoTracking().AnyAsync(o => o.BatchId == id && o.DepositStatus == "Paid", ct))
            blockers.Add("Có cam kết bao tiêu đã nộp cọc cần đối soát riêng.");

        var refundInsts = instructions.Where(i => i.InstructionType == "Refund").ToList();
        if (refundInsts.Any(i => !paid.Any(r => r.OrderId == i.OrderId && r.ContributionId == i.ContributionId)))
            blockers.Add("Có lệnh hoàn cũ không khớp với bất kỳ nguồn tiền Paid nào.");

        foreach (var group in paid.GroupBy(r => (r.ContributionId, r.OrderId, r.Purpose)))
        {
            var (contributionId, orderId, purpose) = group.Key;
            var owner = contributionId != null
                ? contributions.SingleOrDefault(c => c.ContributionId == contributionId)?.InvestorId
                : orders.SingleOrDefault(o => o.OrderId == orderId)?.CustomerId;
            if (owner is null)
            {
                blockers.Add($"Thiếu chủ thể thụ hưởng cho nguồn {purpose} #{contributionId ?? orderId}.");
                continue;
            }
            var matchingInsts = refundInsts.Where(i => i.ContributionId == contributionId && i.OrderId == orderId).ToList();
            var a = (long)group.Sum(r => r.Amount);
            var b = (long)matchingInsts.Where(i => i.Status == "Succeeded").Sum(i => i.Amount);
            var c = (long)matchingInsts.Where(i => i.Status is "Created" or "Sent" or "Processing").Sum(i => i.Amount);
            var remaining = a - b;
            var canCreate = a - b - c;
            if (remaining < 0 || canCreate < 0)
                blockers.Add($"Nguồn {purpose} #{contributionId ?? orderId} có số tiền hoàn vượt số thực thu (A={a:N0}, B={b:N0}, C={c:N0}).");

            var hasPayout = await db.PayoutAccounts.AsNoTracking()
                .AnyAsync(p => p.OwnerUserId == owner && p.Status == "Active" && p.NameMatchStatus == "Matched", ct);
            if (canCreate > 0 && !hasPayout)
                blockers.Add($"Người thụ hưởng #{owner} chưa có tài khoản nhận tiền Active/Matched.");

            obligations.Add(new ProcurementRefundObligationRow(
                purpose == "Contribution" ? "Contribution" : purpose,
                (contributionId ?? orderId)!.Value,
                owner.Value,
                a, b, c, remaining, canCreate, hasPayout));
        }

        return new ProcurementReconciliationPreview(
            batch.BatchCode, po.PoNo, po.ReconciliationVersion,
            blockers.Count == 0,
            obligations.Sum(o => o.CollectedA),
            obligations.Sum(o => o.RefundedConfirmedB),
            obligations.Sum(o => o.InFlightC),
            obligations.Sum(o => o.CanCreateMore),
            obligations,
            blockers);
    }

    public async Task<int> CloseProcurementAsync(
        string poNo, ProcurementDecision decision,
        Features.Payments.RefundService refunds, Features.Delivery.AllocationService allocations,
        CancellationToken ct, string? headerIdemKey = null)
    {
        var idemKey = string.IsNullOrWhiteSpace(headerIdemKey) ? decision.IdempotencyKey : headerIdemKey;
        var hash = HashPayload(new { op = "reconcile", poNo, decision.Action, decision.Version, decision.Reason, decision.ExpectedReconciliationVersion });
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (hit, cached) = await CheckIdempotencyAsync("reconcile", poNo, idemKey, hash, ct);
            if (hit && cached is not null) return JsonSerializer.Deserialize<int>(cached);

            var (po, batch) = await LoadCaseLockedAsync(poNo, ct);
            if (po.ProcurementCaseStatus == "Closed" && batch.Status == "Cancelled") return po.CaseVersion;
            CheckCaseVersion(po, decision.Version);
            if (po.ProcurementCaseStatus is not ("Reconciliation" or "ManualReview") || batch.Status != "Sourcing")
                throw CaseError("Cần chuyển hồ sơ sang đối soát trước khi duyệt hoàn tiền.");
            if (decision.ExpectedReconciliationVersion is { } expVer && expVer != po.ReconciliationVersion)
                throw new ConflictException("sourcing.reconciliation_version_conflict",
                    "Bảng đối soát đã thay đổi phiên bản; vui lòng tải lại trước khi duyệt.");

            var preview = await BuildReconciliationPreviewAsync(po, batch, ct);
            if (!preview.CanApproveRefunds)
                throw new BusinessRuleException("sourcing.reconciliation_required",
                    string.Join(" ", preview.Blockers));

            var now = clock.GetUtcNow();
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId, ct);
            var nextReconVer = po.ReconciliationVersion + 1;
            po.ReconciliationVersion = nextReconVer;
            po.ReconciliationSnapshot = JsonSerializer.Serialize(preview);

            foreach (var obl in preview.Obligations.Where(o => o.CanCreateMore > 0))
            {
                var payout = await db.PayoutAccounts.Where(p => p.OwnerUserId == obl.BeneficiaryUserId && p.Status == "Active" && p.NameMatchStatus == "Matched")
                    .OrderByDescending(p => p.UserRecordId).FirstAsync(ct);
                long? contributionId = obl.ObligationKind == "Contribution" ? obl.SourceRecordId : null;
                long? orderId = obl.ObligationKind != "Contribution" ? obl.SourceRecordId : null;
                var instruction = await refunds.CreateRefundAsync(
                    account.BatchRecordId, obl.CanCreateMore, contributionId, orderId,
                    $"Hoàn tiền lô {batch.BatchCode} dừng mua nguồn sau chốt vốn", now, ct);
                instruction.PayoutAccountId = payout.UserRecordId;
                await db.SaveChangesAsync(ct);

                db.ProcurementRefundObligations.Add(new ProcurementRefundObligation
                {
                    BatchId = batch.BatchId,
                    ObligationKind = obl.ObligationKind,
                    SourceRecordId = obl.SourceRecordId,
                    InstructionId = instruction.PaymentRecordId,
                    Amount = obl.CanCreateMore,
                    ReconciliationVersion = nextReconVer,
                    CreatedAt = now,
                });
            }

            var contributions = await db.Contributions.Where(c => c.BatchId == batch.BatchId).ToListAsync(ct);
            await Features.Contracts.ContractVoiding.VoidUnsignedAsync(
                db, audit, contributions.Select(c => c.ContributionId).ToArray(), decision.Reason, now, ct);

            var pendingReqs = await db.PaymentRequests
                .Where(r => r.BatchAccountId == account.BatchRecordId && r.Status == "Pending").ToListAsync(ct);
            foreach (var r in pendingReqs) { r.Status = "Cancelled"; r.UpdatedAt = now; }

            var orders = await db.SalesOrders.Where(o => o.BatchId == batch.BatchId).ToListAsync(ct);
            foreach (var order in orders)
            {
                await allocations.ReleaseOrderAsync(order.OrderId, decision.Reason, ct);
                if (order.Status == "Refunded") continue;
                order.Status = "Cancelled";
                order.CancelledAt = now;
                order.CancelReason = decision.Reason;
            }
            foreach (var tranche in await db.DisbursementTranches.Where(t => t.BatchId == batch.BatchId).ToListAsync(ct))
            {
                if (tranche.Status == "Released") throw CaseError("Mốc đã giải ngân, cần đối soát riêng.");
                tranche.Status = "Stopped";
                tranche.UpdatedAt = now;
            }
            await ReleasePoSchedulesAsync(po, "NotRequired", decision.Reason, now, ct);
            po.Status = "Cancelled";
            po.ProcurementCaseStatus = "Closed";
            po.ProcurementBlockedReason = null;
            po.CaseVersion++;
            batch.Status = "Cancelled";
            batch.CancelReason = "ProcurementFailedAfterFunding: " + decision.Reason;
            batch.CancelledAt = batch.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("batch", batch.BatchId, "approve_procurement_refunds", null,
                new { po.PoNo, decision.Reason, po.CaseVersion, nextReconVer, preview.TotalCanCreateMore }, now, ct);
            await SaveIdempotencyAsync("reconcile", poNo, idemKey, hash, po.CaseVersion, now, ct);
            return po.CaseVersion;
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<long> UploadReplacementAgreementAsync(string poNo, long supplierId, IFormFile file, CancellationToken ct)
    {
        var (po, batch) = await LoadCaseAsync(poNo, ct);
        await access.RequireOperatorAsync(batch, ct);
        if (batch.Status != "Sourcing" || po.SupplierChangedAt != null || po.SupplierPartyId == supplierId ||
            !await parties.HasActiveRoleAsync(supplierId, PartnerRoleTypes.Supplier, ct))
            throw CaseError("Vựa hoặc lô không đủ điều kiện thay thế.");
        var (bytes, type, extension, digest) = await SupplierPayableService.ReadDocumentFileAsync(images, file, ct);
        await using var content = new MemoryStream(bytes, writable: false);
        var stored = await files.SaveAsync(content, $"agreement{extension}", type, "supplier-documents/replacements", ct);
        try
        {
            var doc = new SupplierDocument
            {
                BatchId = batch.BatchId, SupplierPartyId = supplierId, ParentSupplyRecordId = po.SupplyRecordId,
                DocKind = "SupplierAgreement", FileUri = stored.Uri, ContentType = type, Sha256 = digest,
                FileSizeBytes = bytes.Length, CreatedAt = clock.GetUtcNow(), UploadedBy = me.UserId
            };
            db.SupplierDocuments.Add(doc);
            await db.SaveChangesAsync(ct);
            return doc.SupplyRecordId;
        }
        catch
        {
            await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }

    public Task<int> RequestProcurementCaseAsync(string poNo, ProcurementCaseRequest req, CancellationToken ct, string? headerIdemKey = null)
    {
        var idemKey = string.IsNullOrWhiteSpace(headerIdemKey) ? req.IdempotencyKey : headerIdemKey;
        var hash = HashPayload(new { op = "case", poNo, req.Kind, req.Reason, req.Version, req.SupplierId, req.PricePerKg, req.ValidUntil, req.EvidenceId, req.AcceptOverrun, req.Extend, req.CreditDays, req.ReplacementWindowHours, req.MinWeightG, req.MaxWeightG });
        return db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (hit, cached) = await CheckIdempotencyAsync("case", poNo, idemKey, hash, ct);
            if (hit && cached is not null) return JsonSerializer.Deserialize<int>(cached);

            var (po, batch) = await LoadCaseLockedAsync(poNo, ct);
            await access.RequireOperatorAsync(batch, ct);
            var now = clock.GetUtcNow();
            CheckCaseVersion(po, req.Version);
            if (batch.Status != "Sourcing" || po.ProcurementCaseStatus is "Reconciliation" or "ManualReview" or "Closed")
                throw CaseError("Lô đã dừng mua nguồn hoặc đang đối soát.");
            if (req.Kind is not ("Extend" or "ReplaceSupplier" or "UnableToSource" or "ScheduleSupport"))
                throw CaseError("Loại đề nghị không hợp lệ.");
            if (po.ProcurementRequest != null)
                throw CaseError("Đang có đề nghị chờ Admin xử lý; hãy bổ sung hoặc rút đề nghị hiện tại.");
            if (req.Kind == "Extend" || req.Extend)
            {
                if (po.ExtensionApprovedAt != null)
                    throw new BusinessRuleException("sourcing.extension_already_used", "Lô đã sử dụng hết lượt gia hạn một lần.");
                if (now >= po.ExtensionLimitAt)
                    throw new BusinessRuleException("sourcing.initial_delivery_deadline_passed", "Đã vượt hạn tối đa D10; không thể gia hạn thêm.");
            }
            if (req.Kind == "ReplaceSupplier")
                await ValidateReplacementAsync(po, batch, req, ct);

            po.ProcurementRequest = JsonSerializer.Serialize(req with { IdempotencyKey = null });
            if (po.ProcurementCaseStatus is null or "SchedulingOverdue" or "MissedDelivery")
                po.ProcurementCaseStatus = "Requested";
            po.ProcurementCaseAt ??= now;
            po.ProcurementReviewDueAt ??= po.ProcurementCaseAt.Value.AddHours(batch.ProcAdminReviewHours ?? 24);
            po.CaseVersion++;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "request_procurement_review", null, req, now, ct);
            await SaveIdempotencyAsync("case", poNo, idemKey, hash, po.CaseVersion, now, ct);
            return po.CaseVersion;
        }, ct, IsolationLevel.Serializable);
    }

    public Task<int> SupplementProcurementCaseAsync(string poNo, ProcurementSupplementRequest req, CancellationToken ct, string? headerIdemKey = null)
    {
        var idemKey = string.IsNullOrWhiteSpace(headerIdemKey) ? req.IdempotencyKey : headerIdemKey;
        var hash = HashPayload(new { op = "supplement", poNo, req.Action, req.Reason, req.Version, req.EvidenceId });
        return db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (hit, cached) = await CheckIdempotencyAsync("supplement", poNo, idemKey, hash, ct);
            if (hit && cached is not null) return JsonSerializer.Deserialize<int>(cached);

            var (po, batch) = await LoadCaseLockedAsync(poNo, ct);
            await access.RequireOperatorAsync(batch, ct);
            CheckCaseVersion(po, req.Version);
            if (po.ProcurementRequest == null)
                throw CaseError("Không có đề nghị đang chờ xử lý của trại.");
            var now = clock.GetUtcNow();
            if (req.Action == "Withdraw")
            {
                po.ProcurementRequest = null;
                if (po.ProcurementCaseStatus == "Requested")
                    po.ProcurementCaseStatus = po.InitialDeliveryDueAt is { } d && now > d ? "DeliveryOverdue" : null;
            }
            else
            {
                var current = JsonSerializer.Deserialize<ProcurementCaseRequest>(po.ProcurementRequest)!;
                po.ProcurementRequest = JsonSerializer.Serialize(current with
                {
                    Reason = $"{current.Reason} | Bổ sung: {req.Reason.Trim()}"[..Math.Min(500, current.Reason.Length + 12 + req.Reason.Trim().Length)],
                    EvidenceId = req.EvidenceId ?? current.EvidenceId,
                });
            }
            po.CaseVersion++;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, req.Action == "Withdraw" ? "withdraw_procurement_case" : "supplement_procurement_case",
                null, new { req.Action, req.Reason, req.EvidenceId, po.CaseVersion }, now, ct);
            await SaveIdempotencyAsync("supplement", poNo, idemKey, hash, po.CaseVersion, now, ct);
            return po.CaseVersion;
        }, ct, IsolationLevel.Serializable);
    }

    public Task<int> DecideProcurementAsync(string poNo, ProcurementDecision decision, CancellationToken ct, string? headerIdemKey = null)
    {
        var idemKey = string.IsNullOrWhiteSpace(headerIdemKey) ? decision.IdempotencyKey : headerIdemKey;
        var hash = HashPayload(new { op = "decision", poNo, decision.Action, decision.Version, decision.Reason, decision.EvidenceId, decision.FaultCategory });
        return db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (hit, cached) = await CheckIdempotencyAsync("decision", poNo, idemKey, hash, ct);
            if (hit && cached is not null) return JsonSerializer.Deserialize<int>(cached);

            var (po, batch) = await LoadCaseLockedAsync(poNo, ct);
            CheckCaseVersion(po, decision.Version);
            var now = clock.GetUtcNow();
            var before = new
            {
                po.SupplierPartyId, po.UnitPrice, po.InitialDeliveryDueAt, po.ScheduleVersion,
                po.ProcurementRequest, po.ProcurementCaseStatus, batch.SupplierAgreementDocId,
                batch.SupplierPriceValidUntil, po.FarmRestricted
            };
            var request = po.ProcurementRequest == null ? null : JsonSerializer.Deserialize<ProcurementCaseRequest>(po.ProcurementRequest);

            if (decision.Action == "ConfirmFarmFault")
            {
                if (po.ProcurementCaseStatus is not ("Reconciliation" or "ManualReview" or "Closed"))
                    throw CaseError("Chỉ ghi nhận vi phạm sau khi hồ sơ đã chuyển đối soát hoặc chấm dứt.");
                if (!await HasEvidenceAsync(batch.BatchId, decision.EvidenceId, ct))
                    throw CaseError("Cần bằng chứng xác minh thuộc lô để kết luận lỗi của trại.");
                if (!await db.OperatorCreationRestrictions.AnyAsync(r => r.PoId == po.SupplyRecordId && r.Status == "Active", ct))
                {
                    db.OperatorCreationRestrictions.Add(new OperatorCreationRestriction
                    {
                        OperatorId = batch.OperatorId, BatchId = batch.BatchId, PoId = po.SupplyRecordId,
                        Status = "Active", FaultCategory = "FarmFault", Reason = decision.Reason.Trim(),
                        EvidenceId = decision.EvidenceId, DecidedBy = me.UserId, DecidedAt = now,
                    });
                }
                po.FarmRestricted = true;
            }
            else if (decision.Action == "RecordObjectiveCause")
            {
                var cat = decision.FaultCategory is "SupplierFault" or "QcUnavailable" or "SystemOrForceMajeure"
                    ? decision.FaultCategory : "SystemOrForceMajeure";
                db.OperatorCreationRestrictions.Add(new OperatorCreationRestriction
                {
                    OperatorId = batch.OperatorId, BatchId = batch.BatchId, PoId = po.SupplyRecordId,
                    Status = "Exempt", FaultCategory = cat, Reason = decision.Reason.Trim(),
                    EvidenceId = decision.EvidenceId, DecidedBy = me.UserId, DecidedAt = now,
                });
            }
            else if (decision.Action == "LiftRestriction")
            {
                var actives = await db.OperatorCreationRestrictions
                    .Where(r => r.PoId == po.SupplyRecordId && r.Status == "Active").ToListAsync(ct);
                foreach (var a in actives)
                {
                    a.Status = "Lifted";
                    a.ReviewedBy = me.UserId;
                    a.ReviewedAt = now;
                    a.ReviewNote = decision.Reason.Trim();
                }
                po.FarmRestricted = false;
            }
            else if (decision.Action == "VerifyArrival")
            {
                if (po.ScheduleIncidentNote?.StartsWith("[GoodsArrivedQcAbsent", StringComparison.Ordinal) != true)
                    throw CaseError("Không có báo cáo hàng tới khi QC vắng để xác minh.");
                if (po.ScheduleIncidentAt is not { } arrivedAt || po.InitialDeliveryDueAt is not { } initDue || arrivedAt > initDue)
                    throw CaseError("Bằng chứng báo hàng tới có timestamp sau hạn giao lần đầu.");
                po.ProcurementCaseStatus = "VerifyArrival";
                po.ScheduleIncidentNote = "[GoodsArrivedQcAbsentVerified] " + decision.Reason.Trim();
                if (po.ScheduleIncidentNote.Length > 500) po.ScheduleIncidentNote = po.ScheduleIncidentNote[..500];
            }
            else
            {
                if (batch.Status != "Sourcing" || po.ProcurementCaseStatus == "Closed")
                    throw CaseError("Lô đã kết thúc mua nguồn.");
                if (decision.Action == "Approve")
                {
                    if (request == null || request.Kind is "UnableToSource" or "ScheduleSupport")
                        throw CaseError("Cần đề nghị thay vựa hoặc gia hạn hợp lệ.");
                    if (po.ProcurementCaseStatus is "Reconciliation" or "ManualReview")
                        throw CaseError("Hồ sơ đang trong luồng đối soát.");
                    await RequireNoArrivalAsync(po, ct);

                    var resultingDue = po.InitialDeliveryDueAt;
                    var wantsExtend = request.Kind == "Extend" || request.Extend;
                    if (wantsExtend)
                    {
                        if (po.ExtensionApprovedAt != null)
                            throw new BusinessRuleException("sourcing.extension_already_used", "Lô đã sử dụng hết lượt gia hạn một lần.");
                        if (now >= po.ExtensionLimitAt)
                            throw new BusinessRuleException("sourcing.initial_delivery_deadline_passed", "Đã hết hạn D10, không thể duyệt gia hạn.");
                        resultingDue = po.ExtensionLimitAt;
                    }

                    if (request.Kind == "ReplaceSupplier")
                    {
                        if (resultingDue is { } rd && now > rd)
                            throw new BusinessRuleException("sourcing.initial_delivery_deadline_passed",
                                "Không còn cửa sổ giao hợp lệ trong hạn hiện hành; hãy xét kèm gia hạn hoặc chuyển đối soát.");
                        if (resultingDue is { } checkDue && !HasAnyFeasibleSlotBeforeDue(TodayVn(now), checkDue))
                            throw CaseError("Không còn ca nhận cua hợp lệ nào trước hạn giao kết quả; không thể duyệt thay vựa đơn lẻ.");
                        await ValidateReplacementAsync(po, batch, request, ct);
                    }

                    if (wantsExtend)
                    {
                        po.InitialDeliveryDueAt = po.ExtensionLimitAt;
                        po.ExtensionApprovedAt = now;
                        po.ExtensionApprovedBy = me.UserId;
                    }

                    if (request.Kind == "ReplaceSupplier")
                    {
                        await ReleasePoSchedulesAsync(po, "NotRequired", decision.Reason, now, ct);
                        po.ScheduleVersion++;
                        po.ScheduleStatus = null;
                        po.ScheduleIdempotencyKey = po.ConfirmIdempotencyKey = po.PendingScheduleIdempotencyKey = null;
                        po.ScheduledDate = null;
                        po.ScheduledSlotCode = null;
                        po.Status = "AwaitingSchedule";
                        po.UnitPrice = request.PricePerKg!.Value;
                        po.SupplierPartyId = request.SupplierId!.Value;
                        batch.SupplierPartyId = po.SupplierPartyId;
                        batch.SupplierPriceValidUntil = request.ValidUntil;
                        batch.SupplierAgreementDocId = request.EvidenceId;
                        batch.SupplierAgreementNote = request.Reason;
                        batch.SupplierAgreementStatus = "Verified";
                        batch.SupplierAgreementVerifiedAt = now;
                        batch.SupplierAgreementVerifiedBy = me.UserId;
                        po.TermsVersionNo = ++batch.SupplierTermsVersion;
                        po.SupplierChangedAt = now;
                        po.SupplierChangedBy = me.UserId;

                        var activeHist = await db.ProcurementTermsHistories
                            .Where(h => h.PoId == po.SupplyRecordId && h.IsActive).ToListAsync(ct);
                        foreach (var h in activeHist) h.IsActive = false;
                        await db.SaveChangesAsync(ct);

                        db.ProcurementTermsHistories.Add(new ProcurementTermsHistory
                        {
                            PoId = po.SupplyRecordId,
                            BatchId = batch.BatchId,
                            TermsVersionNo = po.TermsVersionNo.Value,
                            SupplierPartyId = po.SupplierPartyId,
                            UnitPrice = po.UnitPrice,
                            CreditDays = po.CreditDays ?? batch.SupplierCreditDays ?? 7,
                            ReplacementWindowHours = po.ReplacementWindowHours ?? batch.SupplierReplacementWindowHours ?? 24,
                            MinWeightG = po.MinWeightG,
                            MaxWeightG = po.MaxWeightG,
                            PriceValidUntil = request.ValidUntil,
                            AgreementDocId = request.EvidenceId,
                            Reason = decision.Reason.Trim(),
                            ApprovedBy = me.UserId,
                            EffectiveAt = now,
                            IsActive = true,
                        });
                        await parties.AddParticipantAsync(batch.BatchId, po.SupplierPartyId, ParticipantRoles.Supplier, ct);
                    }
                    po.ProcurementCaseStatus = null;
                    po.ProcurementCaseAt = null;
                    po.ProcurementReviewDueAt = null;
                    po.ProcurementEscalatedAt = null;
                    po.ProcurementBlockedReason = null;
                    po.ProcurementNoticeStage = null;
                    po.ProcurementRequest = null;
                }
                else if (decision.Action == "Reconcile")
                {
                    if (po.InitialDeliveryDueAt is { } initDue && now <= initDue && request?.Kind != "UnableToSource")
                        throw CaseError("Chưa hết hạn giao và chưa có xác nhận không thể mua nguồn.");
                    await RequireNoArrivalAsync(po, ct);
                    await ReleasePoSchedulesAsync(po, "NotRequired", decision.Reason, now, ct);
                    po.ProcurementCaseStatus = "Reconciliation";
                    po.ProcurementCaseAt ??= now;
                    po.ProcurementRequest = null;
                }
                else if (decision.Action == "Reject" && request != null)
                {
                    po.ProcurementCaseStatus = po.InitialDeliveryDueAt is { } initDue && now > initDue ? "DeliveryOverdue" : null;
                    if (po.ProcurementCaseStatus == null)
                    {
                        po.ProcurementCaseAt = null;
                        po.ProcurementReviewDueAt = null;
                    }
                    po.ProcurementRequest = null;
                }
                else throw CaseError("Quyết định không áp dụng được.");
            }
            po.CaseVersion++;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "review_procurement_case", before,
                new { decision, po.CaseVersion, po.InitialDeliveryDueAt, po.SupplierPartyId, po.FarmRestricted, po.ProcurementCaseStatus }, now, ct);
            await SaveIdempotencyAsync("decision", poNo, idemKey, hash, po.CaseVersion, now, ct);
            return po.CaseVersion;
        }, ct, IsolationLevel.Serializable);
    }

    private static bool HasAnyFeasibleSlotBeforeDue(DateOnly fromVn, DateTimeOffset due)
    {
        var maxDate = DateOnly.FromDateTime(due.ToOffset(VietnamOffset).DateTime);
        for (var d = fromVn; d <= maxDate; d = d.AddDays(1))
        {
            if (QcScheduleSlots.All.Any(s => !QcScheduleSlots.ExceedsDeadline(d, s.Code, due)))
                return true;
        }
        return false;
    }

    internal Task<bool> CheckInitialProcurementAsync(long id, CancellationToken ct) =>
        db.InTransactionAsync(async () =>
        {
            var dryRun = await parameters.GetAsync(ParamKeys.ProcurementDryRunMode, ct: ct) >= 1m;
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND supply_record_id = {id}")
                .SingleAsync(ct);
            if (po.InitialDeliveryDueAt is not { } due || InitialProcurement.HasRealDelivery(po) ||
                po.Status is "Received" or "Cancelled" ||
                po.ProcurementCaseStatus is "Reconciliation" or "ManualReview" or "Closed")
                return false;

            var batch = await db.Batches
                .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {po.BatchId}")
                .SingleAsync(ct);
            if (batch.Status != "Sourcing") return false;

            var now = clock.GetUtcNow();
            if (await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.BatchId == po.BatchId && r.Status == "Completed", ct))
                return false;

            var remindHours = batch.ProcAdminRemindHours ?? 12;
            var reviewHours = batch.ProcAdminReviewHours ?? 24;
            var fallbackHours = batch.ProcAdminFallbackHours ?? 48;
            var oldStatus = po.ProcurementCaseStatus;
            string? message = null;
            var stage = 0;

            if (now > due)
            {
                var hasOpenGr = await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.BatchId == po.BatchId && r.Status != "Cancelled", ct);
                var hasAbsentEv = po.ScheduleIncidentNote?.StartsWith("[GoodsArrivedQcAbsent", StringComparison.Ordinal) == true;
                var pendingVerify = hasOpenGr || hasAbsentEv;
                var elapsedHours = (now - due).TotalHours;
                stage = elapsedHours >= fallbackHours ? 9 : elapsedHours >= reviewHours ? 8 : elapsedHours >= remindHours ? 7 : 6;
                if (dryRun) return false;

                po.ProcurementCaseAt ??= due;
                po.ProcurementReviewDueAt ??= due.AddHours(reviewHours);
                if (!pendingVerify && po.ScheduleStatus != "NotRequired")
                    await ReleasePoSchedulesAsync(po, "NotRequired", "Quá hạn giao cua lần đầu", now, ct);

                if (stage >= 8 && po.ProcurementEscalatedAt is null)
                {
                    po.ProcurementEscalatedAt = now;
                    po.ProcurementCaseOwnerId = await db.AppUsers.AsNoTracking()
                        .Where(u => u.Status == "Active" && u.UserId != po.ProcurementCaseOwnerId &&
                                    u.AppUserRoles.Any(r => r.RoleCode == Roles.PlatformAdmin))
                        .OrderBy(u => u.UserId).Select(u => (long?)u.UserId).FirstOrDefaultAsync(ct)
                        ?? po.ProcurementCaseOwnerId;
                }

                if (pendingVerify)
                {
                    po.ProcurementCaseStatus = "VerifyArrival";
                    message = $"Đơn {po.PoNo} quá hạn giao nhưng có phiếu mở/bằng chứng hàng tới; cần Admin xác minh.";
                }
                else if (stage == 9 || (po.ExtensionLimitAt is { } extLimit && now >= extLimit))
                {
                    var preview = await BuildReconciliationPreviewAsync(po, batch, ct);
                    if (preview.CanApproveRefunds && batch.ProcAutoReconcileAllowed)
                    {
                        po.ProcurementCaseStatus = "Reconciliation";
                        po.ProcurementBlockedReason = null;
                        message = $"Đơn {po.PoNo} quá hạn tối đa/mốc dự phòng; đã chuyển chờ đối soát chấm dứt.";
                    }
                    else
                    {
                        po.ProcurementCaseStatus = "ManualReview";
                        po.ProcurementBlockedReason = preview.CanApproveRefunds
                            ? "Chính sách lô chưa bật tự chuyển đối soát; cần Admin xác nhận."
                            : string.Join(" ", preview.Blockers);
                        message = $"Đơn {po.PoNo} quá hạn giao lần đầu; chuyển xử lý thủ công: {po.ProcurementBlockedReason}";
                    }
                }
                else
                {
                    po.ProcurementCaseStatus = "DeliveryOverdue";
                    message = $"Đơn {po.PoNo} quá hạn giao lần đầu. Admin cần xử lý hồ sơ.";
                }
            }
            else if (po.ProcurementRequest != null || po.ProcurementCaseStatus == "ScheduleAssistance")
            {
                var rAt = po.ProcurementCaseAt ?? now;
                stage = now >= rAt.AddHours(reviewHours) ? 5 : now >= rAt.AddHours(remindHours) ? 4 : 1;
                if (dryRun) return false;
                if (stage == 5 && po.ProcurementEscalatedAt is null) po.ProcurementEscalatedAt = now;
                message = $"Đơn {po.PoNo} cần Admin xem xét đề nghị mua nguồn hoặc hỗ trợ lịch kiểm.";
            }
            else if (po.ScheduledDate is { } day && po.SchedulePurpose != "Replacement" &&
                     QcScheduleSlots.HasSlotEnded(day, po.ScheduledSlotCode ?? "", now) &&
                     !await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.BatchId == po.BatchId && r.Status != "Cancelled", ct))
            {
                if (dryRun) return false;
                stage = 5;
                po.ProcurementCaseStatus = "MissedDelivery";
                po.ProcurementCaseAt ??= QcScheduleSlots.EndTimeVn(day, po.ScheduledSlotCode);
                message = $"Đơn {po.PoNo} đã hết ca nhưng chưa có phiếu nhận. Kiểm tra hàng đến và đặt lại lịch trong hạn.";
                if (po.ScheduleStatus != "IncidentReported")
                    await ReleasePoSchedulesAsync(po, "IncidentReported", "Hết ca chưa giao", now, ct);
            }
            else if (po.Status == "AwaitingSchedule" && po.ScheduleConfirmedAt == null && po.ScheduleDueAt is { } h)
            {
                var start = batch.SourcingStartedAt ?? po.CreatedAt;
                var reminders = InitialProcurement.ComputeReminders(start, h);
                if (now > h)
                {
                    stage = 3;
                    if (!dryRun)
                    {
                        po.SchedulingOverdueAt ??= h;
                        po.ProcurementCaseStatus = "SchedulingOverdue";
                        po.ProcurementCaseAt ??= h;
                    }
                    message = $"Đã quá hạn chọn lịch cho đơn {po.PoNo}. Hãy chọn khung giờ và nêu lý do.";
                }
                else if (reminders.Count >= 2 && now >= reminders[1]) stage = 2;
                else if (reminders.Count >= 1 && now >= reminders[0]) stage = 1;
                if (stage is 1 or 2)
                    message = $"Nhắc chọn lịch đơn {po.PoNo} trước {h.ToOffset(VietnamOffset):dd/MM HH:mm}.";
            }

            if (dryRun || stage == 0 || (po.ProcurementNoticeStage >= stage && oldStatus == po.ProcurementCaseStatus))
                return false;
            po.ProcurementNoticeStage = stage;
            po.CaseVersion++;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await alerts.RaiseAsync(po.BatchId, AlertType.MilestoneDelay,
                stage >= 3 ? AlertSeverity.High : AlertSeverity.Medium,
                message!, TimeSpan.FromHours(12), ct);
            await audit.WriteAsync("procurement_order", id, "procurement_deadline_review",
                new { status = oldStatus }, new { po.ProcurementCaseStatus, stage, due, po.ProcurementEscalatedAt }, now, ct);
            return true;
        }, ct, IsolationLevel.Serializable);

    private async Task RequireNoArrivalAsync(ProcurementOrder po, CancellationToken ct)
    {
        if (InitialProcurement.HasRealDelivery(po) ||
            po.ScheduleIncidentNote?.StartsWith("[GoodsArrivedQcAbsent", StringComparison.Ordinal) == true ||
            await db.GoodsReceipts.AnyAsync(r => r.BatchId == po.BatchId, ct) ||
            await db.CrabUnits.AnyAsync(c => c.BatchId == po.BatchId, ct) ||
            await db.SupplierPayables.AnyAsync(p => p.BatchId == po.BatchId, ct))
            throw CaseError("Có dấu hiệu giao hàng, phiếu nhận hoặc công nợ. Cần xác minh chuyến hiện tại.");
    }

    private Task<bool> HasEvidenceAsync(long batchId, long? id, CancellationToken ct) =>
        db.Evidences.AnyAsync(e => e.EvidenceRecordId == id && e.BatchId == batchId, ct);

    private async Task ValidateReplacementAsync(ProcurementOrder po, Batch batch, ProcurementCaseRequest req, CancellationToken ct)
    {
        await RequireNoArrivalAsync(po, ct);
        if (po.SupplierChangedAt != null)
            throw new BusinessRuleException("sourcing.supplier_change_already_used", "Lô đã sử dụng hết lượt thay nhà cung cấp một lần.");
        if (req.SupplierId is not { } supplier || supplier == po.SupplierPartyId ||
            req.PricePerKg is not > 0 || !req.AcceptOverrun || req.ValidUntil is not { } expiry ||
            expiry < TodayVn(clock.GetUtcNow()) || (batch.ExpectedReceiptDate is { } expDate && expiry < expDate) ||
            !await db.SupplierDocuments.AnyAsync(d => d.SupplyRecordId == req.EvidenceId && d.BatchId == batch.BatchId &&
                d.ParentSupplyRecordId == po.SupplyRecordId && d.DocKind == "SupplierAgreement" && d.SupplierPartyId == supplier, ct) ||
            !await db.Parties.AnyAsync(p => p.PartyId == supplier && p.VerificationStatus == "Verified", ct) ||
            !await parties.HasActiveRoleAsync(supplier, PartnerRoleTypes.Supplier, ct) ||
            await parties.IsExecutorOrRelatedAsync(batch.BatchId, supplier, ct))
            throw CaseError("Vựa thay thế, chứng từ, hiệu lực giá hoặc điều kiện chịu chênh lệch chưa hợp lệ.");

        if (req.CreditDays is { } cd && cd < (po.CreditDays ?? 7))
            throw CaseError("Thời hạn bán chịu của vựa mới không được ngắn hơn cam kết.");
        if (req.ReplacementWindowHours is { } rw && rw > (po.ReplacementWindowHours ?? 24))
            throw CaseError("Thời gian giao bù của vựa mới không được dài hơn cam kết.");
        if ((req.MinWeightG is { } minG && minG != po.MinWeightG) || (req.MaxWeightG is { } maxG && maxG != po.MaxWeightG))
            throw CaseError("Khoảng cỡ cua của vựa mới phải giữ nguyên theo cam kết.");
    }

    private static void CheckCaseVersion(ProcurementOrder po, int version)
    {
        if (po.CaseVersion != version)
            throw new ConflictException("sourcing.case_version_conflict", "Hồ sơ đã thay đổi, vui lòng tải lại.");
    }

    private static BusinessRuleException CaseError(string message) => new("sourcing.invalid_procurement_decision", message);
}
