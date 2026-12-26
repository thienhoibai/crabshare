using System.Data;
using System.Globalization;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.SettlementEngine;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Funding;

/// <summary>
/// Việc nền của gọi vốn (TH-07, TL-17 §6 bước 6–8, BR-06):
/// 1. Khoản giữ chỗ quá <c>expires_at</c> → <c>Expired</c>; mã VietQR góp vốn còn <c>Pending</c> của nó → <c>Expired</c>; khoản đã trả tiền mà
///    hợp đồng chưa đủ chữ ký thì lập lệnh hoàn phần đã trả (BR-073).
/// 2. Lô <c>Funding</c> tới <c>funding_deadline</c> (hoặc đã nhận đủ <c>max_capital</c>, TL-17 bước 7): ép hết hạn mọi giữ chỗ còn lại, rồi
///    - vốn đã xác nhận ≥ <c>min_viable_capital</c> → chụp <c>capital_share</c> từng nhà đầu tư, ghi <c>total_confirmed_capital</c> + <c>capital_closed_at</c>
///      (lô vẫn ở <c>Funding</c> tới khi thả giống, xem <c>Batches/FundingReadiness</c>);
///    - thiếu → lô <c>Cancelled</c>, lập lệnh hoàn 100% từng khoản <c>Confirmed</c> qua <see cref="RefundService"/>, huỷ mã VietQR góp vốn còn chờ.
/// Khoản đã trả tiền mà hết hiệu lực ở bước nào thì nhà đầu tư được báo đúng một lần, sau khi bước đó đã lưu; Lô mở thì Admin có một cảnh báo hoàn tiền.
/// Mỗi bước chạy trong transaction có khoá chuỗi audit. Webhook tiền về cũng khoá chuỗi audit trước, nên job và webhook chạy lần lượt:
/// một khoản giữ chỗ chỉ đi tới đúng một trạng thái cuối (TL-17 §7).
/// </summary>
public sealed class FundingCloseService(AppDbContext db, IAuditLog audit, TimeProvider clock, RefundService refunds,
    CrabShare.Api.Common.Parameters.PlatformParameters parameters, CrabShare.Api.Features.Batches.IBatchLifecycleHooks hooks,
    CrabShare.Api.Features.Parties.PartyDirectory parties, CrabShare.Api.Features.Sourcing.AutoProcurementOrderService autoOrders,
    ILogger<FundingCloseService> log, IWorkflowEmailNotifier? emailNotifier = null, ICurrentUser? me = null, IAlertRaiser? alerts = null)
{
    public const string OutcomeCapitalClosed = "CapitalClosed";
    public const string OutcomeCancelled = "Cancelled";

    /// <summary>Một lượt của job: chốt các lô tới hạn rồi hết hạn giữ chỗ ở các lô còn lại. Mỗi lô một transaction riêng, lô lỗi không chặn lô khác.
    /// Chốt trước để người góp có khoản hết hạn đúng lúc đó được báo Lô đã mở hay đã huỷ.</summary>
    public async Task<FundingCloseResult> RunAsync(CancellationToken ct)
    {
        var expired = 0;
        var batches = new List<BatchCloseOutcome>();
        foreach (var batchId in await DueBatchIdsAsync(ct))
            if (await TryBatchAsync(batchId, () => CloseAndNotifyAsync(batchId, ct), ct) is { } closed)
            {
                batches.Add(closed.Outcome);
                expired += closed.ExpiredHolds;
            }
        expired += await ExpireReservationsAsync(ct);
        return new FundingCloseResult(expired, batches);
    }

    /// <summary>Việc của một Lô trong lượt chạy. Lỗi thì ghi log rồi đi tiếp, lượt sau thử lại; riêng yêu cầu dừng thì dừng cả lượt.</summary>
    private async Task<T?> TryBatchAsync<T>(long batchId, Func<Task<T>> work, CancellationToken ct)
    {
        try
        {
            return await work();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            log.LogError(ex, "Hết hạn giữ chỗ hoặc chốt vốn của Lô #{BatchId} lỗi, sẽ thử lại ở lượt sau", batchId);
            return default;
        }
    }

    /// <summary>Khoản giữ chỗ quá hạn → Expired, mỗi Lô một transaction riêng. Trả về số khoản vừa đổi.</summary>
    public async Task<int> ExpireReservationsAsync(CancellationToken ct)
    {
        var now = Now();
        var batchIds = await LapsedHolds(now).Select(c => c.BatchId).Union(LapsedRequests(now).Select(r => r.BatchAccount.BatchId)).ToListAsync(ct);
        var count = 0;
        foreach (var batchId in batchIds)
            count += await TryBatchAsync(batchId, () => ExpireBatchReservationsAsync(batchId, ct), ct);
        return count;
    }

    private IQueryable<Contribution> LapsedHolds(DateTimeOffset now) => db.Contributions.Where(c => c.Status == "Reserved" && c.ExpiresAt <= now);

    private IQueryable<PaymentRequest> LapsedRequests(DateTimeOffset now) =>
        db.PaymentRequests.Where(r => r.Purpose == PaymentPurposes.Contribution && r.Status == "Pending" && r.ExpiresAt <= now);

    private async Task<int> ExpireBatchReservationsAsync(long batchId, CancellationToken ct)
    {
        var (count, lapsed) = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var now = Now();
            var due = await LapsedHolds(now).Where(c => c.BatchId == batchId).ToListAsync(ct);
            var paid = await ExpireAllAsync(due, _ => "Hết thời gian giữ chỗ", now, ct);

            // Mã góp vốn còn Pending mà đã quá hạn (khoản góp đã hết hạn hoặc huỷ từ trước): đổi hẳn sang Expired
            var stale = await LapsedRequests(now).Where(r => r.BatchAccount.BatchId == batchId).ToListAsync(ct);
            foreach (var request in stale)
            {
                request.Status = "Expired";
                request.UpdatedAt = now;
                await audit.WriteAsync("payment_request", request.PaymentRecordId, "expire", new { status = "Pending" },
                    new { status = "Expired", reason = "Quá hạn thanh toán", request.ReferenceCode }, now, ct);
            }
            return (due.Count, paid);
        }, ct);
        // Khoản đã trả tiền được giữ tới hạn gọi vốn, nên thường hết hạn lúc chốt Lô; ở đây chỉ gặp khi lần chốt vừa rồi lỗi
        await lapsed.TellInvestorsAsync(emailNotifier, log);
        return count;
    }

    /// <summary>Lô đang gọi vốn, chưa chốt, đã tới hạn gọi vốn (BR-077: Lô mở hay không xét lúc hết hạn, vì đặt trước còn nhận tới hạn).</summary>
    public async Task<IReadOnlyList<long>> DueBatchIdsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await db.Batches.AsNoTracking()
            .Where(b => b.Status == "Funding" && b.CapitalClosedAt == null && b.FundingDeadline != null && b.FundingDeadline <= now)
            .OrderBy(b => b.FundingDeadline)
            .Select(b => b.BatchId)
            .ToListAsync(ct);
    }

    /// <param name="ExpiredHolds">Số khoản giữ chỗ hết hạn lúc chốt, kể cả khoản chưa trả tiền.</param>
    /// <param name="Lapsed">Khoản đã trả tiền hết hiệu lực lúc chốt mà nhà đầu tư cần được báo.</param>
    private sealed record CloseBatchNotification(BatchCloseOutcome Outcome, long BatchId, long OperatorId, int FundedQuantity, string? CancelReason,
        int ExpiredHolds, IReadOnlyList<LapsedPayment> Lapsed);

    /// <summary>Chốt vốn hoặc huỷ một lô. Trả null khi lô không còn cần xử lý (lượt khác đã làm, hoặc chưa tới hạn).</summary>
    public async Task<BatchCloseOutcome?> CloseBatchAsync(long batchId, CancellationToken ct) => (await CloseAndNotifyAsync(batchId, ct))?.Outcome;

    private async Task<CloseBatchNotification?> CloseAndNotifyAsync(long batchId, CancellationToken ct)
    {
        var closed = await db.InTransactionAsync<CloseBatchNotification?>(async () =>
        {
            // Giao thức chung: khoá chuỗi audit trước, rồi khoá dòng lô (giống FundingService.ReserveAsync)
            await audit.LockAsync(ct);
            var batch = await db.Batches
                .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {batchId}")
                .Include(b => b.BatchAccount)
                .SingleOrDefaultAsync(ct);
            var now = Now();
            if (batch is not { Status: "Funding", CapitalClosedAt: null, FundingDeadline: { } deadline }) return null;

            var contributions = await db.Contributions.Where(c => c.BatchId == batchId).ToListAsync(ct);
            var confirmed = contributions.Where(c => c.Status == "Confirmed").ToList();
            var confirmedTotal = confirmed.Sum(c => c.Amount);
            if (deadline > now) return null;

            // Còn giữ chỗ lúc chốt thì ép hết hạn trước khi xét (TL-17 §8: không kéo dài cửa sổ đã công bố)
            var holds = contributions.Where(c => c.Status == "Reserved").ToList();
            var lapsed = await ExpireAllAsync(holds, c => c.ExpiresAt < deadline ? "Hết thời gian giữ chỗ" : "Hết hạn gọi vốn", now, ct);
            // Lô huỷ: người còn khoản đã xác nhận (hoặc đã hoàn) ở Lô này đã có tin "huỷ Lô, hoàn 100% vốn góp", không gửi tin thứ hai về cùng số tiền
            var toTellOnCancel = lapsed.Where(l => !contributions.Any(c => c.InvestorId == l.InvestorId && c.Status is "Confirmed" or "Refunded")).ToList();

            // BR-077, BR-080: Lô mở khi vốn đã xác nhận ≥ vốn tối thiểu khả thi và tỷ lệ đặt trước ≥ tỷ lệ tối thiểu.
            var perCrab = (long)(batch.StandardCostPerCrab ?? 0);
            var funded = perCrab > 0 ? (int)Math.Min(batch.SeedQuantity, (long)confirmedTotal / perCrab) : 0;
            var deposited = await hooks.DepositedPreorderCrabsAsync(batch.BatchId, ct);
            var ratio = funded > 0 ? deposited * 100m / funded : 0;
            // Tỷ lệ đặt trước tối thiểu của chính Lô (người nuôi khai ở form Lô, ghi trong hợp đồng); Lô cũ chưa có thì lấy tham số nền tảng.
            var minRatio = batch.MinPreorderRatioPct
                ?? await parameters.GetAsync(CrabShare.Api.Common.Parameters.ParamKeys.MinPreorderRatioPct, batch.FundingOpenAt, ct);
            if (confirmedTotal < batch.MinViableCapital || funded == 0)
            {
                const string reason = "Vốn đã xác nhận thấp hơn vốn tối thiểu khả thi";
                var outcome = await CancelUnderfundedAsync(batch, confirmed, confirmedTotal, reason, now, ct);
                return new CloseBatchNotification(outcome, batch.BatchId, batch.OperatorId, 0, reason, holds.Count, toTellOnCancel);
            }
            if (ratio < minRatio)
            {
                var reason = $"Tỷ lệ đặt trước {ratio:0.##}% thấp hơn mức tối thiểu {minRatio:0.##}%";
                var outcome = await CancelUnderfundedAsync(batch, confirmed, confirmedTotal, reason, now, ct);
                return new CloseBatchNotification(outcome, batch.BatchId, batch.OperatorId, 0, reason, holds.Count, toTellOnCancel);
            }
            var openOutcome = await OpenBatchAsync(batch, confirmed, confirmedTotal, funded, perCrab, deposited, now, ct);
            return new CloseBatchNotification(openOutcome, batch.BatchId, batch.OperatorId, funded, null, holds.Count, lapsed);
        }, ct);

        if (emailNotifier is not null && closed is not null)
        {
            await closed.Lapsed.TellInvestorsAsync(emailNotifier, log);
            await emailNotifier.NotifyBatchFundingClosedAsync(
                closed.BatchId, closed.Outcome.BatchCode, closed.OperatorId,
                closed.Outcome.Outcome == OutcomeCapitalClosed, closed.Outcome.ConfirmedCapital,
                closed.FundedQuantity, closed.CancelReason, ct);
        }
        return closed;
    }

    /// <summary>Chủ hộ nuôi hoặc Quản trị viên mở Lô sớm ngay khi vốn đã xác nhận đạt đủ 100% vốn mục tiêu.</summary>
    public async Task<BatchCloseOutcome> CloseEarlyWhenFullAsync(string batchCode, CancellationToken ct)
    {
        var closed = await db.InTransactionAsync<CloseBatchNotification>(async () =>
        {
            await audit.LockAsync(ct);
            var userId = me?.UserId ?? throw new AppException(StatusCodes.Status401Unauthorized, "auth.required", "Bạn cần đăng nhập.");
            var isAdmin = me.IsInRole(Roles.PlatformAdmin) &&
                          await db.AppUsers.AnyAsync(u => u.UserId == userId && u.Status == "Active" &&
                              u.AppUserRoles.Any(r => r.RoleCode == Roles.PlatformAdmin), ct);
            var batch = await db.Batches
                .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {batchCode}")
                .Include(b => b.BatchAccount)
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");

            var isOwner = await db.OperatorMembers.AnyAsync(m => m.UserId == userId && m.OperatorId == batch.OperatorId &&
                              m.MemberRole == "Owner" && m.User.Status == "Active" &&
                              db.AppUserRoles.Any(r => r.UserId == userId && r.RoleCode == Roles.OperatorMember), ct) &&
                          (me.OperatorId is not { } claimed || claimed == batch.OperatorId);
            if (!isAdmin && !isOwner)
                throw new ForbiddenException("batch.not_owner", "Chỉ chủ hộ nuôi của Lô hoặc Quản trị viên mới được mở Lô sớm.");

            if (batch.Status != "Funding" || batch.CapitalClosedAt is not null)
                throw new BusinessRuleException("batch.invalid_transition", "Chỉ mở Lô sớm khi Lô đang gọi vốn và chưa chốt vốn.");

            var now = Now();
            var contributions = await db.Contributions.Where(c => c.BatchId == batch.BatchId).ToListAsync(ct);
            var confirmed = contributions.Where(c => c.Status == "Confirmed").ToList();
            var confirmedTotal = confirmed.Sum(c => c.Amount);
            if (batch.TargetCapital <= 0 || confirmedTotal < batch.TargetCapital)
                throw new BusinessRuleException("funding.not_full", "Chỉ mở Lô sớm khi vốn đã xác nhận đạt đủ 100% vốn mục tiêu.");

            var holds = contributions.Where(c => c.Status == "Reserved").ToList();
            var lapsed = await ExpireAllAsync(holds, c => c.ExpiresAt <= now ? "Hết thời gian giữ chỗ" : "Mở Lô sớm khi đạt 100% vốn mục tiêu", now, ct);

            var perCrab = (long)(batch.StandardCostPerCrab ?? 0);
            var funded = perCrab > 0 ? (int)Math.Min(batch.SeedQuantity, (long)confirmedTotal / perCrab) : 0;
            if (funded <= 0)
                throw new BusinessRuleException("funding.not_full", "Chưa xác định được số con được cấp vốn.");
            var deposited = await hooks.DepositedPreorderCrabsAsync(batch.BatchId, ct);
            var ratio = funded > 0 ? deposited * 100m / funded : 0;
            var minRatio = batch.MinPreorderRatioPct
                ?? await parameters.GetAsync(CrabShare.Api.Common.Parameters.ParamKeys.MinPreorderRatioPct, batch.FundingOpenAt, ct);
            if (ratio < minRatio)
                throw new BusinessRuleException("funding.preorder_ratio_not_met",
                    $"Tỷ lệ đặt trước hiện tại ({ratio:0.##}%) chưa đạt mức tối thiểu ({minRatio:0.##}%) để mở Lô sớm (BR-077).");

            batch.ExpectedReceiptDate = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime)
                .AddDays(Math.Max((short)1, batch.SourcingLeadDays));

            var openOutcome = await OpenBatchAsync(batch, confirmed, confirmedTotal, funded, perCrab, deposited, now, ct);
            return new CloseBatchNotification(openOutcome, batch.BatchId, batch.OperatorId, funded, null, holds.Count, lapsed);
        }, ct, IsolationLevel.Serializable);

        if (emailNotifier is not null)
        {
            await closed.Lapsed.TellInvestorsAsync(emailNotifier, log);
            await emailNotifier.NotifyBatchFundingClosedAsync(
                closed.BatchId, closed.Outcome.BatchCode, closed.OperatorId,
                closed.Outcome.Outcome == OutcomeCapitalClosed, closed.Outcome.ConfirmedCapital,
                closed.FundedQuantity, closed.CancelReason, ct);
        }
        return closed.Outcome;
    }

    /// <summary>
    /// Nhà đầu tư đã chuyển tiền rút lại vì tới hạn mà hợp đồng chưa đủ chữ ký (người nuôi chưa ký, hoặc bản ký tay còn chờ Admin đối chiếu):
    /// khoản góp hết hạn, hợp đồng huỷ, lập lệnh hoàn đủ số đã trả (Admin gửi).
    /// Chữ ký của người nuôi cũng khoá chuỗi audit trước, nên ai tới trước thì việc đó có hiệu lực, việc sau bị từ chối.
    /// </summary>
    public Task WithdrawPaidAsync(long contributionId, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var userId = me?.UserId ?? throw new AppException(StatusCodes.Status401Unauthorized, "auth.required", "Bạn cần đăng nhập.");
        var contribution = await db.Contributions.Include(c => c.Batch).Include(c => c.InvestmentContract)
                               .SingleOrDefaultAsync(c => c.ContributionId == contributionId, ct)
                           ?? throw new NotFoundException("contribution.not_found", "Không tìm thấy khoản góp.");
        if (contribution.InvestorId != userId)
            throw new ForbiddenException("contribution.not_owner", "Khoản góp này không phải của bạn.");
        var now = Now();
        if (ContributionConfirmation.OperatorSignDueAt(contribution, contribution.Batch, now) is not { } dueAt || dueAt > now)
            throw new BusinessRuleException("contribution.not_withdrawable", "Chỉ rút lại được khoản đã chuyển tiền mà hợp đồng chưa đủ chữ ký sau 24 giờ.");
        var because = contribution.InvestmentContract is { } contract && ContractService.IsScanPending(contract)
            ? "bản ký tay chưa được đối chiếu sau 24 giờ"
            : "người nuôi chưa ký sau 24 giờ";
        await ExpireAsync(contribution, $"Nhà đầu tư rút lại vì {because}", now, ct, refundNote: $"Hoàn tiền góp: nhà đầu tư rút lại vì {because}");
    }, ct);

    /// <summary>
    /// Lô mở (BR-080…083): chỉ mua và nuôi số con được cấp vốn; phần vốn lẻ không đủ một con hoàn cho nhà đầu tư theo tỷ lệ vốn,
    /// làm tròn phần dư lớn nhất; tỷ lệ vốn chốt trên phần vốn giữ lại; tạo các mốc giải ngân theo tỷ lệ (BR-146); Lô chuyển Sourcing.
    /// </summary>
    private async Task<BatchCloseOutcome> OpenBatchAsync(Batch batch, List<Contribution> confirmed, decimal total, int funded, long perCrab,
        int deposited, DateTimeOffset now, CancellationToken ct)
    {
        var retained = (long)funded * perCrab;
        var oddCapital = (long)total - retained;
        var byInvestor = confirmed.GroupBy(c => c.InvestorId).OrderBy(g => g.Key)
            .Select(g => (Key: g.Key, Weight: (long)g.Sum(c => c.Amount))).ToList();
        var refundShares = oddCapital > 0
            ? LargestRemainderAllocator.Allocate(oddCapital, byInvestor).ToDictionary(s => s.Key, s => s.Amount)
            : [];
        var shares = byInvestor.Select(g => new CapitalShare
        {
            BatchId = batch.BatchId, InvestorId = g.Key, ConfirmedAmount = g.Weight - refundShares.GetValueOrDefault(g.Key),
            SnapshottedAt = now, CreatedAt = now,
        }).Where(s => s.ConfirmedAmount > 0).ToList();
        db.CapitalShares.AddRange(shares);
        batch.TotalConfirmedCapital = retained;
        batch.CapitalClosedAt = now;
        batch.FundedQuantity = funded;
        batch.Status = "Sourcing";
        batch.SourcingStartedAt = now;
        batch.UpdatedAt = now;
        if (batch.IsSingleSupplierV2() && batch.SupplierPriceValidUntil is { } validUntil && batch.ExpectedReceiptDate is { } expDate && expDate > validUntil)
            batch.SupplierAgreementStatus = "ReconfirmationRequired";

        // BR-146 / 3A: số tiền mốc từ Chi phí chuẩn khoá × số con được cấp vốn (V).
        // Với lô P nuôi hộp V2 (CreditA1, StandardCost), luôn dùng tỷ số chính xác (2S + O) / (2*(S + O)) thay vì tỷ lệ đã làm tròn.
        var plan = await db.StandardCostTranchePlans.AsNoTracking()
            .Where(p => p.CostVersion.BatchId == batch.BatchId && p.CostVersion.Status == "Locked").OrderBy(p => p.TrancheNo).ToListAsync(ct);
        var planReqs = plan.Select(p => new CrabShare.Api.Features.Batches.MilestoneRequest
        {
            No = p.TrancheNo,
            Kind = p.MilestoneKind ?? "Custom",
            Name = p.MilestoneName ?? $"Mốc {p.TrancheNo}",
            Pct = p.Pct ?? 0,
        }).ToList();
        CrabShare.Api.Features.Batches.BatchService.ValidateMilestones(planReqs, batch);

        long[]? exactV2Amounts = null;
        if (CrabShare.Api.Features.Batches.BatchMilestonePolicy.IsTwoMilestoneV2(batch))
        {
            var lockedItems = await db.StandardCostItems.AsNoTracking()
                .Where(i => i.CostVersion.BatchId == batch.BatchId && i.CostVersion.Status == "Locked").ToListAsync(ct);
            var (s, o, c, r) = CrabShare.Api.Features.Batches.BatchMilestonePolicy.SplitCostItemsWithContingency(lockedItems);
            var policyRow = await db.BatchCapitalPolicies.AsNoTracking()
                .Where(p => p.CrabType == batch.CrabType && p.EffectiveFrom <= (batch.FundingOpenAt ?? batch.ApprovedAt ?? now))
                .OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.PolicyId)
                .FirstOrDefaultAsync(ct);
            var opsM1Pct = policyRow?.OpsM1SharePct ?? 50m;
            var expected = CrabShare.Api.Features.Batches.BatchMilestonePolicy.BuildMilestonesForV2(s, o, c, r, opsM1Pct, retained);
            CrabShare.Api.Features.Batches.BatchMilestonePolicy.EnsureMatchesServerPlan(planReqs, expected);
            var (m1, m2, m3, _, _, _) = CrabShare.Api.Features.Batches.BatchMilestonePolicy.ComputeExactAmountsWithContingency(retained, s, o, c, opsM1Pct);
            var seedBudgetForFunded = CrabShare.Api.Features.Batches.InputWeightBrackets.ComputeBudgetVnd(
                funded,
                batch.InputRepresentativeWeightG ?? batch.ExpectedAvgWeightG ?? 0,
                lockedItems.FirstOrDefault(i => i.Category == "Seed")?.UnitPrice ?? 0m);
            if (seedBudgetForFunded > 0 && m1 < seedBudgetForFunded)
                throw new BusinessRuleException("batch.milestone_below_seed_budget",
                    $"Mốc 1 ({m1:N0} đ) không đủ ngân sách mua cua cho {funded} con được cấp vốn ({seedBudgetForFunded:N0} đ).");
            exactV2Amounts = c > 0 ? [m1, m2, m3] : [m1, m2];
        }

        // Chống tạo trùng khi gọi chốt lại do thao tác lặp.
        var existingTranches = await db.DisbursementTranches.Where(t => t.BatchId == batch.BatchId).CountAsync(ct);
        if (existingTranches == 0)
        {
            var allocated = 0L;
            for (var i = 0; i < plan.Count; i++)
            {
                var p = plan[i];
                var amount = exactV2Amounts is not null
                    ? exactV2Amounts[i]
                    : i == plan.Count - 1 ? retained - allocated : CrabShare.Api.Features.Batches.BatchService.MilestoneAmount(p.Pct ?? 0, perCrab, funded);
                allocated += amount;
                if (amount <= 0) continue;
                db.DisbursementTranches.Add(new DisbursementTranche
                {
                    BatchId = batch.BatchId, TrancheNo = p.TrancheNo, MilestoneKind = p.MilestoneKind ?? "Custom", MilestoneName = p.MilestoneName,
                    Pct = p.Pct, PlannedAmount = amount, UnlockCondition = p.UnlockCondition, Status = "Planned", CreatedAt = now, UpdatedAt = now,
                });
            }
        }
        await db.SaveChangesAsync(ct);

        // Phần vốn lẻ hoàn qua tổ chức trung gian, gắn vào khoản góp lớn nhất của từng nhà đầu tư.
        var refundCount = 0;
        if (batch.BatchAccount is { } account)
            foreach (var (investorId, amount) in refundShares.Where(r => r.Value > 0))
            {
                var contribution = confirmed.Where(c => c.InvestorId == investorId).OrderByDescending(c => c.Amount).First();
                await refunds.CreateRefundAsync(account.BatchRecordId, amount, contribution.ContributionId, null,
                    $"Hoàn phần vốn lẻ không đủ một con: Lô {batch.BatchCode}", now, ct);
                refundCount++;
            }

        foreach (var investorId in shares.Select(s => s.InvestorId))
            await parties.AddParticipantAsync(batch.BatchId, await parties.PartyIdOfUserAsync(investorId, ct),
                CrabShare.Api.Features.Parties.ParticipantRoles.Investor, ct);
        await hooks.OnBatchOpenedAsync(batch, ct);
        await autoOrders.EnsureAutoProcurementOrderInTxAsync(batch, now, ct);
        await audit.WriteAsync("batch", batch.BatchId, "open",
            new { status = "Funding", capitalClosedAt = (DateTimeOffset?)null },
            new
            {
                batch.BatchCode, status = batch.Status, capitalClosedAt = now, confirmedCapital = (long)total, retainedCapital = retained,
                oddCapitalRefunded = oddCapital, fundedQuantity = funded, costPerCrab = perCrab, depositedPreorderCrabs = deposited,
                shares = shares.Select(s => new { s.InvestorId, confirmedAmount = (long)s.ConfirmedAmount }),
            }, now, ct);
        await AlertContributionRefundsAsync(batch, now, ct);
        return new BatchCloseOutcome(batch.BatchCode, OutcomeCapitalClosed, retained, shares.Count, refundCount);
    }

    /// <summary>Lô mở mà còn khoản góp đã trả tiền nhưng chưa đủ chữ ký: Admin phải tự gửi lệnh hoàn, nên có một cảnh báo ghi số khoản và tổng tiền.
    /// Đếm theo lệnh hoàn lập từ hạn gọi vốn để tính cả khoản đã hết hạn ở một lượt chốt bị lỗi trước đó, không tính khoản nhà đầu tư tự rút trước hạn.
    /// Nhà đầu tư của Lô cũng đọc được cảnh báo, nên không ghi tên người góp.</summary>
    private async Task AlertContributionRefundsAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (alerts is null) return;
        var since = batch.FundingDeadline is { } deadline && deadline < now ? deadline : now;
        var amounts = await db.PaymentInstructions
            .Where(i => i.InstructionType == "Refund" && i.CreatedAt >= since && i.Contribution!.BatchId == batch.BatchId && i.Contribution.Status == "Expired")
            .Select(i => i.Amount).ToListAsync(ct);
        if (amounts.Count == 0) return;
        await alerts.RaiseAsync(batch.BatchId, AlertType.MilestoneDelay, AlertSeverity.High,
            $"{AlertService.ContributionRefunds}{amounts.Count} khoản đã trả tiền nhưng hợp đồng chưa đủ chữ ký khi Lô mở, " +
            $"tổng {amounts.Sum().ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} đ. Admin cần gửi lệnh hoàn.", TimeSpan.FromHours(1), ct);
    }

    private async Task<BatchCloseOutcome> CancelUnderfundedAsync(Batch batch, List<Contribution> confirmed, decimal total, string reason,
        DateTimeOffset now, CancellationToken ct)
    {
        batch.Status = "Cancelled";
        batch.CancelledAt = now;
        batch.CancelReason = reason;
        batch.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("batch", batch.BatchId, "cancel_underfunded", new { status = "Funding" }, new
        {
            batch.BatchCode, status = batch.Status, confirmedCapital = (long)total, minViableCapital = (long)batch.MinViableCapital,
            refundCount = confirmed.Count, reason,
        }, now, ct);
        // BR-079: hoàn mọi khoản cọc đặt trước, kể cả đơn đã huỷ.
        await hooks.OnBatchCancelledAsync(batch, reason, ct);

        // Lý do thật (thiếu vốn hay thiếu đặt trước) đi vào lý do huỷ hợp đồng và ghi chú lệnh hoàn, nối sau chữ "vì".
        var because = char.ToLowerInvariant(reason[0]) + reason[1..];

        // Hợp đồng chưa đủ chữ ký của lô huỷ không còn ký tiếp được; bản đã đủ chữ ký giữ làm hồ sơ
        await ContractVoiding.VoidUnsignedAsync(db, audit, confirmed.Select(c => c.ContributionId).ToList(), $"Lô huỷ vì {because}", now, ct);

        var account = batch.BatchAccount;
        if (account is null)
        {
            // Tiền chỉ về được tài khoản lô, nên không có tài khoản thì cũng không có khoản Confirmed nào để hoàn
            if (confirmed.Count > 0)
                throw new InvalidOperationException($"Lô {batch.BatchCode} có khoản góp đã xác nhận nhưng không có tài khoản chuyên dùng để hoàn tiền.");
            return new BatchCloseOutcome(batch.BatchCode, OutcomeCancelled, 0, 0, 0);
        }

        // BR-06: hoàn 100% vốn đã xác nhận của từng khoản. Khoản góp chuyển Refunded khi trung gian báo lệnh hoàn thành công (TH-10)
        var refundCount = 0;
        foreach (var contribution in confirmed.OrderBy(c => c.ContributionId))
        {
            await refunds.CreateRefundAsync(account.BatchRecordId, contribution.Amount, contribution.ContributionId, null,
                $"Hoàn 100% vốn góp: lô {batch.BatchCode} huỷ vì {because}", now, ct);
            refundCount++;
        }

        // Cam kết bao tiêu và cọc của lô huỷ thuộc module Offtake (NH-14), không xử lý ở đây.

        // Mã VietQR góp vốn còn chờ của lô không còn hiệu lực
        foreach (var request in await db.PaymentRequests
                     .Where(r => r.BatchAccountId == account.BatchRecordId && r.Purpose == PaymentPurposes.Contribution && r.Status == "Pending")
                     .ToListAsync(ct))
        {
            request.Status = "Cancelled";
            request.UpdatedAt = now;
            await audit.WriteAsync("payment_request", request.PaymentRecordId, "cancel", new { status = "Pending" },
                new { status = "Cancelled", reason = "Lô huỷ", request.ReferenceCode }, now, ct);
        }
        return new BatchCloseOutcome(batch.BatchCode, OutcomeCancelled, (long)total, confirmed.Select(c => c.InvestorId).Distinct().Count(), refundCount);
    }

    /// <summary><see cref="ExpireAsync"/> cho nhiều khoản. Trả về các khoản đã trả tiền, để báo nhà đầu tư sau khi transaction lưu xong.</summary>
    private async Task<List<LapsedPayment>> ExpireAllAsync(IEnumerable<Contribution> holds, Func<Contribution, string> reason, DateTimeOffset now, CancellationToken ct)
    {
        var lapsed = new List<LapsedPayment>();
        foreach (var hold in holds)
            if (await ExpireAsync(hold, reason(hold), now, ct) is > 0 and var refunded)
                lapsed.Add(new LapsedPayment(hold.ContributionId, hold.InvestorId, refunded));
        return lapsed;
    }

    /// <summary>Giữ chỗ → Expired, kèm các mã VietQR còn chờ của nó. Chỉ gọi khi khoản đang Reserved (đã khoá chuỗi audit). Trả về số tiền vừa lập lệnh hoàn.</summary>
    /// <param name="refundNote">Ghi chú lệnh hoàn; để trống thì ghi là hợp đồng chưa đủ chữ ký khi hết hạn.</param>
    private async Task<decimal> ExpireAsync(Contribution contribution, string reason, DateTimeOffset now, CancellationToken ct, string? refundNote = null)
    {
        contribution.Status = "Expired";
        contribution.UpdatedAt = now;
        var requests = await db.PaymentRequests
            .Where(r => r.ContributionId == contribution.ContributionId && r.Status == "Pending")
            .ToListAsync(ct);
        foreach (var request in requests)
        {
            request.Status = "Expired";
            request.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("contribution", contribution.ContributionId, "expire", new { status = "Reserved" }, new
        {
            status = "Expired", reason, contribution.ExpiresAt, expiredPaymentRequests = requests.Select(r => r.ReferenceCode),
        }, now, ct);
        // Lô ký trước trả sau: bản giấy Admin đã nhận mà tiền không về thì cũng huỷ, để không có hợp đồng đủ chữ ký mà không có tiền
        var unpaidSignFirst = contribution.PaidAt is null
            && await db.Batches.AnyAsync(b => b.BatchId == contribution.BatchId && b.FundingPolicyVersion != null, ct);
        await ContractVoiding.VoidUnsignedAsync(db, audit, [contribution.ContributionId], reason, now, ct, includeFullySigned: unpaidSignFirst);

        // BR-073: khoản đã trả tiền nhưng tới hạn vẫn chưa đủ chữ ký thì không tính vào vốn và được hoàn phần đã trả
        return await refunds.RefundPaidContributionAsync(contribution, refundNote ?? $"Hoàn tiền góp: hợp đồng chưa đủ chữ ký khi hết hạn ({reason})", now, ct);
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}

/// <param name="Outcome"><see cref="FundingCloseService.OutcomeCapitalClosed"/> hoặc <see cref="FundingCloseService.OutcomeCancelled"/>.</param>
/// <param name="RefundCount">Số lệnh hoàn vừa lập (vốn góp + cọc bao tiêu).</param>
public sealed record BatchCloseOutcome(string BatchCode, string Outcome, long ConfirmedCapital, int InvestorCount, int RefundCount);

public sealed record FundingCloseResult(int ExpiredReservations, IReadOnlyList<BatchCloseOutcome> Batches);
