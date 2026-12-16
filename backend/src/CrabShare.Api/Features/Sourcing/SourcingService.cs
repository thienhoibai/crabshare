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
    SupplierPayableService payables, IWorkflowEmailNotifier? emailNotifier = null)
{
    private static readonly string[] SourcingStatuses = ["Sourcing", "InProduction", "Harvesting", "Selling"];
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    private static DateOnly TodayVn(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(VietnamOffset).DateTime);

    private async Task<(long PricePerKg, bool ConvertedFromPerCrab)> ResolvePlannedSeedInfoAsync(Batch batch, CancellationToken ct)
    {
        var items = await db.StandardCostItems
            .Where(i => i.CostVersion.BatchId == batch.BatchId && i.CostVersion.Status == "Locked" && i.Category == "Seed")
            .Select(i => new { i.Quantity, i.Unit, i.UnitPrice })
            .ToListAsync(ct);
        var kgItem = items.FirstOrDefault(i => string.Equals(i.Unit.Trim(), "kg", StringComparison.OrdinalIgnoreCase) && i.UnitPrice > 0);
        if (kgItem is not null)
            return ((long)decimal.Round(kgItem.UnitPrice, 0, MidpointRounding.AwayFromZero), false);
        var seedTotal = items.Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var seedPerCrab = batch.SeedQuantity > 0 ? (decimal)seedTotal / batch.SeedQuantity : 0m;
        if (seedPerCrab > 0m && batch.ExpectedAvgWeightG is > 0)
            return ((long)decimal.Round(seedPerCrab * 1000m / batch.ExpectedAvgWeightG.Value, 0, MidpointRounding.AwayFromZero), true);
        return (0L, false);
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
                where r.Status == "Completed" && receivedIds.Contains(l.ProcurementOrderId)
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
        if (batch.IsSingleSupplierV2() && batch.InputMinWeightG is { } v2Min && batch.InputMaxWeightG is { } v2Max)
            return (v2Min, v2Max);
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

    internal async Task<(decimal MinG, decimal MaxG)> ResolveEffectiveIncomingWeightRangeAsync(Batch batch, ProcurementOrder po, CancellationToken ct)
    {
        if (batch.IsSingleSupplierV2())
        {
            if (po.MinWeightG is { } v2PoMin && po.MaxWeightG is { } v2PoMax)
                return (v2PoMin, v2PoMax);
            if (batch.InputMinWeightG is { } v2BatchMin && batch.InputMaxWeightG is { } v2BatchMax)
                return (v2BatchMin, v2BatchMax);
        }
        var (batchMin, batchMax) = await ResolveIncomingWeightRangeAsync(batch, ct);
        if (po.MinWeightG is { } pMin && po.MaxWeightG is { } pMax)
            return (Math.Max(batchMin, pMin), Math.Min(batchMax, pMax));
        return (batchMin, batchMax);
    }

    // ---------- WF-04 V2: xem trước & xác nhận đơn mua duy nhất ----------
    public async Task<SourcingConfirmPreviewResponse> GetSourcingPreviewAsync(string code, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var now = clock.GetUtcNow();
        var todayVn = TodayVn(now);

        var cost = await db.StandardCostVersions.AsNoTracking()
            .Where(v => v.BatchId == batch.BatchId && (v.Status == "Locked" || v.Status == "Submitted" || v.Status == "Draft"))
            .Include(v => v.StandardCostItems)
            .OrderByDescending(v => v.Status == "Locked" ? 2 : v.Status == "Submitted" ? 1 : 0)
            .ThenByDescending(v => v.VersionNo)
            .FirstOrDefaultAsync(ct);

        var existingPo = await db.ProcurementOrders.AsNoTracking()
            .Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled")
            .OrderBy(p => p.SupplyRecordId)
            .FirstOrDefaultAsync(ct);

        var supParty = batch.SupplierPartyId is { } sid
            ? await db.Parties.AsNoTracking().Where(p => p.PartyId == sid)
                .Select(p => new { p.PartyId, p.LegalName, p.VerificationStatus })
                .SingleOrDefaultAsync(ct)
            : null;
        var supRoleActive = batch.SupplierPartyId is { } rid && await parties.HasActiveRoleAsync(rid, PartnerRoleTypes.Supplier, ct);

        var funded = batch.Status == "Sourcing" ? (batch.FundedQuantity ?? 0) : (batch.FundedQuantity ?? batch.SeedQuantity);
        var seedPrice = (long)(cost?.SupplierPricePerKg ?? cost?.StandardCostItems.FirstOrDefault(i => i.Category == "Seed")?.UnitPrice ?? 0m);
        var bracketId = cost?.InputWeightBracketId ?? batch.InputWeightBracketId;
        var minG = cost?.InputMinWeightG ?? batch.InputMinWeightG;
        var maxG = cost?.InputMaxWeightG ?? batch.InputMaxWeightG;
        var repG = cost?.InputRepresentativeWeightG ?? batch.InputRepresentativeWeightG;
        var repHours = cost?.SupplierReplacementWindowHours ?? batch.SupplierReplacementWindowHours ?? 24;
        var creditDays = cost?.SupplierCreditDays ?? batch.SupplierCreditDays ?? 7;
        var validUntil = cost?.SupplierPriceValidUntil ?? batch.SupplierPriceValidUntil;
        var estKg = funded > 0 && repG is > 0 ? decimal.Round(funded * (decimal)repG.Value / 1000m, 3, MidpointRounding.AwayFromZero) : 0m;
        var budgetVnd = repG is > 0 ? InputWeightBrackets.ComputeBudgetVnd(funded, repG.Value, seedPrice) : 0L;

        string? blockedReason = null;
        if (!batch.IsSingleSupplierV2())
            blockedReason = "Lô này dùng quy trình mua nguồn cũ.";
        else if (existingPo is not null)
            blockedReason = $"Lô đã xác nhận đơn mua nguồn {existingPo.PoNo}.";
        else if (batch.Status != "Sourcing")
            blockedReason = "Chỉ xác nhận mua nguồn khi Lô đã chốt vốn và chuyển sang Đang mua nguồn.";
        else if (batch.FundedQuantity is not > 0)
            blockedReason = "Lô chưa chốt số con được cấp vốn.";
        else if (supParty is null || supParty.VerificationStatus != "Verified" || !supRoleActive)
            blockedReason = "Nhà cung cấp chưa được xác minh hoặc đã bị khoá; vui lòng liên hệ Admin xử lý.";
        else if (batch.SupplierAgreementStatus == "ReconfirmationRequired")
            blockedReason = "Báo giá của nhà cung cấp đã hết hiệu lực theo ngày giao dự kiến; hãy tải xác nhận gia hạn và chờ Admin kiểm tra.";
        else if (batch.SupplierAgreementStatus != "Verified")
            blockedReason = "Thoả thuận với nhà cung cấp chưa được Admin xác minh.";
        else if (batch.ExpectedReceiptDate is not { } expDate || expDate < todayVn)
            blockedReason = "Ngày giao dự kiến đã qua hoặc chưa xác định; vui lòng xử lý ngoại lệ với Admin.";
        else if (validUntil is { } vu && (vu < todayVn || expDate > vu))
            blockedReason = "Thời hạn giữ giá của nhà cung cấp đã hết hiệu lực; cần xác nhận gia hạn cùng vựa.";
        else if (seedPrice <= 0 || repG is not > 0 || minG is not > 0 || maxG is not > 0)
            blockedReason = "Thiếu thông tin cỡ cua hoặc đơn giá đã khoá.";

        return new SourcingConfirmPreviewResponse(
            batch.SupplierTermsVersion,
            batch.SourcingTermsVersion,
            batch.SupplierPartyId,
            supParty?.LegalName,
            supParty?.VerificationStatus,
            funded,
            bracketId,
            minG,
            maxG,
            repG,
            seedPrice,
            estKg,
            budgetVnd,
            repHours,
            creditDays,
            batch.ExpectedReceiptDate,
            validUntil,
            blockedReason is null,
            blockedReason,
            existingPo?.PoNo);
    }

    public async Task<ProcurementOrderResponse> ConfirmOrderAsync(
        string code,
        ConfirmProcurementOrderRequest req,
        string? headerIdempotencyKey,
        CancellationToken ct)
    {
        BatchService.Validate(req);
        var idemKey = string.IsNullOrWhiteSpace(headerIdempotencyKey) ? req.IdempotencyKey?.Trim() : headerIdempotencyKey.Trim();
        if (idemKey is { Length: > 80 })
            throw new BusinessRuleException("sourcing.invalid_idempotency_key", "Khóa chống gửi lặp tối đa 80 ký tự.");

        string poNo;
        try
        {
            poNo = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var batch = await access.OperateAsync(code, ct, lockRow: true);
                if (!batch.IsSingleSupplierV2())
                    throw new BusinessRuleException("sourcing.v2_only", "Chỉ Lô hợp tác mới hỗ trợ xác nhận một chạm từ điều khoản đã khoá.");

                var existingAny = await db.ProcurementOrders
                    .FirstOrDefaultAsync(p => p.BatchId == batch.BatchId && p.SourcingTermsVersion == 2, ct);
                if (existingAny is not null)
                {
                    if (!string.IsNullOrEmpty(idemKey) && string.Equals(existingAny.ConfirmIdempotencyKey, idemKey, StringComparison.Ordinal))
                        return existingAny.PoNo;
                    throw new ConflictException("sourcing.po_already_confirmed",
                        $"Lô đã xác nhận đơn mua nguồn {existingAny.PoNo}; mỗi lô chỉ có đúng một đơn mua nguồn.");
                }

                if (batch.Status != "Sourcing")
                    throw new BusinessRuleException("sourcing.batch_not_open", "Chỉ xác nhận mua khi Lô đang ở giai đoạn Đang mua nguồn.");
                if (batch.FundedQuantity is not { } funded || funded <= 0)
                    throw new BusinessRuleException("sourcing.funded_quantity_missing", "Chưa có số con được cấp vốn; không thể xác nhận mua nguồn.");
                if (req.TermsVersion != batch.SupplierTermsVersion)
                    throw new ConflictException("sourcing.terms_version_conflict",
                        "Phiên bản điều khoản nhà cung cấp đã thay đổi; vui lòng tải lại trang trước khi xác nhận.");

                var now = clock.GetUtcNow();
                var todayVn = TodayVn(now);

                if (batch.SupplierPartyId is not { } supplierId ||
                    !await db.Parties.AnyAsync(p => p.PartyId == supplierId && p.VerificationStatus == "Verified", ct) ||
                    !await parties.HasActiveRoleAsync(supplierId, PartnerRoleTypes.Supplier, ct))
                    throw new BusinessRuleException("sourcing.supplier_invalid",
                        "Nhà cung cấp đã bị khoá hoặc chưa được xác minh (BR-016); hãy liên hệ Admin xử lý.");

                if (batch.SupplierAgreementStatus == "ReconfirmationRequired" || batch.SupplierAgreementStatus != "Verified")
                    throw new BusinessRuleException("sourcing.supplier_terms_reconfirmation_required",
                        "Điều khoản báo giá cần được xác nhận và Admin kiểm tra hiệu lực trước khi lập đơn mua.");

                if (batch.ExpectedReceiptDate is not { } expectedDelivery || expectedDelivery < todayVn)
                    throw new BusinessRuleException("sourcing.expected_delivery_expired",
                        "Ngày giao dự kiến đã qua hoặc chưa chốt; cần xử lý ngoại lệ thay vì tự lập đơn.");

                if (batch.SupplierPriceValidUntil is { } validUntil && (validUntil < todayVn || expectedDelivery > validUntil))
                    throw new BusinessRuleException("sourcing.supplier_price_validity_expired",
                        "Báo giá của nhà cung cấp đã hết hiệu lực trước ngày giao dự kiến; không thể dùng đơn giá cũ.");

                var lockedCost = await db.StandardCostVersions
                    .Include(v => v.StandardCostItems)
                    .SingleOrDefaultAsync(v => v.BatchId == batch.BatchId && v.Status == "Locked", ct)
                    ?? throw new BusinessRuleException("sourcing.locked_cost_missing", "Lô chưa có kế hoạch chi phí đã khoá.");

                var seedItem = lockedCost.StandardCostItems.SingleOrDefault(i => i.Category == "Seed")
                    ?? throw new BusinessRuleException("sourcing.locked_seed_missing", "Không tìm thấy dòng cua đầu vào đã khoá.");
                var unitPrice = (long)decimal.Round(lockedCost.SupplierPricePerKg ?? seedItem.UnitPrice, 0, MidpointRounding.AwayFromZero);
                var minG = lockedCost.InputMinWeightG ?? batch.InputMinWeightG;
                var maxG = lockedCost.InputMaxWeightG ?? batch.InputMaxWeightG;
                var repWindow = lockedCost.SupplierReplacementWindowHours ?? batch.SupplierReplacementWindowHours ?? 24;
                var creditDays = lockedCost.SupplierCreditDays ?? batch.SupplierCreditDays ?? 7;
                if (unitPrice <= 0 || minG is not > 0 || maxG is not > 0 || creditDays <= 0 || repWindow <= 0)
                    throw new BusinessRuleException("sourcing.locked_terms_incomplete", "Điều khoản nguồn cua đã khoá chưa đầy đủ.");

                var po = new ProcurementOrder
                {
                    PoNo = Codes.New("PO", 10),
                    BatchId = batch.BatchId,
                    SupplierPartyId = supplierId,
                    OrderedOn = todayVn,
                    AgreedSpec = $"{batch.CrabType} · {minG}–{maxG} g/con",
                    Quantity = funded,
                    UnitPrice = unitPrice,
                    ExpectedDeliveryDate = expectedDelivery,
                    CreditDays = creditDays,
                    AgreementRef = null,
                    PaymentTerms = $"Mua chịu {creditDays} ngày sau nghiệm thu từng phiếu",
                    PlannedUnitPrice = unitPrice,
                    MinWeightG = minG,
                    MaxWeightG = maxG,
                    SourcingTermsVersion = 2,
                    TermsVersionNo = batch.SupplierTermsVersion,
                    ReplacementWindowHours = repWindow,
                    ShortageIncidentStatus = "None",
                    ConfirmIdempotencyKey = idemKey,
                    Status = "Ordered",
                    CreatedBy = me.UserId,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.ProcurementOrders.Add(po);
                await db.SaveChangesAsync(ct);
                await parties.AddParticipantAsync(batch.BatchId, supplierId, ParticipantRoles.Supplier, ct);
                await audit.WriteAsync("procurement_order", po.SupplyRecordId, "confirm_v2", null,
                    new { po.PoNo, batch.BatchCode, po.SupplierPartyId, po.Quantity, unitPrice, creditDays, repWindow, minG, maxG, batch.SupplierTermsVersion }, ct);
                return po.PoNo;
            }, ct, IsolationLevel.Serializable);
        }
        catch (DbUpdateException)
        {
            var batchId = await db.Batches.AsNoTracking().Where(b => b.BatchCode == code).Select(b => (long?)b.BatchId).SingleOrDefaultAsync(ct);
            var replay = batchId is { } bid
                ? await db.ProcurementOrders.AsNoTracking().FirstOrDefaultAsync(p => p.BatchId == bid && p.SourcingTermsVersion == 2, ct)
                : null;
            if (replay is not null && !string.IsNullOrEmpty(idemKey) && string.Equals(replay.ConfirmIdempotencyKey, idemKey, StringComparison.Ordinal))
                return await OrderAsync(replay.PoNo, ct);
            throw new ConflictException("sourcing.po_already_confirmed", "Lô đã xác nhận đơn mua nguồn duy nhất.");
        }

        return await OrderAsync(poNo, ct);
    }

    // ---------- đơn mua nguồn ----------
    public async Task<ProcurementOrderResponse> CreateOrderAsync(string code, ProcurementOrderRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var poNo = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await access.OperateAsync(code, ct, lockRow: true);
            if (batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.use_confirm_endpoint",
                    "Lô hợp tác mới đã chốt một nhà cung cấp từ bước tạo Lô; vui lòng bấm Xác nhận mua nguồn.");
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
                    batch.IsCreditA1()
                        ? $"Tổng số con đặt mua không vượt số con được cấp vốn đã chốt ({cap} con) (BR-098)."
                        : $"Tổng số con mua không vượt số con được cấp vốn cộng số con thả bù tối đa ({cap} con) (BR-098, BR-121).");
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
            var (plannedPricePerKg, _) = await ResolvePlannedSeedInfoAsync(batch, ct);
            long unitPrice;
            if (batch.IsCreditA1())
            {
                if (req.UnitPrice is null or <= 0)
                    throw new BusinessRuleException("sourcing.unit_price_required", "Vui lòng nhập đơn giá thỏa thuận thực mua (đồng/kg).");
                if (req.CreditDays is null or <= 0)
                    throw new BusinessRuleException("sourcing.credit_terms_required", "Vui lòng nhập số ngày công nợ thỏa thuận với nhà cung cấp.");
                unitPrice = req.UnitPrice.Value;
                if (plannedPricePerKg > 0 && unitPrice > plannedPricePerKg && string.IsNullOrWhiteSpace(req.PriceVarianceReason))
                    throw new BusinessRuleException("sourcing.price_variance_reason_required",
                        $"Đơn giá thỏa thuận ({unitPrice:N0} đ/kg) vượt giá dự toán quy đổi ({plannedPricePerKg:N0} đ/kg); vui lòng nhập căn cứ và cách bù chênh lệch.");
            }
            else if (batch.BatchMode == "P" && req.UnitPrice is null or <= 0)
            {
                unitPrice = plannedPricePerKg;
            }
            else if (req.UnitPrice is null)
            {
                throw new BusinessRuleException("sourcing.unit_price_required", "Vui lòng nhập giá mua mỗi kg.");
            }
            else
            {
                unitPrice = req.UnitPrice.Value;
            }

            if ((req.MinWeightG is not null) != (req.MaxWeightG is not null))
                throw new BusinessRuleException("sourcing.weight_range_invalid", "Cần nhập đủ cả cận dưới và cận trên khối lượng thỏa thuận (g).");
            if (req.MinWeightG is { } poMin && req.MaxWeightG is { } poMax)
            {
                if (poMin <= 0 || poMax < poMin || poMax > 5000)
                    throw new BusinessRuleException("sourcing.weight_range_invalid", "Dải trọng lượng mua thỏa thuận phải từ 1 đến 5.000 g và cận dưới <= cận trên.");
                var (batchMin, batchMax) = await ResolveIncomingWeightRangeAsync(batch, ct);
                if (Math.Max(batchMin, poMin) > Math.Min(batchMax, poMax))
                    throw new BusinessRuleException("sourcing.weight_range_invalid",
                        $"Dải trọng lượng mua ({poMin}–{poMax} g) không giao với ngưỡng an toàn đầu vào của Lô ({batchMin:0}–{batchMax:0} g).");
            }

            var po = new ProcurementOrder
            {
                PoNo = Codes.New("PO", 10), BatchId = batch.BatchId, SupplierPartyId = req.SupplierPartyId, OrderedOn = orderedOn,
                AgreedSpec = req.AgreedSpec?.Trim() ?? "", Quantity = req.Quantity, UnitPrice = unitPrice,
                ExpectedDeliveryDate = req.ExpectedDeliveryDate,
                CreditDays = req.CreditDays,
                AgreementRef = string.IsNullOrWhiteSpace(req.AgreementRef) ? null : req.AgreementRef.Trim(),
                PaymentTerms = string.IsNullOrWhiteSpace(req.PaymentTerms) ? (req.CreditDays is { } cd ? $"Mua chịu {cd} ngày" : null) : req.PaymentTerms.Trim(),
                PlannedUnitPrice = plannedPricePerKg > 0 ? plannedPricePerKg : null,
                MinWeightG = req.MinWeightG,
                MaxWeightG = req.MaxWeightG,
                PriceVarianceReason = string.IsNullOrWhiteSpace(req.PriceVarianceReason) ? null : req.PriceVarianceReason.Trim(),
                Status = "Ordered",
                CreatedBy = me.UserId, CreatedAt = now, UpdatedAt = now,
            };
            db.ProcurementOrders.Add(po);
            await db.SaveChangesAsync(ct);
            await parties.AddParticipantAsync(batch.BatchId, req.SupplierPartyId, ParticipantRoles.Supplier, ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "create", null,
                new { po.PoNo, batch.BatchCode, po.SupplierPartyId, po.Quantity, unitPrice, po.CreditDays, po.ExpectedDeliveryDate }, ct);
            return po.PoNo;
        }, ct, IsolationLevel.Serializable);
        return await OrderAsync(poNo, ct);
    }

    /// <summary>BR-121: số con thả bù tối đa; lô CreditA1 luôn trả 0 (bỏ dự phòng &amp; thả bù).</summary>
    public async Task<int> MaxRestockAsync(Batch batch, CancellationToken ct)
    {
        if (batch.IsCreditA1()) return 0;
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
            var isReplacementDelivery = false;
            if (batch.IsSingleSupplierV2())
            {
                var hasOpen = await db.GoodsReceipts.AnyAsync(r =>
                    r.BatchId == batch.BatchId &&
                    (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
                if (hasOpen)
                    throw new BusinessRuleException("sourcing.open_receipt_exists",
                        "Lô đang có phiếu nhận hàng đang xử lý; hãy hoàn tất hoặc huỷ phiếu đó trước khi lập phiếu mới.");
                isReplacementDelivery = po.ShortageStartedAt != null ||
                    await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Completed", ct);
                if (isReplacementDelivery && po.ReplacementDueAt is { } repDue && now > repDue && po.ShortageIncidentStatus != "AdminLateApproved")
                    throw new BusinessRuleException("sourcing.replacement_overdue",
                        $"Đã quá hạn giao bù ({repDue.ToOffset(VietnamOffset):dd/MM/yyyy HH:mm}); hộ nuôi không thể tự lập phiếu mới, vui lòng liên hệ Admin xử lý.");
            }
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
            var originRegion = req.OriginRegion?.Trim() ?? "";
            if (batch.IsCreditA1() && string.IsNullOrEmpty(originRegion))
                throw new BusinessRuleException("sourcing.origin_required", "Vui lòng nhập vùng xuất xứ thực tế của lô cua nguồn.");
            if (batch.IsSingleSupplierV2())
            {
                var supplierLegalName = await db.Parties.AsNoTracking().Where(p => p.PartyId == po.SupplierPartyId)
                    .Select(p => p.LegalName).SingleOrDefaultAsync(ct);
                if (!string.IsNullOrEmpty(supplierLegalName) &&
                    string.Equals(originRegion, supplierLegalName.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new BusinessRuleException("sourcing.origin_matches_supplier",
                        "Vui lòng nhập vùng xuất xứ thực tế của lô cua, không dùng tên nhà cung cấp.");
            }
            var originNeedsReview = string.IsNullOrEmpty(originRegion);
            if (originRegion.Length > 150) originRegion = originRegion[..150];
            var declaredSpecies = string.IsNullOrWhiteSpace(req.DeclaredSpecies) ? "Scylla paramamosain" : req.DeclaredSpecies.Trim();
            var lotCode = string.IsNullOrWhiteSpace(req.LotCode) ? Codes.New("LN", 10) : req.LotCode.Trim().ToUpperInvariant();
            if (await db.SupplyLots.AnyAsync(l => l.LotCode == lotCode, ct))
                throw new ConflictException("sourcing.lot_code_taken", "Mã lô nguồn đã dùng.");
            var lot = new SupplyLot
            {
                LotCode = lotCode, ProcurementOrderId = po.SupplyRecordId, BatchId = batch.BatchId, OriginRegion = originRegion,
                OriginNeedsReview = originNeedsReview,
                HarvestedOn = req.HarvestedOn, DeclaredSpecies = declaredSpecies, DeclaredCount = req.DeclaredCount,
                DeclaredWeightKg = req.DeclaredWeightKg, TraceStatus = "Declared", CreatedAt = now,
            };
            db.SupplyLots.Add(lot);
            await db.SaveChangesAsync(ct);
            var receipt = new GoodsReceipt
            {
                ReceiptNo = Codes.New("GR", 10), SupplyLotId = lot.SupplyRecordId, BatchId = batch.BatchId, SiteId = req.SiteId,
                InspectionMode = req.InspectionMode,
                ReplacementDeliveredCount = 0, UninspectedCount = 0, AcceptedWeightExactG = 0m,
                IsReplacementDelivery = isReplacementDelivery,
                HandoverRef = string.IsNullOrWhiteSpace(req.HandoverRef) ? null : req.HandoverRef.Trim(),
                ReceivedAt = batch.IsSingleSupplierV2() ? now : (req.ReceivedAt ?? now), ReceivedBy = me.UserId, Status = "Inspecting", Note = req.Note?.Trim(), CreatedAt = now,
            };
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync(ct);
            // BR-017: phân ngẫu nhiên Nhân viên kiểm phẩm cho buổi kiểm đầu vào.
            var (assignment, qcCreated) = await qc.AssignWithStatusAsync(QcAssignmentKinds.IncomingInspection, batch.BatchId, "GoodsReceipt", receipt.SupplyRecordId, null, ct);
            receipt.QcUserId = assignment.QcUserId;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, "create", null,
                new { receipt.ReceiptNo, po.PoNo, lot.LotCode, lot.DeclaredCount, lot.DeclaredWeightKg, receipt.InspectionMode, receipt.QcUserId, lot.OriginNeedsReview }, ct);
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
            var grossWeight = reading?.WeightG ?? req.WeightG
                ?? throw new BusinessRuleException("sourcing.weight_required", "Lấy số cân GradeAI hoặc nhập khối lượng từ cân ngoài.");
            var tareWeight = req.TareWeightG ?? 0m;
            var weight = decimal.Round(grossWeight - tareWeight, 1, MidpointRounding.AwayFromZero);
            if (weight <= 0m)
                throw new BusinessRuleException("sourcing.weight_invalid", "Khối lượng tịnh sau trừ bì phải lớn hơn 0 g.");
            var weightSource = reading is not null ? "GradeAi" : "ExternalScale";

            var po = await db.ProcurementOrders.SingleAsync(p => p.SupplyRecordId == lot.ProcurementOrderId, ct);
            if (batch.IsSingleSupplierV2() && receipt.IsReplacementDelivery && receipt.VerifiedDeliveredAt is null)
            {
                receipt.VerifiedDeliveredAt = now;
                if (po.ReplacementDueAt is { } repDue)
                    receipt.DeliveryTimeliness = now <= repDue ? "OnTime" : (po.ShortageIncidentStatus == "AdminLateApproved" ? "AdminLateApproved" : "Late");
            }
            var (minWeightG, maxWeightG) = await ResolveEffectiveIncomingWeightRangeAsync(batch, po, ct);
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

            var deliveredBefore = lot.DeclaredCount + (receipt.ReplacementDeliveredCount ?? 0);
            var inspectedBefore = receipt.AcceptedCount + receipt.RejectedCount;
            long? replacesInspectionId = null;
            if (req.ReplacesInspectionId is { } explicitReplaceId || inspectedBefore >= deliveredBefore)
            {
                var unreplacedRejected = await db.QcInspections
                    .Where(i => i.GoodsReceiptId == receipt.SupplyRecordId &&
                                i.InspectionKind == "Incoming" &&
                                i.Conclusion == "Rejected" &&
                                !db.QcInspections.Any(rep => rep.GoodsReceiptId == receipt.SupplyRecordId && rep.ReplacesInspectionId == i.QcRecordId))
                    .OrderBy(i => i.QcRecordId)
                    .Select(i => i.QcRecordId)
                    .ToListAsync(ct);

                if (req.ReplacesInspectionId is { } rid)
                {
                    if (!unreplacedRejected.Contains(rid))
                        throw new BusinessRuleException("sourcing.invalid_replacement_target", "Lượt loại cần đổi không hợp lệ hoặc đã được đổi.");
                    replacesInspectionId = rid;
                }
                else if (unreplacedRejected.Count > 0)
                {
                    replacesInspectionId = unreplacedRejected[0];
                }
                else if (inspectedBefore >= deliveredBefore)
                {
                    throw new BusinessRuleException("sourcing.no_rejection_to_replace", "Không còn lượt bị loại nào cần đổi thêm trong phiếu.");
                }

                if (inspectedBefore >= deliveredBefore)
                    receipt.ReplacementDeliveredCount = (receipt.ReplacementDeliveredCount ?? 0) + 1;
            }

            CrabUnit? unit = null;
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
                receipt.AcceptedWeightExactG = (receipt.AcceptedWeightExactG ?? receipt.AcceptedWeightG) + weight;
                receipt.AcceptedWeightG += (long)decimal.Round(weight, 0, MidpointRounding.AwayFromZero);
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
                ReplacesInspectionId = replacesInspectionId,
                RejectionDisposition = accepted ? null : (req.RejectionDisposition ?? "ReturnedToSupplier"),
                WeightSource = weightSource,
                TareWeightG = tareWeight > 0m ? tareWeight : null,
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
                autoCompletedMail = await FinalizeReceiptCoreAsync(receipt, lot, batch, po, now, "auto_complete", null, ct);
                autoCompleted = true;
            }

            return new InspectionResponse(inspection.InspectionNo, inspection.Conclusion, inspection.RejectReason, unit?.CrabCode, weight,
                ReceiptCompleted: autoCompleted, WeightSource: inspection.WeightSource, TareWeightG: inspection.TareWeightG,
                ReplacesInspectionId: inspection.ReplacesInspectionId, RejectionDisposition: inspection.RejectionDisposition,
                InspectionId: inspection.QcRecordId);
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

        if (batch.IsSingleSupplierV2() && batch.FundedQuantity is not > 0)
            throw new BusinessRuleException("sourcing.funded_quantity_missing", "Lô chưa chốt số con được cấp vốn.");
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

    public Task<GoodsReceiptResponse> CompleteReceiptAsync(string receiptNo, CancellationToken ct)
        => CompleteReceiptAsync(receiptNo, null, ct);

    public async Task<GoodsReceiptResponse> CompleteReceiptAsync(string receiptNo, CompleteReceiptRequest? req, CancellationToken ct)
    {
        if (req is not null) BatchService.Validate(req);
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

            var delivered = lot.DeclaredCount + (receipt.ReplacementDeliveredCount ?? 0);
            var inspected = receipt.AcceptedCount + receipt.RejectedCount;
            var uninspected = Math.Max(0, delivered - inspected);
            string? reasonNote = null;
            if (uninspected > 0)
            {
                if (req?.AdjustedDeliveredCount is { } adj)
                {
                    if (adj != inspected)
                        throw new BusinessRuleException("sourcing.uninspected_units",
                            $"Số thực giao điều chỉnh ({adj}) phải khớp đúng tổng số con đã kiểm ({inspected}).");
                    if (string.IsNullOrWhiteSpace(req.DiscrepancyReason))
                        throw new BusinessRuleException("sourcing.reason_required", "Cần nhập lý do điều chỉnh số con thực giao khi đóng phiếu.");
                    reasonNote = req.DiscrepancyReason.Trim();
                    receipt.CloseReason = reasonNote;
                    receipt.UninspectedCount = uninspected;
                }
                else if (batch.IsCreditA1())
                {
                    throw new BusinessRuleException("sourcing.uninspected_units",
                        $"Phiếu còn {uninspected} con chưa kiểm (thực giao {delivered}, đã kiểm {inspected}); không được đóng thường khi còn con chưa kiểm.");
                }
                else
                {
                    receipt.UninspectedCount = uninspected;
                }
            }
            else
            {
                receipt.UninspectedCount = 0;
            }
            receipt.ClosedBy = me.UserId;
            completed = await FinalizeReceiptCoreAsync(receipt, lot, batch, po, now, "complete", reasonNote, ct);
        }, ct);
        if (completed is { } done && emailNotifier is not null)
            await emailNotifier.NotifyIncomingInspectionCompletedAsync(done.OperatorId, done.BatchCode, receiptNo,
                done.Accepted, done.Rejected, done.WeightG, ct);
        return await ReceiptAsync(receiptNo, ct);
    }

    private async Task<(long OperatorId, string BatchCode, int Accepted, int Rejected, long WeightG)> FinalizeReceiptCoreAsync(
        GoodsReceipt receipt, SupplyLot lot, Batch batch, ProcurementOrder po, DateTimeOffset now, string auditAction, string? reasonNote, CancellationToken ct)
    {
        var previousStatus = receipt.Status;
        receipt.Status = "Completed";
        receipt.CompletedAt = now;
        if (!string.IsNullOrWhiteSpace(reasonNote))
            receipt.RemoteReviewNote = reasonNote.Trim();
        await db.IncomingGradeAiAssessments.Where(a => a.ReceiptId == receipt.SupplyRecordId && a.InspectionId == null
            && a.Status != "Cancelled").ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, "Cancelled"), ct);
        await db.SaveChangesAsync(ct);

        await payables.EnsureCreatedInTxAsync(receipt, lot, po, batch, now, ct);

        var accepted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
            db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId)).SumAsync(r => r.AcceptedCount, ct);
        if (batch.IsSingleSupplierV2())
        {
            po.Status = accepted >= po.Quantity ? "Received" : "PartiallyReceived";
            if (accepted >= po.Quantity)
            {
                po.ShortageIncidentStatus = "Resolved";
            }
            else if (po.ShortageStartedAt is null && receipt.InspectionMode == "OnSite")
            {
                var repHours = po.ReplacementWindowHours ?? batch.SupplierReplacementWindowHours ?? 24;
                po.ShortageStartedAt = now;
                po.ReplacementDueAt = now.AddHours(repHours);
                po.ShortageIncidentStatus = "WithinWindow";
            }
            if (receipt.IsReplacementDelivery && receipt.DeliveryTimeliness is null)
            {
                receipt.VerifiedDeliveredAt ??= now;
                receipt.DeliveryTimeliness = po.ReplacementDueAt is null || receipt.VerifiedDeliveredAt <= po.ReplacementDueAt
                    ? "OnTime"
                    : (po.ShortageIncidentStatus == "AdminLateApproved" ? "AdminLateApproved" : "Late");
            }
        }
        else
        {
            po.Status = accepted >= po.Quantity ? "Received" : accepted > 0 ? "PartiallyReceived" : po.Status;
        }
        po.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await qc.CompleteAsync(QcAssignmentKinds.IncomingInspection, "GoodsReceipt", receipt.SupplyRecordId, ct);
        await audit.WriteAsync("goods_receipt", receipt.SupplyRecordId, auditAction, new { status = previousStatus },
            new { receipt.Status, receipt.AcceptedCount, receipt.RejectedCount, receipt.AcceptedWeightG, receipt.AcceptedWeightExactG, poStatus = po.Status, po.ShortageStartedAt, po.ReplacementDueAt, reason = reasonNote }, ct);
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
            if (batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.close_order_disabled",
                    "Lô một nhà cung cấp không hỗ trợ huỷ đơn hoặc chốt thiếu để chuyển sang vựa khác.");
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

    public async Task<ProcurementOrderResponse> ResolveShortageIncidentAsync(string poNo, ResolveShortageIncidentRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            if (!me.IsInRole(Roles.PlatformAdmin))
                throw new ForbiddenException("sourcing.admin_required", "Chỉ Admin mới được xử lý sự cố quá hạn giao bù.");
            var po = await db.ProcurementOrders
                         .FromSqlInterpolated($"SELECT * FROM dbo.supply_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'ProcurementOrder' AND po_no = {poNo}")
                         .SingleOrDefaultAsync(ct)
                     ?? throw new NotFoundException("sourcing.po_not_found", "Không tìm thấy đơn mua nguồn.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == po.BatchId, ct);
            if (!batch.IsSingleSupplierV2())
                throw new BusinessRuleException("sourcing.v2_only", "Chỉ xử lý sự cố giao bù cho đơn mua nguồn V2.");
            if (po.ShortageStartedAt is null)
                throw new BusinessRuleException("sourcing.no_shortage_incident", "Đơn mua nguồn chưa phát sinh sự cố giao bù.");
            var accepted = await db.GoodsReceipts.Where(r => r.Status == "Completed" &&
                db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == po.SupplyRecordId))
                .SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
            if (accepted >= po.Quantity)
                throw new BusinessRuleException("sourcing.po_fulfilled", "Đơn mua nguồn đã nhận đủ số con được cấp vốn.");

            var now = clock.GetUtcNow();
            var prev = po.ShortageIncidentStatus;
            po.ShortageIncidentStatus = req.Decision == "ApproveLateDelivery" ? "AdminLateApproved" : "InfeasibleEscalated";
            po.ShortageIncidentNote = req.Reason.Trim();
            po.ShortageIncidentResolvedBy = me.UserId;
            po.ShortageIncidentResolvedAt = now;
            po.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("procurement_order", po.SupplyRecordId, "shortage_resolution",
                new { status = prev },
                new { po.ShortageIncidentStatus, po.ShortageIncidentNote, po.ReplacementDueAt, accepted, po.Quantity }, ct);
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
        var po = await db.ProcurementOrders.AsNoTracking().Where(p => p.SupplyRecordId == lot.ProcurementOrderId)
            .Select(p => new { p.PoNo, p.SupplierPartyId }).SingleAsync(ct);
        var supplierName = await db.Parties.AsNoTracking().Where(p => p.PartyId == po.SupplierPartyId)
            .Select(p => p.LegalName).SingleAsync(ct);
        var payable = await db.SupplierPayables.AsNoTracking()
            .Where(p => p.ParentSupplyRecordId == r.SupplyRecordId)
            .Select(p => new { p.SupplyRecordId, p.PayableNo, p.PrincipalAmountVnd })
            .SingleOrDefaultAsync(ct);
        return new GoodsReceiptResponse(
            r.ReceiptNo, po.PoNo, lot.LotCode, lot.OriginRegion, lot.HarvestedOn, lot.DeclaredCount, lot.DeclaredWeightKg,
            r.ReceivedAt, r.Status, r.AcceptedCount, r.RejectedCount, r.AcceptedWeightG, r.QcUserId, r.CompletedAt,
            r.InspectionMode, r.RemoteSubmittedAt, r.RemoteReviewDueAt, r.RemoteReviewNote,
            po.SupplierPartyId, supplierName, lot.OriginNeedsReview, lot.DeclaredSpecies,
            r.ReplacementDeliveredCount ?? 0, r.UninspectedCount ?? 0, r.CloseReason, r.HandoverRef,
            r.AcceptedWeightExactG ?? r.AcceptedWeightG, payable?.SupplyRecordId, payable?.PayableNo,
            payable is null ? null : (long)payable.PrincipalAmountVnd,
            r.IsReplacementDelivery, r.VerifiedDeliveredAt, r.DeliveryTimeliness);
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
                ev?.CapturedAt,
                false,
                i.WeightSource,
                i.TareWeightG,
                i.ReplacesInspectionId,
                i.RejectionDisposition,
                i.QcRecordId);
        }).ToList();
    }

    private async Task<ProcurementOrderResponse> OrderResponseAsync(ProcurementOrder po, string batchCode, CancellationToken ct)
    {
        var supplier = await db.Parties.AsNoTracking().Where(p => p.PartyId == po.SupplierPartyId).Select(p => p.LegalName).SingleAsync(ct);
        var receiptRows = await (
            from r in db.GoodsReceipts.AsNoTracking()
            join l in db.SupplyLots.AsNoTracking() on r.SupplyLotId equals l.SupplyRecordId
            where l.ProcurementOrderId == po.SupplyRecordId && r.Status != "Cancelled"
            select new { r.Status, r.AcceptedCount, l.DeclaredCount }
        ).ToListAsync(ct);
        var received = po.SourcingTermsVersion == 2
            ? receiptRows.Where(r => r.Status == "Completed").Sum(r => r.AcceptedCount)
            : receiptRows.Sum(r => r.AcceptedCount);
        var pending = po.SourcingTermsVersion == 2
            ? receiptRows
                .Where(r => r.Status is "Inspecting" or "PendingVerification" or "Flagged")
                .Sum(r => r.DeclaredCount)
            : receiptRows
                .Where(r => r.Status is "Inspecting" or "PendingVerification" or "Flagged")
                .Sum(r => Math.Max(0, r.DeclaredCount - r.AcceptedCount));
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == po.BatchId, ct);
        var (plannedPrice, converted) = await ResolvePlannedSeedInfoAsync(batch, ct);
        var effectiveIncidentStatus = po.ShortageIncidentStatus == "WithinWindow" && po.ReplacementDueAt is { } due && clock.GetUtcNow() > due
            ? "Overdue"
            : po.ShortageIncidentStatus;
        return new ProcurementOrderResponse(
            po.PoNo, batchCode, po.SupplierPartyId, supplier, po.OrderedOn, po.AgreedSpec, po.Quantity, (long)po.UnitPrice,
            po.Status, received, po.ExpectedDeliveryDate,
            po.CreditDays, po.AgreementRef, po.PaymentTerms,
            po.PlannedUnitPrice is { } pp ? (long)pp : (plannedPrice > 0 ? plannedPrice : null),
            po.PriceVarianceReason, po.MinWeightG, po.MaxWeightG,
            po.Status == "Received" && received < po.Quantity,
            pending, converted,
            po.SourcingTermsVersion, po.TermsVersionNo, po.ReplacementWindowHours,
            po.ShortageStartedAt, po.ReplacementDueAt, effectiveIncidentStatus, po.ShortageIncidentNote,
            Math.Max(0, po.Quantity - received));
    }
}
