using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

public sealed class ProposeDecisionRequest
{
    [Required, RegularExpression("^(EarlyLiquidation|SurplusSale)$")] public string Kind { get; set; } = "";
    [Required, StringLength(1000, MinimumLength = 10)] public string Proposal { get; set; } = "";
    [Range(1, 336)] public int VotingHours { get; set; } = 72;
}

public sealed class CastVoteRequest
{
    [Required, RegularExpression("^(Yes|No)$")] public string Choice { get; set; } = "";
}

public sealed record DecisionResponse(string DecisionNo, string BatchCode, string Kind, string Proposal, string Status, DateTimeOffset OpenedAt,
    DateTimeOffset ClosesAt, long EligibleCapital, long YesCapital, long NoCapital, decimal YesPct, decimal NoPct, string? MyChoice, bool CanVote,
    DateTimeOffset? DecidedAt, DateTimeOffset? ExtendedAt, int? ScopeVersion = null, string? ScopeSummaryJson = null);

public sealed record SurplusAdminCaseResponse(
    string BatchCode,
    string BatchTitle,
    string Status,
    string? CaseStatus,
    DateTimeOffset? CaseAt,
    DateTimeOffset? DueAt,
    long? OwnerId,
    string? Note,
    long? DecisionId,
    int UnsoldApprovedCrabs);

public sealed class ResolveSurplusCaseRequest
{
    [Required, StringLength(500, MinimumLength = 5)] public string Note { get; set; } = "";
}

