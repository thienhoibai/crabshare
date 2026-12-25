using System.Text.Json;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Operators;

public sealed class OperatorReviewService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit,
    CrabShare.Api.Features.Parties.PartyDirectory parties, ITaxRegistry taxRegistry, ILogger<OperatorReviewService> log,
    IWorkflowEmailNotifier? emailNotifier = null)
{
    public async Task<PagedResult<AdminOperatorResponse>> ListAsync(OperatorListQuery filter, PageQuery paging, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var query = db.Operators.AsNoTracking();
        if (filter.Status is not null)
            query = query.Where(o => o.Status == filter.Status);
        foreach (var (word, code) in filter.Words())
            query = query.Where(o => EF.Functions.Collate(o.LegalName, PagingExtensions.NoAccent).Contains(word) || o.TaxCode.Contains(code) || o.BusinessRegNo!.Contains(code)
                || o.OperatorMembers.Any(m => m.MemberRole == "Owner"
                    && (EF.Functions.Collate(m.User.FullName, PagingExtensions.NoAccent).Contains(word) || m.User.Email.Contains(code) || m.User.Phone!.Contains(code))));
        var page = await query.OrderBy(o => o.SubmittedAt).ThenBy(o => o.OperatorId)
            .ToPagedAsync(paging, ct);
        var operatorIds = page.Items.Select(o => o.OperatorId).ToArray();
        var partyIds = page.Items.Select(o => o.PartyId).OfType<long>().Distinct().ToArray();
        var partyTypes = await db.Parties.Where(p => partyIds.Contains(p.PartyId))
            .ToDictionaryAsync(p => p.PartyId, p => p.PartyType, ct);
        var photosByOperator = (await db.OperatorFarmPhotos.AsNoTracking()
                .Where(p => operatorIds.Contains(p.OperatorId) && p.RemovedAt == null)
                .OrderBy(p => p.PartyRecordId)
                .Select(p => new { p.OperatorId, p.PartyRecordId, p.UploadedAt })
                .ToListAsync(ct))
            .GroupBy(p => p.OperatorId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<OperatorFarmPhotoResponse>)g.Select(x => new OperatorFarmPhotoResponse(x.PartyRecordId, x.UploadedAt)).ToList());
        var metaIds = page.Items.Where(o => o.Status is "Suspended" or "Rejected").Select(o => o.OperatorId).ToArray();
        var meta = await LoadDecisionMetaAsync(db, metaIds, ct);
        return new(page.Items.Select(o =>
        {
            meta.TryGetValue(o.OperatorId, out var info);
            var photos = photosByOperator.GetValueOrDefault(o.OperatorId) ?? Array.Empty<OperatorFarmPhotoResponse>();
            return ToAdminResponse(o, info, o.PartyId is long partyId ? partyTypes.GetValueOrDefault(partyId) : null, photos);
        }).ToList(), page.Page, page.PageSize, page.Total);
    }

    public async Task<AdminOperatorResponse> GetAsync(long id, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var op = await db.Operators.AsNoTracking().SingleOrDefaultAsync(o => o.OperatorId == id, ct)
            ?? throw new NotFoundException("operator.not_found", "Không tìm thấy hộ nuôi.");
        return await LoadAdminResponseAsync(db, op, ct);
    }

    /// <summary>Tra dữ liệu Thuế để Admin tham khảo khi duyệt; dịch vụ lỗi thì Admin vẫn tự tra và duyệt được.</summary>
    public async Task<TaxCheckResponse> CheckTaxAsync(long id, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        if (taxRegistry is UnconfiguredTaxRegistry) return new("Disabled");
        var op = await db.Operators.AsNoTracking().Where(o => o.OperatorId == id)
            .Select(o => new { o.TaxCode, o.LegalName, o.FarmAddress }).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("operator.not_found", "Không tìm thấy hộ nuôi.");
        if (!VnTaxRules.Is10DigitTaxId(op.TaxCode) && !VnTaxRules.Is12DigitPersonalTaxId(op.TaxCode)) return new("NotFound");
        try
        {
            var found = await taxRegistry.FindAsync(new(op.TaxCode, op.LegalName, op.FarmAddress), ct);
            return found is null ? new("NotFound") : new("Found", found.Simulated, found.Name, found.Address, found.TaxDepartment, found.Status,
                TaxRegistryStatus.IsActive(found.Status), LegalNames.Match(found.Name, op.LegalName));
        }
        catch (TaxRegistryUnavailableException e)
        {
            // Không ghi mã số thuế vào log: 12 số là CCCD của chủ hộ.
            log.LogWarning(e, "Không tra được dữ liệu Thuế cho hộ nuôi {OperatorId}", id);
            return new("Unavailable");
        }
    }

    internal static async Task<AdminOperatorResponse> LoadAdminResponseAsync(AppDbContext db, Operator op, CancellationToken ct)
    {
        var partyType = op.PartyId is long partyId
            ? await db.Parties.AsNoTracking().Where(p => p.PartyId == partyId).Select(p => p.PartyType).SingleOrDefaultAsync(ct)
            : null;
        var photos = await db.OperatorFarmPhotos.AsNoTracking()
            .Where(p => p.OperatorId == op.OperatorId && p.RemovedAt == null)
            .OrderBy(p => p.PartyRecordId)
            .Select(p => new OperatorFarmPhotoResponse(p.PartyRecordId, p.UploadedAt))
            .ToListAsync(ct);
        (string? SuspensionReason, string? AppealReason, DateTimeOffset? AppealedAt, string? RejectionReason) info = default;
        if (op.Status is "Suspended" or "Rejected")
        {
            var meta = await LoadDecisionMetaAsync(db, [op.OperatorId], ct);
            meta.TryGetValue(op.OperatorId, out info);
        }
        return ToAdminResponse(op, info, partyType, photos);
    }

    public async Task<string?> GetFarmPhotoUriAsync(long id, long? photoId, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        if (photoId.HasValue)
        {
            return await db.OperatorFarmPhotos.AsNoTracking()
                .Where(p => p.OperatorId == id && p.PartyRecordId == photoId.Value && p.RemovedAt == null)
                .Select(p => p.FileUri)
                .SingleOrDefaultAsync(ct);
        }
        return await db.OperatorFarmPhotos.AsNoTracking()
            .Where(p => p.OperatorId == id && p.RemovedAt == null)
            .OrderBy(p => p.PartyRecordId)
            .Select(p => p.FileUri)
            .FirstOrDefaultAsync(ct)
            ?? await db.Operators.Where(o => o.OperatorId == id).Select(o => o.FarmPhotoUri).SingleOrDefaultAsync(ct);
    }

    public async Task<AdminOperatorResponse> DecideAsync(long id, string action, int? capacity, string? reason, CancellationToken ct,
        bool taxIdentifierMismatch = false, IReadOnlyCollection<string>? rejectedSections = null)
    {
        var sections = action == "reject" ? OperatorSections.Normalize(rejectedSections) : [];
        // Mã số thuế không khớp thì chủ trại phải sửa được phần pháp lý.
        if (taxIdentifierMismatch && sections.Count > 0 && !sections.Contains(OperatorSections.Legal)) sections.Insert(0, OperatorSections.Legal);
        var response = await db.InTransactionAsync(() => DecideInTransactionAsync(id, action, capacity, reason, taxIdentifierMismatch, sections, ct), ct);
        if (emailNotifier is not null)
            await emailNotifier.NotifyOperatorReviewedAsync(response.OperatorId, response.LegalName, action, capacity, OperatorSections.Describe(reason?.Trim(), sections), ct);
        return response;
    }

    private async Task<AdminOperatorResponse> DecideInTransactionAsync(long id, string action, int? capacity, string? reason,
        bool taxIdentifierMismatch, IReadOnlyList<string> sections, CancellationToken ct)
    {
        await RequireAdminAsync(ct);
        var (source, target) = action switch
        {
            "approve" => ("Submitted", "Approved"),
            "reject" => ("Submitted", "Rejected"),
            "suspend" => ("Approved", "Suspended"),
            "reinstate" => ("Suspended", "Approved"),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        if (action == "approve" && (capacity is null || capacity < 0))
            throw new BusinessRuleException("operator.invalid_capacity", "Sức chứa phải là số nguyên không âm.");
        if (action != "approve" && string.IsNullOrWhiteSpace(reason))
            throw new BusinessRuleException("operator.reason_required", "Vui lòng nhập lý do.");

        // Cùng thứ tự khoá với VI-04: audit trước, sau đó hộ nuôi; giữ tới commit/rollback.
        await audit.LockAsync(ct);
        var op = await db.Operators.SingleOrDefaultAsync(o => o.OperatorId == id, ct)
            ?? throw new NotFoundException("operator.not_found", "Không tìm thấy hộ nuôi.");
        if (op.Status != source)
            throw new BusinessRuleException("operator.invalid_transition", $"Chỉ được thực hiện {action} khi hộ nuôi ở trạng thái {source}.");

        var oldValue = Snapshot(op, null);
        // DATETIMEOFFSET(3): chuẩn hoá millisecond trước khi băm để đọc lại DB vẫn xác minh được.
        var now = AuditChain.Timestamp(clock.GetUtcNow());
        var trimmedReason = reason?.Trim();
        op.Status = target;
        op.UpdatedAt = now;
        if (action == "approve")
        {
            op.ApprovedSlotCapacity = capacity!.Value;
            op.ApprovedAt = now;
            op.ApprovedBy = me.UserId;
        }
        await db.SaveChangesAsync(ct);
        await parties.SyncFarmDecisionAsync(op, action, reason, ct);
        await audit.WriteAsync("operator", id, action, oldValue, Snapshot(op, trimmedReason, sections), now, ct);
        if (action == "approve" || (action == "reject" && taxIdentifierMismatch))
            await audit.WriteAsync("operator", id, "verify_tax_identifier", null,
                new { outcome = action == "approve" ? "matched" : "mismatch", method = "manual_review" }, now, ct);
        var partyType = op.PartyId is long partyId
            ? await db.Parties.AsNoTracking().Where(p => p.PartyId == partyId).Select(p => p.PartyType).SingleOrDefaultAsync(ct)
            : null;
        var photos = await db.OperatorFarmPhotos.AsNoTracking()
            .Where(p => p.OperatorId == op.OperatorId && p.RemovedAt == null)
            .OrderBy(p => p.PartyRecordId)
            .Select(p => new OperatorFarmPhotoResponse(p.PartyRecordId, p.UploadedAt))
            .ToListAsync(ct);
        return ToAdminResponse(op, op.Status switch
        {
            "Suspended" => (trimmedReason, null, null, null),
            "Rejected" => (null, null, null, trimmedReason),
            _ => default,
        }, partyType, photos);
    }

    internal static async Task<Dictionary<long, (string? SuspensionReason, string? AppealReason, DateTimeOffset? AppealedAt, string? RejectionReason)>>
        LoadDecisionMetaAsync(AppDbContext db, IReadOnlyCollection<long> operatorIds, CancellationToken ct)
    {
        if (operatorIds.Count == 0) return [];
        var rows = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "operator" && operatorIds.Contains(a.EntityId)
                && (a.ActionType == "suspend" || a.ActionType == "appeal" || a.ActionType == "reject"))
            .OrderByDescending(a => a.AuditId)
            .ToListAsync(ct);
        var result = new Dictionary<long, (string? SuspensionReason, string? AppealReason, DateTimeOffset? AppealedAt, string? RejectionReason)>();
        foreach (var group in rows.GroupBy(r => r.EntityId))
        {
            var latestSuspend = group.FirstOrDefault(r => r.ActionType == "suspend");
            var latestAppeal = group.FirstOrDefault(r => r.ActionType == "appeal" && (latestSuspend is null || r.AuditId > latestSuspend.AuditId));
            var latestReject = group.FirstOrDefault(r => r.ActionType == "reject");
            result[group.Key] = (ReadReason(latestSuspend?.NewValue), ReadReason(latestAppeal?.NewValue), latestAppeal?.OccurredAt, ReadReason(latestReject?.NewValue));
        }
        return result;
    }

    private static string? ReadReason(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("reason", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AdminOperatorResponse ToAdminResponse(Operator op,
        (string? SuspensionReason, string? AppealReason, DateTimeOffset? AppealedAt, string? RejectionReason) info,
        string? partyType = null,
        IReadOnlyList<OperatorFarmPhotoResponse>? photos = null)
        => new(op.OperatorId, op.LegalName, op.TaxCode, op.BusinessRegNo, op.FarmAddress, op.Status,
            op.ApprovedSlotCapacity, op.SubmittedAt, op.ApprovedAt, op.ApprovedBy,
            info.SuspensionReason, info.AppealReason, info.AppealedAt, info.RejectionReason, partyType,
            (photos?.Count ?? 0) > 0 || op.FarmPhotoUri is not null, op.PartyId,
            op.FarmLatitude, op.FarmLongitude, photos ?? Array.Empty<OperatorFarmPhotoResponse>());

    /// <summary>Các phần Admin yêu cầu sửa ở lần từ chối gần nhất; rỗng nghĩa là được sửa mọi phần.</summary>
    internal static async Task<IReadOnlyList<string>> RejectedSectionsAsync(AppDbContext db, long operatorId, CancellationToken ct)
    {
        var json = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "operator" && a.EntityId == operatorId && a.ActionType == "reject")
            .OrderByDescending(a => a.AuditId).Select(a => a.NewValue).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("sections", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.EnumerateArray().Select(x => x.GetString()!).Where(OperatorSections.Labels.ContainsKey).ToList() : [];
    }

    /// <summary>Hồ sơ bị từ chối chỉ sửa được phần Admin góp ý; phần khác giữ nguyên.</summary>
    internal static async Task EnsureSectionEditableAsync(AppDbContext db, long operatorId, string status, string section, CancellationToken ct)
    {
        if (status != "Rejected") return;
        var sections = await RejectedSectionsAsync(db, operatorId, ct);
        if (sections.Count > 0 && !sections.Contains(section))
            throw new BusinessRuleException("operator.section_locked",
                $"Phần \"{OperatorSections.Labels[section]}\" không bị góp ý nên không sửa được. Chỉ sửa: {string.Join(", ", sections.Select(s => OperatorSections.Labels[s]))}.");
    }

    internal static string Snapshot(Operator op, string? reason, IReadOnlyList<string>? sections = null) => JsonSerializer.Serialize(new
    {
        status = op.Status,
        approvedSlotCapacity = op.ApprovedSlotCapacity,
        approvedBy = op.ApprovedBy,
        approvedAt = op.ApprovedAt,
        reason,
        sections = sections is { Count: > 0 } ? sections : null
    });

    private async Task RequireAdminAsync(CancellationToken ct)
    {
        var userId = me.UserId;
        if (!await db.AppUsers.AnyAsync(u => u.UserId == userId && u.Status == "Active" &&
                u.AppUserRoles.Any(r => r.RoleCode == Roles.PlatformAdmin), ct))
            throw new ForbiddenException("operator.admin_required", "Chỉ quản trị viên đang có quyền mới được xét duyệt hộ nuôi.");
    }
}
