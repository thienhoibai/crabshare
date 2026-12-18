using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Sourcing;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// UC18 giải ngân theo mốc (TH-10, TL-03 §6.2): chủ hộ nuôi xin đợt <c>no</c> khi điều kiện mốc đạt; admin duyệt → lệnh chi
/// <c>Disbursement</c> tới tài khoản nhận tiền của hộ nuôi, hoặc yêu cầu giải trình (72 giờ), hoặc dừng chi.
/// Điều kiện mốc:
/// - đợt 1: lô đã chốt đủ vốn và mọi hợp đồng đủ chữ ký (<c>Batches/FundingReadiness</c>), không cần bằng chứng nuôi;
/// - đợt 2 trở đi: đợt trước đã giải ngân, lô đã thả giống, có bằng chứng nuôi đạt (Accepted/Watch) kể từ đợt trước và không còn
///   bằng chứng bị gắn cờ chờ thẩm định;
/// - đợt 3 trở đi: thêm kế hoạch thu hoạch đã khai (expected_harvest_date);
/// - mọi đợt: đã tới ngày dự kiến của đợt.
/// </summary>
public sealed class DisbursementService(AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock,
    IPaymentEmailNotifier? emailNotifier = null)
{
    public const int ExplanationHours = 72;
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);
    private static readonly string[] DisbursableBatchStatuses = ["Funding", "Stocked", "InProduction", "Harvesting"];

    // ---------- Người nuôi ----------

    /// <summary>Các đợt giải ngân của lô thuộc hộ nuôi của tôi, kèm lý do chưa xin được.</summary>
    public async Task<IReadOnlyList<TrancheResponse>> ListForOperatorAsync(CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        var batches = await LoadAsync(db.Batches.Where(b => b.OperatorId == operatorId), ct);
        return await DescribeAsync(batches, null, ct);
    }

    /// <summary>Chủ hộ nuôi xin giải ngân đợt <paramref name="trancheNo"/>; điều kiện chưa đạt → 422 tranche.not_eligible kèm lý do.</summary>
    public Task<TrancheResponse> RequestAsync(string batchCode, byte trancheNo, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var operatorId = me.RequireOperatorId();
        if (!await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == operatorId && m.MemberRole == "Owner", ct))
            throw new ForbiddenException("tranche.owner_only", "Chỉ chủ hộ nuôi mới xin giải ngân được.");
        var batch = (await LoadAsync(db.Batches.Where(b => b.BatchCode == batchCode && b.OperatorId == operatorId), ct)).SingleOrDefault()
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô của hộ nuôi bạn.");
        var tranche = batch.DisbursementTranches.SingleOrDefault(t => t.TrancheNo == trancheNo)
                      ?? throw new NotFoundException("tranche.not_found", $"Lô {batchCode} không có đợt giải ngân {trancheNo}.");
        var now = Now();
        if (await GateAsync(batch, tranche, now, ct) is { } reason)
            throw new BusinessRuleException("tranche.not_eligible", reason);

        var before = new { tranche.Status };
        tranche.Status = "Requested";
        tranche.RequestedAt = now;
        tranche.ExplanationDeadline = null;
        tranche.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("disbursement_tranche", tranche.PaymentRecordId, "request", before,
            new { tranche.Status, batch.BatchCode, tranche.TrancheNo, plannedAmount = (long)tranche.PlannedAmount, requestedAt = now }, now, ct);
        return (await DescribeAsync([batch], null, ct)).Single(t => t.TrancheId == tranche.PaymentRecordId);
    }, ct);

    // ---------- Admin ----------

    /// <summary>Đợt giải ngân cho admin, mặc định các đợt đang chờ xử lý (Requested, NeedsExplanation).</summary>
    public async Task<IReadOnlyList<TrancheResponse>> ListForAdminAsync(string? status, CancellationToken ct)
    {
        string[] statuses = string.IsNullOrWhiteSpace(status) ? ["Requested", "NeedsExplanation"] : [status];
        var batches = await LoadAsync(db.Batches.Where(b => b.DisbursementTranches.Any(t => statuses.Contains(t.Status))), ct);
        return await DescribeAsync(batches, statuses, ct);
    }

    /// <summary>Duyệt chi: đợt Requested → Released, lập lệnh chi Disbursement (Created) tới tài khoản nhận tiền đang dùng của hộ nuôi.</summary>
    public async Task<TrancheResponse> ReleaseAsync(long trancheId, CancellationToken ct)
    {
        (long OperatorId, string BatchCode, byte TrancheNo, decimal PlannedAmount)? notify = null;
        var response = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            await db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM dbo.payment_record WITH (UPDLOCK, HOLDLOCK) WHERE payment_record_id = {0}",
                [trancheId], ct);
            var (batch, tranche) = await LoadTrancheAsync(trancheId, ct);
            if (tranche.Status != "Requested")
                throw new BusinessRuleException("tranche.not_requested", "Chỉ duyệt được đợt người nuôi đang xin giải ngân.");
            if (await db.PaymentInstructions.AsNoTracking()
                    .AnyAsync(i => i.TrancheId == tranche.PaymentRecordId && i.Status != "Failed", ct))
                throw new ConflictException("tranche.already_released", "Đợt giải ngân này đã có lệnh chi hợp lệ.");
            var now = Now();
            // Điều kiện mốc có thể đã đổi từ lúc xin (ví dụ bằng chứng mới bị gắn cờ): kiểm tra lại, bỏ qua bước "đang Requested"
            if (await GateAsync(batch, tranche, now, ct, ignoreStatus: true) is { } reason)
                throw new BusinessRuleException("tranche.not_eligible", reason);
            if (batch.BatchAccount is not { Status: "Open" } account)
                throw new BusinessRuleException("payment.batch_account_unavailable", $"Tài khoản chuyên dùng của lô {batch.BatchCode} không ở trạng thái mở.");
            var payout = await db.PayoutAccounts.AsNoTracking()
                .Where(p => p.OwnerOperatorId == batch.OperatorId && p.Status == "Active")
                .OrderByDescending(p => p.UserRecordId)
                .FirstOrDefaultAsync(ct)
                ?? throw new BusinessRuleException("payment.no_payout_account", "Hộ nuôi chưa có tài khoản nhận tiền đang dùng.");
            // TH-15: không giải ngân vượt số vốn đã chốt (lô chốt ở mức vốn khả thi thấp hơn chi phí chuẩn thì đợt sau có thể không đủ tiền)
            var disbursed = await db.PaymentInstructions
                .Where(i => i.BatchAccountId == account.BatchRecordId && i.InstructionType == "Disbursement" && i.Status != "Failed")
                .SumAsync(i => (decimal?)i.Amount, ct) ?? 0;
            if (disbursed + tranche.PlannedAmount > (batch.TotalConfirmedCapital ?? 0))
                throw new BusinessRuleException("payment.insufficient_capital",
                    $"Tổng giải ngân sẽ vượt số vốn đã chốt ({(batch.TotalConfirmedCapital ?? 0):N0} đ); cần xử lý theo luồng thanh lý hoặc điều chỉnh quy mô (TL-03, TL-17).");

            var instruction = new PaymentInstruction
            {
                BatchAccountId = account.BatchRecordId, InstructionType = "Disbursement", Amount = tranche.PlannedAmount,
                PayoutAccountId = payout.UserRecordId, TrancheId = tranche.PaymentRecordId, Status = "Created",
                BeneficiaryNote = $"Giải ngân đợt {tranche.TrancheNo} lô {batch.BatchCode}", CreatedAt = now, UpdatedAt = now,
            };
            db.PaymentInstructions.Add(instruction);
            tranche.Status = "Released";
            tranche.ReleasedAt = now;
            tranche.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("disbursement_tranche", tranche.PaymentRecordId, "release", new { status = "Requested" },
                new { tranche.Status, batch.BatchCode, tranche.TrancheNo, releasedAt = now, InstructionId = instruction.PaymentRecordId }, now, ct);
            await audit.WriteAsync("payment_instruction", instruction.PaymentRecordId, "create", null,
                new { type = "Disbursement", amount = (long)instruction.Amount, TrancheId = tranche.PaymentRecordId, PayoutAccountId = payout.UserRecordId }, now, ct);
            notify = (batch.OperatorId, batch.BatchCode, tranche.TrancheNo, tranche.PlannedAmount);
            return (await DescribeAsync([batch], null, ct)).Single(t => t.TrancheId == tranche.PaymentRecordId);
        }, ct);

        if (emailNotifier is not null && notify is { } n)
            await emailNotifier.NotifyTrancheDecisionAsync(n.OperatorId, n.BatchCode, n.TrancheNo, n.PlannedAmount, "Released", null, null, ct);
        return response;
    }

    /// <summary>Yêu cầu giải trình (TL-03 §6.4): Requested → NeedsExplanation, hạn 72 giờ. Người nuôi xin lại sau khi bổ sung.</summary>
    public Task<TrancheResponse> RequestExplanationAsync(long trancheId, string reason, CancellationToken ct)
        => DecideAsync(trancheId, ["Requested"], "NeedsExplanation", "need_explanation", reason, ct);

    /// <summary>Dừng chi đợt này (TL-03 §6.4, không giải trình được).</summary>
    public Task<TrancheResponse> BlockAsync(long trancheId, string reason, CancellationToken ct)
        => DecideAsync(trancheId, ["Requested", "NeedsExplanation"], "Blocked", "block", reason, ct);

    private async Task<TrancheResponse> DecideAsync(long trancheId, string[] from, string to, string action, string reason, CancellationToken ct)
    {
        (long OperatorId, string BatchCode, byte TrancheNo, decimal PlannedAmount, DateTimeOffset? Deadline)? notify = null;
        var response = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (batch, tranche) = await LoadTrancheAsync(trancheId, ct);
            if (!from.Contains(tranche.Status))
                throw new BusinessRuleException("tranche.invalid_transition", $"Đợt đang ở trạng thái {tranche.Status}, không chuyển sang {to} được.");
            var now = Now();
            var before = new { tranche.Status };
            tranche.Status = to;
            tranche.ExplanationDeadline = to == "NeedsExplanation" ? now.AddHours(ExplanationHours) : tranche.ExplanationDeadline;
            tranche.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("disbursement_tranche", tranche.PaymentRecordId, action, before,
                new { tranche.Status, batch.BatchCode, tranche.TrancheNo, reason = reason.Trim(), tranche.ExplanationDeadline }, now, ct);
            notify = (batch.OperatorId, batch.BatchCode, tranche.TrancheNo, tranche.PlannedAmount, tranche.ExplanationDeadline);
            return (await DescribeAsync([batch], null, ct)).Single(t => t.TrancheId == tranche.PaymentRecordId);
        }, ct);

        if (emailNotifier is not null && notify is { } n)
            await emailNotifier.NotifyTrancheDecisionAsync(n.OperatorId, n.BatchCode, n.TrancheNo, n.PlannedAmount, to, reason.Trim(), n.Deadline, ct);
        return response;
    }

    // ---------- Điều kiện mốc ----------

    /// <summary>Lý do đợt chưa xin / chưa duyệt được; null khi đạt.</summary>
    private async Task<string?> GateAsync(Batch batch, DisbursementTranche tranche, DateTimeOffset now, CancellationToken ct, bool ignoreStatus = false)
    {
        if (!ignoreStatus && tranche.Status is not ("Planned" or "NeedsExplanation"))
            return tranche.Status switch
            {
                "Requested" => "Đợt này đang chờ quản trị viên duyệt.",
                "Released" => "Đợt này đã được giải ngân.",
                "Blocked" => "Đợt này đã bị dừng chi.",
                _ => $"Đợt đang ở trạng thái {tranche.Status}.",
            };
        var previous = batch.DisbursementTranches
            .Where(t => t.TrancheNo < tranche.TrancheNo)
            .OrderByDescending(t => t.TrancheNo)
            .FirstOrDefault();
        var earlierUnreleased = batch.DisbursementTranches
            .Where(t => t.TrancheNo < tranche.TrancheNo && t.Status != "Released")
            .OrderBy(t => t.TrancheNo)
            .FirstOrDefault();
        if (tranche.MilestoneKind is { } kind)
        {
            if (earlierUnreleased is not null)
                return $"Mốc {earlierUnreleased.TrancheNo} chưa được giải ngân.";
            return await MilestoneGateAsync(batch, tranche, kind, previous, now, ct);
        }
        if (batch is { BatchMode: "P", HasHolding: true } && batch.IsCreditA1())
            return "Mốc giải ngân không hợp lệ cho lô P nuôi hộp (thiếu loại mốc).";
        if (!DisbursableBatchStatuses.Contains(batch.Status))
            return "Lô không còn ở giai đoạn giải ngân.";
        if (earlierUnreleased is not null)
            return $"Đợt {earlierUnreleased.TrancheNo} chưa được giải ngân.";
        if (tranche.PlannedDate is not { } planned)
            return "Chưa xác định ngày giải ngân (chờ mốc thực tế của lô).";
        if (planned > DateOnly.FromDateTime(now.ToOffset(Vietnam).DateTime))
            return $"Chưa tới ngày dự kiến {planned:dd/MM/yyyy}.";
        if (tranche.TrancheNo == 1)
            return FundingReadiness.ReadyAt(batch) is { } ready && ready <= now
                ? null
                : "Lô chưa chốt đủ vốn hoặc còn hợp đồng chưa đủ hai chữ ký.";

        var fallbackStocked = batch.HasHolding
            ? await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: batch.IsCreditA1(), ct)
              ?? (batch.IsCreditA1() ? null : batch.StockedAt)
            : batch.StockedAt;
        if (fallbackStocked is null)
            return "Chưa có bằng chứng thả giống (lô chưa ghi nhận thả giống).";
        var since = previous?.ReleasedAt ?? fallbackStocked;
        var evidence = await db.Evidences.AsNoTracking().Where(e => e.BatchId == batch.BatchId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Passed = g.Count(e => (e.ReviewStatus == "Accepted" || e.ReviewStatus == "Watch") && e.CapturedAt >= since),
                Flagged = g.Count(e => e.ReviewStatus == "Flagged"),
            })
            .SingleOrDefaultAsync(ct);
        if (evidence is null || evidence.Passed == 0)
            return "Chưa có bằng chứng nuôi đạt yêu cầu kể từ đợt trước.";
        if (evidence.Flagged > 0)
            return $"Còn {evidence.Flagged} bằng chứng bị gắn cờ, chờ kiểm định viên thẩm định.";
        if (tranche.TrancheNo >= 3 && batch.ExpectedHarvestDate is null)
            return "Chưa khai báo kế hoạch thu hoạch (ngày dự kiến).";
        return null;
    }

    private static readonly string[] MilestoneBatchStatuses = ["Sourcing", "InProduction", "Harvesting", "Selling"];

    /// <summary>
    /// Cổng bằng chứng của mốc giải ngân theo BR v1.5 (BR-144, BR-145, BR-233). Mốc nhận cua: đủ phiếu nhận hàng cho số con được cấp vốn,
    /// lô có lưu nuôi thì mọi con đủ ảnh thả cua. Mốc giữa vụ: nhật ký chăm sóc đủ từng ngày, mỗi hộp đang nuôi có ảnh thiết bị hoặc ảnh bằng chứng
    /// trong 7 ngày, và có biên bản thăm trại của Nhân viên kiểm phẩm. Mốc quyết toán chỉ chi khi quyết toán.
    /// </summary>
    private async Task<string?> MilestoneGateAsync(Batch batch, DisbursementTranche tranche, string kind, DisbursementTranche? previous,
        DateTimeOffset now, CancellationToken ct)
    {
        if (batch.BatchMode != "P") return "Chỉ lô P giải ngân Chi phí chuẩn theo mốc (BR-144).";
        if (batch.LiquidationStartedAt is not null) return "Lô đang thanh lý sớm: các mốc chưa giải ngân đã dừng (BR-210).";
        if (!MilestoneBatchStatuses.Contains(batch.Status)) return "Lô không còn ở giai đoạn giải ngân theo mốc.";
        var strictCreditA1 = batch.HasHolding && batch.IsCreditA1();
        if (strictCreditA1 && kind == "Custom")
            return "Kế hoạch mốc tuỳ chỉnh trước nghiệm thu không được phép mở chi trên lô P nuôi hộp (BL-02).";
        if (strictCreditA1 && kind != "Receipt")
        {
            var unreleasedReceipt = batch.DisbursementTranches
                .FirstOrDefault(t => t.MilestoneKind == "Receipt" && t.Status != "Released");
            if (unreleasedReceipt is not null)
                return $"Mốc {unreleasedReceipt.TrancheNo} (nhận cua) chưa được giải ngân.";
        }
        switch (kind)
        {
            case "Receipt":
            {
                var (blocked, _) = await EvaluateReceiptGateAsync(batch, tranche, now, ct);
                return blocked;
            }
            case "MidCycle":
            {
                var stocked = batch.HasHolding
                    ? (strictCreditA1
                        ? await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: true, ct)
                        : await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: false, ct) ?? batch.StockedAt)
                    : batch.StockedAt;
                if (stocked is not { } t0)
                    return "Lô chưa có lượt thả cua hợp lệ vào hộp (không tính lượt tạm đã trả).";

                DateTimeOffset? eligibleAt = null;
                if (strictCreditA1)
                {
                    if (batch.CycleDays <= 0)
                        return "Thiếu thông tin số ngày chu kỳ nuôi để xét điều kiện giữa vụ.";
                    eligibleAt = HoldingStartPolicy.ComputeMidCycleEligibleAt(t0, batch.CycleDays)!.Value;
                    if (now < eligibleAt.Value)
                        return $"Chưa đủ nửa chu kỳ nuôi; có thể kiểm giữa vụ và xét mốc 2 từ {eligibleAt.Value.ToOffset(Vietnam):HH:mm 'ngày' dd/MM/yyyy}.";
                }

                var aliveInBatch = await db.CrabUnits.CountAsync(c =>
                    c.BatchId == batch.BatchId &&
                    c.InventoryStatus != "PendingVerification" &&
                    c.InventoryStatus != "Dead" &&
                    c.InventoryStatus != "Destroyed" &&
                    c.InventoryStatus != "Returned", ct);
                if (batch.HasHolding && aliveInBatch == 0)
                    return "Không còn con cua sống nào đang lưu nuôi trong Lô; cần xử lý sự cố thay vì giải ngân giữa vụ.";

                var from = DateOnly.FromDateTime(t0.ToOffset(Vietnam).DateTime);
                var until = DateOnly.FromDateTime(now.ToOffset(Vietnam).DateTime).AddDays(-1);
                if (until >= from)
                {
                    var logged = await db.ProductionLogs.Where(l => l.BatchId == batch.BatchId && l.Source == "Manual" && l.LogDate >= from && l.LogDate <= until)
                        .Select(l => l.LogDate).Distinct().CountAsync(ct);
                    var expected = until.DayNumber - from.DayNumber + 1;
                    if (logged < expected) return $"Thiếu {expected - logged} ngày nhật ký chăm sóc tới mốc (BR-145).";
                }
                var since = now.AddDays(-7);
                var bare = await db.BoxAssignments.CountAsync(a => a.BatchId == batch.BatchId && a.LeftAt == null &&
                    !db.DeviceImages.Any(i => i.SlotId == a.SlotId
                        && (i.BatchId == null || i.BatchId == batch.BatchId)
                        && i.CrabDetected != false
                        && i.CapturedAt >= a.AssignedAt
                        && i.CapturedAt >= since) &&
                    !db.Evidences.Any(e => e.SlotId == a.SlotId
                        && e.BatchId == batch.BatchId
                        && (e.ReviewStatus == "Accepted" || e.ReviewStatus == "Watch")
                        && e.EvidenceKind != "ScaleTicket"
                        && e.EvidenceKind != "Mortality"
                        && (e.BoxAssignmentId == null || e.BoxAssignmentId == a.InventoryRecordId)
                        && (e.CapturedAt == null || e.CapturedAt >= a.AssignedAt)
                        && e.CapturedAt >= since), ct);
                if (bare > 0) return $"Còn {bare} hộp chưa có ảnh thiết bị hoặc ảnh bằng chứng hợp lệ trong 7 ngày qua (BR-145).";

                if (await db.Evidences.AnyAsync(e => e.BatchId == batch.BatchId && e.ReviewStatus == "Flagged", ct))
                    return "Lô đang có bằng chứng bị gắn cờ chờ Kiểm định viên xử lý trước khi giải ngân giữa vụ.";

                var visitedAfter = previous?.ReleasedAt ?? t0;
                if (eligibleAt is { } ea && ea > visitedAfter)
                    visitedAfter = ea;

                var latestAnomaly = await db.SiteVisitReports.AsNoTracking()
                    .Where(r => r.BatchId == batch.BatchId
                        && (r.VisitPurpose == "MidCycle" || (r.VisitPurpose == null && r.SiteVisitReceiptId == null))
                        && (r.VisitOutcome == "Anomaly" || r.CrabsSeen == 0))
                    .MaxAsync(r => (DateTimeOffset?)r.VisitedAt, ct);

                var validVisitAt = await db.SiteVisitReports.AsNoTracking()
                    .Where(r => r.BatchId == batch.BatchId
                        && (r.VisitPurpose == "MidCycle" || (r.VisitPurpose == null && r.SiteVisitReceiptId == null))
                        && (r.VisitOutcome == null || r.VisitOutcome == "Normal")
                        && r.CrabsSeen > 0
                        && r.VisitedAt >= visitedAfter
                        && r.CreatedAt >= visitedAfter)
                    .MaxAsync(r => (DateTimeOffset?)r.VisitedAt, ct);
                if (validVisitAt is null)
                    return "Chưa có biên bản thăm trại giữa vụ hợp lệ của Nhân viên kiểm phẩm được phân ngẫu nhiên (BR-233).";
                if (latestAnomaly is { } anomAt && anomAt >= validVisitAt.Value)
                    return "Biên bản thăm trại gần nhất ghi nhận bất thường (0 con); cần kiểm tra và lập lại biên bản đạt trước khi mở mốc giữa vụ.";
                return null;
            }
            case "Settlement":
                return "Mốc này giải ngân khi quyết toán (BR-145, BR-207).";
            default:
                return tranche.PlannedDate is { } planned && planned > DateOnly.FromDateTime(now.ToOffset(Vietnam).DateTime)
                    ? $"Chưa tới ngày dự kiến {planned:dd/MM/yyyy}." : null;
        }
    }

    // ---------- Dùng chung ----------

    private static Task<List<Batch>> LoadAsync(IQueryable<Batch> batches, CancellationToken ct) => batches
        .Include(b => b.Operator)
        .Include(b => b.BatchAccount)
        .Include(b => b.DisbursementTranches)
        .Include(b => b.Contributions).ThenInclude(c => c.InvestmentContract)
        .Where(b => b.DisbursementTranches.Any())
        .AsSplitQuery()
        .OrderBy(b => b.BatchCode)
        .ToListAsync(ct);

    private async Task<(Batch Batch, DisbursementTranche Tranche)> LoadTrancheAsync(long trancheId, CancellationToken ct)
    {
        var batch = (await LoadAsync(db.Batches.Where(b => b.DisbursementTranches.Any(t => t.PaymentRecordId == trancheId)), ct)).SingleOrDefault()
                    ?? throw new NotFoundException("tranche.not_found", "Không tìm thấy đợt giải ngân.");
        return (batch, batch.DisbursementTranches.Single(t => t.PaymentRecordId == trancheId));
    }

    private async Task<(string? BlockedReason, ReceiptMilestoneSummary Summary)> EvaluateReceiptGateAsync(
        Batch batch, DisbursementTranche tranche, DateTimeOffset now, CancellationToken ct)
    {
        var openReceipts = await db.GoodsReceipts.CountAsync(r =>
            r.BatchId == batch.BatchId &&
            (r.Status == "Inspecting" || r.Status == "PendingVerification" || r.Status == "Flagged"), ct);

        var funded = batch.FundedQuantity ?? batch.SeedQuantity;

        // A: mã cua đã nghiệm thu chính thức trên các phiếu Completed (bao gồm cua đã chết sau khi nhận).
        var acceptedIds = await db.CrabUnits.AsNoTracking()
            .Where(c => c.BatchId == batch.BatchId
                && c.ReplacesCrabUnitId == null
                && c.InventoryStatus != "PendingVerification"
                && c.InventoryStatus != "Returned"
                && (c.GoodsReceiptId == null || db.GoodsReceipts.Any(r => r.SupplyRecordId == c.GoodsReceiptId && r.Status == "Completed")))
            .Select(c => c.CrabUnitId)
            .Distinct()
            .ToListAsync(ct);

        var stockPhotoSet = new HashSet<long>();
        var approvedExceptionSet = new HashSet<long>();
        var pendingExceptionCount = 0;

        if (batch.HasHolding && acceptedIds.Count > 0)
        {
            // B: mã thuộc A có ảnh thả ban đầu (Stock) hợp lệ (không bị gắn cờ/bác bỏ, đúng mục đích Stocking/Restock và đúng lượt ở hộp nếu là ảnh thiết bị).
            var stockIds = await db.BoxAssignments.AsNoTracking()
                .Where(a => a.BatchId == batch.BatchId
                    && acceptedIds.Contains(a.CrabUnitId)
                    && a.Reason == "Stock"
                    && a.LeaveReason != "Returned"
                    && a.EvidenceId != null
                    && db.Evidences.Any(e => e.EvidenceRecordId == a.EvidenceId
                        && e.BatchId == batch.BatchId
                        && (e.ReviewStatus == "Accepted" || e.ReviewStatus == "Watch")
                        && (e.EvidenceKind == null || e.EvidenceKind == "Stocking" || e.EvidenceKind == "Restock")
                        && (e.BoxAssignmentId == null || e.BoxAssignmentId == a.InventoryRecordId)
                        && (e.Source != "FarmApi" || (e.CapturedAt != null && e.CapturedAt >= a.AssignedAt && (a.LeftAt == null || e.CapturedAt < a.LeftAt)))))
                .Select(a => a.CrabUnitId)
                .Distinct()
                .ToListAsync(ct);
            stockPhotoSet = [.. stockIds];

            // C: mã thuộc A \ B có hồ sơ ngoại lệ chết thiếu ảnh thả đã được Admin duyệt (không đếm trùng với B).
            var exRows = await db.IntakeExceptions.AsNoTracking()
                .Where(e => e.BatchId == batch.BatchId && acceptedIds.Contains(e.CrabUnitId))
                .Select(e => new { e.CrabUnitId, e.ReviewStatus })
                .ToListAsync(ct);
            foreach (var ex in exRows)
            {
                if (stockPhotoSet.Contains(ex.CrabUnitId)) continue;
                if (ex.ReviewStatus == "Approved") approvedExceptionSet.Add(ex.CrabUnitId);
                else if (ex.ReviewStatus == "PendingReview") pendingExceptionCount++;
            }
        }

        var missingCount = batch.HasHolding
            ? Math.Max(0, funded - stockPhotoSet.Count - approvedExceptionSet.Count)
            : 0;

        // Tổng hợp công nợ vựa của Lô cho màn Admin trước khi duyệt mốc 1.
        var payables = await db.SupplierPayables.AsNoTracking()
            .Where(p => p.BatchId == batch.BatchId)
            .ToListAsync(ct);
        var byVendor = new List<SupplierPayableTotalByVendor>();
        var totalReductionVnd = 0L;
        if (payables.Count > 0)
        {
            var payableIds = payables.Select(p => p.SupplyRecordId).ToList();
            var supIds = payables.Select(p => p.SupplierPartyId).Distinct().ToList();
            var supNames = await db.Parties.AsNoTracking().Where(p => supIds.Contains(p.PartyId))
                .ToDictionaryAsync(p => p.PartyId, p => p.LegalName, ct);
            var paidRows = await db.SupplierPayments.AsNoTracking()
                .Where(p => payableIds.Contains(p.ParentSupplyRecordId) && p.ReviewStatus == "Verified")
                .Select(p => new { p.ParentSupplyRecordId, p.AmountVnd })
                .ToListAsync(ct);
            var adjRows = await db.PayableAdjustments.AsNoTracking()
                .Where(a => payableIds.Contains(a.ParentSupplyRecordId) && a.ReviewStatus == "Approved")
                .Select(a => new { a.ParentSupplyRecordId, a.AdjustmentKind, a.AmountVnd })
                .ToListAsync(ct);
            totalReductionVnd = (long)adjRows.Where(a => a.AdjustmentKind == "CreditNoteReduction").Sum(a => a.AmountVnd ?? 0m);

            byVendor = payables.GroupBy(p => p.SupplierPartyId).Select(g =>
            {
                var principal = (long)g.Sum(x => x.PrincipalAmountVnd);
                var rem = g.Sum(x =>
                {
                    var pPrin = (long)x.PrincipalAmountVnd;
                    var pVerified = (long)paidRows.Where(r => r.ParentSupplyRecordId == x.SupplyRecordId).Sum(r => r.AmountVnd ?? 0m);
                    var pRev = (long)adjRows.Where(r => r.ParentSupplyRecordId == x.SupplyRecordId && r.AdjustmentKind == "PaymentReversal").Sum(r => r.AmountVnd ?? 0m);
                    var pRed = (long)adjRows.Where(r => r.ParentSupplyRecordId == x.SupplyRecordId && r.AdjustmentKind == "CreditNoteReduction").Sum(r => r.AmountVnd ?? 0m);
                    return Math.Max(0L, Math.Max(0L, pPrin - pRed) - Math.Max(0L, pVerified - pRev));
                });
                return new SupplierPayableTotalByVendor(g.Key, supNames.GetValueOrDefault(g.Key, $"#{g.Key}"), principal, rem);
            }).OrderBy(x => x.SupplierName).ToList();
        }
        var totalPayableVnd = byVendor.Sum(v => v.PrincipalVnd);
        var netPayableVnd = Math.Max(0L, totalPayableVnd - totalReductionVnd);
        var (seedBudgetVnd, isIntakeComplete) = await CrabShare.Api.Features.Sourcing.SupplierPayableService.ComputeBatchSeedBudgetAsync(db, batch, ct);
        var operatorOverageVnd = Math.Max(0L, netPayableVnd - seedBudgetVnd);
        var underBudgetVnd = isIntakeComplete ? Math.Max(0L, seedBudgetVnd - netPayableVnd) : 0L;
        var plannedRemainingAfterSeedVnd = Math.Max(0L, (long)tranche.PlannedAmount - seedBudgetVnd);
        var opsPartVnd = batch.IsSingleSupplierV2()
            ? plannedRemainingAfterSeedVnd
            : Math.Max(0L, (long)tranche.PlannedAmount - totalPayableVnd);

        var summary = new ReceiptMilestoneSummary(
            funded,
            acceptedIds.Count,
            stockPhotoSet.Count,
            approvedExceptionSet.Count,
            pendingExceptionCount,
            missingCount,
            openReceipts,
            totalPayableVnd,
            opsPartVnd,
            byVendor,
            seedBudgetVnd,
            netPayableVnd,
            operatorOverageVnd,
            underBudgetVnd,
            plannedRemainingAfterSeedVnd,
            !isIntakeComplete);

        if (batch.IsSingleSupplierV2() && (batch.FundedQuantity is not > 0))
            return ("Lô chưa chốt số con được cấp vốn hợp lệ để xét giải ngân.", summary);

        if (openReceipts > 0)
            return ("Còn phiếu nhận hàng đang kiểm đầu vào hoặc chờ duyệt từ xa.", summary);

        if (batch.IsSingleSupplierV2())
        {
            var blockingPo = await db.ProcurementOrders.AsNoTracking()
                .Where(p => p.BatchId == batch.BatchId && p.Status != "Cancelled")
                .Select(p => new { p.ShortageIncidentStatus, p.ReplacementDueAt, p.LateDeliveryDueAt })
                .ToListAsync(ct);
            if (blockingPo.Any(p =>
                p.ShortageIncidentStatus is "InfeasibleEscalated" or "Overdue" ||
                (p.ShortageIncidentStatus == "WithinWindow" && p.ReplacementDueAt is { } rd && now > rd) ||
                (p.ShortageIncidentStatus == "AdminLateApproved" && (p.LateDeliveryDueAt is null || now > p.LateDeliveryDueAt))))
                return ("Đơn mua nguồn đang có sự cố thiếu hàng hoặc quá hạn giao bù chưa được xử lý.", summary);
        }

        if (batch.IsSingleSupplierV2() && acceptedIds.Count > funded)
            return ($"Số con nghiệm thu ({acceptedIds.Count}) vượt số được cấp vốn ({funded}); cần đối soát trước khi giải ngân.", summary);
        if (acceptedIds.Count < funded)
            return ($"Mới nhận {acceptedIds.Count}/{funded} con được cấp vốn (BR-145).", summary);

        if (batch.HasHolding)
        {
            if (stockPhotoSet.Count == 0)
                return ("Chưa có lượt thả cua hợp lệ nào kèm ảnh vào hộp nuôi; cần xử lý sự cố thay vì mở mốc bằng hồ sơ chết.", summary);

            var aliveInBatch = await db.CrabUnits.CountAsync(c =>
                c.BatchId == batch.BatchId &&
                c.InventoryStatus != "Dead" &&
                c.InventoryStatus != "Destroyed" &&
                c.InventoryStatus != "Returned", ct);
            if (aliveInBatch == 0)
                return ("Không còn con cua sống nào đang lưu nuôi; chuyển luồng xử lý sự cố, không mở mốc bằng ngoại lệ.", summary);

            if (missingCount > 0)
            {
                var pendingNote = pendingExceptionCount > 0 ? $" (trong đó {pendingExceptionCount} hồ sơ ngoại lệ đang chờ Admin duyệt)" : "";
                return ($"Còn {missingCount} con chưa có ảnh thả cua hoặc ngoại lệ được duyệt{pendingNote} (BR-145).", summary);
            }
        }

        return (null, summary);
    }

    private async Task<IReadOnlyList<TrancheResponse>> DescribeAsync(IEnumerable<Batch> batches, string[]? onlyStatuses, CancellationToken ct)
    {
        var list = batches.ToList();
        var trancheIds = list.SelectMany(b => b.DisbursementTranches).Select(t => t.PaymentRecordId).ToList();
        var instructions = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.TrancheId != null && trancheIds.Contains(i.TrancheId.Value))
            .Select(i => new { i.TrancheId, InstructionId = i.PaymentRecordId, i.Status })
            .ToListAsync(ct);
        var now = clock.GetUtcNow();
        var rows = new List<TrancheResponse>();
        foreach (var batch in list)
        {
            var authoritativeT0 = batch.HasHolding
                ? await HoldingStartPolicy.GetAuthoritativeStockedAtAsync(db, batch.BatchId, officialOnly: batch.IsCreditA1(), ct)
                  ?? (batch.IsCreditA1() ? null : batch.StockedAt)
                : batch.StockedAt;
            var midCycleEligibleAt = HoldingStartPolicy.ComputeMidCycleEligibleAt(authoritativeT0, batch.CycleDays);
            foreach (var t in batch.DisbursementTranches.OrderBy(t => t.TrancheNo))
            {
                if (onlyStatuses is not null && !onlyStatuses.Contains(t.Status)) continue;
                var reason = await GateAsync(batch, t, now, ct);
                ReceiptMilestoneSummary? receiptSummary = null;
                if (t.MilestoneKind == "Receipt")
                    (_, receiptSummary) = await EvaluateReceiptGateAsync(batch, t, now, ct);
                var instruction = instructions.Where(i => i.TrancheId == t.PaymentRecordId).MaxBy(i => i.InstructionId);
                rows.Add(new TrancheResponse(
                    t.PaymentRecordId, batch.BatchCode, batch.Title, batch.Operator.LegalName, t.TrancheNo, (long)t.PlannedAmount, t.PlannedDate,
                    t.UnlockCondition, t.Status, t.RequestedAt, t.ExplanationDeadline, t.ReleasedAt,
                    reason is null, reason, instruction?.InstructionId, instruction?.Status, receiptSummary,
                    t.MilestoneKind, t.MilestoneName, authoritativeT0, midCycleEligibleAt));
            }
        }
        return rows;
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}
