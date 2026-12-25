using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

public sealed partial class SupplierPayableService
{
    private async Task<string> BuildQcMinutesSnapshotAsync(
        GoodsReceipt receipt,
        SupplyLot lot,
        ProcurementOrder po,
        Batch batch,
        decimal exactWeightG,
        long principalVnd,
        DateTimeOffset completedAt,
        CancellationToken ct)
    {
        var inspections = await db.QcInspections.AsNoTracking()
            .Where(i => i.GoodsReceiptId == receipt.SupplyRecordId && i.InspectionKind == "Incoming")
            .OrderBy(i => i.InspectedAt).ThenBy(i => i.QcRecordId)
            .ToListAsync(ct);

        var actualQcUserId = receipt.QcUserId ?? inspections.OrderByDescending(i => i.InspectedAt).Select(i => (long?)i.InspectorId).FirstOrDefault();
        string? actualQcName = null;
        if (actualQcUserId is { } qid)
            actualQcName = await db.AppUsers.AsNoTracking().Where(u => u.UserId == qid).Select(u => u.FullName).SingleOrDefaultAsync(ct);

        var supplierName = await db.Parties.AsNoTracking().Where(p => p.PartyId == po.SupplierPartyId).Select(p => p.LegalName).SingleOrDefaultAsync(ct);
        var crabIds = inspections.Where(i => i.CrabUnitId != null).Select(i => i.CrabUnitId!.Value).Distinct().ToList();
        var crabCodes = crabIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.CrabUnits.AsNoTracking().Where(c => crabIds.Contains(c.CrabUnitId)).ToDictionaryAsync(c => c.CrabUnitId, c => c.CrabCode, ct);

        var snapshot = new
        {
            minutesRef = $"BB-{receipt.ReceiptNo}",
            version = 1,
            batchCode = batch.BatchCode,
            poNo = po.PoNo,
            receiptNo = receipt.ReceiptNo,
            lotCode = lot.LotCode,
            supplierPartyId = po.SupplierPartyId,
            supplierName,
            inspectionMode = receipt.InspectionMode,
            completedAt,
            qcUserId = actualQcUserId,
            qcUserName = actualQcName,
            acceptedCount = receipt.AcceptedCount,
            rejectedCount = receipt.RejectedCount,
            exactWeightG = decimal.Round(exactWeightG, 1, MidpointRounding.AwayFromZero),
            unitPricePerKg = (long)po.UnitPrice,
            principalVnd,
            isReplacementDelivery = receipt.IsReplacementDelivery,
            handoverRef = receipt.HandoverRef,
            units = inspections.Select(i => new
            {
                inspectionNo = i.InspectionNo,
                crabCode = i.CrabUnitId is { } cid ? crabCodes.GetValueOrDefault(cid) : null,
                conclusion = i.Conclusion,
                weightG = i.WeightG,
                tareWeightG = i.TareWeightG,
                weightSource = i.WeightSource,
                rejectReason = i.RejectReason,
                inspectedAt = i.InspectedAt,
            }).ToList(),
        };
        return JsonSerializer.Serialize(snapshot);
    }