/// <summary>
/// Quyết định tập thể của nhà đầu tư (BR-211): mỗi phiếu có trọng số bằng vốn đã chốt; vốn của người nuôi và bên liên quan không biểu quyết
/// (xung đột lợi ích). Quá nửa vốn đủ quyền chọn một bên thì chốt ngay; hết hạn thì bên nhiều vốn hơn thắng, bằng vốn thì xét số người, vẫn bằng thì không thông qua.
/// Thanh lý sớm hết hạn mà ít vốn bỏ phiếu thì gia hạn một lần và nhắc người chưa bỏ phiếu, sau đó chốt theo phiếu đã có; không ai bỏ phiếu thì nuôi tiếp.
/// Thanh lý sớm thông qua (BR-210): Lô chuyển Liquidating, các mốc chưa giải ngân dừng, cua còn lại bán qua đơn có hoá đơn.
/// Bán phần dư thông qua (BR-182): mở bán Surplus khi bên cam kết không mua hoặc hết kỳ bán 14 ngày.
/// </summary>
public sealed class CollectiveDecisionService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access, PartyDirectory parties,
    PlatformParameters parameters, IWorkflowEmailNotifier? emailNotifier = null, IAlertRaiser? alerts = null)
{
    private static readonly string[] Liquidatable = ["Sourcing", "InProduction", "Harvesting", "Selling"];
    private sealed record VoteNotice(string BatchCode, string Proposal, DateTimeOffset ClosesAt, IReadOnlyCollection<long> UserIds);

    public async Task<DecisionResponse> ProposeAsync(string batchCode, ProposeDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        VoteNotice? notice = null;
        var no = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await access.OperateAsync(batchCode, ct, lockRow: true);
            if (batch.BatchMode != "P")
                throw new BusinessRuleException("decision.not_p_batch", "Quyết định tập thể chỉ có ở lô P có nhà đầu tư (BR-211).");
            var now = clock.GetUtcNow();
            if (req.Kind == "EarlyLiquidation" && !Liquidatable.Contains(batch.Status))
                throw new BusinessRuleException("decision.liquidation_not_allowed", "Chỉ thanh lý sớm Lô đang vận hành.");
            if (req.Kind == "EarlyLiquidation" && await db.ProcurementOrders.AnyAsync(p => p.BatchId == batch.BatchId &&
                    (p.ProcurementCaseStatus == "Reconciliation" || p.ProcurementCaseStatus == "ManualReview" || p.ProcurementCaseStatus == "Closed"), ct))
                throw new ConflictException("decision.procurement_reconciliation_active",
                    "Lô đang trong luồng đối soát chấm dứt mua nguồn; không thể mở đồng thời biểu quyết thanh lý sớm.");
            if (req.Kind == "SurplusSale")
            {
                if (batch.Status != "Selling")
                    throw new BusinessRuleException("decision.surplus_not_needed", "Chỉ mở biểu quyết bán phần dư khi Lô đang ở giai đoạn bán hàng (Selling).");
                if (await HasPendingQcAsync(batch.BatchId, ct))
                    throw new BusinessRuleException("decision.qc_not_finalized", "Lô còn cua chưa hoàn tất kiểm phẩm cuối cùng nên chưa thể mở biểu quyết bán phần dư.");
                if (!SellingPolicy.IsSalesWindowExpired(batch, now))
                    throw new BusinessRuleException("decision.sales_window_open", "Chưa hết thời hạn bán sỉ (14 ngày) nên chưa mở biểu quyết bán phần dư.");
                if (batch.OfftakeBuyerPartyId is not null &&
                    !await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId && o.OrderType == "FinalOrder" && o.Status == "Cancelled", ct))
                    throw new BusinessRuleException("decision.surplus_not_needed", "Chỉ biểu quyết bán phần dư khi bên cam kết không mua đơn hàng cuối (BR-182).");
                if (await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale" &&
                        (d.Status == "Open" || d.Status == "Passed" || d.Status == "Rejected"), ct))
                    throw new ConflictException("decision.surplus_already_exists", "Lô đã có quyết định biểu quyết bán phần dư (đang mở hoặc đã chốt); không thể mở lặp lại.");
            }
            if (await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == req.Kind && d.Status == "Open", ct))
                throw new ConflictException("decision.open_exists", "Đang có cuộc biểu quyết cùng loại.");
            var eligible = await EligibleSharesAsync(batch, ct);
            if (eligible.Count == 0)
                throw new BusinessRuleException("decision.no_voters", "Lô không có nhà đầu tư nào đủ quyền biểu quyết.");
            var decision = new CollectiveDecision
            {
                DecisionNo = Codes.New("QD", 10), BatchId = batch.BatchId, DecisionKind = req.Kind, Proposal = req.Proposal.Trim(), ProposedBy = me.UserId,
                OpenedAt = now, ClosesAt = now.AddHours(req.VotingHours), Status = "Open", EligibleCapital = eligible.Values.Sum(),
            };
            try
            {
                db.CollectiveDecisions.Add(decision);
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains("ux_decision_surplus_final"))
            {
                throw new ConflictException("decision.surplus_already_exists", "Lô đã có quyết định biểu quyết bán phần dư.");
            }
            if (req.Kind == "SurplusSale")
            {
                var lockedCount = await LockEligibleScopeAsync(batch.BatchId, decision, now, ct);
                if (lockedCount == 0)
                    throw new BusinessRuleException("decision.no_eligible_surplus", "Không còn cua sống đạt chuẩn chưa phân bổ để đưa vào biểu quyết bán phần dư.");
            }
            await audit.WriteAsync("collective_decision", decision.BatchRecordId, "propose", null,
                new { decision.DecisionNo, batch.BatchCode, decision.DecisionKind, eligible = (long)decision.EligibleCapital, decision.ClosesAt, decision.ScopeVersion }, ct);
            notice = req.Kind == "EarlyLiquidation" ? new VoteNotice(batch.BatchCode, decision.Proposal, decision.ClosesAt, eligible.Keys) : null;
            return decision.DecisionNo;
        }, ct);
        await NotifyAsync(notice, reminder: false, ct);
        return await GetAsync(no, ct);
    }

    public async Task<DecisionResponse> VoteAsync(string decisionNo, CastVoteRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var decision = await db.CollectiveDecisions.FromSqlInterpolated(
                    $"SELECT * FROM dbo.batch_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'CollectiveDecision' AND decision_no = {decisionNo}").SingleOrDefaultAsync(ct)
                           ?? throw new NotFoundException("decision.not_found", "Không tìm thấy quyết định.");
            var now = clock.GetUtcNow();
            if (decision.Status != "Open" || now >= decision.ClosesAt)
                throw new BusinessRuleException("decision.closed", "Cuộc biểu quyết đã kết thúc.");
            var batch = await db.Batches.SingleAsync(b => b.BatchId == decision.BatchId, ct);
            var eligible = await EligibleSharesAsync(batch, ct);
            if (!eligible.TryGetValue(me.UserId, out var capital))
                throw new ForbiddenException("decision.not_eligible", "Bạn không có quyền biểu quyết ở Lô này (BR-211).");
            if (await db.Votes.AnyAsync(v => v.DecisionId == decision.BatchRecordId && v.InvestorId == me.UserId, ct))
                throw new ConflictException("decision.already_voted", "Bạn đã biểu quyết.");
            db.Votes.Add(new Vote { DecisionId = decision.BatchRecordId, InvestorId = me.UserId, Capital = capital, Choice = req.Choice, VotedAt = now });
            if (req.Choice == "Yes") decision.YesCapital += capital; else decision.NoCapital += capital;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("collective_decision", decision.BatchRecordId, "vote", null, new { voter = me.UserId, req.Choice, capital = (long)capital }, ct);
            if (decision.YesCapital * 2 > decision.EligibleCapital) await CloseAsync(decision, batch, "Passed", now, ct);
            else if (decision.NoCapital * 2 > decision.EligibleCapital) await CloseAsync(decision, batch, "Rejected", now, ct);
            else if (decision.YesCapital + decision.NoCapital >= decision.EligibleCapital)
                await CloseAsync(decision, batch, await OutcomeAsync(decision, ct), now, ct);
        }, ct);
        return await GetAsync(decisionNo, ct);
    }

    /// <summary>
    /// Hết hạn biểu quyết. Thanh lý sớm mà vốn đã bỏ phiếu chưa đạt mức tối thiểu thì gia hạn đúng một lần và nhắc người chưa bỏ phiếu;
    /// còn lại chốt theo phiếu đã có.
    /// </summary>
    public async Task<int> CloseExpiredAsync(CancellationToken ct)
    {
        var due = await db.CollectiveDecisions.Where(d => d.Status == "Open" && d.ClosesAt <= clock.GetUtcNow()).Select(d => d.BatchRecordId).ToListAsync(ct);
        foreach (var id in due)
        {
            VoteNotice? reminder = null;
            await db.InTransactionAsync(async () =>
            {
                reminder = null;
                await audit.LockAsync(ct);
                var now = clock.GetUtcNow();
                var d = await db.CollectiveDecisions.SingleAsync(x => x.BatchRecordId == id, ct);
                if (d.Status != "Open" || d.ClosesAt > now) return;
                var batch = await db.Batches.SingleAsync(b => b.BatchId == d.BatchId, ct);
                if (d.DecisionKind == "EarlyLiquidation" && d.ExtendedAt is null && Liquidatable.Contains(batch.Status) &&
                    (d.YesCapital + d.NoCapital) * 100 < d.EligibleCapital * await parameters.GetAsync(ParamKeys.LiquidationMinTurnoutPct, d.OpenedAt, ct))
                {
                    var before = d.ClosesAt;
                    d.ExtendedAt = now;
                    d.ClosesAt = now.AddHours(await parameters.GetIntAsync(ParamKeys.LiquidationExtensionHours, d.OpenedAt, ct));
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("collective_decision", d.BatchRecordId, "extend", new { closesAt = before },
                        new { d.ClosesAt, voted = (long)(d.YesCapital + d.NoCapital), eligible = (long)d.EligibleCapital }, ct);
                    var voted = await db.Votes.Where(v => v.DecisionId == d.BatchRecordId).Select(v => v.InvestorId).ToListAsync(ct);
                    reminder = new VoteNotice(batch.BatchCode, d.Proposal, d.ClosesAt, (await EligibleSharesAsync(batch, ct)).Keys.Except(voted).ToList());
                    return;
                }
                await CloseAsync(d, batch, await OutcomeAsync(d, ct), now, ct);
            }, ct);
            await NotifyAsync(reminder, reminder: true, ct);
        }
        return due.Count;
    }

    /// <summary>Bên nhiều vốn hơn thắng; bằng vốn thì xét số người; vẫn bằng (kể cả không ai bỏ phiếu) thì không thông qua.</summary>
    private async Task<string> OutcomeAsync(CollectiveDecision d, CancellationToken ct)
    {
        if (d.YesCapital != d.NoCapital) return d.YesCapital > d.NoCapital ? "Passed" : "Rejected";
        var yes = await db.Votes.CountAsync(v => v.DecisionId == d.BatchRecordId && v.Choice == "Yes", ct);
        var no = await db.Votes.CountAsync(v => v.DecisionId == d.BatchRecordId && v.Choice == "No", ct);
        return yes > no ? "Passed" : "Rejected";
    }

    private async Task NotifyAsync(VoteNotice? notice, bool reminder, CancellationToken ct)
    {
        if (notice is { UserIds.Count: > 0 } n && emailNotifier is not null)
            await emailNotifier.NotifyLiquidationVoteAsync(n.BatchCode, n.Proposal, n.ClosesAt, reminder, n.UserIds, ct);
    }

    private async Task CloseAsync(CollectiveDecision decision, Batch batch, string status, DateTimeOffset now, CancellationToken ct)
    {
        // Lô đã qua giai đoạn bán (chờ quyết toán, đã đóng) trong lúc biểu quyết: không kéo Lô quay lại thanh lý.
        if (status == "Passed" && decision.DecisionKind == "EarlyLiquidation" && !Liquidatable.Contains(batch.Status)) status = "Cancelled";
        decision.Status = status;
        decision.DecidedAt = now;
        if (status == "Passed" && decision.DecisionKind == "EarlyLiquidation")
        {
            var before = batch.Status;
            batch.Status = "Liquidating";
            batch.LiquidationPreviousStatus = before;
            batch.LiquidationDecisionId = decision.BatchRecordId;
            batch.LiquidationStartedAt = batch.UpdatedAt = now;
            var stopped = await db.DisbursementTranches.Where(t => t.BatchId == batch.BatchId && (t.Status == "Planned" || t.Status == "Requested" || t.Status == "NeedsExplanation"))
                .ToListAsync(ct);
            foreach (var t in stopped) { t.Status = "Stopped"; t.UpdatedAt = now; }
            var cancelledInstructions = await db.PaymentInstructions
                .Where(i => i.BatchAccount.BatchId == batch.BatchId && i.InstructionType == "Disbursement" && i.Status == "Created")
                .ToListAsync(ct);
            foreach (var ci in cancelledInstructions)
            {
                ci.Status = "Cancelled";
                ci.CancelledAt = now;
                ci.CancelReason = $"Thanh lý sớm theo quyết định {decision.DecisionNo}";
                ci.UpdatedAt = now;
            }
            // Huỷ các đơn mua nguồn chưa nhận cua và giải phóng lịch QC đầu vào của đơn đã huỷ.
            var openPos = await db.ProcurementOrders
                .Where(p => p.BatchId == batch.BatchId && p.Status != "Received" && p.Status != "Cancelled")
                .ToListAsync(ct);
            var cancelledPoIds = new List<long>();
            foreach (var po in openPos)
            {
                var lotIds = await db.SupplyLots.Where(l => l.ProcurementOrderId == po.SupplyRecordId).Select(l => l.SupplyRecordId).ToListAsync(ct);
                var hasReceivedOrOpenGr = lotIds.Count > 0 && await db.GoodsReceipts.AnyAsync(
                    r => lotIds.Contains(r.SupplyLotId) && r.Status != "Cancelled"
                         && (r.AcceptedCount > 0 || r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);
                if (hasReceivedOrOpenGr) continue;
                po.Status = "Cancelled";
                po.UpdatedAt = now;
                cancelledPoIds.Add(po.SupplyRecordId);
            }
            if (cancelledPoIds.Count > 0)
            {
                var qcTasks = await db.QcAssignments
                    .Where(a => a.BatchId == batch.BatchId && a.AssignmentKind == QcAssignmentKinds.IncomingInspection && a.CompletedAt == null
                                && a.LinkedPoId != null && cancelledPoIds.Contains(a.LinkedPoId.Value))
                    .ToListAsync(ct);
                foreach (var task in qcTasks)
                {
                    task.Status = "Cancelled";
                    task.CompletedAt = now;
                }
            }
            // Huỷ các đơn chưa đặt cọc (PendingDeposit) và giữ nguyên đơn đã cọc/đã xác nhận.
            var unpaidOrders = await db.SalesOrders
                .Where(o => o.BatchId == batch.BatchId && o.Status == PreorderStatus.PendingDeposit)
                .ToListAsync(ct);
            foreach (var uo in unpaidOrders)
            {
                uo.Status = PreorderStatus.Cancelled;
                uo.CancelledAt = uo.UpdatedAt = now;
                uo.CancelReason = $"Thanh lý sớm theo quyết định {decision.DecisionNo}";
                var held = await db.InventoryAllocations.Where(a => a.OrderId == uo.OrderId && a.ReleasedAt == null).ToListAsync(ct);
                foreach (var alloc in held)
                {
                    alloc.Status = "Released";
                    alloc.ReleasedAt = now;
                    alloc.ReleaseReason = $"Thanh lý sớm theo quyết định {decision.DecisionNo}";
                    var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == alloc.CrabUnitId, ct);
                    if (crab.InventoryStatus == "Allocated") { crab.InventoryStatus = "Graded"; crab.UpdatedAt = now; }
                }
                await db.PaymentRequests.Where(r => r.OrderId == uo.OrderId && r.Status == "Pending")
                    .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "Cancelled").SetProperty(r => r.UpdatedAt, now), ct);
            }
            await db.SaveChangesAsync(ct);
            if (!await HasPendingQcAsync(batch.BatchId, ct))
                await LockEligibleScopeAsync(batch.BatchId, decision, now, ct);
            await audit.WriteAsync("batch", batch.BatchId, "start_liquidation", new { status = before },
                new
                {
                    batch.Status,
                    decision.DecisionNo,
                    stoppedMilestones = stopped.Select(t => t.TrancheNo),
                    cancelledInstructions = cancelledInstructions.Select(i => i.PaymentRecordId),
                    cancelledPos = cancelledPoIds,
                    cancelledPendingDepositOrders = unpaidOrders.Select(o => o.OrderNo),
                }, now, ct);
        }
        else if (status == "Rejected" && decision.DecisionKind == "SurplusSale")
        {
            var reviewHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.SurplusAdminReviewHours, 24, now, ct);
            batch.SurplusAdminCaseStatus = "PendingReview";
            batch.SurplusAdminCaseAt = now;
            batch.SurplusAdminDueAt = now.AddHours(reviewHours);
            batch.SurplusAdminDecisionId = decision.BatchRecordId;
            batch.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            if (alerts is not null)
                await alerts.RaiseAsync(batch.BatchId, AlertType.MilestoneDelay, AlertSeverity.High,
                    $"Biểu quyết bán phần dư {decision.DecisionNo} của Lô {batch.BatchCode} không thông qua. Đã mở hồ sơ Admin xử lý (hạn {reviewHours} giờ).",
                    TimeSpan.FromHours(12), ct);
            await audit.WriteAsync("batch", batch.BatchId, "open_surplus_admin_case", null,
                new { decision.DecisionNo, batch.SurplusAdminCaseStatus, batch.SurplusAdminDueAt }, now, ct);
        }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("collective_decision", decision.BatchRecordId, "close", new { status = "Open" },
            new { decision.Status, yes = (long)decision.YesCapital, no = (long)decision.NoCapital, eligible = (long)decision.EligibleCapital }, now, ct);
    }

    public async Task<int> AutoOpenSurplusVotesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var candidates = await db.Batches.AsNoTracking()
            .Where(b => b.BatchMode == "P" && b.Status == "Selling" && b.SellingStartedAt != null)
            .ToListAsync(ct);
        var opened = 0;
        foreach (var candidate in candidates)
        {
            if (!SellingPolicy.IsSalesWindowExpired(candidate, now)) continue;
            var didOpen = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {candidate.BatchId}")
                    .SingleAsync(ct);
                if (batch.Status != "Selling" || !SellingPolicy.IsSalesWindowExpired(batch, now)) return false;
                if (await HasPendingQcAsync(batch.BatchId, ct)) return false;
                if (batch.OfftakeBuyerPartyId is not null &&
                    !await db.SalesOrders.AnyAsync(o => o.BatchId == batch.BatchId && o.OrderType == "FinalOrder" && o.Status == "Cancelled", ct))
                    return false;
                if (await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale" &&
                        (d.Status == "Open" || d.Status == "Passed" || d.Status == "Rejected"), ct))
                    return false;
                var eligible = await EligibleSharesAsync(batch, ct);
                if (eligible.Count == 0) return false;
                var hasSurplusCrabs = await db.CrabUnits.AnyAsync(c =>
                    c.BatchId == batch.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")
                    && db.GradeDecisions.Any(d => d.CrabUnitId == c.CrabUnitId && d.IsCurrent && d.Status == "Approved" && d.FoodSafety == "Pass")
                    && !db.InventoryAllocations.Any(a => a.CrabUnitId == c.CrabUnitId && a.ReleasedAt == null), ct);
                if (!hasSurplusCrabs) return false;
                var proposerId = await db.OperatorMembers.Where(m => m.OperatorId == batch.OperatorId)
                    .OrderBy(m => m.MemberRole == "Owner" ? 0 : 1).Select(m => (long?)m.UserId).FirstOrDefaultAsync(ct)
                    ?? await db.AppUsers.OrderBy(u => u.UserId).Select(u => (long?)u.UserId).FirstOrDefaultAsync(ct);
                if (proposerId is null) return false;

                var decision = new CollectiveDecision
                {
                    DecisionNo = Codes.New("QD", 10),
                    BatchId = batch.BatchId,
                    DecisionKind = "SurplusSale",
                    Proposal = $"Biểu quyết bán phần dư ngoài sàn sau khi kết thúc kỳ bán sỉ 14 ngày của Lô {batch.BatchCode}.",
                    ProposedBy = proposerId.Value,
                    OpenedAt = now,
                    ClosesAt = now.AddHours(72),
                    Status = "Open",
                    EligibleCapital = eligible.Values.Sum(),
                };
                try
                {
                    db.CollectiveDecisions.Add(decision);
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains("ux_decision_surplus_final"))
                {
                    return false;
                }
                await LockEligibleScopeAsync(batch.BatchId, decision, now, ct);
                await audit.WriteAsync("collective_decision", decision.BatchRecordId, "auto_open_surplus_vote", null,
                    new { decision.DecisionNo, batch.BatchCode, eligible = (long)decision.EligibleCapital, decision.ClosesAt, decision.ScopeVersion }, now, ct);
                return true;
            }, ct);
            if (didOpen) opened++;
        }
        return opened;
    }

    public async Task<int> EscalateOverdueSurplusCasesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await db.Batches.AsNoTracking()
            .Where(b => b.SurplusAdminCaseStatus == "PendingReview" && b.SurplusAdminDueAt != null && b.SurplusAdminDueAt <= now)
            .Select(b => b.BatchId).ToListAsync(ct);
        var escalated = 0;
        foreach (var id in ids)
        {
            var done = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var batch = await db.Batches.SingleAsync(b => b.BatchId == id, ct);
                if (batch.SurplusAdminCaseStatus != "PendingReview" || batch.SurplusAdminDueAt > now) return false;
                batch.SurplusAdminCaseStatus = "Escalated";
                batch.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                if (alerts is not null)
                    await alerts.RaiseAsync(batch.BatchId, AlertType.MilestoneDelay, AlertSeverity.High,
                        $"Quá hạn 24 giờ xử lý hồ sơ phần dư của Lô {batch.BatchCode}. Đã leo thang (Escalated).",
                        TimeSpan.FromHours(12), ct);
                await audit.WriteAsync("batch", batch.BatchId, "escalate_surplus_admin_case",
                    new { status = "PendingReview" }, new { status = "Escalated", batch.SurplusAdminDueAt }, now, ct);
                return true;
            }, ct);
            if (done) escalated++;
        }
        return escalated;
    }

    public async Task<IReadOnlyList<SurplusAdminCaseResponse>> ListSurplusCasesAsync(CancellationToken ct)
    {
        var batches = await db.Batches.AsNoTracking()
            .Where(b => b.SurplusAdminCaseStatus != null)
            .OrderByDescending(b => b.SurplusAdminCaseAt)
            .ToListAsync(ct);
        var result = new List<SurplusAdminCaseResponse>();
        foreach (var b in batches)
        {
            var unsold = await db.CrabUnits.CountAsync(c => c.BatchId == b.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned"), ct);
            result.Add(new SurplusAdminCaseResponse(b.BatchCode, b.Title, b.Status, b.SurplusAdminCaseStatus,
                b.SurplusAdminCaseAt, b.SurplusAdminDueAt, b.SurplusAdminOwnerId, b.SurplusAdminNote, b.SurplusAdminDecisionId, unsold));
        }
        return result;
    }

    public async Task<SurplusAdminCaseResponse> ResolveSurplusCaseAsync(string batchCode, ResolveSurplusCaseRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("admin.required", "Chỉ quản trị viên mới được xử lý hồ sơ phần dư.");
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {batchCode}")
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            if (batch.SurplusAdminCaseStatus is not ("PendingReview" or "Escalated"))
                throw new BusinessRuleException("surplus_case.not_open", "Lô không có hồ sơ phần dư đang chờ xử lý.");
            var now = clock.GetUtcNow();
            var before = batch.SurplusAdminCaseStatus;
            batch.SurplusAdminCaseStatus = "Resolved";
            batch.SurplusAdminOwnerId = me.UserId;
            batch.SurplusAdminNote = req.Note.Trim();
            batch.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("batch", batch.BatchId, "resolve_surplus_admin_case",
                new { status = before }, new { status = "Resolved", owner = me.UserId, note = batch.SurplusAdminNote }, now, ct);
            var unsold = await db.CrabUnits.CountAsync(c => c.BatchId == batch.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned"), ct);
            return new SurplusAdminCaseResponse(batch.BatchCode, batch.Title, batch.Status, batch.SurplusAdminCaseStatus,
                batch.SurplusAdminCaseAt, batch.SurplusAdminDueAt, batch.SurplusAdminOwnerId, batch.SurplusAdminNote, batch.SurplusAdminDecisionId, unsold);
        }, ct);
    }

    private async Task<bool> HasPendingQcAsync(long batchId, CancellationToken ct)
        => await db.CrabUnits.AnyAsync(c => c.BatchId == batchId && (c.InventoryStatus == "Received" || c.InventoryStatus == "Holding"), ct)
           || await db.GoodsReceipts.AnyAsync(r => r.BatchId == batchId && r.Status == "Inspecting", ct);

    private async Task<int> LockEligibleScopeAsync(long batchId, CollectiveDecision decision, DateTimeOffset now, CancellationToken ct)
    {
        var eligible = await (from c in db.CrabUnits
                              join d in db.GradeDecisions on c.CrabUnitId equals d.CrabUnitId
                              where c.BatchId == batchId
                                    && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")
                                    && d.IsCurrent && d.Status == "Approved" && d.FoodSafety == "Pass"
                                    && !db.InventoryAllocations.Any(a => a.CrabUnitId == c.CrabUnitId && a.ReleasedAt == null)
                              select new { c.CrabUnitId, d.WeightG, d.FinalSize, d.FinalGrade, d.IsSubstandard }).ToListAsync(ct);
        if (eligible.Count == 0) return 0;

        var existingIds = (await db.DecisionCrabScopes.Where(s => s.DecisionId == decision.BatchRecordId)
            .Select(s => s.CrabUnitId).ToListAsync(ct)).ToHashSet();
        foreach (var item in eligible)
        {
            if (existingIds.Contains(item.CrabUnitId)) continue;
            db.DecisionCrabScopes.Add(new DecisionCrabScope
            {
                DecisionId = decision.BatchRecordId,
                BatchId = batchId,
                CrabUnitId = item.CrabUnitId,
                ScopeStatus = "Eligible",
                LockedAt = now,
                UpdatedAt = now,
            });
        }
        var summary = new
        {
            totalCrabs = eligible.Count,
            totalKg = decimal.Round(eligible.Sum(x => x.WeightG ?? 0m) / 1000m, 3),
            substandardCrabs = eligible.Count(x => x.IsSubstandard),
            sizes = eligible.GroupBy(x => x.FinalSize ?? "OUT").Select(g => new { size = g.Key, count = g.Count() }).OrderBy(g => g.size).ToList(),
        };
        decision.ScopeVersion = (decision.ScopeVersion ?? 0) + 1;
        decision.ScopeSummaryJson = JsonSerializer.Serialize(summary);
        decision.ScopeLockedAt ??= now;
        await db.SaveChangesAsync(ct);
        return eligible.Count;
    }

    public async Task<DecisionResponse> GetAsync(string decisionNo, CancellationToken ct)
    {
        var d = await db.CollectiveDecisions.AsNoTracking().SingleOrDefaultAsync(x => x.DecisionNo == decisionNo, ct)
                ?? throw new NotFoundException("decision.not_found", "Không tìm thấy quyết định.");
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchId == d.BatchId, ct);
        await RequireViewerAsync(batch, ct);
        return await ResponseAsync(d, batch, ct);
    }

    public async Task<IReadOnlyList<DecisionResponse>> ListAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await RequireViewerAsync(batch, ct);
        var list = new List<DecisionResponse>();
        foreach (var d in await db.CollectiveDecisions.AsNoTracking().Where(x => x.BatchId == batch.BatchId).OrderBy(x => x.OpenedAt).ToListAsync(ct))
            list.Add(await ResponseAsync(d, batch, ct));
        return list;
    }

    /// <summary>Đã có quyết định thông qua cho việc này (dùng cho bán phần dư của lô P).</summary>
    public static Task<bool> PassedAsync(AppDbContext db, long batchId, string kind, CancellationToken ct)
        => db.CollectiveDecisions.AnyAsync(d => d.BatchId == batchId && d.DecisionKind == kind && d.Status == "Passed", ct);

    private async Task<DecisionResponse> ResponseAsync(CollectiveDecision d, Batch batch, CancellationToken ct)
    {
        var mine = me.IsAuthenticated
            ? await db.Votes.Where(v => v.DecisionId == d.BatchRecordId && v.InvestorId == me.UserId).Select(v => v.Choice).SingleOrDefaultAsync(ct) : null;
        var canVote = me.IsAuthenticated && mine is null && d.Status == "Open" && (await EligibleSharesAsync(batch, ct)).ContainsKey(me.UserId);
        decimal Pct(decimal part) => d.EligibleCapital == 0 ? 0 : decimal.Round(part * 100 / d.EligibleCapital, 2);
        return new DecisionResponse(d.DecisionNo, batch.BatchCode, d.DecisionKind, d.Proposal, d.Status, d.OpenedAt, d.ClosesAt, (long)d.EligibleCapital,
            (long)d.YesCapital, (long)d.NoCapital, Pct(d.YesCapital), Pct(d.NoCapital), mine, canVote, d.DecidedAt, d.ExtendedAt, d.ScopeVersion, d.ScopeSummaryJson);
    }

    /// <summary>Vốn đã chốt của nhà đầu tư có quyền biểu quyết: loại người nuôi của Lô và bên liên quan của đơn vị thực hiện (BR-211).</summary>
    private async Task<Dictionary<long, decimal>> EligibleSharesAsync(Batch batch, CancellationToken ct)
    {
        var shares = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batch.BatchId).Select(s => new { s.InvestorId, s.ConfirmedAmount }).ToListAsync(ct);
        var members = await db.OperatorMembers.Where(m => m.OperatorId == batch.OperatorId).Select(m => m.UserId).ToListAsync(ct);
        var executor = batch.ExecutorPartyId ?? await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
        var userIds = shares.Select(s => s.InvestorId).ToList();
        var partyOf = await db.AppUsers.Where(u => userIds.Contains(u.UserId)).Select(u => new { u.UserId, u.PartyId }).ToDictionaryAsync(u => u.UserId, u => u.PartyId, ct);
        var related = await parties.RelatedAmongAsync([executor], partyOf.Values.OfType<long>().ToList(), ct);
        return shares.Where(s => !members.Contains(s.InvestorId) && !(partyOf.GetValueOrDefault(s.InvestorId) is { } p && (p == executor || related.Contains(p))))
            .ToDictionary(s => s.InvestorId, s => s.ConfirmedAmount);
    }

    private async Task RequireViewerAsync(Batch batch, CancellationToken ct)
    {
        if (me.IsInRole(Roles.PlatformAdmin)) return;
        if (await db.CapitalShares.AnyAsync(s => s.BatchId == batch.BatchId && s.InvestorId == me.UserId, ct)) return;
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
    }
}

