using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

public partial class AppDbContext
{
    public DbSet<QcVisitDispatch> QcVisitDispatches => Set<QcVisitDispatch>();
    public DbSet<QcVisitAlert> QcVisitAlerts => Set<QcVisitAlert>();
    public DbSet<QcNotice> QcNotices => Set<QcNotice>();
}
