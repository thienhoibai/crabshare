using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Sales;

public sealed partial class PreorderService
{
    /// <summary>Câu cam kết người mua xác nhận khi giao xa hơn 50 km (quyết định 05/12/2026). Đổi nội dung thì tăng phiên bản.</summary>
    public const string LongDistanceCommitment =
        LongDistanceCommitmentPrefix + " v1: Tôi hiểu cua giao xa sẽ không còn chất lượng như lúc thu hoạch và có thể yếu đi khi vận chuyển. " +
        "Tôi không khiếu nại lý do cua yếu cho đơn này; cua chết, yếu nặng hoặc không an toàn vẫn được từ chối khi nhận.";

    private const string LongDistanceCommitmentPrefix = "Cam kết giao xa";

    /// <summary>Đơn đã xác nhận cam kết giao xa (mọi phiên bản) thì không khiếu nại lý do cua yếu.</summary>
    public static bool HasLongDistanceCommitment(SalesOrder order)
        => order.OutsideRadius && order.DeliveryTerms?.StartsWith(LongDistanceCommitmentPrefix, StringComparison.Ordinal) == true;

    public async Task<DeliveryAreaResponse> CheckDeliveryAreaAsync(string batchCode, long? siteId, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.BatchCode == batchCode && b.ApprovedAt != null, ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        if (siteId is not { } id) return await DeliveryAreaAsync(batch, null, null, ct);
        var site = await DeliverySiteAsync(id, await parties.PartyIdOfUserAsync(me.UserId, ct), ct);
        return await DeliveryAreaAsync(batch, site, ct);
    }

    /// <summary>Địa điểm nhận của khách sỉ: cùng điều kiện ghim bản đồ, bán kính và cam kết giao xa với đơn bao tiêu.</summary>
    internal async Task<(PartySite Site, DeliveryAreaResponse Area)> DestinationAsync(Batch batch, long siteId, long partyId, bool acceptFreshnessRisk, CancellationToken ct)
    {
        var site = await DeliverySiteAsync(siteId, partyId, ct);
        var area = await DeliveryAreaAsync(batch, site, ct);
        ValidateDeliveryDestination(area);
        if (area.LongDistance && !acceptFreshnessRisk)
            throw new BusinessRuleException("preorder.freshness_risk_not_accepted",
                $"Điểm nhận cách điểm xuất hàng {area.DistanceKm:0.#} km. Bạn cần xác nhận cam kết giao xa trước khi đặt.");
        return (site, area);
    }

    private async Task<PartySite> DeliverySiteAsync(long siteId, long partyId, CancellationToken ct)
        => await db.PartySites.SingleOrDefaultAsync(s => s.PartyRecordId == siteId && s.PartyId == partyId &&
                s.SiteType == "DeliveryAddress" && s.Status == "Active", ct)
            ?? throw new NotFoundException("preorder.site_not_found", "Không tìm thấy địa chỉ giao của bạn.");

    private static void ValidateDeliveryDestination(DeliveryAreaResponse area)
    {
        if (!area.HasCoordinates)
            throw new BusinessRuleException("preorder.missing_coordinates", "Hãy xác nhận ghim điểm nhận trên bản đồ trước khi đặt trước (BR-084).");
        if (area.ExceedsDeliveryLimit)
            throw new BusinessRuleException("preorder.delivery_limit",
                $"Điểm nhận nằm ngoài bán kính giao {area.DeliveryRadiusKm:0.#} km của Lô (BR-085). Hãy chọn địa chỉ gần hơn.");
    }

    private Task<DeliveryAreaResponse> DeliveryAreaAsync(Batch batch, PartySite site, CancellationToken ct)
        => DeliveryAreaAsync(batch, site.DeliveryPinConfirmed ? site.Latitude : null, site.Longitude, ct);

    private async Task<DeliveryAreaResponse> DeliveryAreaAsync(Batch batch, decimal? latitude, decimal? longitude, CancellationToken ct)
    {
        var dispatch = await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == batch.DispatchSiteId, ct);
        if (dispatch?.Latitude is null || dispatch.Longitude is null)
            throw new BusinessRuleException("preorder.no_dispatch_site", "Lô chưa khai điểm xuất hàng có toạ độ nên chưa nhận đặt trước (BR-084).");
        decimal? distance = latitude is { } lat && longitude is { } lng
            ? BatchExploreService.DistanceKm(lat, lng, dispatch.Latitude.Value, dispatch.Longitude.Value)
            : null;
        var radius = DeliveryRange.RadiusOf(batch);
        return new(distance is { } km ? decimal.Round(km, 1) : null, radius, distance.HasValue,
            DeliveryRange.IsLongDistance(distance), distance > radius,
            dispatch.Name, dispatch.FullAddress, dispatch.Latitude.Value, dispatch.Longitude.Value, LongDistanceCommitment, distance);
    }
}