    /// <summary>
    /// Khi hoàn tất nghiệm thu đầu vào cả lô V2 (đủ số con được cấp vốn, không còn GR đang kiểm/chờ xác minh/gắn cờ),
    /// chốt đúng một lần ngày đến hạn chung theo giờ Việt Nam UTC+7 + CreditDays.
    /// </summary>
    internal async Task<bool> TryLockGroupDueDateInTxAsync(ProcurementOrder po, Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (!batch.UsesUnifiedPayablePolicy()) return false;
        if (po.DueDateStatus is "Locked" or "ShortCloseLocked") return false;

        var funded = batch.FundedQuantity ?? batch.SeedQuantity;
        if (funded <= 0) return false;

        var officialAccepted = await db.CrabUnits
            .CountAsync(c => c.BatchId == batch.BatchId && c.ReplacesCrabUnitId == null
                             && c.InventoryStatus != "PendingVerification" && c.InventoryStatus != "Returned", ct);
        var openReceipts = await db.GoodsReceipts
            .CountAsync(r => r.BatchId == batch.BatchId
                             && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);

        if (officialAccepted > funded)
        {
            var excessPayables = await db.SupplierPayables
                .Where(p => p.BatchId == batch.BatchId && p.RelatedSupplyRecordId == po.SupplyRecordId)
                .ToListAsync(ct);
            foreach (var p in excessPayables)
            {
                p.ReconciliationFlag = "NeedsReconciliation";
                p.RowVersion++;
                p.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            return false;
        }

        if (officialAccepted != funded || openReceipts > 0) return false;

        var creditDays = po.CreditDays ?? batch.SupplierCreditDays ?? 7;
        var commonDue = TodayVn(now).AddDays(creditDays);
        po.DueDateStatus = "Locked";
        po.IntakeFinalizedAt = now;
        po.CommonOriginalDueDate = commonDue;
        po.CommonEffectiveDueDate = commonDue;
        po.UpdatedAt = now;

        var groupPayables = await db.SupplierPayables
            .Where(p => p.BatchId == batch.BatchId && p.RelatedSupplyRecordId == po.SupplyRecordId)
            .ToListAsync(ct);
        foreach (var p in groupPayables)
        {
            p.DueDateStatus = "Locked";
            p.IntakeFinalizedAt = now;
            p.OriginalDueDate ??= commonDue;
            p.EffectiveDueDate ??= commonDue;
            p.RowVersion++;
            p.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync("procurement_order", po.SupplyRecordId, "lock_common_due_date", null,
            new { batch.BatchCode, po.PoNo, creditDays, commonDue, payableCount = groupPayables.Count, intakeFinalizedAt = now }, ct);
        return true;
    }

    public async Task<object> AdminShortClosePoAsync(string poNo, AdminShortClosePoRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await RequireAdminAsync(ct);

        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct);
            if (!batch.UsesUnifiedPayablePolicy())
                throw new BusinessRuleException("payable.policy_not_unified", "Chốt kết thúc nhận thiếu chỉ áp dụng cho lô chính sách công nợ mới.");
            if (po.DueDateStatus is "Locked" or "ShortCloseLocked")
                throw new ConflictException("payable.due_already_locked", "Nhóm công nợ đã chốt ngày đến hạn chung trước đó.");

            var openGrs = await db.GoodsReceipts.CountAsync(r => r.BatchId == batch.BatchId
                && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
            if (openGrs > 0)
                throw new BusinessRuleException("sourcing.open_receipts_exist", "Còn phiếu nhận đang kiểm/chờ xác minh/gắn cờ; phải xử lý xong trước khi chốt kết thúc nhận thiếu.");

            var groupPayables = await db.SupplierPayables
                .Where(p => p.BatchId == batch.BatchId && p.RelatedSupplyRecordId == po.SupplyRecordId)
                .ToListAsync(ct);
            if (groupPayables.Count == 0)
                throw new BusinessRuleException("payable.no_accepted_crabs", "Chưa có cua đạt chính thức nào để chốt hạn công nợ.");

            var now = clock.GetUtcNow();
            var creditDays = po.CreditDays ?? batch.SupplierCreditDays ?? 7;
            var commonDue = TodayVn(now).AddDays(creditDays);

            po.DueDateStatus = "ShortCloseLocked";
            po.IntakeFinalizedAt = now;
            po.CommonOriginalDueDate = commonDue;
            po.CommonEffectiveDueDate = commonDue;
            po.ShortCloseReason = req.Reason.Trim();
            po.ShortCloseApprovedBy = me.UserId;
            po.ShortCloseApprovedAt = now;
            po.UpdatedAt = now;

            foreach (var p in groupPayables)
            {
                p.DueDateStatus = "ShortCloseLocked";
                p.IntakeFinalizedAt = now;
                p.OriginalDueDate ??= commonDue;
                p.EffectiveDueDate ??= commonDue;
                p.RowVersion++;
                p.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "short_close_lock_due_date", null,
                new { batch.BatchCode, po.PoNo, commonDue, creditDays, reason = po.ShortCloseReason, payableCount = groupPayables.Count }, ct);

            return new { po.PoNo, po.DueDateStatus, commonOriginalDueDate = commonDue, commonEffectiveDueDate = commonDue, payableCount = groupPayables.Count };
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<(SupplierPaymentReportResponse Report, bool Replay)> ReportGroupPaymentAsync(
        string batchCode,
        ReportGroupSupplierPaymentRequest req,
        string? headerIdempotencyKey,
        CancellationToken ct)
    {
        BatchService.Validate(req);
        var idempotencyKey = string.IsNullOrWhiteSpace(headerIdempotencyKey) ? req.IdempotencyKey?.Trim() : headerIdempotencyKey.Trim();
        if (idempotencyKey is { Length: > 80 })
            throw new BusinessRuleException("payable.invalid_idempotency_key", "Khóa chống gửi lặp tối đa 80 ký tự.");

        var preBatch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                       ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        if (!preBatch.UsesUnifiedPayablePolicy())
            throw new BusinessRuleException("payable.policy_not_unified", "Báo trả tổng chỉ áp dụng cho lô chính sách công nợ mới.");
        await RequireOwnerOnlyAsync(preBatch, ct);

        var (bytes, contentType, extension, sha256) = await ReadFileAsync(req.Proof!, ct);
        var now = clock.GetUtcNow();
        if (req.PaidAt == default || req.PaidAt > now.AddMinutes(5))
            throw new BusinessRuleException("payable.invalid_paid_at", "Ngày giờ thực trả không hợp lệ hoặc ở tương lai.");

        var proofKind = string.IsNullOrWhiteSpace(req.ProofKind)
            ? (req.PaymentMethod == "Cash" ? "OperatorCashReceipt" : "OperatorBankSlip")
            : req.ProofKind!;
        var cleanRef = string.IsNullOrWhiteSpace(req.PaymentReference) ? null : req.PaymentReference.Trim();
        var fingerprint = ComputeRequestFingerprint(req.AmountVnd, req.PaidAt, req.PaymentMethod, cleanRef, sha256);

        StoredFile? stored = null;
        try
        {
            if (!string.IsNullOrEmpty(idempotencyKey))
            {
                var earlyDup = await db.SupplierPaymentReports.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.BatchId == preBatch.BatchId && r.IdempotencyKey == idempotencyKey, ct);
                if (earlyDup is not null)
                {
                    if (!string.Equals(earlyDup.RequestFingerprint, fingerprint, StringComparison.Ordinal))
                        throw new ConflictException("payable.idempotency_conflict", "Khóa chống gửi lặp đã được dùng cho giao dịch khác.");
                    return (await BuildReportResponseAsync(earlyDup, preBatch.BatchCode, ct), true);
                }
            }

            await using (var stream = new MemoryStream(bytes, writable: false))
                stored = await files.SaveAsync(stream, $"supplier-report{extension}", contentType, $"supplier-documents/{now:yyyy/MM}", ct);

            var outcome = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var po = await db.ProcurementOrders
                    .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND batch_id = {preBatch.BatchId} AND status <> 'Cancelled'")
                    .OrderByDescending(p => p.SupplyRecordId)
                    .FirstOrDefaultAsync(ct)
                    ?? throw new BusinessRuleException("payable.no_group_po", "Lô chưa có đơn mua nguồn hợp lệ.");

                var payables = await db.SupplierPayables
                    .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'SupplierPayable' AND batch_id = {preBatch.BatchId} AND supplier_party_id = {po.SupplierPartyId}")
                    .OrderBy(p => p.SupplyRecordId)
                    .ToListAsync(ct);
                if (payables.Count == 0)
                    throw new BusinessRuleException("payable.no_payables", "Chưa phát sinh khoản công nợ nào để báo trả.");

                if (!string.IsNullOrEmpty(idempotencyKey))
                {
                    var existing = await db.SupplierPaymentReports
                        .FirstOrDefaultAsync(r => r.BatchId == preBatch.BatchId && r.SupplierPartyId == po.SupplierPartyId && r.IdempotencyKey == idempotencyKey, ct);
                    if (existing is not null)
                    {
                        if (!string.Equals(existing.RequestFingerprint, fingerprint, StringComparison.Ordinal))
                            throw new ConflictException("payable.idempotency_conflict", "Khóa chống gửi lặp đã được dùng cho giao dịch khác.");
                        return (Report: existing, Replay: true);
                    }
                }

                // Chống tái sử dụng chứng từ giữa báo trả tổng và API báo trả lẻ cũ.
                var dupProof = await (
                    from d in db.SupplierDocuments.AsNoTracking()
                    join r in db.SupplierPaymentReports.AsNoTracking() on d.RelatedSupplyRecordId equals r.SupplyRecordId
                    where d.Sha256 == sha256 && d.DocKind == "PaymentProof" && r.ReviewStatus != "Rejected"
                    select r.PaymentNo
                ).FirstOrDefaultAsync(ct)
                ?? await (
                    from d in db.SupplierDocuments.AsNoTracking()
                    join p in db.SupplierPayments.AsNoTracking() on d.RelatedSupplyRecordId equals p.SupplyRecordId
                    where d.Sha256 == sha256 && d.DocKind == "PaymentProof" && p.ReviewStatus != "Rejected"
                    select p.PaymentNo
                ).FirstOrDefaultAsync(ct);
                if (dupProof is not null)
                    throw new ConflictException("payable.duplicate_proof",
                        $"Chứng từ thanh toán này đã gắn với giao dịch {dupProof}; không được dùng lại cùng một tệp.");

                var heldDisputed = 0L;
                var candidates = new List<(SupplierPayable Payable, long Reportable)>();
                foreach (var p in payables)
                {
                    var (_, _, _, remaining, reportable) = await ComputeBalancesAsync(p, ct);
                    if (p.ReconciliationFlag is "Disputed" or "NeedsReconciliation")
                    {
                        heldDisputed += remaining;
                        continue;
                    }
                    if (reportable > 0)
                        candidates.Add((p, reportable));
                }

                var eligibleTotal = candidates.Sum(x => x.Reportable);
                if (preBatch.PaysSupplierDirectly() && (await DirectSupplierPay.EvaluateAsync(db, preBatch, ct)).PlatformDue is > 0 and var platformDue)
                {
                    eligibleTotal = Math.Max(0L, eligibleTotal - platformDue);
                    if (req.AmountVnd > eligibleTotal)
                        throw new BusinessRuleException("payable.platform_pays_supplier", eligibleTotal == 0
                            ? $"CrabShare trả {platformDue:N0} đ tiền cua thẳng cho nhà cung cấp. Bạn không phải trả khoản này."
                            : $"CrabShare trả {platformDue:N0} đ tiền cua thẳng cho nhà cung cấp. Bạn chỉ trả phần vượt ngân sách {eligibleTotal:N0} đ.");
                }
                if (req.AmountVnd > eligibleTotal)
                {
                    var heldNote = heldDisputed > 0 ? $" (đang giữ {heldDisputed:N0} đ do tranh chấp/đối soát)" : "";
                    throw new BusinessRuleException("payable.amount_exceeded",
                        $"Số tiền báo trả ({req.AmountVnd:N0} đ) vượt quá tổng có thể báo ({eligibleTotal:N0} đ){heldNote}.");
                }

                // Ưu tiên hạn hiệu lực gần nhất (chưa chốt xếp cuối), sau đó thời điểm hoàn tất GR rồi ID tăng dần.
                var ordered = candidates
                    .OrderBy(x => x.Payable.EffectiveDueDate.HasValue ? 0 : 1)
                    .ThenBy(x => x.Payable.EffectiveDueDate)
                    .ThenBy(x => x.Payable.CompletedAt ?? x.Payable.CreatedAt)
                    .ThenBy(x => x.Payable.SupplyRecordId)
                    .ToList();

                var report = new SupplierPaymentReport
                {
                    PaymentNo = Codes.New("BTT", 9),
                    ParentSupplyRecordId = po.SupplyRecordId,
                    BatchId = preBatch.BatchId,
                    SupplierPartyId = po.SupplierPartyId,
                    AmountVnd = req.AmountVnd,
                    PaidAt = req.PaidAt,
                    PaymentMethod = req.PaymentMethod,
                    PaymentReference = cleanRef,
                    IdempotencyKey = idempotencyKey,
                    RequestFingerprint = fingerprint,
                    ProofKind = proofKind,
                    IsOperatorAdvance = req.IsOperatorAdvance,
                    ReviewStatus = "PendingReview",
                    SubmittedBy = me.UserId,
                    Note = req.Note?.Trim(),
                    RowVersion = 1,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.SupplierPaymentReports.Add(report);
                await db.SaveChangesAsync(ct);

                var doc = new SupplierDocument
                {
                    ParentSupplyRecordId = report.SupplyRecordId,
                    RelatedSupplyRecordId = report.SupplyRecordId,
                    BatchId = preBatch.BatchId,
                    SupplierPartyId = po.SupplierPartyId,
                    DocKind = "PaymentProof",
                    FileUri = stored.Uri,
                    ContentType = contentType,
                    FileSizeBytes = bytes.Length,
                    Sha256 = sha256,
                    UploadedBy = me.UserId,
                    Note = $"Chứng từ báo trả tổng {report.PaymentNo}",
                    CreatedAt = now,
                };
                db.SupplierDocuments.Add(doc);

                var left = req.AmountVnd;
                var allocSummary = new List<object>();
                foreach (var (p, reportable) in ordered)
                {
                    if (left <= 0) break;
                    var alloc = Math.Min(left, reportable);
                    if (alloc <= 0) continue;
                    var child = new SupplierPayment
                    {
                        PaymentNo = Codes.New("TT", 10),
                        ParentSupplyRecordId = p.SupplyRecordId,
                        PaymentReportId = report.SupplyRecordId,
                        BatchId = preBatch.BatchId,
                        SupplierPartyId = p.SupplierPartyId,
                        AmountVnd = alloc,
                        PaidAt = req.PaidAt,
                        PaymentMethod = req.PaymentMethod,
                        PaymentReference = cleanRef,
                        ProofKind = proofKind,
                        IsOperatorAdvance = req.IsOperatorAdvance,
                        ReviewStatus = "PendingReview",
                        SubmittedBy = me.UserId,
                        Note = req.Note?.Trim(),
                        RowVersion = 1,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    db.SupplierPayments.Add(child);
                    p.RowVersion++;
                    p.UpdatedAt = now;
                    left -= alloc;
                    allocSummary.Add(new { p.PayableNo, amountVnd = alloc });
                }
                if (left != 0)
                    throw new BusinessRuleException("payable.allocation_mismatch", "Không thể phân bổ chính xác toàn bộ số tiền khai báo.");

                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("supplier_payment_report", report.SupplyRecordId, "report_group", null,
                    new { preBatch.BatchCode, report.PaymentNo, amountVnd = req.AmountVnd, docSha256 = sha256, allocations = allocSummary }, ct);
                return (Report: report, Replay: false);
            }, ct, IsolationLevel.Serializable);

            if (outcome.Replay && stored is not null)
                await files.DeleteAsync(stored.Uri, CancellationToken.None);

            return (await BuildReportResponseAsync(outcome.Report, preBatch.BatchCode, ct), outcome.Replay);
        }
        catch
        {
            if (stored is not null)
                await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }

    public async Task<SupplierPaymentReportResponse> ReviewPaymentReportAsync(long reportId, ReviewSupplierPaymentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await RequireAdminAsync(ct);
        var approve = req.Decision is "Verify" or "Approve";
        if (!approve && string.IsNullOrWhiteSpace(req.Note))
            throw new BusinessRuleException("payable.review_note_required", "Vui lòng nhập lý do khi từ chối chứng từ báo trả tổng.");

        var updated = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var report = await db.SupplierPaymentReports
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'SupplierPaymentReport' AND supply_record_id = {reportId}")
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("payable.payment_report_not_found", "Không tìm thấy báo trả tổng.");

            if (report.SubmittedBy == me.UserId)
                throw new ForbiddenException("payable.self_review_forbidden", "Admin không được tự duyệt chứng từ do chính mình nộp.");
            if (req.RowVersion is { } expectedVersion && expectedVersion != report.RowVersion)
                throw new ConflictException("payable.version_conflict", "Báo trả vừa được cập nhật; vui lòng tải lại trước khi duyệt.");
            if (report.ReviewStatus != "PendingReview")
                throw new ConflictException("payable.already_reviewed", "Báo trả tổng này đã được kiểm tra.");

            var children = await db.SupplierPayments
                .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'SupplierPayment' AND payment_report_id = {reportId}")
                .OrderBy(c => c.ParentSupplyRecordId).ThenBy(c => c.SupplyRecordId)
                .ToListAsync(ct);

            var payableIds = children.Select(c => c.ParentSupplyRecordId).Distinct().OrderBy(x => x).ToList();
            var lockedPayables = new Dictionary<long, SupplierPayable>();
            foreach (var pid in payableIds)
                lockedPayables[pid] = await LockPayableAsync(pid, ct);

            var now = clock.GetUtcNow();
            if (approve)
            {
                foreach (var child in children)
                {
                    var payable = lockedPayables[child.ParentSupplyRecordId];
                    var (_, _, _, remaining, _) = await ComputeBalancesAsync(payable, ct);
                    var alloc = (long)(child.AmountVnd ?? 0m);
                    if (alloc > remaining)
                        throw new ConflictException("payable.allocation_stale_needs_reconciliation",
                            $"Số phân bổ ({alloc:N0} đ) trên phiếu {payable.PayableNo} vượt dư nợ hiện tại ({remaining:N0} đ) do có điều chỉnh sau khi gửi; dừng duyệt để đối soát.");
                }
            }

            var newStatus = approve ? "Verified" : "Rejected";
            var prev = report.ReviewStatus;
            report.ReviewStatus = newStatus;
            report.ReviewedBy = me.UserId;
            report.ReviewedAt = now;
            report.ReviewNote = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
            report.RowVersion++;
            report.UpdatedAt = now;

            foreach (var child in children)
            {
                child.ReviewStatus = newStatus;
                child.ReviewedBy = me.UserId;
                child.ReviewedAt = now;
                child.ReviewNote = report.ReviewNote;
                child.RowVersion++;
                child.UpdatedAt = now;
                var payable = lockedPayables[child.ParentSupplyRecordId];
                payable.RowVersion++;
                payable.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync("supplier_payment_report", report.SupplyRecordId, approve ? "verify_group" : "reject_group",
                new { status = prev },
                new { status = newStatus, report.PaymentNo, amountVnd = (long)report.AmountVnd, childCount = children.Count, report.ReviewNote }, ct);
            return report;
        }, ct, IsolationLevel.Serializable);

        var batchCode = await db.Batches.AsNoTracking().Where(b => b.BatchId == updated.BatchId).Select(b => b.BatchCode).SingleAsync(ct);
        return await BuildReportResponseAsync(updated, batchCode, ct);
    }

    public async Task<PayableAdjustmentResponse> CreateGroupRequestAsync(string batchCode, GroupPayableRequestDto req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        if (!batch.UsesUnifiedPayablePolicy())
            throw new BusinessRuleException("payable.policy_not_unified", "Yêu cầu nhóm chỉ áp dụng cho lô chính sách công nợ mới.");
        await RequireOwnerOnlyAsync(batch, ct);

        var po = await db.ProcurementOrders.AsNoTracking()
            .Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled")
            .OrderByDescending(p => p.SupplyRecordId)
            .FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("payable.no_group_po", "Lô chưa có đơn mua nguồn hợp lệ.");
        var anchorPayable = await db.SupplierPayables.AsNoTracking()
            .Where(p => p.BatchId == batch.BatchId && p.RelatedSupplyRecordId == po.SupplyRecordId)
            .OrderBy(p => p.SupplyRecordId)
            .FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("payable.no_payables", "Chưa phát sinh khoản công nợ nào để gửi yêu cầu.");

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
                stored = await files.SaveAsync(ms, $"payable-group-req{ext}", ctType, $"supplier-documents/{now:yyyy/MM}", ct);
            }

            var created = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                DateOnly? beforeDue = null;
                DateOnly? afterDue = null;
                string kind;

                if (req.RequestKind == "GroupDueDateExtension")
                {
                    if (po.DueDateStatus is not ("Locked" or "ShortCloseLocked") || po.CommonEffectiveDueDate is not { } currentDue)
                        throw new BusinessRuleException("payable.due_not_locked", "Nhóm công nợ chưa chốt hạn chung nên chưa cần xin gia hạn.");
                    if (req.AfterDueDate is not { } nextDue || nextDue <= currentDue)
                        throw new BusinessRuleException("payable.invalid_due_extension", "Ngày gia hạn mới phải sau hạn chung hiện hành.");
                    if (stored is null)
                        throw new BusinessRuleException("payable.adjustment_proof_required", "Xin gia hạn nhóm phải đính kèm bằng chứng vựa đồng ý.");
                    beforeDue = currentDue;
                    afterDue = nextDue;
                    kind = "DueDateExtension";
                }
                else
                {
                    kind = "Dispute";
                }

                var adj = new PayableAdjustment
                {
                    AdjustmentNo = Codes.New("DC", 10),
                    ParentSupplyRecordId = anchorPayable.SupplyRecordId,
                    BatchId = batch.BatchId,
                    SupplierPartyId = po.SupplierPartyId,
                    AdjustmentKind = kind,
                    AdjustmentScope = "Group",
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
                        ParentSupplyRecordId = anchorPayable.SupplyRecordId,
                        RelatedSupplyRecordId = adj.SupplyRecordId,
                        BatchId = batch.BatchId,
                        SupplierPartyId = po.SupplierPartyId,
                        DocKind = "AdjustmentProof",
                        FileUri = stored.Uri,
                        ContentType = contentType,
                        FileSizeBytes = fileSize,
                        Sha256 = sha256,
                        UploadedBy = me.UserId,
                        Note = $"Chứng từ yêu cầu nhóm {adj.AdjustmentNo}",
                        CreatedAt = now,
                    };
                    db.SupplierDocuments.Add(doc);
                    await db.SaveChangesAsync(ct);
                }

                await audit.WriteAsync("payable_adjustment", adj.SupplyRecordId, "request_group", null,
                    new { batch.BatchCode, adj.AdjustmentNo, adj.AdjustmentKind, adj.AdjustmentScope, adj.BeforeDueDate, adj.AfterDueDate, adj.Reason }, ct);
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

    private async Task<IReadOnlyList<SupplierPaymentReportResponse>> ListReportsForBatchAsync(Batch batch, CancellationToken ct)
    {
        var reports = await db.SupplierPaymentReports.AsNoTracking()
            .Where(r => r.BatchId == batch.BatchId)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.SupplyRecordId)
            .ToListAsync(ct);
        if (reports.Count == 0) return [];
        var list = new List<SupplierPaymentReportResponse>();
        foreach (var r in reports)
            list.Add(await BuildReportResponseAsync(r, batch.BatchCode, ct));
        return list;
    }

