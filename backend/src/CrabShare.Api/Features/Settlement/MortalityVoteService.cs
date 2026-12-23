using System.Text.Json;
using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

/// <summary>
/// Kết quả một lần đánh giá tỷ lệ sống. State: NotApplicable, IntakePending, NothingReceived, Reconciliation, AllDead, OpenExists,
/// NotStage, NothingToDo, Blocked, NoVoters, Opened.
/// </summary>
public sealed record SurvivalEvaluation(string State, int? BaseCount = null, int? Dead = null, int? Alive = null);

/// <summary>Thư mời biểu quyết gửi sau khi giao dịch đã ghi xong.</summary>
public sealed record VoteNotice(string BatchCode, string Proposal, DateTimeOffset ClosesAt, IReadOnlyCollection<long> UserIds,
    bool Depleted = false);

/// <summary>
/// Nơi duy nhất quyết định có tự mở biểu quyết thanh lý sớm theo tỷ lệ sống hay không (WF3). Gọi sau khi ghi cua chết, khi Lô vào
/// lưu nuôi, sau khi một phiếu bị bác và từ việc định kỳ; gọi lặp không sinh thêm phiếu. Xem trang không được tạo phiếu.
/// </summary>
public sealed class MortalityVoteService(AppDbContext db, TimeProvider clock, IAuditLog audit, VoterEligibility voters,
    StockDepletion depletion, ILogger<MortalityVoteService> logger, IWorkflowEmailNotifier? emailNotifier = null, IAlertRaiser? alerts = null)
{
    public const string Question = "Có đồng ý thanh lý sớm số cua còn sống của lô này không?";

    /// <summary>Lô đã qua các giai đoạn này không còn việc gì để đánh giá.</summary>
    private static readonly string[] Tracked = ["Sourcing", "InProduction", "Harvesting", "Selling", "Liquidating"];

    private sealed record Intake(bool Final, int Accepted, string? Issue);

    public async Task<SurvivalEvaluation> EvaluateAsync(long batchId, CancellationToken ct)
    {
        VoteNotice? notice = null;
        var result = await db.InTransactionAsync(async () =>
        {
            notice = null;
            await audit.LockAsync(ct);
            var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {batchId}").SingleAsync(ct);
            var (evaluation, toSend) = await EvaluateLockedAsync(batch, clock.GetUtcNow(), ct);
            notice = toSend;
            return evaluation;
        }, ct);
        await NotifyAsync(notice, ct);
        return result;
    }

    /// <summary>Việc định kỳ: bắt các Lô mà lần đánh giá ngay sau sự kiện bị lỡ. Lỗi ở một Lô không chặn Lô khác.</summary>
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        var ids = await db.Batches.AsNoTracking()
            .Where(b => b.SurvivalPolicyVersion != null && b.StockDepletedAt == null &&
                        (b.Status == "Sourcing" || b.Status == "InProduction" || b.Status == "Harvesting"))
            .Select(b => b.BatchId).ToListAsync(ct);
        var opened = 0;
        foreach (var id in ids)
        {
            try
            {
                if ((await EvaluateAsync(id, ct)).State == "Opened") opened++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Đánh giá tỷ lệ sống của Lô {BatchId} lỗi, sẽ thử lại lượt sau.", id);
                db.ChangeTracker.Clear();
            }
        }
        return opened;
    }

    public async Task NotifyAsync(VoteNotice? notice, CancellationToken ct)
    {
        if (notice is not { UserIds.Count: > 0 } n || emailNotifier is null) return;
        if (n.Depleted) await emailNotifier.NotifyStockDepletedAsync(n.BatchCode, n.UserIds, ct);
        else await emailNotifier.NotifyLiquidationVoteAsync(n.BatchCode, n.Proposal, n.ClosesAt, false, n.UserIds, ct);
    }

    /// <summary>Gọi trong giao dịch đã khoá chuỗi audit và dòng Lô. Thư trả về để người gọi gửi sau khi ghi xong.</summary>
    public async Task<(SurvivalEvaluation Result, VoteNotice? Notice)> EvaluateLockedAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (batch.BatchMode != "P" || batch.StockDepletedAt is not null || !Tracked.Contains(batch.Status))
            return (new SurvivalEvaluation("NotApplicable"), null);
        if (batch.SurvivalPolicyVersion is not { } version)
        {
            // Lô cũ không biểu quyết theo mốc, nhưng chết hết cua thì vẫn phải dừng nuôi và đối soát.
            if (!StockDepletion.Applies(batch) || !await db.CrabUnits.AnyAsync(c => c.BatchId == batch.BatchId, ct) ||
                await StockDepletion.HasLiveCrabAsync(db, batch.BatchId, ct))
                return (new SurvivalEvaluation("NotApplicable"), null);
            var old = await IntakeAsync(db, batch, ct);
            if (!old.Final || old.Accepted == 0) return (new SurvivalEvaluation("NotApplicable"), null);
            var users = await depletion.CloseAsync(batch, old.Accepted, now, ct);
            return (new SurvivalEvaluation("AllDead", old.Accepted, old.Accepted, 0), Depleted(batch, users, now));
        }

        if (batch.SurvivalBaseCount is null)
        {
            var intake = await IntakeAsync(db, batch, ct);
            if (intake.Issue is { } issue)
            {
                await AdminTaskAsync(batch, issue, ct);
                return (new SurvivalEvaluation("Reconciliation"), null);
            }
            if (!intake.Final) return (new SurvivalEvaluation("IntakePending"), null);
            if (intake.Accepted == 0) return (new SurvivalEvaluation("NothingReceived"), null);
            batch.SurvivalBaseCount = intake.Accepted;
            batch.SurvivalBaseAt = batch.UpdatedAt = now;
            batch.SurvivalBaseNote = $"Chốt nhận cua: {intake.Accepted} con nhận đạt, số được cấp vốn {batch.FundedQuantity ?? batch.SeedQuantity}.";
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("batch", batch.BatchId, "survival_base_locked", null,
                new { batch.BatchCode, batch.SurvivalBaseCount, batch.SurvivalBaseNote }, now, ct);
        }

        var n = batch.SurvivalBaseCount.Value;
        var dead = await DeadCountAsync(db, batch.BatchId, ct);
        if (dead > n)
        {
            await AdminTaskAsync(batch, $"Lô {batch.BatchCode}: số con chết ({dead}) lớn hơn số con nhận ({n}); cần đối soát trước khi tính tỷ lệ sống.", ct);
            return (new SurvivalEvaluation("Reconciliation", n, dead), null);
        }
        var alive = n - dead;
        if (alive == 0)
            return (new SurvivalEvaluation("AllDead", n, dead, 0), await TryDepleteAsync(batch, n, now, ct));

        var reached = await ReachedAsync(db, batch, version, alive, n, ct);

        var open = await db.CollectiveDecisions.SingleOrDefaultAsync(d => d.BatchId == batch.BatchId && d.Status == "Open", ct);
        if (open is not null)
        {
            // Không chồng phiếu, không tự gia hạn: chỉ báo cử tri một lần khi Lô tụt thêm qua mốc mới.
            VoteNotice? further = null;
            if (open.DecisionKind == "EarlyLiquidation" && reached.Count > 0 &&
                reached.Min() < (open.NotifiedThresholdPct ?? open.TriggerThresholdPct ?? (byte)101))
            {
                open.NotifiedThresholdPct = (byte)reached.Min();
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("collective_decision", open.BatchRecordId, "survival_mark_passed", null,
                    new { batch.BatchCode, mark = reached.Min(), alive, baseCount = n }, now, ct);
                var shares = await voters.SharesAsync(batch, ct);
                further = new VoteNotice(batch.BatchCode,
                    $"{Question} Tỷ lệ sống tiếp tục giảm, còn {alive}/{n} con (đã qua mốc {reached.Min()}%).", open.ClosesAt, shares.Keys);
                await RaiseAsync(batch.BatchId,
                    $"Lô {batch.BatchCode} tụt qua mốc {reached.Min()}% khi phiếu {open.DecisionNo} đang mở: còn {alive}/{n} con.", ct);
            }
            return (new SurvivalEvaluation("OpenExists", n, dead, alive), further);
        }

        if (batch.Status != "InProduction") return (new SurvivalEvaluation("NotStage", n, dead, alive), null);
        if (reached.Count == 0) return (new SurvivalEvaluation("NothingToDo", n, dead, alive), null);

        if (await db.ProcurementOrders.AnyAsync(p => p.BatchId == batch.BatchId &&
                (p.ProcurementCaseStatus == "Reconciliation" || p.ProcurementCaseStatus == "ManualReview" || p.ProcurementCaseStatus == "Closed"), ct))
        {
            await AdminTaskAsync(batch, $"Lô {batch.BatchCode} đã xuống mốc {reached.Min()}% nhưng đang đối soát mua nguồn nên chưa mở được biểu quyết; giải ngân tạm dừng.", ct);
            return (new SurvivalEvaluation("Blocked", n, dead, alive), null);
        }

        var eligible = await voters.SharesAsync(batch, ct);
        if (eligible.Count == 0)
        {
            await AdminTaskAsync(batch, $"Lô {batch.BatchCode} đã xuống mốc {reached.Min()}% nhưng không có ai đủ quyền biểu quyết; giải ngân tạm dừng.", ct);
            return (new SurvivalEvaluation("NoVoters", n, dead, alive), null);
        }

        var trigger = reached.Min();
        var rate = decimal.Round(alive * 100m / n, 2, MidpointRounding.ToZero);
        var decision = new CollectiveDecision
        {
            DecisionNo = Codes.New("QD", 10), BatchId = batch.BatchId, DecisionKind = "EarlyLiquidation",
            // Cùng một đợt chết đã sinh cảnh báo khẩn thì nối vào phiếu: một sự cố, một cảnh báo, một phiếu.
            IncidentAlertId = await db.Alerts.Where(a => a.BatchId == batch.BatchId && a.AlertType == nameof(AlertType.Mortality) &&
                    a.Severity == nameof(AlertSeverity.Critical) && a.Status != "Resolved")
                .OrderByDescending(a => a.CareRecordId).Select(a => (long?)a.CareRecordId).FirstOrDefaultAsync(ct),
            Proposal = $"{Question} Tỷ lệ sống {rate:0.##}% (còn {alive}/{n} con) đã xuống mốc {trigger}%.",
            ProposedBy = null, OpenedSource = SurvivalPolicy.AutoSurvival, TriggerThresholdPct = (byte)trigger,
            BaseCount = n, DeadAtOpen = dead, OpenedAt = now, ClosesAt = now.AddHours(batch.SurvivalVoteHours ?? SurvivalPolicy.VotingHours),
            Status = "Open", EligibleCapital = eligible.Values.Sum(), EligibleSnapshotJson = JsonSerializer.Serialize(eligible),
        };
        db.CollectiveDecisions.Add(decision);
        await db.SaveChangesAsync(ct);
        foreach (var mark in reached)
            db.SurvivalVoteThresholds.Add(new SurvivalVoteThreshold
            {
                BatchId = batch.BatchId, PolicyVersion = version, ThresholdPct = (byte)mark, DecisionId = decision.BatchRecordId,
                IsTrigger = mark == trigger, AliveCount = alive, BaseCount = n, CreatedAt = now,
            });
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("collective_decision", decision.BatchRecordId, "auto_open_survival_vote", null,
            new
            {
                decision.DecisionNo, batch.BatchCode, policyVersion = version, trigger, marks = reached, baseCount = n, dead, alive,
                source = decision.OpenedSource, eligible = (long)decision.EligibleCapital, decision.ClosesAt,
            }, now, ct);
        await RaiseAsync(batch.BatchId,
            $"Lô {batch.BatchCode} xuống mốc {trigger}% (còn {alive}/{n} con): đã mở biểu quyết {decision.DecisionNo}, giải ngân tạm dừng tới khi có kết quả.", ct);
        return (new SurvivalEvaluation("Opened", n, dead, alive), new VoteNotice(batch.BatchCode, decision.Proposal, decision.ClosesAt, eligible.Keys));
    }

    private async Task<VoteNotice?> TryDepleteAsync(Batch batch, int baseCount, DateTimeOffset now, CancellationToken ct)
    {
        if (!StockDepletion.Applies(batch)) return null;
        // Số liệu nói chết hết nhưng nhận cua chưa chốt hoặc còn con chưa đối soát (con thả bù): không tự đóng.
        var intake = await IntakeAsync(db, batch, ct);
        if (!intake.Final || await StockDepletion.HasLiveCrabAsync(db, batch.BatchId, ct))
        {
            await AdminTaskAsync(batch,
                $"Lô {batch.BatchCode} không còn cua sống theo số liệu nhưng nhận cua chưa chốt hoặc còn con chưa đối soát; giải ngân tạm dừng.", ct);
            return null;
        }
        return Depleted(batch, await depletion.CloseAsync(batch, baseCount, now, ct), now);
    }

    private static VoteNotice Depleted(Batch batch, IReadOnlyCollection<long> users, DateTimeOffset now)
        => new(batch.BatchCode, "", now, users, Depleted: true);

    /// <summary>
    /// Mốc thấp nhất đã tới mà chưa có phiếu (chưa đánh giá, hoặc mở phiếu không được), tính từ dữ liệu mới nhất; null là không có.
    /// </summary>
    internal static async Task<int?> PendingMarkAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        if (batch.BatchMode != "P" || batch.SurvivalPolicyVersion is not { } version || batch.StockDepletedAt is not null || batch.Status != "InProduction")
            return null;
        var baseCount = batch.SurvivalBaseCount;
        if (baseCount is null)
        {
            var intake = await IntakeAsync(db, batch, ct);
            if (!intake.Final || intake.Accepted == 0) return null;
            baseCount = intake.Accepted;
        }
        var alive = baseCount.Value - await DeadCountAsync(db, batch.BatchId, ct);
        var reached = await ReachedAsync(db, batch, version, alive, baseCount.Value, ct);
        return reached.Count == 0 ? null : reached.Min();
    }

    /// <summary>Số con đã chết hợp lệ trong số con nhận vào, cùng cách đếm với quyết toán (BR-191).</summary>
    internal static Task<int> DeadCountAsync(AppDbContext db, long batchId, CancellationToken ct)
        => db.CrabUnits.CountAsync(c => c.BatchId == batchId && c.ReplacesCrabUnitId == null &&
            c.InventoryStatus != "PendingVerification" && c.InventoryStatus != "Returned" &&
            (db.InventoryEvents.Any(e => e.CrabUnitId == c.CrabUnitId && e.EventType == "Died") ||
             db.GradeDecisions.Any(d => d.CrabUnitId == c.CrabUnitId && d.IsCurrent && d.Status == "Rejected" && d.LiveStatus == "Dead")), ct);

    /// <summary>Các mốc chưa dùng mà tỷ lệ sống hiện tại đã tới.</summary>
    private static async Task<List<int>> ReachedAsync(AppDbContext db, Batch batch, int version, int alive, int baseCount, CancellationToken ct)
    {
        var used = await db.SurvivalVoteThresholds.AsNoTracking()
            .Where(t => t.BatchId == batch.BatchId && t.PolicyVersion == version).Select(t => (int)t.ThresholdPct).ToListAsync(ct);
        return new int[] { batch.SurvivalVotePct1!.Value, batch.SurvivalVotePct2!.Value, batch.SurvivalVotePct3!.Value }
            .Where(t => !used.Contains(t) && SurvivalThresholds.Crossed(alive, baseCount, t)).ToList();
    }

    /// <summary>
    /// Nhận cua đã xong chưa: hết phiếu nhận đang kiểm, hết cua chờ xác minh hoặc chưa vào hộp, đơn mua đã chốt (đủ số hoặc kết thúc
    /// thiếu hợp lệ). Không suy từ riêng trạng thái công nợ.
    /// </summary>
    private static async Task<Intake> IntakeAsync(AppDbContext db, Batch batch, CancellationToken ct)
    {
        var crabs = db.CrabUnits.Where(c => c.BatchId == batch.BatchId);
        var cohort = crabs.Where(c => c.ReplacesCrabUnitId == null && c.InventoryStatus != "PendingVerification" && c.InventoryStatus != "Returned");
        var accepted = await cohort.CountAsync(ct);
        if (await crabs.AnyAsync(c => c.InventoryStatus == "PendingVerification" || c.InventoryStatus == "Received", ct)
            || await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId &&
                (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct))
            return new Intake(false, accepted, null);

        var orders = await db.ProcurementOrders.Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled")
            .Select(p => new { p.Status, p.DueDateStatus }).ToListAsync(ct);
        var closed = batch.UsesUnifiedPayablePolicy()
            ? orders.All(p => p.DueDateStatus is "Locked" or "ShortCloseLocked")
            : orders.All(p => p.Status == "Received");
        if (orders.Count == 0 || !closed) return new Intake(false, accepted, null);

        var funded = batch.FundedQuantity ?? batch.SeedQuantity;
        var receipted = await db.GoodsReceipts.Where(r => r.BatchId == batch.BatchId && r.Status == "Completed").SumAsync(r => (int?)r.AcceptedCount, ct) ?? 0;
        if (accepted > funded || accepted > receipted)
            return new Intake(false, accepted,
                $"Lô {batch.BatchCode}: {accepted} con trên hệ thống không khớp số được cấp vốn ({funded}) hoặc phiếu nhận ({receipted}); cần đối soát.");
        return new Intake(true, accepted, null);
    }

    private Task AdminTaskAsync(Batch batch, string message, CancellationToken ct) => RaiseAsync(batch.BatchId, message, ct);

    /// <summary>Cảnh báo trùng nội dung không tạo dòng mới, nên quét định kỳ không lặp thông báo.</summary>
    private Task RaiseAsync(long batchId, string message, CancellationToken ct)
        => alerts is null
            ? Task.CompletedTask
            : alerts.RaiseAsync(batchId, AlertType.SurvivalVote, AlertSeverity.High, message.Length > 300 ? message[..300] : message, TimeSpan.FromHours(24), ct);
}
