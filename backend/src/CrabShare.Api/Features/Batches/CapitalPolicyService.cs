using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Batches;

public sealed record CapitalPolicyResponse(
    long PolicyId,
    string CrabType,
    decimal MinViableRatioMinPct,
    decimal MinViableRatioDefaultPct,
    decimal MinViableRatioMaxPct,
    decimal ContingencyMaxPct,
    decimal OpsM1SharePct,
    bool AllowDirectSupplierPayout,
    bool AllowCreditReimbursePayout,
    byte MaxSourcingLots,
    decimal FeedPctDefaultPerDay,
    decimal FeedPctHardCapPerDay,
    long FeedUnitPriceRefVnd,
    long FeedUnitPriceHardMaxVnd,
    long UtilitiesRateDefaultVnd,
    long UtilitiesRateHardMaxVnd,
    DateTimeOffset EffectiveFrom);

public sealed class PublishCapitalPolicyRequest : IValidatableObject
{
    [Required, RegularExpression("^(FatteningMudCrab|RoeCrab|YoungFemaleCrab|OilRoeCrab)$")]
    public string CrabType { get; set; } = "FatteningMudCrab";

    [Range(typeof(decimal), "50", "100")] public decimal MinViableRatioMinPct { get; set; } = 70m;
    [Range(typeof(decimal), "50", "100")] public decimal MinViableRatioDefaultPct { get; set; } = 80m;
    [Range(typeof(decimal), "50", "100")] public decimal MinViableRatioMaxPct { get; set; } = 95m;
    [Range(typeof(decimal), "0", "20")] public decimal ContingencyMaxPct { get; set; } = 10m;
    [Range(typeof(decimal), "20", "80")] public decimal OpsM1SharePct { get; set; } = 50m;
    public bool AllowDirectSupplierPayout { get; set; } = true;
    public bool AllowCreditReimbursePayout { get; set; } = true;
    [Range(1, 10)] public byte MaxSourcingLots { get; set; } = 4;
    [Range(typeof(decimal), "0.5", "20")] public decimal FeedPctDefaultPerDay { get; set; } = 5m;
    [Range(typeof(decimal), "1", "20")] public decimal FeedPctHardCapPerDay { get; set; } = 10m;
    [Range(typeof(long), "1000", "500000")] public long FeedUnitPriceRefVnd { get; set; } = 35_000;
    [Range(typeof(long), "1000", "500000")] public long FeedUnitPriceHardMaxVnd { get; set; } = 120_000;
    [Range(typeof(long), "0", "50000")] public long UtilitiesRateDefaultVnd { get; set; } = 1_000;
    [Range(typeof(long), "0", "50000")] public long UtilitiesRateHardMaxVnd { get; set; } = 5_000;
    public DateTimeOffset? EffectiveFrom { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (MinViableRatioMinPct > MinViableRatioDefaultPct || MinViableRatioDefaultPct > MinViableRatioMaxPct)
            yield return new("Tỷ lệ quy mô tối thiểu phải theo thứ tự: Tối thiểu ≤ Mặc định ≤ Tối đa.");
        if (!AllowDirectSupplierPayout && !AllowCreditReimbursePayout)
            yield return new("Phải bật ít nhất một cơ chế chi tiền mua cua (Trả thẳng NCC hoặc Hoàn ứng/Mua chịu).");
        if (FeedPctDefaultPerDay > FeedPctHardCapPerDay)
            yield return new("Định mức thức ăn mặc định không được lớn hơn trần sinh học.");
        if (FeedUnitPriceRefVnd > FeedUnitPriceHardMaxVnd)
            yield return new("Đơn giá thức ăn tham chiếu không được lớn hơn trần chặn cứng.");
        if (UtilitiesRateDefaultVnd > UtilitiesRateHardMaxVnd)
            yield return new("Định mức điện, nước mặc định không được lớn hơn trần chặn cứng.");
    }
}

/// <summary>
/// Quản trị chính sách giải ngân & định mức theo từng loại cua (append-only theo effective_from, BR-218).
/// </summary>
public sealed class CapitalPolicyService(AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock)
{
    public static readonly string[] ActiveCrabTypes = ["FatteningMudCrab", "RoeCrab", "YoungFemaleCrab"];

