using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Sales;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Delivery;

/// <summary>Tình trạng trễ của một đợt giao: mốc bắt đầu tính trễ và khách có huỷ nhận lại cọc được ngay không.</summary>
public sealed record LateState(DateTimeOffset From, bool CanCancel);

/// <summary>
/// Luật trễ hẹn (chốt 28/12/2026). Quá giờ hẹn <see cref="ParamKeys.DeliveryLateGraceMinutes"/> mà trại chưa tới thì là lỗi của trại:
/// khách huỷ đợt và nhận lại đủ cọc. Không tính trễ khi đang chờ chính khách trả lời (giờ mới muộn hơn, phương án giao thiếu),
/// và khi trại đã tới điểm hẹn có ảnh.
/// Đơn bao tiêu hẹn giờ từ lúc góp vốn, thu hoạch lệch ngày không phải trễ hẹn: chỉ tính theo giờ chốt lại sau phân hạng.
/// </summary>
public static class DeliveryLateness
{
    /// <summary>Sau khi Lô mở bán, trại có chừng này giờ để chốt lại giờ giao đơn bao tiêu; bỏ quên thì tính trễ từ đó.</summary>
    public const int ConfirmWithinHours = 24;

    public static async Task<TimeSpan> GraceAsync(PlatformParameters parameters, DateTimeOffset now, CancellationToken ct)
        => TimeSpan.FromMinutes((double)await parameters.GetOrDefaultAsync(ParamKeys.DeliveryLateGraceMinutes, 60m, now, ct));

    /// <summary>Đề nghị giờ mới còn chờ khách; giờ đề nghị đã qua mà khách không trả lời thì đề nghị hết hiệu lực.</summary>
    public static DateTimeOffset? OpenProposal(DeliveryTranche t, DateTimeOffset now) => t.ProposedAt > now ? t.ProposedAt : null;

    /// <summary>Khách chưa trả lời giờ muộn hơn thì trại chưa giao được. Đề nghị giao sớm thì không: khách im lặng là giữ giờ cũ.</summary>
    public static bool WaitsForBuyer(DeliveryTranche t, DateTimeOffset now)
        => OpenProposal(t, now) is { } proposed && proposed > (t.PromisedAt ?? DateTimeOffset.MinValue);

    internal static bool IsOfftake(SalesOrder o) => o.OrderType == "PreOrder" && !SellingPolicy.IsWholesaleOrder(o);
    /// <summary>Đề nghị đang chờ là lần chốt lại giờ đầu tiên của đơn bao tiêu sau phân hạng.</summary>
    public static bool IsFirstTime(DeliveryTranche t, DateTimeOffset now) => t.ScheduleReplyDueAt != null && OpenProposal(t, now) != null;

    private static bool IsOpen(DeliveryTranche t, SalesOrder o)
        => OrderStatus.Allocatable.Contains(o.Status) && t.Status is "Planned" or "Allocated" or "Dispatched";

    public static bool NeedsConfirmation(DeliveryTranche t, SalesOrder o, Batch b)
        => IsOfftake(o) && b.SellingStartedAt != null && t.ScheduleConfirmedAt == null && t.Status != "Dispatched" && IsOpen(t, o);

    /// <summary>Mốc bắt đầu tính trễ; null khi đợt đã đóng, hoặc đơn bao tiêu của Lô chưa phân hạng xong.</summary>
    public static DateTimeOffset? LateFrom(DeliveryTranche t, SalesOrder o, Batch b, TimeSpan grace)
    {
        if (!IsOpen(t, o)) return null;
        var due = t.PromisedAt ?? new DateTimeOffset(t.DueDate.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(7));
        if (IsOfftake(o) && t.ScheduleConfirmedAt == null)
        {
            if (b.SellingStartedAt is not { } selling) return null;
            if (selling.AddHours(ConfirmWithinHours) is var confirmBy && confirmBy > due) due = confirmBy;
        }
        return due + grace;
    }

    /// <summary>Tình trạng trễ của các đợt còn mở thuộc những đơn này, theo mã đợt.</summary>
    public static async Task<IReadOnlyDictionary<long, LateState>> ForOrdersAsync(AppDbContext db, PlatformParameters parameters,
        IReadOnlyCollection<long> orderIds, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await (from t in db.DeliveryTranches.AsNoTracking()
                          join o in db.SalesOrders.AsNoTracking() on t.OrderId equals o.OrderId
                          join b in db.Batches.AsNoTracking() on o.BatchId equals b.BatchId
                          where orderIds.Contains(o.OrderId) && OrderStatus.Allocatable.Contains(o.Status)
                                && (t.Status == "Planned" || t.Status == "Allocated" || t.Status == "Dispatched")
                          select new { Tranche = t, Order = o, Batch = b }).ToListAsync(ct);
        if (rows.Count == 0) return new Dictionary<long, LateState>();
        var ids = rows.Select(r => r.Tranche.DeliveryRecordId).ToList();
        var short24h = await db.ShortageResponses.Where(s => ids.Contains(s.TrancheId) && s.Status == "Pending").Select(s => s.TrancheId).ToListAsync(ct);
        // Chuyến đang chờ khách chọn phương án giao thiếu, trại đã tới có ảnh, hoặc đã có biên bản cân: không huỷ vì trễ nữa.
        var held = await db.Shipments.Where(s => ids.Contains(s.TrancheId) && s.Status != "Cancelled"
                && ((s.ArrivedAt != null && s.ArrivalPhotoUri != null)
                    || db.DeliveryAcceptances.Any(a => a.ShipmentId == s.DeliveryRecordId)
                    || db.ShipmentAgreements.Any(r => r.ShipmentId == s.DeliveryRecordId && (r.Stage == "Receipt" || r.Status == "Pending"))))
            .Select(s => s.TrancheId).ToListAsync(ct);
        var grace = await GraceAsync(parameters, now, ct);
        var result = new Dictionary<long, LateState>();
        foreach (var r in rows)
        {
            var id = r.Tranche.DeliveryRecordId;
            if (LateFrom(r.Tranche, r.Order, r.Batch, grace) is not { } from || held.Contains(id)) continue;
            result[id] = new LateState(from, from <= now && !WaitsForBuyer(r.Tranche, now) && !short24h.Contains(id));
        }
        return result;
    }

    /// <summary>Trại đang trễ thì không để khách bấm nhầm đường mất cọc.</summary>
    public static async Task RequireNotLateAsync(AppDbContext db, PlatformParameters parameters, SalesOrder order, long? trancheId, DateTimeOffset now, CancellationToken ct)
    {
        var late = await ForOrdersAsync(db, parameters, [order.OrderId], now, ct);
        if (late.Any(x => x.Value.CanCancel && (trancheId is null || x.Key == trancheId)))
            throw new ConflictException("delivery.farm_late", "Trại đang trễ hẹn nên bạn không phải mất cọc. Hãy dùng nút Huỷ vì trại trễ, nhận lại cọc ở đợt giao đó.");
    }
}
