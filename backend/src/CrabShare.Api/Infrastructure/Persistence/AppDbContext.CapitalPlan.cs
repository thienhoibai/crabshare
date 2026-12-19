using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

public partial class AppDbContext
{
    public DbSet<BatchCapitalPolicy> BatchCapitalPolicies => Set<BatchCapitalPolicy>();
    public DbSet<BatchSourcingPlan> BatchSourcingPlans => Set<BatchSourcingPlan>();

    private static void ConfigureCapitalPlan(ModelBuilder model)
    {
        model.Entity<BatchCapitalPolicy>(e =>
        {
            e.ToTable("batch_capital_policy");
            e.HasKey(x => x.PolicyId);
            e.HasIndex(x => new { x.CrabType, x.EffectiveFrom }).HasDatabaseName("ix_batch_capital_policy_crab_effective");
        });

        model.Entity<BatchSourcingPlan>(e =>
        {
            e.ToTable("batch_sourcing_plan");
            e.HasKey(x => x.SourcingPlanId);
            e.HasIndex(x => new { x.CostVersionId, x.SequenceNo }).IsUnique().HasDatabaseName("ux_batch_sourcing_plan_seq");
            e.HasIndex(x => new { x.BatchId, x.CostVersionId }).HasDatabaseName("ix_batch_sourcing_plan_batch");
        });

        model.Entity<StandardCostTranchePlan>(p =>
        {
            p.Property(x => x.BeneficiaryRole).HasColumnName("beneficiary_role").HasMaxLength(24).IsUnicode(false);
            p.Property(x => x.PayoutMode).HasColumnName("payout_mode").HasMaxLength(24).IsUnicode(false);
        });
    }
}
