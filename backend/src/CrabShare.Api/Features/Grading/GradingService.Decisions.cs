using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Grading;

public sealed partial class GradingService
{
    /// <summary>
    /// Nhân viên kiểm phẩm duyệt hạng cuối sau kiểm cảm quan (BR-154, BR-155). Size lấy từ cân; hạng cuối chỉ được bằng hoặc thấp hơn
    /// hạng đề xuất từ số đo, hạ hạng phải ghi lý do. Ngoài quy cách hoặc mức C dưới ngưỡng là dưới chuẩn (BR-158).
    /// </summary>
    public async Task<GradeDecisionResponse> ApproveAsync(string decisionNo, ApproveDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var selling = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (d, batch) = await LoadCurrentAsync(decisionNo, ct);
            await RequireFinalDeciderAsync(d, ct);
            if (d.Status is not ("Draft" or "Hold"))
                throw new BusinessRuleException("grading.not_pending", "Chỉ duyệt quyết định đang chờ (Draft hoặc Hold).");
            var reasons = HoldReasons.Parse(d.HoldReasons);
            if (reasons.Contains(HoldReasons.CaliperRequired))
                throw new BusinessRuleException("grading.caliper_required", "Cần đo chiều dài mai bằng thước kẹp trước khi duyệt (BR-226).");
            var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == d.CrabUnitId, ct);
            if (crab.InventoryStatus is not ("Received" or "Holding"))
                throw new BusinessRuleException("grading.crab_closed", "Con cua không còn chờ phân hạng.");
            string final;
            if (GradeLabels.Normalize(d.ProposedGrade) is { } proposed)
            {
                final = req.FinalGrade ?? proposed;
                if (GradeLabels.GradeRank(final) > GradeLabels.GradeRank(proposed))
                    throw new BusinessRuleException("grading.upgrade_not_allowed", "Hạng cuối không được cao hơn hạng đề xuất từ số đo; muốn đổi thì đo lại.");
                if (final != proposed && string.IsNullOrWhiteSpace(req.Reason))
                    throw new BusinessRuleException("grading.reason_required", "Hạ hạng so với đề xuất phải ghi lý do.");
            }
            else
                final = req.FinalGrade ?? throw new BusinessRuleException("grading.final_grade_required",
                    "Chưa có hạng đề xuất từ số đo; Nhân viên kiểm phẩm chọn hạng cuối sau kiểm cảm quan.");

