using System.Globalization;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.SettlementEngine;
using Microsoft.EntityFrameworkCore;
using SettlementEntity = CrabShare.Api.Infrastructure.Persistence.Entities.Settlement;

namespace CrabShare.Api.Features.Settlement;

/// <summary>
/// Tính quyết toán theo Business Rule v1.5 (BR-183 – BR-201). Lô phải đủ sáu điều kiện chờ quyết toán (AwaitingSettlement).
/// Lô P: doanh thu thực thu = tổng dòng doanh thu; phí nền tảng = tỷ lệ phí của Lô × doanh thu; chi phí trừ theo cơ sở đã chọn
/// (Chi phí chuẩn mỗi con × số con được cấp vốn, hoặc chi phí thực tế có chứng từ); Pool = doanh thu − phí − chi phí trừ; thù lao theo bậc
/// của tỷ lệ sống; chia cho nhà đầu tư bằng <see cref="SettlementCalculator"/>. Lô T: kết quả thương vụ nội bộ của CrabShare. Lô A: hoa hồng
/// trên hàng đã giao và đã thu tiền, phần còn lại chi cho nhà cung cấp. Không khấu trừ thuế trên bảng (v1.5).
/// </summary>
public sealed class SettlementService(AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock)
{
    public static readonly string[] LockedStatuses = ["Approved", "PaidOut", "Closed"];
    private static readonly string[] SettleableBatchStatuses = ["AwaitingSettlement", "Settling"];

    // ---------- Tính bảng nháp ----------

    public Task<(SettlementResponse Settlement, bool Created)> CalculateAsync(string batchCode, CalculateSettlementRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await db.Batches
                .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {batchCode}")
                .Include(b => b.Settlement).ThenInclude(s => s!.SettlementLines)
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
            if (!SettleableBatchStatuses.Contains(batch.Status))
                throw new BusinessRuleException("settlement.batch_not_ready", "Lô chưa đủ sáu điều kiện chờ quyết toán (BR-183).");
            var existing = batch.Settlement;
            if (existing is not null && LockedStatuses.Contains(existing.Status))
                throw new ConflictException("settlement.locked", "Bảng quyết toán đã duyệt nên không tính lại được (BR-206).");
            if (batch.IsCreditA1() && batch.SettlementBasis == "ActualCost")
            {
                var unreconciled = await db.SupplierPayables.AsNoTracking().AnyAsync(p =>
                    p.BatchId == batch.BatchId &&
                    p.PrincipalAmountVnd > 0 &&
                    (p.CostActualId == null || p.ReconciliationFlag == "Disputed" || p.ReconciliationFlag == "NeedsReconciliation"), ct);
                if (unreconciled)
                    throw new BusinessRuleException("settlement.payable_unreconciled",
                        batch.UsesUnifiedPayablePolicy()
                            ? "Còn phiếu nhận mua chịu chưa ghi được chi phí thực tế từ biên bản QC hoặc đang có tranh chấp/cần đối soát công nợ vựa; hãy xử lý trước khi quyết toán."
                            : "Còn phiếu nhận mua chịu thiếu chứng từ bàn giao để ghi chi phí thực tế hoặc đang có tranh chấp công nợ vựa; hãy xử lý trước khi quyết toán.");
            }
            // Quyết định 2A: chốt tiền chờ mốc giữa vụ xử lý xong.
            await RequireMidCycleSettledAsync(db, batch, ct);

            var figures = await FiguresAsync(batch, ct);
            var shares = batch.BatchMode == "P"
                ? await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batch.BatchId).OrderBy(s => s.InvestorId)
                    .Select(s => new { s.InvestorId, s.ConfirmedAmount }).ToListAsync(ct)
                : [];
            if (batch.BatchMode == "P" && shares.Count == 0)
                throw new BusinessRuleException("settlement.no_capital_shares", "Lô chưa chốt vốn nên chưa có tỷ lệ để chia.");

            SettlementResult? result = null;
            var debts = batch.BatchMode == "P" ? await InvestorDebtsAsync(db, batch.BatchId, ct) : [];
            var distributed = batch.BatchMode == "P" ? await Distribution.SharesAsync(db, batch.BatchId, ct) : [];
            var adjust = new Dictionary<long, long>();
            var offsets = new Dictionary<long, long>();
            var revenue = figures.Revenue;
            long fee = 0, deductible, pool, remuneration = 0, commission = 0, supplier = 0;
            decimal? commissionPct = null;
            switch (batch.BatchMode)
            {
                case "P":
                    deductible = figures.Deductible;
                    var capital = shares.Select(s => (s.InvestorId, (long)s.ConfirmedAmount)).ToList();
                    SettlementResult Split(long total) => SplitP(figures, capital, total);
                    // Cua chia cho nhà đầu tư không vào doanh thu; phần lệch so với tỷ lệ vốn bù bằng tiền, tổng bằng 0, không làm ai âm.
                    // Bù trước rồi mới trừ nợ tiền cua, để tiền được cộng cũng trả được nợ.
                    adjust = Distribution.Adjust(distributed, Split(figures.Revenue).Lines.ToDictionary(l => l.InvestorId, l => l.NetPayout),
                        await Distribution.TopUpsPaidAsync(db, batch.BatchId, ct)).Adjustments;
                    // Tiền trại đền phần cua không giao được đã nằm trong tài khoản Lô: cộng đúng cho người được đền.
                    foreach (var (investorId, amount) in await Distribution.CompensationsPaidAsync(db, batch.BatchId, ct))
                        adjust[investorId] = adjust.GetValueOrDefault(investorId) + amount;
                    SettlementResult Adjusted(long total)
                    {
                        var r = Split(total);
                        return r with { Lines = r.Lines.Select(l => l with { NetPayout = l.NetPayout + adjust.GetValueOrDefault(l.InvestorId) }).ToList() };
                    }
                    offsets = OffsetDebts(figures.Revenue, debts, Adjusted);
                    revenue += OffsetSources(debts, offsets).Sum(o => o.Goods);
                    fee = Money(revenue * figures.FeeRatePct / 100m);
                    result = Adjusted(revenue);
                    pool = result.RevenuePool;
                    remuneration = result.OperatorRemuneration;
                    break;
                case "T":
                    // BR-200: kết quả thương vụ = doanh thu thực thu − giá vốn mua cua − chi phí trực tiếp thực tế có chứng từ.
                    deductible = figures.PurchaseCost + figures.ActualCostExceptSeed - figures.OverdueCost;
                    pool = figures.Revenue - deductible;
                    break;
                default:
                    // BR-201: hoa hồng trên hàng đã giao, đã nghiệm thu và đã thu tiền; phần còn lại chi cho nhà cung cấp.
                    commissionPct = batch.CommissionPct ?? 0;
                    commission = Money(figures.SalesRevenue * commissionPct.Value / 100m);
                    supplier = figures.Revenue - commission;
                    fee = commission;
                    deductible = supplier;
                    pool = 0;
                    break;
            }