public sealed record MoneyFigures(long Contributed, long Disbursed, long HeldInAccount);

public sealed record MoneySummaryResponse(string BatchCode, MoneyFigures Batch, MoneyFigures? Mine, string Note);

/// <summary>
/// BR-232: ba số của nhà đầu tư và của cả Lô: đã góp, đã giải ngân theo mốc, còn giữ trong tài khoản của Lô; dẫn xuất từ giao dịch tiền
/// đã đối soát (giao dịch vào đã khớp khoản góp, lệnh giải ngân đã thành công), không nhập tay.
/// </summary>
public sealed class MoneySummaryService(AppDbContext db, ICurrentUser me, BatchAccess access)
{
    public async Task<MoneySummaryResponse> GetAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        decimal? myShare;
        long contributed;
        if (batch.CapitalClosedAt is null)
        {
            myShare = await db.Contributions.AsNoTracking()
                .Where(c => c.BatchId == batch.BatchId && c.InvestorId == me.UserId && c.Status == "Confirmed")
                .SumAsync(c => (decimal?)c.Amount, ct);
            if (myShare is <= 0) myShare = null;
            contributed = (long)(await db.Contributions.AsNoTracking()
                .Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed")
                .SumAsync(c => (decimal?)c.Amount, ct) ?? 0);
        }
        else
        {
            myShare = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batch.BatchId && s.InvestorId == me.UserId)
                .Select(s => (decimal?)s.ConfirmedAmount).SingleOrDefaultAsync(ct);
            contributed = (long)(await db.CapitalShares.Where(s => s.BatchId == batch.BatchId)
                .SumAsync(s => (decimal?)s.ConfirmedAmount, ct) ?? 0);
        }
        if (myShare is null && !me.IsInRole(Roles.PlatformAdmin)) await access.RequireOperatorOrAdminReadAsync(batch, ct);
        var account = await db.BatchAccounts.AsNoTracking().Where(a => a.BatchId == batch.BatchId).Select(a => (long?)a.BatchRecordId).SingleOrDefaultAsync(ct) ?? 0;
        var disbursed = (long)(await db.PaymentInstructions.Where(i => i.BatchAccountId == account && i.InstructionType == "Disbursement" && i.Status == "Succeeded")
            .SumAsync(i => (decimal?)i.Amount, ct) ?? 0);
        var moves = await db.ProviderTransactions.AsNoTracking().Where(t => t.BatchAccountId == account)
            .GroupBy(t => t.Direction).Select(g => new { g.Key, Amount = g.Sum(t => t.Amount) }).ToListAsync(ct);
        var held = (long)(moves.Where(m => m.Key == "In").Sum(m => m.Amount) - moves.Where(m => m.Key == "Out").Sum(m => m.Amount));
        MoneyFigures? mine = null;
        if (myShare is { } capital && contributed > 0)
        {
            var myDisbursed = (long)decimal.Floor(disbursed * capital / contributed);
            mine = new MoneyFigures((long)capital, myDisbursed, (long)capital - myDisbursed);
        }
        return new MoneySummaryResponse(batch.BatchCode, new MoneyFigures(contributed, disbursed, held), mine,
            "Phần của bạn trong số đã giải ngân tính theo tỷ lệ vốn, làm tròn xuống. Số dư tài khoản của Lô gồm cả tiền cọc và tiền hàng của khách.");
    }
}

