using System.Data;
using System.Text.RegularExpressions;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Features.Evidence;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

/// <summary>
/// Thiết lập Lô theo Business Rule v1.5 (WF-02): chế độ lô, điều khoản, chào giá theo quy cách, kế hoạch chi phí, mốc giải ngân,
/// gửi duyệt, huỷ Lô, ghi chi phí thực tế. Người nuôi soạn lô P; Admin soạn thay lô T và A.
/// </summary>
public sealed class BatchService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, PartyDirectory parties,
    PlatformParameters parameters, IBatchLifecycleHooks hooks, IFileStorage files, EvidenceImageProcessor images,
    RefundService refunds, CapitalPolicyService? capitalPolicies = null, IWorkflowEmailNotifier? emailNotifier = null, ILogger<BatchService>? log = null)
{
    private static readonly string[] Editable = ["Draft", "NeedsRevision"];
    private static readonly string[] Cancellable = ["Draft", "PendingApproval", "NeedsRevision", "Funding"];

    // ---------- quyền ----------
    private sealed record Actor(long UserId, long? OperatorId, bool IsOwner, bool IsAdmin);

    private async Task<Actor> ActorAsync(CancellationToken ct)
    {
        var userId = me.UserId;
        var isAdmin = me.IsInRole(Roles.PlatformAdmin) && await db.AppUserRoles.AnyAsync(r => r.UserId == userId && r.RoleCode == Roles.PlatformAdmin, ct);
        var member = await db.OperatorMembers.AsNoTracking().Include(m => m.User).SingleOrDefaultAsync(m => m.UserId == userId, ct);
        if (member is not null && (member.User.Status != "Active" ||
                                   !await db.AppUserRoles.AnyAsync(r => r.UserId == userId && r.RoleCode == Roles.OperatorMember, ct) ||
                                   (me.OperatorId is { } claimed && claimed != member.OperatorId)))
            member = null;
        if (member is null && !isAdmin)
            throw new ForbiddenException("batch.access_denied", "Bạn không có quyền truy cập hộ nuôi này.");
        return new Actor(userId, member?.OperatorId, member?.MemberRole == "Owner", isAdmin);
    }

    /// <summary>Lô P do chủ hộ nuôi sửa; lô T, A do Admin sửa (BR-020, BR-025).</summary>
    private static void RequireWriter(Batch batch, Actor actor)
    {
        if (batch.BatchMode == "P" ? !(actor.IsOwner && actor.OperatorId == batch.OperatorId) : !actor.IsAdmin)
            throw new ForbiddenException("batch.not_owner", batch.BatchMode == "P"
                ? "Lô này không thuộc hộ nuôi của bạn, hoặc bạn không phải chủ hộ."
                : "Chỉ Admin được sửa lô T và lô A.");
    }

    private static void RequireReader(Batch batch, Actor actor)
    {
        if (!actor.IsAdmin && actor.OperatorId != batch.OperatorId)
            throw new ForbiddenException("batch.not_owner", "Lô này không thuộc hộ nuôi của bạn.");
    }

    private Task<T> WriteAsync<T>(string? code, Func<Actor, Batch?, Task<T>> work, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            // Cùng thứ tự khoá ở mọi nơi: chuỗi audit, hộ nuôi, rồi Lô.
            await audit.LockAsync(ct);
            var actor = await ActorAsync(ct);
            Batch? batch = null;
            if (code is not null)
            {
                var operatorId = await db.Batches.Where(b => b.BatchCode == code).Select(b => (long?)b.OperatorId).SingleOrDefaultAsync(ct)
                                 ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT operator_id FROM dbo.operator WITH (UPDLOCK, HOLDLOCK) WHERE operator_id = {operatorId}", ct);
                batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {code}").SingleAsync(ct);
                RequireWriter(batch, actor);
            }
            return await work(actor, batch);
        }, ct, IsolationLevel.Serializable);

    // ---------- tạo và sửa ----------
    /// <summary>Người nuôi tạo lô P (BR-005, BR-018). Hồ sơ người nuôi phải đã được duyệt.</summary>
    public Task<BatchResponse> CreateAsync(BatchRequest req, CancellationToken ct)
        => WriteAsync(null, async (actor, _) =>
        {
            Validate(req);
            if (!actor.IsOwner || actor.OperatorId is not { } operatorId)
                throw new ForbiddenException("batch.owner_required", "Chỉ chủ hộ nuôi được tạo lô.");
            var farm = await db.Operators.SingleAsync(o => o.OperatorId == operatorId, ct);
            if (farm.Status != "Approved")
                throw new BusinessRuleException("batch.operator_not_approved", "Hồ sơ người nuôi phải được duyệt trước khi tạo Lô (BR-005).");
            var partyId = await parties.PartyIdOfOperatorAsync(operatorId, ct);
            if (!await parties.HasActiveRoleAsync(partyId, PartnerRoleTypes.Farmer, ct))
                throw new BusinessRuleException("batch.farmer_role_inactive", "Vai trò người nuôi đang tạm dừng hoặc chưa có hiệu lực (BR-006).");
            await RequireNewBatchAllowedAsync(db, operatorId, ct);
            var batch = NewBatch(await NextCodeAsync("P", ct), "P", operatorId, partyId);
            batch.MinContribution = await parameters.GetVndAsync(ParamKeys.MinContributionVnd, batch.CreatedAt, ct);
            if (req.HasHolding)
            {
                batch.SourcingPolicy = "CreditA1";
                batch.SourcingTermsVersion = 2;
                batch.PayablePolicyVersion = 2;
                batch.SupplierTermsVersion = 1;
                batch.SupplierAgreementStatus = "Draft";
            }
            await ApplyTermsAsync(batch, req, ct);
            return await FinishCreateAsync(batch, ct);
        }, ct);

    /// <summary>Admin tạo lô T hoặc A (BR-018…020). Lô T: CrabShare là đơn vị thực hiện; lô A: nhà cung cấp được kết nối.</summary>
    public Task<BatchResponse> CreateForAdminAsync(AdminBatchRequest req, CancellationToken ct)
        => WriteAsync(null, async (actor, _) =>
        {
            Validate(req);
            Validate(req.Terms);
            if (!actor.IsAdmin) throw new ForbiddenException("batch.admin_required", "Chỉ Admin tạo lô T và lô A.");
            await RequireNewBatchAllowedAsync(db, req.OperatorId, ct);
            var farm = await db.Operators.SingleOrDefaultAsync(o => o.OperatorId == req.OperatorId, ct)
                       ?? throw new NotFoundException("operator.not_found", "Không tìm thấy hộ nuôi vận hành Lô.");
            if (farm.Status != "Approved")
                throw new BusinessRuleException("batch.operator_not_approved", "Hộ nuôi vận hành Lô phải được duyệt.");
            long executor;
            if (req.BatchMode == "T")
            {
                executor = await parties.PlatformPartyIdAsync(ct);
            }
            else
            {
                if (req.SupplierPartyId is not { } supplier)
                    throw new BusinessRuleException("batch.supplier_required", "Lô A phải chọn nhà cung cấp được kết nối.");
                if (!await db.Parties.AnyAsync(p => p.PartyId == supplier && p.VerificationStatus == "Verified", ct) ||
                    !await parties.HasActiveRoleAsync(supplier, PartnerRoleTypes.Supplier, ct))
                    throw new BusinessRuleException("batch.supplier_invalid", "Nhà cung cấp phải đã xác minh và có vai trò nhà cung cấp đang hoạt động.");
                executor = supplier;
            }
            var batch = NewBatch(await NextCodeAsync(req.BatchMode, ct), req.BatchMode, req.OperatorId, executor);
            // Lô T, A không gọi vốn và không có thù lao người nuôi (BR-020).
            req.Terms.MinViableCapital = null;
            req.Terms.MinPreorderRatioPct = null;
            req.Terms.RemunerationTiers = [];
            req.Terms.SurvivalThresholdPct = null;
            req.Terms.BaseRemunerationPct = null;
            await ApplyTermsAsync(batch, req.Terms, ct);
            batch.OperatorSharePct = 0;
            // BR-201: tỷ lệ hoa hồng của lô A theo hợp đồng đại lý.
            batch.CommissionPct = req.BatchMode == "A" ? req.CommissionPct ?? 0 : null;
            return await FinishCreateAsync(batch, ct);
        }, ct);

    public Task<BatchResponse> CreateGradingTestAsync(CancellationToken ct)
        => WriteAsync(null, async (actor, _) =>
        {
            if (!actor.IsOwner || actor.OperatorId is not { } operatorId)
                throw new ForbiddenException("batch.owner_required", "Chỉ chủ hộ được tạo lô thử nghiệm.");
            var existing = await db.Batches.SingleOrDefaultAsync(b => b.OperatorId == operatorId && b.BatchMode == "X", ct);
            if (existing is not null) return await ResponseAsync(existing, ct, canWrite: false);
            var party = await parties.PartyIdOfOperatorAsync(operatorId, ct);
            if (!await db.Operators.AnyAsync(o => o.OperatorId == operatorId && o.Status == "Approved", ct)
                || !await parties.HasActiveRoleAsync(party, PartnerRoleTypes.Farmer, ct))
                throw new BusinessRuleException("batch.farm_inactive", "Hộ nuôi chưa được duyệt hoặc đang tạm dừng.");
            var batch = NewBatch(Codes.New("GT-", 8), "X", operatorId, party);
            batch.GradeAiPrefix = batch.BatchCode;
            batch.Title = "GradeAI · Lô thử phân hạng";
            batch.Status = "GradingTest";
            batch.CrabType = "FatteningMudCrab";
            batch.CycleDays = batch.RestockCutoffDays = 1;
            batch.HasHolding = false;
            batch.SeedQuantity = 6;
            db.Batches.Add(batch);
            await db.SaveChangesAsync(ct);
            for (var n = 1; n <= batch.SeedQuantity; n++)
                db.CrabUnits.Add(new CrabUnit {
                    BatchId = batch.BatchId, CrabCode = Codes.New("GT", 10), GradeAiTag = $"{batch.BatchCode}-{n:D3}",
                    IsGradingTest = true, Species = "Cua biển", Sex = "Unknown", Maturity = "Unknown",
                    ReceivedAt = batch.CreatedAt, CreatedAt = batch.CreatedAt, UpdatedAt = batch.CreatedAt
                });
            await db.SaveChangesAsync(ct);
            await parties.AddParticipantAsync(batch.BatchId, party, ParticipantRoles.Executor, ct);
            var result = await ResponseAsync(batch, ct, canWrite: false);
            await audit.WriteAsync("batch", batch.BatchId, "create_grading_test", null, result, ct);
            return result;
        }, ct);

    /// <summary>
    /// Mã Lô đọc được: chế độ, năm tháng, số thứ tự trong tháng (P-2612-01). Mã còn nằm trên hợp đồng, nội dung chuyển khoản và đường dẫn,
    /// nên không dùng chuỗi ngẫu nhiên. Chỉ gọi trong <see cref="WriteAsync"/>: giao dịch đã khoá nên hai người tạo cùng lúc không trùng số (BR-027).
    /// </summary>
    private async Task<string> NextCodeAsync(string mode, CancellationToken ct)
    {
        var prefix = $"{mode}-{clock.GetUtcNow().ToOffset(VnOffset):yyMM}-";
        var used = await db.Batches.AsNoTracking().Where(b => b.BatchCode.StartsWith(prefix)).Select(b => b.BatchCode).ToListAsync(ct);
        var last = used.Select(c => int.TryParse(c.AsSpan(prefix.Length), out var n) ? n : 0).DefaultIfEmpty().Max();
        return $"{prefix}{last + 1:D2}";
    }

    private Batch NewBatch(string code, string mode, long operatorId, long executorPartyId)
    {
        var now = clock.GetUtcNow();
        return new Batch
        {
            BatchCode = code, BatchMode = mode, OperatorId = operatorId, ExecutorPartyId = executorPartyId,
            Status = "Draft", FarTrancheMinVnd = 0, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 0, OfftakeDepositPct = 10,
            MinContribution = 1, MinViableCapital = 1, TargetCapital = 1, MaxCapital = 1, ExpectedOutputKg = 1,
            CreatedAt = now, UpdatedAt = now,
        };
    }

    internal static async Task RequireNewBatchAllowedAsync(AppDbContext db, long operatorId, CancellationToken ct)
    {
        if (await db.OperatorCreationRestrictions.AsNoTracking().AnyAsync(r => r.OperatorId == operatorId && r.Status == "Active", ct))
            throw new BusinessRuleException("batch.creation_restricted", "Trại đang bị tạm khóa tạo lô mới. Liên hệ Admin để xem xét.");
    }

    private async Task<BatchResponse> FinishCreateAsync(Batch batch, CancellationToken ct)
    {
        db.Batches.Add(batch);
        await db.SaveChangesAsync(ct);
        await SaveOffersAndTiersAsync(batch, pendingOffers, pendingTiers, ct);
        await parties.AddParticipantAsync(batch.BatchId, batch.ExecutorPartyId!.Value, ParticipantRoles.Executor, ct);
        await SyncPlannedSupplierAsync(batch, pendingSupplier, ct);
        var response = await ResponseAsync(batch, ct);
        await audit.WriteAsync("batch", batch.BatchId, "create", null, response, ct);
        return response;
    }

    public Task<BatchResponse> UpdateAsync(string code, BatchRequest req, CancellationToken ct)
        => WriteAsync(code, async (_, batch) =>
        {
            Validate(req);
            RequireEditable(batch!);
            var before = await ResponseAsync(batch!, ct);
            if (batch!.BatchMode != "P")
            {
                req.MinViableCapital = null;
                req.MinPreorderRatioPct = null;
                req.RemunerationTiers = [];
                req.SurvivalThresholdPct = null;
                req.BaseRemunerationPct = null;
            }
            await ApplyTermsAsync(batch, req, ct);
            await SaveOffersAndTiersAsync(batch, pendingOffers, pendingTiers, ct);
            await SyncPlannedSupplierAsync(batch, pendingSupplier, ct);
            var after = await ResponseAsync(batch, ct);
            await audit.WriteAsync("batch", batch.BatchId, "update", before, after, ct);
            return after;
        }, ct);

    // Chào giá, bậc thù lao và nhà cung cấp dự kiến đã kiểm tra, chờ lưu cùng Lô.
    private List<Offer> pendingOffers = [];
    private List<RemunerationTier> pendingTiers = [];
    private (long PartyId, string ApprovalStatus)? pendingSupplier;

    // Điều kiện mở lô P do hệ thống đặt. Mỗi phần vốn phải đủ cho một con nguyên.
    private const short ModePSourcingDays = 3;
    private const decimal ModePMinimumRatio = 0.80m;
    public const int MinModePPlannedQuantity = 10;
    public const int MinModePFundingWindowDays = 7;
    public const int MaxModePFundingWindowDays = 14;
    public const long MinModePCostItemAmountVnd = 1_000L;
    private const string PlannedSupplierScope = "Nguồn cua dự kiến";

    public static void ValidateModePFundingDeadline(DateTimeOffset? deadline, DateTimeOffset now)
    {
        if (deadline is not { } value) return;
        var todayVn = DateOnly.FromDateTime(now.ToOffset(VnOffset).DateTime);
        var deadlineVn = DateOnly.FromDateTime(value.ToOffset(VnOffset).DateTime);
        if (deadlineVn < todayVn.AddDays(MinModePFundingWindowDays))
            throw new BusinessRuleException("batch.invalid_funding_deadline", $"Hạn góp vốn phải từ {MinModePFundingWindowDays} ngày tới trở đi.");
        if (deadlineVn > todayVn.AddDays(MaxModePFundingWindowDays))
            throw new BusinessRuleException("batch.invalid_funding_deadline",
                $"Hạn góp vốn tối đa trong vòng {MaxModePFundingWindowDays} ngày tới.");
    }

    private async Task ApplyTermsAsync(Batch batch, BatchRequest req, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var todayVn = DateOnly.FromDateTime(now.ToOffset(VnOffset).DateTime);
        bool hasHolding;
        short cycleDays;
        short restockCutoffDays;
        short sourcingLeadDays;
        string settlementBasis;
        DateOnly? expectedReceiptDate;

        if (batch.BatchMode == "P")
        {
            if (req.PlannedQuantity < MinModePPlannedQuantity)
                throw new BusinessRuleException("batch.min_planned_quantity",
                    $"Số cua nuôi tối thiểu cho một lô là {MinModePPlannedQuantity} con.");
            if (!req.HasHolding)
                throw new BusinessRuleException("batch.mode_p_requires_holding", "Lô hợp tác (chế độ P) bắt buộc nuôi lưu giữ trong hệ thống hộp RAS.");
            var (minDays, maxDays) = HoldingRules.DayBounds(req.CrabType);
            if (req.HoldingDays is not { } holdingDays || holdingDays < minDays || holdingDays > maxDays)
                throw new BusinessRuleException("batch.invalid_holding_days", $"Số ngày nuôi cho loại cua này phải từ {minDays} đến {maxDays} ngày.");
            sourcingLeadDays = ModePSourcingDays;
            if (req.SurvivalThresholdPct is not { } survival || survival < 75m || survival > 95m)
                throw new BusinessRuleException("batch.invalid_survival_threshold", "Ngưỡng tỷ lệ sống cam kết phải từ 75% đến 95%.");
            if (req.BaseRemunerationPct is not { } baseRate || baseRate < 10m || baseRate > 30m)
                throw new BusinessRuleException("batch.invalid_remuneration_rate", "Tỷ lệ thù lao công nuôi phải từ 10% đến 30%.");
            var modePPolicy = capitalPolicies is not null
                ? await capitalPolicies.GetEffectiveAsync(req.CrabType, batch.FundingOpenAt ?? batch.ApprovedAt, ct)
                : CapitalPolicyService.FallbackFor(req.CrabType);
            if (req.MinPlannedQuantity is { } minQty)
            {
                var minAllowed = Math.Max(MinModePPlannedQuantity, (int)decimal.Ceiling(req.PlannedQuantity * (modePPolicy.MinViableRatioMinPct / 100m)));
                var maxAllowed = Math.Min(req.PlannedQuantity, (int)decimal.Floor(req.PlannedQuantity * (modePPolicy.MinViableRatioMaxPct / 100m)));
                if (maxAllowed < minAllowed) maxAllowed = req.PlannedQuantity;
                if (minQty < minAllowed || minQty > maxAllowed)
                    throw new BusinessRuleException("batch.invalid_min_planned_quantity",
                        $"Quy mô tối thiểu mở Lô phải từ {minAllowed} đến {maxAllowed} con ({modePPolicy.MinViableRatioMinPct:0.#}%–{modePPolicy.MinViableRatioMaxPct:0.#}% sản lượng mục tiêu).");
                batch.MinPlannedQuantity = minQty;
            }
            else if (batch.BatchId == 0)
            {
                batch.MinPlannedQuantity = null;
            }
            if (!string.IsNullOrWhiteSpace(req.SeedPayoutMode))
            {
                EnsurePayoutModeAllowed(req.SeedPayoutMode, modePPolicy);
                batch.SeedPayoutMode = req.SeedPayoutMode;
            }
            ValidateModePFundingDeadline(req.FundingDeadline, now);
            hasHolding = true;
            cycleDays = holdingDays;
            restockCutoffDays = (short)Math.Max(1, holdingDays / 2);
            settlementBasis = "StandardCost";
            expectedReceiptDate = null; // Đặt ngày nhận theo hạn chốt vốn khi duyệt (BR-050).
        }
        else
        {
            if (req.ExpectedReceiptDate is not { } receiptDate || receiptDate <= todayVn)
                throw new BusinessRuleException("batch.receipt_date_past", "Ngày nhận hàng dự kiến phải ở tương lai.");
            if (req.ExpectedAvgWeightG is null)
                throw new BusinessRuleException("batch.invalid_data", "Cần khai khối lượng trung bình dự kiến mỗi con.");
            hasHolding = req.HasHolding;
            cycleDays = req.HasHolding ? req.HoldingDays!.Value : (short)1;
            restockCutoffDays = req.RestockCutoffDays ?? 15;
            sourcingLeadDays = req.SourcingLeadDays ?? 3;
            settlementBasis = req.SettlementBasis;
            expectedReceiptDate = receiptDate;
        }

        if (hasHolding)
            await EnsureFreeBoxesAsync(batch.OperatorId, batch.BatchId == 0 ? null : batch.BatchId, req.PlannedQuantity, ct);

        // Địa điểm xuất hàng thuộc đơn vị thực hiện (lô P, A) hoặc hộ nuôi vận hành (lô T), có toạ độ (BR-084).
        var ownerParties = new List<long> { batch.ExecutorPartyId!.Value, await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct) };
        PartySite site;
        if (req.DispatchSiteId is { } siteId)
            site = await db.PartySites.SingleOrDefaultAsync(s => s.PartyRecordId == siteId && ownerParties.Contains(s.PartyId) && s.Status == "Active", ct)
                   ?? throw new NotFoundException("batch.site_not_found", "Không tìm thấy địa điểm xuất hàng của đơn vị thực hiện.");
        else
            site = await db.PartySites.Where(s => ownerParties.Contains(s.PartyId) && s.Status == "Active" && (s.SiteType == "Farm" || s.SiteType == "Warehouse"))
                       .OrderByDescending(s => s.IsDefault).ThenBy(s => s.SiteType == "Farm" ? 0 : 1).FirstOrDefaultAsync(ct)
                   ?? throw new BusinessRuleException("batch.site_required", "Đơn vị thực hiện chưa có trại hoặc kho; hãy khai địa điểm trước.");
        if (site.SiteType is not ("Farm" or "Warehouse"))
            throw new BusinessRuleException("batch.site_type", "Địa điểm xuất hàng phải là trại hoặc kho.");
        if (site.Latitude is null)
            throw new BusinessRuleException("batch.site_coordinates", "Địa điểm xuất hàng phải có vĩ độ, kinh độ để tính khoảng cách giao (BR-084).");

        var offers = await BuildOffersAsync(batch, req, ct);
        pendingSupplier = await ResolvePlannedSupplierAsync(req, now, ct);
        var minOffer = (long)offers.Min(o => o.PricePerKg);
        long floorPricePerKg;
        if (req.FloorPricePerKg is { } explicitFloor)
        {
            if (explicitFloor < 50_000L || explicitFloor > 5_000_000L)
                throw new BusinessRuleException("batch.offer_price_out_of_range", "Giá sàn phải từ 50.000 đến 5.000.000 đ/kg.");
            if (explicitFloor > minOffer)
                throw new BusinessRuleException("batch.floor_above_offer", "Giá sàn không được cao hơn giá thấp nhất trong các chào giá (BR-045).");
            floorPricePerKg = explicitFloor;
        }
        else if (batch.BatchMode == "P")
        {
            floorPricePerKg = Math.Clamp((long)decimal.Round(minOffer * 0.85m / 1000m, 0, MidpointRounding.AwayFromZero) * 1000L, 50_000L, minOffer);
        }
        else
        {
            throw new BusinessRuleException("batch.offer_price_out_of_range", "Giá sàn phải từ 50.000 đến 5.000.000 đ/kg.");
        }

        var grade2Discount = req.Grade2DiscountPct ?? await Grade2Pricing.DiscountOfAsync(batch, parameters, ct);
        if (req.Grade2DiscountPct is not null)
        {
            if (grade2Discount != decimal.Round(grade2Discount, 2))
                throw new BusinessRuleException("batch.grade2_discount_out_of_range", "Mức giảm giá cua loại 2 tối đa 2 chữ số sau dấu phẩy.");
            await Grade2Pricing.EnsureInRangeAsync(grade2Discount, parameters, now, ct);
        }
        var tiers = batch.BatchMode == "P" ? BuildTiers(req) : [];
        var avgWeightG = req.ExpectedAvgWeightG ?? (int)Math.Round(
            offers.Where(o => o.Spec.SizeCode != "OUT").DefaultIfEmpty(offers[0]).Average(o => o.ConversionWeightG),
            MidpointRounding.AwayFromZero);

        batch.Title = req.Title.Trim();
        batch.CrabType = req.CrabType;
        batch.SeedQuantity = req.PlannedQuantity;
        batch.HasHolding = hasHolding;
        batch.CycleDays = cycleDays;
        batch.RestockCutoffDays = restockCutoffDays;
        batch.SourcingLeadDays = sourcingLeadDays;
        batch.ExpectedAvgWeightG = avgWeightG;
        batch.ExpectedOutputKg = decimal.Round(req.PlannedQuantity * (decimal)avgWeightG / 1000m, 3);
        batch.ExpectedGrade = req.ExpectedGrade?.Trim();
        // Mọi Lô P có cùng số ngày bán theo tham số nền tảng; người nuôi không chọn.
        batch.SaleDays = batch.BatchMode == "P"
            ? (short)await parameters.GetOrDefaultAsync(ParamKeys.SaleDays, ParamKeys.CostNormDefaults[ParamKeys.SaleDays], now, ct)
            : req.SaleDays;
        batch.DeliveryRadiusKm = req.DeliveryRadiusKm;
        batch.FarTrancheMinVnd = 0;
        batch.AllowLocalRemainder = false;
        batch.DispatchSiteId = site.PartyRecordId;
        batch.ExpectedReceiptDate = expectedReceiptDate;
        if (batch.BatchMode == "P" && req.FundingDeadline is { } draftDeadline)
            batch.FundingDeadline = draftDeadline.ToUniversalTime();
        batch.MinViableBasis = batch.BatchMode == "P" || string.IsNullOrWhiteSpace(req.MinViableBasis) ? null : req.MinViableBasis.Trim();
        batch.SurvivalThresholdPct = req.SurvivalThresholdPct;
        batch.BaseRemunerationPct = req.BaseRemunerationPct;
        batch.OperatorSharePct = req.BaseRemunerationPct ?? 0;
        batch.FloorPricePerKg = floorPricePerKg;
        batch.Grade2DiscountPct = grade2Discount;
        batch.OfftakeBuyerPartyId = req.OfftakeBuyerPartyId;
        batch.SettlementBasis = settlementBasis;
        if (batch.IsSingleSupplierV2())
            await ApplyV2SourcingTermsAsync(batch, req, todayVn, ct);
        // Sửa sản lượng cũng làm thay đổi phần vốn tối thiểu của bản nháp đã có dự toán.
        if (batch.BatchMode == "P")
        {
            if (batch.BatchId != 0 && await CostAsync(batch.BatchId, ct) is { } cost)
            {
                if (batch.IsSingleSupplierV2() && cost.Status == "Draft")
                {
                    cost.SupplierPartyId = batch.SupplierPartyId;
                    cost.SupplierPriceValidUntil = batch.SupplierPriceValidUntil;
                    cost.SupplierAgreementDocId = batch.SupplierAgreementDocId;
                    cost.SourcingTermsVersionNo = batch.SupplierTermsVersion;
                    var seedItem = cost.StandardCostItems.FirstOrDefault(i => i.Category == "Seed");
                    if (seedItem is not null && batch.InputRepresentativeWeightG is > 0)
                    {
                        var syncKg = decimal.Round(batch.SeedQuantity * (decimal)batch.InputRepresentativeWeightG.Value / 1000m, 3, MidpointRounding.AwayFromZero);
                        seedItem.Quantity = syncKg;
                        var bDef = InputWeightBrackets.Find(batch.InputWeightBracketId);
                        if (bDef is not null)
                            seedItem.Basis = $"Khoảng {bDef.Label} (~{bDef.RepresentativeG}g) × {batch.SeedQuantity} con";
                        // Đổi số cua hoặc số ngày nuôi thì cập nhật lại số kg thức ăn tự tính (giữ nguyên nếu người nuôi đã tự chỉnh).
                        if (cost.StandardCostItems.FirstOrDefault(i => i.Category == "Feed" && CostNormEvaluator.IsKg(i.Unit)) is { } feedItem
                            && (string.IsNullOrWhiteSpace(feedItem.Basis) || feedItem.Basis.StartsWith("Tự tính:", StringComparison.Ordinal)))
                        {
                            var norms = await CostNormEvaluator.LoadAsync(parameters, now, ct);
                            feedItem.Quantity = CostNormEvaluator.FeedKg(syncKg, CostNormEvaluator.EffectiveFeedDays(batch, norms), norms);
                            feedItem.Basis = CostNormEvaluator.FeedBasis(batch, syncKg, norms);
                        }
                    }
                }
                ApplyCostTotals(batch, cost);
            }
        }
        else
            batch.MinViableCapital = Math.Max(1, (long)batch.TargetCapital);
        // BR-077: tỷ lệ đặt trước tối thiểu riêng của Lô P (mặc định 0% cho RAS v2; Lô T, A không gọi vốn).
        batch.MinPreorderRatioPct = batch.BatchMode == "P" ? (req.MinPreorderRatioPct ?? 0m) : null;
        batch.UpdatedAt = now;
        pendingOffers = offers;
        pendingTiers = tiers;
    }

    private async Task<List<Offer>> BuildOffersAsync(Batch batch, BatchRequest req, CancellationToken ct)
    {
        var codes = req.Offers.Select(o => o.SpecCode.Trim().ToUpperInvariant()).ToList();
        var specs = await db.ProductSpecifications.AsNoTracking().Where(s => codes.Contains(s.SpecCode) && s.Status == "Active")
            .ToDictionaryAsync(s => s.SpecCode, ct);
        var sizeRules = await SizeRulesAsync(req.CrabType, ct);
        var now = clock.GetUtcNow();
        var offers = new List<Offer>();
        foreach (var o in req.Offers)
        {
            Validate(o);
            if (!specs.TryGetValue(o.SpecCode.Trim().ToUpperInvariant(), out var spec))
                throw new NotFoundException("batch.spec_not_found", $"Không có quy cách {o.SpecCode}.");
            if (spec.CrabType != req.CrabType)
                throw new BusinessRuleException("batch.spec_crab_type", $"Quy cách {spec.SpecCode} không cùng loại cua với Lô (BR-028).");
            if (batch.BatchMode == "P" && (o.PricePerKg < 50_000L || o.PricePerKg > 5_000_000L))
                throw new BusinessRuleException("batch.offer_price_out_of_range", $"Giá chào {spec.SpecCode} phải từ 50.000 đến 5.000.000 đ/kg.");

            int conversionWeightG;
            if (o.ConversionWeightG is { } cw)
                conversionWeightG = cw;
            else if (batch.BatchMode == "P")
                conversionWeightG = DeriveConversionWeightG(spec.SizeCode, sizeRules);
            else
                throw new BusinessRuleException("batch.invalid_data", $"Cần khai khối lượng quy đổi cho quy cách {spec.SpecCode}.");

            int offeredQuantity;
            if (o.OfferedQuantity is { } oq)
            {
                if (batch.BatchMode == "P" && oq > req.PlannedQuantity)
                    throw new BusinessRuleException("batch.offer_exceeds_planned",
                        $"Số lượng chào bán của quy cách {spec.SpecCode} ({oq} con) không được vượt sản lượng kế hoạch ({req.PlannedQuantity} con).");
                offeredQuantity = oq;
            }
            else if (batch.BatchMode == "P")
                offeredQuantity = req.PlannedQuantity;
            else
                throw new BusinessRuleException("batch.invalid_data", $"Cần khai số lượng chào bán cho quy cách {spec.SpecCode}.");

            offers.Add(new Offer
            {
                SpecId = spec.OfferRecordId, Spec = spec, PricePerKg = o.PricePerKg, ConversionWeightG = conversionWeightG,
                OfferedQuantity = offeredQuantity, RefMinPricePerKg = spec.RefMinPricePerKg, RefMaxPricePerKg = spec.RefMaxPricePerKg,
                RefMapePct = spec.RefMapePct, CreatedAt = now,
            });
        }
        if (batch.BatchMode == "P" && !offers.Any(o => o.Spec.SizeCode != "OUT"))
            throw new BusinessRuleException("batch.commercial_offer_required", "Lô P cần ít nhất một mức giá bán thương phẩm.");
        if (batch.BatchMode == "P" && (req.InputWeightBracketId is not null || req.InputAvgWeightG is not null))
        {
            var inputBracket = InputWeightBrackets.Find(req.InputWeightBracketId)
                ?? InputWeightBrackets.FindByRepresentativeG(req.InputAvgWeightG);
            var minWeightG = inputBracket?.MinG ?? req.InputAvgWeightG ?? 0m;
            ValidateOfferSizesAgainstInputWeight(minWeightG, offers.Select(o => (o.Spec.SizeCode, o.Spec.Name)).ToList(), sizeRules);
        }
        // BR-043: trong cùng size, hạng cao hơn không rẻ hơn; trong cùng hạng, size lớn hơn không rẻ hơn.
        foreach (var a in offers)
        foreach (var b in offers)
        {
            var sameSizeHigherGrade = a.Spec.SizeRank == b.Spec.SizeRank && a.Spec.GradeRank > b.Spec.GradeRank;
            var sameGradeLargerSize = a.Spec.GradeRank == b.Spec.GradeRank && a.Spec.SizeRank > b.Spec.SizeRank;
            if ((sameSizeHigherGrade || sameGradeLargerSize) && a.PricePerKg < b.PricePerKg)
                throw new BusinessRuleException("batch.offer_price_order",
                    $"Giá {a.Spec.Name} không được thấp hơn giá {b.Spec.Name} (BR-043).");
        }
        return offers;
    }

    private static int DeriveConversionWeightG(string sizeCode, IReadOnlyList<GradeRule> sizeRules)
    {
        if (string.Equals(sizeCode, "OUT", StringComparison.OrdinalIgnoreCase))
        {
            var minLo = sizeRules.Where(r => r.LowerBound.HasValue).Select(r => r.LowerBound!.Value).DefaultIfEmpty(200m).Min();
            return Math.Max(100, (int)decimal.Round(minLo - 25m, 0, MidpointRounding.AwayFromZero));
        }
        var rule = sizeRules.FirstOrDefault(r => string.Equals(r.ResultLabel, sizeCode, StringComparison.OrdinalIgnoreCase));
        if (rule is { LowerBound: { } lo, UpperBound: { } hi })
            return (int)decimal.Round((lo + hi) / 2m, 0, MidpointRounding.AwayFromZero);
        if (rule is { LowerBound: { } loOnly, UpperBound: null })
            return (int)decimal.Round(loOnly + 50m, 0, MidpointRounding.AwayFromZero);
        return sizeCode.ToUpperInvariant() switch
        {
            "M" => 250,
            "L" => 325,
            "XL" => 375,
            "XXL" => 450,
            "OUT" => 175,
            _ => 300,
        };
    }

    private static List<RemunerationTier> BuildTiers(BatchRequest req)
    {
        if (req.SurvivalThresholdPct is not { } threshold || req.BaseRemunerationPct is not { } baseRate)
            throw new BusinessRuleException("batch.remuneration_required", "Lô P phải khai ngưỡng tỷ lệ sống và tỷ lệ thù lao cơ sở (BR-046).");
        List<RemunerationTierRequest> requested;
        if (req.RemunerationTiers.Count == 0)
        {
            var hardFloor = Math.Min(70m, Math.Max(0m, threshold - 5m));
            requested = threshold <= 0
                ? [new RemunerationTierRequest { SurvivalFromPct = 0, SurvivalToPct = 100, RatePct = baseRate }]
                : hardFloor > 0
                    ? [
                        new RemunerationTierRequest { SurvivalFromPct = 0, SurvivalToPct = hardFloor, RatePct = 0m },
                        new RemunerationTierRequest { SurvivalFromPct = hardFloor, SurvivalToPct = threshold, RatePct = decimal.Round(baseRate / 2, 2) },
                        new RemunerationTierRequest { SurvivalFromPct = threshold, SurvivalToPct = 100, RatePct = baseRate },
                      ]
                    : [
                        new RemunerationTierRequest { SurvivalFromPct = 0, SurvivalToPct = threshold, RatePct = decimal.Round(baseRate / 2, 2) },
                        new RemunerationTierRequest { SurvivalFromPct = threshold, SurvivalToPct = 100, RatePct = baseRate },
                      ];
        }
        else
        {
            requested = req.RemunerationTiers;
        }
        var tiers = requested.OrderBy(t => t.SurvivalFromPct).ToList();
        ValidateTiers(tiers, threshold, baseRate);
        return tiers.Select((t, i) => new RemunerationTier
        {
            TierNo = (byte)(i + 1), SurvivalFromPct = t.SurvivalFromPct, SurvivalToPct = t.SurvivalToPct, RatePct = t.RatePct,
        }).ToList();
    }

    /// <summary>BR-046, BR-047: các bậc phủ liên tục 0–100%, không chồng lấn; tỷ lệ sống thấp hơn không có thù lao cao hơn;
    /// bậc từ ngưỡng trở lên có tỷ lệ cơ sở.</summary>
    internal static void ValidateTiers(IReadOnlyList<RemunerationTierRequest> tiers, decimal threshold, decimal baseRate)
    {
        if (tiers.Count == 0 || tiers[0].SurvivalFromPct != 0 || tiers[^1].SurvivalToPct != 100)
            throw new BusinessRuleException("batch.tier_coverage", "Các bậc thù lao phải phủ từ 0% tới 100% tỷ lệ sống (BR-047).");
        for (var i = 0; i < tiers.Count; i++)
        {
            if (tiers[i].SurvivalFromPct >= tiers[i].SurvivalToPct)
                throw new BusinessRuleException("batch.tier_range", "Mỗi bậc phải có cận dưới nhỏ hơn cận trên.");
            if (i > 0 && tiers[i].SurvivalFromPct != tiers[i - 1].SurvivalToPct)
                throw new BusinessRuleException("batch.tier_coverage", "Các bậc thù lao phải liền nhau, không hở, không chồng lấn (BR-047).");
            if (i > 0 && tiers[i].RatePct < tiers[i - 1].RatePct)
                throw new BusinessRuleException("batch.tier_order", "Bậc có tỷ lệ sống thấp hơn không được có tỷ lệ thù lao cao hơn (BR-046).");
            if (tiers[i].SurvivalFromPct >= threshold && tiers[i].RatePct != baseRate)
                throw new BusinessRuleException("batch.tier_base", "Bậc từ ngưỡng tỷ lệ sống trở lên phải có tỷ lệ thù lao cơ sở (BR-047).");
        }
        if (threshold > 0 && !tiers.Any(t => t.SurvivalFromPct == threshold))
            throw new BusinessRuleException("batch.tier_threshold", "Phải có một bậc bắt đầu đúng ở ngưỡng tỷ lệ sống.");
    }

    private async Task SaveOffersAndTiersAsync(Batch batch, List<Offer> offers, List<RemunerationTier> tiers, CancellationToken ct)
    {
        db.Offers.RemoveRange(await db.Offers.Where(o => o.BatchId == batch.BatchId).ToListAsync(ct));
        db.RemunerationTiers.RemoveRange(await db.RemunerationTiers.Where(t => t.BatchId == batch.BatchId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        var now = clock.GetUtcNow();
        foreach (var o in offers)
        {
            db.Offers.Add(new Offer
            {
                BatchId = batch.BatchId, SpecId = o.SpecId, PricePerKg = o.PricePerKg, ConversionWeightG = o.ConversionWeightG,
                OfferedQuantity = o.OfferedQuantity, RefMinPricePerKg = o.RefMinPricePerKg, RefMaxPricePerKg = o.RefMaxPricePerKg,
                RefMapePct = o.RefMapePct, CreatedAt = now,
            });
        }
        foreach (var t in tiers)
        {
            t.BatchId = batch.BatchId;
            t.CreatedAt = now;
            db.RemunerationTiers.Add(t);
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------- kế hoạch chi phí và mốc giải ngân ----------
    public Task<CostNormConfigResponse> GetCostNormsAsync(CancellationToken ct)
        => CostNormEvaluator.LoadAsync(parameters, null, ct);

    public Task<BatchResponse> SaveCostPlanAsync(string code, CostPlanRequest req, CancellationToken ct)
        => WriteAsync(code, async (_, batch) =>
        {
            RequireEditable(batch!);
            var effectivePolicy = batch!.BatchMode == "P"
                ? (capitalPolicies is not null
                    ? await capitalPolicies.GetEffectiveAsync(batch.CrabType, batch.FundingOpenAt ?? batch.ApprovedAt, ct)
                    : CapitalPolicyService.FallbackFor(batch.CrabType))
                : CapitalPolicyService.FallbackFor(batch.CrabType);
            if (!string.IsNullOrWhiteSpace(req.SeedPayoutMode) && batch.BatchMode == "P")
            {
                EnsurePayoutModeAllowed(req.SeedPayoutMode, effectivePolicy);
                batch.SeedPayoutMode = req.SeedPayoutMode;
            }
            else if (batch.UsesUnifiedPayablePolicy() && BatchMilestonePolicy.IsTwoMilestoneV2(batch))
                batch.SeedPayoutMode = KeepOrDefaultPayoutMode(batch.SeedPayoutMode, effectivePolicy);
            var requestItems = req.Items.ToList();
            if (req.ContingencyAmountVnd > 0 || requestItems.Any(i => i.Category == "Contingency")) throw ContingencyDisabled();
            var validatedSourcingPlans = new List<(byte Seq, long? PartyId, string Name, string Phone, string BracketId, int Qty, decimal WeightKg, long PricePerKg, long AmountVnd, short OffsetDays, string PayoutMode, string? Note)>();
            if (batch.BatchMode == "P" && req.SourcingPlans is { Count: > 0 } submittedPlans)
            {
                if (submittedPlans.Count > effectivePolicy.MaxSourcingLots)
                    throw new BusinessRuleException("batch.too_many_sourcing_plans",
                        $"Tối đa {effectivePolicy.MaxSourcingLots} đợt/nguồn thu mua cua dự kiến theo chính sách loại cua này.");
                var sumQty = submittedPlans.Sum(p => p.PlannedQuantity);
                if (sumQty != batch.SeedQuantity)
                    throw new BusinessRuleException("batch.sourcing_plan_qty_mismatch",
                        $"Tổng số cua trong kế hoạch thu mua ({sumQty} con) phải khớp với số cua nuôi mục tiêu ({batch.SeedQuantity} con).");
                var nowSp = clock.GetUtcNow();
                byte seq = 1;
                foreach (var sp in submittedPlans)
                {
                    var (sName, sPhone) = ValidatePlannedSupplierInput(sp.SupplierName, sp.SupplierPhone);
                    var spBracket = InputWeightBrackets.Find(sp.InputWeightBracketId)
                        ?? throw new BusinessRuleException("batch.input_weight_bracket_required", "Khoảng cỡ cua trong kế hoạch thu mua không hợp lệ.");
                    EnsurePayoutModeAllowed(sp.PayoutMode, effectivePolicy);
                    var weightKg = decimal.Round(sp.PlannedQuantity * (decimal)spBracket.RepresentativeG / 1000m, 3, MidpointRounding.AwayFromZero);
                    var amountVnd = Amount(weightKg, sp.UnitPricePerKg);
                    var resolvedParty = await ResolvePlannedSupplierAsync(new BatchRequest
                    {
                        SupplierPartyId = sp.SupplierPartyId,
                        SupplierName = sName,
                        SupplierPhone = sPhone,
                    }, nowSp, ct);
                    validatedSourcingPlans.Add((seq++, resolvedParty?.PartyId, sName, sPhone, spBracket.Id, sp.PlannedQuantity, weightKg, sp.UnitPricePerKg, amountVnd, sp.ExpectedOffsetDays, sp.PayoutMode, sp.Note?.Trim()));
                }
            }
            ValidateCostItems(requestItems);
            var normalizedItems = requestItems;
            InputWeightBracketDefinition? v2Bracket = null;
            int v2RepWindow = 24;
            int v2CreditDays = 7;
            if (batch!.IsSingleSupplierV2())
            {
                var seedCandidates = requestItems.Where(i => i.Category == "Seed").ToList();
                if (seedCandidates.Count != 1)
                    throw new BusinessRuleException("batch.seed_quantity_mismatch", "Khoản cua đầu vào (Seed) phải có đúng một dòng.");
                var seed = seedCandidates[0];
                if (!string.Equals(seed.Unit.Trim(), "kg", StringComparison.OrdinalIgnoreCase))
                    throw new BusinessRuleException("batch.seed_unit_invalid", "Lô mới phải nhập đơn giá cua đầu vào theo đơn vị 'kg'.");
                var bracketId = !string.IsNullOrWhiteSpace(req.InputWeightBracketId) ? req.InputWeightBracketId : batch.InputWeightBracketId;
                var inferredAvgG = batch.SeedQuantity > 0 && seed.Quantity > 0
                    ? (int)decimal.Round(seed.Quantity * 1000m / batch.SeedQuantity, 0, MidpointRounding.AwayFromZero)
                    : (int?)null;
                v2Bracket = InputWeightBrackets.Find(bracketId)
                    ?? InputWeightBrackets.FindByRepresentativeG(inferredAvgG)
                    ?? throw new BusinessRuleException("batch.input_weight_bracket_required", "Vui lòng chọn khoảng cỡ cua đầu vào hợp lệ.");
                var authoritativeKg = decimal.Round(batch.SeedQuantity * (decimal)v2Bracket.RepresentativeG / 1000m, 3, MidpointRounding.AwayFromZero);
                normalizedItems = requestItems.Select(i => i != seed ? i : new CostItemRequest
                {
                    Category = i.Category,
                    Description = string.IsNullOrWhiteSpace(i.Description) ? "Cua đầu vào" : i.Description,
                    Quantity = authoritativeKg,
                    Unit = "kg",
                    UnitPrice = i.UnitPrice,
                    Basis = $"Khoảng {v2Bracket.Label} (~{v2Bracket.RepresentativeG}g) × {batch.SeedQuantity} con",
                    CostBearer = i.CostBearer,
                }).ToList();
                var moment = clock.GetUtcNow();
                v2RepWindow = (int)decimal.Truncate(await parameters.GetOrDefaultAsync(ParamKeys.SupplierReplacementWindowHours, 24m, moment, ct));
                // Trả thẳng thì không còn mua chịu: nợ chỉ tồn tại từ lúc QC nhận xong tới lúc nền tảng chuyển tiền, hạn là ngày kế tiếp.
                v2CreditDays = batch.PaysSupplierDirectly() ? 1
                    : (int)decimal.Truncate(await parameters.GetOrDefaultAsync(ParamKeys.SupplierCreditDays, 7m, moment, ct));
                batch.ExpectedAvgWeightG = v2Bracket.RepresentativeG;
                batch.ExpectedOutputKg = authoritativeKg;
            }
            List<MilestoneRequest> milestones;
            if (batch!.BatchMode == "P")
            {
                var costNorms = await CostNormEvaluator.LoadAsync(parameters, null, ct);
                if (batch.IsSingleSupplierV2())
                    normalizedItems = CostNormEvaluator.WithComputedFeed(batch, normalizedItems, batch.ExpectedOutputKg, costNorms);
                ValidateModePCostItems(batch, normalizedItems);
                await ValidateBatchOffersAgainstSeedWeightAsync(batch, normalizedItems, ct);
                CostNormEvaluator.ValidateModeP(batch, normalizedItems, costNorms);
                var (totalFarmBoxes, concurrentBatches) = await LoadFarmOverlapContextAsync(batch, ct);
                var utilTotal = normalizedItems.Where(i => i.Category == "Utilities").Sum(i => Amount(i.Quantity, i.UnitPrice));
                CostNormEvaluator.ValidateFarmUtilitiesOverlap(batch, utilTotal, totalFarmBoxes, concurrentBatches, costNorms);
            }
            if (BatchMilestonePolicy.IsTwoMilestoneV2(batch))
            {
                var (s, o, c, r) = BatchMilestonePolicy.SplitCostItemsWithContingency(normalizedItems);
                var expected = BatchMilestonePolicy.BuildMilestonesForV2(s, o, c, r, effectivePolicy.OpsM1SharePct);
                if (req.Milestones is { Count: > 0 } givenV2)
                    BatchMilestonePolicy.EnsureMatchesServerPlan(givenV2, expected);
                milestones = expected;
                ValidateMilestones(milestones, batch);
            }
            else
            {
                milestones = req.Milestones is { Count: > 0 } given ? given : DefaultMilestones(normalizedItems, batch!.HasHolding);
                ValidateMilestones(milestones, batch);
                if (batch!.BatchMode == "P" &&
                    milestones.Where(m => m.Kind == "Receipt").Sum(m => m.Pct) > 95m &&
                    (req.Milestones is { Count: > 0 } || (batch.HasHolding && batch.IsCreditA1())))
                {
                    throw new BusinessRuleException("batch.milestone_receipt_too_high", "Tỷ lệ giải ngân mốc nhận cua không được vượt quá 95%.");
                }
            }
            var before = await ResponseAsync(batch!, ct);
            var cost = await CostAsync(batch!.BatchId, ct);
            if (cost?.Status is "Locked" or "Approved")
                throw new BusinessRuleException("batch.cost_locked", "Kế hoạch chi phí đã khoá, không sửa được (BR-054).");
            var now = clock.GetUtcNow();
            var prevPrice = cost?.SupplierPricePerKg;
            var prevTolerance = cost?.SeedWeightTolerancePct;
            if (cost is null || cost.Status != "Draft")
            {
                // BR-036: sửa sau khi bị yêu cầu sửa thì tạo phiên bản mới; phiên bản cũ chuyển Superseded.
                if (cost is not null)
                {
                    cost.Status = "Superseded";
                    cost.UpdatedAt = now;
                }
                cost = new StandardCostVersion
                {
                    BatchId = batch.BatchId, VersionNo = (short)((cost?.VersionNo ?? 0) + 1), Status = "Draft", CreatedAt = now, UpdatedAt = now,
                };
                db.StandardCostVersions.Add(cost);
            }
            else
            {
                db.StandardCostItems.RemoveRange(cost.StandardCostItems);
                cost.StandardCostItems.Clear();
                db.StandardCostTranchePlans.RemoveRange(cost.TranchePlans);
                cost.TranchePlans.Clear();
                cost.UpdatedAt = now;
            }
            var activeSeedMode = batch.SeedPayoutMode ?? SeedPayoutModes.Credit;
            foreach (var item in normalizedItems)
                cost.StandardCostItems.Add(new StandardCostItem
                {
                    Category = item.Category, Description = item.Description.Trim(), Quantity = item.Quantity, Unit = item.Unit.Trim(),
                    UnitPrice = item.UnitPrice, Basis = item.Basis?.Trim(), CostBearer = item.CostBearer, CreatedAt = now,
                    CostBehavior = item.Category switch
                    {
                        "Utilities" => "Fixed",
                        "Contingency" => "Conditional",
                        _ => "Variable",
                    },
                    BeneficiaryRole = item.Category switch
                    {
                        "Seed" => activeSeedMode == "DirectToSupplier" ? "Supplier" : "Operator",
                        "Contingency" => "EscrowReserve",
                        _ => "Operator",
                    },
                    PayoutMode = item.Category switch
                    {
                        "Seed" => activeSeedMode,
                        "Contingency" => "AdminContingencyApproval",
                        _ => "MilestoneSplit",
                    },
                });
            foreach (var m in milestones.OrderBy(m => m.No))
                cost.TranchePlans.Add(new StandardCostTranchePlan
                {
                    TrancheNo = m.No, MilestoneKind = m.Kind, MilestoneName = m.Name.Trim(), Pct = m.Pct,
                    UnlockCondition = string.IsNullOrWhiteSpace(m.UnlockCondition) ? DefaultCondition(m.Kind) : m.UnlockCondition.Trim(),
                    BeneficiaryRole = m.Kind == "Contingency" ? "EscrowReserve" : m.Kind == "Receipt" && activeSeedMode == "DirectToSupplier" ? "Supplier" : "Operator",
                    PayoutMode = m.Kind == "Contingency" ? "AdminContingencyApproval" : m.Kind == "Receipt" ? activeSeedMode : "MilestoneSplit",
                });
            batch.ContingencyBudgetVnd = normalizedItems.Where(i => i.Category == "Contingency").Sum(i => Amount(i.Quantity, i.UnitPrice));
            if (v2Bracket is not null)
            {
                var seedPrice = normalizedItems.First(i => i.Category == "Seed").UnitPrice;
                var termsChanged = batch.SupplierTermsVersion > 0 && (
                    !string.Equals(batch.InputWeightBracketId, v2Bracket.Id, StringComparison.Ordinal) ||
                    (prevPrice is not null && prevPrice != seedPrice) ||
                    (batch.SupplierReplacementWindowHours is not null && batch.SupplierReplacementWindowHours != v2RepWindow) ||
                    (batch.SupplierCreditDays is not null && batch.SupplierCreditDays != v2CreditDays));
                if (batch.SupplierTermsVersion <= 0) batch.SupplierTermsVersion = 1;
                else if (termsChanged)
                {
                    batch.SupplierTermsVersion++;
                    if (batch.SupplierAgreementStatus is "Submitted" or "Verified")
                    {
                        batch.SupplierAgreementStatus = "Draft";
                        batch.SupplierAgreedAt = null;
                        batch.SupplierAgreedBy = null;
                    }
                }
                batch.InputWeightBracketId = v2Bracket.Id;
                batch.InputMinWeightG = v2Bracket.MinG;
                batch.InputMaxWeightG = v2Bracket.MaxG;
                batch.InputRepresentativeWeightG = v2Bracket.RepresentativeG;
                batch.SupplierReplacementWindowHours = v2RepWindow;
                batch.SupplierCreditDays = v2CreditDays;

                cost.SourcingTermsVersionNo = batch.SupplierTermsVersion;
                cost.InputWeightBracketId = v2Bracket.Id;
                cost.InputMinWeightG = v2Bracket.MinG;
                cost.InputMaxWeightG = v2Bracket.MaxG;
                cost.InputRepresentativeWeightG = v2Bracket.RepresentativeG;
                cost.SupplierPartyId = batch.SupplierPartyId;
                cost.SupplierPricePerKg = seedPrice;
                cost.SeedWeightTolerancePct = req.SeedWeightTolerancePct is { } tolerance ? decimal.Round(tolerance, 1) : prevTolerance;
                cost.SupplierReplacementWindowHours = v2RepWindow;
                cost.SupplierCreditDays = v2CreditDays;
                cost.SupplierPriceValidUntil = batch.SupplierPriceValidUntil;
                cost.SupplierAgreementDocId = batch.SupplierAgreementDocId;
            }
            await db.SaveChangesAsync(ct);
            if (validatedSourcingPlans.Count > 0)
            {
                var oldPlans = await db.BatchSourcingPlans.Where(p => p.CostVersionId == cost.CostRecordId).ToListAsync(ct);
                if (oldPlans.Count > 0) db.BatchSourcingPlans.RemoveRange(oldPlans);
                foreach (var sp in validatedSourcingPlans)
                {
                    db.BatchSourcingPlans.Add(new BatchSourcingPlan
                    {
                        BatchId = batch.BatchId,
                        CostVersionId = cost.CostRecordId,
                        SequenceNo = sp.Seq,
                        SupplierPartyId = sp.PartyId,
                        SupplierName = sp.Name,
                        SupplierPhone = sp.Phone,
                        InputWeightBracketId = sp.BracketId,
                        PlannedQuantity = sp.Qty,
                        PlannedWeightKg = sp.WeightKg,
                        UnitPricePerKg = sp.PricePerKg,
                        PlannedAmountVnd = sp.AmountVnd,
                        ExpectedOffsetDays = sp.OffsetDays,
                        PayoutMode = sp.PayoutMode,
                        Note = sp.Note,
                        CreatedAt = now,
                    });
                }
            }
            ApplyCostTotals(batch, cost);
            batch.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            var after = await ResponseAsync(batch, ct);
            await audit.WriteAsync("batch", batch.BatchId, "cost_plan", before, after, ct);
            return after;
        }, ct);

    /// <summary>BR-032…034: tổng Chi phí chuẩn, Chi phí chuẩn mỗi con làm tròn lên, vốn mục tiêu của lô P.</summary>
    private static void ApplyCostTotals(Batch batch, StandardCostVersion cost)
    {
        var total = CostTotal(cost.StandardCostItems);
        var perCrab = CostPerCrab(total, batch.SeedQuantity);
        var locked = perCrab * batch.SeedQuantity;
        batch.TargetCapital = Math.Max(1, locked);
        batch.MaxCapital = batch.TargetCapital;
        if (batch.BatchMode == "P")
        {
            var minCrabs = batch.MinPlannedQuantity is { } mq
                ? Math.Clamp(mq, 1, batch.SeedQuantity)
                : (int)decimal.Ceiling(batch.SeedQuantity * ModePMinimumRatio);
            batch.MinViableCapital = minCrabs * perCrab;
        }
    }

    internal static long CostTotal(IEnumerable<StandardCostItem> items)
        => items.Where(i => i.CostBearer is null or "Batch").Sum(i => Amount(i.Quantity, i.UnitPrice));

    /// <summary>BR-033: Chi phí chuẩn mỗi con = tổng ÷ sản lượng kế hoạch, làm tròn lên tới đồng.</summary>
    public static long CostPerCrab(long total, int plannedQuantity)
        => plannedQuantity <= 0 ? 0 : (total + plannedQuantity - 1) / plannedQuantity;

    internal static long Amount(decimal quantity, decimal unitPrice)
        => checked((long)decimal.Round(quantity * unitPrice, 0, MidpointRounding.AwayFromZero));

    /// <summary>BR-145: Lô lưu nuôi không có quỹ dự phòng hao hụt chia vốn lưu động công bằng làm 2 đợt (Đợt 1 = 100% cua đầu vào + 50% vận hành;
    /// Đợt 2 = 50% vận hành còn lại). Lô cũ có dự phòng hao hụt hoặc không lưu nuôi giữ nguyên công thức 3 mốc / gộp mốc.</summary>
    internal static List<MilestoneRequest> DefaultMilestones(IReadOnlyList<CostItemRequest> items, bool hasHolding)
    {
        var batchItems = items.Where(i => i.CostBearer == "Batch").ToList();
        var total = batchItems.Sum(i => Amount(i.Quantity, i.UnitPrice));
        if (total <= 0) return [new MilestoneRequest { No = 1, Kind = "Settlement", Name = "Quyết toán", Pct = 100 }];
        long Sum(params string[] categories) => batchItems.Where(i => categories.Contains(i.Category)).Sum(i => Amount(i.Quantity, i.UnitPrice));
        var seedAndInit = Sum("Seed", "Other");
        var ops = Sum("Feed", "Utilities", "Labour");
        var reserve = total - seedAndInit - ops;

        if (hasHolding && reserve <= 0)
        {
            if (ops > 0 && seedAndInit > 0)
            {
                var m1Amt = seedAndInit + (ops / 2);
                var m1Pct = Math.Clamp(decimal.Round(m1Amt * 100m / total, 2, MidpointRounding.AwayFromZero), 1m, 99m);
                var m2Pct = 100m - m1Pct;
                return
                [
                    new MilestoneRequest { No = 1, Kind = "Receipt", Name = "Đợt 1 · Nhận cua & đầu vụ", Pct = m1Pct },
                    new MilestoneRequest { No = 2, Kind = "MidCycle", Name = "Đợt 2 · Giữa vụ", Pct = m2Pct },
                ];
            }
            if (seedAndInit > 0)
                return [new MilestoneRequest { No = 1, Kind = "Receipt", Name = "Đợt 1 · Nhận cua & đầu vụ", Pct = 100m }];
            return [new MilestoneRequest { No = 1, Kind = "MidCycle", Name = "Đợt 2 · Giữa vụ", Pct = 100m }];
        }

        var receipt = seedAndInit + (hasHolding ? 0 : ops);
        var mid = hasHolding ? ops : 0;
        decimal Pct(long part) => decimal.Round(part * 100m / total, 2, MidpointRounding.ToZero);
        var result = new List<MilestoneRequest>();
        byte no = 1;
        if (receipt > 0) result.Add(new MilestoneRequest { No = no++, Kind = "Receipt", Name = "Nhận cua xong", Pct = Pct(receipt) });
        if (mid > 0) result.Add(new MilestoneRequest { No = no++, Kind = "MidCycle", Name = "Giữa vụ", Pct = Pct(mid) });
        var rest = 100m - result.Sum(m => m.Pct);
        if (rest > 0) result.Add(new MilestoneRequest { No = no, Kind = "Settlement", Name = "Quyết toán", Pct = rest });
        else result[^1].Pct += rest;
        return result;
    }

    internal static string DefaultCondition(string kind) => kind switch
    {
        "Receipt" => "Đủ phiếu nhận hàng; Lô có lưu nuôi đủ ảnh thả cua của mọi con được cấp vốn.",
        "MidCycle" => "Nhật ký chăm sóc và ảnh thiết bị đầy đủ tới mốc, có biên bản thăm trại của Nhân viên kiểm phẩm.",
        "Settlement" => "Bảng quyết toán của Lô được duyệt.",
        "Contingency" => "Phát sinh sự cố thực tế có ảnh hiện trường, chứng từ và phê duyệt riêng của Admin; phần chưa dùng hoàn 100% Nhà đầu tư.",
        _ => "Theo điều kiện ghi trong hợp đồng.",
    };

    internal static void ValidateMilestones(IReadOnlyList<MilestoneRequest> milestones, Batch? batch = null)
    {
        if (milestones is null || milestones.Count == 0)
            throw new BusinessRuleException("batch.milestone_total", "Cần ít nhất một mốc giải ngân.");
        foreach (var m in milestones) Validate(m);
        if (milestones.Select(m => m.No).Distinct().Count() != milestones.Count)
            throw new BusinessRuleException("batch.milestone_duplicate", "Số thứ tự mốc bị trùng.");
        var ordered = milestones.OrderBy(m => m.No).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].No != i + 1)
                throw new BusinessRuleException("batch.milestone_sequence", "Số thứ tự các mốc giải ngân phải liên tục từ 1.");
        }
        if (milestones.Sum(m => m.Pct) != 100m)
            throw new BusinessRuleException("batch.milestone_total", "Tổng tỷ lệ các mốc giải ngân phải bằng 100% (BR-146).");
        if (ordered.Count(m => m.Kind == "Receipt") > 1 || ordered.Count(m => m.Kind == "MidCycle") > 1 ||
            ordered.Count(m => m.Kind == "Settlement") > 1 || ordered.Count(m => m.Kind == "Contingency") > 1)
            throw new BusinessRuleException("batch.milestone_kind", "Mỗi Lô có tối đa một mốc nhận cua, một mốc giữa vụ, một ngăn dự phòng sự cố và tối đa một mốc quyết toán.");

        if (batch is { BatchMode: "P", HasHolding: true } && batch.IsCreditA1())
        {
            if (ordered.Any(m => m.Kind == "Custom"))
                throw new BusinessRuleException("batch.milestone_custom_not_allowed", "Lô P nuôi hộp theo phương án công nợ không cho phép mốc tuỳ chỉnh trước nghiệm thu.");
            if (ordered[0].Kind != "Receipt")
                throw new BusinessRuleException("batch.milestone_order", "Mốc đầu tiên của lô P nuôi hộp phải là mốc nhận cua (Receipt).");
            var receiptIdx = ordered.FindIndex(m => m.Kind == "Receipt");
            var midIdx = ordered.FindIndex(m => m.Kind == "MidCycle");
            if (midIdx >= 0 && midIdx < receiptIdx)
                throw new BusinessRuleException("batch.milestone_order", "Mốc giữa vụ (MidCycle) phải đứng sau mốc nhận cua (Receipt).");
            if (!BatchMilestonePolicy.IsTwoMilestoneV2(batch) && ordered.Where(m => m.Kind == "Receipt").Sum(m => m.Pct) > 95m)
                throw new BusinessRuleException("batch.milestone_receipt_too_high", "Tỷ lệ giải ngân mốc nhận cua không được vượt quá 95%.");
        }

        if (ordered.Any(m => m.Kind == "Settlement"))
        {
            if (ordered[^1].Kind != "Settlement")
                throw new BusinessRuleException("batch.milestone_last", "Khi có mốc quyết toán, mốc cuối phải là mốc quyết toán (BR-145).");
        }
        else if (ordered[^1].Kind is not ("MidCycle" or "Receipt" or "Contingency"))
        {
            throw new BusinessRuleException("batch.milestone_last", "Mốc giải ngân cuối phải là mốc giữa vụ, nhận cua hoặc ngăn dự phòng sự cố.");
        }
    }

    internal static void ValidateCostItems(IReadOnlyList<CostItemRequest> items)
    {
        if (items is null || items.Count == 0 || items.Any(i => i is null))
            throw new BusinessRuleException("batch.invalid_cost", "Kế hoạch chi phí phải có ít nhất một khoản.");
        foreach (var item in items) Validate(item);
        decimal total = 0;
        foreach (var item in items)
        {
            total += decimal.Round(item.Quantity * item.UnitPrice, 0, MidpointRounding.AwayFromZero);
            if (total > 999_999_999_999_999m)
                throw new BusinessRuleException("batch.cost_overflow", "Tổng chi phí vượt giới hạn.");
        }
        if (total <= 0) throw new BusinessRuleException("batch.invalid_cost", "Tổng Chi phí chuẩn phải lớn hơn 0.");
    }

    internal static void EnsurePayoutModeAllowed(string payoutMode, CapitalPolicyResponse policy)
    {
        if (payoutMode == "DirectToSupplier" && !policy.AllowDirectSupplierPayout)
            throw new BusinessRuleException("batch.payout_mode_disabled", "Chính sách loại cua hiện tại tạm tắt chi trả thẳng Nhà cung cấp.");
        if (payoutMode == "CreditReimburseOperator" && !policy.AllowCreditReimbursePayout)
            throw new BusinessRuleException("batch.payout_mode_disabled", "Chính sách loại cua hiện tại tạm tắt hoàn ứng / mua chịu theo đợt.");
    }

    /// <summary>Lô giữ cách chi đã chọn nếu chính sách còn cho phép; chưa chọn thì trả thẳng nhà cung cấp (chủ dự án chốt 25/12/2026).</summary>
    private static string KeepOrDefaultPayoutMode(string? current, CapitalPolicyResponse policy) => current switch
    {
        SeedPayoutModes.Direct when policy.AllowDirectSupplierPayout => SeedPayoutModes.Direct,
        SeedPayoutModes.Credit when policy.AllowCreditReimbursePayout => SeedPayoutModes.Credit,
        _ => policy.AllowDirectSupplierPayout ? SeedPayoutModes.Direct : SeedPayoutModes.Credit,
    };

    /// <summary>Quỹ dự phòng sự cố đã bỏ ở Lô mới (20/12/2026). Lô đã duyệt trước đó vẫn giữ quỹ và quyết toán như cũ.</summary>
    private static BusinessRuleException ContingencyDisabled() => new("batch.contingency_disabled",
        "Lô mới không còn quỹ dự phòng sự cố. Mở lại bước kế hoạch sử dụng vốn và lưu lại để bỏ khoản này.");

    internal static void ValidateModePCostItems(Batch batch, IReadOnlyList<CostItemRequest> items)
    {
        if (items.Any(i => i.CostBearer != "Batch"))
            throw new BusinessRuleException("batch.invalid_cost_bearer", "Mọi khoản trong kế hoạch chi phí Lô P phải do Lô chịu (Batch).");
        if (items.Any(i => i.Quantity <= 0 || i.UnitPrice <= 0))
            throw new BusinessRuleException("batch.cost_item_zero", "Mọi khoản chi phí phải có số lượng và đơn giá lớn hơn 0.");
        foreach (var item in items)
        {
            if (Amount(item.Quantity, item.UnitPrice) < MinModePCostItemAmountVnd)
                throw new BusinessRuleException("batch.cost_amount_too_low",
                    $"Số tiền khoản \"{item.Description}\" phải từ {MinModePCostItemAmountVnd:N0} đ trở lên.");
        }
        var seedItems = items.Where(i => i.Category == "Seed").ToList();
        if (seedItems.Count != 1)
            throw new BusinessRuleException("batch.seed_quantity_mismatch", "Khoản cua đầu vào (Seed) phải có đúng một dòng.");
        var seed = seedItems[0];
        var seedUnit = seed.Unit.Trim().ToLowerInvariant();
        long seedPerCrab;
        if (seedUnit == "con")
        {
            if (seed.Quantity != batch.SeedQuantity)
                throw new BusinessRuleException("batch.seed_quantity_mismatch",
                    $"Khoản cua đầu vào tính theo con phải có số lượng bằng sản lượng kế hoạch ({batch.SeedQuantity} con).");
            if (seed.UnitPrice < 10_000L || seed.UnitPrice > 1_000_000L)
                throw new BusinessRuleException("batch.seed_price_out_of_range", "Đơn giá cua đầu vào phải từ 10.000 đến 1.000.000 đ/con.");
            seedPerCrab = seed.UnitPrice;
        }
        else if (seedUnit == "kg")
        {
            var seedTotal = Amount(seed.Quantity, seed.UnitPrice);
            var avgWeightG = batch.SeedQuantity > 0 ? seed.Quantity * 1000m / batch.SeedQuantity : 0m;
            var perCrab = batch.SeedQuantity > 0 ? seedTotal / batch.SeedQuantity : 0L;
            if (avgWeightG < 80m || avgWeightG > 1200m)
                throw new BusinessRuleException("batch.seed_weight_out_of_range", "Khối lượng cua đầu vào bình quân phải từ 80g đến 1.200g/con.");
            if (perCrab < 10_000L || perCrab > 1_000_000L)
                throw new BusinessRuleException("batch.seed_price_out_of_range", "Chi phí cua đầu vào quy đổi mỗi con phải từ 10.000 đến 1.000.000 đ/con.");
            seedPerCrab = perCrab;
        }
        else
        {
            throw new BusinessRuleException("batch.seed_unit_invalid", "Đơn vị cua đầu vào phải là 'kg' hoặc 'con'.");
        }

        if (!items.Any(i => i.Category is "Feed" or "Utilities" or "Labour"))
            throw new BusinessRuleException("batch.midcycle_cost_required",
                "Kế hoạch chi phí Lô P phải có ít nhất một khoản vận hành giữa vụ (Thức ăn, Điện nước hoặc Nhân công).");
        if (batch.IsSingleSupplierV2() && items.Any(i => i.Category == "Other"))
            throw new BusinessRuleException("batch.other_cost_not_allowed",
                "Lô P nuôi hộp một nhà cung cấp V2 không cho phép thêm khoản 'Khác' để tránh chuyển chi phí vận hành vào mốc 1.");
        var contingencyItems = items.Where(i => i.Category == "Contingency").ToList();
        if (contingencyItems.Count > 1)
            throw new BusinessRuleException("batch.invalid_contingency", "Chỉ được khai tối đa một khoản Quỹ dự phòng sự cố.");
        if (contingencyItems.Count == 1)
        {
            var contAmount = Amount(contingencyItems[0].Quantity, contingencyItems[0].UnitPrice);
            var directNonCont = items.Where(i => i.Category != "Contingency" && i.Category != "MortalityReserve")
                .Sum(i => Amount(i.Quantity, i.UnitPrice));
            const decimal maxPct = 10m; // Chỉ còn dùng khi duyệt Lô cũ đã gửi.
            var maxCont = (long)decimal.Truncate(directNonCont * (maxPct / 100m));
            if (contAmount > maxCont)
                throw new BusinessRuleException("batch.contingency_exceeds_cap",
                    $"Quỹ dự phòng sự cố ({contAmount:N0} đ) vượt trần {maxPct:0.#}% chi phí trực tiếp ({maxCont:N0} đ).");
        }
        var reserveAmount = items.Where(i => i.Category == "MortalityReserve").Sum(i => Amount(i.Quantity, i.UnitPrice));
        if (reserveAmount > 0)
        {
            if (batch.IsCreditA1())
                throw new BusinessRuleException("batch.reserve_disabled",
                    "Lô P nuôi hộp RAS mới không dùng quỹ dự phòng hao hụt hoặc thả bù; bỏ khoản dự phòng hao hụt (phần tiền vận hành đưa vào Thức ăn / Điện nước / Nhân công).");
            if (reserveAmount < seedPerCrab)
                throw new BusinessRuleException("batch.reserve_below_one_crab", "Quỹ dự phòng hao hụt phải tối thiểu bằng đơn giá 1 con cua đầu vào (BR-121).");
            var directNonReserve = items.Where(i => i.Category != "MortalityReserve").Sum(i => Amount(i.Quantity, i.UnitPrice));
            var maxReserve = (long)decimal.Round(directNonReserve * 0.5m, 0, MidpointRounding.AwayFromZero);
            if (reserveAmount > maxReserve)
                throw new BusinessRuleException("batch.reserve_too_high", "Quỹ dự phòng hao hụt không được vượt quá 50% tổng chi phí trực tiếp.");
        }
    }

    // ---------- gửi duyệt, huỷ ----------
    public Task<BatchResponse> SubmitAsync(string code, CancellationToken ct) => SubmitAsync(code, null, ct);

    public Task<BatchResponse> SubmitAsync(string code, SubmitBatchRequest? req, CancellationToken ct)
        => WriteAsync(code, async (actor, batch) =>
        {
            await RequireNewBatchAllowedAsync(db, batch!.OperatorId, ct);
            if (!Editable.Contains(batch.Status))
            {
                var message = batch.Status switch
                {
                    "PendingApproval" => "Lô này đã được gửi và đang chờ Admin phê duyệt, bạn không cần gửi lại. Vui lòng tải lại trang để xem trạng thái mới nhất.",
                    "Rejected" => "Lô này đã bị từ chối và không thể gửi duyệt lại. Vui lòng tạo Lô mới nếu cần.",
                    "Cancelled" => "Lô này đã bị huỷ nên không thể gửi duyệt.",
                    _ => "Lô này đã được phê duyệt và khoá điều kiện nên không thể gửi duyệt lại. Vui lòng tải lại trang để xem trạng thái mới nhất.",
                };
                throw new BusinessRuleException("batch.invalid_transition", message);
            }
            if (batch.BatchMode == "P")
            {
                var hasPayout = await db.PayoutAccounts.AnyAsync(
                    a => a.OwnerOperatorId == batch.OperatorId && a.Status == "Active" && a.NameMatchStatus == "Matched", ct);
                if (!hasPayout)
                    throw new BusinessRuleException("batch.payout_account_required",
                        "Hộ nuôi cần khai báo và xác minh tài khoản ngân hàng nhận tiền trước khi gửi duyệt Lô (BR-012).");
            }
            var cost = await CostAsync(batch.BatchId, ct)
                       ?? throw new BusinessRuleException("batch.cost_required", "Cần lưu kế hoạch chi phí trước khi gửi duyệt.");
            if (cost.Status != "Draft")
                throw new BusinessRuleException("batch.cost_required", "Cần lưu lại kế hoạch chi phí (phiên bản nháp) trước khi gửi duyệt.");
            var now = clock.GetUtcNow();
            if (batch.IsSingleSupplierV2())
            {
                if (req?.TermsVersion is { } tv && tv != batch.SupplierTermsVersion)
                    throw new ConflictException("batch.terms_version_conflict",
                        "Điều khoản nguồn cua với nhà cung cấp vừa thay đổi; vui lòng tải lại và kiểm tra phiên bản mới nhất.");
                if (req?.SupplierTermsConfirmed == false)
                    throw new BusinessRuleException("batch.supplier_terms_confirmation_required",
                        "Vui lòng xác nhận thông tin Lô và bản xem trước hợp đồng trước khi gửi duyệt.");
                // Chỉ chặn lúc gửi: Lô đã gửi trước khi có ô này vẫn được Admin duyệt.
                if (cost.SeedWeightTolerancePct is null)
                    throw new BusinessRuleException("batch.seed_tolerance_required",
                        "Vui lòng nhập sai số khối lượng cua (±%) ở phần chi phí rồi lưu lại Lô. Số này được ghi vào hợp đồng để nhà đầu tư xem trước khi ký.");
                if (batch.UsesUnifiedPayablePolicy() && BatchMilestonePolicy.IsTwoMilestoneV2(batch) &&
                    KeepOrDefaultPayoutMode(batch.SeedPayoutMode, await capitalPolicies.GetEffectiveAsync(batch.CrabType, now, ct)) != (batch.SeedPayoutMode ?? SeedPayoutModes.Credit))
                    throw new BusinessRuleException("batch.payout_mode_outdated",
                        "Cách trả tiền cua đã đổi: CrabShare trả thẳng cho nhà cung cấp, không còn mua chịu. Lưu lại Lô để cập nhật rồi gửi duyệt.");
                if (batch.PaysSupplierDirectly() && batch.SupplierPartyId is { } supplierId &&
                    await Accounts.SupplierAccountService.StateForPartyAsync(db, supplierId, ct) is null or Accounts.SupplierAccountService.Rejected)
                    throw new BusinessRuleException("batch.supplier_account_required",
                        "Vui lòng khai tài khoản ngân hàng của nhà cung cấp. QC nhận cua xong, tiền cua được chuyển thẳng vào tài khoản này.");
            }
            await ValidateForReviewAsync(batch, cost, ct);
            // Báo ngay cho người nuôi; để tới lúc duyệt thì Admin mới gặp lỗi mà người nuôi không biết.
            if (batch.BatchMode == "P")
                await Funding.FundingPolicy.RequireLimitsAsync(parameters, CostPerCrab(CostTotal(cost.StandardCostItems), batch.SeedQuantity) * batch.SeedQuantity,
                    (long)batch.MinViableCapital, now, ct);
            if (cost.StandardCostItems.Any(i => i.Category == "Contingency")) throw ContingencyDisabled();
            if (batch.HasHolding) await EnsureUnreservedBoxesAsync(batch, includePending: true, ct);
            var before = await ResponseAsync(batch, ct);
            batch.Status = "PendingApproval";
            batch.RejectionReason = batch.ReviewIssuesJson = null;
            batch.UpdatedAt = now;
            if (batch.IsSingleSupplierV2())
            {
                batch.SupplierAgreedAt = now;
                batch.SupplierAgreedBy = actor.UserId;
                batch.SupplierAgreementStatus = "Submitted";
            }
            cost.Status = "Submitted";
            cost.SubmittedAt = cost.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            var after = await ResponseAsync(batch, ct);
            await audit.WriteAsync("batch", batch.BatchId, "submit", before, after, ct);
            if (!string.IsNullOrWhiteSpace(req?.ContractReadVersion))
                await audit.WriteAsync("batch", batch.BatchId, "contract_read", null,
                    new { templateVersion = req.ContractReadVersion.Trim(), costPlanVersion = cost.VersionNo }, ct);
            return after;
        }, ct);

    private async Task<(StoredFile Stored, string ContentType, long Length, string Sha256)> SaveSupplierAgreementFileAsync(
        string prefix, Microsoft.AspNetCore.Http.IFormFile file, DateTimeOffset now, CancellationToken ct)
    {
        var (bytes, contentType, extension, sha256) = await SupplierPayableService.ReadDocumentFileAsync(images, file, ct);
        await using var stream = new MemoryStream(bytes, writable: false);
        var stored = await files.SaveAsync(stream, $"{prefix}{extension}", contentType, $"supplier-documents/{now:yyyy/MM}", ct);
        return (stored, contentType, bytes.Length, sha256);
    }

    public async Task<BatchResponse> UploadSupplierAgreementAsync(string code, UploadSupplierAgreementRequest req, CancellationToken ct)
    {
        Validate(req);
        var now = clock.GetUtcNow();
        var (stored, contentType, fileSize, sha256) = await SaveSupplierAgreementFileAsync(
            $"supplier-agreement-{code.ToLowerInvariant()}", req.File!, now, ct);

        try
        {
            return await WriteAsync(code, async (actor, batch) =>
            {
                RequireEditable(batch!);
                if (!batch!.IsSingleSupplierV2())
                    throw new BusinessRuleException("batch.v2_only", "Chức năng tải thoả thuận vựa chỉ áp dụng cho Lô hợp tác mới.");
                if (batch.SupplierPartyId is not { } supplierId)
                    throw new BusinessRuleException("batch.supplier_required", "Vui lòng chọn nhà cung cấp trước khi tải chứng từ thoả thuận.");
                var todayVn = DateOnly.FromDateTime(now.ToOffset(VnOffset).DateTime);
                if (req.PriceValidUntil is { } validUntil && validUntil < todayVn)
                    throw new BusinessRuleException("batch.price_valid_until_past", "Thời hạn giữ giá không được ở quá khứ.");

                var doc = new SupplierDocument
                {
                    ParentSupplyRecordId = null,
                    BatchId = batch.BatchId,
                    SupplierPartyId = supplierId,
                    DocKind = "SupplierAgreement",
                    FileUri = stored.Uri,
                    ContentType = contentType,
                    FileSizeBytes = fileSize,
                    Sha256 = sha256,
                    UploadedBy = actor.UserId,
                    Note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim(),
                    CreatedAt = now,
                };
                db.SupplierDocuments.Add(doc);
                await db.SaveChangesAsync(ct);

                batch.SupplierAgreementDocId = doc.SupplyRecordId;
                if (req.PriceValidUntil is { } pvu) batch.SupplierPriceValidUntil = pvu;
                if (!string.IsNullOrWhiteSpace(req.Note)) batch.SupplierAgreementNote = req.Note.Trim();
                batch.SupplierTermsVersion = Math.Max(1, batch.SupplierTermsVersion + 1);
                batch.SupplierAgreementStatus = "Draft";
                batch.SupplierAgreedAt = null;
                batch.SupplierAgreedBy = null;
                batch.UpdatedAt = now;

                if (await CostAsync(batch.BatchId, ct) is { Status: "Draft" } draftCost)
                {
                    draftCost.SupplierAgreementDocId = doc.SupplyRecordId;
                    draftCost.SupplierPriceValidUntil = batch.SupplierPriceValidUntil;
                    draftCost.SourcingTermsVersionNo = batch.SupplierTermsVersion;
                    draftCost.UpdatedAt = now;
                }

                await db.SaveChangesAsync(ct);
                var after = await ResponseAsync(batch, ct);
                await audit.WriteAsync("batch", batch.BatchId, "upload_supplier_agreement", null,
                    new { doc.SupplyRecordId, batch.SupplierTermsVersion, batch.SupplierPriceValidUntil, sha256 }, ct);
                return after;
            }, ct);
        }
        catch
        {
            await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }

    public async Task<BatchResponse> ReconfirmSupplierTermsAsync(string code, ReconfirmSupplierTermsRequest req, CancellationToken ct)
    {
        Validate(req);
        var now = clock.GetUtcNow();
        var (stored, contentType, fileSize, sha256) = await SaveSupplierAgreementFileAsync(
            $"supplier-reconfirm-{code.ToLowerInvariant()}", req.File!, now, ct);

        try
        {
            return await WriteAsync(code, async (actor, batch) =>
            {
                if (!batch!.IsSingleSupplierV2() || batch.Status != "Sourcing")
                    throw new BusinessRuleException("batch.invalid_transition", "Chỉ xác nhận lại hiệu lực giá cho Lô V2 đang ở giai đoạn Mua nguồn.");
                if (batch.SupplierPartyId is not { } supplierId)
                    throw new BusinessRuleException("batch.supplier_required", "Lô chưa có nhà cung cấp.");
                var blockingPoExists = await db.ProcurementOrders.AnyAsync(p =>
                    p.BatchId == batch.BatchId &&
                    p.Status != "Cancelled" &&
                    !(p.SourcingTermsVersion == 2 && p.Status == "AwaitingSchedule"), ct);
                if (blockingPoExists ||
                    await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status != "Cancelled", ct) ||
                    await db.QcAssignments.AnyAsync(a => a.BatchId == batch.BatchId &&
                        (a.TargetType == "ProcurementOrder" || a.TargetType == "GoodsReceipt") &&
                        a.Status == "Assigned", ct))
                    throw new BusinessRuleException("batch.po_already_exists",
                        "Lô đã xác nhận lịch hoặc phát sinh phiếu nhận/phân công QC, không thể tự gia hạn báo giá; vui lòng liên hệ Admin xử lý ngoại lệ.");
                var todayVn = DateOnly.FromDateTime(now.ToOffset(VnOffset).DateTime);
                var validUntil = req.PriceValidUntil
                    ?? throw new BusinessRuleException("batch.price_valid_until_required", "Cần nhập hạn giữ giá mới.");
                if (validUntil < todayVn || (batch.ExpectedReceiptDate is { } exp && validUntil < exp))
                    throw new BusinessRuleException("batch.price_valid_until_too_early",
                        "Hạn giữ giá mới phải từ ngày nhận cua dự kiến trở đi.");

                var doc = new SupplierDocument
                {
                    ParentSupplyRecordId = null,
                    BatchId = batch.BatchId,
                    SupplierPartyId = supplierId,
                    DocKind = "SupplierAgreement",
                    FileUri = stored.Uri,
                    ContentType = contentType,
                    FileSizeBytes = fileSize,
                    Sha256 = sha256,
                    UploadedBy = actor.UserId,
                    Note = string.IsNullOrWhiteSpace(req.Note) ? "Xác nhận gia hạn hiệu lực báo giá" : req.Note.Trim(),
                    CreatedAt = now,
                };
                db.SupplierDocuments.Add(doc);
                await db.SaveChangesAsync(ct);

                batch.SupplierAgreementDocId = doc.SupplyRecordId;
                batch.SupplierPriceValidUntil = validUntil;
                batch.SupplierAgreementNote = doc.Note;
                batch.SupplierTermsVersion = Math.Max(1, batch.SupplierTermsVersion + 1);
                batch.SupplierAgreementStatus = "Submitted";
                batch.SupplierAgreedAt = now;
                batch.SupplierAgreedBy = actor.UserId;
                batch.UpdatedAt = now;
                await db.SaveChangesAsync(ct);

                var after = await ResponseAsync(batch, ct);
                await audit.WriteAsync("batch", batch.BatchId, "reconfirm_supplier_terms", null,
                    new { doc.SupplyRecordId, validUntil, batch.SupplierTermsVersion }, ct);
                return after;
            }, ct);
        }
        catch
        {
            await files.DeleteAsync(stored.Uri, CancellationToken.None);
            throw;
        }
    }

    public async Task<(Stream Content, string ContentType)> OpenSupplierAgreementFileAsync(string code, long docId, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        RequireReader(batch, actor);
        var doc = await db.SupplierDocuments.AsNoTracking()
                      .SingleOrDefaultAsync(d => d.SupplyRecordId == docId && d.BatchId == batch.BatchId && d.DocKind == "SupplierAgreement", ct)
                  ?? throw new NotFoundException("batch.agreement_doc_not_found", "Không tìm thấy chứng từ thoả thuận nhà cung cấp.");
        return (await files.OpenReadAsync(doc.FileUri, ct), doc.ContentType);
    }

    private async Task ApplyV2SourcingTermsAsync(Batch batch, BatchRequest req, DateOnly todayVn, CancellationToken ct)
    {
        InputWeightBracketDefinition? bracket = null;
        if (!string.IsNullOrWhiteSpace(req.InputWeightBracketId))
        {
            bracket = InputWeightBrackets.Find(req.InputWeightBracketId)
                ?? throw new BusinessRuleException("batch.invalid_input_weight_bracket", "Khoảng cỡ cua đầu vào không hợp lệ.");
        }
        else if (req.InputAvgWeightG is > 0)
        {
            bracket = InputWeightBrackets.FindByRepresentativeG(req.InputAvgWeightG);
        }
        if (req.SupplierPartyId is { } supId)
        {
            var supParty = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.PartyId == supId && !p.IsPlatform, ct)
                ?? throw new NotFoundException("batch.supplier_not_found", "Không tìm thấy nhà cung cấp đã chọn.");
            var roleStatus = await db.PartnerRoles.AsNoTracking()
                .Where(r => r.PartyId == supId && r.RoleType == PartnerRoleTypes.Supplier)
                .Select(r => r.Status)
                .SingleOrDefaultAsync(ct);
            if (roleStatus is null or "Revoked" or "Suspended")
                throw new BusinessRuleException("batch.supplier_role_invalid", "Đối tác được chọn không có vai trò nhà cung cấp hợp lệ.");
            if (supParty.VerificationStatus == "Rejected")
                throw new BusinessRuleException("batch.supplier_rejected", "Nhà cung cấp này đã bị từ chối xác minh.");
        }
        if (req.SupplierPriceValidUntil is { } validUntil && validUntil < todayVn)
            throw new BusinessRuleException("batch.price_valid_until_past", "Thời hạn giữ giá của nhà cung cấp không được ở quá khứ.");

        var resolvedSupplierId = pendingSupplier?.PartyId ?? req.SupplierPartyId;
        var changed = batch.BatchId != 0 && (
            batch.SupplierPartyId != resolvedSupplierId ||
            (bracket is not null && !string.Equals(batch.InputWeightBracketId, bracket.Id, StringComparison.Ordinal)) ||
            batch.SupplierPriceValidUntil != req.SupplierPriceValidUntil ||
            batch.SeedQuantity != req.PlannedQuantity);

        batch.SupplierPartyId = resolvedSupplierId;
        batch.SupplierPriceValidUntil = req.SupplierPriceValidUntil;
        batch.SupplierAgreementNote = string.IsNullOrWhiteSpace(req.SupplierAgreementNote) ? null : req.SupplierAgreementNote.Trim();
        if (bracket is not null)
        {
            batch.InputWeightBracketId = bracket.Id;
            batch.InputMinWeightG = bracket.MinG;
            batch.InputMaxWeightG = bracket.MaxG;
            batch.InputRepresentativeWeightG = bracket.RepresentativeG;
            batch.ExpectedAvgWeightG = bracket.RepresentativeG;
            batch.ExpectedOutputKg = decimal.Round(req.PlannedQuantity * (decimal)bracket.RepresentativeG / 1000m, 3);
        }
        else if (batch.InputRepresentativeWeightG is > 0)
        {
            batch.ExpectedAvgWeightG = batch.InputRepresentativeWeightG;
            batch.ExpectedOutputKg = decimal.Round(req.PlannedQuantity * (decimal)batch.InputRepresentativeWeightG.Value / 1000m, 3);
        }

        if (batch.SupplierTermsVersion <= 0) batch.SupplierTermsVersion = 1;
        else if (changed)
        {
            batch.SupplierTermsVersion++;
            if (batch.SupplierAgreementStatus is "Submitted" or "Verified")
            {
                batch.SupplierAgreementStatus = "Draft";
                batch.SupplierAgreedAt = null;
                batch.SupplierAgreedBy = null;
            }
        }
    }

    internal async Task ValidateV2SourcingForReviewAsync(Batch batch, StandardCostVersion cost, CancellationToken ct)
    {
        if (!batch.IsSingleSupplierV2()) return;
        if (batch.SupplierPartyId is not { } supId)
            throw new BusinessRuleException("batch.supplier_required", "Vui lòng chọn nhà cung cấp cua đầu vào cho Lô trước khi gửi duyệt.");
        var supParty = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.PartyId == supId && !p.IsPlatform, ct)
            ?? throw new BusinessRuleException("batch.supplier_invalid", "Nhà cung cấp đã chọn không hợp lệ.");
        if (supParty.VerificationStatus == "Rejected")
            throw new BusinessRuleException("batch.supplier_invalid", "Nhà cung cấp đã bị từ chối; vui lòng chọn nhà cung cấp khác.");
        var bracket = InputWeightBrackets.Find(batch.InputWeightBracketId)
            ?? throw new BusinessRuleException("batch.input_weight_bracket_required", "Vui lòng chọn khoảng cỡ cua đầu vào hợp lệ.");
        var seed = cost.StandardCostItems.SingleOrDefault(i => i.Category == "Seed")
            ?? throw new BusinessRuleException("batch.seed_quantity_mismatch", "Khoản cua đầu vào (Seed) phải có đúng một dòng.");
        if (!string.Equals(seed.Unit.Trim(), "kg", StringComparison.OrdinalIgnoreCase) || seed.UnitPrice <= 0)
            throw new BusinessRuleException("batch.seed_unit_invalid", "Đơn giá cua đầu vào phải tính theo kg.");
        var todayVn = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(VnOffset).DateTime);
        if (batch.SupplierPriceValidUntil is { } validUntil && validUntil < todayVn)
            throw new BusinessRuleException("batch.supplier_price_validity_expired", "Thời hạn giữ giá của nhà cung cấp đã hết hạn.");
        if (cost.InputWeightBracketId is not null && !string.Equals(cost.InputWeightBracketId, bracket.Id, StringComparison.Ordinal))
            throw new BusinessRuleException("batch.cost_required", "Khoảng cỡ cua ở dự toán chi phí không khớp với điều khoản Lô; vui lòng lưu lại kế hoạch chi phí.");
        if (cost.SupplierPartyId is not null && cost.SupplierPartyId != supId)
            throw new BusinessRuleException("batch.cost_required", "Nhà cung cấp trong dự toán chưa khớp; vui lòng lưu lại Lô trước khi gửi duyệt.");
    }

    /// <summary>Kiểm điều khoản đã lưu trước khi gửi và khi Admin duyệt (BR-034, 044, 045, 047, 051).</summary>
    internal async Task ValidateForReviewAsync(Batch batch, StandardCostVersion cost, CancellationToken ct)
    {
        if (batch.CrabType == "SoftShellCrab")
            throw new BusinessRuleException("batch.crab_type_retired", "Cua lột không còn trong bảng phân loại (BR-028).");
        if (batch.HasHolding)
            await EnsureFreeBoxesAsync(batch.OperatorId, batch.BatchId, batch.SeedQuantity, ct);
        var costItems = cost.StandardCostItems.Select(i => new CostItemRequest
        {
            Category = i.Category, Description = i.Description, Quantity = i.Quantity, Unit = i.Unit, UnitPrice = (long)i.UnitPrice,
            Basis = i.Basis, CostBearer = i.CostBearer ?? "Batch",
        }).ToList();
        ValidateCostItems(costItems);
        if (batch.BatchMode == "P")
        {
            ValidateModePCostItems(batch, costItems);
            await ValidateV2SourcingForReviewAsync(batch, cost, ct);
            await ValidateBatchOffersAgainstSeedWeightAsync(batch, costItems, ct);
            var costNorms = await CostNormEvaluator.LoadAsync(parameters, batch.FundingOpenAt ?? batch.ApprovedAt, ct);
            CostNormEvaluator.ValidateModeP(batch, costItems, costNorms);
            var (totalFarmBoxes, concurrentBatches) = await LoadFarmOverlapContextAsync(batch, ct);
            var utilTotal = costItems.Where(i => i.Category == "Utilities").Sum(i => Amount(i.Quantity, i.UnitPrice));
            CostNormEvaluator.ValidateFarmUtilitiesOverlap(batch, utilTotal, totalFarmBoxes, concurrentBatches, costNorms);
        }
        var milestoneReqs = cost.TranchePlans.Select(p => new MilestoneRequest
        {
            No = p.TrancheNo, Kind = p.MilestoneKind ?? "Custom", Name = p.MilestoneName ?? $"Mốc {p.TrancheNo}", Pct = p.Pct ?? 0,
        }).ToList();
        ValidateMilestones(milestoneReqs, batch);
        if (BatchMilestonePolicy.IsTwoMilestoneV2(batch))
        {
            var (s, o, c, r) = BatchMilestonePolicy.SplitCostItemsWithContingency(cost.StandardCostItems);
            var v2Policy = capitalPolicies is not null
                ? await capitalPolicies.GetEffectiveAsync(batch.CrabType, batch.FundingOpenAt ?? batch.ApprovedAt, ct)
                : CapitalPolicyService.FallbackFor(batch.CrabType);
            var expected = BatchMilestonePolicy.BuildMilestonesForV2(s, o, c, r, v2Policy.OpsM1SharePct);
            BatchMilestonePolicy.EnsureMatchesServerPlan(milestoneReqs, expected);
        }
        if (!await db.Offers.AnyAsync(o => o.BatchId == batch.BatchId, ct))
            throw new BusinessRuleException("batch.offer_required", "Lô phải có ít nhất một chào giá (BR-043).");
        if (batch.Grade2DiscountPct is { } grade2Discount)
            await Grade2Pricing.EnsureInRangeAsync(grade2Discount, parameters, batch.FundingOpenAt ?? batch.ApprovedAt, ct);
        if (batch.BatchMode == "P")
        {
            if (batch.OfftakeBuyerPartyId is { } pBuyer &&
                (!await db.Parties.AnyAsync(p => p.PartyId == pBuyer && p.VerificationStatus == "Verified", ct) ||
                 !await parties.HasActiveRoleAsync(pBuyer, PartnerRoleTypes.OfftakeBuyer, ct)))
                throw new BusinessRuleException("batch.offtake_buyer_invalid", "Bên cam kết thu mua phải là đối tác đã xác minh, có vai trò bên thu mua đang hoạt động (BR-044).");
        }
        else if (batch.OfftakeBuyerPartyId is not { } buyer || !await db.Parties.AnyAsync(p => p.PartyId == buyer && p.VerificationStatus == "Verified", ct) ||
                 !await parties.HasActiveRoleAsync(buyer, PartnerRoleTypes.OfftakeBuyer, ct))
        {
            throw new BusinessRuleException("batch.offtake_buyer_invalid", "Bên cam kết thu mua phải là đối tác đã xác minh, có vai trò bên thu mua đang hoạt động (BR-044).");
        }
        if (batch.BatchMode == "P")
        {
            var total = CostTotal(cost.StandardCostItems);
            var perCrab = CostPerCrab(total, batch.SeedQuantity);
            var target = perCrab * batch.SeedQuantity;
            if (batch.MinViableCapital < perCrab || batch.MinViableCapital > target)
                throw new BusinessRuleException("batch.min_viable_above_target", "Vốn tối thiểu khả thi phải nằm trong khoảng từ Chi phí chuẩn 1 con đến vốn mục tiêu (BR-034).");
            batch.MinPreorderRatioPct ??= 0m;
            var tiers = await db.RemunerationTiers.Where(t => t.BatchId == batch.BatchId).OrderBy(t => t.TierNo)
                .Select(t => new RemunerationTierRequest { SurvivalFromPct = t.SurvivalFromPct, SurvivalToPct = t.SurvivalToPct, RatePct = t.RatePct })
                .ToListAsync(ct);
            ValidateTiers(tiers, batch.SurvivalThresholdPct ?? 0, batch.BaseRemunerationPct ?? 0);
        }
    }

    /// <summary>BR-054: người nuôi huỷ Lô bất kỳ lúc nào trước khi Lô mở, miễn chưa có khoản góp nào được xác nhận.
    /// Mọi khoản đã trả (vốn góp chưa ký xong hợp đồng, cọc đặt trước) được hoàn, và nhà đầu tư đã trả tiền được báo sau khi huỷ xong.</summary>
    public async Task<BatchResponse> CancelAsync(string code, CancelBatchRequest req, CancellationToken ct)
    {
        var (response, lapsed) = await CancelInTransactionAsync(code, req, ct);
        await lapsed.TellInvestorsAsync(emailNotifier, log);
        return response;
    }

    private Task<(BatchResponse Response, List<LapsedPayment> Lapsed)> CancelInTransactionAsync(string code, CancelBatchRequest req, CancellationToken ct)
        => WriteAsync(code, async (_, batch) =>
        {
            Validate(req);
            if (!Cancellable.Contains(batch!.Status))
                throw new BusinessRuleException("batch.not_cancellable", "Chỉ huỷ được Lô chưa mở (nháp, chờ duyệt, cần sửa, đang gọi vốn).");
            if (batch.CapitalClosedAt is not null || await db.Contributions.AnyAsync(c => c.BatchId == batch.BatchId && c.Status == "Confirmed", ct))
                throw new BusinessRuleException("batch.has_confirmed_capital", "Lô đã có khoản góp được xác nhận, không huỷ được (BR-054).");
            var before = await ResponseAsync(batch, ct);
            var now = AuditChain.Timestamp(clock.GetUtcNow());
            var reserved = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Reserved").ToListAsync(ct);
            foreach (var c in reserved)
            {
                c.Status = "Expired";
                c.ExpiresAt = now;
                c.UpdatedAt = now;
            }
            foreach (var r in await db.PaymentRequests.Where(r => r.Status == "Pending" && r.Contribution != null && r.Contribution.BatchId == batch.BatchId).ToListAsync(ct))
            {
                r.Status = "Cancelled";
                r.UpdatedAt = now;
            }
            batch.Status = "Cancelled";
            batch.CancelledAt = now;
            batch.CancelReason = req.Reason.Trim();
            batch.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            // Người đã trả tiền nhưng hợp đồng chưa đủ chữ ký cũng được hoàn đủ (BR-073, BR-079).
            // Khoản còn giữ chỗ mà hợp đồng đã đủ chữ ký thì chắc chắn chưa có tiền (có cả hai là đã xác nhận): Lô ký trước trả sau huỷ cả bản đó.
            await ContractVoiding.VoidUnsignedAsync(db, audit, reserved.Select(c => c.ContributionId).ToList(), "Người nuôi huỷ Lô", now, ct,
                includeFullySigned: batch.FundingPolicyVersion is not null);
            var lapsed = new List<LapsedPayment>();
            foreach (var c in reserved)
                if (await refunds.RefundPaidContributionAsync(c, $"Hoàn 100% vốn góp: người nuôi huỷ lô {batch.BatchCode}", now, ct) is > 0 and var refunded)
                    lapsed.Add(new LapsedPayment(c.ContributionId, c.InvestorId, refunded));
            await hooks.OnBatchCancelledAsync(batch, "Người nuôi huỷ Lô", ct);
            var after = await ResponseAsync(batch, ct);
            await audit.WriteAsync("batch", batch.BatchId, "cancel", before, after, ct);
            return (after, lapsed);
        }, ct);

    // ---------- chi phí thực tế (BR-037) ----------
    public Task<long> RecordActualCostAsync(string code, CostActualRequest req, CancellationToken ct)
        => WriteAsync(code, async (actor, batch) =>
        {
            Validate(req);
            if (batch!.Status is "Draft" or "PendingApproval" or "NeedsRevision" or "Rejected" or "Cancelled" or "Closed")
                throw new BusinessRuleException("batch.actual_cost_status", "Chỉ ghi chi phí thực tế cho Lô đã được duyệt và chưa đóng.");
            if (req.DocumentEvidenceId is null && string.IsNullOrWhiteSpace(req.DocumentRef))
                throw new BusinessRuleException("batch.actual_cost_document", "Chi phí thực tế phải kèm chứng từ (BR-037).");
            var cost = await db.StandardCostVersions.Where(v => v.BatchId == batch.BatchId && v.Status == "Locked").SingleOrDefaultAsync(ct)
                       ?? throw new BusinessRuleException("batch.cost_not_locked", "Lô chưa có kế hoạch chi phí đã khoá.");
            var costItem = await db.StandardCostItems.SingleOrDefaultAsync(i => i.CostRecordId == req.CostItemId && i.CostVersionId == cost.CostRecordId, ct)
                           ?? throw new NotFoundException("batch.cost_item_not_found", "Khoản chi không thuộc kế hoạch chi phí đã khoá của Lô.");
            if (batch.IsCreditA1() && costItem.Category == "Seed")
                throw new BusinessRuleException("batch.seed_cost_managed_by_payable",
                    "Chi phí mua cua đầu vào của lô mua chịu được ghi một lần từ chứng từ phiếu nghiệm thu trong Công nợ nhà cung cấp, không nhập tay trùng.");
            if (req.DocumentEvidenceId is { } evidenceId && !await db.Evidences.AnyAsync(e => e.EvidenceRecordId == evidenceId && e.BatchId == batch.BatchId, ct))
                throw new NotFoundException("batch.document_not_found", "Không tìm thấy chứng từ của Lô.");
            var row = new CostActual
            {
                BatchId = batch.BatchId, CostItemId = req.CostItemId, Amount = req.Amount, DocumentEvidenceId = req.DocumentEvidenceId,
                DocumentRef = req.DocumentRef?.Trim(), Note = req.Note?.Trim(), IncurredOn = req.IncurredOn, RecordedBy = actor.UserId,
                RecordedAt = clock.GetUtcNow(),
            };
            db.CostActuals.Add(row);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("cost_actual", row.CostRecordId, "record", null,
                new { batch.BatchCode, row.CostItemId, amount = req.Amount, row.DocumentEvidenceId, row.DocumentRef, row.IncurredOn }, ct);
            return row.CostRecordId;
        }, ct);

    // ---------- đọc ----------
    public async Task<BatchResponse> GetAsync(string code, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        RequireReader(batch, actor);
        var canWrite = batch.BatchMode == "P" ? actor.IsOwner && actor.OperatorId == batch.OperatorId : actor.IsAdmin;
        return await ResponseAsync(batch, ct, canWrite);
    }

    public async Task<PagedResult<BatchResponse>> ListMineAsync(BatchListQuery filter, PageQuery paging, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        if (actor.OperatorId is not { } operatorId)
            throw new ForbiddenException("batch.access_denied", "Bạn chưa thuộc hộ nuôi nào.");
        var page = await db.Batches.AsNoTracking().Where(b => b.OperatorId == operatorId).Filter(filter).OrderByDescending(b => b.BatchId).ToPagedAsync(paging, ct);
        return page.With(await ResponsesAsync(page.Items, b => b.BatchMode == "P" && actor.IsOwner, includeCost: false, ct));
    }

    private async Task<(int TotalFarmBoxes, List<ConcurrentBatchUtilitiesResponse> ConcurrentBatches)> LoadFarmOverlapContextAsync(
        Batch current, CancellationToken ct)
    {
        if (current.BatchMode != "P" || !current.HasHolding)
            return (0, []);

        var todayVn = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(VnOffset).DateTime);
        var now = clock.GetUtcNow();
        var saleDayHistory = await parameters.HistoryAsync(ParamKeys.InvestorSaleDays, ct);
        int InvestorSaleDaysOf(Batch b)
        {
            var at = b.FundingOpenAt ?? b.ApprovedAt ?? now;
            return (int)saleDayHistory.Where(h => h.From <= at).Select(h => h.Value).FirstOrDefault();
        }
        var (curStart, curEnd) = CostNormEvaluator.ResolveHoldingWindow(current, todayVn, InvestorSaleDaysOf(current));

        var totalFarmBoxes = await db.PhysicalSlots.AsNoTracking()
            .CountAsync(s => s.OperatorId == current.OperatorId && !s.SlotCode.StartsWith("~") &&
                             s.Status != "Removed" && s.Status != "Inactive", ct);

        string[] activeStatuses = ["PendingApproval", "Funding", "Sourcing", "Stocked", "InProduction"];
        var peers = await db.Batches.AsNoTracking()
            .Where(b => b.BatchId != current.BatchId &&
                        b.OperatorId == current.OperatorId &&
                        b.BatchMode == "P" &&
                        b.HasHolding &&
                        activeStatuses.Contains(b.Status) &&
                        (current.DispatchSiteId == null || b.DispatchSiteId == null || b.DispatchSiteId == current.DispatchSiteId))
            .OrderByDescending(b => b.BatchId)
            .ToListAsync(ct);

        if (peers.Count == 0) return (totalFarmBoxes, []);

        var peerIds = peers.Select(p => p.BatchId).ToList();
        var versions = await db.StandardCostVersions.AsNoTracking()
            .Where(v => peerIds.Contains(v.BatchId) && v.Status != "Superseded")
            .Include(v => v.StandardCostItems)
            .ToListAsync(ct);

        var versionByBatch = versions.GroupBy(v => v.BatchId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.Status == "Locked" ? 2 : v.Status == "Submitted" ? 1 : 0)
                .ThenByDescending(v => v.VersionNo).First());

        var overlapping = new List<ConcurrentBatchUtilitiesResponse>();
        foreach (var peer in peers)
        {
            var (pStart, pEnd) = CostNormEvaluator.ResolveHoldingWindow(peer, todayVn, InvestorSaleDaysOf(peer));
            if (!CostNormEvaluator.RangesOverlap(curStart, curEnd, pStart, pEnd)) continue;

            if (!versionByBatch.TryGetValue(peer.BatchId, out var ver)) continue;
            var utilTotal = ver.StandardCostItems.Where(i => i.Category == "Utilities")
                .Sum(i => Amount(i.Quantity, i.UnitPrice));
            if (utilTotal <= 0) continue;

            var days = Math.Max(1, peer.CycleDays + InvestorSaleDaysOf(peer));
            var boxes = Math.Max(1, peer.FundedQuantity ?? peer.SeedQuantity);
            var daily = (long)decimal.Round((decimal)utilTotal / days, 0, MidpointRounding.AwayFromZero);
            var rate = (long)decimal.Round((decimal)utilTotal / (boxes * days), 0, MidpointRounding.AwayFromZero);
            overlapping.Add(new ConcurrentBatchUtilitiesResponse(
                peer.BatchCode, peer.Title, peer.Status, boxes, pStart, pEnd, daily, rate));
        }

        return (totalFarmBoxes, overlapping);
    }

    /// <summary>BR-026: Lô có lưu nuôi thì sản lượng kế hoạch không vượt số hộp trống đã đánh số của trại.</summary>
    private async Task EnsureFreeBoxesAsync(long operatorId, long? currentBatchId, int plannedQuantity, CancellationToken ct)
    {
        var freeBoxes = await db.PhysicalSlots.CountAsync(s => s.OperatorId == operatorId && s.Status == "Available" &&
            !s.SlotCode.StartsWith("~") &&
            !db.SlotAllocations.Any(a => a.SlotId == s.SlotId && a.ReleasedAt == null && (currentBatchId == null || a.BatchId != currentBatchId)), ct);
        if (plannedQuantity > freeBoxes)
            throw new BusinessRuleException("batch.exceeds_free_boxes",
                $"Sản lượng kế hoạch ({plannedQuantity} con) vượt số hộp trống của trại ({freeBoxes} hộp) (BR-026).");
    }

    /// <summary>
    /// Lô có lưu nuôi giữ hộp từ lúc gửi duyệt: số con của Lô này không vượt hộp trống trừ phần các Lô khác đang giữ mà chưa xếp cua.
    /// Bản nháp, Lô bị từ chối, trả về sửa hoặc huỷ không giữ hộp; chốt vốn thấp hơn kế hoạch thì chỉ giữ theo số con được cấp vốn.
    /// Lúc Admin duyệt không tính Lô khác còn chờ duyệt, để hai Lô đã gửi từ trước không khoá lẫn nhau.
    /// Gọi trong transaction đã khoá dòng dbo.operator nên hai lượt gửi đồng thời không cùng giữ một hộp.
    /// </summary>
    internal async Task EnsureUnreservedBoxesAsync(Batch batch, bool includePending, CancellationToken ct)
    {
        var freeBoxes = await db.PhysicalSlots.CountAsync(s => s.OperatorId == batch.OperatorId && s.Status == "Available" &&
            !s.SlotCode.StartsWith("~") &&
            !db.SlotAllocations.Any(a => a.SlotId == s.SlotId && a.ReleasedAt == null && a.BatchId != batch.BatchId), ct);
        string[] holdingStatuses = includePending
            ? ["PendingApproval", "Funding", "Sourcing", "InProduction"] : ["Funding", "Sourcing", "InProduction"];
        var others = await db.Batches.AsNoTracking()
            .Where(b => b.OperatorId == batch.OperatorId && b.BatchId != batch.BatchId && b.HasHolding && holdingStatuses.Contains(b.Status))
            .Select(b => new
            {
                b.Title, Target = b.FundedQuantity ?? b.SeedQuantity,
                Placed = db.SlotAllocations.Count(a => a.BatchId == b.BatchId && a.ReleasedAt == null),
            }).ToListAsync(ct);
        var held = others.Select(o => new { o.Title, Boxes = Math.Max(0, o.Target - o.Placed) }).Where(o => o.Boxes > 0).ToList();
        var remaining = Math.Max(0, freeBoxes - held.Sum(o => o.Boxes));
        if (held.Count > 0 && batch.SeedQuantity > remaining)
            throw new BusinessRuleException("batch.boxes_reserved",
                $"Trại có {freeBoxes} hộp trống, nhưng {string.Join(", ", held.Select(o => $"{LotNames.Call(o.Title)} đang giữ {o.Boxes}"))} hộp. " +
                $"Lô này có {batch.SeedQuantity} con, hiện chỉ nhận được tối đa {remaining} con.");
    }

    private Task<List<GradeRule>> SizeRulesAsync(string crabType, CancellationToken ct)
        => db.GradeRuleSets.AsNoTracking()
            .Where(s => s.CrabType == crabType && s.Status == "Active")
            .SelectMany(s => s.Rules.Where(r => r.RuleKind == "Size" && r.Metric == "WeightG"))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SpecResponse>> SpecsAsync(string? crabType, CancellationToken ct)
    {
        var specs = await db.ProductSpecifications.AsNoTracking().Where(s => s.Status == "Active" && (crabType == null || s.CrabType == crabType))
            .OrderBy(s => s.CrabType).ThenBy(s => s.SizeRank).ThenByDescending(s => s.GradeRank)
            .Select(s => new SpecResponse(s.OfferRecordId, s.SpecCode, s.CrabType, s.SizeCode, s.GradeCode, s.LiveCondition, s.Name,
                (long?)s.RefMinPricePerKg, (long?)s.RefMaxPricePerKg, s.RefMapePct))
            .ToListAsync(ct);

        // Cùng bộ quy tắc và khối lượng quy đổi với BuildOffersAsync; không lọc loại cua thì lấy ngưỡng của từng loại.
        var rulesByType = new Dictionary<string, List<GradeRule>>();
        foreach (var type in specs.Select(s => s.CrabType).Distinct())
            rulesByType[type] = await SizeRulesAsync(type, ct);
        return specs.Select(s =>
        {
            var rules = rulesByType[s.CrabType];
            var rule = rules.FirstOrDefault(r => r.ResultLabel == s.SizeCode);
            return s with
            {
                WeightFromG = rule?.LowerBound, WeightToG = rule?.UpperBound, WeightBoundary = rule?.Boundary,
                ConversionWeightG = DeriveConversionWeightG(s.SizeCode, rules),
            };
        }).ToList();
    }

    internal Task<StandardCostVersion?> CostAsync(long batchId, CancellationToken ct)
        => db.StandardCostVersions.Include(v => v.StandardCostItems).Include(v => v.TranchePlans).AsSplitQuery()
            .Where(v => v.BatchId == batchId).OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(ct);

    internal async Task<BatchResponse> ResponseAsync(Batch b, CancellationToken ct, bool canWrite = true, bool includeCost = true)
        => (await ResponsesAsync([b], _ => canWrite, includeCost, ct)).Single();

    /// <summary>Mô tả nhiều Lô. Không kèm chi phí thì số truy vấn không đổi theo số Lô; kèm chi phí chỉ dùng cho một Lô.</summary>
    internal async Task<IReadOnlyList<BatchResponse>> ResponsesAsync(IReadOnlyList<Batch> page, Func<Batch, bool> canWrite, bool includeCost, CancellationToken ct)
    {
        if (page.Count == 0) return [];
        var facts = await BatchFacts.LoadAsync(db, parameters, page, clock.GetUtcNow(), ct);
        await facts.LoadTermsAsync(db, page, ct);
        var result = new List<BatchResponse>(page.Count);
        foreach (var b in page) result.Add(await ResponseAsync(b, facts, canWrite(b), includeCost, ct));
        return result;
    }

    private async Task<BatchResponse> ResponseAsync(Batch b, BatchFacts facts, bool canWrite, bool includeCost, CancellationToken ct)
    {
        var sizeRules = facts.SizeRulesOf(b);
        var offers = facts.OffersOf(b)
            .Select(o => new OfferResponse(o.OfferRecordId, o.Spec.SpecCode,
                SpecWeightLabels.FormatRange(o.Spec.SizeCode, sizeRules.GetValueOrDefault(o.Spec.SizeCode), o.Spec.Name),
                o.Spec.SizeCode, o.Spec.GradeCode, (long)o.PricePerKg,
                o.ConversionWeightG, o.OfferedQuantity, (long?)(o.RefMinPricePerKg ?? o.Spec.RefMinPricePerKg),
                (long?)(o.RefMaxPricePerKg ?? o.Spec.RefMaxPricePerKg), o.RefMapePct ?? o.Spec.RefMapePct)).ToList();
        var tiers = facts.TiersOf(b).Select(t => new RemunerationTierResponse(t.TierNo, t.SurvivalFromPct, t.SurvivalToPct, t.RatePct)).ToList();
        PartyRefResponse? RefOf(long? partyId) => facts.PartyOf(partyId) is { } p ? new(p.PartyId, p.PartyCode, p.LegalName) : null;
        var site = facts.SiteOf(b) is { } s ? new SiteRefResponse(s.PartyRecordId, s.SiteCode, s.Name, s.AddressLine, s.Latitude, s.Longitude) : null;
        var plannedSupplier = facts.PlannedSupplierOf(b);
        CostPlanResponse? plan = null;
        CapitalPlanSummaryResponse? capitalPlanSummary = null;
        if (includeCost && await CostAsync(b.BatchId, ct) is { } cost)
        {
            var actuals = await db.CostActuals.AsNoTracking().Where(a => a.BatchId == b.BatchId)
                .GroupBy(a => a.CostItemId).Select(g => new { g.Key, Total = g.Sum(a => a.Amount) }).ToDictionaryAsync(x => x.Key, x => (long)x.Total, ct);
            var total = CostTotal(cost.StandardCostItems);
            var perCrab = b.StandardCostPerCrab is { } locked ? (long)locked : CostPerCrab(total, b.SeedQuantity);
            var funded = b.FundedQuantity ?? b.SeedQuantity;
            var normMoment = b.FundingOpenAt ?? b.ApprovedAt;
            var costNorms = b.BatchMode == "P" && b.HasHolding
                ? await CostNormEvaluator.LoadAsync(parameters, normMoment, ct)
                : CostNormEvaluator.DefaultConfig;
            var feedPeers = b.BatchMode == "P" && b.HasHolding ? await FeedPricePeers.LoadAsync(db, b.BatchId, ct) : null;
            var (itemAssessments, planAssessment) = CostNormEvaluator.EvaluateSaved(b, cost.StandardCostItems.ToList(), costNorms, feedPeers);
            if (b.BatchMode == "P" && b.HasHolding)
            {
                var (totalFarmBoxes, concurrentBatches) = await LoadFarmOverlapContextAsync(b, ct);
                var utilTotal = cost.StandardCostItems.Where(i => i.Category == "Utilities").Sum(i => Amount(i.Quantity, i.UnitPrice));
                var overlap = CostNormEvaluator.EvaluateFarmUtilitiesOverlap(b, utilTotal, totalFarmBoxes, concurrentBatches, costNorms);
                if (overlap is not null)
                {
                    var mergedLevel = CostNormEvaluator.MergeLevel(planAssessment.OverallLevel, overlap.Level);
                    var mergedSummary = overlap.Level != "Ok" && !string.IsNullOrWhiteSpace(overlap.Message)
                        ? (planAssessment.OverallLevel == "Ok" ? overlap.Message : $"{planAssessment.Summary} {overlap.Message}")
                        : planAssessment.Summary;
                    planAssessment = planAssessment with { OverallLevel = mergedLevel, Summary = mergedSummary, FarmUtilitiesOverlap = overlap };
                }
            }
            var orderedPlans = cost.TranchePlans.OrderBy(p => p.TrancheNo).ToList();
            long[]? v2Amounts = null;
            var v2Policy = b.BatchMode == "P"
                ? (capitalPolicies is not null
                    ? await capitalPolicies.GetEffectiveAsync(b.CrabType, b.FundingOpenAt ?? b.ApprovedAt, ct)
                    : CapitalPolicyService.FallbackFor(b.CrabType))
                : CapitalPolicyService.FallbackFor(b.CrabType);
            if (BatchMilestonePolicy.IsTwoMilestoneV2(b) && (orderedPlans.Count == 2 || orderedPlans.Count == 3) && perCrab > 0 && funded > 0)
            {
                var (seed, ops, c, r) = BatchMilestonePolicy.SplitCostItemsWithContingency(cost.StandardCostItems);
                if (seed > 0 && ops > 0 && r <= 0 && ((c == 0 && orderedPlans.Count == 2) || (c > 0 && orderedPlans.Count == 3)))
                {
                    var exact = BatchMilestonePolicy.ComputeExactAmountsWithContingency(perCrab * funded, seed, ops, c, v2Policy.OpsM1SharePct);
                    v2Amounts = c > 0 ? [exact.M1, exact.M2, exact.M3] : [exact.M1, exact.M2];
                }
            }
            plan = new CostPlanResponse(cost.VersionNo, cost.Status, total, perCrab, perCrab * b.SeedQuantity,
                cost.StandardCostItems.OrderBy(i => i.CostRecordId).Select(i => new CostItemResponse(i.CostRecordId, i.Category, i.Description,
                    i.Quantity, i.Unit, (long)i.UnitPrice, Amount(i.Quantity, i.UnitPrice), i.Basis, i.CostBearer,
                    actuals.GetValueOrDefault(i.CostRecordId), itemAssessments.GetValueOrDefault(i.CostRecordId))).ToList(),
                orderedPlans.Select((p, idx) => new MilestoneResponse(p.TrancheNo, p.MilestoneKind ?? "Custom",
                    p.MilestoneName ?? $"Mốc {p.TrancheNo}", p.Pct ?? 0, p.UnlockCondition,
                    v2Amounts is not null && idx < v2Amounts.Length ? v2Amounts[idx]
                        : p.Pct is { } pct ? MilestoneAmount(pct, perCrab, funded) : null)).ToList(),
                cost.LockedAt, b.BatchMode == "P" && b.HasHolding ? planAssessment : null, cost.SeedWeightTolerancePct);
            if (b.BatchMode == "P" && b.HasHolding)
            {
                var sourcingPlans = await db.BatchSourcingPlans.AsNoTracking()
                    .Where(sp => sp.CostVersionId == cost.CostRecordId)
                    .OrderBy(sp => sp.SequenceNo)
                    .ToListAsync(ct);
                capitalPlanSummary = CapitalDisbursementRuleBuilder.Build(
                    b, cost.StandardCostItems.ToList(), sourcingPlans, v2Policy, maskSupplierContact: false, costNorms, feedPeers, cost.SeedWeightTolerancePct);
            }
        }
        SupplierTermsSummaryResponse? supplierTerms = null;
        if (b.IsSingleSupplierV2())
        {
            var supParty = facts.PartyOf(b.SupplierPartyId);
            var supRoleActive = facts.SupplierIsActive(b);
            var seedCostItem = plan?.Items.FirstOrDefault(i => i.Category == "Seed");
            var pricePerKg = seedCostItem is { UnitPrice: > 0 } ? seedCostItem.UnitPrice : (long?)null;
            var repG = b.InputRepresentativeWeightG ?? InputWeightBrackets.Find(b.InputWeightBracketId)?.RepresentativeG;
            var seedBudget = pricePerKg is { } px && repG is { } rg
                ? InputWeightBrackets.ComputeBudgetVnd(b.SeedQuantity, rg, px)
                : seedCostItem?.Amount;
            supplierTerms = new SupplierTermsSummaryResponse(
                b.SupplierTermsVersion,
                b.SupplierPartyId,
                supParty?.LegalName,
                supParty?.VerificationStatus,
                supRoleActive,
                b.InputWeightBracketId,
                b.InputMinWeightG,
                b.InputMaxWeightG,
                b.InputRepresentativeWeightG,
                pricePerKg,
                seedBudget,
                b.SupplierReplacementWindowHours ?? 24,
                b.SupplierCreditDays ?? 7,
                b.SupplierPriceValidUntil,
                b.SupplierAgreementDocId,
                b.SupplierAgreementDocId is { } did ? $"/api/batches/{Uri.EscapeDataString(b.BatchCode)}/supplier-agreement-proof/{did}/file" : null,
                b.SupplierAgreementStatus,
                b.SupplierAgreementNote,
                b.SupplierAgreedAt,
                b.SupplierAgreementVerifiedAt);
        }
        var editable = canWrite && Editable.Contains(b.Status);
        return new BatchResponse(b.BatchCode, b.BatchMode, b.Status, b.Title, b.CrabType, b.OperatorId,
            RefOf(b.ExecutorPartyId), b.SeedQuantity, b.FundedQuantity, b.HasHolding,
            b.HasHolding ? b.CycleDays : null, b.RestockCutoffDays, b.ExpectedAvgWeightG, b.ExpectedGrade, b.SaleDays, DeliveryRange.RadiusOf(b), site,
            b.ExpectedReceiptDate, (long)b.TargetCapital, (long)b.MinViableCapital, b.MinViableBasis, (long)b.MinContribution,
            b.SurvivalThresholdPct, b.BaseRemunerationPct, tiers, b.FloorPricePerKg is { } floor ? (long)floor : null,
            RefOf(b.OfftakeBuyerPartyId), b.SettlementBasis, b.PlatformFeeRatePct, offers, plan,
            b.FundingOpenAt, b.FundingDeadline, b.PreorderDeadline, b.RejectionReason, b.CancelReason,
            editable, editable, canWrite && Cancellable.Contains(b.Status) && b.CapitalClosedAt is null, b.FarTrancheMinVnd, b.AllowLocalRemainder,
            b.MinPreorderRatioPct, b.SourcingLeadDays, plannedSupplier,
            b.SourcingPolicy, !b.IsCreditA1(), b.SourcingTermsVersion, supplierTerms,
            b.MinPlannedQuantity, (long)b.ContingencyBudgetVnd, b.SeedPayoutMode, capitalPlanSummary,
            facts.Grade2DiscountOf(b),
            b.ReviewIssuesJson is null ? [] : System.Text.Json.JsonSerializer.Deserialize<List<BatchReviewIssue>>(b.ReviewIssuesJson));
    }

    /// <summary>Kiểm tra tên và SĐT nhà cung cấp cua đầu vào do người nuôi khai khi soạn Lô.</summary>
    internal static (string Name, string NormalizedPhone) ValidatePlannedSupplierInput(string? rawName, string? rawPhone)
    {
        var name = Regex.Replace(rawName?.Trim() ?? "", @"\s+", " ");
        if (name.Length < 2 || name.Length > 200 || !name.Any(char.IsLetter))
            throw new BusinessRuleException("batch.invalid_supplier_name",
                "Tên nơi cung cấp cua phải có chữ cái và từ 2 đến 200 ký tự.");
        if (!PhoneNumbers.TryNormalizeVietnam(rawPhone, out var normalizedPhone))
            throw new BusinessRuleException("batch.invalid_supplier_phone",
                "Số điện thoại nhà cung cấp phải là số Việt Nam hợp lệ (10 số di động đầu 03, 05, 07, 08, 09 hoặc máy bàn đầu 02).");
        return (name, normalizedPhone);
    }

    /// <summary>Không cho chào bán cỡ thương phẩm có cận trên nhỏ hơn khối lượng tối thiểu của cỡ cua đầu vào (nuôi cua không xuống ký).</summary>
    internal static void ValidateOfferSizesAgainstInputWeight(
        decimal inputMinWeightG,
        IReadOnlyList<(string SizeCode, string SpecName)> offers,
        IReadOnlyList<GradeRule> sizeRules)
    {
        if (inputMinWeightG <= 0m) return;
        foreach (var (sizeCode, _) in offers)
        {
            if (string.Equals(sizeCode, "OUT", StringComparison.OrdinalIgnoreCase)) continue;
            var rule = sizeRules.FirstOrDefault(r => string.Equals(r.ResultLabel, sizeCode, StringComparison.OrdinalIgnoreCase));
            var inclusiveUpper = rule is not null &&
                (string.Equals(rule.Boundary, "UpperInclusive", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(rule.Boundary, "BothInclusive", StringComparison.OrdinalIgnoreCase));
            if (rule is { UpperBound: { } upperG } && (inclusiveUpper ? upperG < inputMinWeightG : upperG <= inputMinWeightG))
                throw new BusinessRuleException("batch.offer_smaller_than_input",
                    $"Cỡ bán {sizeCode} (dưới {upperG:0.#} g) nhỏ hơn cỡ cua đầu vào (từ {inputMinWeightG:0.#} g/con). Không thể chào bán cỡ nhỏ hơn cua đầu vào.");
        }
    }

    internal static bool TryResolveSeedAvgInputWeightG(Batch batch, IReadOnlyList<CostItemRequest> items, out decimal avgWeightG)
    {
        avgWeightG = 0m;
        if (batch.SeedQuantity <= 0) return false;
        var seed = items.FirstOrDefault(i => i.Category == "Seed" && string.Equals(i.Unit.Trim(), "kg", StringComparison.OrdinalIgnoreCase) && i.Quantity > 0);
        if (seed is null) return false;
        avgWeightG = seed.Quantity * 1000m / batch.SeedQuantity;
        return avgWeightG > 0m;
    }

    private async Task ValidateBatchOffersAgainstSeedWeightAsync(Batch batch, IReadOnlyList<CostItemRequest> items, CancellationToken ct)
    {
        if (!TryResolveSeedAvgInputWeightG(batch, items, out var avgWeightG)) return;
        var offers = await db.Offers.AsNoTracking().Where(o => o.BatchId == batch.BatchId).Include(o => o.Spec)
            .Select(o => new ValueTuple<string, string>(o.Spec.SizeCode, o.Spec.Name))
            .ToListAsync(ct);
        if (offers.Count == 0) return;
        var bracket = InputWeightBrackets.Find(batch.InputWeightBracketId)
            ?? InputWeightBrackets.FindByRepresentativeG((int)decimal.Round(avgWeightG, 0, MidpointRounding.AwayFromZero));
        var sizeRules = await SizeRulesAsync(batch.CrabType, ct);
        ValidateOfferSizesAgainstInputWeight(bracket?.MinG ?? avgWeightG, offers, sizeRules);
    }

    private async Task<(long PartyId, string ApprovalStatus)?> ResolvePlannedSupplierAsync(BatchRequest req, DateTimeOffset now, CancellationToken ct)
    {
        var hasText = !string.IsNullOrWhiteSpace(req.SupplierName) || !string.IsNullOrWhiteSpace(req.SupplierPhone);
        if (req.SupplierPartyId is null && !hasText) return null;

        if (!hasText && req.SupplierPartyId is { } onlyId)
        {
            var picked = await db.Parties.AsNoTracking()
                .Where(p => p.PartyId == onlyId && p.VerificationStatus != "Rejected" &&
                            p.Roles.Any(r => r.RoleType == PartnerRoleTypes.Supplier && r.ValidTo == null && r.Status != "Revoked"))
                .Select(p => new { p.PartyId, p.VerificationStatus })
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("batch.supplier_not_found", "Không tìm thấy nhà cung cấp đã chọn.");
            return (picked.PartyId, picked.VerificationStatus == "Verified" ? "Approved" : "Pending");
        }

        var (name, normalizedPhone) = ValidatePlannedSupplierInput(req.SupplierName, req.SupplierPhone);
        var variants = PhoneNumbers.Variants(normalizedPhone);

        Party? matched = null;
        if (req.SupplierPartyId is { } sid)
        {
            matched = await db.Parties.Include(p => p.Roles)
                .SingleOrDefaultAsync(p => p.PartyId == sid && p.VerificationStatus != "Rejected" &&
                    p.Phone != null && variants.Contains(p.Phone) &&
                    p.Roles.Any(r => r.RoleType == PartnerRoleTypes.Supplier && r.ValidTo == null && r.Status != "Revoked"), ct);
        }

        matched ??= await db.Parties.Include(p => p.Roles)
            .Where(p => p.VerificationStatus != "Rejected" &&
                p.Phone != null && variants.Contains(p.Phone) &&
                p.Roles.Any(r => r.RoleType == PartnerRoleTypes.Supplier && r.ValidTo == null && r.Status != "Revoked"))
            .OrderBy(p => p.VerificationStatus == "Verified" ? 0 : 1)
            .ThenBy(p => p.PartyId)
            .FirstOrDefaultAsync(ct);

        if (matched is not null)
        {
            if (matched.VerificationStatus == "Pending" && matched.CreatedBy == me.UserId && matched.LegalName != name)
            {
                matched.LegalName = name;
                matched.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }
            return (matched.PartyId, matched.VerificationStatus == "Verified" ? "Approved" : "Pending");
        }

        var created = new Party
        {
            LegalName = name,
            PartyType = PartyDirectory.FarmPartyType(name),
            Phone = normalizedPhone,
            VerificationStatus = "Verified",
            VerifiedAt = now,
            CreatedBy = me.UserId,
            RegisteredAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        created.Roles.Add(new PartnerRole
        {
            RoleType = PartnerRoleTypes.Supplier,
            Status = "Active",
            ValidFrom = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.Parties.Add(created);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("party", created.PartyId, "record_external", null,
            new { created.PartyId, created.LegalName, created.PartyType, created.Phone, created.VerificationStatus }, now, ct);
        return (created.PartyId, "Approved");
    }

    private async Task SyncPlannedSupplierAsync(Batch batch, (long PartyId, string ApprovalStatus)? supplier, CancellationToken ct)
    {
        if (supplier is not { } sup) return;
        var existing = await db.BatchParticipants
            .Where(bp => bp.BatchId == batch.BatchId && bp.ParticipantRole == ParticipantRoles.Supplier)
            .ToListAsync(ct);
        if (existing.Count == 1 && existing[0].PartyId == sup.PartyId)
        {
            existing[0].ApprovalStatus = sup.ApprovalStatus;
            existing[0].ResponsibilityScope ??= PlannedSupplierScope;
            await db.SaveChangesAsync(ct);
            return;
        }
        if (existing.Count > 0)
            db.BatchParticipants.RemoveRange(existing);
        var now = clock.GetUtcNow();
        db.BatchParticipants.Add(new BatchParticipant
        {
            BatchId = batch.BatchId,
            PartyId = sup.PartyId,
            ParticipantRole = ParticipantRoles.Supplier,
            ResponsibilityScope = PlannedSupplierScope,
            ApprovalStatus = sup.ApprovalStatus,
            JoinedAt = now,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>BR-146: số tiền mốc = tỷ lệ của mốc × Chi phí chuẩn mỗi con × số con được cấp vốn.</summary>
    public static long MilestoneAmount(decimal pct, long costPerCrab, int fundedQuantity)
        => (long)decimal.Round(pct / 100m * costPerCrab * fundedQuantity, 0, MidpointRounding.ToZero);

    private static void RequireEditable(Batch batch)
    {
        if (!Editable.Contains(batch.Status))
            throw new BusinessRuleException("batch.invalid_transition", "Chỉ sửa được Lô nháp hoặc Lô được yêu cầu sửa (BR-052, BR-054).");
    }

    private static readonly TimeSpan VnOffset = TimeSpan.FromHours(7);

    internal static void Validate(object request)
    {
        if (ValidationMessages.Check(request) is { Count: > 0 } problems)
            throw new BusinessRuleException("batch.invalid_data", string.Join(" ", problems));
    }
}

/// <summary>Điểm nối giữa Lô và các nhóm sau (đặt trước, nguồn hàng): Lô mở, Lô huỷ. Bản mặc định không làm gì.</summary>
public interface IBatchLifecycleHooks
{
    /// <summary>Số con quy đổi của các đơn đặt trước đã cọc, chưa huỷ (BR-077, BR-078), theo từng Lô; Lô chưa có đơn thì không có khoá.</summary>
    Task<IReadOnlyDictionary<long, int>> DepositedPreorderCrabsAsync(IReadOnlyCollection<long> batchIds, CancellationToken ct);
    async Task<int> DepositedPreorderCrabsAsync(long batchId, CancellationToken ct)
        => (await DepositedPreorderCrabsAsync([batchId], ct)).GetValueOrDefault(batchId);
    /// <summary>Lô mở: đơn đặt trước đã cọc chuyển Confirmed (BR-083).</summary>
    Task OnBatchOpenedAsync(Batch batch, CancellationToken ct);
    /// <summary>Lô huỷ hoặc không mở: hoàn mọi khoản cọc (BR-054, BR-079).</summary>
    Task OnBatchCancelledAsync(Batch batch, string reason, CancellationToken ct);
}

public sealed class NoBatchLifecycleHooks : IBatchLifecycleHooks
{
    public Task<IReadOnlyDictionary<long, int>> DepositedPreorderCrabsAsync(IReadOnlyCollection<long> batchIds, CancellationToken ct)
        => Task.FromResult<IReadOnlyDictionary<long, int>>(new Dictionary<long, int>());
    public Task OnBatchOpenedAsync(Batch batch, CancellationToken ct) => Task.CompletedTask;
    public Task OnBatchCancelledAsync(Batch batch, string reason, CancellationToken ct) => Task.CompletedTask;
}