            var now = Now();
            var settlement = existing ?? new SettlementEntity { BatchId = batch.BatchId, RevisionNo = 0, CreatedAt = now };
            var before = existing is null ? null : Snapshot(existing);
            if (existing is not null)
            {
                db.SettlementLines.RemoveRange(existing.SettlementLines);
                await db.SaveChangesAsync(ct);
            }
            settlement.RevisionNo++;
            settlement.SettlementMode = batch.BatchMode;
            settlement.SettlementBasis = batch.SettlementBasis;
            settlement.ActualRevenue = revenue;
            settlement.PlatformFeeRatePct = batch.BatchMode == "P" ? figures.FeeRatePct : 0;
            settlement.PlatformFee = fee;
            settlement.LockedStandardCost = deductible;
            settlement.StandardCostDeductible = figures.StandardDeductible;
            settlement.ActualCostTotal = figures.ActualCost;
            settlement.ExcludedFaultCost = figures.OverdueCost;
            settlement.DisbursedTotal = figures.Disbursed;
            settlement.UndisbursedCost = batch.BatchMode == "P" ? Math.Max(0, deductible - figures.Disbursed) : 0;
            settlement.CustomerRefunds = figures.Refunds;
            settlement.ReceivedCount = figures.Received;
            settlement.DeadCount = figures.Dead;
            settlement.SurvivalRatePct = batch.BatchMode == "P" ? figures.SurvivalPct : null;
            settlement.RevenuePool = pool;
            settlement.OperatorSharePct = batch.BatchMode == "P" ? figures.RemunerationPct : 0;
            settlement.OperatorRemuneration = remuneration;
            settlement.DepreciationAmount = 0;
            settlement.TaxTotal = 0;
            settlement.UncoveredLoss = result?.UncoveredLoss ?? 0;
            settlement.CommissionPct = commissionPct;
            settlement.CommissionAmount = commission;
            settlement.SupplierPayout = supplier;
            settlement.IsLiquidation = batch.LiquidationStartedAt is not null;
            settlement.SeedBudgetVnd = figures.SeedBudgetVnd;
            settlement.ActualSeedObligationVnd = figures.ActualSeedObligationVnd;
            settlement.SeedSavingsVnd = figures.SeedSavingsVnd;
            settlement.SeedOverageVnd = figures.SeedOverageVnd;
            settlement.BaseStandardCostDeductible = figures.BaseStandardCostDeductible;
            var recoveryReq = figures.AppliesSeedSavings4B ? Math.Max(0L, figures.Disbursed - deductible) : 0L;
            var existingPaid = existing is null ? 0L : (long)(await db.ProviderTransactions.AsNoTracking()
                .Where(t => t.ReconciliationPurpose == "SeedSavingsRecovery" && t.ReconciliationSettlementId == existing.SettlementRecordId && t.Direction == "In")
                .SumAsync(t => (decimal?)t.Amount, ct) ?? 0);
            var existingOffset = existing is null ? 0L : Math.Min(recoveryReq, (long)existing.SeedRecoveryOffsetVnd);
            var recoveryOutstanding = Math.Max(0L, recoveryReq - existingOffset - existingPaid);
            settlement.SeedRecoveryRequiredVnd = recoveryReq;
            settlement.SeedRecoveryOffsetVnd = existingOffset;
            settlement.SeedRecoveryPaidVnd = existingPaid;
            settlement.SeedRecoveryOutstandingVnd = recoveryOutstanding;
            settlement.ReconciliationStatus = !figures.AppliesSeedSavings4B
                ? null
                : figures.SeedPendingData
                    ? "PendingData"
                    : recoveryOutstanding > 0
                        ? "AwaitingRecovery"
                        : recoveryReq > 0 ? "Reconciled" : "NotRequired";
            settlement.Status = "Draft";
            settlement.ProposedAt = null;
            settlement.FeedbackDeadline = null;
            settlement.UpdatedAt = now;
            foreach (var line in result?.Lines ?? [])
                settlement.SettlementLines.Add(new SettlementLine
                {
                    BatchId = batch.BatchId, InvestorId = line.InvestorId, CapitalReturn = line.Capital, ProfitShare = line.ProfitShare,
                    TaxWithheld = 0, NetPayout = line.NetPayout - offsets.GetValueOrDefault(line.InvestorId), CreatedAt = now,
                    DebtOffset = offsets.TryGetValue(line.InvestorId, out var offset) && offset > 0 ? offset : null,
                    DistributionAdjustment = adjust.GetValueOrDefault(line.InvestorId) is not 0 and var bonus ? bonus : null,
                    InKindQtyKg = distributed.FirstOrDefault(d => d.InvestorId == line.InvestorId)?.Kg ?? 0,
                });
            if (existing is null) db.Settlements.Add(settlement);

