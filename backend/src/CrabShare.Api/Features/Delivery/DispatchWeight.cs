using System.Globalization;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>Khoảng kg xuất hợp lệ của một dòng giao: tổng cân lúc phân hạng của các con đã phân bổ, cộng trừ mức lệch cho phép.</summary>
public sealed record DispatchWeightRange(decimal GradedKg, decimal MinKg, decimal MaxKg, decimal TolerancePct);

public sealed partial class DeliveryService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>
    /// Kg xuất (cân lần một) không được nhập tự do: lấy tổng cân lúc phân hạng của đúng các con đang phân bổ cho dòng,
    /// lệch quá <see cref="ParamKeys.DispatchWeightTolerancePct"/> thì chặn. Dòng có con chưa có cân phân hạng thì không tính khoảng.
    /// Kg nhận đã bị chặn không vượt kg xuất, nên tiền hàng (kg chấp nhận × giá/kg) cũng bị giới hạn theo cân phân hạng.
    /// </summary>
    private async Task<Dictionary<long, DispatchWeightRange>> DispatchWeightRangesAsync(long trancheId, DateTimeOffset at, CancellationToken ct)
    {
        var rows = await (from a in db.InventoryAllocations
                          join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
                          where a.TrancheId == trancheId && a.LineId != null && a.Status == "Active" && a.ReleasedAt == null
                          select new { LineId = a.LineId!.Value, d.WeightG }).ToListAsync(ct);
        if (rows.Count == 0) return [];
        var pct = await parameters.GetOrDefaultAsync(ParamKeys.DispatchWeightTolerancePct, 10m, at, ct);
        return rows.GroupBy(r => r.LineId)
            .Where(g => g.All(r => r.WeightG > 0))
            .ToDictionary(g => g.Key, g =>
            {
                var kg = decimal.Round(g.Sum(r => r.WeightG!.Value) / 1000m, 3);
                return new DispatchWeightRange(kg, decimal.Round(kg * (100 - pct) / 100m, 3, MidpointRounding.ToPositiveInfinity),
                    decimal.Round(kg * (100 + pct) / 100m, 3, MidpointRounding.ToNegativeInfinity), pct);
            });
    }

    private static void EnsureDispatchWeight(DispatchWeightRange? range, decimal dispatchedKg)
    {
        if (range is null || (dispatchedKg >= range.MinKg && dispatchedKg <= range.MaxKg)) return;
        throw new BusinessRuleException("delivery.dispatch_weight_out_of_range",
            $"Kg xuất {Kg(dispatchedKg)} kg lệch quá {range.TolerancePct.ToString("0.##", Vi)}% so với cân lúc phân hạng {Kg(range.GradedKg)} kg. " +
            $"Kg xuất phải trong khoảng {Kg(range.MinKg)}–{Kg(range.MaxKg)} kg. Hãy cân lại.");
    }

    private static string Kg(decimal kg) => kg.ToString("0.###", Vi);
}

/// <summary>Hao hụt vận chuyển của chuyến: dòng hụt nhiều nhất (%) và ngưỡng đang áp dụng.</summary>
internal sealed record TransportLoss(decimal WorstPct, decimal LimitPct)
{
    public bool Over => WorstPct > LimitPct;
}

public sealed partial class DeliveryService
{
    /// <summary>
    /// Hao hụt của một dòng tính trên số con thực nhận (con thiếu đã có lý do riêng): kg xuất quy theo số con nhận so với kg nhận.
    /// Hụt quá <see cref="ParamKeys.TransportLossAlertPct"/> thì không chặn ghi nhận, chỉ bắt ghi lý do và báo Quản trị (BR-165).
    /// </summary>
    internal static decimal? TransportLossPct(decimal? dispatchedKg, int? dispatchedCrabs, decimal? receivedKg, int? receivedCrabs)
    {
        if (dispatchedKg is not > 0 || dispatchedCrabs is not > 0 || receivedCrabs is not > 0 || receivedKg is null) return null;
        var expected = dispatchedKg.Value * receivedCrabs.Value / dispatchedCrabs.Value;
        return decimal.Round((expected - receivedKg.Value) / expected * 100m, 1, MidpointRounding.AwayFromZero);
    }

    private async Task<TransportLoss> TransportLossAsync(Infrastructure.Persistence.Entities.Shipment shipment, DateTimeOffset at, CancellationToken ct)
    {
        var limit = await parameters.GetOrDefaultAsync(ParamKeys.TransportLossAlertPct, 5m, at, ct);
        var worst = shipment.Lines.Select(l => TransportLossPct(l.DispatchedKg, l.DispatchedCrabs, l.ReceivedKg, l.ReceivedCrabs))
            .Where(p => p != null).Select(p => p!.Value).DefaultIfEmpty(0m).Max();
        return new TransportLoss(worst, limit);
    }

    private static string Pct(decimal pct) => pct.ToString("0.#", Vi);
}
