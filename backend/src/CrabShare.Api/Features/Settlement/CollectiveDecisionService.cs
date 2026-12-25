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
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Grading;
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
    /// <summary>Cảnh báo nghiêm trọng mới của Lô làm căn cứ đề nghị lại sau khi đã chọn tiếp tục nuôi.</summary>
    public long? IncidentAlertId { get; set; }
    /// <summary>Hoặc bằng chứng mới đã được chấp nhận của Lô.</summary>
    public long? IncidentEvidenceId { get; set; }
    /// <summary>Gửi lại cùng khoá thì trả về đúng phiếu đã tạo.</summary>
    [StringLength(80, MinimumLength = 1), RegularExpression("^[A-Za-z0-9._-]+$")] public string? IdempotencyKey { get; set; }
}

public sealed class CastVoteRequest
{
    [Required, RegularExpression("^(Yes|No)$")] public string Choice { get; set; } = "";
}

public sealed record DecisionResponse(string DecisionNo, string BatchCode, string Kind, string Proposal, string Status, DateTimeOffset OpenedAt,
    DateTimeOffset ClosesAt, long EligibleCapital, long YesCapital, long NoCapital, decimal YesPct, decimal NoPct, string? MyChoice, bool CanVote,
    DateTimeOffset? DecidedAt, DateTimeOffset? ExtendedAt, int? ScopeVersion = null, string? ScopeSummaryJson = null,
    string? Source = null, int? TriggerThresholdPct = null, string? CloseReason = null, SurvivalVoteView? Survival = null,
    int YesVoters = 0, int NoVoters = 0, DecisionBatchFacts? Facts = null);

/// <summary>
/// Số liệu giúp nhà đầu tư quyết định trên phiếu thanh lý sớm (WF3). <c>DeadLatest</c> là số hiện tại khi phiếu còn mở, số lúc chốt khi
/// phiếu đã đóng. Trường null nghĩa là chưa đủ dữ liệu, không phải bằng 0.
/// </summary>
public sealed record SurvivalVoteView(int? BaseCount, int? DeadAtOpen, int? DeadLatest, int? RemainingDays, long DisbursedCapital,
    long UndisbursedCapital, long? MyCapital, decimal? MyWeightPct);

public sealed record SurvivalIncidentOption(string Kind, long Id, string Label, DateTimeOffset At);

/// <summary>Tình trạng tỷ lệ sống của Lô. Chưa chốt nhận cua thì <c>BaseCount</c> và tỷ lệ để trống.</summary>
public sealed record SurvivalStatusResponse(string BatchCode, bool Applies, int? BaseCount, int? Dead, int? Alive, decimal? SurvivalPct,
    IReadOnlyList<int> Thresholds, IReadOnlyList<int> PassedThresholds, int? NextThreshold, string? OpenDecisionNo, bool Depleted,
    bool CanPropose, string? ProposeBlockedReason, bool NeedsNewIncident, IReadOnlyList<SurvivalIncidentOption> Incidents,
    string? DisbursementHold);

/// <summary>Cua chưa có người mua của một khoảng cân: số con, số kg và giá đã niêm yết (null khi Lô không chào giá khoảng cân đó).</summary>
public sealed record UnsoldCrabGroup(string SizeCode, bool Below, int Crabs, decimal Kg, long? ListPricePerKg);

