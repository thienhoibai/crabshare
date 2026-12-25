using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Funding;

/// <summary>Bảng vốn vào theo lô cho AdminFinance (TH-07): đã giữ chỗ / đã xác nhận / mục tiêu, trạng thái chốt vốn, số lệnh hoàn.
/// Lô đang gọi vốn, Lô đã huỷ, và Lô đã mở mà còn lệnh hoàn tiền góp chưa xong; hoàn xong thì Lô đã mở rời bảng.</summary>
public sealed class FundingAdminService(AppDbContext db, TimeProvider clock)
{
    public async Task<AdminFundingPage> ListAsync(AdminFundingQuery filter, PageQuery paging, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var refunds = Refunds();
        var openRefunds = refunds.Where(i => i.Status != "Succeeded");
        var all = db.Batches.AsNoTracking()
            .Where(b => b.Status == "Funding" || b.Status == "Cancelled" || openRefunds.Any(i => i.BatchAccount.BatchId == b.BatchId));
        // Rank là thứ tự trên trang: Lô quá hạn chờ chốt trước, rồi đang mở, chưa mở, đã chốt, đã huỷ. Phải khớp với Stage() bên dưới.
        var ranked = all.Select(b => new
        {
            Batch = b,
            Rank = b.Status == "Cancelled" ? 4 : b.CapitalClosedAt != null || b.Status != "Funding" ? 3
                : b.FundingDeadline <= now ? 0 : b.FundingOpenAt > now ? 2 : 1,
        });
        var query = ranked;
        if (filter.Stage is { } stage)
        {
            var rank = Array.IndexOf(Stages, stage);
            query = query.Where(x => x.Rank == rank);
        }
        if (filter.Term() is { } term)
            query = query.Where(x => x.Batch.BatchCode.Contains(term) || EF.Functions.Collate(x.Batch.Title, PagingExtensions.NoAccent).Contains(term)
                || EF.Functions.Collate(x.Batch.Operator.LegalName, PagingExtensions.NoAccent).Contains(term));

        var page = await query.OrderBy(x => x.Rank).ThenBy(x => x.Batch.FundingDeadline).ThenBy(x => x.Batch.BatchId)
            .Select(x => x.Batch)
            .Select(b => new
            {
                b.BatchCode, b.Title, OperatorName = b.Operator.LegalName, b.Status,
                b.MinViableCapital, b.TargetCapital, b.MaxCapital, b.FundingOpenAt, b.FundingDeadline, b.CapitalClosedAt, b.TotalConfirmedCapital,
                Confirmed = b.Contributions.Where(c => c.Status == "Confirmed").Sum(c => (decimal?)c.Amount) ?? 0,
                Reserved = b.Contributions.Where(c => c.Status == "Reserved" && c.ExpiresAt > now).Sum(c => (decimal?)c.Amount) ?? 0,
                Investors = b.Contributions.Where(c => c.Status == "Confirmed").Select(c => c.InvestorId).Distinct().Count(),
                Refunds = refunds.Count(i => i.BatchAccount.BatchId == b.BatchId),
                RefundsOpen = openRefunds.Count(i => i.BatchAccount.BatchId == b.BatchId),
            })
            .ToPagedAsync(paging, ct);
        var items = page.Items
            .Select(r => new AdminFundingBatch(
                r.BatchCode, r.Title, r.OperatorName, r.Status,
                Stage(r.Status, r.CapitalClosedAt, r.FundingOpenAt, r.FundingDeadline, now),
                (long)r.MinViableCapital, (long)r.TargetCapital, (long)r.MaxCapital, (long)r.Confirmed, (long)r.Reserved, r.Investors,
                r.FundingOpenAt, r.FundingDeadline, r.CapitalClosedAt, r.TotalConfirmedCapital is { } total ? (long)total : null,
                r.Refunds, r.RefundsOpen))
            .ToList();

        var stages = await ranked.GroupBy(x => x.Rank).Select(g => new { Rank = g.Key, Count = g.Count() }).ToListAsync(ct);
        var confirmed = await db.Contributions.Where(c => c.Status == "Confirmed" && c.Batch.Status == "Funding").SumAsync(c => (decimal?)c.Amount, ct) ?? 0;
        var refundsOpen = await openRefunds.CountAsync(ct);
        return new AdminFundingPage(items, page.Page, page.PageSize, page.Total, new AdminFundingSummary(
            stages.SingleOrDefault(s => Stages[s.Rank] == "Open")?.Count ?? 0, stages.SingleOrDefault(s => Stages[s.Rank] == "AwaitingClose")?.Count ?? 0,
            (long)confirmed, refundsOpen));
    }

