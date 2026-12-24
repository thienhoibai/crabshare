using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

public partial class AppDbContext
{
    public DbSet<HarvestVisit> HarvestVisits => Set<HarvestVisit>();
    public DbSet<HarvestIncident> HarvestIncidents => Set<HarvestIncident>();
}
