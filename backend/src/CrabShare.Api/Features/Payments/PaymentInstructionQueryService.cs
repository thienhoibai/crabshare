using CrabShare.Api.Features.Batches;
using System.Linq.Expressions;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>Danh sách lệnh chi cho admin đối soát (UC40): lọc theo loại, trạng thái, lô, từ khoá. Mới nhất trước, theo trang.</summary>
public sealed class PaymentInstructionQueryService(AppDbContext db)
{
    /// <summary>Một lệnh chi cho web; dùng chung với PayoutSendService (trả về lệnh vừa gửi).</summary>
    public static readonly Expression<Func<PaymentInstruction, PaymentInstructionResponse>> Projection = i => new PaymentInstructionResponse(
        i.PaymentRecordId, i.InstructionType, (long)i.Amount, i.Status, i.BatchAccount.Batch.BatchCode,
        i.ContributionId != null ? i.Contribution!.Investor.User.FullName
            : i.OrderId != null ? i.Order!.RecipientName
            : i.SettlementLineId != null ? i.SettlementLine!.Investor.User.FullName
            : i.TrancheId != null ? i.BatchAccount.Batch.Operator.LegalName
            : i.ProcurementOrderId != null ? i.PayoutAccount!.AccountHolderName
            : null,
        i.ContributionId, i.OrderId, i.TrancheId, i.Tranche != null ? i.Tranche.TrancheNo : null, i.SettlementLineId,
        i.BeneficiaryNote, i.CreatedAt, i.SentAt, i.CompletedAt);

    /// <summary>Các loại lệnh do việc duyệt quyết toán lập ra (BR-201, BR-207).</summary>
    private static readonly string[] SettlementTypes = ["PlatformFee", "Payout", "Commission", "SupplierPayout"];

    public async Task<PaymentInstructionPage> ListAsync(PaymentInstructionQuery query, PageQuery paging, CancellationToken ct)
    {
        var rows = db.PaymentInstructions.AsNoTracking();
        IReadOnlyList<StatusCount> statuses = [];
        if (query.SettlementId is { } settlementId)
        {
            // Lệnh chi không giữ mã bảng quyết toán: nhận ra bằng Lô, loại lệnh và thời điểm duyệt.
            rows = rows.Where(i => SettlementTypes.Contains(i.InstructionType)
                && db.Settlements.Any(s => s.SettlementRecordId == settlementId && s.BatchId == i.BatchAccount.BatchId
                    && s.ApprovedAt != null && i.CreatedAt >= s.ApprovedAt));
            statuses = await rows.GroupBy(i => i.Status).Select(g => new StatusCount(g.Key, g.Count())).ToListAsync(ct);
        }
        if (!string.IsNullOrWhiteSpace(query.Type)) rows = rows.Where(i => i.InstructionType == query.Type);
        if (!string.IsNullOrWhiteSpace(query.Status)) rows = rows.Where(i => i.Status == query.Status);
        if (!string.IsNullOrWhiteSpace(query.BatchCode)) rows = rows.Where(i => i.BatchAccount.Batch.BatchCode == query.BatchCode);
        rows = rows.InDays(query, i => i.CreatedAt);
        foreach (var (word, code) in query.Words())
        {
            var id = PagingExtensions.AsId(code);
            var amount = PagingExtensions.AsAmount(word);
            var lots = db.Batches.Matching(word);
            rows = rows.Where(i => i.PaymentRecordId == id || i.Amount == amount || lots.Any(b => b.BatchId == i.BatchAccount.BatchId)
                || EF.Functions.Collate(i.BeneficiaryNote!, PagingExtensions.NoAccent).Contains(word)
                || EF.Functions.Collate(i.Contribution!.Investor.User.FullName, PagingExtensions.NoAccent).Contains(word)
                || EF.Functions.Collate(i.Order!.RecipientName, PagingExtensions.NoAccent).Contains(word)
                || EF.Functions.Collate(i.SettlementLine!.Investor.User.FullName, PagingExtensions.NoAccent).Contains(word));
        }
        var page = await rows.OrderByDescending(i => i.PaymentRecordId).Select(Projection).ToPagedAsync(paging, ct);
        var totals = await db.PaymentInstructions.Where(i => i.Status == "Created" || i.Status == "Failed")
            .GroupBy(i => i.Status).Select(g => new { Status = g.Key, Count = g.Count(), Amount = g.Sum(i => i.Amount) }).ToListAsync(ct);
        var waiting = totals.SingleOrDefault(t => t.Status == "Created");
        var named = await LotNames.ForAsync(db, page.Items.Select(i => i.Note), ct);
        return new PaymentInstructionPage(page.Items.Select(i => i with { Note = i.Note is { } note ? named(note) : null }).ToList(), page.Page, page.PageSize, page.Total,
            new PaymentInstructionSummary(waiting?.Count ?? 0, (long)(waiting?.Amount ?? 0), totals.SingleOrDefault(t => t.Status == "Failed")?.Count ?? 0),
            statuses);
    }
}
