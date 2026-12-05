using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Tests;

/// <summary>BR-072: khoản góp chỉ Confirmed khi đủ tiền và đủ chữ ký. Test luồng tiền về lập sẵn hợp đồng đủ hai chữ ký cho khoản góp.</summary>
internal static class SignedContractSeed
{
    public static async Task AddFullySignedAsync(AppDbContext db, long contributionId)
    {
        var now = DateTimeOffset.UtcNow;
        db.InvestmentContracts.Add(new InvestmentContract
        {
            ContractNo = "SG-" + Guid.NewGuid().ToString("N")[..12], ContributionId = contributionId,
            Template = new ContractTemplate { VersionCode = "SG-" + Guid.NewGuid().ToString("N")[..12], ContentHash = new string('a', 64), Status = "Active", CreatedAt = now, UpdatedAt = now },
            Status = "FullySigned", SigningMethod = "DigitalSignature", DraftHash = new string('b', 64), FinalHash = new string('c', 64),
            FinalFileUri = "private/signed.pdf", FullySignedAt = now, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }
}
