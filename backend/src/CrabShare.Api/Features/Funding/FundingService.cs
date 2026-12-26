using System.Globalization;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Funding;

/// <summary>
/// UC11 xác nhận rủi ro, UC10 giữ chỗ góp vốn và UC12 mã VietQR cho khoản đang giữ chỗ (TL-09, TL-17, TL-10).
/// Giữ chỗ chạy trong transaction: khoá chuỗi audit rồi khoá dòng lô, nên hai người giữ chỗ cùng lúc
/// chạy lần lượt và tổng (đã xác nhận + đang giữ chỗ) không bao giờ vượt max_capital.
/// </summary>
public sealed class FundingService(
    AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock,
    IOptions<FundingOptions> options, RiskDisclosureDocuments documents, PaymentRequestService payments,
    CrabShare.Api.Common.Parameters.PlatformParameters parameters)
{
    /// <summary>BR-060: thời gian giữ chỗ theo tham số nền tảng có hiệu lực lúc Lô mở gọi vốn (BR-218).</summary>
    private async Task<int> HoldMinutesAsync(Batch batch, CancellationToken ct)
    {
        try { return await parameters.GetIntAsync(CrabShare.Api.Common.Parameters.ParamKeys.ContributionHoldMinutes, batch.FundingOpenAt, ct); }
        catch (BusinessRuleException) { return options.Value.ReservationMinutes; }
    }

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    // ---------- Xác nhận rủi ro ----------

    public async Task<RiskDisclosureResponse> GetActiveDisclosureAsync(CancellationToken ct)
    {
        var investor = await RequireInvestorAsync(ct);
        var rd = await ActiveDisclosureAsync(ct);
        var acknowledgedAt = await db.RiskAcknowledgements.AsNoTracking()
            .Where(a => a.InvestorId == investor.UserId && a.RiskDisclosureId == rd.ContractRecordId)
            .Select(a => (DateTimeOffset?)a.AcknowledgedAt)
            .FirstOrDefaultAsync(ct);
        return new(rd.ContractRecordId, rd.VersionCode, rd.EffectiveFrom, rd.ContentHash,
            documents.Read(rd.VersionCode, rd.ContentHash), acknowledgedAt);
    }

    public Task<RiskAcknowledgementResponse> AcknowledgeAsync(AcknowledgeRiskRequest req, CancellationToken ct)
    {
        if (!req.ScrolledToEnd)
            throw new BusinessRuleException("funding.must_scroll_to_end", "Hãy đọc hết bản công bố rủi ro (cuộn tới cuối) rồi mới xác nhận.");

        return db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var investor = await RequireInvestorAsync(ct);
            var rd = await ActiveDisclosureAsync(ct);
            if (rd.ContractRecordId != req.RiskDisclosureId)
                throw new BusinessRuleException("funding.disclosure_outdated", "Bản công bố rủi ro vừa có phiên bản mới. Tải lại trang và đọc bản mới.");

            var existing = await db.RiskAcknowledgements
                .SingleOrDefaultAsync(a => a.InvestorId == investor.UserId && a.RiskDisclosureId == rd.ContractRecordId, ct);
            if (existing is not null) return new RiskAcknowledgementResponse(rd.ContractRecordId, rd.VersionCode, existing.AcknowledgedAt);

            var now = Now();
            db.RiskAcknowledgements.Add(new RiskAcknowledgement
            {
                InvestorId = investor.UserId, RiskDisclosureId = rd.ContractRecordId,
                AcknowledgedAt = now, ScrolledToEnd = true, CreatedAt = now,
            });
            await audit.WriteAsync("risk_acknowledgement", investor.UserId, "acknowledge", null,
                new { rd.VersionCode, rd.ContentHash, scrolledToEnd = true }, now, ct);
            return new RiskAcknowledgementResponse(rd.ContractRecordId, rd.VersionCode, now);
        }, ct);
    }

    // ---------- Lô đang gọi vốn ----------

    public async Task<IReadOnlyList<FundingBatchSummary>> ListOpenAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var batches = await db.Batches.AsNoTracking()
            .Where(b => b.Status == "Funding" && b.CapitalClosedAt == null && b.FundingOpenAt <= now && b.FundingDeadline > now)
            .OrderBy(b => b.FundingDeadline)
            .Select(b => new
            {
                b.BatchCode, b.Title, b.CrabType, b.Operator.LegalName, b.MinContribution, b.TargetCapital, b.MaxCapital, b.FundingDeadline,
                Confirmed = b.Contributions.Where(c => c.Status == "Confirmed").Sum(c => (decimal?)c.Amount) ?? 0,
                Reserved = b.Contributions.Where(c => c.Status == "Reserved" && c.ExpiresAt > now).Sum(c => (decimal?)c.Amount) ?? 0,
            })
            .ToListAsync(ct);
        return batches.Select(b => new FundingBatchSummary(b.BatchCode, b.Title, b.CrabType, b.LegalName, (long)b.MinContribution,
            (long)b.TargetCapital, (long)b.MaxCapital, (long)b.Confirmed, (long)Math.Max(0, b.MaxCapital - b.Confirmed - b.Reserved), b.FundingDeadline))
            .ToList();
    }

    public async Task<FundingBatchResponse> GetBatchAsync(string code, CancellationToken ct)
    {
        var investor = await RequireInvestorAsync(ct);
        var batch = await db.Batches.AsNoTracking().Include(b => b.Operator).SingleOrDefaultAsync(b => b.BatchCode == code, ct)
                    ?? throw BatchNotFound();
        var now = clock.GetUtcNow();
        var contributions = await TakingRoom(batch.BatchId, now).ToListAsync(ct);
        var (confirmed, reserved, own) = Totals(contributions, investor.UserId);
        var mine = contributions.Where(c => c.Status == "Reserved" && c.InvestorId == investor.UserId).MaxBy(c => c.ReservedAt);
        var remaining = (long)Math.Max(0, batch.MaxCapital - confirmed - reserved);

        // Lô theo quy tắc cũ: ai cũng góp được từ mức thấp nhất của Lô tới phần còn lại, trừ số tiền để lại phần lẻ (CheckLegacyAmountAsync).
        var newPolicy = batch.FundingPolicyVersion is not null;
        var room = newPolicy
            ? RoomFor(batch, confirmed, reserved, own)
            : new FundingRoom((long)batch.MinContribution, remaining, null);
        var (amountBlock, waitUntil) = room.Block == "WaitingForHolds" ? WaitFor(contributions, batch, now) : (room.Block, null);

        var blockedByOperator = await IsBlockedByOperatorAsync(investor.UserId, investor.PartyType, ct);

        return new FundingBatchResponse(
            batch.BatchCode, batch.Title, batch.CrabType, batch.Status, batch.Operator.LegalName,
            (long)batch.MinContribution, (long)batch.MinViableCapital, (long)batch.TargetCapital, (long)batch.MaxCapital,
            (long)confirmed, (long)reserved, remaining,
            contributions.Where(c => c.Status == "Confirmed").Select(c => c.InvestorId).Distinct().Count(),
            batch.FundingOpenAt, batch.FundingDeadline, IsOpen(batch, now), await HoldMinutesAsync(batch, ct),
            new FundingEligibility(investor.KycVerified && (!newPolicy || investor.HasIdNumber), await HasAcknowledgedActiveAsync(investor.UserId, ct), null, blockedByOperator),
            mine is null ? null : ToResponse(mine, batch, now, await ContributionConfirmation.IsPaidAsync(db, mine.ContributionId, ct),
                await ContributionConfirmation.IsInvestorSignedAsync(db, mine.ContributionId, ct)),
            (long?)batch.MaxInvestorContribution, room.Min, room.Max, amountBlock, waitUntil, SignFirst: newPolicy,
            ReserveBlockedUntil: mine is null ? (await ReserveBlockAsync(batch, investor.UserId, now, ct))?.Until : null);
    }

    // ---------- Giữ chỗ ----------

    public Task<ContributionResponse> ReserveAsync(string code, ReserveContributionRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            // Giao thức chung: khoá chuỗi audit trước, rồi khoá dòng lô tới khi commit
            await audit.LockAsync(ct);
            if (await IsOperatorUserAsync(me.UserId, ct))
                throw new BusinessRuleException("funding.operator_cannot_invest",
                    "Tài khoản Chủ trại không được tham gia góp vốn đầu tư. Vui lòng dùng tài khoản Nhà đầu tư cá nhân riêng biệt.");
            var investor = await RequireInvestorAsync(ct);
            if (investor.PartyType is not null && investor.PartyType != "Individual")
                throw new BusinessRuleException("funding.operator_cannot_invest",
                    "Tài khoản Chủ trại không được tham gia góp vốn đầu tư. Vui lòng dùng tài khoản Nhà đầu tư cá nhân riêng biệt.");
            if (!investor.KycVerified)
                throw new BusinessRuleException("funding.kyc_required", "Bạn cần xác minh danh tính (eKYC) trước khi góp vốn.");
            if (!await HasAcknowledgedActiveAsync(investor.UserId, ct))
                throw new BusinessRuleException("funding.risk_ack_required", "Bạn cần đọc và xác nhận bản công bố rủi ro trước khi góp vốn.");

            var batch = await db.Batches
                .FromSqlInterpolated($"SELECT * FROM dbo.batch WITH (UPDLOCK, HOLDLOCK) WHERE batch_code = {code}")
                .SingleOrDefaultAsync(ct) ?? throw BatchNotFound();
            var now = Now();
            if (!IsOpen(batch, now))
                throw new BusinessRuleException("funding.not_open", "Lô này hiện không nhận góp vốn.");
            // Trần mỗi người chỉ có nghĩa khi một người có một tài khoản, nên Lô có trần đòi số CCCD đã ghi nhận.
            if (batch.FundingPolicyVersion is not null && !investor.HasIdNumber)
                throw new BusinessRuleException("funding.kyc_required", "Bạn cần xác minh lại danh tính (eKYC) một lần để góp vốn vào Lô mới.");
            // BR-057: quy đổi tỷ lệ % ra số tiền, làm tròn tới đồng. Chủ trại và Nhà đầu tư tách bạch vai trò (2026-12-06).
            var amount = req.Pct is { } pct ? (long)decimal.Round(pct / 100m * batch.TargetCapital, 0, MidpointRounding.AwayFromZero) : req.Amount;
            req.Amount = amount;
            if (batch.FundingPolicyVersion is null)
                await CheckLegacyAmountAsync(batch, investor.UserId, req.Amount, now, ct);
            else
                req.Amount = await CheckLimitedAmountAsync(batch, investor.UserId, req.Amount, byPct: req.Pct is not null, now, ct);

            // expiresAt = min(lúc giữ + thời hạn giữ chỗ, hạn gọi vốn) (TL-17 §6.1 bước 4)
            var expiresAt = now.AddMinutes(await HoldMinutesAsync(batch, ct));
            if (batch.FundingDeadline < expiresAt) expiresAt = batch.FundingDeadline.Value;
            var contribution = new Contribution
            {
                BatchId = batch.BatchId, InvestorId = investor.UserId, Amount = req.Amount, Status = "Reserved",
                ReservedAt = now, ExpiresAt = expiresAt, CreatedAt = now, UpdatedAt = now,
            };
            db.Contributions.Add(contribution);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("contribution", contribution.ContributionId, "reserve", null,
                new { batch.BatchCode, amount = req.Amount, status = contribution.Status, contribution.ExpiresAt }, now, ct);
            return ToResponse(contribution, batch, now, paid: false, investorSigned: false);
        }, ct);

    /// <summary>Các khoản đang chiếm chỗ ở một Lô: đã xác nhận, hoặc đang giữ chỗ chưa hết hạn.</summary>
    private IQueryable<Contribution> TakingRoom(long batchId, DateTimeOffset now) => db.Contributions.AsNoTracking()
        .Where(c => c.BatchId == batchId && (c.Status == "Confirmed" || (c.Status == "Reserved" && c.ExpiresAt > now)));

    /// <summary>Tổng tiền của các khoản đang chiếm chỗ; <c>Mine</c> là phần của <paramref name="investorId"/>, cả đã xác nhận lẫn đang giữ chỗ.</summary>
    private static (decimal Confirmed, decimal Reserved, decimal Mine) Totals(IReadOnlyCollection<Contribution> takingRoom, long investorId) => (
        takingRoom.Where(c => c.Status == "Confirmed").Sum(c => c.Amount),
        takingRoom.Where(c => c.Status == "Reserved").Sum(c => c.Amount),
        takingRoom.Where(c => c.InvestorId == investorId).Sum(c => c.Amount));

    /// <summary>Lô theo quy tắc cũ: đủ mức góp thấp nhất, không vượt vốn tối đa và không để lại phần lẻ dưới mức thấp nhất.</summary>
    private async Task CheckLegacyAmountAsync(Batch batch, long investorId, long amount, DateTimeOffset now, CancellationToken ct)
    {
        if (amount < batch.MinContribution)
            throw new BusinessRuleException("funding.below_min_contribution", $"Số tiền góp tối thiểu là {Vnd(batch.MinContribution)}.");
        await EnsureNoActiveReservationAsync(batch.BatchId, investorId, now, ct);
        await EnsureNotBlockedAsync(batch, investorId, now, ct);
        var committed = await TakingRoom(batch.BatchId, now).SumAsync(c => (decimal?)c.Amount, ct) ?? 0;
        var remaining = batch.MaxCapital - committed;
        if (amount > remaining)
            throw new BusinessRuleException("funding.over_max_capital", remaining <= 0 ? BatchFullMessage : RemainingMessage(remaining));
        // Không để lại phần lẻ nhỏ hơn mức góp tối thiểu: ở Lô cũ phần đó không ai góp được nữa và Lô không bao giờ đủ 100% vốn.
        // Lô có giới hạn mỗi người thì người góp cuối được lấy phần lẻ (FundingPolicy.Room), nên không có điều kiện này.
        var left = remaining - amount;
        if (left > 0 && left < batch.MinContribution)
            throw new BusinessRuleException("funding.remainder_below_min", remaining - batch.MinContribution >= batch.MinContribution
                ? $"Góp tối đa {Vnd(remaining - batch.MinContribution)}, hoặc góp đủ {Vnd(remaining)}. Phần còn lại của Lô không được nhỏ hơn mức góp tối thiểu {Vnd(batch.MinContribution)}."
                : $"Lô còn nhận {Vnd(remaining)}. Hãy góp đủ số này, vì phần còn lại sẽ nhỏ hơn mức góp tối thiểu {Vnd(batch.MinContribution)}.");
    }

    /// <summary>Lô có giới hạn mỗi người (<see cref="FundingPolicy.Room"/>). Trả về số tiền được giữ chỗ.</summary>
    private async Task<long> CheckLimitedAmountAsync(
        Batch batch, long investorId, long amount, bool byPct, DateTimeOffset now, CancellationToken ct)
    {
        await EnsureNoActiveReservationAsync(batch.BatchId, investorId, now, ct);
        await EnsureNotBlockedAsync(batch, investorId, now, ct);

        var active = await TakingRoom(batch.BatchId, now).ToListAsync(ct);
        var (confirmed, reserved, mine) = Totals(active, investorId);
        var room = RoomFor(batch, confirmed, reserved, mine);
        // Số người này còn được góp theo trần riêng, chưa xét phần trống của Lô.
        var own = (long)Math.Max(0, batch.MaxInvestorContribution!.Value - mine);
        var ownMessage = $"Mỗi nhà đầu tư góp tối đa {Vnd(batch.MaxInvestorContribution.Value)} ở lô này. Bạn còn được góp {Vnd(own)}";

        switch (room.Block)
        {
            case "Full":
                throw new BusinessRuleException("funding.over_max_capital", BatchFullMessage);
            case "InvestorLimit":
                throw new BusinessRuleException("funding.over_investor_limit",
                    own > 0 ? $"{ownMessage}, thấp hơn mức góp ít nhất của lô." : $"{ownMessage}.");
            case "WaitingForHolds":
                var (block, until) = WaitFor(active, batch, now);
                throw new BusinessRuleException("funding.waiting_for_holds", block == "WaitingForSignatures"
                    ? "Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước." + (until is { } at ? $" Xem lại sau {VietnamTime(at)}." : "")
                    : $"Phần còn trống của lô đang được người khác giữ chỗ. Thử lại sau {VietnamTime(until!.Value)}.");
        }

        // Quy đổi % làm tròn tới đồng nên có thể lệch 1 đồng so với mức cho phép.
        if (byPct && Math.Abs(amount - room.Min) == 1) amount = room.Min;
        else if (byPct && Math.Abs(amount - room.Max) == 1) amount = room.Max;

        if (batch.TargetCapital - confirmed < batch.MinContribution && amount != room.Min)
            throw new BusinessRuleException("funding.must_take_remainder",
                $"Lô chỉ còn thiếu {Vnd(room.Min)}. Hãy góp đúng số tiền này.");
        if (amount < room.Min)
            throw new BusinessRuleException("funding.below_min_contribution", $"Số tiền góp tối thiểu là {Vnd(room.Min)}.");
        if (amount > room.Max)
            throw own == room.Max
                ? new BusinessRuleException("funding.over_investor_limit", $"{ownMessage}.")
                : new BusinessRuleException("funding.over_max_capital", RemainingMessage(room.Max));
        return amount;
    }

    /// <summary>
    /// Phần còn trống của Lô đang bị khoản giữ chỗ chiếm: đang chờ việc gì và khi nào nên xem lại. Trang góp vốn và lời từ chối cùng dùng hàm này.
    /// Khoản chưa trả tiền nhả chỗ lúc hết giờ giữ; khoản đã trả tiền ngã ngũ ở hạn người nuôi ký (ký xong, hoặc nhà đầu tư rút lại được).
    /// Khoản đã quá hạn ký thì không còn mốc nào để hẹn, nên thời điểm có thể null khi mọi khoản đều đã trả tiền.
    /// </summary>
    private static (string Block, DateTimeOffset? Until) WaitFor(IReadOnlyCollection<Contribution> active, Batch batch, DateTimeOffset now)
    {
        var holds = active.Where(c => c.Status == "Reserved").ToList();
        var until = holds.Select(c => ContributionConfirmation.OperatorSignDueAt(c, batch, now) ?? c.ExpiresAt)
            .Where(at => at > now).Min(at => (DateTimeOffset?)at);
        return (holds.All(c => c.PaidAt is not null) ? "WaitingForSignatures" : "WaitingForHolds", until);
    }

    private static FundingRoom RoomFor(Batch batch, decimal confirmed, decimal reserved, decimal mine)
        => FundingPolicy.Room((long)batch.TargetCapital, (long)batch.MinContribution, (long)batch.MaxInvestorContribution!.Value,
            (long)confirmed, (long)reserved, (long)mine);

    private async Task EnsureNoActiveReservationAsync(long batchId, long investorId, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.Contributions.AnyAsync(c => c.BatchId == batchId && c.InvestorId == investorId
                && c.Status == "Reserved" && c.ExpiresAt > now, ct))
            throw new ConflictException("funding.reservation_exists", "Bạn đang giữ chỗ ở lô này. Hoàn tất hoặc huỷ khoản đó trước khi giữ chỗ mới.");
    }

    /// <summary>Nhà đầu tư chưa được giữ chỗ lại ở Lô: tới <paramref name="Until"/> mới được, và lời từ chối nếu vẫn thử.</summary>
    private sealed record ReserveBlock(DateTimeOffset Until, string Code, string Message);

    /// <summary>
    /// Giữ chỗ rồi không chuyển tiền nhiều lần thì phải chờ, để phần vốn không bị một người giữ mãi. Null là được giữ chỗ.
    /// Giờ trang góp vốn báo trước và lời từ chối đều lấy từ đây nên luôn khớp nhau. Mỗi loại Lô có một cách đếm, không cộng dồn.
    /// </summary>
    private Task<ReserveBlock?> ReserveBlockAsync(Batch batch, long investorId, DateTimeOffset now, CancellationToken ct)
        => batch.FundingPolicyVersion is null
            ? UnpaidReservationBlockAsync(batch.BatchId, investorId, now, ct)
            : AbandonedHoldBlockAsync(batch.BatchId, investorId, now, ct);

    private async Task EnsureNotBlockedAsync(Batch batch, long investorId, DateTimeOffset now, CancellationToken ct)
    {
        if (await ReserveBlockAsync(batch, investorId, now, ct) is { } block) throw new BusinessRuleException(block.Code, block.Message);
    }

    /// <summary>
    /// Lô theo quy tắc cũ. Đếm các lượt giữ chỗ trong <see cref="FundingOptions.UnpaidReservationWindowHours"/> giờ gần nhất đã
    /// hết hạn hoặc tự huỷ mà chưa từng nhận được tiền; đủ <see cref="FundingOptions.MaxUnpaidReservations"/> lượt thì chờ tới khi
    /// lượt cũ nhất ra khỏi khoảng đó. Khoản đã trả tiền (kể cả sau đó hết hạn vì thiếu chữ ký và được hoàn) không tính.
    /// </summary>
    private async Task<ReserveBlock?> UnpaidReservationBlockAsync(long batchId, long investorId, DateTimeOffset now, CancellationToken ct)
    {
        var max = options.Value.MaxUnpaidReservations;
        var window = TimeSpan.FromHours(options.Value.UnpaidReservationWindowHours);
        if (max <= 0 || window <= TimeSpan.Zero) return null;
        var since = now - window;
        var unpaid = await db.Contributions.AsNoTracking()
            .Where(c => c.BatchId == batchId && c.InvestorId == investorId && c.ReservedAt > since
                        && (c.Status == "Expired" || (c.Status == "Reserved" && c.ExpiresAt <= now))
                        && !db.PaymentRequests.Any(r => r.ContributionId == c.ContributionId
                                                        && r.Purpose == PaymentPurposes.Contribution && r.Status == "Paid"))
            .OrderBy(c => c.ReservedAt)
            .Select(c => c.ReservedAt)
            .ToListAsync(ct);
        if (unpaid.Count < max) return null;
        var until = unpaid[unpaid.Count - max] + window;
        return new(until, "funding.reservation_limit",
            $"Bạn đã giữ chỗ {max} lần ở Lô này mà chưa chuyển khoản. Bạn giữ chỗ lại được sau {VietnamTime(until)}.");
    }

    /// <summary>Lô ký trước trả sau. Giữ chỗ rồi bỏ quá <see cref="FundingPolicy.MaxAbandonedHolds"/> lần thì chờ
    /// <see cref="FundingPolicy.AbandonedHoldWaitHours"/> giờ sau lần bỏ cuối. Huỷ sớm (để sửa số tiền) và khoản đã chuyển đủ tiền không tính.</summary>
    private async Task<ReserveBlock?> AbandonedHoldBlockAsync(long batchId, long investorId, DateTimeOffset now, CancellationToken ct)
    {
        // Reserved đã quá hạn là khoản job hết hạn giữ chỗ chưa kịp đổi trạng thái.
        // paid_at chỉ ghi khi tiền về lúc còn giữ chỗ; tiền về trễ (được hoàn lại) nhận ra qua giao dịch chuyển đủ số tiền của mã.
        var lapsed = await db.Contributions.AsNoTracking()
            .Where(c => c.BatchId == batchId && c.InvestorId == investorId && c.PaidAt == null
                        && (c.Status == "Expired" || (c.Status == "Reserved" && c.ExpiresAt <= now))
                        && !db.ProviderTransactions.Any(t => t.Direction == "In" && t.PaymentRequest!.ContributionId == c.ContributionId
                                                             && t.Amount == t.PaymentRequest.Amount))
            .Select(c => new { c.ReservedAt, c.ExpiresAt })
            .ToListAsync(ct);
        // Khi huỷ, expires_at được đặt bằng giờ huỷ, nên hiệu này là thời gian đã thực giữ chỗ.
        var abandoned = lapsed.Where(c => c.ExpiresAt - c.ReservedAt > TimeSpan.FromMinutes(FundingPolicy.ShortHoldMinutes)).ToList();
        if (abandoned.Count <= FundingPolicy.MaxAbandonedHolds) return null;
        var until = abandoned.Max(c => c.ExpiresAt).AddHours(FundingPolicy.AbandonedHoldWaitHours);
        return now >= until ? null : new(until, "funding.too_many_abandoned_holds",
            $"Bạn đã giữ chỗ rồi bỏ {abandoned.Count} lần ở lô này. Bạn giữ chỗ lại được sau {VietnamTime(until)}.");
    }

    public Task CancelAsync(long contributionId, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var investor = await RequireInvestorAsync(ct);
            var contribution = await db.Contributions.Include(c => c.Batch).SingleOrDefaultAsync(c => c.ContributionId == contributionId, ct)
                               ?? throw new NotFoundException("contribution.not_found", "Không tìm thấy khoản góp.");
            if (contribution.InvestorId != investor.UserId)
                throw new ForbiddenException("contribution.not_owner", "Khoản góp này không phải của bạn.");
            var now = Now();
            if (contribution.Status != "Reserved" || contribution.ExpiresAt <= now
                || await db.PaymentRequests.AnyAsync(r => r.ContributionId == contributionId && r.Status == "Paid", ct))
                throw new BusinessRuleException("contribution.not_cancellable", "Chỉ huỷ được khoản đang giữ chỗ và chưa thanh toán.");

            // CSDL không có trạng thái "Cancelled" cho khoản góp: huỷ = hết hạn ngay
            contribution.Status = "Expired";
            contribution.ExpiresAt = now;
            contribution.UpdatedAt = now;
            foreach (var request in await db.PaymentRequests.Where(r => r.ContributionId == contributionId && r.Status == "Pending").ToListAsync(ct))
            {
                request.Status = "Cancelled";
                request.UpdatedAt = now;
            }
            await audit.WriteAsync("contribution", contributionId, "cancel_reservation", new { status = "Reserved" },
                new { status = "Expired", reason = "Nhà đầu tư huỷ giữ chỗ" }, now, ct);
            // Khoản này chưa có tiền (đã kiểm tra ở trên), nên Lô ký trước trả sau huỷ cả bản giấy Admin đã nhận
            await ContractVoiding.VoidUnsignedAsync(db, audit, [contributionId], "Nhà đầu tư huỷ giữ chỗ", now, ct,
                includeFullySigned: contribution.Batch.FundingPolicyVersion is not null);
        }, ct);

    // ---------- Chuyển tiền ----------

    /// <summary>
    /// Màn 4: mã VietQR cho khoản đang giữ chỗ, chuyển thẳng vào tài khoản chuyên dùng của lô; mã hết hạn cùng lúc với
    /// giữ chỗ. Lô ký trước trả sau chỉ cấp mã khi nhà đầu tư đã ký (VNPay cũng dùng mã này).
    /// Đang còn yêu cầu chờ thanh toán thì trả lại đúng yêu cầu đó (Created = false), không sinh mã mới:
    /// mỗi khoản góp chỉ có một mã đang hiệu lực, quét mã cũ vẫn khớp.
    /// </summary>
    public Task<(PaymentRequestResponse Payment, bool Created)> RequestPaymentAsync(long contributionId, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var investor = await RequireInvestorAsync(ct);
            var contribution = await db.Contributions.Include(c => c.Batch).ThenInclude(b => b.BatchAccount)
                                   .SingleOrDefaultAsync(c => c.ContributionId == contributionId, ct)
                               ?? throw new NotFoundException("contribution.not_found", "Không tìm thấy khoản góp.");
            if (contribution.InvestorId != investor.UserId)
                throw new ForbiddenException("contribution.not_owner", "Khoản góp này không phải của bạn.");
            var now = Now();
            if (contribution.Status != "Reserved" || contribution.ExpiresAt <= now)
                throw new BusinessRuleException("contribution.not_payable",
                    "Khoản góp không còn được giữ chỗ (đã hết hạn, đã huỷ hoặc đã thanh toán). Giữ chỗ lại nếu vẫn muốn góp.");
            var batch = contribution.Batch;
            // Đã trả xong mà hợp đồng chưa đủ chữ ký thì khoản vẫn giữ chỗ (BR-072): trả lại đúng yêu cầu đã trả, không sinh mã mới để trả lần hai.
            var paid = await db.PaymentRequests
                .Where(r => r.ContributionId == contributionId && r.Purpose == PaymentPurposes.Contribution && r.Status == "Paid")
                .OrderByDescending(r => r.PaymentRecordId)
                .FirstOrDefaultAsync(ct);
            if (paid is not null && batch.BatchAccount is { } paidAccount)
                return (await payments.DescribeAsync(paid, paidAccount, batch.BatchCode, ct), false);
            if (batch.FundingPolicyVersion is not null && !await ContributionConfirmation.IsInvestorSignedAsync(db, contributionId, ct))
                throw new BusinessRuleException("contribution.sign_first", "Bạn cần ký hợp đồng trước khi chuyển khoản.");
            if (!IsOpen(batch, now))
                throw new BusinessRuleException("funding.not_open", "Lô này hiện không nhận góp vốn.");
            if (batch.BatchAccount is not { Status: "Open" } account)
                throw new BusinessRuleException("funding.batch_account_unavailable", $"Lô {batch.BatchCode} chưa có tài khoản chuyên dùng để nhận tiền.");

            var pending = await db.PaymentRequests
                .Where(r => r.ContributionId == contributionId && r.Status == "Pending" && r.ExpiresAt > now)
                .OrderByDescending(r => r.PaymentRecordId)
                .FirstOrDefaultAsync(ct);
            if (pending is not null)
                return (await payments.DescribeAsync(pending, account, batch.BatchCode, ct), false);

            var created = await payments.CreateAsync(PaymentPurposes.Contribution, contribution.Amount, account.BatchRecordId,
                account.ProviderAccountNo, contribution.ExpiresAt, PaymentTarget.ForContribution(contributionId), null, ct);
            await db.SaveChangesAsync(ct);
            var request = created.Request;
            await audit.WriteAsync("payment_request", request.PaymentRecordId, "create", null,
                new { request.Purpose, request.ReferenceCode, amount = (long)request.Amount, contributionId, request.ExpiresAt }, now, ct);
            return (payments.Describe(created, account, batch.BatchCode), true);
        }, ct);

    public async Task<IReadOnlyList<ContributionResponse>> MineAsync(CancellationToken ct)
    {
        var investor = await RequireInvestorAsync(ct);
        var now = clock.GetUtcNow();
        var rows = await db.Contributions.AsNoTracking().Include(c => c.Batch)
            .Where(c => c.InvestorId == investor.UserId)
            .OrderByDescending(c => c.ReservedAt)
            .ToListAsync(ct);
        var ids = rows.Select(c => c.ContributionId).ToList();
        var paid = (await db.PaymentRequests.AsNoTracking()
                .Where(r => r.ContributionId != null && ids.Contains(r.ContributionId.Value)
                            && r.Purpose == PaymentPurposes.Contribution && r.Status == "Paid")
                .Select(r => r.ContributionId!.Value)
                .ToListAsync(ct))
            .ToHashSet();
        var signed = (await db.InvestmentContracts.AsNoTracking()
                .Where(c => ids.Contains(c.ContributionId)).Where(ContributionConfirmation.InvestorSigned)
                .Select(c => c.ContributionId)
                .ToListAsync(ct))
            .ToHashSet();
        return rows.Select(c => ToResponse(c, c.Batch, now, paid.Contains(c.ContributionId), signed.Contains(c.ContributionId))).ToList();
    }

    // ---------- Dùng chung ----------

    private sealed record InvestorInfo(long UserId, bool KycVerified, bool HasIdNumber, string? PartyType);

    private async Task<InvestorInfo> RequireInvestorAsync(CancellationToken ct)
    {
        if (!me.IsInRole(Roles.Investor))
            throw new ForbiddenException("auth.investor_only", "Chỉ nhà đầu tư mới góp vốn được.");
        var userId = me.UserId;
        var investor = await (from i in db.Investors.AsNoTracking()
            where i.UserId == userId
            join party in db.Parties on i.User.PartyId equals (long?)party.PartyId into parties
            from party in parties.DefaultIfEmpty()
            select new { i.UserId, i.VerificationStatus, HasIdNumber = i.IdNumberDigest != null, UserStatus = i.User.Status, PartyType = party != null ? party.PartyType : null })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("funding.investor_not_found", "Không tìm thấy hồ sơ nhà đầu tư.");
        if (investor.UserStatus == "Locked")
            throw new ForbiddenException("auth.locked", "Tài khoản đã bị khoá.");
        return new InvestorInfo(investor.UserId, investor.VerificationStatus == "Verified", investor.HasIdNumber, investor.PartyType);
    }

    private async Task<bool> IsOperatorUserAsync(long userId, CancellationToken ct)
        => me.IsInRole(Roles.OperatorMember)
           || await db.AppUserRoles.AnyAsync(r => r.UserId == userId && r.RoleCode == Roles.OperatorMember, ct)
           || await db.OperatorMembers.AnyAsync(m => m.UserId == userId, ct);

    private async Task<bool> IsBlockedByOperatorAsync(long userId, string? partyType, CancellationToken ct)
        => await IsOperatorUserAsync(userId, ct) || (partyType is not null && partyType != "Individual");

    private async Task<RiskDisclosure> ActiveDisclosureAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await db.RiskDisclosures.AsNoTracking()
                   .Where(r => r.Status == "Active" && r.EffectiveFrom <= now)
                   .OrderByDescending(r => r.EffectiveFrom)
                   .FirstOrDefaultAsync(ct)
               ?? throw new NotFoundException("funding.no_active_disclosure", "Chưa có bản công bố rủi ro đang hiệu lực.");
    }

    private async Task<bool> HasAcknowledgedActiveAsync(long investorId, CancellationToken ct)
    {
        var rd = await ActiveDisclosureAsync(ct);
        return await db.RiskAcknowledgements.AnyAsync(a => a.InvestorId == investorId && a.RiskDisclosureId == rd.ContractRecordId, ct);
    }

    /// <summary>Đã chốt vốn (job TH-07, kể cả chốt sớm khi đủ max_capital) thì không nhận giữ chỗ nữa dù chưa tới hạn.</summary>
    private static bool IsOpen(Batch batch, DateTimeOffset now)
        => batch.Status == "Funding" && batch.CapitalClosedAt == null && batch.FundingOpenAt <= now && batch.FundingDeadline > now;

    /// <summary>Khoản đang giữ chỗ mà đã quá hạn hiển thị là Expired ngay (job TH-07 sẽ đổi hẳn trong CSDL).</summary>
    private static ContributionResponse ToResponse(Contribution c, Batch batch, DateTimeOffset now, bool paid, bool investorSigned)
    {
        var status = c.Status == "Reserved" && c.ExpiresAt <= now ? "Expired" : c.Status;
        var signDueAt = ContributionConfirmation.OperatorSignDueAt(c, batch, now);
        return new ContributionResponse(
            c.ContributionId, batch.BatchCode, batch.Title, (long)c.Amount, status,
            c.ReservedAt, c.ExpiresAt, c.ConfirmedAt, paid || c.Status == "Confirmed",
            investorSigned, c.PaidAt, signDueAt, CanWithdraw: signDueAt <= now);
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());

    private static string Vnd(decimal amount) => string.Format(Vi, "{0:N0} đ", amount);

    /// <summary>Giờ Việt Nam được thử lại, làm tròn lên phút để người quay lại đúng giờ này không bị từ chối lần nữa.</summary>
    private static string VietnamTime(DateTimeOffset at)
        => at.AddTicks(TimeSpan.TicksPerMinute - 1).ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm 'ngày' dd/MM/yyyy", Vi);

    private const string BatchFullMessage = "Lô đã nhận đủ vốn tối đa.";

    private static string RemainingMessage(decimal remaining) => $"Lô chỉ còn nhận tối đa {Vnd(remaining)}.";

    private static NotFoundException BatchNotFound() => new("batch.not_found", "Không tìm thấy lô.");
}
