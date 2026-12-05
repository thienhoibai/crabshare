using CrabShare.Api.Features.Batches;

namespace CrabShare.Api.Features.Sales;

public sealed record DeliveryFeeBand(int FromKm, int ToKm, long FeePerTranche);

public sealed class DeliveryTariff
{
    public bool Enabled { get; set; }
    public long From50Km { get; set; }
    public long From100Km { get; set; }
    public long From150Km { get; set; }

    public IReadOnlyList<DeliveryFeeBand> Bands() =>
    [
        new(0, DeliveryRange.QuoteFromKm, 0),
        new(DeliveryRange.QuoteFromKm, 100, From50Km),
        new(100, 150, From100Km),
        new(150, DeliveryRange.MaxKm, From150Km),
    ];

    public long? FeeFor(decimal? distanceKm)
    {
        if (!Enabled || distanceKm is null or < 0 or > DeliveryRange.MaxKm) return null;
        if (distanceKm < DeliveryRange.QuoteFromKm) return 0;
        var fee = Bands().Last(b => distanceKm.Value >= b.FromKm).FeePerTranche;
        return fee is > 0 and <= 100_000_000 ? fee : null;
    }
}
