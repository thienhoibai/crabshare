using System.Data;
using System.Text.Json;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

public sealed record TrancheResponse(byte No, string? Kind, string? Name, decimal? Pct, long PlannedAmount, string Status, string UnlockCondition,
    DateTimeOffset? ReleasedAt);
public sealed record AdminBatchResponse(BatchResponse Batch, string OperatorName, string OperatorStatus, DateTimeOffset? ApprovedAt, long? ApprovedBy,
    IReadOnlyList<TrancheResponse> Tranches);

/// <summary>
/// Admin duyệt Lô (BR-051…053, BR-104): duyệt chế độ lô, kế hoạch chi phí, chào giá, giá sàn, bậc thù lao, mốc giải ngân.
/// Lô P mở gọi vốn; lô T, A chuyển Sourcing và nhận đặt trước tới hạn đặt trước. Khi duyệt: khoá kế hoạch chi phí, sản lượng,
/// chào giá và giá sàn; chốt tỷ lệ phí nền tảng; mở tài khoản của Lô tại tổ chức trung gian.
/// </summary>
public sealed class BatchReviewService(AppDbContext db, BatchService batches, ICurrentUser me, TimeProvider clock, IAuditLog audit,
    IPaymentGateway gateway, PlatformParameters parameters, PartyDirectory parties, IWorkflowEmailNotifier? emailNotifier = null)
{
    private async Task RequireAdminAsync(CancellationToken ct)
    {
        if (!me.IsInRole(Roles.PlatformAdmin) || !await db.AppUsers.AnyAsync(u => u.UserId == me.UserId && u.Status == "Active" &&
                u.AppUserRoles.Any(r => r.RoleCode == Roles.PlatformAdmin), ct))
            throw new ForbiddenException("batch.admin_required", "Chỉ quản trị viên đang có quyền được xét duyệt lô.");
    }

    public async Task<PagedResult<AdminBatchResponse>> ListAsync(BatchListQuery filter, PageQuery paging, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var query = db.Batches.AsNoTracking().Include(b => b.Operator)
            .Where(b => (filter.Status == null || b.Status == filter.Status) && (filter.BatchMode == null || b.BatchMode == filter.BatchMode));
        if (filter.PhaseStatusList() is { } phaseStatuses) query = query.Where(b => phaseStatuses.Contains(b.Status));
        if (filter.Term() is { } term)
            query = query.Where(b => b.BatchCode.Contains(term) || EF.Functions.Collate(b.Title, PagingExtensions.NoAccent).Contains(term)
                || EF.Functions.Collate(b.Operator.LegalName, PagingExtensions.NoAccent).Contains(term));
        var page = await query.OrderByDescending(b => b.BatchId).ToPagedAsync(paging, ct);
        return page.With(await DetailsAsync(page.Items, includeCost: false, ct));
    }

    public async Task<AdminBatchResponse> GetAsync(string code, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var b = await db.Batches.AsNoTracking().Include(b => b.Operator).SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        return await DetailAsync(b, ct);
    }

    private Task<T> WriteAsync<T>(string code, Func<Batch, Task<T>> work, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        await RequireAdminAsync(ct);
        var operatorId = await db.Batches.Where(b => b.BatchCode == code).Select(b => (long?)b.OperatorId).SingleOrDefaultAsync(ct)
                         ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        var farm = await db.Operators.FromSqlInterpolated($"SELECT * FROM dbo.operator WITH(UPDLOCK,HOLDLOCK) WHERE operator_id={operatorId}").SingleAsync(ct);
        var batch = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH(UPDLOCK,HOLDLOCK) WHERE batch_code={code}").SingleAsync(ct);
        batch.Operator = farm;
        if (batch.Status != "PendingApproval")
            throw new BusinessRuleException("batch.invalid_transition", "Chỉ Lô đang chờ duyệt (PendingApproval) được xét duyệt; vui lòng tải lại.");
        return await work(batch);
    }, ct, IsolationLevel.Serializable);

    public async Task<AdminBatchResponse> ApproveAsync(string code, ApproveBatchRequest req, CancellationToken ct)
    {
        var result = await WriteAsync(code, async b =>
        {
            var now = clock.GetUtcNow();
            if (b.Operator.Status != "Approved")
                throw new BusinessRuleException("batch.operator_not_approved", "Hộ nuôi phải đang ở trạng thái Approved.");
            await BatchService.RequireNewBatchAllowedAsync(db, b.OperatorId, ct);
            var cost = await batches.CostAsync(b.BatchId, ct);
            if (cost is null || cost.Status != "Submitted" ||
                await db.StandardCostVersions.AnyAsync(v => v.BatchId == b.BatchId && v.Status == "Locked", ct))
                throw new BusinessRuleException("batch.invalid_cost_version", "Cần đúng một phiên bản kế hoạch chi phí đã gửi, chưa có phiên bản khoá.");
            await batches.ValidateForReviewAsync(b, cost, ct);
            if (b.HasHolding) await batches.EnsureUnreservedBoxesAsync(b, includePending: false, ct);
            var receipt = b.ExpectedReceiptDate is { } date ? new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)) : (DateTimeOffset?)null;
            var before = await DetailAsync(b, ct);

            if (b.BatchMode == "P")
            {
                var requestedDeadline = req.FundingDeadline ?? b.FundingDeadline;
                if (req.FundingOpenAt is not { } open || requestedDeadline is not { } deadline)
                    throw new BusinessRuleException("batch.funding_time_required", "Lô P cần thời điểm mở và hạn gọi vốn.");
                if (open < now.AddMinutes(-5))
                    throw new BusinessRuleException("batch.funding_open_in_past", "Thời điểm mở gọi vốn không được ở quá khứ.");
                if (open >= deadline || deadline <= now)
                    throw new BusinessRuleException("batch.invalid_funding_time", "Thời điểm mở phải trước hạn gọi vốn và hạn gọi vốn phải ở tương lai.");
                if (req.ExpectedReceiptDate is { } overrideReceipt)
                {
                    var deadlineDateVn = DateOnly.FromDateTime(deadline.ToOffset(TimeSpan.FromHours(7)).DateTime);
                    if (overrideReceipt <= deadlineDateVn)
                        throw new BusinessRuleException("batch.deadline_after_receipt", "Hạn gọi vốn phải trước ngày nhận hàng dự kiến (BR-050).");
                    b.ExpectedReceiptDate = overrideReceipt;
                }
                else if (b.ExpectedReceiptDate is null)
                {
                    b.ExpectedReceiptDate = DateOnly.FromDateTime(deadline.ToOffset(TimeSpan.FromHours(7)).DateTime)
                        .AddDays(Math.Max((short)1, b.SourcingLeadDays));
                }
                else if (receipt is not null && deadline >= receipt)
                {
                    throw new BusinessRuleException("batch.deadline_after_receipt", "Hạn gọi vốn phải trước ngày nhận hàng dự kiến (BR-050).");
                }
                b.FundingOpenAt = open.ToUniversalTime();
                b.FundingDeadline = deadline.ToUniversalTime();
                // BR-188, BR-218: tỷ lệ phí cố định theo Lô từ lúc Lô mở gọi vốn (mức góp chốt ở dưới, sau vốn mục tiêu).
                b.PlatformFeeRatePct = await parameters.GetAsync(ParamKeys.PlatformFeeRatePct, b.FundingOpenAt, ct);
                if (b.IsSingleSupplierV2())
                {
                    var policy = await parameters.SnapshotAsync(ct: ct);
                    b.ProcPolicyVersion = 1;
                    b.ProcScheduleHours = (int)policy.GetValueOrDefault(ParamKeys.ProcurementScheduleHours, 48m);
                    b.ProcDeliveryDays = (int)policy.GetValueOrDefault(ParamKeys.ProcurementDeliveryDays, 7m);
                    b.ProcExtensionDays = (int)policy.GetValueOrDefault(ParamKeys.ProcurementExtensionDays, 3m);
                    b.ProcAdminRemindHours = (int)policy.GetValueOrDefault(ParamKeys.ProcurementAdminRemindHours, 12m);
                    b.ProcAdminReviewHours = (int)policy.GetValueOrDefault(ParamKeys.ProcurementAdminReviewHours, 24m);
                    b.ProcAdminFallbackHours = (int)policy.GetValueOrDefault(ParamKeys.ProcurementAdminFallbackHours, 48m);
                    b.ProcAutoReconcileAllowed = policy.GetValueOrDefault(ParamKeys.ProcurementAutoReconcileEnabled, 0m) >= 1m;
                    var deadlineDateVn = DateOnly.FromDateTime(deadline.ToOffset(TimeSpan.FromHours(7)).DateTime);
                    var maxReceiptDate = deadlineDateVn.AddDays(b.ProcDeliveryDays.Value);
                    if (req.ExpectedReceiptDate is { } expOverride && expOverride > maxReceiptDate)
                        throw new BusinessRuleException("batch.receipt_after_procurement_due",
                            $"Ngày nhận cua dự kiến không được vượt quá hạn giao lần đầu ({maxReceiptDate:dd/MM/yyyy}).");
                }
                // WF3: Lô gọi vốn mới có lưu nuôi nhận bộ mốc tỷ lệ sống; chốt trước khi nhận vốn, không sửa sau đó.
                if (b.HasHolding && b.IsCreditA1())
                {
                    b.SurvivalPolicyVersion = SurvivalPolicy.Version;
                    b.SurvivalVotePct1 = (byte)await parameters.GetIntAsync(ParamKeys.SurvivalVotePct1, b.FundingOpenAt, ct);
                    b.SurvivalVotePct2 = (byte)await parameters.GetIntAsync(ParamKeys.SurvivalVotePct2, b.FundingOpenAt, ct);
                    b.SurvivalVotePct3 = (byte)await parameters.GetIntAsync(ParamKeys.SurvivalVotePct3, b.FundingOpenAt, ct);
                    b.SurvivalVoteHours = SurvivalPolicy.VotingHours;
                    b.SurvivalVoteMinTurnoutPct = await parameters.GetAsync(ParamKeys.LiquidationMinTurnoutPct, b.FundingOpenAt, ct);
                    b.SurvivalVoteExtensionHours = await parameters.GetIntAsync(ParamKeys.LiquidationExtensionHours, b.FundingOpenAt, ct);
                }
                b.Status = "Funding";
            }
            else
            {
                // Lô T, A không còn bắt buộc hạn đặt trước (khách chỉ mua hàng có sẵn sau QC hoặc qua hợp đồng thu mua).
                if (req.PreorderDeadline is { } preorder)
                {
                    if (preorder <= now)
                        throw new BusinessRuleException("batch.preorder_deadline_required", "Nếu khai hạn đặt trước thì phải ở tương lai.");
                    if (receipt is not null && preorder >= receipt)
                        throw new BusinessRuleException("batch.deadline_after_receipt", "Hạn đặt trước phải trước ngày nhận hàng dự kiến.");
                    b.PreorderDeadline = preorder.ToUniversalTime();
                }
                else
                {
                    b.PreorderDeadline = null;
                }
                // Lô T, A: số con dự kiến bằng sản lượng kế hoạch; chuyển Sourcing khi được duyệt (BR-104).
                b.FundedQuantity = b.SeedQuantity;
                b.Status = "Sourcing";
                b.SourcingStartedAt = now;
            }

            // BR-053: khoá kế hoạch chi phí cùng Chi phí chuẩn mỗi con, sản lượng, chào giá và giá sàn.
            var perCrab = BatchService.CostPerCrab(BatchService.CostTotal(cost.StandardCostItems), b.SeedQuantity);
            b.StandardCostPerCrab = perCrab;
            b.TargetCapital = b.MaxCapital = perCrab * b.SeedQuantity;
            if (b.BatchMode == "P")
            {
                // Mức góp của mỗi người chốt theo vốn mục tiêu cuối cùng và tham số có hiệu lực lúc Lô mở gọi vốn.
                var (min, max) = FundingPolicy.Limits((long)b.TargetCapital, (long)b.MinViableCapital,
                    await parameters.GetVndAsync(ParamKeys.MinContributionVnd, b.FundingOpenAt, ct),
                    await parameters.GetIntAsync(ParamKeys.MaxInvestorsPerBatch, b.FundingOpenAt, ct),
                    await parameters.GetAsync(ParamKeys.MaxInvestorPct, b.FundingOpenAt, ct));
                if (max < min)
                    throw new BusinessRuleException("batch.investor_limits_unreachable",
                        "Lô chưa chia được cho nhiều nhà đầu tư. Tăng số con hoặc nâng vốn tối thiểu mở Lô rồi gửi lại.");
                b.FundingPolicyVersion = FundingPolicy.Version;
                b.MinContribution = min;
                b.MaxInvestorContribution = max;
            }
            b.ApprovedAt = b.UpdatedAt = now;
            b.ApprovedBy = me.UserId;
            b.RejectionReason = b.ReviewIssuesJson = null;
            if (b.IsSingleSupplierV2())
            {
                if (b.SupplierPriceValidUntil is { } validUntil && b.ExpectedReceiptDate is { } expDate && expDate > validUntil)
                    throw new BusinessRuleException("batch.supplier_price_validity_expired",
                        $"Hạn giữ giá của nhà cung cấp ({validUntil:dd/MM/yyyy}) kết thúc trước ngày nhận cua dự kiến ({expDate:dd/MM/yyyy}); hãy yêu cầu sửa lại để gia hạn báo giá.");
                var seedItem = cost.StandardCostItems.FirstOrDefault(i => i.Category == "Seed");
                cost.SourcingTermsVersionNo = b.SupplierTermsVersion;
                cost.SupplierPartyId = b.SupplierPartyId;
                cost.SupplierPricePerKg = seedItem?.UnitPrice ?? cost.SupplierPricePerKg;
                cost.SupplierAgreementDocId = b.SupplierAgreementDocId;
                cost.SupplierPriceValidUntil = b.SupplierPriceValidUntil;
                cost.InputWeightBracketId = b.InputWeightBracketId;
                cost.InputMinWeightG = b.InputMinWeightG;
                cost.InputMaxWeightG = b.InputMaxWeightG;
                cost.InputRepresentativeWeightG = b.InputRepresentativeWeightG;
                cost.SupplierReplacementWindowHours = b.SupplierReplacementWindowHours;
                cost.SupplierCreditDays = b.SupplierCreditDays;
                b.SupplierAgreementStatus = "Verified";
                b.SupplierAgreementVerifiedAt = now;
                b.SupplierAgreementVerifiedBy = me.UserId;
            }
            // BR-038: Lô dùng bộ quy tắc phân hạng có hiệu lực lúc được duyệt cho tới khi Lô đóng.
            b.GradeRuleSetId = await db.GradeRuleSets.Where(s => s.CrabType == b.CrabType && s.Status == "Active")
                .Select(s => (long?)s.GradingRuleId).SingleOrDefaultAsync(ct);
            cost.Status = "Locked";
            cost.LockedAt = cost.ApprovedAt = cost.UpdatedAt = now;
            cost.ApprovedBy = me.UserId;

            var account = await db.BatchAccounts.SingleOrDefaultAsync(a => a.BatchId == b.BatchId, ct);
            var accountCreated = account is null;
            if (account is null)
            {
                if (gateway is not IBatchAccountProvisioner provisioner)
                    throw new BusinessRuleException("batch.account_provider_unavailable", "Cổng thanh toán chưa hỗ trợ mở tài khoản Lô.");
                var opened = await provisioner.OpenBatchAccountAsync(b.BatchCode, ct);
                account = new BatchAccount
                {
                    BatchId = b.BatchId, ProviderName = opened.ProviderName, ProviderAccountNo = opened.AccountNo, Status = "Open",
                    OpenedAt = now, CreatedAt = now, UpdatedAt = now,
                };
                db.BatchAccounts.Add(account);
            }
            else if (account.Status != "Open")
                throw new BusinessRuleException("batch.account_not_open", "Tài khoản của Lô chưa mở.");
            await db.SaveChangesAsync(ct);
            // Bên cam kết thu mua tham gia Lô với vai trò này khi có khai báo (BR-044).
            if (b.OfftakeBuyerPartyId is { } buyerPartyId)
                await parties.AddParticipantAsync(b.BatchId, buyerPartyId, ParticipantRoles.OfftakeBuyer, ct);
            if (b.IsSingleSupplierV2() && b.SupplierPartyId is { } supPartyId)
                await parties.AddParticipantAsync(b.BatchId, supPartyId, ParticipantRoles.Supplier, ct);

            var after = await DetailAsync(b, ct);
            await audit.WriteAsync("batch", b.BatchId, "approve", before, after, now, ct);
            if (accountCreated)
                await audit.WriteAsync("batch_account", account.BatchRecordId, "create", null,
                    new { BatchAccountId = account.BatchRecordId, account.BatchId, account.ProviderName, account.ProviderAccountNo, account.Status, account.OpenedAt }, now, ct);
            return (Response: after, b.OperatorId, b.BatchCode, b.Status);
        }, ct);

        if (emailNotifier is not null)
            await emailNotifier.NotifyBatchReviewedAsync(result.OperatorId, result.BatchCode, "approve", result.Status, null, ct);
        return result.Response;
    }

    /// <summary>Ghi góp ý vào Lô và trả về bản đầy đủ cho email; cột rejection_reason chỉ chứa được 300 ký tự nên là câu tóm tắt.</summary>
    private static string ApplyFeedback(Batch b, RejectBatchRequest req)
    {
        var issues = (req.Issues ?? []).Select(i => i with { Note = i.Note.Trim() }).ToList();
        var full = string.Join("; ", issues.Select(i => $"{SectionName(i.Section)}: {i.Note}").Append(req.Reason?.Trim()).Where(s => !string.IsNullOrEmpty(s)));
        b.ReviewIssuesJson = issues.Count > 0 ? JsonSerializer.Serialize(issues) : null;
        b.RejectionReason = full.Length > 300 ? full[..299] + "…" : full;
        return full;
    }

    private static string SectionName(string section) => section switch
    {
        "Plan" => "Kế hoạch nuôi", "Costs" => "Chi phí", "Prices" => "Giá bán", "Share" => "Chia lời", _ => "Vấn đề khác",
    };

    /// <summary>BR-052: Lô bị từ chối không mở lại được; người nuôi tạo Lô mới.</summary>
    public async Task<AdminBatchResponse> RejectAsync(string code, RejectBatchRequest req, CancellationToken ct)
    {
        var result = await WriteAsync(code, async b =>
        {
            BatchService.Validate(req);
            var before = await DetailAsync(b, ct);
            b.Status = "Rejected";
            var feedback = ApplyFeedback(b, req);
            b.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            var after = await DetailAsync(b, ct);
            await audit.WriteAsync("batch", b.BatchId, "reject", before, after, ct);
            return (Response: after, b.OperatorId, b.BatchCode, b.Status, Feedback: feedback);
        }, ct);

        if (emailNotifier is not null)
            await emailNotifier.NotifyBatchReviewedAsync(result.OperatorId, result.BatchCode, "reject", result.Status, result.Feedback, ct);
        return result.Response;
    }

    /// <summary>BR-052: yêu cầu sửa → NeedsRevision; người nuôi sửa rồi gửi lại. Bản chi phí đã gửi giữ nguyên; lần lưu sau tạo phiên bản mới (BR-036).</summary>
    public async Task<AdminBatchResponse> RequestRevisionAsync(string code, RejectBatchRequest req, CancellationToken ct)
    {
        var result = await WriteAsync(code, async b =>
        {
            BatchService.Validate(req);
            var before = await DetailAsync(b, ct);
            b.Status = "NeedsRevision";
            var feedback = ApplyFeedback(b, req);
            b.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            var after = await DetailAsync(b, ct);
            await audit.WriteAsync("batch", b.BatchId, "request_revision", before, after, ct);
            return (Response: after, b.OperatorId, b.BatchCode, b.Status, Feedback: feedback);
        }, ct);

        if (emailNotifier is not null)
            await emailNotifier.NotifyBatchReviewedAsync(result.OperatorId, result.BatchCode, "request_revision", result.Status, result.Feedback, ct);
        return result.Response;
    }

    public async Task<AdminBatchResponse> VerifySupplierTermsAsync(string code, VerifySupplierTermsRequest? req, CancellationToken ct)
    {
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            await RequireAdminAsync(ct);
            var b = await db.Batches.FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code={code}").SingleOrDefaultAsync(ct)
                    ?? throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
            if (!b.IsSingleSupplierV2() || b.Status != "Sourcing")
                throw new BusinessRuleException("batch.invalid_transition", "Chỉ xác minh lại điều khoản nhà cung cấp cho Lô V2 đang ở giai đoạn Mua nguồn.");
            if (b.SupplierPartyId is not { } supId ||
                !await db.Parties.AnyAsync(p => p.PartyId == supId && p.VerificationStatus == "Verified", ct) ||
                !await parties.HasActiveRoleAsync(supId, PartnerRoleTypes.Supplier, ct))
                throw new BusinessRuleException("batch.supplier_not_verified", "Nhà cung cấp chưa được xác minh hoặc không còn hoạt động.");
            var now = clock.GetUtcNow();
            var todayVn = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);
            if (b.SupplierAgreementDocId is null)
                throw new BusinessRuleException("batch.supplier_agreement_required", "Chưa có chứng từ thoả thuận mới của nhà cung cấp.");
            if (b.SupplierPriceValidUntil is { } vu && (vu < todayVn || (b.ExpectedReceiptDate is { } exp && vu < exp)))
                throw new BusinessRuleException("batch.supplier_price_validity_expired", "Hạn giữ giá chưa phủ tới ngày nhận cua dự kiến.");
            var before = await DetailAsync(b, ct);
            b.SupplierAgreementStatus = "Verified";
            b.SupplierAgreementVerifiedAt = now;
            b.SupplierAgreementVerifiedBy = me.UserId;
            if (!string.IsNullOrWhiteSpace(req?.Note)) b.SupplierAgreementNote = req.Note.Trim();
            b.UpdatedAt = now;
            var awaitingPos = await db.ProcurementOrders
                .Where(p => p.BatchId == b.BatchId && p.SourcingTermsVersion == 2 && p.Status == "AwaitingSchedule")
                .ToListAsync(ct);
            foreach (var apo in awaitingPos)
            {
                var prevTermsVersion = apo.TermsVersionNo;
                apo.TermsVersionNo = b.SupplierTermsVersion;
                apo.UpdatedAt = now;
                await audit.WriteAsync("procurement_order", apo.SupplyRecordId, "sync_terms_version",
                    new { TermsVersionNo = prevTermsVersion },
                    new { TermsVersionNo = apo.TermsVersionNo, b.SupplierPriceValidUntil, apo.PoNo }, now, ct);
            }
            await db.SaveChangesAsync(ct);
            var after = await DetailAsync(b, ct);
            await audit.WriteAsync("batch", b.BatchId, "verify_supplier_terms", before, after, now, ct);
            return after;
        }, ct, IsolationLevel.Serializable);
    }

    private async Task<AdminBatchResponse> DetailAsync(Batch b, CancellationToken ct)
    {
        b.Operator ??= await db.Operators.AsNoTracking().SingleAsync(o => o.OperatorId == b.OperatorId, ct);
        return (await DetailsAsync([b], includeCost: true, ct)).Single();
    }

    private async Task<IReadOnlyList<AdminBatchResponse>> DetailsAsync(IReadOnlyList<Batch> page, bool includeCost, CancellationToken ct)
    {
        var batchIds = page.Select(b => b.BatchId).ToList();
        var tranches = (await db.DisbursementTranches.AsNoTracking().Where(t => batchIds.Contains(t.BatchId)).OrderBy(t => t.TrancheNo)
            .Select(t => new { t.BatchId, Response = new TrancheResponse(t.TrancheNo, t.MilestoneKind, t.MilestoneName, t.Pct, (long)t.PlannedAmount, t.Status,
                t.UnlockCondition, t.ReleasedAt) }).ToListAsync(ct)).ToLookup(t => t.BatchId, t => t.Response);
        var responses = await batches.ResponsesAsync(page, b => b.BatchMode != "P", includeCost, ct);
        return page.Zip(responses, (b, response) => new AdminBatchResponse(response, b.Operator.LegalName, b.Operator.Status,
            b.ApprovedAt, b.ApprovedBy, tranches[b.BatchId].ToList())).ToList();
    }
}
