using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

public partial class AppDbContext
{
    public DbSet<DecisionCrabScope> DecisionCrabScopes => Set<DecisionCrabScope>();
    public DbSet<ShortageResponse> ShortageResponses => Set<ShortageResponse>();
}
