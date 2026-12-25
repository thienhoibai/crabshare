using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Evidence;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>
/// WF-04 công nợ nhà cung cấp mua chịu (phương án A): phát sinh theo phiếu nhận Completed,
/// chủ trại tự trả ngoài hệ thống và nộp chứng từ, Admin độc lập xác minh chứng từ / điều chỉnh.
/// </summary>
public sealed partial class SupplierPayableService(
    AppDbContext db,
    ICurrentUser me,
    TimeProvider clock,
    IAuditLog audit,
    EvidenceImageProcessor images,
    IFileStorage files,
    PlatformParameters parameters)
{
    private const int MaxPdfBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static readonly string[] LockedSettlementStatuses = ["Approved", "PaidOut", "Closed"];

    private static DateOnly TodayVn(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(VietnamOffset).DateTime);

    public static long ComputePrincipalVnd(decimal exactWeightG, decimal unitPricePerKg)
        => (long)decimal.Round(exactWeightG * unitPricePerKg / 1000m, 0, MidpointRounding.AwayFromZero);

    internal async Task<SupplierPayable?> EnsureCreatedInTxAsync(
        GoodsReceipt receipt,
        SupplyLot lot,
        ProcurementOrder po,
        Batch batch,
        DateTimeOffset completedAt,
        CancellationToken ct)
    {
        if (receipt.Status != "Completed" || receipt.AcceptedCount <= 0)
            return null;
        if (!batch.IsCreditA1() && (po.CreditDays ?? 0) <= 0)
            return null;
        if (po.UnitPrice <= 0)
        {
            if (batch.UsesUnifiedPayablePolicy())
                throw new BusinessRuleException("payable.incomplete_qc_data", "Phiếu nhận có cua đạt nhưng thiếu đơn giá hợp lệ để lập công nợ.");
            return null;
        }

        var existing = await db.SupplierPayables.SingleOrDefaultAsync(p => p.ParentSupplyRecordId == receipt.SupplyRecordId, ct);
        if (existing is not null)
        {
            if (batch.UsesUnifiedPayablePolicy() && batch.SettlementBasis == "ActualCost" && existing.CostActualId is null)
                await EnsureSeedActualCostInTxAsync(existing, batch, null, completedAt, ct);
            return existing;
        }

        decimal exactWeightG;
        if (receipt.AcceptedWeightExactG is > 0)
        {
            exactWeightG = receipt.AcceptedWeightExactG.Value;
        }
        else
        {
            var unitSum = await db.CrabUnits
                .Where(c => c.GoodsReceiptId == receipt.SupplyRecordId && c.InventoryStatus != "Returned" && c.ReceivedWeightG != null)
                .SumAsync(c => c.ReceivedWeightG!.Value, ct);
            exactWeightG = unitSum > 0 ? unitSum : receipt.AcceptedWeightG;
        }

        if (exactWeightG <= 0)
        {
            if (batch.UsesUnifiedPayablePolicy())
                throw new BusinessRuleException("payable.incomplete_qc_data", "Phiếu nhận có cua đạt nhưng thiếu khối lượng đạt chính xác để lập công nợ.");
            return null;
        }

        var principal = ComputePrincipalVnd(exactWeightG, po.UnitPrice);
        if (principal <= 0)
            return null;

        int creditDays;
        if (batch.IsSingleSupplierV2())
        {
            if (po.CreditDays is not { } poDays || poDays <= 0)
                throw new BusinessRuleException("payable.missing_credit_days", "Đơn mua nguồn V2 thiếu kỳ hạn công nợ đã chốt.");
            creditDays = poDays;
        }
        else
        {
            creditDays = po.CreditDays ?? 7;
        }

        var unified = batch.UsesUnifiedPayablePolicy();
        var completedVn = TodayVn(completedAt);
        var poLocked = unified && po.DueDateStatus is "Locked" or "ShortCloseLocked" && po.CommonOriginalDueDate != null && po.CommonEffectiveDueDate != null;
        DateOnly? origDue = unified ? (poLocked ? po.CommonOriginalDueDate : null) : completedVn.AddDays(creditDays);
        DateOnly? effDue = unified ? (poLocked ? po.CommonEffectiveDueDate : null) : completedVn.AddDays(creditDays);
        var dueStatus = unified ? (poLocked ? po.DueDateStatus! : "Provisional") : null;
        string? minutesRef = unified ? $"BB-{receipt.ReceiptNo}" : null;
        string? minutesJson = unified ? await BuildQcMinutesSnapshotAsync(receipt, lot, po, batch, exactWeightG, principal, completedAt, ct) : null;

        var payable = new SupplierPayable
        {
            PayableNo = Codes.New("CN", 10),
            ParentSupplyRecordId = receipt.SupplyRecordId,
            RelatedSupplyRecordId = po.SupplyRecordId,
            BatchId = batch.BatchId,
            SupplierPartyId = po.SupplierPartyId,
            AcceptedCount = receipt.AcceptedCount,
            AcceptedWeightExactG = decimal.Round(exactWeightG, 1, MidpointRounding.AwayFromZero),
            UnitPrice = po.UnitPrice,
            PrincipalAmountVnd = principal,
            CompletedAt = completedAt,
            CreditDays = creditDays,
            OriginalDueDate = origDue,
            EffectiveDueDate = effDue,
            PayablePolicyVersion = unified ? (byte)2 : (byte)1,
            DueDateStatus = dueStatus,
            IntakeFinalizedAt = poLocked ? po.IntakeFinalizedAt : null,
            QcMinutesRef = minutesRef,
            QcMinutesSnapshot = minutesJson,
            ReconciliationFlag = "None",
            RowVersion = 1,
            CreatedAt = completedAt,
            UpdatedAt = completedAt,
        };
        db.SupplierPayables.Add(payable);
        await db.SaveChangesAsync(ct);

        if (unified && batch.SettlementBasis == "ActualCost" && payable.CostActualId is null)
        {
            await EnsureSeedActualCostInTxAsync(payable, batch, null, completedAt, ct);
            await db.SaveChangesAsync(ct);
        }

        await audit.WriteAsync("supplier_payable", payable.SupplyRecordId, "create", null,
            new
            {
                payable.PayableNo,
                batch.BatchCode,
                receipt.ReceiptNo,
                po.PoNo,
                payable.SupplierPartyId,
                payable.AcceptedCount,
                exactWeightG = payable.AcceptedWeightExactG,
                unitPrice = (long)payable.UnitPrice,
                principalVnd = (long)payable.PrincipalAmountVnd,
                payable.OriginalDueDate,
                payable.DueDateStatus,
                payable.QcMinutesRef,
                payable.CostActualId,
            }, ct);
        return payable;
    }

    public async Task<BatchSupplierPayablesResponse> ListByBatchAsync(string batchCode, SupplierPayablesQuery? filter, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await RequirePayableReaderAsync(batch, ct);

        var reminderDays = await GetReminderDaysAsync(ct);
        var rows = await db.SupplierPayables.AsNoTracking()
            .Where(p => p.BatchId == batch.BatchId && (filter == null || filter.SupplierPartyId == null || p.SupplierPartyId == filter.SupplierPartyId))
            .OrderBy(p => p.EffectiveDueDate).ThenBy(p => p.SupplyRecordId)
            .ToListAsync(ct);

        var allSummaries = rows.Count == 0 ? [] : await BuildSummariesAsync(rows, batch, reminderDays, ct);
        var (seedBudgetVnd, isIntakeComplete) = await ComputeBatchSeedBudgetAsync(db, batch, ct);
        var netPayableVnd = allSummaries.Sum(x => Math.Max(0L, x.PrincipalAmountVnd - x.ApprovedReductionVnd));
        var approvedReductionVnd = allSummaries.Sum(x => x.ApprovedReductionVnd);
        var operatorOverageVnd = Math.Max(0L, netPayableVnd - seedBudgetVnd);
        var underBudgetVnd = isIntakeComplete ? Math.Max(0L, seedBudgetVnd - netPayableVnd) : 0L;

        var summaries = allSummaries;
        if (filter is not null)
        {
            summaries = summaries.Where(s =>
                (filter.Status == null || s.Status == filter.Status) &&
                (filter.OverdueOnly != true || s.IsOverdue) &&
                (filter.DueSoonOnly != true || s.IsDueSoon) &&
                (filter.MissingDocsOnly != true || !s.HasSufficientIntakeEvidence)).ToList();
        }

        var groups = summaries
            .GroupBy(s => new { s.SupplierPartyId, s.SupplierName })
            .OrderBy(g => g.Key.SupplierName)
            .Select(g => new SupplierPayableGroupResponse(
                g.Key.SupplierPartyId,
                g.Key.SupplierName,
                g.Count(),
                g.Sum(x => x.PrincipalAmountVnd),
                g.Sum(x => x.VerifiedPaidVnd),
                g.Sum(x => x.PendingPaidVnd),
                g.Sum(x => x.RemainingVnd),
                g.Count(x => x.IsOverdue),
                g.Count(x => x.IsDueSoon),
                g.ToList(),
                g.Sum(x => x.ApprovedReductionVnd),
                g.Sum(x => x.NetPayableVnd),
                g.Sum(x => x.OverpaidVnd)))
            .ToList();

        var unified = batch.UsesUnifiedPayablePolicy();
        var groupPo = unified
            ? await db.ProcurementOrders.AsNoTracking()
                .Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled")
                .OrderByDescending(p => p.SupplyRecordId)
                .FirstOrDefaultAsync(ct)
            : null;
        var reports = await ListReportsForBatchAsync(batch, ct);
        var eligibleReportable = allSummaries
            .Where(s => s.ReconciliationFlag is not ("Disputed" or "NeedsReconciliation"))
            .Sum(s => s.ReportableRemainingVnd);
        // Lô trả thẳng: hộ nuôi chỉ báo trả phần vượt ngân sách, phần còn lại nền tảng chuyển.
        var platformDue = batch.PaysSupplierDirectly() ? (await DirectSupplierPay.EvaluateAsync(db, batch, ct)).PlatformDue : 0L;
        eligibleReportable = Math.Max(0L, eligibleReportable - platformDue);
        var canReport = unified && eligibleReportable > 0;
        var canExtend = unified && platformDue == 0 && groupPo is { DueDateStatus: "Locked" or "ShortCloseLocked", CommonEffectiveDueDate: not null } && allSummaries.Sum(x => x.RemainingVnd) > 0;
        string? blockedReason = null;
        if (unified && eligibleReportable <= 0 && allSummaries.Sum(x => x.RemainingVnd) > 0)
        {
            blockedReason = platformDue > 0
                ? "CrabShare trả tiền cua thẳng cho nhà cung cấp, bạn không phải trả khoản này."
                : allSummaries.Sum(x => x.PendingPaidVnd) >= allSummaries.Sum(x => x.RemainingVnd)
                ? "Đã báo trả đủ, chờ Admin kiểm tra."
                : "Công nợ đang tạm khoá do tranh chấp hoặc cần đối soát.";
        }

        // Tổng thẻ luôn tính trên toàn bộ allSummaries, không đổi theo bộ lọc chi tiết.
        return new BatchSupplierPayablesResponse(
            batch.BatchCode,
            batch.SettlementBasis,
            batch.SourcingPolicy,
            reminderDays,
            allSummaries.Sum(x => x.PrincipalAmountVnd),
            allSummaries.Sum(x => x.VerifiedPaidVnd),
            allSummaries.Sum(x => x.PendingPaidVnd),
            allSummaries.Sum(x => x.RemainingVnd),
            allSummaries.Count(x => x.IsOverdue),
            allSummaries.Count(x => x.IsDueSoon),
            allSummaries.Count(x => !x.HasSufficientIntakeEvidence),
            groups,
            batch.SourcingTermsVersion,
            seedBudgetVnd,
            netPayableVnd,
            approvedReductionVnd,
            operatorOverageVnd,
            underBudgetVnd,
            !isIntakeComplete,
            batch.PayablePolicyVersion,
            groupPo is not null ? $"{batch.BatchCode}-{groupPo.SupplierPartyId}" : null,
            groupPo?.DueDateStatus,
            groupPo?.IntakeFinalizedAt,
            groupPo?.CommonOriginalDueDate,
            groupPo?.CommonEffectiveDueDate,
            eligibleReportable,
            allSummaries.Sum(x => x.OverpaidVnd),
            canReport,
            canExtend,
            blockedReason,
            reports,
            batch.PaysSupplierDirectly(),
            platformDue);
    }

    internal static async Task<(long SeedBudgetVnd, bool IsIntakeComplete)> ComputeBatchSeedBudgetAsync(
        AppDbContext db,
        Batch batch,
        CancellationToken ct)
    {
        var funded = batch.FundedQuantity ?? batch.SeedQuantity;
        long seedBudgetVnd = 0L;
        var locked = await db.StandardCostVersions.AsNoTracking()
            .Include(v => v.StandardCostItems)
            .Where(v => v.BatchId == batch.BatchId && (v.Status == "Locked" || v.Status == "Submitted" || v.Status == "Draft"))
            .OrderByDescending(v => v.Status == "Locked" ? 2 : v.Status == "Submitted" ? 1 : 0)
            .ThenByDescending(v => v.VersionNo)
            .FirstOrDefaultAsync(ct);
        if (locked is not null)
        {
            var seedItem = locked.StandardCostItems.FirstOrDefault(i => i.Category == "Seed");
            if (batch.IsSingleSupplierV2())
            {
                var repG = locked.InputRepresentativeWeightG ?? batch.InputRepresentativeWeightG ?? batch.ExpectedAvgWeightG ?? 0;
                var pricePerKg = locked.SupplierPricePerKg ?? (seedItem is not null && string.Equals(seedItem.Unit.Trim(), "kg", StringComparison.OrdinalIgnoreCase) ? seedItem.UnitPrice : 0m);
                seedBudgetVnd = InputWeightBrackets.ComputeBudgetVnd(funded, repG, pricePerKg);
            }
            else if (seedItem is not null && batch.SeedQuantity > 0)
            {
                var seedTotal = BatchService.Amount(seedItem.Quantity, seedItem.UnitPrice);
                seedBudgetVnd = (long)decimal.Round((decimal)seedTotal * funded / batch.SeedQuantity, 0, MidpointRounding.AwayFromZero);
            }
        }
        var acceptedOfficial = await db.CrabUnits.AsNoTracking()
            .CountAsync(c => c.BatchId == batch.BatchId && c.ReplacesCrabUnitId == null && c.InventoryStatus != "PendingVerification" && c.InventoryStatus != "Returned", ct);
        var openReceipts = await db.GoodsReceipts.AsNoTracking()
            .CountAsync(r => r.BatchId == batch.BatchId && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
        var isIntakeComplete = funded > 0 && acceptedOfficial >= funded && openReceipts == 0;
        return (seedBudgetVnd, isIntakeComplete);
    }

    public async Task<SupplierPayableDetailResponse> GetAsync(long payableId, CancellationToken ct)
    {
        var payable = await db.SupplierPayables.AsNoTracking().SingleOrDefaultAsync(p => p.SupplyRecordId == payableId, ct)
                      ?? throw new NotFoundException("payable.not_found", "Không tìm thấy khoản công nợ nhà cung cấp.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == payable.BatchId, ct);
        await RequirePayableReaderAsync(batch, ct);

        var reminderDays = await GetReminderDaysAsync(ct);
        var summary = (await BuildSummariesAsync([payable], batch, reminderDays, ct)).Single();

        var po = payable.RelatedSupplyRecordId is { } poId
            ? await db.ProcurementOrders.AsNoTracking().SingleOrDefaultAsync(p => p.SupplyRecordId == poId, ct)
            : null;

        var payments = await db.SupplierPayments.AsNoTracking()
            .Where(p => p.ParentSupplyRecordId == payableId)
            .OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.SupplyRecordId)
            .ToListAsync(ct);
        var adjustments = await db.PayableAdjustments.AsNoTracking()
            .Where(a => a.ParentSupplyRecordId == payableId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.SupplyRecordId)
            .ToListAsync(ct);
        var docs = await db.SupplierDocuments.AsNoTracking()
            .Where(d => d.ParentSupplyRecordId == payableId)
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.SupplyRecordId)
            .ToListAsync(ct);

        var userIds = payments.Select(p => p.SubmittedBy)
            .Concat(payments.Where(p => p.ReviewedBy != null).Select(p => p.ReviewedBy!.Value))
            .Concat(adjustments.Select(a => a.SubmittedBy))
            .Concat(adjustments.Where(a => a.ReviewedBy != null).Select(a => a.ReviewedBy!.Value))
            .Concat(docs.Select(d => d.UploadedBy))
            .Distinct().ToList();
        var userNames = userIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId))
                .ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);

        var docByRelated = docs.Where(d => d.RelatedSupplyRecordId != null)
            .GroupBy(d => d.RelatedSupplyRecordId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.SupplyRecordId).First());

        var inspections = await db.QcInspections.AsNoTracking()
            .Where(i => i.GoodsReceiptId == payable.ParentSupplyRecordId && i.InspectionKind == "Incoming")
            .OrderBy(i => i.InspectedAt).ThenBy(i => i.QcRecordId)
            .ToListAsync(ct);
        var crabIds = inspections.Where(i => i.CrabUnitId != null).Select(i => i.CrabUnitId!.Value).Distinct().ToList();
        var crabCodes = crabIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.CrabUnits.AsNoTracking().Where(c => crabIds.Contains(c.CrabUnitId))
                .ToDictionaryAsync(c => c.CrabUnitId, c => c.CrabCode, ct);

        return new SupplierPayableDetailResponse(
            summary,
            po?.PriceVarianceReason,
            "Trạng thái Verified cho biết Admin đã kiểm tra chứng từ do trại nộp; không đồng nghĩa ngân hàng hoặc nhà cung cấp đã xác nhận trực tiếp trừ khi có Xác nhận trực tiếp từ vựa.",
            inspections.Select(i => new PayableInspectionUnitResponse(
                i.InspectionNo,
                i.Conclusion,
                i.RejectReason,
                i.CrabUnitId is { } cid ? crabCodes.GetValueOrDefault(cid) : null,
                i.WeightG ?? 0m,
                i.TareWeightG,
                i.WeightSource,
                i.ReplacesInspectionId,
                i.InspectedAt)).ToList(),
            payments.Select(p => MapPayment(p, userNames, docByRelated.GetValueOrDefault(p.SupplyRecordId))).ToList(),
            adjustments.Select(a => MapAdjustment(a, userNames, docByRelated.GetValueOrDefault(a.SupplyRecordId))).ToList(),
            docs.Select(d => new SupplierDocumentResponse(
                d.SupplyRecordId, d.DocKind, d.ContentType, d.FileSizeBytes, d.Note, d.CreatedAt,
                userNames.GetValueOrDefault(d.UploadedBy, $"#{d.UploadedBy}"),
                $"/api/supplier-documents/{d.SupplyRecordId}/file")).ToList(),
            payable.QcMinutesSnapshot);
    }

    public async Task<SupplierDocumentResponse> UploadDocumentAsync(long payableId, UploadSupplierDocumentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var payable = await db.SupplierPayables.AsNoTracking().SingleOrDefaultAsync(p => p.SupplyRecordId == payableId, ct)
                      ?? throw new NotFoundException("payable.not_found", "Không tìm thấy khoản công nợ nhà cung cấp.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == payable.BatchId, ct);
        await RequirePayableWriterAsync(batch, ct);

        var (bytes, contentType, extension, sha256) = await ReadFileAsync(req.File!, ct);
        var now = clock.GetUtcNow();
        StoredFile stored;
        await using (var stream = new MemoryStream(bytes, writable: false))
            stored = await files.SaveAsync(stream, $"supplier-doc-{req.DocKind.ToLowerInvariant()}{extension}", contentType, $"supplier-documents/{now:yyyy/MM}", ct);

        try
        {
            var doc = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var tracked = await LockPayableAsync(payableId, ct);
                var trackedBatch = await db.Batches.SingleAsync(b => b.BatchId == tracked.BatchId, ct);
                var created = new SupplierDocument
                {
                    ParentSupplyRecordId = tracked.SupplyRecordId,
                    BatchId = tracked.BatchId,
                    DocKind = req.DocKind,
                    FileUri = stored.Uri,
                    ContentType = contentType,
                    FileSizeBytes = bytes.Length,
                    Sha256 = sha256,
                    UploadedBy = me.UserId,
                    Note = req.Note?.Trim(),
                    CreatedAt = now,
                };
                db.SupplierDocuments.Add(created);
                if (req.DocKind == "SupplierConfirmation")
                    tracked.SupplierVerifiedHandover = true;
                await db.SaveChangesAsync(ct);

                // Nếu quyết toán theo ActualCost và phiếu có chứng từ bàn giao/xác nhận vựa, ghi đúng 1 dòng Seed vào CostActual (chỉ ghi một lần).
                if (trackedBatch.SettlementBasis == "ActualCost" &&
                    tracked.CostActualId is null &&
                    req.DocKind is "HandoverReceipt" or "SupplierConfirmation")
                {
                    await EnsureSeedActualCostInTxAsync(tracked, trackedBatch, created, now, ct);
                }

                tracked.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("supplier_document", created.SupplyRecordId, "upload", null,
                    new { tracked.PayableNo, created.DocKind, created.Sha256, tracked.CostActualId }, ct);
                return created;
            }, ct, IsolationLevel.Serializable);

            var uploaderName = await db.AppUsers.AsNoTracking().Where(u => u.UserId == me.UserId).Select(u => u.FullName).SingleOrDefaultAsync(ct) ?? $"#{me.UserId}";
            return new SupplierDocumentResponse(doc.SupplyRecordId, doc.DocKind, doc.ContentType, doc.FileSizeBytes, doc.Note, doc.CreatedAt, uploaderName,
                $"/api/supplier-documents/{doc.SupplyRecordId}/file");
        }
        catch
        {
            await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }

    public async Task<(SupplierPaymentResponse Payment, bool Replay)> ReportPaymentAsync(
        long payableId,
        ReportSupplierPaymentRequest req,
        string? headerIdempotencyKey,
        CancellationToken ct)
    {
        BatchService.Validate(req);
        var idempotencyKey = string.IsNullOrWhiteSpace(headerIdempotencyKey) ? req.IdempotencyKey?.Trim() : headerIdempotencyKey.Trim();
        if (idempotencyKey is { Length: > 80 })
            throw new BusinessRuleException("payable.invalid_idempotency_key", "Khóa chống gửi lặp tối đa 80 ký tự.");

        var prePayable = await db.SupplierPayables.AsNoTracking().SingleOrDefaultAsync(p => p.SupplyRecordId == payableId, ct)
                         ?? throw new NotFoundException("payable.not_found", "Không tìm thấy khoản công nợ nhà cung cấp.");
        var preBatch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == prePayable.BatchId, ct);
        await RequireOwnerOnlyAsync(preBatch, ct);

        var (bytes, contentType, extension, sha256) = await ReadFileAsync(req.Proof!, ct);
        var now = clock.GetUtcNow();
        if (req.PaidAt == default || req.PaidAt > now.AddMinutes(10))
            throw new BusinessRuleException("payable.invalid_paid_at", "Ngày giờ thực trả không hợp lệ hoặc ở tương lai.");

        var proofKind = string.IsNullOrWhiteSpace(req.ProofKind)
            ? (req.PaymentMethod == "Cash" ? "OperatorCashReceipt" : "OperatorBankSlip")
            : req.ProofKind!;
        var cleanRef = string.IsNullOrWhiteSpace(req.PaymentReference) ? null : req.PaymentReference.Trim();

        StoredFile? stored = null;
        try
        {
            // Kiểm tra trùng khóa trước để tránh lưu tệp rác khi gửi lại cùng idempotency key.
            if (!string.IsNullOrEmpty(idempotencyKey))
            {
                var earlyDup = await db.SupplierPayments.AsNoTracking()
                    .SingleOrDefaultAsync(p => p.ParentSupplyRecordId == payableId && p.IdempotencyKey == idempotencyKey, ct);
                if (earlyDup is not null)
                    return await ResolveIdempotentPaymentAsync(earlyDup, req, cleanRef, ct);
            }

            await using (var stream = new MemoryStream(bytes, writable: false))
                stored = await files.SaveAsync(stream, $"supplier-payment{extension}", contentType, $"supplier-documents/{now:yyyy/MM}", ct);

            var outcome = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var tracked = await LockPayableAsync(payableId, ct);

                if (!string.IsNullOrEmpty(idempotencyKey))
                {
                    var existing = await db.SupplierPayments.SingleOrDefaultAsync(
                        p => p.ParentSupplyRecordId == tracked.SupplyRecordId && p.IdempotencyKey == idempotencyKey, ct);
                    if (existing is not null)
                    {
                        EnsureIdempotentMatch(existing, req, cleanRef);
                        return (Payment: existing, Doc: await db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.RelatedSupplyRecordId == existing.SupplyRecordId, ct), Replay: true);
                    }
                }

                var dupProof = await (
                    from d in db.SupplierDocuments.AsNoTracking()
                    join p in db.SupplierPayments.AsNoTracking() on d.RelatedSupplyRecordId equals p.SupplyRecordId
                    where d.Sha256 == sha256 && d.DocKind == "PaymentProof" && p.ReviewStatus != "Rejected"
                    select p.PaymentNo
                ).FirstOrDefaultAsync(ct)
                ?? await (
                    from d in db.SupplierDocuments.AsNoTracking()
                    join r in db.SupplierPaymentReports.AsNoTracking() on d.RelatedSupplyRecordId equals r.SupplyRecordId
                    where d.Sha256 == sha256 && d.DocKind == "PaymentProof" && r.ReviewStatus != "Rejected"
                    select r.PaymentNo
                ).FirstOrDefaultAsync(ct);
                if (dupProof is not null)
                    throw new ConflictException("payable.duplicate_proof",
                        $"Chứng từ chuyển khoản/biên nhận này đã gắn với giao dịch {dupProof}; không dùng lại cùng một tệp chứng từ.");

                var (_, verifiedPaid, pendingPaid, _, reportableRemaining) = await ComputeBalancesAsync(tracked, ct);
                if (req.AmountVnd > reportableRemaining)
                    throw new BusinessRuleException("payable.amount_exceeded",
                        $"Số tiền báo trả ({req.AmountVnd:N0} đ) vượt quá số còn có thể báo trả ({reportableRemaining:N0} đ; đang chờ kiểm tra {pendingPaid:N0} đ, đã xác minh {verifiedPaid:N0} đ).");

                var payment = new SupplierPayment
                {
                    PaymentNo = Codes.New("TT", 10),
                    ParentSupplyRecordId = tracked.SupplyRecordId,
                    BatchId = tracked.BatchId,
                    SupplierPartyId = tracked.SupplierPartyId,
                    AmountVnd = req.AmountVnd,
                    PaidAt = req.PaidAt,
                    PaymentMethod = req.PaymentMethod,
                    PaymentReference = cleanRef,
                    IdempotencyKey = idempotencyKey,
                    ProofKind = proofKind,
                    IsOperatorAdvance = req.IsOperatorAdvance,
                    ReviewStatus = "PendingReview",
                    SubmittedBy = me.UserId,
                    RowVersion = 1,
                    Note = req.Note?.Trim(),
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.SupplierPayments.Add(payment);
                await db.SaveChangesAsync(ct);

                var doc = new SupplierDocument
                {
                    ParentSupplyRecordId = tracked.SupplyRecordId,
                    RelatedSupplyRecordId = payment.SupplyRecordId,
                    BatchId = tracked.BatchId,
                    DocKind = "PaymentProof",
                    FileUri = stored.Uri,
                    ContentType = contentType,
                    FileSizeBytes = bytes.Length,
                    Sha256 = sha256,
                    UploadedBy = me.UserId,
                    Note = $"Chứng từ cho {payment.PaymentNo}",
                    CreatedAt = now,
                };
                db.SupplierDocuments.Add(doc);
                tracked.RowVersion++;
                tracked.UpdatedAt = now;
                await db.SaveChangesAsync(ct);

                await audit.WriteAsync("supplier_payment", payment.SupplyRecordId, "report", null,
                    new
                    {
                        tracked.PayableNo,
                        payment.PaymentNo,
                        amountVnd = req.AmountVnd,
                        payment.PaymentMethod,
                        payment.ProofKind,
                        payment.IsOperatorAdvance,
                        docSha256 = sha256,
                    }, ct);

                return (Payment: payment, Doc: (SupplierDocument?)doc, Replay: false);
            }, ct, IsolationLevel.Serializable);

            if (outcome.Replay && stored is not null)
                await files.DeleteAsync(stored.Uri, CancellationToken.None);

            var userNames = await LoadUserNamesAsync([outcome.Payment.SubmittedBy], outcome.Payment.ReviewedBy, ct);
            return (MapPayment(outcome.Payment, userNames, outcome.Doc), outcome.Replay);
        }
        catch
        {
            if (stored is not null)
                await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }

    public async Task<AdminSupplierPaymentPage> ListAdminPaymentsAsync(ReviewQueueQuery filter, PageQuery paging, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var status = filter.StatusOrPending;
        // Chỉ trả dòng con cũ độc lập (PaymentReportId == null); dòng phân bổ của báo trả tổng nằm trong Allocations của mục Report.
        var allReports = db.SupplierPaymentReports.AsNoTracking();
        var allPayments = db.SupplierPayments.AsNoTracking().Where(p => p.PaymentReportId == null);
        var reportQuery = status == "All" ? allReports : allReports.Where(r => r.ReviewStatus == status);
        var paymentQuery = status == "All" ? allPayments : allPayments.Where(p => p.ReviewStatus == status);
        reportQuery = reportQuery.InDays(filter, r => r.PaidAt);
        paymentQuery = paymentQuery.InDays(filter, p => p.PaidAt);
        foreach (var (word, code) in filter.Words())
        {
            var amount = PagingExtensions.AsAmount(word);
            var lots = db.Batches.Matching(word);
            reportQuery = reportQuery.Where(r => r.PaymentNo.Contains(code) || r.PaymentReference!.Contains(code) || r.AmountVnd == amount
                || lots.Any(b => b.BatchId == r.BatchId)
                || db.Parties.Any(p => p.PartyId == r.SupplierPartyId && EF.Functions.Collate(p.LegalName, PagingExtensions.NoAccent).Contains(word))
                || db.SupplierPayments.Any(c => c.PaymentReportId == r.SupplyRecordId
                    && db.SupplierPayables.Any(x => x.SupplyRecordId == c.ParentSupplyRecordId && x.PayableNo.Contains(code))));
            paymentQuery = paymentQuery.Where(p => p.PaymentNo.Contains(code) || p.PaymentReference!.Contains(code) || p.AmountVnd == amount
                || lots.Any(b => b.BatchId == p.BatchId)
                || db.Parties.Any(x => x.PartyId == p.SupplierPartyId && EF.Functions.Collate(x.LegalName, PagingExtensions.NoAccent).Contains(word))
                || db.SupplierPayables.Any(x => x.SupplyRecordId == p.ParentSupplyRecordId && x.PayableNo.Contains(code)));
        }
        // Báo trả tổng và khoản trả lẻ nằm chung một danh sách: ghép khoá của hai loại rồi cắt trang trong CSDL, sau đó mới nạp dữ liệu của trang.
        var page = await reportQuery.Select(r => new { r.SupplyRecordId, r.CreatedAt })
            .Concat(paymentQuery.Select(p => new { p.SupplyRecordId, p.CreatedAt }))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.SupplyRecordId).ToPagedAsync(paging, ct);
        var pendingReports = await allReports.Where(r => r.ReviewStatus == "PendingReview").GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(r => r.AmountVnd) }).SingleOrDefaultAsync(ct);
        var pendingPayments = await allPayments.Where(p => p.ReviewStatus == "PendingReview").GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(p => p.AmountVnd ?? 0) }).SingleOrDefaultAsync(ct);
        var items = page.Items.Count == 0 ? [] : await QueueItemsAsync(page.Items.Select(x => x.SupplyRecordId).ToList(), ct);
        return new AdminSupplierPaymentPage(items, page.Page, page.PageSize, page.Total, (pendingReports?.Count ?? 0) + (pendingPayments?.Count ?? 0),
            (long)((pendingReports?.Amount ?? 0) + (pendingPayments?.Amount ?? 0)));
    }

    private async Task<IReadOnlyList<AdminSupplierPaymentQueueItem>> QueueItemsAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        var reports = await db.SupplierPaymentReports.AsNoTracking().Where(r => ids.Contains(r.SupplyRecordId)).ToListAsync(ct);
        var payments = await db.SupplierPayments.AsNoTracking().Where(p => ids.Contains(p.SupplyRecordId)).ToListAsync(ct);

        var reportIds = reports.Select(r => r.SupplyRecordId).ToList();
        var reportChildren = reportIds.Count == 0 ? [] : await db.SupplierPayments.AsNoTracking()
            .Where(p => p.PaymentReportId != null && reportIds.Contains(p.PaymentReportId.Value))
            .ToListAsync(ct);

        var payableIds = payments.Select(p => p.ParentSupplyRecordId)
            .Concat(reportChildren.Select(c => c.ParentSupplyRecordId)).Distinct().ToList();
        var payables = payableIds.Count == 0 ? new Dictionary<long, SupplierPayable>() : await db.SupplierPayables.AsNoTracking()
            .Where(p => payableIds.Contains(p.SupplyRecordId))
            .ToDictionaryAsync(p => p.SupplyRecordId, ct);

        var receiptIds = payables.Values.Select(p => p.ParentSupplyRecordId).Distinct().ToList();
        var poIds = payables.Values.Where(p => p.RelatedSupplyRecordId != null).Select(p => p.RelatedSupplyRecordId!.Value)
            .Concat(reports.Select(r => r.ParentSupplyRecordId)).Distinct().ToList();
        var batchIds = payments.Select(p => p.BatchId).Concat(reports.Select(r => r.BatchId)).Distinct().ToList();
        var supplierIds = payments.Select(p => p.SupplierPartyId).Concat(reports.Select(r => r.SupplierPartyId)).Distinct().ToList();
        var submitterIds = payments.Select(p => p.SubmittedBy).Concat(reports.Select(r => r.SubmittedBy)).Distinct().ToList();
        var docRelatedIds = payments.Select(p => p.SupplyRecordId).Concat(reportIds).ToList();

        var receiptNos = receiptIds.Count == 0 ? [] : await db.GoodsReceipts.AsNoTracking().Where(r => receiptIds.Contains(r.SupplyRecordId)).ToDictionaryAsync(r => r.SupplyRecordId, r => r.ReceiptNo, ct);
        var poNos = poIds.Count == 0 ? [] : await db.ProcurementOrders.AsNoTracking().Where(p => poIds.Contains(p.SupplyRecordId)).ToDictionaryAsync(p => p.SupplyRecordId, p => p.PoNo, ct);
        var batchCodes = batchIds.Count == 0 ? [] : await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, b => b.BatchCode, ct);
        var supplierNames = supplierIds.Count == 0 ? [] : await db.Parties.AsNoTracking().Where(p => supplierIds.Contains(p.PartyId)).ToDictionaryAsync(p => p.PartyId, p => p.LegalName, ct);
        var userNames = submitterIds.Count == 0 ? [] : await db.AppUsers.AsNoTracking().Where(u => submitterIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);
        var docs = docRelatedIds.Count == 0 ? [] : await db.SupplierDocuments.AsNoTracking()
            .Where(d => d.RelatedSupplyRecordId != null && docRelatedIds.Contains(d.RelatedSupplyRecordId.Value))
            .ToListAsync(ct);
        var docByRel = docs.GroupBy(d => d.RelatedSupplyRecordId!.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.SupplyRecordId).First());

        var remainingByPayable = (await ComputeBalancesAsync(payables.Values, ct)).ToDictionary(b => b.Key, b => b.Value.Remaining);

        var result = new List<AdminSupplierPaymentQueueItem>();
        foreach (var r in reports)
        {
            var children = reportChildren.Where(c => c.PaymentReportId == r.SupplyRecordId).OrderBy(c => c.SupplyRecordId).ToList();
            var allocs = children.Select(c =>
            {
                var p = payables.GetValueOrDefault(c.ParentSupplyRecordId);
                return new PaymentAllocationItem(c.SupplyRecordId, c.ParentSupplyRecordId, p?.PayableNo ?? "",
                    p is not null ? receiptNos.GetValueOrDefault(p.ParentSupplyRecordId, "") : "", (long)(c.AmountVnd ?? 0m));
            }).ToList();
            var doc = docByRel.GetValueOrDefault(r.SupplyRecordId);
            var sumPrincipal = children.Sum(c => payables.TryGetValue(c.ParentSupplyRecordId, out var pp) ? (long)pp.PrincipalAmountVnd : 0L);
            var sumRemaining = children.Sum(c => remainingByPayable.GetValueOrDefault(c.ParentSupplyRecordId));
            result.Add(new AdminSupplierPaymentQueueItem(
                r.SupplyRecordId,
                r.PaymentNo,
                0,
                $"{children.Count} phiếu",
                batchCodes.GetValueOrDefault(r.BatchId, ""),
                string.Join(", ", allocs.Select(a => a.ReceiptNo).Where(x => !string.IsNullOrEmpty(x))),
                poNos.GetValueOrDefault(r.ParentSupplyRecordId, ""),
                r.SupplierPartyId,
                supplierNames.GetValueOrDefault(r.SupplierPartyId, ""),
                sumPrincipal,
                sumRemaining,
                (long)r.AmountVnd,
                r.PaidAt,
                r.PaymentMethod,
                r.PaymentReference,
                r.ProofKind ?? "OperatorBankSlip",
                ProofKindLabel(r.ProofKind),
                r.IsOperatorAdvance,
                r.ReviewStatus,
                r.ReviewNote,
                userNames.GetValueOrDefault(r.SubmittedBy, $"#{r.SubmittedBy}"),
                r.RowVersion,
                r.CreatedAt,
                doc?.SupplyRecordId,
                doc is null ? null : $"/api/supplier-documents/{doc.SupplyRecordId}/file",
                r.Note,
                "Report",
                allocs));
        }

        foreach (var p in payments)
        {
            var pay = payables[p.ParentSupplyRecordId];
            var doc = docByRel.GetValueOrDefault(p.SupplyRecordId);
            result.Add(new AdminSupplierPaymentQueueItem(
                p.SupplyRecordId,
                p.PaymentNo,
                pay.SupplyRecordId,
                pay.PayableNo,
                batchCodes.GetValueOrDefault(p.BatchId, ""),
                receiptNos.GetValueOrDefault(pay.ParentSupplyRecordId, ""),
                pay.RelatedSupplyRecordId is { } pid ? poNos.GetValueOrDefault(pid, "") : "",
                p.SupplierPartyId,
                supplierNames.GetValueOrDefault(p.SupplierPartyId, ""),
                (long)pay.PrincipalAmountVnd,
                remainingByPayable.GetValueOrDefault(pay.SupplyRecordId),
                (long)(p.AmountVnd ?? 0m),
                p.PaidAt,
                p.PaymentMethod,
                p.PaymentReference,
                p.ProofKind ?? "OperatorBankSlip",
                ProofKindLabel(p.ProofKind),
                p.IsOperatorAdvance,
                p.ReviewStatus ?? "PendingReview",
                p.ReviewNote,
                userNames.GetValueOrDefault(p.SubmittedBy, $"#{p.SubmittedBy}"),
                p.RowVersion,
                p.CreatedAt,
                doc?.SupplyRecordId,
                doc is null ? null : $"/api/supplier-documents/{doc.SupplyRecordId}/file",
                p.Note,
                "LegacyPayment",
                null));
        }

        return result.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.PaymentId).ToList();
    }

    public async Task<SupplierPaymentResponse> ReviewPaymentAsync(long paymentId, ReviewSupplierPaymentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await RequireAdminAsync(ct);
        var approve = req.Decision is "Verify" or "Approve";
        if (!approve && string.IsNullOrWhiteSpace(req.Note))
            throw new BusinessRuleException("payable.review_note_required", "Vui lòng nhập lý do khi từ chối chứng từ.");

        var updated = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var payment = await db.SupplierPayments
                              .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'SupplierPayment' AND supply_record_id = {paymentId}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("payable.payment_not_found", "Không tìm thấy giao dịch báo trả.");
            if (payment.PaymentReportId is not null)
                throw new ConflictException("payable.review_via_report_required", "Dòng phân bổ thuộc báo trả tổng; vui lòng duyệt toàn bộ báo trả tổng.");
            var payable = await LockPayableAsync(payment.ParentSupplyRecordId, ct);

            if (payment.SubmittedBy == me.UserId)
                throw new ForbiddenException("payable.self_review_forbidden", "Admin không được tự duyệt chứng từ do chính mình nộp.");
            if (req.RowVersion is { } expectedVersion && expectedVersion != payment.RowVersion)
                throw new ConflictException("payable.version_conflict", "Giao dịch vừa được cập nhật; vui lòng tải lại trước khi duyệt.");
            if (payment.ReviewStatus != "PendingReview")
                throw new ConflictException("payable.already_reviewed", "Khoản báo trả này đã được kiểm tra.");

            var now = clock.GetUtcNow();
            var prevStatus = payment.ReviewStatus;
            if (approve)
            {
                var (_, _, _, remaining, _) = await ComputeBalancesAsync(payable, ct);
                var amount = (long)(payment.AmountVnd ?? 0m);
                if (amount > remaining)
                    throw new BusinessRuleException("payable.amount_exceeded",
                        $"Số tiền giao dịch ({amount:N0} đ) vượt quá số nợ còn lại ({remaining:N0} đ).");
                payment.ReviewStatus = "Verified";
            }
            else
            {
                payment.ReviewStatus = "Rejected";
            }

            payment.ReviewedBy = me.UserId;
            payment.ReviewedAt = now;
            payment.ReviewNote = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
            payment.RowVersion++;
            payment.UpdatedAt = now;
            payable.RowVersion++;
            payable.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("supplier_payment", payment.SupplyRecordId, approve ? "verify" : "reject",
                new { status = prevStatus },
                new { status = payment.ReviewStatus, payable.PayableNo, payment.PaymentNo, amountVnd = (long)(payment.AmountVnd ?? 0m), payment.ReviewNote }, ct);

            return payment;
        }, ct, IsolationLevel.Serializable);

        var doc = await db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.RelatedSupplyRecordId == updated.SupplyRecordId, ct);
        var names = await LoadUserNamesAsync([updated.SubmittedBy], updated.ReviewedBy, ct);
        return MapPayment(updated, names, doc);
    }

    public async Task<PayableAdjustmentResponse> CreateAdjustmentAsync(long payableId, CreatePayableAdjustmentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var prePayable = await db.SupplierPayables.AsNoTracking().SingleOrDefaultAsync(p => p.SupplyRecordId == payableId, ct)
                         ?? throw new NotFoundException("payable.not_found", "Không tìm thấy khoản công nợ nhà cung cấp.");
        var preBatch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == prePayable.BatchId, ct);
        await RequirePayableWriterAsync(preBatch, ct);
        if (preBatch.UsesUnifiedPayablePolicy() && req.AdjustmentKind is "CreditNoteReduction" or "PaymentReversal" && !await IsConfirmedAdminAsync(ct))
            throw new ForbiddenException("payable.admin_only", "Chỉ Admin độc lập mới được lập điều chỉnh giảm trừ hoặc đảo ghi nhận cho lô chính sách mới.");

        StoredFile? stored = null;
        string? contentType = null;
        string? sha256 = null;
        long fileSize = 0;
        var now = clock.GetUtcNow();

        try
        {
            if (req.Proof is not null)
            {
                var (bytes, ctType, ext, hash) = await ReadFileAsync(req.Proof, ct);
                contentType = ctType;
                sha256 = hash;
                fileSize = bytes.Length;
                await using var ms = new MemoryStream(bytes, writable: false);
                stored = await files.SaveAsync(ms, $"payable-adj{ext}", ctType, $"supplier-documents/{now:yyyy/MM}", ct);
            }

            var created = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var tracked = await LockPayableAsync(payableId, ct);
                DateOnly? beforeDue = null;
                DateOnly? afterDue = null;

                switch (req.AdjustmentKind)
                {
                    case "DueDateExtension":
                        if (req.AfterDueDate is not { } nextDue || nextDue <= tracked.EffectiveDueDate)
                            throw new BusinessRuleException("payable.invalid_due_extension", "Ngày gia hạn mới phải sau hạn trả hiệu lực hiện tại.");
                        if (stored is null)
                            throw new BusinessRuleException("payable.adjustment_proof_required", "Gia hạn công nợ phải đính kèm bằng chứng thỏa thuận với nhà cung cấp.");
                        beforeDue = tracked.EffectiveDueDate;
                        afterDue = nextDue;
                        break;
                    case "CreditNoteReduction":
                        if (req.AmountVnd is not > 0)
                            throw new BusinessRuleException("payable.invalid_adjustment_amount", "Số tiền giảm trừ phải lớn hơn 0.");
                        var (approvedRed, _, _, _, _) = await ComputeBalancesAsync(tracked, ct);
                        var pendingRed = (long)(await db.PayableAdjustments
                            .Where(a => a.ParentSupplyRecordId == tracked.SupplyRecordId
                                && a.AdjustmentKind == "CreditNoteReduction"
                                && a.ReviewStatus == "PendingReview")
                            .SumAsync(a => a.AmountVnd ?? 0m, ct));
                        var principalCap = (long)tracked.PrincipalAmountVnd;
                        if (approvedRed + pendingRed + req.AmountVnd.Value > principalCap)
                            throw new BusinessRuleException("payable.reduction_exceeds_principal",
                                $"Tổng giảm trừ ({approvedRed + pendingRed + req.AmountVnd.Value:N0} đ) không được vượt nợ gốc của phiếu ({principalCap:N0} đ).");
                        break;
                    case "PaymentReversal":
                        if (req.AmountVnd is not > 0)
                            throw new BusinessRuleException("payable.invalid_adjustment_amount", "Số tiền đảo ghi nhận phải lớn hơn 0.");
                        var (_, verifiedPaid, _, _, _) = await ComputeBalancesAsync(tracked, ct);
                        if (req.AmountVnd > verifiedPaid)
                            throw new BusinessRuleException("payable.reversal_exceeds_verified", "Số tiền đảo ghi nhận không vượt tổng đã xác minh.");
                        if (req.RelatedPaymentId is { } relId)
                        {
                            var relPay = await db.SupplierPayments.AsNoTracking().SingleOrDefaultAsync(
                                p => p.SupplyRecordId == relId && p.ParentSupplyRecordId == tracked.SupplyRecordId && p.ReviewStatus == "Verified", ct);
                            if (relPay is null)
                                throw new NotFoundException("payable.payment_not_found", "Không tìm thấy giao dịch đã xác minh cần điều chỉnh.");
                        }
                        break;
                    case "Dispute":
                        tracked.ReconciliationFlag = "Disputed";
                        break;
                }

                var adj = new PayableAdjustment
                {
                    AdjustmentNo = Codes.New("DC", 10),
                    ParentSupplyRecordId = tracked.SupplyRecordId,
                    RelatedSupplyRecordId = req.RelatedPaymentId,
                    BatchId = tracked.BatchId,
                    SupplierPartyId = tracked.SupplierPartyId,
                    AdjustmentKind = req.AdjustmentKind,
                    AmountVnd = req.AmountVnd,
                    BeforeDueDate = beforeDue,
                    AfterDueDate = afterDue,
                    Reason = req.Reason.Trim(),
                    ReviewStatus = "PendingReview",
                    SubmittedBy = me.UserId,
                    RowVersion = 1,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.PayableAdjustments.Add(adj);
                await db.SaveChangesAsync(ct);

                SupplierDocument? doc = null;
                if (stored is not null && contentType is not null && sha256 is not null)
                {
                    doc = new SupplierDocument
                    {
                        ParentSupplyRecordId = tracked.SupplyRecordId,
                        RelatedSupplyRecordId = adj.SupplyRecordId,
                        BatchId = tracked.BatchId,
                        DocKind = "AdjustmentProof",
                        FileUri = stored.Uri,
                        ContentType = contentType,
                        FileSizeBytes = fileSize,
                        Sha256 = sha256,
                        UploadedBy = me.UserId,
                        Note = $"Chứng từ điều chỉnh {adj.AdjustmentNo}",
                        CreatedAt = now,
                    };
                    db.SupplierDocuments.Add(doc);
                }

                tracked.RowVersion++;
                tracked.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("payable_adjustment", adj.SupplyRecordId, "request", null,
                    new { tracked.PayableNo, adj.AdjustmentNo, adj.AdjustmentKind, amountVnd = (long?)adj.AmountVnd, adj.AfterDueDate, adj.Reason }, ct);
                return (Adj: adj, Doc: doc);
            }, ct, IsolationLevel.Serializable);

            var names = await LoadUserNamesAsync([created.Adj.SubmittedBy], created.Adj.ReviewedBy, ct);
            return MapAdjustment(created.Adj, names, created.Doc);
        }
        catch
        {
            if (stored is not null)
                await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }

    public async Task<AdminPayableAdjustmentPage> ListAdminAdjustmentsAsync(ReviewQueueQuery filter, PageQuery paging, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var status = filter.StatusOrPending;
        var query = db.PayableAdjustments.AsNoTracking();
        if (status != "All") query = query.Where(a => a.ReviewStatus == status);
        query = query.InDays(filter, a => a.CreatedAt);
        foreach (var (word, code) in filter.Words())
        {
            var amount = PagingExtensions.AsAmount(word);
            var lots = db.Batches.Matching(word);
            query = query.Where(a => a.AdjustmentNo.Contains(code) || a.AmountVnd == amount
                || lots.Any(b => b.BatchId == a.BatchId)
                || db.Parties.Any(p => p.PartyId == a.SupplierPartyId && EF.Functions.Collate(p.LegalName, PagingExtensions.NoAccent).Contains(word))
                || db.SupplierPayables.Any(x => x.SupplyRecordId == a.ParentSupplyRecordId && x.PayableNo.Contains(code)));
        }
        var page = await query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.SupplyRecordId).ToPagedAsync(paging, ct);
        var pending = await db.PayableAdjustments.CountAsync(a => a.ReviewStatus == "PendingReview", ct);
        return new AdminPayableAdjustmentPage(await AdjustmentItemsAsync(page.Items, ct), page.Page, page.PageSize, page.Total, pending);
    }

    private async Task<IReadOnlyList<AdminPayableAdjustmentQueueItem>> AdjustmentItemsAsync(IReadOnlyList<PayableAdjustment> items, CancellationToken ct)
    {
        if (items.Count == 0) return [];

        var payableIds = items.Select(a => a.ParentSupplyRecordId).Distinct().ToList();
        var payables = await db.SupplierPayables.AsNoTracking().Where(p => payableIds.Contains(p.SupplyRecordId)).ToDictionaryAsync(p => p.SupplyRecordId, ct);
        var receiptIds = payables.Values.Select(p => p.ParentSupplyRecordId).Distinct().ToList();
        var batchIds = items.Select(a => a.BatchId).Distinct().ToList();
        var supplierIds = items.Select(a => a.SupplierPartyId).Distinct().ToList();
        var submitterIds = items.Select(a => a.SubmittedBy).Distinct().ToList();
        var adjIds = items.Select(a => a.SupplyRecordId).ToList();

        var receiptNos = await db.GoodsReceipts.AsNoTracking().Where(r => receiptIds.Contains(r.SupplyRecordId)).ToDictionaryAsync(r => r.SupplyRecordId, r => r.ReceiptNo, ct);
        var batchCodes = await db.Batches.AsNoTracking().Where(b => batchIds.Contains(b.BatchId)).ToDictionaryAsync(b => b.BatchId, b => b.BatchCode, ct);
        var supplierNames = await db.Parties.AsNoTracking().Where(p => supplierIds.Contains(p.PartyId)).ToDictionaryAsync(p => p.PartyId, p => p.LegalName, ct);
        var userNames = await db.AppUsers.AsNoTracking().Where(u => submitterIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);
        var docs = await db.SupplierDocuments.AsNoTracking()
            .Where(d => d.RelatedSupplyRecordId != null && adjIds.Contains(d.RelatedSupplyRecordId.Value))
            .ToListAsync(ct);
        var docByAdj = docs.GroupBy(d => d.RelatedSupplyRecordId!.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.SupplyRecordId).First());

        return items.Select(a =>
        {
            var pay = payables[a.ParentSupplyRecordId];
            var doc = docByAdj.GetValueOrDefault(a.SupplyRecordId);
            return new AdminPayableAdjustmentQueueItem(
                a.SupplyRecordId,
                a.AdjustmentNo,
                pay.SupplyRecordId,
                pay.PayableNo,
                batchCodes.GetValueOrDefault(a.BatchId, ""),
                receiptNos.GetValueOrDefault(pay.ParentSupplyRecordId, ""),
                a.SupplierPartyId,
                supplierNames.GetValueOrDefault(a.SupplierPartyId, ""),
                a.AdjustmentKind,
                (long?)a.AmountVnd,
                a.BeforeDueDate,
                a.AfterDueDate,
                a.Reason ?? "",
                a.ReviewStatus ?? "PendingReview",
                a.ReviewNote,
                userNames.GetValueOrDefault(a.SubmittedBy, $"#{a.SubmittedBy}"),
                a.RowVersion,
                a.CreatedAt,
                doc?.SupplyRecordId,
                doc is null ? null : $"/api/supplier-documents/{doc.SupplyRecordId}/file");
        }).ToList();
    }

    public async Task<PayableAdjustmentResponse> ReviewAdjustmentAsync(long adjustmentId, ReviewPayableAdjustmentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await RequireAdminAsync(ct);
        var approve = req.Decision == "Approve";
        if (!approve && string.IsNullOrWhiteSpace(req.Note))
            throw new BusinessRuleException("payable.review_note_required", "Vui lòng nhập lý do khi từ chối đề nghị điều chỉnh.");

        var updated = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var adj = await db.PayableAdjustments
                          .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'PayableAdjustment' AND supply_record_id = {adjustmentId}")
                          .SingleOrDefaultAsync(ct)
                      ?? throw new NotFoundException("payable.adjustment_not_found", "Không tìm thấy đề nghị điều chỉnh.");
            var payable = await LockPayableAsync(adj.ParentSupplyRecordId, ct);

            if (adj.SubmittedBy == me.UserId)
                throw new ForbiddenException("payable.self_review_forbidden", "Admin không được tự duyệt đề nghị điều chỉnh do chính mình tạo.");
            if (req.RowVersion is { } expectedVersion && expectedVersion != adj.RowVersion)
                throw new ConflictException("payable.version_conflict", "Bản ghi vừa được cập nhật; vui lòng tải lại.");
            if (adj.ReviewStatus != "PendingReview")
                throw new ConflictException("payable.already_reviewed", "Đề nghị điều chỉnh đã được xử lý trước đó.");

            var now = clock.GetUtcNow();
            var prev = adj.ReviewStatus;
            adj.ReviewStatus = approve ? "Approved" : "Rejected";
            adj.ReviewedBy = me.UserId;
            adj.ReviewedAt = now;
            adj.ReviewNote = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
            adj.RowVersion++;
            adj.UpdatedAt = now;

            if (approve)
            {
                if (adj.AdjustmentKind == "DueDateExtension" && adj.AfterDueDate is { } newDue)
                {
                    payable.EffectiveDueDate = newDue;
                    if (adj.AdjustmentScope == "Group" && payable.RelatedSupplyRecordId is { } groupPoId)
                    {
                        var groupPo = await db.ProcurementOrders.SingleOrDefaultAsync(p => p.SupplyRecordId == groupPoId, ct);
                        if (groupPo is not null)
                        {
                            groupPo.CommonEffectiveDueDate = newDue;
                            groupPo.UpdatedAt = now;
                        }
                        var groupPayables = await db.SupplierPayables
                            .Where(p => p.BatchId == payable.BatchId && p.RelatedSupplyRecordId == groupPoId)
                            .ToListAsync(ct);
                        foreach (var gp in groupPayables)
                        {
                            gp.EffectiveDueDate = newDue;
                            gp.RowVersion++;
                            gp.UpdatedAt = now;
                        }
                    }
                }
                else if (adj.AdjustmentKind == "CreditNoteReduction" && adj.AmountVnd is { } reductionAmt)
                {
                    var (prevReduction, verifiedPaid, _, _, _) = await ComputeBalancesAsync(payable, ct);
                    var nextTotalReduction = prevReduction + (long)reductionAmt;
                    if (nextTotalReduction > (long)payable.PrincipalAmountVnd)
                        throw new BusinessRuleException("payable.reduction_exceeds_principal",
                            $"Tổng giảm trừ ({nextTotalReduction:N0} đ) không được vượt nợ gốc của phiếu ({(long)payable.PrincipalAmountVnd:N0} đ).");

                    var netPayableAfter = Math.Max(0m, payable.PrincipalAmountVnd - nextTotalReduction);
                    var overpaidAfter = Math.Max(0m, verifiedPaid - netPayableAfter);
                    var settlementLocked = await db.Settlements.AnyAsync(s => s.BatchId == payable.BatchId && LockedSettlementStatuses.Contains(s.Status), ct)
                        || await db.Batches.AnyAsync(b => b.BatchId == payable.BatchId && b.Status == "Closed", ct);
                    if (settlementLocked || overpaidAfter > 0m)
                        payable.ReconciliationFlag = "NeedsReconciliation";

                    if (!settlementLocked && payable.CostActualId is { } costActualId)
                    {
                        var costActual = await db.CostActuals.SingleOrDefaultAsync(c => c.CostRecordId == costActualId, ct);
                        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == payable.BatchId, ct);
                        if (costActual is not null && batch.SettlementBasis == "ActualCost")
                        {
                            var beforeCost = (long)costActual.Amount;
                            costActual.Amount = netPayableAfter;
                            await audit.WriteAsync("cost_actual", costActualId, "adjust_seed_credit_note",
                                new { amount = beforeCost }, new { amount = (long)netPayableAfter, adj.AdjustmentNo }, ct);
                        }
                    }
                }
                else if (adj.AdjustmentKind == "PaymentReversal" && adj.AmountVnd is { } revAmt)
                {
                    var (_, verifiedPaid, _, _, _) = await ComputeBalancesAsync(payable, ct);
                    if (revAmt > verifiedPaid)
                        throw new BusinessRuleException("payable.reversal_exceeds_verified", "Số tiền đảo ghi nhận vượt tổng đã xác minh.");
                }
                else if (adj.AdjustmentKind == "Dispute")
                {
                    payable.ReconciliationFlag = "Disputed";
                }
            }
            else if (adj.AdjustmentKind == "Dispute")
            {
                var stillDisputed = await db.PayableAdjustments.AnyAsync(a =>
                    a.ParentSupplyRecordId == payable.SupplyRecordId && a.SupplyRecordId != adj.SupplyRecordId &&
                    a.AdjustmentKind == "Dispute" && (a.ReviewStatus == "PendingReview" || a.ReviewStatus == "Approved"), ct);
                if (!stillDisputed && payable.ReconciliationFlag == "Disputed")
                    payable.ReconciliationFlag = "None";
            }

            payable.RowVersion++;
            payable.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("payable_adjustment", adj.SupplyRecordId, approve ? "approve" : "reject",
                new { status = prev },
                new { status = adj.ReviewStatus, payable.PayableNo, adj.AdjustmentNo, adj.AdjustmentKind, payable.EffectiveDueDate, payable.ReconciliationFlag, adj.ReviewNote }, ct);

            return adj;
        }, ct, IsolationLevel.Serializable);

        var doc = await db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.RelatedSupplyRecordId == updated.SupplyRecordId, ct);
        var names = await LoadUserNamesAsync([updated.SubmittedBy], updated.ReviewedBy, ct);
        return MapAdjustment(updated, names, doc);
    }

    public async Task<(Stream Content, string ContentType)> OpenDocumentFileAsync(long documentId, CancellationToken ct)
    {
        var doc = await db.SupplierDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.SupplyRecordId == documentId, ct)
                  ?? throw new NotFoundException("payable.document_not_found", "Không tìm thấy chứng từ công nợ.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == doc.BatchId, ct);
        await RequirePayableReaderAsync(batch, ct);
        return (await files.OpenReadAsync(doc.FileUri, ct), doc.ContentType);
    }

    private async Task EnsureSeedActualCostInTxAsync(
        SupplierPayable payable,
        Batch batch,
        SupplierDocument? doc,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var cost = await db.StandardCostVersions
            .Where(v => v.BatchId == batch.BatchId && v.Status == "Locked")
            .Include(v => v.StandardCostItems)
            .SingleOrDefaultAsync(ct);
        var seedItem = cost?.StandardCostItems.FirstOrDefault(i => i.Category == "Seed");
        if (seedItem is null)
        {
            if (doc is null && batch.UsesUnifiedPayablePolicy())
                throw new BusinessRuleException("payable.missing_seed_cost_item", "Phiên bản chi phí khoá thiếu dòng Cua đầu vào (Seed) để ghi chi phí thực tế.");
            return;
        }

        var existingActual = await db.CostActuals.SingleOrDefaultAsync(c => c.SourceSupplyRecordId == payable.ParentSupplyRecordId, ct);
        if (existingActual is not null)
        {
            payable.CostActualId = existingActual.CostRecordId;
            return;
        }

        var docRef = doc is not null
            ? $"{payable.PayableNo} · {doc.DocKind}"
            : $"{payable.PayableNo} · {payable.QcMinutesRef ?? $"BB-GR-{payable.ParentSupplyRecordId}"}";
        var note = doc is not null
            ? $"Ghi nhận tự động một lần từ phiếu nghiệm thu & chứng từ {doc.DocKind}"
            : $"Ghi nhận tự động một lần từ biên bản nghiệm thu QC điện tử {payable.QcMinutesRef}";

        var row = new CostActual
        {
            BatchId = batch.BatchId,
            CostItemId = seedItem.CostRecordId,
            Amount = payable.PrincipalAmountVnd,
            DocumentRef = docRef,
            Note = note,
            IncurredOn = TodayVn(payable.CompletedAt ?? now),
            RecordedBy = me.UserId,
            RecordedAt = now,
            SourceSupplyRecordId = payable.ParentSupplyRecordId,
        };
        db.CostActuals.Add(row);
        await db.SaveChangesAsync(ct);
        payable.CostActualId = row.CostRecordId;
    }

    private async Task<List<SupplierPayableSummaryResponse>> BuildSummariesAsync(
        List<SupplierPayable> payables,
        Batch batch,
        int reminderDays,
        CancellationToken ct)
    {
        if (payables.Count == 0) return [];

        var todayVn = TodayVn(clock.GetUtcNow());
        var payableIds = payables.Select(p => p.SupplyRecordId).ToList();
        var receiptIds = payables.Select(p => p.ParentSupplyRecordId).Distinct().ToList();
        var poIds = payables.Where(p => p.RelatedSupplyRecordId != null).Select(p => p.RelatedSupplyRecordId!.Value).Distinct().ToList();
        var supplierIds = payables.Select(p => p.SupplierPartyId).Distinct().ToList();

        var receipts = await db.GoodsReceipts.AsNoTracking()
            .Where(r => receiptIds.Contains(r.SupplyRecordId))
            .Select(r => new { r.SupplyRecordId, r.ReceiptNo, r.SupplyLotId, r.HandoverRef })
            .ToDictionaryAsync(x => x.SupplyRecordId, ct);
        var lotIds = receipts.Values.Select(r => r.SupplyLotId).Distinct().ToList();
        var lots = await db.SupplyLots.AsNoTracking()
            .Where(l => lotIds.Contains(l.SupplyRecordId))
            .Select(l => new { l.SupplyRecordId, l.LotCode, l.OriginRegion, l.OriginNeedsReview })
            .ToDictionaryAsync(x => x.SupplyRecordId, ct);
        var pos = poIds.Count == 0
            ? []
            : await db.ProcurementOrders.AsNoTracking()
                .Where(p => poIds.Contains(p.SupplyRecordId))
                .Select(p => new { p.SupplyRecordId, p.PoNo, p.PlannedUnitPrice, p.AgreementRef, p.PaymentTerms })
                .ToDictionaryAsync(x => x.SupplyRecordId, ct);
        var supplierNames = await db.Parties.AsNoTracking()
            .Where(p => supplierIds.Contains(p.PartyId))
            .ToDictionaryAsync(p => p.PartyId, p => p.LegalName, ct);

        var payments = await db.SupplierPayments.AsNoTracking()
            .Where(p => payableIds.Contains(p.ParentSupplyRecordId))
            .Select(p => new { p.ParentSupplyRecordId, p.AmountVnd, p.ReviewStatus })
            .ToListAsync(ct);
        var adjustments = await db.PayableAdjustments.AsNoTracking()
            .Where(a => payableIds.Contains(a.ParentSupplyRecordId) && a.ReviewStatus == "Approved")
            .Select(a => new { a.ParentSupplyRecordId, a.AdjustmentKind, a.AmountVnd })
            .ToListAsync(ct);
        var docs = await db.SupplierDocuments.AsNoTracking()
            .Where(d => d.ParentSupplyRecordId != null && payableIds.Contains(d.ParentSupplyRecordId.Value))
            .Select(d => new { ParentSupplyRecordId = d.ParentSupplyRecordId!.Value, d.DocKind })
            .ToListAsync(ct);

        return payables.Select(p =>
        {
            var r = receipts.GetValueOrDefault(p.ParentSupplyRecordId);
            var lot = r is not null ? lots.GetValueOrDefault(r.SupplyLotId) : null;
            var po = p.RelatedSupplyRecordId is { } pid ? pos.GetValueOrDefault(pid) : null;
            var pPayments = payments.Where(x => x.ParentSupplyRecordId == p.SupplyRecordId).ToList();
            var pAdjs = adjustments.Where(x => x.ParentSupplyRecordId == p.SupplyRecordId).ToList();
            var pDocs = docs.Where(x => x.ParentSupplyRecordId == p.SupplyRecordId).ToList();

            var rawVerified = (long)pPayments.Where(x => x.ReviewStatus == "Verified").Sum(x => x.AmountVnd ?? 0m);
            var reversals = (long)pAdjs.Where(x => x.AdjustmentKind == "PaymentReversal").Sum(x => x.AmountVnd ?? 0m);
            var verifiedPaid = Math.Max(0L, rawVerified - reversals);
            var approvedReduction = (long)pAdjs.Where(x => x.AdjustmentKind == "CreditNoteReduction").Sum(x => x.AmountVnd ?? 0m);
            var pendingPaid = (long)pPayments.Where(x => x.ReviewStatus == "PendingReview").Sum(x => x.AmountVnd ?? 0m);
            var principal = (long)p.PrincipalAmountVnd;
            var netPayable = Math.Max(0L, principal - approvedReduction);
            var remaining = Math.Max(0L, netPayable - verifiedPaid);
            var overpaid = Math.Max(0L, verifiedPaid - netPayable);
            var reportableRemaining = Math.Max(0L, remaining - pendingPaid);

            var needsReconciliation = overpaid > 0 || p.ReconciliationFlag == "NeedsReconciliation";
            var status = needsReconciliation
                ? "NeedsReconciliation"
                : remaining == 0
                    ? "Paid"
                    : (verifiedPaid > 0 || approvedReduction > 0) ? "Partial" : "Unpaid";
            var isOverdue = p.EffectiveDueDate is { } due && todayVn > due && remaining > 0;
            var isDueSoon = p.EffectiveDueDate is { } dueSoon && !isOverdue && remaining > 0 && todayVn.AddDays(reminderDays) >= dueSoon;
            var hasInternalQcMinutes = !string.IsNullOrWhiteSpace(p.QcMinutesRef);
            var hasHandoverDocs = batch.IsSingleSupplierV2()
                ? pDocs.Any(d => d.DocKind is "HandoverReceipt" or "SupplierConfirmation")
                : (!string.IsNullOrWhiteSpace(r?.HandoverRef)
                    || pDocs.Any(d => d.DocKind is "HandoverReceipt" or "SupplierConfirmation"));
            var hasSufficientIntakeEvidence = batch.UsesUnifiedPayablePolicy() ? hasInternalQcMinutes : hasHandoverDocs;
            var partnerLabel = p.SupplierVerifiedHandover || pDocs.Any(d => d.DocKind == "SupplierConfirmation")
                ? "Có xác nhận từ vựa"
                : hasHandoverDocs ? "Có biên nhận bàn giao (chưa xác nhận đối tác)" : "Chưa đối chiếu với vựa";

            return new SupplierPayableSummaryResponse(
                p.SupplyRecordId,
                p.PayableNo,
                batch.BatchCode,
                po?.PoNo ?? "",
                r?.ReceiptNo ?? "",
                lot?.LotCode ?? "",
                p.SupplierPartyId,
                supplierNames.GetValueOrDefault(p.SupplierPartyId, ""),
                lot?.OriginRegion ?? "",
                lot?.OriginNeedsReview ?? false,
                p.AcceptedCount,
                p.AcceptedWeightExactG ?? 0m,
                (long)p.UnitPrice,
                po?.PlannedUnitPrice is { } pp ? (long)pp : null,
                principal,
                approvedReduction,
                verifiedPaid,
                pendingPaid,
                remaining,
                reportableRemaining,
                p.CreditDays ?? 0,
                p.CompletedAt ?? p.CreatedAt,
                p.OriginalDueDate,
                p.EffectiveDueDate,
                status,
                isOverdue,
                isDueSoon,
                hasHandoverDocs,
                partnerLabel,
                p.SupplierVerifiedHandover,
                overpaid > 0 && p.ReconciliationFlag is null or "None" ? "NeedsReconciliation" : (p.ReconciliationFlag ?? "None"),
                p.CostActualId,
                p.RowVersion,
                po?.AgreementRef,
                po?.PaymentTerms,
                r?.HandoverRef,
                netPayable,
                overpaid,
                remaining == 0 && approvedReduction > 0 && verifiedPaid == 0 && !needsReconciliation,
                p.DueDateStatus,
                hasInternalQcMinutes,
                p.QcMinutesRef,
                hasSufficientIntakeEvidence);
        }).ToList();
    }

    private async Task<(long ApprovedReduction, long VerifiedPaid, long PendingPaid, long Remaining, long ReportableRemaining)> ComputeBalancesAsync(
        SupplierPayable payable,
        CancellationToken ct) => (await ComputeBalancesAsync([payable], ct))[payable.SupplyRecordId];

    private Task<Dictionary<long, (long ApprovedReduction, long VerifiedPaid, long PendingPaid, long Remaining, long ReportableRemaining)>> ComputeBalancesAsync(
        IReadOnlyCollection<SupplierPayable> payables, CancellationToken ct) => ComputeBalancesAsync(db, payables, ct);

    /// <summary>Số dư của nhiều khoản công nợ, chỉ hai truy vấn cho cả danh sách.</summary>
    internal static async Task<Dictionary<long, (long ApprovedReduction, long VerifiedPaid, long PendingPaid, long Remaining, long ReportableRemaining)>> ComputeBalancesAsync(
        AppDbContext db,
        IReadOnlyCollection<SupplierPayable> payables,
        CancellationToken ct)
    {
        if (payables.Count == 0) return [];
        var ids = payables.Select(p => p.SupplyRecordId).ToList();
        var paymentsOf = (await db.SupplierPayments.AsNoTracking()
            .Where(p => ids.Contains(p.ParentSupplyRecordId))
            .Select(p => new { p.ParentSupplyRecordId, p.AmountVnd, p.ReviewStatus })
            .ToListAsync(ct)).ToLookup(p => p.ParentSupplyRecordId);
        var adjustmentsOf = (await db.PayableAdjustments.AsNoTracking()
            .Where(a => ids.Contains(a.ParentSupplyRecordId) && a.ReviewStatus == "Approved")
            .Select(a => new { a.ParentSupplyRecordId, a.AdjustmentKind, a.AmountVnd })
            .ToListAsync(ct)).ToLookup(a => a.ParentSupplyRecordId);

        return payables.ToDictionary(payable => payable.SupplyRecordId, payable =>
        {
            var payments = paymentsOf[payable.SupplyRecordId];
            var adjs = adjustmentsOf[payable.SupplyRecordId];
            var rawVerified = (long)payments.Where(x => x.ReviewStatus == "Verified").Sum(x => x.AmountVnd ?? 0m);
            var reversals = (long)adjs.Where(x => x.AdjustmentKind == "PaymentReversal").Sum(x => x.AmountVnd ?? 0m);
            var verifiedPaid = Math.Max(0L, rawVerified - reversals);
            var approvedReduction = (long)adjs.Where(x => x.AdjustmentKind == "CreditNoteReduction").Sum(x => x.AmountVnd ?? 0m);
            var pendingPaid = (long)payments.Where(x => x.ReviewStatus == "PendingReview").Sum(x => x.AmountVnd ?? 0m);
            var netPayable = Math.Max(0L, (long)payable.PrincipalAmountVnd - approvedReduction);
            var remaining = Math.Max(0L, netPayable - verifiedPaid);
            var reportable = Math.Max(0L, remaining - pendingPaid);
            return (approvedReduction, verifiedPaid, pendingPaid, remaining, reportable);
        });
    }

    internal sealed record OverduePayableItem(
        long PayableId, string PayableNo, DateOnly EffectiveDueDate, long RemainingVnd, long PendingProofVnd, bool HasPendingProof);

    internal sealed record BatchPayableGateSummary(
        int TotalPayables,
        long TotalPrincipalVnd,
        long TotalApprovedReductionVnd,
        long TotalNetPayableVnd,
        long TotalVerifiedPaidVnd,
        long TotalRemainingVnd,
        int OverdueCount,
        long OverdueRemainingVnd,
        int OverdueWithPendingProofCount,
        int PendingCreditNoteCount,
        int PendingExtensionCount,
        int DisputedCount,
        int NeedsReconciliationCount,
        int MissingHandoverDocCount,
        IReadOnlyList<OverduePayableItem> OverdueItems)
    {
        public bool HasBlockingOverdue => OverdueCount > 0;
        public bool HasPendingSeedData => PendingCreditNoteCount > 0 || DisputedCount > 0 || NeedsReconciliationCount > 0;
    }

    /// <summary>
    /// Phép tính công nợ dùng chung cho API công nợ, điều kiện giữ mốc 2 (1A), gửi lệnh chi và quyết toán (4B).
    /// Tính theo từng phiếu riêng lẻ, tuyệt đối không bù chéo giữa phiếu thừa và phiếu thiếu.
    /// </summary>
    internal static async Task<BatchPayableGateSummary> EvaluateBatchPayablesAsync(
        AppDbContext db,
        long batchId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var payables = await db.SupplierPayables.AsNoTracking()
            .Where(p => p.BatchId == batchId)
            .OrderBy(p => p.EffectiveDueDate).ThenBy(p => p.SupplyRecordId)
            .ToListAsync(ct);
        if (payables.Count == 0)
            return new BatchPayableGateSummary(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, []);

        var ids = payables.Select(p => p.SupplyRecordId).ToList();
        var payments = await db.SupplierPayments.AsNoTracking()
            .Where(p => ids.Contains(p.ParentSupplyRecordId))
            .Select(p => new { p.ParentSupplyRecordId, p.AmountVnd, p.ReviewStatus })
            .ToListAsync(ct);
        var adjustments = await db.PayableAdjustments.AsNoTracking()
            .Where(a => ids.Contains(a.ParentSupplyRecordId))
            .Select(a => new { a.ParentSupplyRecordId, a.AdjustmentKind, a.AmountVnd, a.ReviewStatus })
            .ToListAsync(ct);
        var handoverDocPayableIds = (await db.SupplierDocuments.AsNoTracking()
            .Where(d => d.ParentSupplyRecordId != null && ids.Contains(d.ParentSupplyRecordId.Value)
                        && (d.DocKind == "HandoverReceipt" || d.DocKind == "SupplierConfirmation"))
            .Select(d => d.ParentSupplyRecordId!.Value)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();

        var todayVn = TodayVn(now);
        long totalPrincipal = 0, totalReduction = 0, totalNet = 0, totalPaid = 0, totalRemaining = 0, overdueRemaining = 0;
        int overdueCount = 0, overdueWithPending = 0, pendingCreditNotes = 0, pendingExtensions = 0, disputed = 0, needsRecon = 0, missingDocs = 0;
        var overdueItems = new List<OverduePayableItem>();

        foreach (var p in payables)
        {
            var pPayments = payments.Where(x => x.ParentSupplyRecordId == p.SupplyRecordId).ToList();
            var pApprovedAdjs = adjustments.Where(x => x.ParentSupplyRecordId == p.SupplyRecordId && x.ReviewStatus == "Approved").ToList();
            var pPendingAdjs = adjustments.Where(x => x.ParentSupplyRecordId == p.SupplyRecordId && x.ReviewStatus == "PendingReview").ToList();

            var rawVerified = (long)pPayments.Where(x => x.ReviewStatus == "Verified").Sum(x => x.AmountVnd ?? 0m);
            var reversals = (long)pApprovedAdjs.Where(x => x.AdjustmentKind == "PaymentReversal").Sum(x => x.AmountVnd ?? 0m);
            var verifiedPaid = Math.Max(0L, rawVerified - reversals);
            var approvedReduction = (long)pApprovedAdjs.Where(x => x.AdjustmentKind == "CreditNoteReduction").Sum(x => x.AmountVnd ?? 0m);
            var pendingPaid = (long)pPayments.Where(x => x.ReviewStatus == "PendingReview").Sum(x => x.AmountVnd ?? 0m);
            var principal = (long)p.PrincipalAmountVnd;
            var netPayable = Math.Max(0L, principal - approvedReduction);
            var remaining = Math.Max(0L, netPayable - verifiedPaid);
            var overpaid = Math.Max(0L, verifiedPaid - netPayable);

            totalPrincipal += principal;
            totalReduction += approvedReduction;
            totalNet += netPayable;
            totalPaid += verifiedPaid;
            totalRemaining += remaining;

            pendingCreditNotes += pPendingAdjs.Count(x => x.AdjustmentKind == "CreditNoteReduction");
            pendingExtensions += pPendingAdjs.Count(x => x.AdjustmentKind == "DueDateExtension");
            if (p.ReconciliationFlag == "Disputed") disputed++;
            if (overpaid > 0 || p.ReconciliationFlag == "NeedsReconciliation") needsRecon++;
            if (!handoverDocPayableIds.Contains(p.SupplyRecordId) && !(p.PayablePolicyVersion >= 2 && !string.IsNullOrWhiteSpace(p.QcMinutesRef))) missingDocs++;

            if (p.EffectiveDueDate is { } due && todayVn > due && remaining > 0)
            {
                overdueCount++;
                overdueRemaining += remaining;
                var hasPendingProof = pendingPaid > 0;
                if (hasPendingProof) overdueWithPending++;
                overdueItems.Add(new OverduePayableItem(p.SupplyRecordId, p.PayableNo, due, remaining, pendingPaid, hasPendingProof));
            }
        }

        return new BatchPayableGateSummary(
            payables.Count, totalPrincipal, totalReduction, totalNet, totalPaid, totalRemaining,
            overdueCount, overdueRemaining, overdueWithPending, pendingCreditNotes, pendingExtensions,
            disputed, needsRecon, missingDocs, overdueItems);
    }

    private Task<SupplierPayable> LockPayableAsync(long payableId, CancellationToken ct) => db.SupplierPayables
        .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'SupplierPayable' AND supply_record_id = {payableId}")
        .SingleOrDefaultAsync(ct)
        .ContinueWith(t => t.Result ?? throw new NotFoundException("payable.not_found", "Không tìm thấy khoản công nợ nhà cung cấp."), ct);

    private async Task<(SupplierPaymentResponse Payment, bool Replay)> ResolveIdempotentPaymentAsync(
        SupplierPayment existing,
        ReportSupplierPaymentRequest req,
        string? cleanRef,
        CancellationToken ct)
    {
        EnsureIdempotentMatch(existing, req, cleanRef);
        var doc = await db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.RelatedSupplyRecordId == existing.SupplyRecordId, ct);
        var names = await LoadUserNamesAsync([existing.SubmittedBy], existing.ReviewedBy, ct);
        return (MapPayment(existing, names, doc), true);
    }

    private static void EnsureIdempotentMatch(SupplierPayment existing, ReportSupplierPaymentRequest req, string? cleanRef)
    {
        if ((long)(existing.AmountVnd ?? 0m) != req.AmountVnd
            || !string.Equals(existing.PaymentMethod, req.PaymentMethod, StringComparison.Ordinal)
            || !string.Equals(existing.PaymentReference, cleanRef, StringComparison.Ordinal)
            || Math.Abs((existing.PaidAt - req.PaidAt).TotalSeconds) > 5)
        {
            throw new ConflictException("payable.idempotency_conflict", "Khóa chống gửi lặp đã được dùng cho giao dịch khác.");
        }
    }

    private async Task RequirePayableReaderAsync(Batch batch, CancellationToken ct)
    {
        if (await IsConfirmedAdminAsync(ct)) return;
        if (await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId && m.User.Status == "Active", ct)
            && (me.OperatorId is null || me.OperatorId == batch.OperatorId))
            return;
        throw new ForbiddenException("payable.access_denied", "Chỉ chủ trại của Lô hoặc Admin mới được xem công nợ nhà cung cấp.");
    }

    private async Task RequirePayableWriterAsync(Batch batch, CancellationToken ct)
    {
        if (await IsConfirmedAdminAsync(ct)) return;
        await RequireOwnerOnlyAsync(batch, ct);
    }

    private async Task RequireOwnerOnlyAsync(Batch batch, CancellationToken ct)
    {
        var isOwner = await db.OperatorMembers.AnyAsync(
            m => m.UserId == me.UserId && m.OperatorId == batch.OperatorId && m.MemberRole == "Owner" && m.User.Status == "Active", ct);
        if (!isOwner || (me.OperatorId is { } claimed && claimed != batch.OperatorId))
            throw new ForbiddenException("payable.owner_only", "Chỉ chủ hộ nuôi vận hành Lô mới được ghi nhận thanh toán hoặc chứng từ.");
    }

    private async Task RequireAdminAsync(CancellationToken ct)
    {
        if (!await IsConfirmedAdminAsync(ct))
            throw new ForbiddenException("payable.admin_only", "Chỉ Admin độc lập mới được thực hiện thao tác duyệt công nợ.");
    }

    private async Task<bool> IsConfirmedAdminAsync(CancellationToken ct)
        => me.IsInRole(Roles.PlatformAdmin) && await db.AppUserRoles.AnyAsync(r => r.UserId == me.UserId && r.RoleCode == Roles.PlatformAdmin, ct);

    private async Task<int> GetReminderDaysAsync(CancellationToken ct)
    {
        try { return await parameters.GetIntAsync(ParamKeys.SupplierPayableReminderDays, null, ct); }
        catch { return 2; }
    }

    private async Task<Dictionary<long, string>> LoadUserNamesAsync(IEnumerable<long> first, long? extra, CancellationToken ct)
    {
        var ids = first.Concat(extra is { } e ? [e] : []).Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<long, string>()
            : await db.AppUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);
    }

    private Task<(byte[] Bytes, string ContentType, string Extension, string Sha256)> ReadFileAsync(IFormFile file, CancellationToken ct)
        => ReadDocumentFileAsync(images, file, ct);

    internal static async Task<(byte[] Bytes, string ContentType, string Extension, string Sha256)> ReadDocumentFileAsync(
        EvidenceImageProcessor images,
        IFormFile file,
        CancellationToken ct)
    {
        if (!string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            var image = await images.ReadAsync(file, ct);
            return (image.Bytes, image.ContentType, image.Extension, image.Sha256);
        }

        if (file.Length is <= 0 or > MaxPdfBytes)
            throw new AppException(400, "payable.invalid_pdf", "Tệp PDF phải có dung lượng từ 1 byte đến 5 MB.");

        var bytes = new byte[(int)file.Length];
        await using var input = file.OpenReadStream();
        try { await input.ReadExactlyAsync(bytes, ct); }
        catch (EndOfStreamException) { throw new AppException(400, "payable.invalid_pdf", "Tệp PDF chưa đầy đủ."); }

        var end = bytes.Length;
        while (end > 0 && bytes[end - 1] is 0 or 9 or 10 or 12 or 13 or 32) end--;
        if (!bytes.AsSpan().StartsWith("%PDF-"u8) || !bytes.AsSpan(0, end).EndsWith("%%EOF"u8))
            throw new AppException(400, "payable.invalid_pdf", "Tệp đã chọn không phải PDF hợp lệ.");

        return (bytes, "application/pdf", ".pdf", Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    private static string ProofKindLabel(string? proofKind) => proofKind switch
    {
        "SupplierSignedConfirmation" => "Xác nhận trực tiếp từ vựa",
        "OperatorCashReceipt" => "Biên nhận tiền mặt của trại (vựa chưa xác nhận trực tiếp)",
        _ => "Chứng từ ngân hàng của trại (vựa chưa xác nhận trực tiếp)",
    };

    private static SupplierPaymentResponse MapPayment(SupplierPayment p, Dictionary<long, string> names, SupplierDocument? doc) => new(
        p.SupplyRecordId,
        p.PaymentNo,
        (long)(p.AmountVnd ?? 0m),
        p.PaidAt,
        p.PaymentMethod,
        p.PaymentReference,
        p.ProofKind ?? "OperatorBankSlip",
        ProofKindLabel(p.ProofKind),
        p.IsOperatorAdvance,
        p.ReviewStatus ?? "PendingReview",
        p.ReviewNote,
        p.SubmittedBy,
        names.GetValueOrDefault(p.SubmittedBy, $"#{p.SubmittedBy}"),
        p.ReviewedBy,
        p.ReviewedBy is { } rb ? names.GetValueOrDefault(rb, $"#{rb}") : null,
        p.ReviewedAt,
        p.RowVersion,
        p.CreatedAt,
        doc?.SupplyRecordId,
        doc is null ? null : $"/api/supplier-documents/{doc.SupplyRecordId}/file",
        p.Note,
        p.PaymentReportId);

    private static PayableAdjustmentResponse MapAdjustment(PayableAdjustment a, Dictionary<long, string> names, SupplierDocument? doc) => new(
        a.SupplyRecordId,
        a.AdjustmentNo,
        a.AdjustmentKind,
        (long?)a.AmountVnd,
        a.BeforeDueDate,
        a.AfterDueDate,
        a.Reason ?? "",
        a.ReviewStatus ?? "PendingReview",
        a.ReviewNote,
        a.SubmittedBy,
        names.GetValueOrDefault(a.SubmittedBy, $"#{a.SubmittedBy}"),
        a.ReviewedBy,
        a.ReviewedBy is { } rb ? names.GetValueOrDefault(rb, $"#{rb}") : null,
        a.ReviewedAt,
        a.RowVersion,
        a.CreatedAt,
        doc?.SupplyRecordId,
        doc is null ? null : $"/api/supplier-documents/{doc.SupplyRecordId}/file");
}
