using CrabShare.Api.Common.Paging;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

/// <summary>Tìm và lọc Lô, dùng chung cho danh sách Lô và mọi danh sách có dòng thuộc về một Lô.</summary>
public static class BatchSearch
{
    /// <summary>
    /// Lô khớp một từ khoá: tên Lô, tên trại (không phân biệt dấu) hoặc mã Lô. Danh sách khác dùng làm truy vấn con, tạo ngoài biểu thức:
    /// <c>var lots = db.Batches.Matching(word); rows.Where(x => lots.Any(b => b.BatchId == x.BatchId))</c>.
    /// Số ngắn phải đứng riêng: "1" ra "tháng 1", không ra "tháng 12" hay mã có số 1 ở giữa.
    /// </summary>
    public static IQueryable<Batch> Matching(this IQueryable<Batch> batches, string word)
    {
        if (PagingExtensions.IsShortNumber(word))
        {
            var number = WholeNumber(word);
            return batches.Where(b => EF.Functions.Like(" " + b.BatchCode + " " + b.Title + " " + b.Operator.LegalName + " ", number));
        }
        return batches.Where(b => b.BatchCode.Contains(word) || EF.Functions.Collate(b.Title, PagingExtensions.NoAccent).Contains(word)
            || EF.Functions.Collate(b.Operator.LegalName, PagingExtensions.NoAccent).Contains(word));
    }

    /// <summary>Mẫu LIKE cho một số đứng riêng, hai bên không phải chữ hay số.</summary>
    internal static string WholeNumber(string number) => $"%[^0-9a-z]{number}[^0-9a-z]%";

    /// <summary>Mọi tiêu chí của <see cref="BatchListQuery"/>; các tiêu chí cộng dồn.</summary>
    public static IQueryable<Batch> Filter(this IQueryable<Batch> batches, BatchListQuery filter)
    {
        // "Settlement" là mã cũ của "Settling", trên màn hình cùng là "Đang quyết toán".
        if (filter.Status is "Settling" or "Settlement") batches = batches.Where(b => b.Status == "Settling" || b.Status == "Settlement");
        else if (filter.Status is { } status) batches = batches.Where(b => b.Status == status);
        if (filter.PhaseStatusList() is { } phase) batches = batches.Where(b => phase.Contains(b.Status));
        if (filter.BatchMode is { } mode) batches = batches.Where(b => b.BatchMode == mode);
        if (filter.CrabType is { } crabType) batches = batches.Where(b => b.CrabType == crabType);
        if (filter.From is { } from) batches = batches.Where(b => b.ExpectedReceiptDate >= from);
        if (filter.To is { } to) batches = batches.Where(b => b.ExpectedReceiptDate <= to);
        foreach (var (word, _) in filter.Words()) batches = batches.Matching(word);
        return batches;
    }
}
