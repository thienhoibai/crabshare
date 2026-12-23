using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Settlement;

/// <summary>Ai được biểu quyết ở một Lô và với bao nhiêu vốn (BR-211).</summary>
public sealed class VoterEligibility(AppDbContext db, PartyDirectory parties)
{
    /// <summary>Vốn đã chốt của nhà đầu tư có quyền biểu quyết: loại người nuôi của Lô và bên liên quan của đơn vị thực hiện.</summary>
    public async Task<Dictionary<long, decimal>> SharesAsync(Batch batch, CancellationToken ct)
    {
        var shares = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batch.BatchId).Select(s => new { s.InvestorId, s.ConfirmedAmount }).ToListAsync(ct);
        var members = await db.OperatorMembers.Where(m => m.OperatorId == batch.OperatorId).Select(m => m.UserId).ToListAsync(ct);
        var executor = batch.ExecutorPartyId ?? await parties.PartyIdOfOperatorAsync(batch.OperatorId, ct);
        var userIds = shares.Select(s => s.InvestorId).ToList();
        var partyOf = await db.AppUsers.Where(u => userIds.Contains(u.UserId)).Select(u => new { u.UserId, u.PartyId }).ToDictionaryAsync(u => u.UserId, u => u.PartyId, ct);
        var related = await parties.RelatedAmongAsync([executor], partyOf.Values.OfType<long>().ToList(), ct);
        return shares.Where(s => !members.Contains(s.InvestorId) && !(partyOf.GetValueOrDefault(s.InvestorId) is { } p && (p == executor || related.Contains(p))))
            .ToDictionary(s => s.InvestorId, s => s.ConfirmedAmount);
    }
}
