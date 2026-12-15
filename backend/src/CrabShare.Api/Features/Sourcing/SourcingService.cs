using System.Data;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Evidence;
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
/// kiểm từng con, con đạt được ghi là CrabUnit có mã cua nội bộ và sự kiện tồn Received; hỗ trợ kiểm đầu vào từ xa cho phiếu nhỏ lẻ/bổ sung.
/// </summary>
public sealed partial class SourcingService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access,
    PartyDirectory parties, QcAssignmentService qc, IDataProtectionProvider protection, IHostEnvironment environment,
    IConfiguration config, PlatformParameters parameters, IAlertRaiser alerts, EvidenceImageReader evidenceImages,
    IWorkflowEmailNotifier? emailNotifier = null)
{
    private static readonly string[] SourcingStatuses = ["Sourcing", "InProduction", "Harvesting", "Selling"];
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static DateOnly TodayVn(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(VietnamOffset).DateTime);

    private async Task<long> ResolvePlannedSeedPricePerKgAsync(Batch batch, CancellationToken ct)
    {
        var items = await db.StandardCostItems
            .Where(i => i.CostVersion.BatchId == batch.BatchId && i.CostVersion.Status == "Locked" && i.Category == "Seed")
            .Select(i => new { i.Quantity, i.Unit, i.UnitPrice })
            .ToListAsync(ct);
        var kgItem = items.FirstOrDefault(i => string.Equals(i.Unit.Trim(), "kg", StringComparison.OrdinalIgnoreCase) && i.UnitPrice > 0);
        if (kgItem is not null)
            return (long)decimal.Round(kgItem.UnitPrice, 0, MidpointRounding.AwayFromZero);
        var seedTotal = items.Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var seedPerCrab = batch.SeedQuantity > 0 ? (decimal)seedTotal / batch.SeedQuantity : 0m;
        if (seedPerCrab > 0m && batch.ExpectedAvgWeightG is > 0)
            return (long)decimal.Round(seedPerCrab * 1000m / batch.ExpectedAvgWeightG.Value, 0, MidpointRounding.AwayFromZero);
        return 0L;
    }

    private async Task<int> CommittedOrderedAsync(long batchId, CancellationToken ct)
    {
        var orders = await db.ProcurementOrders
            .Where(p => p.BatchId == batchId && p.Status != "Cancelled")
            .Select(p => new { p.SupplyRecordId, p.Quantity, p.Status })
            .ToListAsync(ct);
        if (orders.Count == 0) return 0;
        var receivedIds = orders.Where(o => o.Status == "Received").Select(o => o.SupplyRecordId).ToList();
        var acceptedByPo = receivedIds.Count == 0
            ? new Dictionary<long, int>()
            : await (
                from r in db.GoodsReceipts
                join l in db.SupplyLots on r.SupplyLotId equals l.SupplyRecordId
                where r.Status != "Cancelled" && receivedIds.Contains(l.ProcurementOrderId)
                group r.AcceptedCount by l.ProcurementOrderId into g
                select new { PoId = g.Key, Accepted = g.Sum() }
            ).ToDictionaryAsync(x => x.PoId, x => x.Accepted, ct);
        return orders.Sum(o => o.Status == "Received" ? acceptedByPo.GetValueOrDefault(o.SupplyRecordId) : o.Quantity);
    }

    private static void RequireSourcingBatchOpen(Batch batch, bool isRestock, DateTimeOffset now)
    {
        if (batch.HasHolding)
        {
            if (batch.Status is not ("Sourcing" or "InProduction"))
                throw new BusinessRuleException("sourcing.batch_not_open",
                    "Lô có lưu nuôi chỉ mua và nhận cua trong giai đoạn Đang mua nguồn hoặc Đang lưu nuôi.");
            if (isRestock && batch.StockedAt is { } stocked && now > stocked.AddDays(batch.RestockCutoffDays))
                throw new BusinessRuleException("sourcing.restock_cutoff",
                    $"Đã quá hạn thả bù {batch.RestockCutoffDays} ngày kể từ ngày thả; không thể mua hoặc nhận thêm cua thả bù.");
            return;
        }
        if (!SourcingStatuses.Contains(batch.Status))
            throw new BusinessRuleException("sourcing.batch_not_open",
                "Chỉ mua và nhận cua khi Lô đang mở bán hoặc đang mua nguồn.");
    }

    internal async Task<(decimal MinG, decimal MaxG)> ResolveIncomingWeightRangeAsync(Batch batch, CancellationToken ct)
    {
        var seedItems = await db.StandardCostItems
            .Where(i => i.CostVersion.BatchId == batch.BatchId && i.CostVersion.Status == "Locked" && i.Category == "Seed")
            .Select(i => new { i.Quantity, i.Unit })
            .ToListAsync(ct);
        var kgItem = seedItems.FirstOrDefault(i => string.Equals(i.Unit.Trim(), "kg", StringComparison.OrdinalIgnoreCase) && i.Quantity > 0);
        decimal minG;
        if (kgItem is not null && batch.SeedQuantity > 0)
        {
            var plannedInputG = kgItem.Quantity * 1000m / batch.SeedQuantity;
            minG = Math.Max(80m, decimal.Round(plannedInputG * 0.70m, 0, MidpointRounding.AwayFromZero));
        }
        else if (batch.ExpectedAvgWeightG is > 0)
        {
            minG = Math.Max(80m, decimal.Round(batch.ExpectedAvgWeightG.Value * (batch.HasHolding ? 0.50m : 0.65m), 0, MidpointRounding.AwayFromZero));
        }
        else
        {
            minG = 80m;
        }
        var maxG = batch.ExpectedAvgWeightG is > 0 ? Math.Max(1500m, batch.ExpectedAvgWeightG.Value * 2m) : 1500m;
        return (minG, maxG);
    }

    // ---------- đơn mua nguồn ----------
    public async Task<ProcurementOrderResponse> CreateOrderAsync(string code, ProcurementOrderRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var poNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await access.OperateAsync(code, ct, lockRow: true);
            var now = clock.GetUtcNow();
            if (!await db.Parties.AnyAsync(p => p.PartyId == req.SupplierPartyId && p.VerificationStatus == "Verified", ct) ||
                !await parties.HasActiveRoleAsync(req.SupplierPartyId, PartnerRoleTypes.Supplier, ct))
                throw new BusinessRuleException("sourcing.supplier_invalid", "Nhà cung cấp phải đã xác minh và có vai trò nhà cung cấp đang hoạt động (BR-016).");
            var ordered = await CommittedOrderedAsync(batch.BatchId, ct);
            var funded = batch.FundedQuantity ?? batch.SeedQuantity;
            RequireSourcingBatchOpen(batch, ordered + req.Quantity > funded, now);
            var maxRestock = await MaxRestockAsync(batch, ct);
            var cap = funded + maxRestock;
            if (ordered + req.Quantity > cap)
                throw new BusinessRuleException("sourcing.exceeds_funded",
                    $"Tổng số con mua không vượt số con được cấp vốn cộng số con thả bù tối đa ({cap} con) (BR-098, BR-121).");
            var todayVn = TodayVn(now);
            var orderedOn = req.OrderedOn == default ? todayVn : req.OrderedOn;
            if (orderedOn > todayVn)
                throw new BusinessRuleException("sourcing.ordered_in_future", "Ngày đặt không được ở tương lai.");
            if (orderedOn < todayVn.AddDays(-30))
                throw new BusinessRuleException("sourcing.ordered_too_old", "Ngày đặt không được quá 30 ngày trước.");
            if (req.ExpectedDeliveryDate is { } expectedDelivery)
            {
                if (expectedDelivery < orderedOn)
                    throw new BusinessRuleException("sourcing.expected_delivery_before_order", "Ngày giao dự kiến không được trước ngày đặt.");
                if (expectedDelivery > orderedOn.AddDays(60))
                    throw new BusinessRuleException("sourcing.expected_delivery_too_far", "Ngày giao dự kiến không được quá 60 ngày kể từ ngày đặt.");
            }
            long unitPrice;
            if (batch.BatchMode == "P" && req.UnitPrice is null or <= 0)
                unitPrice = await ResolvePlannedSeedPricePerKgAsync(batch, ct);
            else if (req.UnitPrice is null)
                throw new BusinessRuleException("sourcing.unit_price_required", "Vui lòng nhập giá mua mỗi kg.");
            else
                unitPrice = req.UnitPrice.Value;
            var po = new ProcurementOrder
            {
                PoNo = Codes.New("PO", 10), BatchId = batch.BatchId, SupplierPartyId = req.SupplierPartyId, OrderedOn = orderedOn,
                AgreedSpec = req.AgreedSpec?.Trim() ?? "", Quantity = req.Quantity, UnitPrice = unitPrice,
                ExpectedDeliveryDate = req.ExpectedDeliveryDate, Status = "Ordered",
                CreatedBy = me.UserId, CreatedAt = now, UpdatedAt = now,
            };
            db.ProcurementOrders.Add(po);
            await db.SaveChangesAsync(ct);
            await parties.AddParticipantAsync(batch.BatchId, req.SupplierPartyId, ParticipantRoles.Supplier, ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "create", null,
                new { po.PoNo, batch.BatchCode, po.SupplierPartyId, po.Quantity, unitPrice, po.ExpectedDeliveryDate }, ct);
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
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
            var now = clock.GetUtcNow();
            RequireSourcingBatchOpen(batch, isRestock: false, now);
            var pendingForBatch = await RequireReceiptCapacityAsync(po, batch, req.DeclaredCount, now, ct);
            var avgDeclaredG = req.DeclaredWeightKg * 1000m / req.DeclaredCount;
            if (avgDeclaredG < 80m || avgDeclaredG > 1500m)
                throw new BusinessRuleException("sourcing.declared_weight_unrealistic",
                    $"Khối lượng bình quân khai báo ({avgDeclaredG:0.#} g/con) nằm ngoài khoảng hợp lý 80 – 1.500 g/con. Vui lòng kiểm tra lại đơn vị kg.");
            if (req.InspectionMode == "Remote")
            {
                var quota = await ComputeRemoteIntakeQuotaAsync(batch, ct);
                if (quota.OnSiteAccepted < quota.MinOnSiteRequired)
                    throw new BusinessRuleException("sourcing.remote_onsite_required",
                        $"Cần kiểm trực tiếp OnSite tối thiểu {quota.MinOnSiteRequired} con ({quota.MinOnSitePct:0.##}% sản lượng cấp vốn) trước khi lập phiếu kiểm từ xa (hiện đạt {quota.OnSiteAccepted} con).");
                if (req.DeclaredCount > quota.MaxPerReceipt)
                    throw new BusinessRuleException("sourcing.remote_exceeds_receipt_cap",
                        $"Phiếu kiểm đầu vào từ xa chỉ nhận tối đa {quota.MaxPerReceipt} con mỗi phiếu.");
                if (req.DeclaredCount > quota.RemoteRemaining)
                    throw new BusinessRuleException("sourcing.remote_exceeds_batch_cap",
                        $"Tổng số con kiểm từ xa vượt trần cộng dồn của Lô (còn lại {quota.RemoteRemaining}/{quota.BatchRemoteCap} con).");
            }
            if (batch.HasHolding)
                await RequireBoxCapacityAsync(batch, req.DeclaredCount, pendingForBatch, ct);
            if (req.SiteId is { } siteId)
            {
                var ownParty = await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
                if (!await db.PartySites.AnyAsync(s => s.PartyRecordId == siteId && (s.PartyId == ownParty || s.PartyId == batch.ExecutorPartyId) &&
                        (s.SiteType == "Farm" || s.SiteType == "QcStation" || s.SiteType == "Warehouse"), ct))
                    throw new NotFoundException("sourcing.site_not_found", "Địa điểm nhận không thuộc đơn vị thực hiện.");
            }
            var todayVn = TodayVn(now);
            if (req.HarvestedOn == default)
                throw new BusinessRuleException("sourcing.harvested_required", "Vui lòng nhập ngày thu.");
            if (req.HarvestedOn > todayVn)
                throw new BusinessRuleException("sourcing.harvested_in_future", "Ngày thu không được ở tương lai.");
            if (req.HarvestedOn < todayVn.AddDays(-7))
                throw new BusinessRuleException("sourcing.harvested_too_old", "Ngày thu phải trong vòng 7 ngày gần nhất.");
            var originRegion = req.OriginRegion?.Trim();
            if (string.IsNullOrEmpty(originRegion))
                originRegion = await db.Parties.Where(p => p.PartyId == po.SupplierPartyId).Select(p => p.LegalName).SingleOrDefaultAsync(ct) ?? "";
            if (originRegion.Length > 150) originRegion = originRegion[..150];
            var declaredSpecies = string.IsNullOrWhiteSpace(req.DeclaredSpecies) ? "Scylla paramamosain" : req.DeclaredSpecies.Trim();
            var lotCode = string.IsNullOrWhiteSpace(req.LotCode) ? Codes.New("LN", 10) : req.LotCode.Trim().ToUpperInvariant();
            if (await db.SupplyLots.AnyAsync(l => l.LotCode == lotCode, ct))
                throw new ConflictException("sourcing.lot_code_taken", "Mã lô nguồn đã dùng.");
            var lot = new SupplyLot
            {
                LotCode = lotCode, ProcurementOrderId = po.SupplyRecordId, BatchId = batch.BatchId, OriginRegion = originRegion,
                HarvestedOn = req.HarvestedOn, DeclaredSpecies = declaredSpecies, DeclaredCount = req.DeclaredCount,
                DeclaredWeightKg = req.DeclaredWeightKg, TraceStatus = "Declared", CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync(ct);
            var receipt = new GoodsReceipt
            {
                ReceiptNo = Codes.New("GR", 10), SupplyLotId = lot.SupplyRecordId, BatchId = batch.BatchId, SiteId = req.SiteId,
                InspectionMode = req.InspectionMode,
                ReceivedAt = req.ReceivedAt ?? now, ReceivedBy = me.UserId, Status = "Inspecting", Note = req.Note?.Trim(), CreatedAt = now,
            };
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync(ct);
            // BR-017: phân ngẫu nhiên Nhân viên kiểm phẩm cho buổi kiểm đầu vào.
            var (assignment, qcCreated) = await qc.AssignWithStatusAsync(QcAssignmentKinds.IncomingInspection, batch.BatchId, "GoodsReceipt", receipt.SupplyRecordId, null, ct);
            receipt.QcUserId = assignment.QcUserId;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "create", null,
                new { receipt.ReceiptNo, po.PoNo, lot.LotCode, lot.DeclaredCount, lot.DeclaredWeightKg, receipt.InspectionMode, receipt.QcUserId }, ct);
            return (receipt.ReceiptNo, assignment.QcUserId, qcCreated, batch.BatchCode, lot.DeclaredCount, receipt.InspectionMode);
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier is not null && created.qcCreated && created.InspectionMode == "OnSite")
            await emailNotifier.NotifyQcAssignedAsync(created.QcUserId, QcAssignmentKinds.IncomingInspection, created.BatchCode,
                $"Phiếu nhận {created.ReceiptNo}", $"Số con khai báo: {created.DeclaredCount:N0} con", ct);
        return await ReceiptAsync(created.ReceiptNo, ct);
    }

    /// <summary>BR-101: Nhân viên kiểm phẩm được phân kiểm từng con; con không đạt không vào tồn và ghi vào phiếu nhận.</summary>
    public async Task<InspectionResponse> InspectAsync(string receiptNo, IncomingInspectionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        (long OperatorId, string BatchCode, int Accepted, int Rejected, long WeightG)? autoCompletedMail = null;
        var response = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts.FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'GoodsReceipt' AND receipt_no = {receiptNo}")
                              .SingleOrDefaultAsync(ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            if (receipt.InspectionMode == "Remote")
                throw new BusinessRuleException("sourcing.remote_mode_required", "Phiếu kiểm từ xa do người nuôi tự nhập dữ liệu rồi gửi QC duyệt.");
            await qc.RequireAssignedAsync(me.UserId, QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
            if (receipt.Status != "Inspecting")
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var batch = await db.Batches.SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            if (receipt.AcceptedCount >= lot.DeclaredCount)
                throw new BusinessRuleException("sourcing.receipt_full", "Đã kiểm đạt đủ số con khai báo của phiếu nhận.");
            var now = clock.GetUtcNow();
            if (req.AssessmentSessionNo != null || req.AssessmentDecision != null || req.ManualGrade != null ||
                req.RoeAssessment != null || req.AssessmentReason != null)
                throw new BusinessRuleException("sourcing.weight_only", "Kiểm đầu vào chỉ ghi số cân và tình trạng cua.");
            var reading = req.WeightReadingToken is { Length: > 0 } token ? ReadWeightTicket(token, receipt, now) : null;
            if (reading?.ReadingId is { } readingId && await db.QcInspections.AnyAsync(i => i.IntakeReadingId == readingId, ct))
                throw new ConflictException("sourcing.weight_previous_crab", "Số cân này đã được ghi cho một con cua.");
            var weight = reading?.WeightG ?? req.WeightG
                ?? throw new BusinessRuleException("sourcing.weight_required", "Lấy số cân GradeAI hoặc nhập khối lượng từ cân ngoài.");
            var (minWeightG, maxWeightG) = await ResolveIncomingWeightRangeAsync(batch, ct);
            var reasons = new List<string>();
            if (!req.SpeciesOk) reasons.Add("sai loài");
            if (!MatchesCrabType(batch.CrabType, req.Sex, req.Maturity)) reasons.Add("giới tính hoặc độ trưởng thành không đúng loại cua của Lô");
            if (!req.Alive) reasons.Add("chết");
            if (!req.Healthy) reasons.Add("yếu");
            if (!req.TwoClaws) reasons.Add("thiếu càng");
            if (!req.FoodSafe) reasons.Add("dấu hiệu mất an toàn thực phẩm");
            if (weight < minWeightG) reasons.Add($"khối lượng dưới ngưỡng đầu vào ({minWeightG:0} g)");
            if (weight > maxWeightG) reasons.Add($"khối lượng vượt ngưỡng đầu vào ({maxWeightG:0} g)");
            var accepted = reasons.Count == 0;
            CrabUnit? unit = null;
            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);
            if (accepted)
            {
                await RequireAcceptCapacityAsync(po, batch, forInspect: true, ct);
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
                InspectionNo = Codes.New("QC", 10), InspectionKind = "Incoming", IntakeReadingId = reading?.ReadingId, BatchId = batch.BatchId, GoodsReceiptId = receipt.SupplyRecordId,
                CrabUnitId = unit?.CrabUnitId, InspectorId = me.UserId, InspectedAt = now, Species = req.Species.Trim(), Sex = req.Sex ?? "Unknown",
                Maturity = req.Maturity ?? "Unknown", SpeciesOk = req.SpeciesOk, Alive = req.Alive, Healthy = req.Healthy, TwoClaws = req.TwoClaws,
                FoodSafe = req.FoodSafe, WeightG = weight, SensoryResult = req.Note?.Trim(),
                Conclusion = accepted ? "Accepted" : "Rejected", RejectReason = accepted ? null : "Không đạt: " + string.Join(", ", reasons),
                CreatedAt = now,
            };
            db.QcInspections.Add(inspection);
            await db.SaveChangesAsync(ct);
            if (reading is not null)
                await audit.WriteAsync("qc_inspection", inspection.QcRecordId, "capture_weight", null,
                    new { receipt.ReceiptNo, reading.StationCode, reading.IsDemo, reading.CapturedAt, WeightG = weight }, ct);

            // Tự động hoàn tất phiếu khi QC đã kiểm đạt đủ số con khai báo (cho phép đổi bù con bị loại ngay tại chỗ trong cùng phiếu).
            var autoCompleted = false;
            if (receipt.AcceptedCount >= lot.DeclaredCount)
            {
                autoCompletedMail = await FinalizeReceiptCoreAsync(receipt, batch, po, now, "auto_complete", null, ct);
                autoCompleted = true;
            }

            return new InspectionResponse(inspection.InspectionNo, inspection.Conclusion, inspection.RejectReason, unit?.CrabCode, weight,
                ReceiptCompleted: autoCompleted);
        }, ct, IsolationLevel.Serializable);

        if (autoCompletedMail is { } done && emailNotifier is not null)
        {
            await emailNotifier.NotifyIncomingInspectionCompletedAsync(done.OperatorId, done.BatchCode, receiptNo,
                done.Accepted, done.Rejected, done.WeightG, ct);
        }
        return response;
    }

    private async Task<(int AcceptedForPo, int BatchCap, int AcceptedForBatch)> RequireAcceptCapacityAsync(ProcurementOrder po, Batch batch, bool forInspect, CancellationToken ct)
    {
        var acceptedForPo = await db.GoodsReceipts
            .Where(r => r.Status != "Cancelled" && db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
            .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
        if (acceptedForPo >= po.Quantity)
        {
            var msg = forInspect
                ? $"Đơn mua nguồn đã nhận đủ {po.Quantity}/{po.Quantity} con đạt; không nhận thêm (hãy hoàn tất phiếu)."
                : $"Đơn mua nguồn đã nhận đủ {po.Quantity}/{po.Quantity} con đạt; không lập thêm phiếu nhận.";
            throw new BusinessRuleException("sourcing.po_fulfilled", msg);
        }

        var cap = (batch.FundedQuantity ?? batch.SeedQuantity) + await MaxRestockAsync(batch, ct);
        var acceptedForBatch = await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId && c.InventoryStatus != "Returned", ct);
        if (acceptedForBatch >= cap)
            throw new BusinessRuleException("sourcing.exceeds_funded", $"Lô đã nhận đủ tối đa {cap} con (gồm dự phòng thả bù) (BR-098, BR-121).");

        return (acceptedForPo, cap, acceptedForBatch);
    }

    private async Task<int> RequireReceiptCapacityAsync(ProcurementOrder po, Batch batch, int declaredCount, DateTimeOffset now, CancellationToken ct)
    {
        var (acceptedForPo, cap, acceptedForBatch) = await RequireAcceptCapacityAsync(po, batch, forInspect: false, ct);

        var poOpen = await (
            from r in db.GoodsReceipts
            join l in db.SupplyLots on r.SupplyLotId equals l.SupplyRecordId
            where l.ProcurementOrderId == po.SupplyRecordId && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged")
            select new { l.DeclaredCount, r.AcceptedCount }
        ).ToListAsync(ct);
        var pendingForPo = poOpen.Sum(x => Math.Max(0, x.DeclaredCount - x.AcceptedCount));
        var remainingPo = Math.Max(0, po.Quantity - acceptedForPo - pendingForPo);
        if (remainingPo == 0)
            throw new BusinessRuleException("sourcing.receipt_exceeds_po",
                $"Đơn mua nguồn đang có phiếu chờ kiểm đủ {po.Quantity}/{po.Quantity} con; hãy hoàn tất kiểm trước khi lập phiếu mới.");
        if (declaredCount > remainingPo)
            throw new BusinessRuleException("sourcing.receipt_exceeds_po",
                $"Số con khai báo ({declaredCount}) vượt số con còn lại của đơn mua nguồn ({remainingPo} con).");

        var batchOpen = await (
            from r in db.GoodsReceipts
            join l in db.SupplyLots on r.SupplyLotId equals l.SupplyRecordId
            where r.BatchId == batch.BatchId && (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged")
            select new { l.DeclaredCount, r.AcceptedCount }
        ).ToListAsync(ct);
        var pendingForBatch = batchOpen.Sum(x => Math.Max(0, x.DeclaredCount - x.AcceptedCount));
        var funded = batch.FundedQuantity ?? batch.SeedQuantity;
        RequireSourcingBatchOpen(batch, acceptedForBatch + pendingForBatch + declaredCount > funded, now);
        var remainingBatch = Math.Max(0, cap - acceptedForBatch - pendingForBatch);
        if (declaredCount > remainingBatch)
            throw new BusinessRuleException("sourcing.exceeds_funded",
                $"Số con khai báo ({declaredCount}) vượt số con còn được nhận của lô ({remainingBatch} con) (BR-098, BR-121).");
        return pendingForBatch;
    }

    private async Task RequireBoxCapacityAsync(Batch batch, int declaredCount, int pendingForBatch, CancellationToken ct)
    {
        var usableBoxes = await db.PhysicalSlots.CountAsync(s =>
            s.OperatorId == batch.OperatorId &&
            !s.SlotCode.StartsWith("~") &&
            s.Status != "Maintenance" &&
            !db.SlotAllocations.Any(a => a.SlotId == s.SlotId && a.ReleasedAt == null && a.BatchId != batch.BatchId) &&
            !db.BoxAssignments.Any(a => a.SlotId == s.SlotId && a.LeftAt == null), ct);
        var unboxedCrabs = await db.CrabUnits.CountAsync(c =>
            c.BatchId == batch.BatchId &&
            (c.InventoryStatus == "Received" || c.InventoryStatus == "PendingVerification") &&
            !db.BoxAssignments.Any(a => a.CrabUnitId == c.CrabUnitId && a.LeftAt == null), ct);
        var availableSlots = usableBoxes - unboxedCrabs - pendingForBatch;
        if (declaredCount > availableSlots)
            throw new BusinessRuleException("sourcing.insufficient_boxes",
                $"Trại hiện chỉ còn {Math.Max(0, availableSlots)} hộp trống khả dụng cho lô này (đã trừ cua chờ xếp hộp và phiếu đang mở), không đủ để nhận {declaredCount} con.");
    }

    internal static bool MatchesCrabType(string crabType, string? sex, string? maturity) => crabType switch
    {
        "RoeCrab" or "OilRoeCrab" => (sex is null or "Unknown" or "Female") && (maturity is null or "Unknown" or "Mature"),
        "YoungFemaleCrab" => (sex is null or "Unknown" or "Female") && (maturity is null or "Unknown" or "Immature"),
        _ => true,
    };

    public async Task<GoodsReceiptResponse> CompleteReceiptAsync(string receiptNo, CancellationToken ct)
    {
        (long OperatorId, string BatchCode, int Accepted, int Rejected, long WeightG)? completed = null;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var receipt = await db.GoodsReceipts.SingleOrDefaultAsync(r => r.ReceiptNo == receiptNo, ct)
                          ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
            if (receipt.InspectionMode == "Remote")
                throw new BusinessRuleException("sourcing.remote_mode_required", "Phiếu kiểm từ xa dùng quy trình gửi và duyệt từ xa.");
            if (receipt.Status == "Completed" && receipt.QcUserId == me.UserId)
                return;
            await qc.RequireAssignedAsync(me.UserId, QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
            if (receipt.Status != "Inspecting")
                throw new BusinessRuleException("sourcing.receipt_closed", "Phiếu nhận hàng đã đóng.");
            if (receipt.AcceptedCount + receipt.RejectedCount == 0)
                throw new BusinessRuleException("sourcing.receipt_empty", "Chưa kiểm con nào.");
            var now = clock.GetUtcNow();
            var lot = await db.SupplyLots.SingleAsync(l => l.SupplyRecordId == receipt.SupplyLotId, ct);
            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);
            var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == receipt.BatchId, ct);
            completed = await FinalizeReceiptCoreAsync(receipt, batch, po, now, "complete", null, ct);
        }, ct);
        if (completed is { } done && emailNotifier is not null)
            await emailNotifier.NotifyIncomingInspectionCompletedAsync(done.OperatorId, done.BatchCode, receiptNo,
                done.Accepted, done.Rejected, done.WeightG, ct);
        return await ReceiptAsync(receiptNo, ct);
    }

    private async Task<(long OperatorId, string BatchCode, int Accepted, int Rejected, long WeightG)> FinalizeReceiptCoreAsync(
        GoodsReceipt receipt, Batch batch, ProcurementOrder po, DateTimeOffset now, string auditAction, string? reasonNote, CancellationToken ct)
    {
        var previousStatus = receipt.Status;
        receipt.Status = "Completed";
        receipt.CompletedAt = now;
        if (!string.IsNullOrWhiteSpace(reasonNote))
            receipt.RemoteReviewNote = reasonNote.Trim();
        await db.IncomingGradeAiAssessments.Where(a => a.ReceiptId == receipt.SupplyRecordId && a.InspectionId == null
            && a.Status != "Cancelled").ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, "Cancelled"), ct);
        await db.SaveChangesAsync(ct);

        var accepted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
            db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId)).SumAsync(r => r.AcceptedCount, ct);
        po.Status = accepted >= po.Quantity ? "Received" : accepted > 0 ? "PartiallyReceived" : po.Status;
        po.UpdatedAt = now;
        await qc.CompleteAsync(QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
        await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, auditAction, new { status = previousStatus },
            new { receipt.Status, receipt.AcceptedCount, receipt.RejectedCount, receipt.AcceptedWeightG, poStatus = po.Status, reason = reasonNote }, ct);
        return (batch.OperatorId, batch.BatchCode, receipt.AcceptedCount, receipt.RejectedCount, receipt.AcceptedWeightG);
    }

    public async Task<ProcurementOrderResponse> CloseOrderAsync(string poNo, ReceiptCancelRequest? req, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct);
            await access.RequireOperatorAsync(batch, ct);
            if (po.Status is "Cancelled" or "Received")
                throw new BusinessRuleException("sourcing.po_closed", "Đơn mua nguồn đã đóng.");
            var hasOpenReceipt = await db.GoodsReceipts.AnyAsync(r =>
                (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged") &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId), ct);
            if (hasOpenReceipt)
                throw new BusinessRuleException("sourcing.po_has_open_receipt",
                    "Đơn mua nguồn đang có phiếu nhận chưa đóng; hãy hoàn tất hoặc huỷ phiếu nhận trước.");
            var accepted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
            var now = clock.GetUtcNow();
            var previousStatus = po.Status;
            po.Status = accepted == 0 ? "Cancelled" : "Received";
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, accepted == 0 ? "cancel" : "close_short",
                new { status = previousStatus }, new { po.Status, accepted, po.Quantity, reason = req?.Reason?.Trim() }, ct);
        }, ct, IsolationLevel.Serializable);
        return await OrderAsync(poNo, ct);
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
            r.ReceivedAt, r.Status, r.AcceptedCount, r.RejectedCount, r.AcceptedWeightG, r.QcUserId, r.CompletedAt,
            r.InspectionMode, r.RemoteSubmittedAt, r.RemoteReviewDueAt, r.RemoteReviewNote);
    }

    public async Task<IReadOnlyList<InspectionResponse>> InspectionsAsync(string receiptNo, CancellationToken ct)
    {
        var r = await db.GoodsReceipts.AsNoTracking().SingleOrDefaultAsync(x => x.ReceiptNo == receiptNo, ct)
                ?? throw new NotFoundException("sourcing.receipt_not_found", "Không tìm thấy phiếu nhận hàng.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == r.BatchId, ct);
        await RequireReceiptViewerAsync(batch, ct);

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
                .Select(u => new InspectionResponse(u.CrabCode, "Accepted", null, u.CrabCode, u.ReceivedWeightG!.Value))
                .ToList();
        }

        var unitInfo = await db.CrabUnits.AsNoTracking()
            .Where(u => u.GoodsReceiptId == r.SupplyRecordId)
            .ToDictionaryAsync(u => u.CrabUnitId, u => new { u.CrabCode, u.InventoryStatus }, ct);

        var crabIds = unitInfo.Keys.ToList();
        var boxInfo = crabIds.Count == 0 ? new() : await (
            from a in db.BoxAssignments.AsNoTracking()
            join s in db.PhysicalSlots.AsNoTracking() on a.SlotId equals s.SlotId
            where crabIds.Contains(a.CrabUnitId)
            orderby a.AssignedAt descending
            select new { a.CrabUnitId, s.SlotCode, a.EvidenceId, a.LeftAt }
        ).ToListAsync(ct);
        var latestBoxByCrab = boxInfo.GroupBy(x => x.CrabUnitId).ToDictionary(g => g.Key, g => g.FirstOrDefault(x => x.LeftAt == null) ?? g.First());

        var evidenceIds = inspections.Where(i => i.IntakeEvidenceId != null).Select(i => i.IntakeEvidenceId!.Value).Distinct().ToList();
        var intakeEvidences = evidenceIds.Count == 0 ? new() : await db.Evidences.AsNoTracking()
            .Where(e => evidenceIds.Contains(e.EvidenceRecordId))
            .Select(e => new
            {
                e.EvidenceRecordId,
                e.Latitude,
                e.Longitude,
                e.CapturedAt,
                CrabDetected = e.EvidenceDetections.OrderByDescending(d => d.DetectedAt).Select(d => d.CrabDetected).FirstOrDefault(),
            })
            .ToDictionaryAsync(x => x.EvidenceRecordId, ct);

        return inspections.Select(i =>
        {
            var u = i.CrabUnitId is { } cid && unitInfo.TryGetValue(cid, out var found) ? found : null;
            var bx = i.CrabUnitId is { } bcid && latestBoxByCrab.TryGetValue(bcid, out var foundBox) ? foundBox : null;
            var ev = i.IntakeEvidenceId is { } eid && intakeEvidences.TryGetValue(eid, out var foundEv) ? foundEv : null;
            return new InspectionResponse(
                i.InspectionNo,
                i.Conclusion,
                i.RejectReason,
                u?.CrabCode,
                i.WeightG ?? 0m,
                i.IntakeEvidenceId,
                i.IntakeReadingId != null,
                u?.InventoryStatus,
                bx?.SlotCode,
                bx?.EvidenceId,
                ev?.Latitude,
                ev?.Longitude,
                ev?.CrabDetected,
                ev?.CapturedAt);
        }).ToList();
    }

    private async Task<ProcurementOrderResponse> OrderResponseAsync(ProcurementOrder po, string batchCode, CancellationToken ct)
    {
        var supplier = await db.Parties.AsNoTracking().Where(p => p.PartyId == po.SupplierPartyId).Select(p => p.LegalName).SingleAsync(ct);
        var received = await db.GoodsReceipts.Where(r => db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
            .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
        return new ProcurementOrderResponse(po.PoNo, batchCode, po.SupplierPartyId, supplier, po.OrderedOn, po.AgreedSpec, po.Quantity, (long)po.UnitPrice,
            po.Status, received, po.ExpectedDeliveryDate);
    }
}