    private async Task<SupplierPaymentReportResponse> BuildReportResponseAsync(SupplierPaymentReport report, string batchCode, CancellationToken ct)
    {
        var children = await db.SupplierPayments.AsNoTracking()
            .Where(p => p.PaymentReportId == report.SupplyRecordId)
            .OrderBy(p => p.SupplyRecordId)
            .ToListAsync(ct);
        var payableIds = children.Select(c => c.ParentSupplyRecordId).Distinct().ToList();
        var payables = payableIds.Count == 0 ? new Dictionary<long, SupplierPayable>() : await db.SupplierPayables.AsNoTracking()
            .Where(p => payableIds.Contains(p.SupplyRecordId))
            .ToDictionaryAsync(p => p.SupplyRecordId, ct);
        var receiptIds = payables.Values.Select(p => p.ParentSupplyRecordId).Distinct().ToList();
        var receiptNos = receiptIds.Count == 0 ? [] : await db.GoodsReceipts.AsNoTracking()
            .Where(r => receiptIds.Contains(r.SupplyRecordId))
            .ToDictionaryAsync(r => r.SupplyRecordId, r => r.ReceiptNo, ct);
        var supplierName = await db.Parties.AsNoTracking().Where(p => p.PartyId == report.SupplierPartyId).Select(p => p.LegalName).SingleOrDefaultAsync(ct) ?? "";
        var doc = await db.SupplierDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.RelatedSupplyRecordId == report.SupplyRecordId, ct);
        var names = await LoadUserNamesAsync([report.SubmittedBy], report.ReviewedBy, ct);
        var allocs = children.Select(c =>
        {
            var p = payables.GetValueOrDefault(c.ParentSupplyRecordId);
            return new PaymentAllocationItem(c.SupplyRecordId, c.ParentSupplyRecordId, p?.PayableNo ?? "",
                p is not null ? receiptNos.GetValueOrDefault(p.ParentSupplyRecordId, "") : "", (long)(c.AmountVnd ?? 0m));
        }).ToList();

