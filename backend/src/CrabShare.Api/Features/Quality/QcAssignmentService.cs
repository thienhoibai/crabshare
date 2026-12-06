using System.Security.Cryptography;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Quality;

public static class QcAssignmentKinds
{
    public const string IncomingInspection = "IncomingInspection";
    public const string GradingSession = "GradingSession";
    public const string SecondReview = "SecondReview";
    public const string SiteVisit = "SiteVisit";
    public const string Dispatch = "Dispatch";
    public const string Dispute = "Dispute";
}

/// <summary>
/// Phân ngẫu nhiên Nhân viên kiểm phẩm từ pool của nền tảng (BR-017): người nuôi, nhà đầu tư và khách không chọn được người kiểm;
/// người kiểm không kiểm Lô mà mình hoặc đối tác của mình là người nuôi, nhà cung cấp hay nhà đầu tư, kể cả bên liên quan của người nuôi.
/// </summary>
public sealed class QcAssignmentService(AppDbContext db, PartyDirectory parties, TimeProvider clock)
{
    /// <summary>Những người trong pool được kiểm Lô này.</summary>
    public async Task<IReadOnlyList<long>> EligibleAsync(long batchId, IReadOnlyCollection<long>? exclude, CancellationToken ct)
    {
        var pool = await db.AppUserRoles.AsNoTracking()
            .Where(r => r.RoleCode == Roles.QcInspector && r.User.Status == "Active" && !db.OperatorMembers.Any(m => m.UserId == r.UserId))
            .Select(r => new { r.UserId, r.User.PartyId }).ToListAsync(ct);
        var executor = await db.Batches.Where(b => b.BatchId == batchId).Select(b => b.ExecutorPartyId).SingleOrDefaultAsync(ct);
        var related = executor is null ? [] : await db.RelatedParties.Where(r => r.PartyId == executor && r.LinkedPartyId != null)
            .Select(r => r.LinkedPartyId!.Value).ToListAsync(ct);
        var eligible = new List<long>();
        foreach (var qc in pool)
        {
            if (exclude?.Contains(qc.UserId) == true) continue;
            if (qc.PartyId is { } partyId && (await parties.HasStakeInBatchAsync(batchId, partyId, ct) || related.Contains(partyId))) continue;
            eligible.Add(qc.UserId);
        }
        return eligible;
    }

    /// <summary>Phân một người kiểm cho một việc (buổi kiểm đầu vào, buổi đo, xác nhận lần hai, thăm trại). Gọi trong transaction của bên gọi.</summary>
    public async Task<QcAssignment> AssignAsync(string kind, long batchId, string targetType, long targetId, IReadOnlyCollection<long>? exclude,
        CancellationToken ct)
        => (await AssignWithStatusAsync(kind, batchId, targetType, targetId, exclude, ct)).Assignment;

    /// <summary>Phân công và trả thêm cờ Created để bên gọi biết phân công vừa tạo mới (tránh bắn trùng email).</summary>
    public async Task<(QcAssignment Assignment, bool Created)> AssignWithStatusAsync(string kind, long batchId, string targetType, long targetId,
        IReadOnlyCollection<long>? exclude, CancellationToken ct)
    {
        var existing = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        if (existing is not null) return (existing, false);
        var eligible = await EligibleAsync(batchId, exclude, ct);
        if (eligible.Count == 0)
            throw new BusinessRuleException("qc.pool_empty", "Không còn Nhân viên kiểm phẩm nào không có quan hệ với Lô này; Admin cần bổ sung pool (BR-017).");
        var assignment = new QcAssignment
        {
            AssignmentKind = kind, BatchId = batchId, TargetType = targetType, TargetId = targetId,
            QcUserId = eligible[RandomNumberGenerator.GetInt32(eligible.Count)], AssignedAt = clock.GetUtcNow(), Status = "Assigned",
        };
        db.QcAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        return (assignment, true);
    }

