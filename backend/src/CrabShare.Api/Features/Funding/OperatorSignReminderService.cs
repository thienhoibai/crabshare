using CrabShare.Api.Common.Alerts;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Contracts;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Funding;

/// <summary>
/// Lô ký trước trả sau: tiền của nhà đầu tư đã về thì mời người nuôi ký (mốc 1), sau 12 giờ nhắc lại (mốc 2), quá hạn ký thì cảnh báo Admin
/// và báo nhà đầu tư được chọn chờ tiếp hoặc rút lại (mốc 3). Mỗi lượt chỉ gửi mốc mới nhất đã tới, mốc bị lỡ thì bỏ qua.
/// Mốc 1 cũng là tin duy nhất báo tiền về cho người nuôi: webhook không báo riêng khoản còn chờ họ ký (PaymentEmailNotifier).
/// Mốc được lưu trong transaction rồi mới gửi, nên chạy lại hoặc chạy trùng không gửi hai lần; thư gửi lỗi thì không gửi lại.
/// </summary>
public sealed class OperatorSignReminderService(AppDbContext db, IAuditLog audit, TimeProvider clock, IAlertRaiser alerts,
    IWorkflowEmailNotifier emailNotifier, ILogger<OperatorSignReminderService> log)
{
    private const byte Invited = 1, Reminded = 2, Overdue = 3;

    /// <summary>Số hợp đồng tối đa nêu tên trong một cảnh báo (nội dung cảnh báo dài tối đa 300 ký tự).</summary>
    private const int MaxContractsInAlert = 10;

    private sealed record Notice(long ContractId, byte Stage, DateTimeOffset DueAt);

    /// <summary>Một lượt của job. Trả về số khoản vừa chuyển mốc. Khoản lỗi không chặn khoản khác.</summary>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = Now();
        var waiting = await db.Contributions.AsNoTracking().Include(c => c.Batch).Include(c => c.InvestmentContract)
            .Where(c => c.Status == "Reserved" && c.ExpiresAt > now && c.PaidAt != null && c.SignNoticeStage < Overdue
                        && c.Batch.FundingPolicyVersion != null)
            .OrderBy(c => c.PaidAt).ToListAsync(ct);
        var count = 0;
        // Xét trước ngoài transaction để lượt không có gì tới mốc thì không khoá chuỗi audit
        foreach (var id in waiting.Where(c => NextNotice(c, now) is not null).Select(c => c.ContributionId))
            try
            {
                if (await AdvanceAsync(id, ct) is not { } notice) continue;
                count++;
                if (notice.Stage == Overdue) await emailNotifier.NotifyOperatorSignatureOverdueAsync(notice.ContractId, ct);
                else await emailNotifier.NotifyOperatorSignatureDueAsync(notice.ContractId, notice.DueAt, reminder: notice.Stage == Reminded, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Không nhắc ký được khoản góp #{ContributionId}, sẽ thử lại ở lượt sau nếu mốc chưa lưu", id);
            }
        return count;
    }

    /// <summary>Lưu mốc mới của một khoản. Trả null khi không còn gì để gửi: lượt khác đã gửi, người nuôi vừa ký hoặc nhà đầu tư vừa rút.</summary>
    private Task<Notice?> AdvanceAsync(long contributionId, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var now = Now();
        var contribution = await db.Contributions.Include(c => c.Batch).Include(c => c.InvestmentContract)
            .SingleAsync(c => c.ContributionId == contributionId, ct);
        if (NextNotice(contribution, now) is not { } notice) return null;

        var before = contribution.SignNoticeStage;
        contribution.SignNoticeStage = notice.Stage;
        contribution.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        if (notice.Stage == Overdue) await AlertAdminAsync(contribution.BatchId, ct);
        await audit.WriteAsync("contribution", contributionId, "sign_notice", new { stage = before }, new { stage = notice.Stage, notice.DueAt }, now, ct);
        return notice;
    }, ct);

    /// <summary>Mốc mới nhất đã tới mà chưa gửi; null khi chưa có gì để gửi. Cần nạp sẵn Batch và InvestmentContract.</summary>
    private static Notice? NextNotice(Contribution c, DateTimeOffset now)
    {
        if (c.InvestmentContract is not { } contract || ContributionConfirmation.OperatorSignDueAt(c, c.Batch, now) is not { } dueAt) return null;
        var stage = dueAt <= now ? Overdue
            : c.PaidAt!.Value.AddHours(FundingPolicy.OperatorRemindHours) <= now ? Reminded
            : Invited;
        if (stage <= c.SignNoticeStage) return null;
        // Bản ký tay đang chờ Admin đối chiếu thì người nuôi không ký số được, nên không mời họ ký
        if (stage != Overdue && ContractService.IsScanPending(contract)) return null;
        return new Notice(contract.ContractRecordId, stage, dueAt);
    }

    /// <summary>Mỗi Lô chỉ có một cảnh báo loại này đang mở và nội dung mới thay nội dung cũ, nên nêu mọi hợp đồng đang quá hạn ký của Lô.
    /// Nhà đầu tư của Lô cũng đọc được cảnh báo, nên không ghi tên người góp.</summary>
    private async Task AlertAdminAsync(long batchId, CancellationToken ct)
    {
        var late = await db.Contributions.Where(c => c.BatchId == batchId && c.Status == "Reserved" && c.SignNoticeStage == Overdue)
            .OrderBy(c => c.PaidAt).Select(c => c.InvestmentContract!.ContractNo).ToListAsync(ct);
        var more = late.Count > MaxContractsInAlert ? $" và {late.Count - MaxContractsInAlert} hợp đồng khác" : "";
        await alerts.RaiseAsync(batchId, AlertType.MilestoneDelay, AlertSeverity.High,
            $"{late.Count} khoản góp đã trả tiền mà người nuôi chưa ký sau 24 giờ: {string.Join(", ", late.Take(MaxContractsInAlert))}{more}.",
            TimeSpan.FromHours(1), ct);
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}