            var batchBefore = batch.Status;
            if (batch.Status == "AwaitingSettlement")
            {
                batch.Status = "Settling";
                batch.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            if (batchBefore != batch.Status)
                await audit.WriteAsync("batch", batch.BatchId, "start_settlement", new { status = batchBefore }, new { batch.Status, batch.BatchCode }, now, ct);
            await audit.WriteAsync("settlement", settlement.SettlementRecordId, existing is null ? "calculate" : "recalculate", before, new
            {
                Snapshot = Snapshot(settlement), batch.BatchCode, figures.RevenueByType,
                lines = (result?.Lines ?? []).Select(l => new { l.InvestorId, l.Capital, l.ProfitShare, NetPayout = l.NetPayout - offsets.GetValueOrDefault(l.InvestorId), debtOffset = offsets.GetValueOrDefault(l.InvestorId), distributionOffset = adjust.GetValueOrDefault(l.InvestorId) }),
            }, now, ct);
            return (await DescribeAsync(settlement.SettlementRecordId, Viewer.Admin, ct), existing is null);
        }, ct);

    /// <summary>Quyết định 2A: chưa xử lý xong mốc giữa vụ thì khoản đó chưa được chảy vào tiền quyết toán.</summary>
    internal static async Task RequireMidCycleSettledAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        if ((await MidCycleObligation.CheckAsync(db, batch, ct)).Reason is { } reason)
            throw new BusinessRuleException("settlement.midcycle_unresolved", reason);
    }

    internal sealed record Figures(long Revenue, IReadOnlyDictionary<string, long> RevenueByType, long SalesRevenue, long Refunds, decimal FeeRatePct,
        long StandardDeductible, long ActualCost, long ActualCostExceptSeed, long PurchaseCost, long Disbursed, long Deductible, int Received, int Dead,
        decimal SurvivalPct, decimal RemunerationPct, long OverdueCost = 0, int OverdueDays = 0,
        bool AppliesSeedSavings4B = false, bool SeedPendingData = false,
        long? SeedBudgetVnd = null, long? ActualSeedObligationVnd = null, long SeedSavingsVnd = 0, long SeedOverageVnd = 0,
        long? BaseStandardCostDeductible = null);

    // Giữ dòng thu gốc để kiểm toán. Mỗi lệnh hoàn tiền cho hàng đã ghi doanh thu (bán lại trả trước, khiếu nại sau khi đơn mất cọc)
    // thành công chỉ góp một dòng âm, cộng vào đúng loại doanh thu của đơn.
    internal static async Task<Dictionary<string, long>> RevenueByTypeAsync(AppDbContext db, long batchId, CancellationToken ct)
    {
        var sales = db.RevenueLines.Where(r => r.BatchId == batchId).Select(r => new { r.SourceType, r.Amount });
        var refunds = db.PaymentInstructions.Where(i => i.BatchAccount.BatchId == batchId && i.RefundsResaleGoods
                && i.InstructionType == "Refund" && i.Status == "Succeeded")
            .Select(i => new
            {
                SourceType = i.Order != null && i.Order.OrderType == "PreOrder" ? "PreOrderDelivered" : "InvoicedSale",
                Amount = -i.Amount,
            });
        var byType = await sales.Concat(refunds).GroupBy(r => r.SourceType).Select(g => new { g.Key, Amount = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(r => r.Key, r => (long)r.Amount, ct);
        var debts = await CollectedDebtsAsync(db, batchId, ct);
        if (debts.Count > 0) byType[DeliveredRevenue] = byType.GetValueOrDefault(DeliveredRevenue) + debts.Sum(d => d.Amount);
        return byType;
    }

    private const string DeliveredRevenue = "PreOrderDelivered";

    /// <summary>
    /// Khoản nợ người mua trả sau khi đơn đã mất cọc. Dòng doanh thu ghi lúc mất cọc chưa có phần này và sổ doanh thu không sửa dòng cũ,
    /// nên cộng thêm khi đọc. Phụ phí giao xa nằm trong khoản nợ không phải doanh thu Lô, trả cho đơn vị thực hiện lúc quyết toán.
    /// </summary>
    private static async Task<List<SettlementRevenueSource>> CollectedDebtsAsync(AppDbContext db, long batchId, CancellationToken ct)
    {
        var paid = await (from a in db.DeliveryAcceptances
            join o in db.SalesOrders on a.OrderId equals o.OrderId
            where o.BatchId == batchId && o.Status == "Forfeited" && a.Status == "Confirmed" && a.BalancePaidAt > o.ForfeitedAt
                && a.BalanceDue > (a.DeliveryFee ?? 0)
            select new SettlementRevenueSource(DeliveredRevenue, o.OrderNo, (long)(a.BalanceDue!.Value - (a.DeliveryFee ?? 0)), a.BalancePaidAt!.Value, true, false))
            .ToListAsync(ct);
        // Nợ đã trừ vào tiền chia lúc duyệt: tiền hàng được bù trước, phần phí giao xa đã bù không phải doanh thu.
        var offset = await (from a in db.DeliveryAcceptances
            join o in db.SalesOrders on a.OrderId equals o.OrderId
            where o.BatchId == batchId && a.SettlementOffset > 0
            select new { o.OrderNo, Offset = a.SettlementOffset!.Value, Balance = a.BalanceDue ?? 0, Fee = a.DeliveryFee ?? 0, Uncollected = a.UncollectedDeliveryFee ?? 0, a.UpdatedAt })
            .ToListAsync(ct);
        paid.AddRange(offset.Select(a => new SettlementRevenueSource(DeliveredRevenue, a.OrderNo,
            (long)(a.Offset - (Math.Min(a.Offset + a.Balance, a.Fee) - a.Uncollected)), a.UpdatedAt, false, true)));
        return paid;
    }

    /// <summary>Tiền cua một nhà đầu tư của Lô còn nợ ở chính Lô đó.</summary>
    internal sealed record InvestorDebt(DeliveryAcceptance Acceptance, long InvestorId, string OrderNo)
    {
        public long Amount => (long)(Acceptance.BalanceDue ?? 0);
        public long Fee => (long)(Acceptance.UncollectedDeliveryFee ?? 0);
    }

    /// <param name="Goods">Phần tiền hàng của số được trừ; là doanh thu Lô. Phần còn lại là phụ phí giao xa.</param>
    internal sealed record DebtOffset(InvestorDebt Debt, long Amount, long Goods);

    internal static async Task<List<InvestorDebt>> InvestorDebtsAsync(AppDbContext db, long batchId, CancellationToken ct)
        => (await (from a in SalesLedger.UnpaidDebts(db)
                   join o in db.SalesOrders on a.OrderId equals o.OrderId
                   where o.BatchId == batchId && db.CapitalShares.Any(c => c.BatchId == batchId && c.InvestorId == o.CustomerId)
                   orderby a.CustomerConfirmedAt, a.DeliveryRecordId
                   select new { a, o.CustomerId, o.OrderNo }).ToListAsync(ct))
            .Select(x => new InvestorDebt(x.a, x.CustomerId, x.OrderNo)).ToList();

    /// <summary>Rải số trừ của từng người vào các khoản nợ của họ, khoản cũ trước; trong một khoản bù tiền hàng trước, phụ phí giao xa sau.</summary>
    internal static List<DebtOffset> OffsetSources(IEnumerable<InvestorDebt> debts, IReadOnlyDictionary<long, long> offsets)
    {
        var left = offsets.ToDictionary(o => o.Key, o => o.Value);
        var result = new List<DebtOffset>();
        foreach (var d in debts)
        {
            var amount = Math.Min(left.GetValueOrDefault(d.InvestorId), d.Amount);
            if (amount <= 0) continue;
            left[d.InvestorId] -= amount;
            result.Add(new DebtOffset(d, amount, Math.Min(amount, d.Amount - d.Fee)));
        }
        return result;
    }

    /// <summary>
    /// Trừ nợ vào tiền chia, không quá phần người đó được chia. Khoản trừ cũng là tiền hàng thu được nên doanh thu và phần chia tăng theo:
    /// lặp từ 0 lên, số trừ chỉ tăng và luôn không vượt phần chia của vòng trước, tới khi không đổi nữa.
    /// </summary>
    internal static Dictionary<long, long> OffsetDebts(long baseRevenue, IReadOnlyList<InvestorDebt> debts, Func<long, SettlementResult> split)
    {
        var owed = debts.GroupBy(d => d.InvestorId).ToDictionary(g => g.Key, g => g.Sum(d => d.Amount));
        var offsets = owed.Keys.ToDictionary(k => k, _ => 0L);
        if (owed.Count == 0) return offsets;
        for (var i = 0; i < 5000; i++)
        {
            var lines = split(baseRevenue + OffsetSources(debts, offsets).Sum(o => o.Goods)).Lines;
            var next = lines.Where(l => owed.ContainsKey(l.InvestorId)).ToDictionary(l => l.InvestorId, l => Math.Min(owed[l.InvestorId], l.NetPayout));
            if (next.All(n => n.Value == offsets[n.Key])) return offsets;
            // Làm tròn tới đồng có thể làm số trừ lên xuống 1 đồng mãi: quá nhiều vòng thì chỉ hạ, để không ai bị trừ quá phần chia.
            offsets = i < 4000 ? next : next.ToDictionary(n => n.Key, n => Math.Min(n.Value, offsets[n.Key]));
        }
        return offsets;
    }

    /// <summary>Người mua trả nợ sau lần tính thì doanh thu đã đổi: phải tính lại, nếu không số dư sẽ lệch tổng cần chi lúc duyệt.</summary>
    internal static async Task RequireCurrentRevenueAsync(AppDbContext db, SettlementEntity s, CancellationToken ct)
    {
        var debts = s.SettlementMode == "P" ? await InvestorDebtsAsync(db, s.BatchId, ct) : [];
        var lines = await db.SettlementLines.AsNoTracking().Where(l => l.SettlementId == s.SettlementRecordId)
            .Select(l => new { l.InvestorId, l.NetPayout, Offset = l.DebtOffset ?? 0 }).ToListAsync(ct);
        var sources = OffsetSources(debts, lines.ToDictionary(l => l.InvestorId, l => (long)l.Offset));
        // Nợ đã trả (hoặc đổi số) sau lần tính, hoặc bảng nháp tính trước khi có nợ mà người nợ vẫn còn tiền để trừ.
        if (sources.Sum(o => o.Amount) != (long)lines.Sum(l => l.Offset)
            || lines.Any(l => l.NetPayout > 10 && debts.Where(d => d.InvestorId == l.InvestorId).Sum(d => d.Amount) > l.Offset))
            throw new BusinessRuleException("settlement.revenue_changed",
                "Tiền cua nhà đầu tư còn nợ đã đổi sau lần tính này. Mở Thao tác khác, bấm Tính lại rồi làm tiếp.");
        var revenue = (await RevenueByTypeAsync(db, s.BatchId, ct)).Values.Sum() + sources.Sum(o => o.Goods);
        if (revenue != (long)s.ActualRevenue)
            throw new BusinessRuleException("settlement.revenue_changed",
                $"Doanh thu của Lô đã đổi thành {revenue.ToString("N0", Vi)} đ sau lần tính này. Mở Thao tác khác, bấm Tính lại rồi làm tiếp.");
    }

    /// <summary>Số liệu đã chốt: huỷ mã trả nợ đang chờ của Lô. Tiền tới sau đó được hoàn lại cho người chuyển.</summary>
    internal static Task CancelDebtCodesAsync(AppDbContext db, long batchId, DateTimeOffset now, CancellationToken ct)
        => db.PaymentRequests.Where(r => r.BatchAccount.BatchId == batchId && r.Purpose == PaymentPurposes.PreOrderBalance && r.Status == "Pending")
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "Cancelled").SetProperty(r => r.UpdatedAt, now), ct);

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static SettlementResult SplitP(Figures figures, IReadOnlyList<(long InvestorId, long Capital)> capital, long total)
        => SettlementCalculator.Calculate(new SettlementInput(total, figures.Deductible, figures.RemunerationPct, 0m, capital.ToList(), Money(total * figures.FeeRatePct / 100m)));

    /// <summary>
    /// Tiền chia ước tính của từng nhà đầu tư Lô P theo doanh thu đã ghi tới giờ, trước khi bù chia cua và trừ nợ tiền cua.
    /// Dùng lúc chia cua để biết người nhận vượt phần có đủ tiền chia để bù hay phải trả thêm.
    /// </summary>
    public async Task<Dictionary<long, long>> EstimatedPayoutsAsync(Batch batch, CancellationToken ct)
    {
        var capital = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batch.BatchId).OrderBy(s => s.InvestorId)
            .Select(s => new { s.InvestorId, s.ConfirmedAmount }).ToListAsync(ct);
        if (capital.Count == 0) return [];
        var figures = await FiguresAsync(batch, ct);
        return SplitP(figures, capital.Select(s => (s.InvestorId, (long)s.ConfirmedAmount)).ToList(), figures.Revenue).Lines
            .ToDictionary(l => l.InvestorId, l => (long)l.NetPayout);
    }

    /// <summary>Các số đầu vào của quyết toán, đều dẫn xuất từ dữ liệu đã ghi (BR-232: không nhập tay).</summary>
    internal async Task<Figures> FiguresAsync(Batch batch, CancellationToken ct)
    {
        var byType = await RevenueByTypeAsync(db, batch.BatchId, ct);
        var revenue = byType.Values.Sum();
        var account = await db.BatchAccounts.AsNoTracking().Where(a => a.BatchId == batch.BatchId).Select(a => (long?)a.BatchRecordId).SingleOrDefaultAsync(ct);
        var refunds = account is { } accountId
            ? (long)(await db.PaymentInstructions.Where(i => i.BatchAccountId == accountId && i.InstructionType == "Refund" && i.OrderId != null && i.Status != "Failed")
                .SumAsync(i => (decimal?)i.Amount, ct) ?? 0)
            : 0;
        var applies4B = batch is { BatchMode: "P", HasHolding: true, SettlementBasis: "StandardCost", LiquidationStartedAt: null, StockDepletedAt: null }
            && batch.IsSingleSupplierV2();
        var disbursed = account is { } a2
            ? (long)(await db.PaymentInstructions.Where(i => i.BatchAccountId == a2
                && i.InstructionType == "Disbursement"
                && (applies4B ? i.Status == "Succeeded" : (i.Status != "Failed" && i.Status != "Cancelled")))
                .SumAsync(i => (decimal?)i.Amount, ct) ?? 0)
            : 0;
        var funded = batch.FundedQuantity ?? batch.SeedQuantity;
        // BR-187: Chi phí chuẩn trừ = Chi phí chuẩn mỗi con × số con được cấp vốn (không giảm theo cua chết; trừ lỗi người nuôi, BR-126).
        var standard = (long)((batch.StandardCostPerCrab ?? 0) * funded);
        var costRows = await db.CostActuals.AsNoTracking().Where(c => c.BatchId == batch.BatchId)
            .Join(db.StandardCostItems, c => c.CostItemId, i => i.CostRecordId, (c, i) => new { c.Amount, i.Category, Documented = c.DocumentEvidenceId != null || c.DocumentRef != null })
            .ToListAsync(ct);
        var actual = (long)costRows.Where(c => c.Documented).Sum(c => c.Amount);
        var actualExceptSeed = (long)costRows.Where(c => c.Documented && c.Category != "Seed").Sum(c => c.Amount);
        var (overdueDays, overdueCost) = await OverdueCostAsync(batch, ct);
        var purchases = await PurchaseSourcesAsync(batch.BatchId, ct);
        var purchase = purchases.Sum(p => p.Amount);
        // Lưu nuôi quá hạn mà không có gia hạn được duyệt: chi phí vận hành phát sinh trong những ngày quá hạn do người nuôi chịu.
        // Theo chi phí chuẩn thì phần trừ đã cố định nên khoản này tự nằm ở người nuôi; chỉ cần loại khi trừ theo chi phí thực tế (P) hoặc thương vụ (T).
        var excludesOverdue = batch.BatchMode == "T" || (batch.BatchMode == "P" && batch.SettlementBasis == "ActualCost");
        if (!excludesOverdue) overdueCost = 0;
        var deductible = batch.SettlementBasis == "ActualCost" ? actual - overdueCost : standard;

        long? seedBudget = null, actualSeedObligation = null, baseStandardDeductible = null;
        long seedSavings = 0, seedOverage = 0;
        bool seedPendingData = false;
        if (applies4B)
        {
            baseStandardDeductible = standard;
            var (budgetVnd, isIntakeComplete) = await SupplierPayableService.ComputeBatchSeedBudgetAsync(db, batch, ct);
            var payableSummary = await SupplierPayableService.EvaluateBatchPayablesAsync(db, batch.BatchId, Now(), ct);
            seedBudget = budgetVnd;
            actualSeedObligation = payableSummary.TotalNetPayableVnd;
            seedPendingData = !isIntakeComplete || payableSummary.HasPendingSeedData;
            if (!seedPendingData)
            {
                seedSavings = Math.Max(0L, budgetVnd - payableSummary.TotalNetPayableVnd);
                seedOverage = Math.Max(0L, payableSummary.TotalNetPayableVnd - budgetVnd);
                deductible = Math.Max(0L, standard - seedSavings);
            }
        }

        // Quỹ dự phòng sự cố (V091): 100% phần chưa được Admin duyệt chi hoàn trả về Nhà đầu tư / Revenue Pool (ngoại lệ BR-190).
        if (batch.BatchMode == "P" && batch.SettlementBasis == "StandardCost" && batch.LiquidationStartedAt is null)
        {
            var contingencyTranche = await db.DisbursementTranches.AsNoTracking()
                .Where(t => t.BatchId == batch.BatchId && t.MilestoneKind == "Contingency")
                .Select(t => new { t.PaymentRecordId, t.PlannedAmount })
                .FirstOrDefaultAsync(ct);
            if (contingencyTranche is not null && contingencyTranche.PlannedAmount > 0)
            {
                var contingencyUsed = (long)(await db.PaymentInstructions.AsNoTracking()
                    .Where(i => i.TrancheId == contingencyTranche.PaymentRecordId && i.InstructionType == "Disbursement" && i.Status == "Succeeded")
                    .SumAsync(i => (decimal?)i.Amount, ct) ?? 0);
                var unusedContingency = Math.Max(0L, (long)contingencyTranche.PlannedAmount - contingencyUsed);
                deductible = Math.Max(0L, deductible - unusedContingency);
            }
        }

        // Lô chết hết cua ngừng nuôi giữa chừng cũng tính như thanh lý sớm: vốn chưa giải ngân không phải chi phí đã dùng.
        if (batch.LiquidationStartedAt is not null || batch.StockDepletedAt is not null)
        {
            // BR-210 (cách tính còn mở, mục 8): khi thanh lý sớm, người nuôi chỉ được tính phần đã giải ngân và phần chi phí đã phát sinh
            // có chứng từ, không vượt Chi phí chuẩn; phần vốn chưa giải ngân trở về cho nhà đầu tư qua Pool.
            deductible = Math.Min(standard, Math.Max(disbursed, actual));
        }

        // BR-191: tỷ lệ sống = 1 − số con chết ÷ số con nhận đạt kiểm đầu vào trong số con được cấp vốn; con thả bù chết vẫn tính chết.
        var received = Math.Min(funded, await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId && c.ReplacesCrabUnitId == null && c.InventoryStatus != "PendingVerification" && c.InventoryStatus != "Returned", ct));
        var dead = await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId &&
            (db.InventoryEvents.Any(e => e.CrabUnitId == c.CrabUnitId && e.EventType == "Died") ||
             db.GradeDecisions.Any(d => d.CrabUnitId == c.CrabUnitId && d.IsCurrent && d.Status == "Rejected" && d.LiveStatus == "Dead")), ct);
        var survival = received == 0 ? 0 : Math.Clamp(decimal.Round((1 - (decimal)dead / received) * 100, 2, MidpointRounding.ToZero), 0, 100);
        var tiers = await db.RemunerationTiers.AsNoTracking().Where(t => t.BatchId == batch.BatchId).OrderBy(t => t.SurvivalFromPct).ToListAsync(ct);
        var rate = tiers.Count == 0 ? batch.BaseRemunerationPct ?? batch.OperatorSharePct
            : tiers.FirstOrDefault(t => survival >= t.SurvivalFromPct && (survival < t.SurvivalToPct || (t.SurvivalToPct >= 100 && survival <= 100)))?.RatePct
              ?? tiers.First().RatePct;
        return new Figures(revenue, byType, revenue - byType.GetValueOrDefault("ForfeitedDeposit"), refunds, batch.PlatformFeeRatePct ?? 0, standard, actual,
            actualExceptSeed, purchase, disbursed, deductible, received, dead, survival, rate, overdueCost, overdueDays,
            applies4B, seedPendingData, seedBudget, actualSeedObligation, seedSavings, seedOverage, baseStandardDeductible);
    }

    private static readonly string[] RunningCostCategories = ["Feed", "Utilities", "Labour"];

    /// <summary>
    /// Số ngày lưu nuôi quá hạn (sau ngày đến hạn, đã gồm gia hạn được duyệt, tới ngày bắt đầu thu hoạch) và chi phí vận hành
    /// có chứng từ phát sinh trong những ngày đó.
    /// </summary>
    internal async Task<(int Days, long Cost)> OverdueCostAsync(Batch batch, CancellationToken ct)
    {
        var holding = await db.HoldingOperations.AsNoTracking().Where(h => h.BatchId == batch.BatchId)
            .OrderByDescending(h => h.StockedAt).Select(h => new { h.ExpectedEndDate, h.ActualEndAt }).FirstOrDefaultAsync(ct);
        if (holding is null) return (0, 0);
        var endAt = batch.HarvestStartedAt ?? holding.ActualEndAt ?? Now();
        var lastDay = HoldingRules.VnDay(endAt);
        var due = holding.ExpectedEndDate;
        var days = Math.Max(0, lastDay.DayNumber - due.DayNumber);
        if (days == 0) return (0, 0);
        var cost = await db.CostActuals.AsNoTracking()
            .Where(c => c.BatchId == batch.BatchId && c.IncurredOn > due && c.IncurredOn <= lastDay && (c.DocumentEvidenceId != null || c.DocumentRef != null))
            .Join(db.StandardCostItems, c => c.CostItemId, i => i.CostRecordId, (c, i) => new { c.Amount, i.Category })
            .Where(r => RunningCostCategories.Contains(r.Category))
            .SumAsync(r => (decimal?)r.Amount, ct) ?? 0;
        return (days, (long)cost);
    }

    // ---------- Xem ----------

    public async Task<AdminSettlementPage> ListForAdminAsync(AdminSettlementQuery filter, PageQuery paging, CancellationToken ct)
    {
        string[] statuses = filter.Group switch
        {
            "Settling" => ["AwaitingSettlement", "Settling"],
            "Selling" => ["Selling", "Liquidating"],
            "Closed" => ["Closed"],
            _ => ["Selling", "ClosingNoStock", "Liquidating", "AwaitingSettlement", "Settling", "Closed"],
        };
        var query = db.Batches.AsNoTracking().Where(b => statuses.Contains(b.Status));
        if (filter.Term() is { } term)
            query = query.Where(b => b.BatchCode.Contains(term) || EF.Functions.Collate(b.Title, PagingExtensions.NoAccent).Contains(term)
                || EF.Functions.Collate(b.Operator.LegalName, PagingExtensions.NoAccent).Contains(term));
        var page = await query
            .OrderBy(b => b.Status == "Settling" ? 0 : b.Status == "AwaitingSettlement" ? 1 : 2).ThenBy(b => b.BatchCode)
            .Select(b => new AdminSettlementSummary(
                b.BatchCode, b.Title, b.Operator.LegalName, b.Status,
                b.Settlement == null ? null : b.Settlement.SettlementRecordId,
                b.Settlement == null ? null : b.Settlement.Status,
                b.Settlement == null ? null : b.Settlement.RevisionNo,
                b.Settlement == null ? null : (long)b.Settlement.ActualRevenue,
                b.Settlement == null ? null : (long)b.Settlement.RevenuePool,
                b.Settlement == null ? null : b.Settlement.FeedbackDeadline,
                b.Settlement == null ? 0 : b.Settlement.SettlementFeedbacks.Count(f => f.Status == "Open"),
                b.Settlement == null ? null : b.Settlement.UpdatedAt))
            .ToPagedAsync(paging, ct);
        return new AdminSettlementPage(page.Items, page.Page, page.PageSize, page.Total,
            await db.Batches.CountAsync(b => b.Status == "AwaitingSettlement" || b.Status == "Settling", ct));
    }

    public Task<SettlementResponse> GetForAdminAsync(long settlementId, CancellationToken ct) => DescribeAsync(settlementId, Viewer.Admin, ct);

    private Task<List<SettlementPurchaseSource>> PurchaseSourcesAsync(long batchId, CancellationToken ct)
        => db.ProcurementOrders.AsNoTracking().Where(p => p.BatchId == batchId && p.Status != "Cancelled")
            .OrderBy(p => p.PoNo).Select(p => new SettlementPurchaseSource(p.PoNo,
                db.GoodsReceipts.Where(r => r.Status == "Completed" && db.SupplyLots.Any(l => l.SupplyRecordId == r.SupplyLotId && l.ProcurementOrderId == p.SupplyRecordId))
                    .Sum(r => (long?)r.AcceptedWeightG) ?? 0L, p.UnitPrice)).ToListAsync(ct);

    public async Task<SettlementSourcesResponse> GetSourcesAsync(long settlementId, CancellationToken ct)
    {
        var batch = await db.Settlements.AsNoTracking().Where(s => s.SettlementRecordId == settlementId)
            .Select(s => new { s.BatchId, s.SettlementMode, s.Batch.SeedQuantity, s.Batch.FundedQuantity, s.Batch.StandardCostPerCrab })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("settlement.not_found", "Không tìm thấy bảng quyết toán.");
        var sales = await (from r in db.RevenueLines
            join o in db.SalesOrders on r.OrderId equals o.OrderId
            where r.BatchId == batch.BatchId
            select new SettlementRevenueSource(r.SourceType, o.OrderNo, (long)r.Amount, r.RecognizedAt)).ToListAsync(ct);
        var refunds = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.BatchAccount.BatchId == batch.BatchId && i.InstructionType == "Refund" && i.RefundsResaleGoods && i.Status == "Succeeded")
            .Select(i => new SettlementRevenueSource(i.Order != null && i.Order.OrderType == "PreOrder" ? "PreOrderDelivered" : "InvoicedSale",
                i.Order != null ? i.Order.OrderNo : "Lệnh hoàn " + i.PaymentRecordId,
                -(long)i.Amount, i.CompletedAt ?? i.UpdatedAt)).ToListAsync(ct);
        var costs = await db.StandardCostItems.AsNoTracking()
            .Where(i => i.CostVersion.BatchId == batch.BatchId && i.CostVersion.Status == "Locked" && (i.CostBearer == null || i.CostBearer == "Batch"))
            .OrderBy(i => i.CostRecordId).Select(i => new { i.Description, i.Category, i.UnitPrice, i.Quantity }).ToListAsync(ct);
        var documents = await (from c in db.CostActuals join i in db.StandardCostItems on c.CostItemId equals i.CostRecordId
            where c.BatchId == batch.BatchId && (c.DocumentEvidenceId != null || c.DocumentRef != null)
            orderby c.IncurredOn, c.CostRecordId
            select new SettlementCostDocument(i.Description, i.Category, c.DocumentRef ?? ("Chứng từ " + c.DocumentEvidenceId),
                c.IncurredOn, (long)c.Amount)).ToListAsync(ct);
        sales.AddRange((await PendingOffsetsAsync(settlementId, ct))
            .Select(o => new SettlementRevenueSource(DeliveredRevenue, o.Debt.OrderNo, o.Goods, Now(), false, true)));
        return new(batch.SeedQuantity, batch.FundedQuantity ?? batch.SeedQuantity, (long?)batch.StandardCostPerCrab,
            costs.Select(i => new SettlementPlannedCost(i.Description, i.Category, Batches.BatchService.Amount(i.Quantity, i.UnitPrice))).ToList(),
            documents, sales.Concat(refunds).Concat(await CollectedDebtsAsync(db, batch.BatchId, ct)).OrderBy(r => r.RecordedAt).ThenBy(r => r.OrderNo).ToList(),
            batch.SettlementMode == "T" ? await PurchaseSourcesAsync(batch.BatchId, ct) : []);
    }

    /// <summary>Khoản trừ nợ của bảng chưa duyệt. Duyệt rồi thì số trừ đã ghi trên biên bản nghiệm thu, đọc cùng sổ doanh thu.</summary>
    private async Task<List<DebtOffset>> PendingOffsetsAsync(long settlementId, CancellationToken ct)
    {
        var lines = await db.SettlementLines.AsNoTracking().Where(l => l.SettlementId == settlementId && l.DebtOffset > 0
                && !LockedStatuses.Contains(l.Settlement.Status))
            .Select(l => new { l.BatchId, l.InvestorId, l.DebtOffset }).ToListAsync(ct);
        return lines.Count == 0 ? []
            : OffsetSources(await InvestorDebtsAsync(db, lines[0].BatchId, ct), lines.ToDictionary(l => l.InvestorId, l => (long)l.DebtOffset!.Value));
    }

    /// <summary>Số nợ của một chuyến được (hoặc sẽ được) trừ vào tiền chia của người mua; null khi chưa công bố bảng hoặc không trừ.</summary>
    internal static async Task<long?> OffsetOfAsync(AppDbContext db, DeliveryAcceptance a, SalesOrder order, CancellationToken ct)
    {
        if (a.SettlementOffset is { } done) return (long)done;
        if (order.Status != "Forfeited" || a is not { Status: "Confirmed", BalanceDue: > 0, BalancePaidAt: null }) return null;
        var line = await db.SettlementLines.AsNoTracking().Where(l => l.BatchId == order.BatchId && l.InvestorId == order.CustomerId && l.DebtOffset > 0
            && (l.Settlement.Status == "Proposed" || l.Settlement.Status == "Disputed")).Select(l => l.DebtOffset).SingleOrDefaultAsync(ct);
        if (line is not { } total) return null;
        var mine = OffsetSources(await InvestorDebtsAsync(db, order.BatchId, ct), new Dictionary<long, long> { [order.CustomerId] = (long)total });
        return mine.SingleOrDefault(o => o.Debt.Acceptance.DeliveryRecordId == a.DeliveryRecordId)?.Amount;
    }

    /// <summary>Duyệt bảng: ghi số nợ đã trừ vào từng biên bản. Trừ hết thì chuyến coi như đã trả xong.</summary>
    internal static async Task ApplyDebtOffsetsAsync(AppDbContext db, IAuditLog audit, SettlementEntity s, DateTimeOffset now, CancellationToken ct)
    {
        var offsets = s.SettlementLines.Where(l => l.DebtOffset > 0).ToDictionary(l => l.InvestorId, l => (long)l.DebtOffset!.Value);
        if (offsets.Count == 0) return;
        var sources = OffsetSources(await InvestorDebtsAsync(db, s.BatchId, ct), offsets);
        if (sources.Sum(o => o.Amount) != offsets.Values.Sum())
            throw new BusinessRuleException("settlement.revenue_changed", "Tiền cua nhà đầu tư còn nợ đã đổi sau khi công bố bảng. Mở Thao tác khác, bấm Tính lại rồi công bố lại.");
        foreach (var o in sources)
        {
            var a = o.Debt.Acceptance;
            a.UncollectedDeliveryFee = o.Debt.Fee - (o.Amount - o.Goods) is > 0 and var fee ? fee : null;
            a.SettlementOffset = o.Amount;
            a.BalanceDue -= o.Amount;
            a.UpdatedAt = now;
            if (a.BalanceDue == 0)
            {
                a.BalancePaidAt = now;
                var tranche = await db.DeliveryTranches.SingleAsync(t => t.DeliveryRecordId == a.TrancheId, ct);
                tranche.Status = "Completed";
                tranche.UpdatedAt = now;
            }
        }
        await db.SaveChangesAsync(ct);
        foreach (var o in sources)
            await audit.WriteAsync("delivery_acceptance", o.Debt.Acceptance.DeliveryRecordId, "debt_settle_offset", null,
                new { settlementId = s.SettlementRecordId, o.Debt.InvestorId, offset = o.Amount, remaining = (long)o.Debt.Acceptance.BalanceDue!.Value }, now, ct);
    }

    /// <summary>Ai đang xem bảng: admin và người nuôi thấy mọi dòng; nhà đầu tư chỉ thấy tổng và dòng của mình (BR-204).</summary>
    internal enum Viewer { Admin, Operator, Investor }

    internal async Task<SettlementResponse> DescribeAsync(long settlementId, Viewer viewer, CancellationToken ct)
    {
        var s = await db.Settlements.AsNoTracking()
            .Include(x => x.Batch).ThenInclude(b => b.Operator)
            .Include(x => x.SettlementLines).ThenInclude(l => l.Investor).ThenInclude(i => i.User)
            .Include(x => x.SettlementFeedbacks).ThenInclude(f => f.User)
            .AsSplitQuery()
            .SingleOrDefaultAsync(x => x.SettlementRecordId == settlementId, ct)
            ?? throw new NotFoundException("settlement.not_found", "Không tìm thấy bảng quyết toán.");
        var byType = await RevenueByTypeAsync(db, s.BatchId, ct);
        var pendingOffsets = await PendingOffsetsAsync(settlementId, ct);
        if (pendingOffsets.Count > 0) byType[DeliveredRevenue] = byType.GetValueOrDefault(DeliveredRevenue) + pendingOffsets.Sum(o => o.Goods);
        var uncollectedFees = await db.DeliveryAcceptances.Where(a => a.UncollectedDeliveryFee != null && db.SalesOrders.Any(o => o.OrderId == a.OrderId && o.BatchId == s.BatchId))
            .SumAsync(a => a.UncollectedDeliveryFee, ct) ?? 0;
        uncollectedFees -= pendingOffsets.Sum(o => o.Amount - o.Goods);
        var lineIds = s.SettlementLines.Select(l => l.SettlementRecordId).ToList();
        var payouts = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.SettlementLineId != null && lineIds.Contains(i.SettlementLineId.Value))
            .Select(i => new { i.SettlementLineId, InstructionId = i.PaymentRecordId, i.Status })
            .ToListAsync(ct);
        var anchors = await db.AuditLogs.AsNoTracking()
            .Where(a => (a.EntityType == "batch" && a.EntityId == s.BatchId && (a.ActionType == "close_capital" || a.ActionType == "close"))
                        || (a.EntityType == "settlement" && a.EntityId == s.SettlementRecordId && a.ActionType == "approve"))
            .OrderBy(a => a.AuditId)
            .Select(a => new { a.ActionType, a.EntityType, a.OccurredAt, a.AuditId, a.RowHash })
            .ToListAsync(ct);
        var userId = me.IsAuthenticated ? me.UserId : 0;
        var pool = (long)s.RevenuePool;
        var distributable = s.SettlementMode != "P" ? 0 : pool > 0 ? pool - (long)s.OperatorRemuneration : pool;
        var sumProfit = s.SettlementLines.Sum(l => (long)l.ProfitShare);

        var lines = s.SettlementLines
            .Where(l => viewer != Viewer.Investor || l.InvestorId == userId)
            .OrderBy(l => l.InvestorId)
            .Select(l => new SettlementLineResponse(
                l.SettlementRecordId, l.InvestorId, InvestorName(l.Investor), (long)l.CapitalReturn, (long)l.ProfitShare, 0,
                (long)l.NetPayout, l.InvestorId == userId,
                payouts.Where(p => p.SettlementLineId == l.SettlementRecordId).MaxBy(p => p.InstructionId)?.Status, (long)(l.DebtOffset ?? 0),
                (long)(l.DistributionAdjustment ?? 0), l.InKindQtyKg))
            .ToList();
        var feedback = s.SettlementFeedbacks
            .Where(f => viewer != Viewer.Investor || f.UserId == userId)
            .OrderBy(f => f.SettlementRecordId)
            .Select(f => new SettlementFeedbackResponse(f.SettlementRecordId, f.User.FullName, f.Content, f.Status, f.Response, f.CreatedAt, f.RespondedAt, f.UserId == userId))
            .ToList();
        var breakdown = new SettlementBreakdown(s.SettlementMode, s.SettlementBasis, byType.GetValueOrDefault("PreOrderDelivered"),
            byType.GetValueOrDefault("InvoicedSale"), byType.GetValueOrDefault("ForfeitedDeposit"), byType.GetValueOrDefault("FinalOrder"),
            s.PlatformFeeRatePct, (long)s.PlatformFee, (long)s.StandardCostDeductible, (long)s.ActualCostTotal, (long)s.ExcludedFaultCost,
            (long)s.DisbursedTotal, (long)s.UndisbursedCost, (long)s.CustomerRefunds, s.ReceivedCount, s.DeadCount, s.SurvivalRatePct,
            s.CommissionPct, (long)s.CommissionAmount, (long)s.SupplierPayout, s.IsLiquidation,
            (long)((await db.Invoices.AsNoTracking().Where(i => i.BatchId == s.BatchId && i.Status == "Active" && i.DeliveryFee != null)
                .SumAsync(i => (decimal?)i.DeliveryFee, ct) ?? 0) - uncollectedFees),
            (long?)s.SeedBudgetVnd, (long?)s.ActualSeedObligationVnd, (long)s.SeedSavingsVnd, (long)s.SeedOverageVnd,
            (long?)s.BaseStandardCostDeductible, (long)s.SeedRecoveryRequiredVnd, (long)s.SeedRecoveryOffsetVnd,
            (long)s.SeedRecoveryPaidVnd, (long)s.SeedRecoveryOutstandingVnd, s.ReconciliationStatus,
            // Thất thoát tách khỏi số chết; chưa vào công thức tỷ lệ sống nên phải hiện để đối soát.
            await db.CrabUnits.CountAsync(c => c.BatchId == s.BatchId && c.InventoryStatus == "Lost", ct),
            await db.HarvestIncidents.CountAsync(i => i.BatchId == s.BatchId && i.Resolution == "FoundAfterLost", ct));
        return new SettlementResponse(
            s.SettlementRecordId, s.Batch.BatchCode, s.Batch.Title, s.Batch.Operator.LegalName, s.Batch.Status, s.Status, s.RevisionNo,
            byType.GetValueOrDefault("PreOrderDelivered") + byType.GetValueOrDefault("InvoicedSale") + byType.GetValueOrDefault("FinalOrder"),
            byType.GetValueOrDefault("ForfeitedDeposit"), (long)s.CustomerRefunds,
            (long)s.ActualRevenue, (long)s.LockedStandardCost, pool, s.OperatorSharePct, (long)s.OperatorRemuneration, distributable,
            0, 0, (long)s.UncoveredLoss, distributable - sumProfit - (long)s.UncoveredLoss,
            s.SettlementLines.Sum(l => (long)l.CapitalReturn), s.SettlementLines.Sum(l => (long)l.NetPayout), s.SettlementLines.Count,
            s.ProposedAt, s.FeedbackDeadline, s.ApprovedAt, s.CreatedAt, s.UpdatedAt, lines, feedback,
            "Bảng quyết toán không khấu trừ thuế; mỗi bên tự kê khai thuế theo quy định (Business Rule v1.5).",
            anchors.Select(a => new AuditAnchorResponse(
                a.ActionType switch { "close_capital" => "Chốt vốn", "approve" => "Duyệt quyết toán", _ => "Đóng lô" },
                a.OccurredAt, a.AuditId, a.RowHash)).ToList(),
            breakdown);
    }

    internal static string InvestorName(Investor investor) => investor.User.FullName;

    internal static long Money(decimal value) => (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);

    private static object Snapshot(SettlementEntity s) => new
    {
        s.Status, s.RevisionNo, s.SettlementMode, s.SettlementBasis, actualRevenue = (long)s.ActualRevenue, platformFee = (long)s.PlatformFee,
        deductibleCost = (long)s.LockedStandardCost, revenuePool = (long)s.RevenuePool, s.SurvivalRatePct, s.OperatorSharePct,
        operatorRemuneration = (long)s.OperatorRemuneration, undisbursed = (long)s.UndisbursedCost, commission = (long)s.CommissionAmount,
        supplierPayout = (long)s.SupplierPayout, s.IsLiquidation,
    };

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}