    public static CapitalPolicyResponse FallbackFor(string crabType) => new(
        PolicyId: 0,
        CrabType: crabType,
        MinViableRatioMinPct: 70m,
        MinViableRatioDefaultPct: 80m,
        MinViableRatioMaxPct: 95m,
        ContingencyMaxPct: 10m,
        OpsM1SharePct: 50m,
        AllowDirectSupplierPayout: true,
        AllowCreditReimbursePayout: true,
        MaxSourcingLots: 4,
        FeedPctDefaultPerDay: 5m,
        FeedPctHardCapPerDay: 10m,
        FeedUnitPriceRefVnd: 35_000,
        FeedUnitPriceHardMaxVnd: 120_000,
        UtilitiesRateDefaultVnd: 1_000,
        UtilitiesRateHardMaxVnd: 5_000,
        EffectiveFrom: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(7)));

    public async Task<CapitalPolicyResponse> GetEffectiveAsync(string crabType, DateTimeOffset? at = null, CancellationToken ct = default)
    {
        var moment = at ?? clock.GetUtcNow();
        var row = await db.BatchCapitalPolicies.AsNoTracking()
            .Where(p => p.CrabType == crabType && p.EffectiveFrom <= moment)
            .OrderByDescending(p => p.EffectiveFrom)
            .ThenByDescending(p => p.PolicyId)
            .FirstOrDefaultAsync(ct);
        return row is null ? FallbackFor(crabType) : Map(row);
    }

    public async Task<IReadOnlyList<CapitalPolicyResponse>> GetEffectiveAllAsync(CancellationToken ct = default)
    {
        var list = new List<CapitalPolicyResponse>(ActiveCrabTypes.Length);
        foreach (var type in ActiveCrabTypes)
            list.Add(await GetEffectiveAsync(type, null, ct));
        return list;
    }

    public async Task<IReadOnlyList<CapitalPolicyResponse>> ListHistoryAsync(string? crabType, CancellationToken ct = default)
    {
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("capital_policy.admin_required", "Chỉ quản trị viên mới xem được lịch sử chính sách.");
        var query = db.BatchCapitalPolicies.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(crabType))
            query = query.Where(p => p.CrabType == crabType);
        var rows = await query
            .OrderByDescending(p => p.EffectiveFrom)
            .ThenByDescending(p => p.PolicyId)
            .Take(100)
            .ToListAsync(ct);
        return rows.Select(Map).ToList();
    }

    public async Task<CapitalPolicyResponse> PublishAsync(PublishCapitalPolicyRequest req, CancellationToken ct = default)
    {
        BatchService.Validate(req);
        return await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            if (!me.IsInRole(Roles.PlatformAdmin) || !await db.AppUsers.AnyAsync(u =>
                    u.UserId == me.UserId && u.Status == "Active" && u.AppUserRoles.Any(r => r.RoleCode == Roles.PlatformAdmin), ct))
                throw new ForbiddenException("capital_policy.admin_required", "Chỉ quản trị viên đang hoạt động mới được ban hành chính sách giải ngân.");
            var now = clock.GetUtcNow();
            var entity = new BatchCapitalPolicy
            {
                CrabType = req.CrabType,
                MinViableRatioMinPct = req.MinViableRatioMinPct,
                MinViableRatioDefaultPct = req.MinViableRatioDefaultPct,
                MinViableRatioMaxPct = req.MinViableRatioMaxPct,
                ContingencyMaxPct = req.ContingencyMaxPct,
                OpsM1SharePct = req.OpsM1SharePct,
                AllowDirectSupplierPayout = req.AllowDirectSupplierPayout,
                AllowCreditReimbursePayout = req.AllowCreditReimbursePayout,
                MaxSourcingLots = req.MaxSourcingLots,
                FeedPctDefaultPerDay = req.FeedPctDefaultPerDay,
                FeedPctHardCapPerDay = req.FeedPctHardCapPerDay,
                FeedUnitPriceRefVnd = req.FeedUnitPriceRefVnd,
                FeedUnitPriceHardMaxVnd = req.FeedUnitPriceHardMaxVnd,
                UtilitiesRateDefaultVnd = req.UtilitiesRateDefaultVnd,
                UtilitiesRateHardMaxVnd = req.UtilitiesRateHardMaxVnd,
                EffectiveFrom = (req.EffectiveFrom ?? now).ToUniversalTime(),
                CreatedBy = me.UserId,
                CreatedAt = now,
            };
            db.BatchCapitalPolicies.Add(entity);
            await db.SaveChangesAsync(ct);
            var response = Map(entity);
            await audit.WriteAsync("batch_capital_policy", entity.PolicyId, "publish", null, response, now, ct);
            return response;
        }, ct, IsolationLevel.Serializable);
    }

    private static CapitalPolicyResponse Map(BatchCapitalPolicy p) => new(
        p.PolicyId,
        p.CrabType,
        p.MinViableRatioMinPct,
        p.MinViableRatioDefaultPct,
        p.MinViableRatioMaxPct,
        p.ContingencyMaxPct,
        p.OpsM1SharePct,
        p.AllowDirectSupplierPayout,
        p.AllowCreditReimbursePayout,
        p.MaxSourcingLots,
        p.FeedPctDefaultPerDay,
        p.FeedPctHardCapPerDay,
        (long)p.FeedUnitPriceRefVnd,
        (long)p.FeedUnitPriceHardMaxVnd,
        (long)p.UtilitiesRateDefaultVnd,
        (long)p.UtilitiesRateHardMaxVnd,
        p.EffectiveFrom);
}