/// <summary>Tình hình Lô lúc đang biểu quyết, để nhà đầu tư biết mình đang quyết định về cái gì.</summary>
public sealed record DecisionBatchFacts(string Title, string Status, string CrabType, int InvestorCount, long TotalCapital, long? MyCapital,
    int TotalCrabs, int SoldCrabs, int DeadCrabs, IReadOnlyList<UnsoldCrabGroup> Unsold, DateTimeOffset? SellingStartedAt, DateTimeOffset? SalesCloseAt,
    int AdminReviewHours, int LostCrabs = 0, decimal DiscountPct = 0, int DiscountDays = 0);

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
/// Cua còn lại lúc hết hạn bán (SurplusSale): Passed = giảm giá bán thêm trên web, Rejected = chia cua cho nhà đầu tư.
/// </summary>
public sealed class CollectiveDecisionService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, BatchAccess access, VoterEligibility voters, MortalityVoteService mortality,
    PlatformParameters parameters, IWorkflowEmailNotifier? emailNotifier = null, IAlertRaiser? alerts = null)
{
    private static readonly string[] Liquidatable = ["Sourcing", "InProduction", "Harvesting", "Selling"];
    private sealed record ResultNotice(string BatchCode, string Result, IReadOnlyCollection<long> UserIds);

    public async Task<DecisionResponse> ProposeAsync(string batchCode, ProposeDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        VoteNotice? notice = null;
        var no = await db.InTransactionAsync(async () =>
        {
            notice = null;
            await audit.LockAsync(ct);
            var batch = await access.OperateAsync(batchCode, ct, lockRow: true);
            if (batch.BatchMode != "P")
                throw new BusinessRuleException("decision.not_p_batch", "Quyết định tập thể chỉ có ở lô P có nhà đầu tư (BR-211).");
            if (req.IdempotencyKey is { } key && await db.CollectiveDecisions.Where(d => d.BatchId == batch.BatchId && d.RequestKey == key)
                    .Select(d => d.DecisionNo).SingleOrDefaultAsync(ct) is { } repeated)
                return repeated;
            var now = clock.GetUtcNow();
            if (req.Kind == "EarlyLiquidation")
            {
                if (!Liquidatable.Contains(batch.Status))
                    throw new BusinessRuleException("decision.liquidation_not_allowed", "Chỉ thanh lý sớm Lô đang vận hành.");
                if (await db.ProcurementOrders.AnyAsync(p => p.BatchId == batch.BatchId &&
                        (p.ProcurementCaseStatus == "Reconciliation" || p.ProcurementCaseStatus == "ManualReview" || p.ProcurementCaseStatus == "Closed"), ct))
                    throw new ConflictException("decision.procurement_reconciliation_active",
                        "Lô đang trong luồng đối soát chấm dứt mua nguồn; không thể mở đồng thời biểu quyết thanh lý sớm.");
                // Hết kỳ bán hoặc đã xử lý phần dư thì không mở thanh lý sớm để thay cho biểu quyết bán phần dư (BR-182).
                if ((batch.Status == "Selling" && SellingPolicy.IsSalesWindowExpired(batch, now)) ||
                    await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale" && d.Status != "Cancelled", ct))
                    throw new BusinessRuleException("decision.surplus_phase", "Lô đã sang giai đoạn xử lý phần dư; không mở biểu quyết thanh lý sớm.");
                // Mốc tỷ lệ sống chưa xử lý đi trước đề nghị thủ công: mở phiếu của hệ thống và trả về chính phiếu đó.
                var (evaluation, autoNotice) = await mortality.EvaluateLockedAsync(batch, now, ct);
                if (evaluation.State == "AllDead")
                    throw new BusinessRuleException("decision.no_live_stock", "Lô không còn cua sống nên không có gì để thanh lý sớm.");
                if (evaluation.State == "Opened")
                {
                    notice = autoNotice;
                    return await db.CollectiveDecisions.Where(d => d.BatchId == batch.BatchId && d.Status == "Open").Select(d => d.DecisionNo).SingleAsync(ct);
                }
            }
            // Biểu quyết cua còn lại do hệ thống tự mở 2 ngày cuối hạn bán (AutoOpenSurplusVotesAsync), không mở tay.
            if (req.Kind == "SurplusSale")
                throw new BusinessRuleException("decision.surplus_auto_only",
                    "Hệ thống tự mở biểu quyết cua còn lại trước khi hết hạn bán; người nuôi không mở tay.");
            if (await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.Status == "Open", ct))
                throw new ConflictException("decision.open_exists", "Lô đang có một cuộc biểu quyết mở; chờ kết thúc rồi mới mở tiếp.");
            int? dead = null;
            if (req.Kind == "EarlyLiquidation" && batch.SurvivalPolicyVersion is not null)
            {
                dead = await MortalityVoteService.DeadCountAsync(db, batch.BatchId, ct);
                await RequireNewRiskAsync(batch, req, dead.Value, ct);
            }
            var eligible = await voters.SharesAsync(batch, ct);
            if (eligible.Count == 0)
                throw new BusinessRuleException("decision.no_voters", "Lô không có nhà đầu tư nào đủ quyền biểu quyết.");
            var decision = new CollectiveDecision
            {
                DecisionNo = Codes.New("QD", 10), BatchId = batch.BatchId, DecisionKind = req.Kind, Proposal = req.Proposal.Trim(), ProposedBy = me.UserId,
                OpenedSource = SurvivalPolicy.Operator, OpenedAt = now, ClosesAt = now.AddHours(req.VotingHours), Status = "Open",
                EligibleCapital = eligible.Values.Sum(), EligibleSnapshotJson = JsonSerializer.Serialize(eligible),
                BaseCount = batch.SurvivalBaseCount, DeadAtOpen = dead, IncidentAlertId = req.IncidentAlertId,
                IncidentEvidenceId = req.IncidentEvidenceId, RequestKey = req.IdempotencyKey,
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
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains("ux_collective_decision_open"))
            {
                throw new ConflictException("decision.open_exists", "Lô đang có một cuộc biểu quyết mở.");
            }
            await audit.WriteAsync("collective_decision", decision.BatchRecordId, "propose", null,
                new
                {
                    decision.DecisionNo, batch.BatchCode, decision.DecisionKind, eligible = (long)decision.EligibleCapital, decision.ClosesAt,
                    decision.ScopeVersion, source = decision.OpenedSource, decision.DeadAtOpen, decision.BaseCount, decision.IncidentAlertId,
                    decision.IncidentEvidenceId, actor = me.UserId,
                }, ct);
            notice = new VoteNotice(batch.BatchCode, decision.Proposal, decision.ClosesAt, eligible.Keys);
            return decision.DecisionNo;
        }, ct);
        await NotifyAsync(notice, reminder: false, ct);
        return await GetAsync(no, ct);
    }

    /// <summary>
    /// Sau khi nhà đầu tư chọn tiếp tục nuôi, chỉ đề nghị lại khi có thêm cua chết so với lúc chốt phiếu gần nhất, hoặc có sự cố
    /// mới có bằng chứng và chưa dùng cho phiếu nào.
    /// </summary>
    private async Task RequireNewRiskAsync(Batch batch, ProposeDecisionRequest req, int deadNow, CancellationToken ct)
    {
        var last = await db.CollectiveDecisions.AsNoTracking()
            .Where(d => d.BatchId == batch.BatchId && d.DecisionKind == "EarlyLiquidation" && d.Status == "Rejected")
            .OrderByDescending(d => d.DecidedAt).FirstOrDefaultAsync(ct);
        var since = last?.DecidedAt ?? DateTimeOffset.MinValue;
        var invalid = new BusinessRuleException("decision.incident_invalid",
            "Sự cố phải là cảnh báo nghiêm trọng hoặc bằng chứng đã được chấp nhận của chính Lô này, mới hơn lần biểu quyết trước và chưa dùng.");
        if (req.IncidentAlertId is { } alertId &&
            (!await db.Alerts.AnyAsync(a => a.CareRecordId == alertId && a.BatchId == batch.BatchId && a.Severity == "Critical" &&
                 a.AlertType != "SurvivalVote" && a.RaisedAt > since, ct)
             || await db.CollectiveDecisions.AnyAsync(d => d.IncidentAlertId == alertId, ct)))
            throw invalid;
        if (req.IncidentEvidenceId is { } evidenceId &&
            (!await db.Evidences.AnyAsync(e => e.EvidenceRecordId == evidenceId && e.BatchId == batch.BatchId && e.ReviewStatus == "Accepted" &&
                 e.EvidenceKind != "Mortality" && e.ReceivedAt > since, ct)
             || await db.CollectiveDecisions.AnyAsync(d => d.IncidentEvidenceId == evidenceId, ct)))
            throw invalid;
        if (last is null || deadNow > (last.DeadAtClose ?? deadNow) || req.IncidentAlertId is not null || req.IncidentEvidenceId is not null) return;
        throw new BusinessRuleException("decision.no_new_risk",
            "Nhà đầu tư đã chọn tiếp tục nuôi. Chỉ đề nghị lại khi có thêm cua chết hoặc có sự cố nghiêm trọng mới kèm bằng chứng.");
    }

    public async Task<DecisionResponse> VoteAsync(string decisionNo, CastVoteRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        VoteNotice? next = null;
        ResultNotice? closed = null;
        (long BatchId, string Message)? reconcile = null;
        await db.InTransactionAsync(async () =>
        {
            next = null;
            closed = null;
            reconcile = null;
            await audit.LockAsync(ct);
            var decision = await db.CollectiveDecisions.FromSqlInterpolated(
                    $"SELECT * FROM dbo.batch_record WITH (UPDLOCK, HOLDLOCK) WHERE record_type = 'CollectiveDecision' AND decision_no = {decisionNo}").SingleOrDefaultAsync(ct)
                           ?? throw new NotFoundException("decision.not_found", "Không tìm thấy quyết định.");
            var now = clock.GetUtcNow();
            if (decision.Status != "Open" || now >= decision.ClosesAt)
                throw new BusinessRuleException("decision.closed", "Cuộc biểu quyết đã kết thúc.");
            var batch = await LockBatchAsync(decision.BatchId, ct);
            var eligible = await voters.SharesAsync(batch, ct);
            var listed = Snapshot(decision) ?? eligible;
            if (!listed.TryGetValue(me.UserId, out var capital))
                throw new ForbiddenException("decision.not_eligible", "Bạn không có quyền biểu quyết ở Lô này (BR-211).");
            // Quyền hoặc vốn đổi sau khi mở phiếu: không tự đổi mẫu số, chuyển Quản trị viên đối soát.
            if (!eligible.TryGetValue(me.UserId, out var current) || current != capital)
            {
                reconcile = (batch.BatchId,
                    $"Phiếu {decision.DecisionNo} của Lô {batch.BatchCode}: một cử tri đã mất quyền hoặc đổi vốn so với lúc mở phiếu; cần đối soát.");
                return;
            }
            if (await db.Votes.AnyAsync(v => v.DecisionId == decision.BatchRecordId && v.InvestorId == me.UserId, ct))
                throw new ConflictException("decision.already_voted", "Bạn đã biểu quyết.");
            db.Votes.Add(new Vote { DecisionId = decision.BatchRecordId, InvestorId = me.UserId, Capital = capital, Choice = req.Choice, VotedAt = now });
            if (req.Choice == "Yes") decision.YesCapital += capital; else decision.NoCapital += capital;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("collective_decision", decision.BatchRecordId, "vote", null, new { voter = me.UserId, req.Choice, capital = (long)capital }, ct);
            string? status = null;
            var reason = "Majority";
            if (decision.YesCapital * 2 > decision.EligibleCapital) status = "Passed";
            else if (decision.NoCapital * 2 > decision.EligibleCapital) status = "Rejected";
            else if (decision.YesCapital + decision.NoCapital >= decision.EligibleCapital)
            {
                status = await OutcomeAsync(decision, ct);
                reason = "AllVoted";
            }
            if (status is not null) (next, closed) = await CloseAsync(decision, batch, status, reason, now, ct);
            if (decision.Status == "Open") await ReadVoteNoticesAsync(batch.BatchCode, me.UserId, now, ct);
        }, ct);
        if (reconcile is { } problem)
        {
            if (alerts is not null)
                await alerts.RaiseAsync(problem.BatchId, AlertType.SurvivalVote, AlertSeverity.High, problem.Message, TimeSpan.FromHours(24), ct);
            throw new ConflictException("decision.eligibility_changed",
                "Quyền biểu quyết của bạn đã thay đổi so với lúc mở phiếu; Quản trị viên sẽ đối soát.");
        }
        await NotifyResultAsync(closed, ct);
        await NotifyAsync(next, reminder: false, ct);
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
            VoteNotice? next = null;
            ResultNotice? closed = null;
            await db.InTransactionAsync(async () =>
            {
                reminder = null;
                next = null;
                closed = null;
                await audit.LockAsync(ct);
                var now = clock.GetUtcNow();
                var d = await db.CollectiveDecisions.SingleAsync(x => x.BatchRecordId == id, ct);
                if (d.Status != "Open" || d.ClosesAt > now) return;
                var batch = await LockBatchAsync(d.BatchId, ct);
                // Lô theo chính sách tỷ lệ sống dùng luật gia hạn đã chốt lúc duyệt; Lô khác dùng tham số lúc mở phiếu.
                if (d.DecisionKind == "EarlyLiquidation" && d.ExtendedAt is null && Liquidatable.Contains(batch.Status) &&
                    (d.YesCapital + d.NoCapital) * 100 < d.EligibleCapital *
                    (batch.SurvivalVoteMinTurnoutPct ?? await parameters.GetAsync(ParamKeys.LiquidationMinTurnoutPct, d.OpenedAt, ct)))
                {
                    var before = d.ClosesAt;
                    d.ExtendedAt = now;
                    d.ClosesAt = now.AddHours(batch.SurvivalVoteExtensionHours
                        ?? await parameters.GetIntAsync(ParamKeys.LiquidationExtensionHours, d.OpenedAt, ct));
                    await db.SaveChangesAsync(ct);
                    await audit.WriteAsync("collective_decision", d.BatchRecordId, "extend", new { closesAt = before },
                        new { d.ClosesAt, voted = (long)(d.YesCapital + d.NoCapital), eligible = (long)d.EligibleCapital }, ct);
                    var voted = await db.Votes.Where(v => v.DecisionId == d.BatchRecordId).Select(v => v.InvestorId).ToListAsync(ct);
                    var listed = Snapshot(d) ?? await voters.SharesAsync(batch, ct);
                    reminder = new VoteNotice(batch.BatchCode, d.Proposal, d.ClosesAt, listed.Keys.Except(voted).ToList());
                    return;
                }
                var reason = d.YesCapital + d.NoCapital > 0 ? "Expired" : "NoVotes";
                (next, closed) = await CloseAsync(d, batch, await OutcomeAsync(d, ct), reason, now, ct);
            }, ct);
            await NotifyAsync(reminder, reminder: true, ct);
            await NotifyResultAsync(closed, ct);
            await NotifyAsync(next, reminder: false, ct);
        }
        return due.Count;
    }

    /// <summary>
    /// Bên nhiều vốn hơn thắng; bằng vốn thì xét số người. Vẫn bằng (kể cả không ai bỏ phiếu): thanh lý sớm thì không thông qua,
    /// cua còn lại thì giảm giá (Passed).
    /// </summary>
    private async Task<string> OutcomeAsync(CollectiveDecision d, CancellationToken ct)
    {
        if (d.YesCapital != d.NoCapital) return d.YesCapital > d.NoCapital ? "Passed" : "Rejected";
        var yes = await db.Votes.CountAsync(v => v.DecisionId == d.BatchRecordId && v.Choice == "Yes", ct);
        var no = await db.Votes.CountAsync(v => v.DecisionId == d.BatchRecordId && v.Choice == "No", ct);
        if (yes == no) return d.DecisionKind == SurplusRound.DecisionKind ? "Passed" : "Rejected";
        return yes > no ? "Passed" : "Rejected";
    }

    private async Task NotifyAsync(VoteNotice? notice, bool reminder, CancellationToken ct)
    {
        if (notice is { UserIds.Count: > 0 } n && emailNotifier is not null)
            await emailNotifier.NotifyLiquidationVoteAsync(n.BatchCode, n.Proposal, n.ClosesAt, reminder, n.UserIds, ct);
    }

    /// <summary>Đã bỏ phiếu hoặc biểu quyết đã đóng thì tin mời biểu quyết không hiện to lại khi đăng nhập; userId = null là mọi người.</summary>
    private Task ReadVoteNoticesAsync(string batchCode, long? userId, DateTimeOffset now, CancellationToken ct)
        => db.UserNotifications.Where(n => n.ReadAt == null && n.Link == "/investor/decisions" && n.Title!.Contains("Lô " + batchCode + " ") && (userId == null || n.UserId == userId))
            .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now), ct);

    private async Task NotifyResultAsync(ResultNotice? notice, CancellationToken ct)
    {
        if (notice is { UserIds.Count: > 0 } n && emailNotifier is not null)
            await emailNotifier.NotifyLiquidationResultAsync(n.BatchCode, n.Result, n.UserIds, ct);
    }

    private static Dictionary<long, decimal>? Snapshot(CollectiveDecision d)
        => d.EligibleSnapshotJson is { } json ? JsonSerializer.Deserialize<Dictionary<long, decimal>>(json) : null;

    private Task<Batch> LockBatchAsync(long batchId, CancellationToken ct)
        => db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {batchId}").SingleAsync(ct);

    private async Task<(VoteNotice? Next, ResultNotice? Result)> CloseAsync(CollectiveDecision decision, Batch batch, string status, string reason,
        DateTimeOffset now, CancellationToken ct)
    {
        await ReadVoteNoticesAsync(batch.BatchCode, null, now, ct);
        // Lô đã qua giai đoạn bán (chờ quyết toán, đã đóng) trong lúc biểu quyết: không kéo Lô quay lại thanh lý.
        if (status == "Passed" && decision.DecisionKind == "EarlyLiquidation" && !Liquidatable.Contains(batch.Status)) status = "Cancelled";
        // Cua còn lại đã bán hết trước khi chốt phiếu thì không còn gì để giảm giá hay chia.
        if (decision.DecisionKind == SurplusRound.DecisionKind && !await SurplusRound.LeftoverCrabs(db, batch.BatchId).AnyAsync(ct))
        {
            status = "Cancelled";
            reason = "SoldOut";
        }
        else if (decision.DecisionKind == SurplusRound.DecisionKind && status != "Cancelled"
            && await SurplusRound.TooFewToSellAsync(db, parameters, batch.BatchId, now, ct))
        {
            status = "Cancelled";
            reason = "TooFew";
        }
        decision.Status = status;
        decision.DecidedAt = now;
        decision.CloseReason = reason;
        if (decision.DecisionKind == "EarlyLiquidation" && batch.SurvivalPolicyVersion is not null)
            decision.DeadAtClose = await MortalityVoteService.DeadCountAsync(db, batch.BatchId, ct);
        if (status == "Passed" && decision.DecisionKind == "EarlyLiquidation")
        {
            var before = batch.Status;
            batch.Status = "Liquidating";
            batch.LiquidationPreviousStatus = before;
            batch.LiquidationDecisionId = decision.BatchRecordId;
            batch.LiquidationStartedAt = batch.UpdatedAt = now;
            var stopped = await FarmStop.StopMilestonesAsync(db, batch.BatchId, now, ct);
            var cancelledInstructions = await FarmStop.CancelUnsentDisbursementsAsync(
                db, batch.BatchId, $"Thanh lý sớm theo quyết định {decision.DecisionNo}", now, ct);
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
            var unpaidOrders = await FarmStop.CancelUnpaidPreordersAsync(
                db, batch.BatchId, $"Thanh lý sớm theo quyết định {decision.DecisionNo}", now, ct);
            await db.SaveChangesAsync(ct);
            if (!await HasPendingQcAsync(batch.BatchId, ct))
            {
                await LockEligibleScopeAsync(batch.BatchId, decision, now, ct);
                decision.ScopeLockedAt ??= now; // QC đã xong, kể cả khi không còn con cua trống
                await db.SaveChangesAsync(ct);
            }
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
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("collective_decision", decision.BatchRecordId, "close", new { status = "Open" },
            new
            {
                decision.Status, decision.CloseReason, decision.DeadAtClose, yes = (long)decision.YesCapital, no = (long)decision.NoCapital,
                eligible = (long)decision.EligibleCapital,
            }, now, ct);
        if (decision.Status == "Cancelled") return (null, null);
        if (decision.DecisionKind == SurplusRound.DecisionKind)
        {
            var discount = await SurplusRound.DiscountAsync(db, parameters, batch, ct);
            var surplusText = decision.Status == "Passed"
                ? $"Cua còn lại được giảm {discount?.Pct ?? 20:0.##}% và bán thêm trên web đến {discount?.EndsAt.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}."
                  + (reason == "NoVotes" ? " Không có phiếu nên áp dụng mặc định." : "")
                : "Dừng bán khi hết hạn; cua còn lại được chia cho nhà đầu tư theo tỷ lệ vốn.";
            return (null, new ResultNotice(batch.BatchCode, surplusText, (Snapshot(decision) ?? await voters.SharesAsync(batch, ct)).Keys));
        }

        var text = decision.Status == "Passed" ? "Đa số đồng ý thanh lý sớm số cua còn sống."
            : reason == "NoVotes" ? "Không có phiếu hợp lệ nên Lô tiếp tục nuôi theo mặc định."
            : "Kết quả là tiếp tục nuôi.";
        var result = new ResultNotice(batch.BatchCode, text,
            (Snapshot(decision) ?? await voters.SharesAsync(batch, ct)).Keys);
        if (alerts is not null && batch.SurvivalPolicyVersion is not null)
            await alerts.RaiseAsync(batch.BatchId, AlertType.SurvivalVote, AlertSeverity.High,
                $"Biểu quyết {decision.DecisionNo} của Lô {batch.BatchCode} đã chốt. {text}", TimeSpan.FromHours(24), ct);
        if (decision.Status != "Rejected") return (null, result);
        // Tiếp tục nuôi: xét ngay mốc thấp nhất đã vượt trong lúc phiếu mở, trong cùng giao dịch để giải ngân không chen vào giữa.
        return ((await mortality.EvaluateLockedAsync(batch, now, ct)).Notice, result);
    }

    /// <summary>
    /// Lô P còn cua chưa bán ở 2 ngày cuối hạn bán: mở biểu quyết, đóng đúng hạn bán; trong 2 ngày đó vẫn bán giá gốc.
    /// Bán hết cua giữa lúc biểu quyết thì huỷ phiếu. Mỗi Lô một lần.
    /// </summary>
    public async Task<int> AutoOpenSurplusVotesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await CancelSoldOutSurplusVotesAsync(now, ct);
        await ApplyDefaultDiscountAsync(now, ct);
        var voteHours = (int)await parameters.GetOrDefaultAsync(ParamKeys.SurplusVoteHours, 48, now, ct);
        var candidates = await db.Batches.AsNoTracking()
            .Where(b => b.BatchMode == "P" && b.Status == "Selling" && b.SellingStartedAt != null)
            .ToListAsync(ct);
        var opened = 0;
        foreach (var candidate in candidates)
        {
            if (SellingPolicy.SalesCloseAt(candidate) is not { } close || now < close.AddHours(-voteHours) || now >= close) continue;
            VoteNotice? notice = null;
            var didOpen = await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {candidate.BatchId}")
                    .SingleAsync(ct);
                if (batch.Status != "Selling" || SellingPolicy.SalesCloseAt(batch) is not { } closeAt || now < closeAt.AddHours(-voteHours) || now >= closeAt)
                    return false;
                if (await HasPendingQcAsync(batch.BatchId, ct)) return false;
                if (await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId &&
                        (d.Status == "Open" || (d.DecisionKind == SurplusRound.DecisionKind && d.Status != "Cancelled")), ct))
                    return false;
                if (!await SurplusRound.LeftoverCrabs(db, batch.BatchId).AnyAsync(ct)) return false;
                if (await SurplusRound.TooFewToSellAsync(db, parameters, batch.BatchId, now, ct)) return false;
                var eligible = await voters.SharesAsync(batch, ct);
                if (eligible.Count == 0) return false;
                var local = closeAt.ToOffset(TimeSpan.FromHours(7));
                var decision = new CollectiveDecision
                {
                    DecisionNo = Codes.New("QD", 10),
                    BatchId = batch.BatchId,
                    DecisionKind = SurplusRound.DecisionKind,
                    Proposal = $"Lô {batch.BatchCode} hết hạn bán trên web lúc {local:HH:mm dd/MM/yyyy} mà có thể còn cua chưa bán. "
                        + "Đồng ý: giảm giá, bán thêm một đợt trên web. Không đồng ý: dừng bán, chia cua còn lại cho nhà đầu tư theo tỷ lệ vốn.",
                    OpenedSource = SurvivalPolicy.AutoSurplus,
                    EligibleSnapshotJson = JsonSerializer.Serialize(eligible),
                    OpenedAt = now,
                    ClosesAt = closeAt,
                    Status = "Open",
                    EligibleCapital = eligible.Values.Sum(),
                };
                try
                {
                    db.CollectiveDecisions.Add(decision);
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql &&
                    (sql.Message.Contains("ux_decision_surplus_final") || sql.Message.Contains("ux_collective_decision_open")))
                {
                    return false;
                }
                await LockEligibleScopeAsync(batch.BatchId, decision, now, ct);
                await audit.WriteAsync("collective_decision", decision.BatchRecordId, "auto_open_surplus_vote", null,
                    new { decision.DecisionNo, batch.BatchCode, eligible = (long)decision.EligibleCapital, decision.ClosesAt, decision.ScopeVersion }, now, ct);
                notice = new VoteNotice(batch.BatchCode, decision.Proposal, decision.ClosesAt, eligible.Keys);
                return true;
            }, ct);
            if (!didOpen) continue;
            opened++;
            await NotifyAsync(notice, reminder: false, ct);
        }
        return opened;
    }

    /// <summary>Bán hết cua còn lại trong lúc biểu quyết thì huỷ phiếu đang mở.</summary>
    private async Task CancelSoldOutSurplusVotesAsync(DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.CollectiveDecisions.AsNoTracking()
            .Where(d => d.DecisionKind == SurplusRound.DecisionKind && d.Status == "Open").Select(d => new { d.BatchRecordId, d.BatchId }).ToListAsync(ct);
        foreach (var item in open)
        {
            if (await SurplusRound.LeftoverCrabs(db, item.BatchId).AnyAsync(ct)) continue;
            await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var d = await db.CollectiveDecisions.SingleAsync(x => x.BatchRecordId == item.BatchRecordId, ct);
                if (d.Status != "Open" || await SurplusRound.LeftoverCrabs(db, d.BatchId).AnyAsync(ct)) return;
                var batch = await LockBatchAsync(d.BatchId, ct);
                await CloseAsync(d, batch, "Cancelled", "SoldOut", now, ct);
            }, ct);
        }
    }

    /// <summary>
    /// Lô P đã qua hạn bán, còn cua mà chưa có kết quả biểu quyết (job không chạy kịp 2 ngày cuối, phiếu bị huỷ vì bán hết rồi khách trả cua về,
    /// không ai đủ quyền bỏ phiếu, ...): áp dụng mặc định như khi không ai bỏ phiếu, giảm giá và bán thêm đủ số ngày tính từ lúc áp dụng.
    /// </summary>
    private async Task ApplyDefaultDiscountAsync(DateTimeOffset now, CancellationToken ct)
    {
        var candidates = await db.Batches.AsNoTracking()
            .Where(b => b.BatchMode == "P" && b.Status == "Selling" && b.SellingStartedAt != null
                && !db.CollectiveDecisions.Any(d => d.BatchId == b.BatchId && d.DecisionKind == SurplusRound.DecisionKind
                    && (d.Status == "Open" || d.Status == "Passed" || d.Status == "Rejected")))
            .ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            if (SellingPolicy.SalesCloseAt(candidate) is not { } close || now < close) continue;
            if (!await SurplusRound.LeftoverCrabs(db, candidate.BatchId).AnyAsync(ct)) continue;
            ResultNotice? notice = null;
            await db.InTransactionAsync(async () =>
            {
                await audit.LockAsync(ct);
                var batch = await LockBatchAsync(candidate.BatchId, ct);
                if (batch.Status != "Selling" || await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == SurplusRound.DecisionKind
                        && (d.Status == "Open" || d.Status == "Passed" || d.Status == "Rejected"), ct)) return;
                if (!await SurplusRound.LeftoverCrabs(db, batch.BatchId).AnyAsync(ct)) return;
                if (await SurplusRound.TooFewToSellAsync(db, parameters, batch.BatchId, now, ct)) return;
                var eligible = await voters.SharesAsync(batch, ct);
                // Phiếu lẽ ra mở ở 2 ngày cuối hạn bán; ghi đúng khung đó, kết quả có lúc áp dụng.
                var shouldOpen = close.AddHours(-(double)await parameters.GetOrDefaultAsync(ParamKeys.SurplusVoteHours, 48, close, ct));
                var decision = new CollectiveDecision
                {
                    DecisionNo = Codes.New("QD", 10), BatchId = batch.BatchId, DecisionKind = SurplusRound.DecisionKind,
                    Proposal = $"Lô {batch.BatchCode} đã qua hạn bán trên web mà còn cua và chưa có kết quả biểu quyết. Áp dụng mặc định: giảm giá, bán thêm một đợt trên web.",
                    OpenedSource = SurvivalPolicy.AutoSurplus, EligibleSnapshotJson = JsonSerializer.Serialize(eligible),
                    OpenedAt = shouldOpen, ClosesAt = now > shouldOpen ? now : shouldOpen.AddSeconds(1), DecidedAt = now, Status = "Passed", CloseReason = "NoResult", EligibleCapital = eligible.Values.Sum(),
                };
                try
                {
                    db.CollectiveDecisions.Add(decision);
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql && sql.Message.Contains("ux_decision_surplus_final"))
                {
                    return;
                }
                var discount = await SurplusRound.DiscountAsync(db, parameters, batch, ct);
                await audit.WriteAsync("collective_decision", decision.BatchRecordId, "default_surplus_discount", null,
                    new { decision.DecisionNo, batch.BatchCode, endsAt = discount?.EndsAt }, now, ct);
                notice = new ResultNotice(batch.BatchCode,
                    $"Lô qua hạn bán mà chưa có kết quả biểu quyết nên áp dụng mặc định: cua còn lại được giảm {discount?.Pct ?? 20:0.##}% và bán thêm trên web đến "
                    + $"{discount?.EndsAt.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}.", eligible.Keys);
            }, ct);
            await NotifyResultAsync(notice, ct);
        }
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

    public async Task<IReadOnlyList<SurplusAdminCaseResponse>> ListSurplusCasesAsync(string? batchCode, CancellationToken ct)
        => await db.Batches.AsNoTracking()
            .Where(b => b.SurplusAdminCaseStatus != null && (batchCode == null || b.BatchCode == batchCode))
            .OrderByDescending(b => b.SurplusAdminCaseAt).ThenByDescending(b => b.BatchId)
            .Select(b => new SurplusAdminCaseResponse(b.BatchCode, b.Title, b.Status, b.SurplusAdminCaseStatus!,
                b.SurplusAdminCaseAt, b.SurplusAdminDueAt, b.SurplusAdminOwnerId, b.SurplusAdminNote, b.SurplusAdminDecisionId,
                db.CrabUnits.Count(c => c.BatchId == b.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned"))))
            .ToListAsync(ct);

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
        return await ResponseAsync(d, batch, d.Status == "Open" ? await FactsAsync(batch, ct) : null, ct);
    }

    public async Task<IReadOnlyList<DecisionResponse>> ListAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await RequireViewerAsync(batch, ct);
        var list = new List<DecisionResponse>();
        var decisions = await db.CollectiveDecisions.AsNoTracking().Where(x => x.BatchId == batch.BatchId).OrderBy(x => x.OpenedAt).ToListAsync(ct);
        var facts = decisions.Any(d => d.Status == "Open") ? await FactsAsync(batch, ct) : null;
        foreach (var d in decisions)
            list.Add(await ResponseAsync(d, batch, d.Status == "Open" ? facts : null, ct));
        return list;
    }

    /// <summary>Đã có quyết định thông qua cho việc này (dùng cho bán phần dư của lô P).</summary>
    public static Task<bool> PassedAsync(AppDbContext db, long batchId, string kind, CancellationToken ct)
        => db.CollectiveDecisions.AnyAsync(d => d.BatchId == batchId && d.DecisionKind == kind && d.Status == "Passed", ct);

    public async Task<SurvivalStatusResponse> StatusAsync(string batchCode, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode, ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        await RequireViewerAsync(batch, ct);
        var now = clock.GetUtcNow();
        var policy = batch.SurvivalPolicyVersion;
        int[] thresholds = policy is null ? [] : [batch.SurvivalVotePct1!.Value, batch.SurvivalVotePct2!.Value, batch.SurvivalVotePct3!.Value];
        var passed = policy is { } version
            ? (await db.SurvivalVoteThresholds.AsNoTracking().Where(t => t.BatchId == batch.BatchId && t.PolicyVersion == version)
                .Select(t => (int)t.ThresholdPct).ToListAsync(ct)).OrderByDescending(t => t).ToList()
            : [];
        var baseCount = batch.SurvivalBaseCount;
        int? dead = baseCount is null ? null : await MortalityVoteService.DeadCountAsync(db, batch.BatchId, ct);
        int? alive = baseCount - dead;
        var open = await db.CollectiveDecisions.AsNoTracking()
            .Where(d => d.BatchId == batch.BatchId && d.Status == "Open").Select(d => d.DecisionNo).FirstOrDefaultAsync(ct);

        var blocked =
            batch.BatchMode != "P" || !Liquidatable.Contains(batch.Status) ? "Lô không còn ở giai đoạn thanh lý sớm."
            : open is not null ? "Đang có phiếu biểu quyết mở."
            : (batch.Status == "Selling" && SellingPolicy.IsSalesWindowExpired(batch, now)) ||
              await db.CollectiveDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.DecisionKind == "SurplusSale" && d.Status != "Cancelled", ct)
                ? "Lô đã sang giai đoạn xử lý phần dư."
            : await db.ProcurementOrders.AnyAsync(p => p.BatchId == batch.BatchId &&
                    (p.ProcurementCaseStatus == "Reconciliation" || p.ProcurementCaseStatus == "ManualReview" || p.ProcurementCaseStatus == "Closed"), ct)
                ? "Lô đang đối soát chấm dứt mua nguồn."
            : null;

        // Cùng điều kiện với RequireNewRiskAsync để giao diện nói trước khi nào phải chọn sự cố mới.
        var last = policy is null ? null : await db.CollectiveDecisions.AsNoTracking()
            .Where(d => d.BatchId == batch.BatchId && d.DecisionKind == "EarlyLiquidation" && d.Status == "Rejected")
            .OrderByDescending(d => d.DecidedAt).FirstOrDefaultAsync(ct);
        var deadNow = last is null ? 0 : await MortalityVoteService.DeadCountAsync(db, batch.BatchId, ct);
        var needsIncident = blocked is null && last is not null && deadNow <= (last.DeadAtClose ?? deadNow);
        var incidents = new List<SurvivalIncidentOption>();
        if (blocked is null && last is not null)
        {
            var since = last.DecidedAt ?? DateTimeOffset.MinValue;
            var alertsSince = await db.Alerts.AsNoTracking().Where(a => a.BatchId == batch.BatchId && a.Severity == "Critical" &&
                    a.AlertType != "SurvivalVote" && a.RaisedAt > since &&
                    !db.CollectiveDecisions.Any(d => d.IncidentAlertId == a.CareRecordId))
                .Select(a => new { a.CareRecordId, a.Message, a.RaisedAt }).ToListAsync(ct);
            var proofs = await db.Evidences.AsNoTracking().Where(e => e.BatchId == batch.BatchId && e.ReviewStatus == "Accepted" &&
                    e.EvidenceKind != "Mortality" && e.ReceivedAt > since &&
                    !db.CollectiveDecisions.Any(d => d.IncidentEvidenceId == e.EvidenceRecordId))
                .OrderByDescending(e => e.ReceivedAt).Take(20).Select(e => new { e.EvidenceRecordId, e.ReceivedAt }).ToListAsync(ct);
            incidents.AddRange(alertsSince.Select(a => new SurvivalIncidentOption("Alert", a.CareRecordId, LotNames.Use(a.Message ?? "Cảnh báo nghiêm trọng", batch.BatchCode, batch.Title), a.RaisedAt)));
            incidents.AddRange(proofs.Select(e => new SurvivalIncidentOption("Evidence", e.EvidenceRecordId, "Bằng chứng mới đã được chấp nhận", e.ReceivedAt)));
        }

        return new SurvivalStatusResponse(batch.BatchCode, policy is not null, baseCount, dead, alive,
            baseCount is > 0 && alive is { } a ? decimal.Round(a * 100m / baseCount.Value, 2, MidpointRounding.ToZero) : null,
            thresholds, passed, thresholds.Where(t => !passed.Contains(t)).Select(t => (int?)t).FirstOrDefault(), open,
            batch.StockDepletedAt is not null, blocked is null, blocked, needsIncident, incidents,
            await LiquidationHold.CheckAsync(db, batch, ct));
    }

    private async Task<SurvivalVoteView> SurvivalViewAsync(CollectiveDecision d, Batch batch, CancellationToken ct)
    {
        int? deadLatest = d.Status != "Open" && d.DeadAtClose is { } atClose ? atClose
            : d.BaseCount is null ? null
            : await MortalityVoteService.DeadCountAsync(db, batch.BatchId, ct);
        var contributed = (long)(await db.CapitalShares.Where(s => s.BatchId == batch.BatchId).SumAsync(s => (decimal?)s.ConfirmedAmount, ct) ?? 0);
        var disbursed = (long)(await db.PaymentInstructions
            .Where(i => i.BatchAccount.BatchId == batch.BatchId && i.InstructionType == "Disbursement" && i.Status == "Succeeded")
            .SumAsync(i => (decimal?)i.Amount, ct) ?? 0);
        var end = await db.HoldingOperations.AsNoTracking().Where(h => h.BatchId == batch.BatchId)
            .Select(h => (DateOnly?)h.ExpectedEndDate).FirstOrDefaultAsync(ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        decimal? mine = null;
        if (me.IsAuthenticated && (Snapshot(d) ?? await voters.SharesAsync(batch, ct)).TryGetValue(me.UserId, out var share)) mine = share;
        return new SurvivalVoteView(d.BaseCount, d.DeadAtOpen, deadLatest,
            end is { } last ? Math.Max(0, last.DayNumber - today.DayNumber) : null,
            disbursed, Math.Max(0L, contributed - disbursed), mine is { } m ? (long)m : null,
            mine is { } w && d.EligibleCapital > 0 ? decimal.Round(w * 100 / d.EligibleCapital, 2) : null);
    }

    private async Task<DecisionBatchFacts> FactsAsync(Batch batch, CancellationToken ct)
    {
        var shares = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batch.BatchId).Select(s => new { s.InvestorId, s.ConfirmedAmount }).ToListAsync(ct);
        var stock = await db.CrabUnits.Where(c => c.BatchId == batch.BatchId && c.InventoryStatus != "PendingVerification").GroupBy(c => c.InventoryStatus)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        int Count(params string[] statuses) => statuses.Sum(s => stock.GetValueOrDefault(s));
        var offers = (await db.Offers.AsNoTracking().Where(o => o.BatchId == batch.BatchId).Select(o => new { o.Spec.SizeCode, o.PricePerKg }).ToListAsync(ct))
            .Select(o => (o.SizeCode, o.PricePerKg)).ToList();
        var discount = await Grade2Pricing.DiscountOfAsync(batch, parameters, ct);
        var crabs = await (from c in db.CrabUnits
                           join d in db.GradeDecisions on c.CrabUnitId equals d.CrabUnitId
                           where c.BatchId == batch.BatchId && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")
                                 && d.IsCurrent && d.Status == "Approved" && d.FoodSafety == "Pass"
                                 && !db.InventoryAllocations.Any(a => a.CrabUnitId == c.CrabUnitId && a.ReleasedAt == null)
                           select new { d.FinalSize, d.FinalGrade, d.WeightG }).ToListAsync(ct);
        var unsold = crabs.GroupBy(c => (Size: c.FinalSize ?? GradeLabels.Out, Below: c.FinalGrade == GradeLabels.Below))
            .OrderBy(g => g.Key.Below).ThenByDescending(g => GradeLabels.SizeRank(g.Key.Size))
            .Select(g => new UnsoldCrabGroup(g.Key.Size, g.Key.Below, g.Count(), decimal.Round(g.Sum(c => c.WeightG ?? 0m) / 1000m, 3),
                Grade2Pricing.PricePerKg(g.Key.Size, g.Key.Below ? GradeLabels.Below : GradeLabels.Grade1, offers, discount))).ToList();
        return new DecisionBatchFacts(batch.Title, batch.Status, batch.CrabType, shares.Select(s => s.InvestorId).Distinct().Count(),
            (long)shares.Sum(s => s.ConfirmedAmount), me.IsAuthenticated && shares.Any(s => s.InvestorId == me.UserId) ? (long)shares.Where(s => s.InvestorId == me.UserId).Sum(s => s.ConfirmedAmount) : null,
            stock.Values.Sum(), Count("Allocated", "Shipped", "Delivered", "Sold"), Count("Dead", "Destroyed"), unsold,
            batch.SellingStartedAt, SellingPolicy.SalesCloseAt(batch),
            (int)await parameters.GetOrDefaultAsync(ParamKeys.SurplusAdminReviewHours, 24, clock.GetUtcNow(), ct), Count("Lost"),
            // Mức giảm và số ngày bán thêm nếu nhà đầu tư chọn giảm giá, để phiếu nói đúng con số đang áp dụng.
            await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountPct, 20, SellingPolicy.SalesCloseAt(batch) ?? clock.GetUtcNow(), ct),
            (int)await parameters.GetOrDefaultAsync(ParamKeys.SurplusDiscountDays, 7, SellingPolicy.SalesCloseAt(batch) ?? clock.GetUtcNow(), ct));
    }

    private async Task<DecisionResponse> ResponseAsync(CollectiveDecision d, Batch batch, DecisionBatchFacts? facts, CancellationToken ct)
    {
        var mine = me.IsAuthenticated
            ? await db.Votes.Where(v => v.DecisionId == d.BatchRecordId && v.InvestorId == me.UserId).Select(v => v.Choice).SingleOrDefaultAsync(ct) : null;
        var canVote = me.IsAuthenticated && mine is null && d.Status == "Open" && (await voters.SharesAsync(batch, ct)).ContainsKey(me.UserId)
                      && (Snapshot(d)?.ContainsKey(me.UserId) ?? true);
        var ballots = await db.Votes.Where(v => v.DecisionId == d.BatchRecordId).GroupBy(v => v.Choice)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        decimal Pct(decimal part) => d.EligibleCapital == 0 ? 0 : decimal.Round(part * 100 / d.EligibleCapital, 2);
        return new DecisionResponse(d.DecisionNo, batch.BatchCode, d.DecisionKind, LotNames.Use(d.Proposal, batch.BatchCode, batch.Title), d.Status, d.OpenedAt, d.ClosesAt, (long)d.EligibleCapital,
            (long)d.YesCapital, (long)d.NoCapital, Pct(d.YesCapital), Pct(d.NoCapital), mine, canVote, d.DecidedAt, d.ExtendedAt, d.ScopeVersion, d.ScopeSummaryJson,
            d.OpenedSource, d.TriggerThresholdPct, d.CloseReason,
            d.DecisionKind == "EarlyLiquidation" ? await SurvivalViewAsync(d, batch, ct) : null,
            ballots.GetValueOrDefault("Yes"), ballots.GetValueOrDefault("No"), facts);
    }

    private async Task RequireViewerAsync(Batch batch, CancellationToken ct)
    {
        if (me.IsInRole(Roles.PlatformAdmin)) return;
        if (await db.CapitalShares.AnyAsync(s => s.BatchId == batch.BatchId && s.InvestorId == me.UserId, ct)) return;
        await access.RequireOperatorOrAdminReadAsync(batch, ct);
    }
}

