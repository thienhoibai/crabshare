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
/// Lô ký trước trả sau: tới giữa khoảng từ khi tiền về tới hạn ký (12 giờ khi có đủ 24 giờ) mà người nuôi chưa ký thì nhắc họ (mốc 2),
/// quá hạn ký thì cảnh báo Admin và báo nhà đầu tư được chọn chờ tiếp hoặc rút lại (mốc 3). Mỗi lượt chỉ gửi mốc mới nhất đã tới, mốc bị lỡ
/// thì bỏ qua. Bản ký tay bị trả lại sau giờ nhắc thì tin trả lại đã mời ký, nên <see cref="ContractService.WithdrawScanAsync"/> tự ghi mốc 2.
/// Tin báo tiền về kèm lời mời ký do <see cref="Payments.PaymentWebhookService"/> gửi ngay lúc khớp tiền, không nằm ở đây (mốc 1 không còn dùng).
/// Mốc được lưu trong transaction rồi mới gửi, nên chạy lại hoặc chạy trùng không gửi hai lần; thư gửi lỗi thì không gửi lại.
/// </summary>
public sealed class OperatorSignReminderService(AppDbContext db, IAuditLog audit, TimeProvider clock, IAlertRaiser alerts,
    IWorkflowEmailNotifier emailNotifier, ILogger<OperatorSignReminderService> log)
{
    internal const byte Reminded = 2;
    private const byte Overdue = 3;

    /// <summary>Số hợp đồng tối đa nêu tên trong một cảnh báo (nội dung cảnh báo dài tối đa 300 ký tự).</summary>
    private const int MaxContractsInAlert = 10;

    private sealed record Notice(long ContractId, byte Stage, DateTimeOffset DueAt, bool ScanPending);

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
                if (notice.Stage == Overdue) await emailNotifier.NotifyOperatorSignatureOverdueAsync(notice.ContractId, notice.ScanPending, ct);
                else await emailNotifier.NotifyOperatorSignatureDueAsync(notice.ContractId, notice.DueAt, ct);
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
        if (dueAt > now && FundingPolicy.OperatorRemindAt(c.PaidAt!.Value, dueAt) > now) return null;
        var stage = dueAt <= now ? Overdue : Reminded;
        if (stage <= c.SignNoticeStage) return null;
        // Bản ký tay đang chờ Admin đối chiếu thì người nuôi không ký số được, nên không nhắc họ ký
        var scanPending = ContractService.IsScanPending(contract);
        if (stage == Reminded && scanPending) return null;
        return new Notice(contract.ContractRecordId, stage, dueAt, scanPending);
    }

    /// <summary>Mỗi Lô chỉ có một cảnh báo loại này đang mở và nội dung mới thay nội dung cũ, nên nêu mọi hợp đồng đang quá hạn ký của Lô.
    /// Hợp đồng có bản ký tay chờ đối chiếu là việc của chính Admin nên đứng trước và ghi riêng, không tính là người nuôi chưa ký.
    /// Nhà đầu tư của Lô cũng đọc được cảnh báo, nên không ghi tên người góp.</summary>
    private async Task AlertAdminAsync(long batchId, CancellationToken ct)
    {
        var late = await db.Contributions.Where(c => c.BatchId == batchId && c.Status == "Reserved" && c.SignNoticeStage == Overdue)
            .OrderBy(c => c.PaidAt).Select(c => c.InvestmentContract!).AsNoTracking().ToListAsync(ct);
        var groups = late.OrderByDescending(ContractService.IsScanPending).Take(MaxContractsInAlert).GroupBy(ContractService.IsScanPending)
            .Select(g => $"{(g.Key ? "bản ký tay chờ đối chiếu" : "người nuôi chưa ký")} {string.Join(", ", g.Select(c => c.ContractNo))}");
        var more = late.Count > MaxContractsInAlert ? $" và {late.Count - MaxContractsInAlert} khoản khác" : "";
        await alerts.RaiseAsync(batchId, AlertType.MilestoneDelay, AlertSeverity.High,
            $"{late.Count} khoản góp đã trả tiền quá 24 giờ: {string.Join("; ", groups)}{more}.", TimeSpan.FromHours(1), ct);
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());
}