    /// <summary>Chỉ người được phân mới làm việc đó.</summary>
    public async Task<QcAssignment> RequireAssignedAsync(long userId, string kind, string targetType, long targetId, CancellationToken ct)
        => await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType && a.TargetId == targetId &&
               a.Status == "Assigned" && a.QcUserId == userId, ct)
           ?? throw new ForbiddenException("qc.not_assigned", "Bạn không được phân công kiểm việc này (BR-017).");

    public async Task CompleteAsync(string kind, string targetType, long targetId, CancellationToken ct)
    {
        var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        if (assignment is null) return;
        assignment.Status = "Completed";
        assignment.CompletedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    public async Task CancelAsync(string kind, string targetType, long targetId, CancellationToken ct)
    {
        var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        if (assignment is null) return;
        assignment.Status = "Cancelled";
        assignment.CompletedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Phân công lại ngẫu nhiên cho QC khác khi QC hiện tại gặp sự cố (loại trừ QC hiện tại khỏi vòng bốc thăm).</summary>
    public async Task<(long? PreviousQcUserId, QcAssignment Assignment)> ReassignAsync(
        string kind, long batchId, string targetType, long targetId, CancellationToken ct)
    {
        var current = await db.QcAssignments.SingleOrDefaultAsync(a => a.AssignmentKind == kind && a.TargetType == targetType &&
            a.TargetId == targetId && a.Status == "Assigned", ct);
        var exclude = current is null ? null : new[] { current.QcUserId };
        var eligible = await EligibleAsync(batchId, exclude, ct);
        if (eligible.Count == 0)
            throw new BusinessRuleException("qc.no_replacement", "Không còn Nhân viên kiểm phẩm nào khác trong pool để phân công lại (BR-017).");

        var now = clock.GetUtcNow();
        long? previousQcId = current?.QcUserId;
        if (current is not null)
        {
            current.Status = "Reassigned";
            current.CompletedAt = now;
            // Lưu trước khi thêm phân công mới để giải phóng chỉ mục duy nhất ux_qc_assignment_active.
            await db.SaveChangesAsync(ct);
        }

        var next = new QcAssignment
        {
            AssignmentKind = kind,
            BatchId = batchId,
            TargetType = targetType,
            TargetId = targetId,
            QcUserId = eligible[RandomNumberGenerator.GetInt32(eligible.Count)],
            AssignedAt = now,
            Status = "Assigned",
        };
        db.QcAssignments.Add(next);
        await db.SaveChangesAsync(ct);
        return (previousQcId, next);
    }

    /// <summary>Việc đang chờ của một Nhân viên kiểm phẩm.</summary>
    public async Task<IReadOnlyList<QcTaskResponse>> MyTasksAsync(long userId, CancellationToken ct)
    {
        var rows = await db.QcAssignments.AsNoTracking()
            .Where(a => a.QcUserId == userId && a.Status == "Assigned")
            .OrderBy(a => a.AssignedAt)
            .Select(a => new
            {
                a.QcRecordId,
                a.AssignmentKind,
                a.BatchId,
                BatchCode = db.Batches.Where(b => b.BatchId == a.BatchId).Select(b => b.BatchCode).First(),
                a.TargetType,
                a.TargetId,
                a.AssignedAt,
            })
            .ToListAsync(ct);

        var result = new List<QcTaskResponse>(rows.Count);
        foreach (var r in rows)
        {
            var location = await ResolveLocationAsync(db, r.BatchId, r.AssignmentKind, r.TargetType, r.TargetId, ct);
            result.Add(new QcTaskResponse(r.QcRecordId, r.AssignmentKind, r.BatchCode, r.TargetType, r.TargetId, r.AssignedAt, location));
        }
        return result;
    }

    /// <summary>
    /// Tra địa điểm trại/trạm kiểm phẩm và người liên hệ cho đúng nhiệm vụ đang phân công (BR-017, BR-233).
    /// Dùng chung cho GET /api/qc/tasks và email phân công QC; không phơi bày lên các endpoint công khai.
    /// </summary>
    public static async Task<QcTaskLocationResponse?> ResolveLocationAsync(
        AppDbContext db, long batchId, string assignmentKind, string targetType, long targetId, CancellationToken ct)
    {
        var batch = await db.Batches.AsNoTracking()
            .Where(b => b.BatchId == batchId)
            .Select(b => new { b.BatchId, b.OperatorId, b.ExecutorPartyId, b.DispatchSiteId })
            .SingleOrDefaultAsync(ct);
        if (batch is null) return null;

        var op = await db.Operators.AsNoTracking()
            .Where(o => o.OperatorId == batch.OperatorId)
            .Select(o => new { o.LegalName, o.FarmAddress, o.PartyId })
            .SingleOrDefaultAsync(ct);

        var partyId = op?.PartyId ?? batch.ExecutorPartyId;
        var party = partyId is { } pid
            ? await db.Parties.AsNoTracking().Where(p => p.PartyId == pid)
                .Select(p => new { p.LegalName, p.Representative, p.Phone }).SingleOrDefaultAsync(ct)
            : null;

        var sites = partyId is { } spid
            ? await db.PartySites.AsNoTracking().Where(s => s.PartyId == spid && s.Status == "Active")
                .OrderByDescending(s => s.IsDefault).ThenBy(s => s.PartyRecordId).ToListAsync(ct)
            : [];

        async Task<PartySite?> FindSiteAsync(long? siteId) => siteId is not { } sid ? null
            : sites.FirstOrDefault(s => s.PartyRecordId == sid)
              ?? await db.PartySites.AsNoTracking().SingleOrDefaultAsync(s => s.PartyRecordId == sid, ct);

        PartySite? site = null;
        if (assignmentKind == QcAssignmentKinds.IncomingInspection && targetType == "GoodsReceipt")
        {
            var receiptSiteId = await db.GoodsReceipts.AsNoTracking()
                .Where(r => r.SupplyRecordId == targetId).Select(r => r.SiteId).SingleOrDefaultAsync(ct);
            site = await FindSiteAsync(receiptSiteId);
        }

        if (site is null)
        {
            site = assignmentKind switch
            {
                QcAssignmentKinds.SiteVisit => sites.FirstOrDefault(s => s.SiteType == "Farm" && s.Latitude != null && s.Longitude != null)
                    ?? sites.FirstOrDefault(s => s.SiteType == "Farm")
                    ?? await FindSiteAsync(batch.DispatchSiteId)
                    ?? sites.FirstOrDefault(),
                QcAssignmentKinds.GradingSession or QcAssignmentKinds.SecondReview => sites.FirstOrDefault(s => s.SiteType == "QcStation")
                    ?? await FindSiteAsync(batch.DispatchSiteId)
                    ?? sites.FirstOrDefault(s => s.SiteType == "Farm")
                    ?? sites.FirstOrDefault(),
                _ => await FindSiteAsync(batch.DispatchSiteId)
                    ?? sites.FirstOrDefault(s => s.SiteType == "Farm")
                    ?? sites.FirstOrDefault(s => s.SiteType == "QcStation")
                    ?? sites.FirstOrDefault(),
            };
        }

        var siteName = FirstNonEmpty(site?.Name, party?.LegalName, op?.LegalName);
        var address = FirstNonEmpty(site is not null && !string.IsNullOrWhiteSpace(site.AddressLine) ? site.FullAddress : null, op?.FarmAddress);
        var contactName = FirstNonEmpty(site?.ContactName, party?.Representative, party?.LegalName, op?.LegalName);
        var contactPhone = FirstNonEmpty(site?.ContactPhone, party?.Phone);

        if (siteName is null && address is null && site?.Latitude is null && contactName is null && contactPhone is null)
            return null;

        return new QcTaskLocationResponse(siteName, site?.SiteType, address, site?.Latitude, site?.Longitude, contactName, contactPhone);
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        return null;
    }
}

public sealed record QcTaskLocationResponse(
    string? SiteName,
    string? SiteType,
    string? Address,
    decimal? Latitude,
    decimal? Longitude,
    string? ContactName,
    string? ContactPhone);

public sealed record QcTaskResponse(long AssignmentId, string Kind, string BatchCode, string TargetType, long TargetId, DateTimeOffset AssignedAt,
    QcTaskLocationResponse? Location = null);
