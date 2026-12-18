using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Geography;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Parties;

public sealed class QcRegionService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit)
{
    public async Task<QcRegionsSelfResponse> GetMineAsync(CancellationToken ct)
    {
        await RequireQcRoleAsync(me.UserId, ct);
        var items = await db.QcInspectorRegions.AsNoTracking()
            .Where(r => r.QcUserId == me.UserId)
            .OrderBy(r => r.ProvinceName)
            .Select(r => new QcRegionItemResponse(
                r.QcInspectorRegionId,
                r.ProvinceCode,
                r.ProvinceName,
                r.ApprovalStatus,
                r.SubmittedAt,
                r.ReviewedAt,
                r.ReviewNote))
            .ToListAsync(ct);

        return new QcRegionsSelfResponse(me.UserId, items, VnProvinceDirectory.All);
    }

    public Task<QcRegionsSelfResponse> PutMineAsync(SetQcRegionsRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            await RequireQcRoleAsync(me.UserId, ct);

            var normalized = NormalizeRequestedProvinces(req.Provinces);
            var existing = await db.QcInspectorRegions
                .Where(r => r.QcUserId == me.UserId)
                .ToListAsync(ct);
            var existingByCode = existing.ToDictionary(r => r.ProvinceCode, StringComparer.Ordinal);
            var desiredCodes = normalized.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
            var now = clock.GetUtcNow();

            foreach (var row in existing.Where(r => !desiredCodes.Contains(r.ProvinceCode)))
                db.QcInspectorRegions.Remove(row);

            foreach (var prov in normalized)
            {
                if (existingByCode.TryGetValue(prov.Code, out var row))
                {
                    row.ProvinceName = prov.Name;
                    if (row.ApprovalStatus == "Rejected")
                    {
                        row.ApprovalStatus = "Pending";
                        row.SubmittedAt = now;
                        row.ReviewedAt = null;
                        row.ReviewedBy = null;
                        row.ReviewNote = null;
                    }
                }
                else
                {
                    db.QcInspectorRegions.Add(new QcInspectorRegion
                    {
                        QcUserId = me.UserId,
                        ProvinceCode = prov.Code,
                        ProvinceName = prov.Name,
                        ApprovalStatus = "Pending",
                        SubmittedAt = now,
                    });
                }
            }

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("qc_inspector_region", me.UserId, "declare_qc_regions", null,
                new { provinces = normalized.Select(p => new { p.Code, p.Name }) }, now, ct);

            var items = await db.QcInspectorRegions.AsNoTracking()
                .Where(r => r.QcUserId == me.UserId)
                .OrderBy(r => r.ProvinceName)
                .Select(r => new QcRegionItemResponse(
                    r.QcInspectorRegionId, r.ProvinceCode, r.ProvinceName,
                    r.ApprovalStatus, r.SubmittedAt, r.ReviewedAt, r.ReviewNote))
                .ToListAsync(ct);
            return new QcRegionsSelfResponse(me.UserId, items, VnProvinceDirectory.All);
        }, ct);

    public async Task<AdminQcRegionsListResponse> AdminListAsync(CancellationToken ct)
    {
        var qcs = await db.AppUserRoles.AsNoTracking()
            .Where(r => r.RoleCode == Roles.QcInspector)
            .OrderBy(r => r.User.FullName)
            .Select(r => new { r.UserId, r.User.FullName, r.User.Email })
            .ToListAsync(ct);

        var regions = await db.QcInspectorRegions.AsNoTracking()
            .OrderBy(r => r.ProvinceName)
            .ToListAsync(ct);
        var byQc = regions.GroupBy(r => r.QcUserId).ToDictionary(g => g.Key, g => g.ToList());

        var rows = qcs.Select(q =>
        {
            var list = byQc.GetValueOrDefault(q.UserId) ?? [];
            return new AdminQcInspectorRegionsResponse(
                q.UserId,
                q.FullName,
                q.Email,
                list.Select(r => new QcRegionItemResponse(
                    r.QcInspectorRegionId, r.ProvinceCode, r.ProvinceName,
                    r.ApprovalStatus, r.SubmittedAt, r.ReviewedAt, r.ReviewNote)).ToList());
        }).ToList();

        return new AdminQcRegionsListResponse(rows, VnProvinceDirectory.All);
    }

    public Task<AdminQcInspectorRegionsResponse> AdminReviewAsync(long qcUserId, ReviewQcRegionsRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            await RequireQcRoleAsync(qcUserId, ct);

            var rows = await db.QcInspectorRegions
                .Where(r => r.QcUserId == qcUserId)
                .ToListAsync(ct);

            var filterCodes = req.ProvinceCodes is { Count: > 0 }
                ? NormalizeRequestedProvinces(req.ProvinceCodes).Select(p => p.Code).ToHashSet(StringComparer.Ordinal)
                : null;
            var targets = filterCodes is null
                ? rows.Where(r => r.ApprovalStatus == "Pending").ToList()
                : rows.Where(r => filterCodes.Contains(r.ProvinceCode)).ToList();

            if (targets.Count == 0)
                throw new BusinessRuleException("qc.region_no_target", "Không có tỉnh/thành phù hợp để duyệt cho Nhân viên kiểm phẩm này.");

            var now = clock.GetUtcNow();
            var status = req.Approve ? "Approved" : "Rejected";
            var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
            foreach (var row in targets)
            {
                row.ApprovalStatus = status;
                row.ReviewedAt = now;
                row.ReviewedBy = me.UserId;
                row.ReviewNote = note;
            }

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("qc_inspector_region", qcUserId, "review_qc_regions", null,
                new { qcUserId, status, note, provinces = targets.Select(t => new { t.ProvinceCode, t.ProvinceName }) }, now, ct);

            return await LoadAdminSingleAsync(qcUserId, ct);
        }, ct);

    public Task<AdminQcInspectorRegionsResponse> AdminSetAsync(long qcUserId, SetQcRegionsRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            await RequireQcRoleAsync(qcUserId, ct);

            var normalized = NormalizeRequestedProvinces(req.Provinces);
            var existing = await db.QcInspectorRegions
                .Where(r => r.QcUserId == qcUserId)
                .ToListAsync(ct);
            var existingByCode = existing.ToDictionary(r => r.ProvinceCode, StringComparer.Ordinal);
            var desiredCodes = normalized.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
            var now = clock.GetUtcNow();

            foreach (var row in existing.Where(r => !desiredCodes.Contains(r.ProvinceCode)))
                db.QcInspectorRegions.Remove(row);

            foreach (var prov in normalized)
            {
                if (existingByCode.TryGetValue(prov.Code, out var row))
                {
                    row.ProvinceName = prov.Name;
                    row.ApprovalStatus = "Approved";
                    row.ReviewedAt = now;
                    row.ReviewedBy = me.UserId;
                    row.ReviewNote = string.IsNullOrWhiteSpace(req.Note) ? row.ReviewNote : req.Note.Trim();
                }
                else
                {
                    db.QcInspectorRegions.Add(new QcInspectorRegion
                    {
                        QcUserId = qcUserId,
                        ProvinceCode = prov.Code,
                        ProvinceName = prov.Name,
                        ApprovalStatus = "Approved",
                        SubmittedAt = now,
                        ReviewedAt = now,
                        ReviewedBy = me.UserId,
                        ReviewNote = string.IsNullOrWhiteSpace(req.Note) ? "Admin cập nhật địa bàn phụ trách" : req.Note.Trim(),
                    });
                }
            }

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("qc_inspector_region", qcUserId, "admin_set_qc_regions", null,
                new { qcUserId, provinces = normalized.Select(p => new { p.Code, p.Name }) }, now, ct);

            return await LoadAdminSingleAsync(qcUserId, ct);
        }, ct);

    private async Task<AdminQcInspectorRegionsResponse> LoadAdminSingleAsync(long qcUserId, CancellationToken ct)
    {
        var u = await db.AppUsers.AsNoTracking()
            .Where(x => x.UserId == qcUserId)
            .Select(x => new { x.UserId, x.FullName, x.Email })
            .SingleAsync(ct);
        var items = await db.QcInspectorRegions.AsNoTracking()
            .Where(r => r.QcUserId == qcUserId)
            .OrderBy(r => r.ProvinceName)
            .Select(r => new QcRegionItemResponse(
                r.QcInspectorRegionId, r.ProvinceCode, r.ProvinceName,
                r.ApprovalStatus, r.SubmittedAt, r.ReviewedAt, r.ReviewNote))
            .ToListAsync(ct);
        return new AdminQcInspectorRegionsResponse(u.UserId, u.FullName, u.Email, items);
    }

    private async Task RequireQcRoleAsync(long userId, CancellationToken ct)
    {
        var hasRole = await db.AppUserRoles.AsNoTracking()
            .AnyAsync(r => r.UserId == userId && r.RoleCode == Roles.QcInspector, ct);
        if (!hasRole)
            throw new BusinessRuleException("qc.role_required", "Tài khoản này chưa được cấp quyền Nhân viên kiểm phẩm.");
    }

    private static List<VnProvinceInfo> NormalizeRequestedProvinces(IEnumerable<string>? rawProvinces)
    {
        var list = new List<VnProvinceInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in rawProvinces ?? [])
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            var info = VnProvinceDirectory.TryNormalize(item)
                ?? throw new BusinessRuleException("qc.invalid_province",
                    $"Tỉnh/thành '{item.Trim()}' không nằm trong danh mục tỉnh/thành hợp lệ.");
            if (seen.Add(info.Code))
                list.Add(info);
        }
        return list;
    }
}