        return new SupplierPaymentReportResponse(
            report.SupplyRecordId,
            report.PaymentNo,
            batchCode,
            report.SupplierPartyId,
            supplierName,
            (long)report.AmountVnd,
            report.PaidAt,
            report.PaymentMethod,
            report.PaymentReference,
            report.ProofKind ?? "OperatorBankSlip",
            ProofKindLabel(report.ProofKind),
            report.IsOperatorAdvance,
            report.ReviewStatus,
            report.ReviewNote,
            report.SubmittedBy,
            names.GetValueOrDefault(report.SubmittedBy, $"#{report.SubmittedBy}"),
            report.ReviewedBy,
            report.ReviewedBy is { } rb ? names.GetValueOrDefault(rb, $"#{rb}") : null,
            report.ReviewedAt,
            report.RowVersion,
            report.CreatedAt,
            doc?.SupplyRecordId,
            doc is null ? null : $"/api/supplier-documents/{doc.SupplyRecordId}/file",
            report.Note,
            allocs);
    }

    private static string ComputeRequestFingerprint(long amountVnd, DateTimeOffset paidAt, string method, string? paymentRef, string proofSha256)
    {
        var raw = $"{amountVnd}|{paidAt.ToUnixTimeSeconds()}|{method}|{paymentRef ?? ""}|{proofSha256}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }
}