public sealed record MoneyFigures(long Contributed, long Disbursed, long HeldInAccount);

/// <param name="SalesReceived">Tiền khách đã trả vào tài khoản của Lô cho các đơn (cọc và phần còn lại của đơn bao tiêu, đơn sỉ, đơn có hoá đơn); không gồm tiền góp vốn.</param>
public sealed record MoneySummaryResponse(string BatchCode, MoneyFigures Batch, MoneyFigures? Mine, string Note, long SalesReceived = 0);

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
        // Tiền bán cua: giao dịch vào đã khớp một khoản thu không phải góp vốn.
        var salesReceived = (long)(await db.ProviderTransactions.AsNoTracking()
            .Where(t => t.BatchAccountId == account && t.Direction == "In" && t.PaymentRequestId != null
                        && db.PaymentRequests.Any(r => r.PaymentRecordId == t.PaymentRequestId && r.Purpose != PaymentPurposes.Contribution))
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0);
        MoneyFigures? mine = null;
        if (myShare is { } capital && contributed > 0)
        {
            var myDisbursed = (long)decimal.Floor(disbursed * capital / contributed);
            mine = new MoneyFigures((long)capital, myDisbursed, (long)capital - myDisbursed);
        }
        return new MoneySummaryResponse(batch.BatchCode, new MoneyFigures(contributed, disbursed, held), mine,
            "Phần của bạn trong số đã giải ngân tính theo tỷ lệ vốn, làm tròn xuống. Số dư tài khoản của Lô gồm cả tiền cọc và tiền hàng của khách.", salesReceived);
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

    [EndpointSummary("Tỷ lệ sống của lô, mốc biểu quyết và việc đang tạm dừng (WF3)")]
    [HttpGet("api/batches/{code}/survival-status")]
    public async Task<ActionResult<SurvivalStatusResponse>> SurvivalStatus(string code, CancellationToken ct)
        => Ok(await decisions.StatusAsync(code, ct));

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
    [EndpointSummary("Hồ sơ Admin xử lý khi biểu quyết bán phần dư không thông qua; batchCode để chỉ lấy một Lô")]
    public async Task<ActionResult<IReadOnlyList<SurplusAdminCaseResponse>>> SurplusCases([FromQuery] string? batchCode, CancellationToken ct)
        => Ok(await decisions.ListSurplusCasesAsync(batchCode, ct));

    [HttpPost("api/admin/surplus-cases/{code}/resolve"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin ghi nhận hướng xử lý hồ sơ phần dư (không ghi đè kết quả biểu quyết)")]
    public async Task<ActionResult<SurplusAdminCaseResponse>> ResolveSurplusCase(string code, ResolveSurplusCaseRequest req, CancellationToken ct)
        => Ok(await decisions.ResolveSurplusCaseAsync(code, req, ct));
}