[ApiController]
[Authorize]
public sealed class CollectiveDecisionsController(CollectiveDecisionService decisions, MoneySummaryService money, SettlementReadinessService readiness, ICurrentUser me)
    : ControllerBase
{
    [HttpPost("api/batches/{code}/decisions")]
    [EndpointSummary("Mở biểu quyết tập thể: thanh lý sớm hoặc bán phần dư (BR-182, BR-210, BR-211)")]
    public async Task<ActionResult<DecisionResponse>> Propose(string code, ProposeDecisionRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await decisions.ProposeAsync(code, req, ct));

    [EndpointSummary("Xem các quyết định tập thể của lô")]
    [HttpGet("api/batches/{code}/decisions")]
    public async Task<ActionResult<IReadOnlyList<DecisionResponse>>> List(string code, CancellationToken ct) => Ok(await decisions.ListAsync(code, ct));

    [HttpPost("api/decisions/{decisionNo}/votes"), Authorize(Policy = Policies.Investor)]
    [EndpointSummary("Nhà đầu tư biểu quyết, trọng số bằng vốn đã chốt")]
    public async Task<ActionResult<DecisionResponse>> Vote(string decisionNo, CastVoteRequest req, CancellationToken ct) => Ok(await decisions.VoteAsync(decisionNo, req, ct));

    [HttpGet("api/batches/{code}/money-summary")]
    [EndpointSummary("Ba số: đã góp, đã giải ngân theo mốc, còn giữ trong tài khoản của Lô (BR-232)")]
    public async Task<ActionResult<MoneySummaryResponse>> Money(string code, CancellationToken ct) => Ok(await money.GetAsync(code, ct));

    [HttpGet("api/batches/{code}/settlement-readiness")]
    [EndpointSummary("Sáu điều kiện chờ quyết toán và điều kiện nào còn thiếu (BR-183)")]
    public async Task<ActionResult<SettlementReadinessResponse>> Readiness(string code, CancellationToken ct) => Ok(await readiness.CheckAsync(code, ct, me.IsInRole(Roles.Investor) ? me.UserId : (long?)null));

    [HttpGet("api/admin/surplus-cases"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Danh sách hồ sơ Admin xử lý khi biểu quyết bán phần dư không thông qua")]
    public async Task<ActionResult<IReadOnlyList<SurplusAdminCaseResponse>>> SurplusCases(CancellationToken ct)
        => Ok(await decisions.ListSurplusCasesAsync(ct));

    [HttpPost("api/admin/surplus-cases/{code}/resolve"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin ghi nhận hướng xử lý hồ sơ phần dư (không ghi đè kết quả biểu quyết)")]
    public async Task<ActionResult<SurplusAdminCaseResponse>> ResolveSurplusCase(string code, ResolveSurplusCaseRequest req, CancellationToken ct)
        => Ok(await decisions.ResolveSurplusCaseAsync(code, req, ct));
}