            var now = clock.GetUtcNow();
            var previous = d.Status;
            var size = d.ProposedSize!;
            var roe = ValidateRoeForGrade(batch.CrabType, Clean(req.RoeAssessment), final);
            var inspection = Inspection(batch, crab, d, "Accepted", CombineSensory(roe, req.SensoryNote), null, now);
            db.QcInspections.Add(inspection);
            await db.SaveChangesAsync(ct);
            await ApplyFinalAsync(d, batch, size, final, ct);
            d.Status = "Approved";
            d.LiveStatus = "Alive";
            d.FoodSafety = "Pass";
            d.RoeAssessment = roe;
            d.SensoryNote = Clean(req.SensoryNote);
            d.Reason = Clean(req.Reason);
            d.DecidedBy = me.UserId;
            d.DecidedAt = d.UpdatedAt = now;
            d.QcInspectionId = inspection.QcRecordId;
            crab.InventoryStatus = "Graded";
            crab.UpdatedAt = now;
            // Quyết định 4A: Lô lưu nuôi giữ con cua ở hộp gốc tới khi nó rời trại; Lô khác trả hộp như cũ.
            if (!BoxLinks.KeptAfterGrading(batch)) await LeaveBoxAsync(crab, "Harvested", now, ct);
            db.InventoryEvents.Add(Event(crab, "Graded", now, $"{size} {final}"));
            await db.SaveChangesAsync(ct);
            if (reasons.Contains(HoldReasons.QcHold))
                await qc.CompleteAsync(QcAssignmentKinds.SecondReview, "CrabUnit", crab.CrabUnitId, ct);
            if (batch.BatchMode != "X") await hooks.OnApprovedAsync(d, ct);
            await audit.WriteAsync("grade_decision", d.GradeDecisionId, "approve", new { status = previous, d.ProposedSize, d.ProposedGrade },
                new { d.Status, d.FinalSize, d.FinalGrade, d.RoeAssessment, d.SpecId, d.IsSubstandard, d.Reason }, ct);
            if (batch.Status == "Liquidating")
            {
                await TryFinalizeLiquidatingQcAsync(batch, now, ct);
                return ((long OperatorId, string BatchCode)?)null;
            }
            return await TryStartSellingAsync(batch, now, ct) ? (batch.OperatorId, batch.BatchCode) : ((long OperatorId, string BatchCode)?)null;
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier is not null && selling is { } s)
            await emailNotifier.NotifyBatchStartedSellingAsync(s.OperatorId, s.BatchCode, ct);
        return await DecisionAsync(decisionNo, ct);
    }

    /// <summary>
    /// Loại bỏ (BR-156): cua chết, yếu nặng hoặc không an toàn thực phẩm có quyết định Rejected, ảnh chụp trong app và lý do; cua bị tiêu huỷ,
    /// không bán ở bất kỳ giá nào. Loại cua đã duyệt tạo phiên bản quyết định mới (BR-157).
    /// </summary>
    public async Task<GradeDecisionResponse> RejectAsync(string decisionNo, RejectDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        if (req.LiveStatus == "Alive" && req.FoodSafety == "Pass")
            throw new BusinessRuleException("grading.reject_reason_invalid", "Chỉ loại bỏ cua chết, yếu nặng hoặc không an toàn thực phẩm (BR-156).");
        string resultNo = decisionNo;
        var selling = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (d, batch) = await LoadCurrentAsync(decisionNo, ct);
            if (d.Status is "Draft" or "Hold") await RequireFinalDeciderAsync(d, ct);
            else if (d.Status == "Approved")
            {
                await RequireReviserAsync(d, ct);
                if (await hooks.HasOpenClaimAsync(d.CrabUnitId, ct))
                    throw new BusinessRuleException("grading.claim_open", "Cua thuộc đơn đang có khiếu nại; chờ xử lý khiếu nại (BR-157).");
            }
            else throw new BusinessRuleException("grading.not_pending", "Quyết định này không loại được nữa.");
            var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == d.CrabUnitId, ct);
            if (crab.InventoryStatus is "Shipped" or "Delivered" or "Sold" or "Destroyed" or "Dead" or "Returned" or "Lost")
                throw new BusinessRuleException("grading.crab_closed", "Con cua đã ra khỏi tồn.");
            var photo = await StorePhotoAsync(req.Photo!, ct);
            var now = clock.GetUtcNow();
            var inspection = Inspection(batch, crab, d, "Rejected", null, req.Reason.Trim(), now);
            inspection.Alive = req.LiveStatus != "Dead";
            inspection.Healthy = req.LiveStatus == "Alive";
            inspection.FoodSafe = req.FoodSafety == "Pass";
            db.QcInspections.Add(inspection);
            await db.SaveChangesAsync(ct);
            var target = d;
            GradeDecision? previous = null;
            if (d.Status == "Approved")
            {
                previous = d;
                target = await NewVersionAsync(d, now, ct);
            }
            target.Status = "Rejected";
            target.FinalSize = target.FinalGrade = null;
            target.SpecId = null;
            target.IsSubstandard = false;
            target.LiveStatus = req.LiveStatus;
            target.FoodSafety = req.FoodSafety;
            target.Reason = req.Reason.Trim();
            target.PhotoUri = photo.Uri;
            target.PhotoSha256 = photo.Sha256;
            target.DecidedBy = me.UserId;
            target.DecidedAt = target.UpdatedAt = now;
            target.QcInspectionId = inspection.QcRecordId;
            crab.InventoryStatus = "Destroyed";
            crab.Condition = req.LiveStatus == "Dead" ? "Dead" : req.LiveStatus == "Weak" ? "Weak" : crab.Condition;
            crab.UpdatedAt = now;
            await LeaveBoxAsync(crab, "Destroyed", now, ct);
            db.InventoryEvents.Add(Event(crab, "Destroyed", now, req.Reason.Trim()));
            await db.SaveChangesAsync(ct);
            if (HoldReasons.Parse(d.HoldReasons).Contains(HoldReasons.QcHold))
                await qc.CompleteAsync(QcAssignmentKinds.SecondReview, "CrabUnit", crab.CrabUnitId, ct);
            if (batch.BatchMode != "X")
            {
                if (previous is not null) await hooks.OnRevisedAsync(previous, target, ct);
                await hooks.OnRejectedAsync(target, ct);
            }
            await audit.WriteAsync("grade_decision", target.GradeDecisionId, "reject", previous is null ? null : new { previous.DecisionNo, previous.FinalSize, previous.FinalGrade },
                new { target.Status, target.LiveStatus, target.FoodSafety, target.Reason, photo.Sha256 }, ct);
            resultNo = target.DecisionNo;
            if (batch.Status == "Liquidating")
            {
                await TryFinalizeLiquidatingQcAsync(batch, now, ct);
                return null;
            }
            if (await noStock.TryCloseAsync(batch, now, ct)) return null;
            return await TryStartSellingAsync(batch, now, ct) ? (batch.OperatorId, batch.BatchCode) : ((long OperatorId, string BatchCode)?)null;
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier is not null && selling is { } s)
            await emailNotifier.NotifyBatchStartedSellingAsync(s.OperatorId, s.BatchCode, ct);
        return await DecisionAsync(resultNo, ct);
    }

    /// <summary>Nhân viên kiểm phẩm giữ lại con cua để kiểm thêm; cần Nhân viên kiểm phẩm thứ hai (phân ngẫu nhiên) xác nhận (BR-017).</summary>
    public async Task<GradeDecisionResponse> HoldAsync(string decisionNo, HoldDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var held = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (d, batch) = await LoadCurrentAsync(decisionNo, ct);
            var reasons = HoldReasons.Parse(d.HoldReasons).ToList();
            if (reasons.Contains(HoldReasons.QcHold))
                throw new ConflictException("grading.already_held", "Quyết định đã được giữ lại.");
            await RequireDeciderAsync(d, ct);
            if (d.Status is not ("Draft" or "Hold"))
                throw new BusinessRuleException("grading.not_pending", "Chỉ giữ lại quyết định đang chờ.");
            // Người thứ hai không đo được: chuyển đi khi còn thiếu số đo thì không ai duyệt nổi (BR-226).
            if (reasons.Contains(HoldReasons.CaliperRequired))
                throw new BusinessRuleException("grading.caliper_required", "Đo chiều dài mai trước khi chuyển cho QC thứ hai.");
            var now = clock.GetUtcNow();
            reasons.Add(HoldReasons.QcHold);
            d.Status = "Hold";
            d.HoldReasons = HoldReasons.Join(reasons);
            d.HeldBy = me.UserId;
            d.HeldAt = d.UpdatedAt = now;
            d.Reason = req.Reason.Trim();
            await db.SaveChangesAsync(ct);
            var (assignment, created) = await qc.AssignWithStatusAsync(QcAssignmentKinds.SecondReview, d.BatchId, "CrabUnit", d.CrabUnitId, [me.UserId], ct);
            var crabCode = await db.CrabUnits.Where(c => c.CrabUnitId == d.CrabUnitId).Select(c => c.CrabCode).SingleAsync(ct);
            await audit.WriteAsync("grade_decision", d.GradeDecisionId, "hold", null, new { d.HoldReasons, d.Reason }, ct);
            return (assignment.QcUserId, batch.BatchCode, crabCode, created);
        }, ct, IsolationLevel.Serializable);
        if (emailNotifier is not null && held.created)
            await emailNotifier.NotifyQcAssignedAsync(held.QcUserId, QcAssignmentKinds.SecondReview, held.BatchCode,
                $"Quyết định {decisionNo} (cua {held.crabCode})", req.Reason.Trim(), ct);
        return await DecisionAsync(decisionNo, ct);
    }

    /// <summary>Nhân viên kiểm phẩm thứ hai xác nhận giữ lại (BR-017); sau đó chính người này duyệt hoặc loại.</summary>
    public async Task<GradeDecisionResponse> ConfirmHoldAsync(string decisionNo, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (d, _) = await LoadCurrentAsync(decisionNo, ct);
            if (!HoldReasons.Parse(d.HoldReasons).Contains(HoldReasons.QcHold) || d.Status != "Hold")
                throw new BusinessRuleException("grading.not_held", "Quyết định chưa được giữ lại.");
            if (d.SecondConfirmedAt is not null)
                throw new ConflictException("grading.hold_confirmed", "Giữ lại đã được xác nhận.");
            await RequireDeciderAsync(d, ct);
            if (HoldReasons.Parse(d.HoldReasons).Contains(HoldReasons.CaliperRequired))
                throw new BusinessRuleException("grading.caliper_required", "Còn thiếu chiều dài mai; chờ QC buổi cân bổ sung rồi mới xác nhận.");
            var now = clock.GetUtcNow();
            d.SecondQcId = me.UserId;
            d.SecondConfirmedAt = d.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("grade_decision", d.GradeDecisionId, "confirm_hold", null, new { d.SecondQcId, d.SecondConfirmedAt }, ct);
        }, ct, IsolationLevel.Serializable);
        return await DecisionAsync(decisionNo, ct);
    }

    /// <summary>
    /// Sửa quyết định đã duyệt (BR-157): tạo phiên bản quyết định mới kèm ảnh và lý do; quyết định cũ được giữ. Không sửa cua thuộc đơn
    /// đang có khiếu nại. Khoảng cân luôn tính từ số gram theo bộ quy tắc của quyết định, nên muốn đổi khoảng thì gửi số cân lại.
    /// Hạng không cao hơn hạng đề xuất từ số đo.
    /// </summary>
    public async Task<GradeDecisionResponse> ReviseAsync(string decisionNo, ReviseDecisionRequest req, CancellationToken ct)
    {
        BatchService.Validate(req);
        var photo = await StorePhotoAsync(req.Photo!, ct);
        string resultNo = decisionNo;
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var (d, batch) = await LoadCurrentAsync(decisionNo, ct);
            if (d.Status != "Approved")
                throw new BusinessRuleException("grading.not_approved", "Chỉ sửa quyết định đã duyệt.");
            await RequireReviserAsync(d, ct);
            if (await hooks.HasOpenClaimAsync(d.CrabUnitId, ct))
                throw new BusinessRuleException("grading.claim_open", "Cua thuộc đơn đang có khiếu nại; không đổi hạng (BR-157).");
            var crab = await db.CrabUnits.SingleAsync(c => c.CrabUnitId == d.CrabUnitId, ct);
            if (crab.InventoryStatus is not ("Graded" or "Allocated"))
                throw new BusinessRuleException("grading.crab_shipped", "Cua đã xuất kho hoặc ra khỏi tồn; không đổi hạng.");
            var measure = await RemeasureAsync(d, req, ct);
            if (req.FinalSize is { } sent && sent != measure.Size)
                throw new BusinessRuleException("grading.size_from_weight",
                    "Khoảng cân tính từ số gram. Muốn đổi khoảng thì cân lại con cua rồi ghi số mới.");
            if (measure.ProposedGrade is { } proposed && GradeLabels.GradeRank(req.FinalGrade) > GradeLabels.GradeRank(proposed))
                throw new BusinessRuleException("grading.upgrade_not_allowed", "Hạng cuối không được cao hơn hạng đề xuất từ số đo.");
            var roe = ValidateRoeForGrade(batch.CrabType, Clean(req.RoeAssessment) ?? d.RoeAssessment, req.FinalGrade);
            if (!measure.Changed && measure.Size == d.FinalSize && req.FinalGrade == d.FinalGrade && roe == d.RoeAssessment)
                throw new BusinessRuleException("grading.no_change", "Số đo, hạng cuối và phán quyết gạch không đổi.");

            var now = clock.GetUtcNow();
            var inspection = Inspection(batch, crab, d, "Accepted", CombineSensory(roe, $"Sửa hạng: {req.Reason.Trim()}"), null, now);
            inspection.WeightG = measure.WeightG;
            db.QcInspections.Add(inspection);
            await db.SaveChangesAsync(ct);
            var next = await NewVersionAsync(d, now, ct);
            if (measure.Changed)
            {
                next.WeightG = measure.WeightG;
                next.CarapaceLengthCm = measure.CarapaceLengthCm;
                next.CIndex = measure.CIndex;
                next.ProposedSize = measure.Size;
                next.ProposedCLevel = measure.ProposedCLevel;
                next.ProposedGrade = measure.ProposedGrade;
                RecordRemeasure(d, req, now);
            }
            await ApplyFinalAsync(next, batch, measure.Size, req.FinalGrade, ct);
            next.Status = "Approved";
            next.LiveStatus = "Alive";
            next.FoodSafety = "Pass";
            next.RoeAssessment = roe;
            next.Reason = req.Reason.Trim();
            next.PhotoUri = photo.Uri;
            next.PhotoSha256 = photo.Sha256;
            next.DecidedBy = me.UserId;
            next.DecidedAt = next.UpdatedAt = now;
            next.QcInspectionId = inspection.QcRecordId;
            var lowered = GradeLabels.GradeRank(req.FinalGrade) < GradeLabels.GradeRank(d.FinalGrade) ||
                          GradeLabels.SizeRank(measure.Size) < GradeLabels.SizeRank(d.FinalSize);
            var weights = measure.Changed ? $" ({d.WeightG:0.#} → {measure.WeightG:0.#} g)" : "";
            db.InventoryEvents.Add(Event(crab, lowered ? "Downgraded" : "Graded", now,
                $"{d.FinalSize} {d.FinalGrade} → {measure.Size} {req.FinalGrade}{weights}: {req.Reason.Trim()}"));
            await db.SaveChangesAsync(ct);
            if (batch.BatchMode != "X") await hooks.OnRevisedAsync(d, next, ct);
            await audit.WriteAsync("grade_decision", next.GradeDecisionId, "revise",
                new { d.DecisionNo, d.FinalSize, d.FinalGrade, d.RoeAssessment, d.SpecId, d.WeightG, d.CarapaceLengthCm },
                new { next.DecisionNo, next.FinalSize, next.FinalGrade, next.RoeAssessment, next.SpecId, next.IsSubstandard, next.Reason, next.WeightG,
                    next.CarapaceLengthCm, next.RuleSetId, photo.Sha256 }, ct);

            resultNo = next.DecisionNo;
        }, ct, IsolationLevel.Serializable);
        return await DecisionAsync(resultNo, ct);
    }

    private sealed record Remeasure(bool Changed, decimal WeightG, decimal? CarapaceLengthCm, decimal? CIndex, string Size,
        string? ProposedCLevel, string? ProposedGrade);

    /// <summary>
    /// Số đo dùng cho phiên bản sửa, theo đúng bộ quy tắc gắn với quyết định (kể cả bộ đã ngừng áp dụng cho Lô mới). Không cân lại thì
    /// giữ nguyên đề xuất cũ; cân lại thì tính lại khoảng cân và chỉ số C. Cảm quan không đổi theo số cân.
    /// </summary>
    private async Task<Remeasure> RemeasureAsync(GradeDecision d, ReviseDecisionRequest req, CancellationToken ct)
    {
        var rules = await db.GradeRuleSets.AsNoTracking().Include(s => s.Rules).SingleAsync(s => s.GradingRuleId == d.RuleSetId, ct);
        var weight = req.WeightG is { } w ? decimal.Round(w, 1) : d.WeightG;
        var length = req.CarapaceLengthCm is { } l ? decimal.Round(l, 2) : d.CarapaceLengthCm;
        if (weight is not { } grams)
            throw new BusinessRuleException("grading.weight_required", "Quyết định chưa có khối lượng; cần cân con cua.");
        if (weight == d.WeightG && length == d.CarapaceLengthCm)
            return new(false, grams, length, d.CIndex, GradeEngine.SizeOf(rules.Rules, grams), d.ProposedCLevel, d.ProposedGrade);
        var proposal = GradeEngine.Propose(rules.Rules, rules.NearThresholdPct,
            new GradeInput(grams, length, d.EdgeBandMm, null, null, true, 0m));
        if (proposal.HoldReasons.Contains(HoldReasons.CaliperRequired))
            throw new BusinessRuleException("grading.caliper_required", "Cần đo chiều dài mai bằng thước kẹp khi cân lại (BR-226).");
        return new(true, grams, length, proposal.CIndex, proposal.Size, proposal.CLevel, proposal.Grade ?? d.ProposedGrade);
    }

    /// <summary>Số cân lại ghi thành một bản đo mới của lượt đo gốc, không ghi đè số trước.</summary>
    private void RecordRemeasure(GradeDecision d, ReviseDecisionRequest req, DateTimeOffset now)
    {
        void Add(string metric, decimal? value, string unit, string method)
        {
            if (value is not { } v) return;
            db.MeasurementValues.Add(new MeasurementValue
            {
                MeasurementSessionId = d.MeasurementSessionId, Metric = metric, Value = decimal.Round(v, 2), Unit = unit, Method = method,
                RecordedBy = me.UserId, RecordedAt = now,
            });
        }
        Add("WeightG", req.WeightG, "g", "ManualScale");
        Add("CarapaceLengthCm", req.CarapaceLengthCm, "cm", "Caliper");
    }

    // ---------- Phần dùng chung ----------

    private async Task<(GradeDecision Decision, Batch Batch)> LoadCurrentAsync(string decisionNo, CancellationToken ct)
    {
        var d = await db.GradeDecisions.FromSqlInterpolated(
                    $"SELECT * FROM dbo.grade_decision WITH (UPDLOCK, HOLDLOCK) WHERE decision_no = {decisionNo}").SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("grading.decision_not_found", "Không tìm thấy quyết định phân hạng.");
        if (!d.IsCurrent)
            throw new ConflictException("grading.decision_not_current", "Quyết định này đã có phiên bản mới hơn.");
        await HarvestQcGate.RequireSettledAsync(db, d.CrabUnitId, MeasurementSessionService.UnderVerification, ct);
        var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_id = {d.BatchId}").SingleAsync(ct);
        return (d, batch);
    }

    /// <summary>Phiên bản mới của một quyết định đã chốt (BR-157): chép số đo và đề xuất, giữ quyết định cũ (bỏ cờ hiện hành).</summary>
    private async Task<GradeDecision> NewVersionAsync(GradeDecision d, DateTimeOffset now, CancellationToken ct)
    {
        d.IsCurrent = false;
        d.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        var next = new GradeDecision
        {
            DecisionNo = Codes.New("GD", 10), CrabUnitId = d.CrabUnitId, BatchId = d.BatchId, MeasurementSessionId = d.MeasurementSessionId,
            RuleSetId = d.RuleSetId, VersionNo = d.VersionNo + 1, Status = "Draft", WeightG = d.WeightG, CarapaceLengthCm = d.CarapaceLengthCm,
            CIndex = d.CIndex, EdgeBandMm = d.EdgeBandMm, ProposedSize = d.ProposedSize, ProposedCLevel = d.ProposedCLevel,
            ProposedSensory = d.ProposedSensory, ProposedGrade = d.ProposedGrade, SupersedesDecisionId = d.GradeDecisionId, IsCurrent = true,
            CreatedAt = now, UpdatedAt = now,
        };
        db.GradeDecisions.Add(next);
        await db.SaveChangesAsync(ct);
        return next;
    }

    /// <summary>Gắn size, hạng cuối, quy cách hàng và cờ dưới chuẩn (BR-043, BR-158).</summary>
    private async Task ApplyFinalAsync(GradeDecision d, Batch batch, string size, string grade, CancellationToken ct)
    {
        d.FinalSize = size;
        d.FinalGrade = grade;
        d.IsSubstandard = GradeLabels.IsSubstandard(size, grade);
        var code = GradeLabels.SpecCode(batch.CrabType, size, grade);
        d.SpecId = code is null ? null : await db.ProductSpecifications.Where(s => s.SpecCode == code).Select(s => (long?)s.OfferRecordId).SingleOrDefaultAsync(ct);
    }

    private QcInspection Inspection(Batch batch, CrabUnit crab, GradeDecision d, string conclusion, string? sensory, string? rejectReason, DateTimeOffset now) => new()
    {
        InspectionNo = Codes.New("QC", 10), InspectionKind = "Grading", BatchId = batch.BatchId, CrabUnitId = crab.CrabUnitId, InspectorId = me.UserId,
        InspectedAt = now, Species = crab.Species, Sex = crab.Sex, Maturity = crab.Maturity, SpeciesOk = true,
        Alive = conclusion == "Accepted" ? true : null, Healthy = conclusion == "Accepted" ? true : null, FoodSafe = conclusion == "Accepted" ? true : null,
        WeightG = d.WeightG, SensoryResult = Clean(sensory), Conclusion = conclusion, RejectReason = rejectReason, CreatedAt = now,
    };

    private InventoryEvent Event(CrabUnit crab, string type, DateTimeOffset at, string? reason) => new()
    {
        CrabUnitId = crab.CrabUnitId, BatchId = crab.BatchId, EventType = type, OccurredAt = at, Source = "Qc", ActorId = me.UserId,
        Reason = reason is { Length: > 300 } ? reason[..300] : reason, CreatedAt = at,
    };

    /// <summary>Tiêu huỷ, hoặc Lô không giữ cua sau phân hạng, thì con cua rời hộp (BR-150).</summary>
    private Task LeaveBoxAsync(CrabUnit crab, string reason, DateTimeOffset now, CancellationToken ct)
        => BoxLinks.CloseAsync(db, [crab.CrabUnitId], reason, now, ct);

    /// <summary>
    /// BR-152: mọi con cua đã nhận có quyết định đã chốt (duyệt hoặc loại) hoặc đã chết thì Lô chuyển Selling. Lô có lưu nuôi đi từ Harvesting;
    /// lô không lưu nuôi đi từ Sourcing khi không còn phiếu nhận đang kiểm. Còn con đang chờ kết luận thì chưa chốt; cua đạt phải còn sống.
    /// </summary>
    private async Task<bool> TryStartSellingAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (!(batch.HasHolding ? batch.Status == "Harvesting" : batch.Status == "Sourcing")) return false;
        if (await db.CrabUnits.AnyAsync(c => c.BatchId == batch.BatchId && (c.InventoryStatus == "Received" || c.InventoryStatus == "Holding"), ct)) return false;
        if (await HarvestQcGate.CrabsUnderVerification(db, batch.BatchId).AnyAsync(ct)) return false;
        if (await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Inspecting", ct)) return false;
        if (!await db.GradeDecisions.AnyAsync(d => d.BatchId == batch.BatchId && d.IsCurrent && d.Status == "Approved" &&
            db.CrabUnits.Any(c => c.CrabUnitId == d.CrabUnitId && c.InventoryStatus != "Dead" && c.InventoryStatus != "Destroyed" && c.InventoryStatus != "Lost"), ct))
            return false;
        var previous = batch.Status;
        batch.Status = "Selling";
        batch.SellingStartedAt = batch.UpdatedAt = now;
        var holding = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);
        if (holding is not null) holding.Status = "Closed";
        await db.SaveChangesAsync(ct);
        await qc.CompleteAsync(QcAssignmentKinds.GradingSession, "Batch", batch.BatchId, ct);
        if (shortages is not null && batch.BatchMode == "P")
            await shortages.EvaluateBatchAsync(batch.BatchId, ct);
        await audit.WriteAsync("batch", batch.BatchId, "start_selling", new { status = previous }, new { batch.Status, sellingStartedAt = now }, ct);
        return true;
    }

    /// <summary>
    /// Thanh lý sớm (Lỗi 4): khi toàn bộ cua sống còn lại đã hoàn tất QC, chạy rà thiếu size 3A cho đơn bao tiêu
    /// và khoá danh sách cua sống đủ điều kiện vào <c>decision_crab_scope</c> của quyết định EarlyLiquidation (không mở biểu quyết SurplusSale lần hai).
    /// </summary>
    private async Task TryFinalizeLiquidatingQcAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (batch.Status != "Liquidating") return;
        if (await db.CrabUnits.AnyAsync(c => c.BatchId == batch.BatchId && (c.InventoryStatus == "Received" || c.InventoryStatus == "Holding"), ct)) return;
        if (await HarvestQcGate.CrabsUnderVerification(db, batch.BatchId).AnyAsync(ct)) return;
        if (await db.GoodsReceipts.AnyAsync(r => r.BatchId == batch.BatchId && r.Status == "Inspecting", ct)) return;
        var holding = await db.HoldingOperations.SingleOrDefaultAsync(h => h.BatchId == batch.BatchId, ct);
        if (holding is not null && holding.Status != "Closed") holding.Status = "Closed";
        await db.SaveChangesAsync(ct);
        await qc.CompleteAsync(QcAssignmentKinds.GradingSession, "Batch", batch.BatchId, ct);
        if (shortages is not null && batch.BatchMode == "P")
            await shortages.EvaluateBatchAsync(batch.BatchId, ct);
        if (batch.LiquidationDecisionId is not { } decId) return;

        var existingIds = await db.DecisionCrabScopes.Where(s => s.DecisionId == decId).Select(s => s.CrabUnitId).ToListAsync(ct);
        var existingSet = existingIds.ToHashSet();
        var eligible = await (from c in db.CrabUnits
                              join d in db.GradeDecisions on c.CrabUnitId equals d.CrabUnitId
                              where c.BatchId == batch.BatchId
                                    && (c.InventoryStatus == "Graded" || c.InventoryStatus == "Returned")
                                    && d.IsCurrent && d.Status == "Approved" && d.FoodSafety == "Pass"
                                    && !db.InventoryAllocations.Any(a => a.CrabUnitId == c.CrabUnitId && a.ReleasedAt == null)
                              select new { c.CrabUnitId, d.WeightG, d.FinalSize, d.FinalGrade, d.IsSubstandard }).ToListAsync(ct);

        var added = 0;
        foreach (var item in eligible)
        {
            if (existingSet.Contains(item.CrabUnitId)) continue;
            db.DecisionCrabScopes.Add(new DecisionCrabScope
            {
                DecisionId = decId,
                BatchId = batch.BatchId,
                CrabUnitId = item.CrabUnitId,
                ScopeStatus = "Eligible",
                LockedAt = now,
                UpdatedAt = now,
            });
            added++;
        }
        if (added > 0)
        {
            var dec = await db.CollectiveDecisions.SingleOrDefaultAsync(d => d.BatchRecordId == decId, ct);
            if (dec is not null)
            {
                var summary = new
                {
                    totalCrabs = eligible.Count,
                    totalKg = decimal.Round(eligible.Sum(x => (x.WeightG ?? 0m)) / 1000m, 3),
                    substandardCrabs = eligible.Count(x => x.IsSubstandard),
                    sizes = eligible.GroupBy(x => x.FinalSize ?? "OUT").Select(g => new { size = g.Key, count = g.Count() }).OrderBy(g => g.size).ToList(),
                };
                dec.ScopeVersion = (dec.ScopeVersion ?? 0) + 1;
                dec.ScopeSummaryJson = JsonSerializer.Serialize(summary);
                dec.ScopeLockedAt ??= now;
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("collective_decision", decId, "lock_liquidation_scope", null,
                new { batch.BatchCode, added, total = eligible.Count }, now, ct);
        }
    }

    private async Task<Infrastructure.Storage.StoredFile> StorePhotoAsync(IFormFile photo, CancellationToken ct)
    {
        var image = await images.ReadAsync(photo, ct);
        await using var stream = new MemoryStream(image.Bytes, writable: false);
        return await files.SaveAsync(stream, "grade" + image.Extension, image.ContentType, $"grading/{clock.GetUtcNow():yyyy/MM}", ct);
    }

    private static string? ValidateRoeForGrade(string crabType, string? roeAssessment, string finalGrade)
    {
        if (RoeAssessments.IsRequiredFor(crabType) && roeAssessment is null)
            throw new BusinessRuleException("grading.roe_assessment_required",
                "Cần chọn phán quyết gạch cua (Không có gạch / Gạch ít / Gạch nhiều) trước khi duyệt.");
        if (roeAssessment is null) return null;
        if (!RoeAssessments.IsValid(roeAssessment))
            throw new BusinessRuleException("grading.roe_assessment_invalid", "Giá trị phán quyết gạch không hợp lệ.");
        if (RoeAssessments.MaxAllowedGrade(crabType, roeAssessment) is { } maxGrade &&
            GradeLabels.GradeRank(finalGrade) > GradeLabels.GradeRank(maxGrade))
        {
            var desc = RoeAssessments.DescribeVi(roeAssessment);
            var limit = maxGrade == GradeLabels.Below ? "Chưa đạt (BELOW)" : "Đạt (G1)";
            throw new BusinessRuleException("grading.roe_grade_mismatch",
                $"Phán quyết {desc} theo chuẩn Fishes/Animals 2026 chỉ cho phép duyệt tối đa {limit}.");
        }
        return roeAssessment;
    }

    private static string? CombineSensory(string? roeAssessment, string? note)
    {
        var parts = new[] { RoeAssessments.DescribeVi(roeAssessment), Clean(note) }.Where(s => s is not null).ToList();
        if (parts.Count == 0) return null;
        var combined = string.Join(" · ", parts);
        return combined.Length <= 300 ? combined : combined[..300];
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
