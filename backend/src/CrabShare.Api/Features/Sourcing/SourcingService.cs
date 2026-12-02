using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Grading;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>
/// WF-05 nguồn hàng và kiểm đầu vào (BR-098…103): đơn mua nguồn, lô nguồn và phiếu nhận hàng, Nhân viên kiểm phẩm được phân ngẫu nhiên
/// kiểm từng con, con đạt được ghi là CrabUnit có mã cua nội bộ và sự kiện tồn Received.
/// </summary>
public sealed partial class SourcingService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    PartyDirectory parties, QcAssignmentService qc, IDataProtectionProvider protection, IHostEnvironment environment,
    IConfiguration config, IWorkflowEmailNotifier? emailNotifier = null)
{
    private static readonly string[] SourcingStatuses = ["Sourcing", "InProduction", "Harvesting", "Selling"];

    // ---------- đơn mua nguồn ----------
    public async Task<ProcurementOrderResponse> CreateOrderAsync(string code, ProcurementOrderRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var poNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await access.OperateAsync(code, ct, lockRow: true);
            // BR-098: lô P chỉ mua sau khi Lô mở; lô T, A sau khi được duyệt.
            if (!SourcingStatuses.Contains(batch.Status))
                throw new BusinessRuleException("sourcing.batch_not_open", "Chỉ mua nguồn khi Lô đã mở (lô P) hoặc đã được duyệt (lô T, A).");
            if (!await db.Parties.AnyAsync(p => p.PartyId == req.SupplierPartyId && p.VerificationStatus == "Verified", ct) ||
                !await parties.HasActiveRoleAsync(req.SupplierPartyId, PartnerRoleTypes.Supplier, ct))
                throw new BusinessRuleException("sourcing.supplier_invalid", "Nhà cung cấp phải đã xác minh và có vai trò nhà cung cấp đang hoạt động (BR-016).");
            var ordered = await db.ProcurementOrders.Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled").SumAsync(p => (int?)p.Quantity, ct) ?? 0;
            var cap = (batch.FundedQuantity ?? batch.SeedQuantity) + await MaxRestockAsync(batch, ct);
            if (ordered + req.Quantity > cap)
                throw new BusinessRuleException("sourcing.exceeds_funded",
                    $"Tổng số con mua không vượt số con được cấp vốn cộng số con thả bù tối đa ({cap} con) (BR-098, BR-121).");
            var now = clock.GetUtcNow();
            var po = new ProcurementOrder
            {
                PoNo = Codes.New("PO", 10), BatchId = batch.BatchId, SupplierPartyId = req.SupplierPartyId, OrderedOn = req.OrderedOn,
                AgreedSpec = req.AgreedSpec.Trim(), Quantity = req.Quantity, UnitPrice = req.UnitPrice, Status = "Ordered",
                CreatedBy = me.UserId, CreatedAt = now, UpdatedAt = now,
            };
            db.ProcurementOrders.Add(po);
            await db.SaveChangesAsync(ct);
            await parties.AddParticipantAsync(batch.BatchId, req.SupplierPartyId, ParticipantRoles.Supplier, ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "create", null,
                new { po.PoNo, batch.BatchCode, po.SupplierPartyId, po.Quantity, unitPrice = req.UnitPrice }, ct);
            return po.PoNo;
        }, ct, IsolationLevel.Serializable);
        return await OrderAsync(poNo, ct);
    }

    /// <summary>BR-121: số con thả bù tối đa = dự phòng hao hụt ÷ đơn giá cua đầu vào trong Chi phí chuẩn.</summary>
    public async Task<int> MaxRestockAsync(Batch batch, CancellationToken ct)
    {
        var items = await db.StandardCostItems.Where(i => i.CostVersion.BatchId == batch.BatchId && i.CostVersion.Status == "Locked")
            .Select(i => new { i.Category, i.Quantity, i.UnitPrice, i.CostBearer }).ToListAsync(ct);
        var reserve = items.Where(i => i.Category == "MortalityReserve" && i.CostBearer is null or "Batch").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var seed = items.Where(i => i.Category == "Seed").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var seedPerCrab = batch.SeedQuantity > 0 ? seed / batch.SeedQuantity : 0;
        return seedPerCrab > 0 ? (int)(reserve / seedPerCrab) : 0;
    }

    // ---------- phiếu nhận hàng ----------
    public async Task<GoodsReceiptResponse> CreateReceiptAsync(string poNo, GoodsReceiptRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var created = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders.SingleOrDefaultAsync(p => p.PoNo == poNo, ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
            if (req.SiteId is { } siteId)
            {
                var ownParty = await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
                if (!await db.PartySites.AnyAsync(s => s.PartyRecordId == siteId && (s.PartyId == ownParty || s.PartyId == batch.ExecutorPartyId) &&
                        (s.SiteType == "Farm" || s.SiteType == "QcStation" || s.SiteType == "Warehouse"), ct))
                    throw new NotFoundException("sourcing.site_not_found", "Địa điểm nhận không thuộc đơn vị thực hiện.");
            }
            var now = clock.GetUtcNow();
            var lotCode = string.IsNullOrWhiteSpace(req.LotCode) ? Codes.New("LN", 10) : req.LotCode.Trim().ToUpperInvariant();
            if (await db.SupplyLots.AnyAsync(l => l.LotCode == lotCode, ct))
                throw new ConflictException("sourcing.lot_code_taken", "Mã lô nguồn đã dùng.");
            var lot = new SupplyLot
            {
                LotCode = lotCode, ProcurementOrderId = po.SupplyRecordId, BatchId = batch.BatchId, OriginRegion = req.OriginRegion.Trim(),
                HarvestedOn = req.HarvestedOn, DeclaredSpecies = req.DeclaredSpecies.Trim(), DeclaredCount = req.DeclaredCount,
                DeclaredWeightKg = req.DeclaredWeightKg, TraceStatus = "Declared", CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync(ct);
            var receipt = new GoodsReceipt
            {
                ReceiptNo = Codes.New("GR", 10), SupplyLotId = lot.SupplyRecordId, BatchId = batch.BatchId, SiteId = req.SiteId,
                ReceivedAt = req.ReceivedAt ?? now, ReceivedBy = me.UserId, Status = "Inspecting", Note = req.Note?.Trim(), CreatedAt = now,
            };
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync(ct);
            // BR-017: phân ngẫu nhiên Nhân viên kiểm phẩm cho buổi kiểm đầu vào.
            var (assignment, qcCreated) = await qc.AssignWithStatusAsync(QcAssignmentKinds.IncomingInspection, batch.BatchId, "GoodsReceipt", receipt.SupplyRecordId, null, ct);
            receipt.QcUserId = assignment.QcUserId;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "create", null,
                new { receipt.ReceiptNo, po.PoNo, lot.LotCode, lot.DeclaredCount, lot.DeclaredWeightKg, receipt.QcUserId }, ct);
            return (receipt.ReceiptNo, assignment.QcUserId, qcCreated, batch.BatchCode, lot.DeclaredCount);
        }, ct);
        if (emailNotifier is not null && created.qcCreated)
            await emailNotifier.NotifyQcAssignedAsync(created.QcUserId, QcAssignmentKinds.IncomingInspection, created.BatchCode,
                $"Phiếu nhận {created.ReceiptNo}", $"Số con khai báo: {created.DeclaredCount:N0} con", ct);
        return await ReceiptAsync(created.ReceiptNo, ct);
    }

    /// <summary>BR-101: Nhân viên kiểm phẩm được phân kiểm từng con; con không đạt không vào tồn và ghi vào phiếu nhận.</summary>
    public async Task<InspectionResponse> InspectAsync(string receiptNo, IncomingInspectionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts.FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            await qc.RequireAssignedAsync(me.UserId, QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
            if (receipt.Status != "Inspecting")
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var batch = await db.Batches.SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            if (receipt.AcceptedCount + receipt.RejectedCount >= lot.DeclaredCount)
                throw new BusinessRuleException("sourcing.receipt_full", "Đã kiểm đủ số con khai báo của lô nguồn.");
            var now = clock.GetUtcNow();
            var assessment = await db.IncomingGradeAiAssessments.SingleOrDefaultAsync(a => a.ReceiptId == receipt.SupplyRecordId
                && a.CrabNumber == receipt.AcceptedCount + receipt.RejectedCount + 1 && a.Status != "Cancelled", ct);
            var useAssessment = !string.IsNullOrWhiteSpace(req.AssessmentSessionNo);
            if (useAssessment && (assessment is not { Status: "Ready", InspectionId: null, WeightG: not null }
                || assessment.SessionNo != req.AssessmentSessionNo))
                throw new ConflictException("sourcing.gradeai_not_ready", "Lượt GradeAI này chưa sẵn sàng hoặc thuộc con khác.");
            if (!useAssessment && assessment is { Status: "Open" or "Received" })
                throw new ConflictException("sourcing.gradeai_in_progress", "Hủy lượt GradeAI đang chạy trước khi dùng cân ngoài.");
            var reviewedGrade = useAssessment ? ReviewGrade(assessment!, req, batch.CrabType) : null;
            var reading = req.WeightReadingToken is { Length: > 0 } token ? ReadWeightTicket(token, receipt, now) : null;
            var weight = (useAssessment ? assessment!.WeightG : null) ?? reading?.WeightG ?? req.WeightG
                ?? throw new BusinessRuleException("sourcing.weight_required", "Lấy số cân GradeAI hoặc nhập khối lượng từ cân ngoài.");
            var reasons = new List<string>();
            if (!req.SpeciesOk) reasons.Add("sai loài");
            if (!MatchesCrabType(batch.CrabType, req.Sex, req.Maturity)) reasons.Add("giới tính hoặc độ trưởng thành không đúng loại cua của Lô");
            if (!req.Alive) reasons.Add("chết");
            if (!req.Healthy) reasons.Add("yếu");
            if (!req.TwoClaws) reasons.Add("thiếu càng");
            if (!req.FoodSafe) reasons.Add("dấu hiệu mất an toàn thực phẩm");
            if (useAssessment && req.AssessmentDecision == "Reject") reasons.Add(req.AssessmentReason!.Trim());
            if (useAssessment && req.AssessmentDecision != "Reject" && reasons.Count > 0)
                throw new BusinessRuleException("sourcing.gradeai_reject_required", "Có điều kiện không đạt. Chọn Từ chối để ghi kết quả.");
            var accepted = reasons.Count == 0;
            CrabUnit? unit = null;
            if (accepted)
            {
                unit = new CrabUnit
                {
                    CrabCode = Codes.New("CU", 8), BatchId = batch.BatchId, SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
                    Species = req.Species.Trim(), Sex = req.Sex ?? "Unknown", Maturity = req.Maturity ?? "Unknown",
                    ReceivedWeightG = weight, Condition = "Healthy",
                    InventoryStatus = "Received", ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
                };
                db.CrabUnits.Add(unit);
                await db.SaveChangesAsync(ct);
                db.InventoryEvents.Add(new InventoryEvent
                {
                    CrabUnitId = unit.CrabUnitId, BatchId = batch.BatchId, EventType = "Received", OccurredAt = now, WeightG = weight,
                    Reason = $"Phiếu nhận {receipt.ReceiptNo}", Source = "Qc", SiteId = receipt.SiteId, ActorId = me.UserId, CreatedAt = now,
                });
                receipt.AcceptedCount++;
                receipt.AcceptedWeightG += (long)decimal.Round(weight);
            }
            else
            {
                receipt.RejectedCount++;
            }
            var inspection = new QcInspection
            {
                InspectionNo = Codes.New("QC", 10), InspectionKind = "Incoming", BatchId = batch.BatchId, GoodsReceiptId = receipt.SupplyRecordId,
                CrabUnitId = unit?.CrabUnitId, InspectorId = me.UserId, InspectedAt = now, Species = req.Species.Trim(), Sex = req.Sex ?? "Unknown",
                Maturity = req.Maturity ?? "Unknown", SpeciesOk = req.SpeciesOk, Alive = req.Alive, Healthy = req.Healthy, TwoClaws = req.TwoClaws,
                FoodSafe = req.FoodSafe, WeightG = weight, SensoryResult = req.Note?.Trim(),
                Conclusion = accepted ? "Accepted" : "Rejected", RejectReason = accepted ? null : "Không đạt: " + string.Join(", ", reasons),
                CreatedAt = now,
            };
            db.QcInspections.Add(inspection);
            await db.SaveChangesAsync(ct);
            if (useAssessment)
            {
                assessment!.InspectionId = inspection.QcRecordId;
                assessment.ReviewAction = req.AssessmentDecision;
                assessment.ReviewedGrade = reviewedGrade;
                assessment.RoeAssessment = req.RoeAssessment;
                assessment.ReviewReason = req.AssessmentReason?.Trim();
                await db.SaveChangesAsync(ct);
            }
            else if (assessment is not null && !assessment.IsDemo)
            {
                assessment.Status = "Cancelled";
                await db.SaveChangesAsync(ct);
            }
            if (reading is not null)
                await audit.WriteAsync("qc_inspection", inspection.QcRecordId, "capture_weight", null,
                    new { receipt.ReceiptNo, reading.StationCode, reading.IsDemo, reading.CapturedAt, WeightG = weight }, ct);
            return new InspectionResponse(inspection.InspectionNo, inspection.Conclusion, inspection.RejectReason, unit?.CrabCode, weight);
        }, ct, IsolationLevel.Serializable);
    }

    private static string? ReviewGrade(IncomingGradeAiAssessment assessment, IncomingInspectionRequest req, string crabType)
    {
        if (req.AssessmentDecision is ("Reject" or "Regrade") && string.IsNullOrWhiteSpace(req.AssessmentReason))
            throw new BusinessRuleException("sourcing.gradeai_reason_required", "Ghi lý do khi từ chối hoặc chọn hạng thủ công.");
        if (req.AssessmentDecision == "Reject") return null;
        var grade = req.AssessmentDecision switch
        {
            "Approve" => assessment.ProposedGrade,
            "Regrade" => req.ManualGrade,
            _ => null,
        };
        if (!GradeLabels.IsGrade(grade))
            throw new BusinessRuleException("sourcing.gradeai_grade_required", "Chọn hạng cua trước khi duyệt.");
        if (req.AssessmentDecision == "Approve" && HoldReasons.Parse(assessment.HoldReasons).Any(r =>
            r is HoldReasons.CaliperRequired or HoldReasons.ImageQuality or HoldReasons.LowConfidence))
            throw new BusinessRuleException("sourcing.gradeai_regrade_required", "Ảnh hoặc số đo cần kiểm lại. Hãy dùng Phân hạng lại.");
        if (RoeAssessments.IsRequiredFor(crabType) && !RoeAssessments.IsValid(req.RoeAssessment))
            throw new BusinessRuleException("sourcing.gradeai_roe_required", "Chọn mức gạch trước khi ghi kết quả.");
        if (RoeAssessments.MaxAllowedGrade(crabType, req.RoeAssessment) is { } limit &&
            GradeLabels.GradeRank(grade) > GradeLabels.GradeRank(limit))
            throw new BusinessRuleException("sourcing.gradeai_roe_limit", "Mức gạch đã chọn yêu cầu hạng thấp hơn. Chọn Phân hạng lại.");
        return grade;
    }

    /// <summary>BR-028: giới tính và độ trưởng thành khớp loại cua của Lô (cua gạch, cua gạch dầu, cua cái non là cua cái).</summary>
    internal static bool MatchesCrabType(string crabType, string? sex, string? maturity) => crabType switch
    {
        "RoeCrab" or "OilRoeCrab" => (sex is null or "Unknown" or "Female") && (maturity is null or "Unknown" or "Mature"),
        "YoungFemaleCrab" => (sex is null or "Unknown" or "Female") && (maturity is null or "Unknown" or "Immature"),
        _ => true,
    };

    public async Task<GoodsReceiptResponse> CompleteReceiptAsync(string receiptNo, CancellationToken ct)
    {
        var completed = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts.SingleOrDefaultAsync(r => r.ReceiptNo == receiptNo, ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            await qc.RequireAssignedAsync(me.UserId, QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
            if (receipt.Status != "Inspecting")
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");
            if (receipt.AcceptedCount + receipt.RejectedCount == 0)
                throw new BusinessRuleException("sourcing.receipt_empty", "Chưa kiểm con nào.");
            var now = clock.GetUtcNow();
            receipt.Status = "Completed";
            receipt.CompletedAt = now;
            await db.IncomingGradeAiAssessments.Where(a => a.ReceiptId == receipt.SupplyRecordId && a.InspectionId == null
                && a.Status != "Cancelled").ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, "Cancelled"), ct);
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);
            await db.SaveChangesAsync(ct);
            var accepted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId)).SumAsync(r => r.AcceptedCount, ct);
            po.Status = accepted >= po.Quantity ? "Received" : "PartiallyReceived";
            po.UpdatedAt = now;
            await qc.CompleteAsync(QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "complete", new { status = "Inspecting" },
                new { receipt.Status, receipt.AcceptedCount, receipt.RejectedCount, receipt.AcceptedWeightG, poStatus = po.Status }, ct);
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            return (batch.OperatorId, batch.BatchCode, receipt.AcceptedCount, receipt.RejectedCount, receipt.AcceptedWeightG);
        }, ct);
        if (emailNotifier is not null)
            await emailNotifier.NotifyIncomingInspectionCompletedAsync(completed.OperatorId, completed.BatchCode, receiptNo,
                completed.AcceptedCount, completed.RejectedCount, completed.AcceptedWeightG, ct);
        return await ReceiptAsync(receiptNo, ct);
    }

    // ---------- đọc ----------
    public async Task<ProcurementOrderResponse> OrderAsync(string poNo, CancellationToken ct)
    {
        var po = await db.ProcurementOrders.AsNoTracking().SingleOrDefaultAsync(p => p.PoNo == poNo, ct)
                 ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == po.BatchId, ct);
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        return await OrderResponseAsync(po, batch.BatchCode, ct);
    }

    public async Task<IReadOnlyList<ProcurementOrderResponse>> OrdersAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var result = new List<ProcurementOrderResponse>();
        foreach (var po in await db.ProcurementOrders.AsNoTracking().Where(p => p.BatchId == batch.BatchId).OrderBy(p => p.SupplyRecordId).ToListAsync(ct))
            result.Add(await OrderResponseAsync(po, code, ct));
        return result;
    }

    public async Task<IReadOnlyList<GoodsReceiptResponse>> ReceiptsAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var nos = await db.GoodsReceipts.AsNoTracking().Where(r => r.BatchId == batch.BatchId).OrderBy(r => r.SupplyRecordId).Select(r => r.ReceiptNo).ToListAsync(ct);
        var result = new List<GoodsReceiptResponse>();
        foreach (var no in nos) result.Add(await ReceiptAsync(no, ct));
        return result;
    }

    public async Task<GoodsReceiptResponse> ReceiptAsync(string receiptNo, CancellationToken ct)
    {
        var r = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.ReceiptNo == receiptNo, ct)
                ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        var lot = await db.SupplyLots.AsNoTracking().SingleAsync(l => l.SupplyRecordId == r.SupplyLotId, ct);
        var poNo = await db.ProcurementOrders.Where(p => p.SupplyRecordId == lot.ProcurementOrderId).Select(p => p.PoNo).SingleAsync(ct);
        return new GoodsReceiptResponse(r.ReceiptNo, poNo, lot.LotCode, lot.OriginRegion, lot.HarvestedOn, lot.DeclaredCount, lot.DeclaredWeightKg,
            r.ReceivedAt, r.Status, r.AcceptedCount, r.RejectedCount, r.AcceptedWeightG, r.QcUserId, r.CompletedAt);
    }

    public async Task<IReadOnlyList<InspectionResponse>> InspectionsAsync(string receiptNo, CancellationToken ct)
    {
        var r = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.ReceiptNo == receiptNo, ct)
                ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == r.BatchId, ct);
        await access.RequireOperatorOrAdminReadAsync(batch, ct);

        var inspections = await db.QcInspections.AsNoTracking()
            .Where(i => i.GoodsReceiptId == r.SupplyRecordId && i.InspectionKind == "Incoming")
            .OrderBy(i => i.InspectedAt).ThenBy(i => i.QcRecordId)
            .ToListAsync(ct);

        if (inspections.Count == 0)
        {
            var seededUnits = await db.CrabUnits.AsNoTracking()
                .Where(u => u.GoodsReceiptId == r.SupplyRecordId)
                .OrderBy(u => u.CrabUnitId)
                .ToListAsync(ct);
            return seededUnits
                .Select(u => new InspectionResponse(u.CrabCode, "Accepted", null, u.CrabCode, u.ReceivedWeightG))
                .ToList();
        }

        var codes = await db.CrabUnits.AsNoTracking()
            .Where(u => u.GoodsReceiptId == r.SupplyRecordId)
            .ToDictionaryAsync(u => u.CrabUnitId, u => u.CrabCode, ct);

        return inspections.Select(i => new InspectionResponse(
            i.InspectionNo,
            i.Conclusion,
            i.RejectReason,
            i.CrabUnitId is { } id && codes.TryGetValue(id, out var code) ? code : null,
            i.WeightG ?? 0m)).ToList();
    }

    private async Task<ProcurementOrderResponse> OrderResponseAsync(ProcurementOrder po, string batchCode, CancellationToken ct)
    {
        var supplier = await db.Parties.AsNoTracking().Where(p => p.PartyId == po.SupplierPartyId).Select(p => p.LegalName).SingleAsync(ct);
        var received = await db.GoodsReceipts.Where(r => db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
            .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
        return new ProcurementOrderResponse(po.PoNo, batchCode, po.SupplierPartyId, supplier, po.OrderedOn, po.AgreedSpec, po.Quantity, (long)po.UnitPrice,
            po.Status, received);
    }
}