    /// <summary>Lệnh hoàn thuộc bảng này: hoàn tiền góp ở mọi Lô, và mọi lệnh hoàn (kể cả cọc đặt trước) của Lô đang gọi vốn hoặc đã huỷ.
    /// Hoàn đơn hàng của Lô đã mở không thuộc gọi vốn nên không tính.</summary>
    private IQueryable<PaymentInstruction> Refunds() => db.PaymentInstructions.AsNoTracking().Where(i => i.InstructionType == "Refund"
        && (i.ContributionId != null || i.BatchAccount.Batch.Status == "Funding" || i.BatchAccount.Batch.Status == "Cancelled"));

    /// <summary>Vị trí trong mảng là thứ tự ưu tiên trên trang.</summary>
    private static readonly string[] Stages = ["AwaitingClose", "Open", "Scheduled", "CapitalClosed", "Cancelled"];

    private static string Stage(string status, DateTimeOffset? capitalClosedAt, DateTimeOffset? openAt, DateTimeOffset? deadline, DateTimeOffset now)
    {
        if (status == "Cancelled") return "Cancelled";
        if (capitalClosedAt is not null || status != "Funding") return "CapitalClosed";
        if (deadline <= now) return "AwaitingClose";
        return openAt > now ? "Scheduled" : "Open";
    }
}

/// <param name="Stage">
/// <c>Scheduled</c> chưa tới giờ mở · <c>Open</c> đang nhận góp · <c>AwaitingClose</c> đã qua hạn, chờ job chốt ·
/// <c>CapitalClosed</c> đã chốt vốn, chỉ hiện khi còn lệnh hoàn tiền góp chưa xong · <c>Cancelled</c> đã huỷ.
/// </param>
/// <param name="RefundCount">Lệnh hoàn tiền góp của Lô; Lô đang gọi vốn hoặc đã huỷ thì tính cả hoàn cọc đặt trước.</param>
/// <param name="RefundOpenCount">Lệnh hoàn chưa được trung gian báo thành công.</param>
public sealed record AdminFundingBatch(
    string BatchCode, string Title, string OperatorName, string Status, string Stage,
    long MinViableCapital, long TargetCapital, long MaxCapital, long ConfirmedCapital, long ReservedCapital, int InvestorCount,
    DateTimeOffset? FundingOpenAt, DateTimeOffset? FundingDeadline, DateTimeOffset? CapitalClosedAt, long? TotalConfirmedCapital,
    int RefundCount, int RefundOpenCount);

/// <summary>Bộ lọc bảng vốn. Q tìm theo mã Lô, tên Lô, tên trại.</summary>
public sealed class AdminFundingQuery : SearchQuery
{
    [AllowedValues(null, "AwaitingClose", "Open", "Scheduled", "CapitalClosed", "Cancelled")]
    public string? Stage { get; set; }
}

/// <summary>Số liệu của cả bảng, không theo bộ lọc. ConfirmedCapital chỉ tính Lô đang gọi vốn; RefundOpenCount tính cả lệnh hoàn tiền góp của Lô đã mở.</summary>
public sealed record AdminFundingSummary(int OpenCount, int AwaitingCloseCount, long ConfirmedCapital, int RefundOpenCount);
public sealed record AdminFundingPage(IReadOnlyList<AdminFundingBatch> Items, int Page, int PageSize, int Total, AdminFundingSummary Summary);
