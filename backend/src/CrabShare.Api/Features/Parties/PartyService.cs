using System.Data;
using System.Text.RegularExpressions;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Operators;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Parties;

/// <summary>
/// Đối tác của chính mình, địa điểm, bên liên quan (BR-001, 003, 008, 015); ghi nhận nhà cung cấp và bên cam kết thu mua (BR-016);
/// Admin xác minh đối tác, đổi trạng thái vai trò, quản lý pool kiểm phẩm (BR-017).
/// </summary>
public sealed class PartyService(AppDbContext db, ICurrentUser me, PartyDirectory parties, TimeProvider clock, IAuditLog audit)
{
    private const int UnboundedSlotCapacity = 1_000_000;

    // ---------- đối tác của tôi ----------
    public async Task<PartyResponse> GetMineAsync(CancellationToken ct)
    {
        var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
        return await GetAsync(partyId, ct) with { CanBuyWholesale = await parties.CanBuyAsync(me.UserId, ct) };
    }

    public async Task<PartyResponse> UpdateMineAsync(UpdatePartyRequest req, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
            var party = await db.Parties.SingleAsync(p => p.PartyId == partyId, ct);
            var user = await db.AppUsers.Include(u => u.AppUserRoles).Include(u => u.Customer)
                .SingleAsync(u => u.UserId == me.UserId, ct);
            var isInvestor = me.IsInRole(Roles.Investor)
                || user.AppUserRoles.Any(r => r.RoleCode == Roles.Investor)
                || await db.Investors.AnyAsync(i => i.UserId == me.UserId, ct);
            var isOperator = me.IsInRole(Roles.OperatorMember)
                || user.AppUserRoles.Any(r => r.RoleCode == Roles.OperatorMember)
                || await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId, ct);

            var legalName = req.LegalName.Trim();
            if (string.IsNullOrWhiteSpace(legalName))
                throw new BusinessRuleException("party.legal_name_required", "Vui lòng nhập tên đơn vị hoặc cửa hàng.");

            if (isInvestor && req.PartyType != "Individual")
                throw new BusinessRuleException("party.investor_must_be_individual", "Tài khoản Nhà đầu tư chỉ sử dụng loại đối tác Cá nhân.");
            if (isOperator && req.PartyType == "Individual")
                throw new BusinessRuleException("operator.individual_not_allowed", "Tài khoản Chủ trại chỉ hỗ trợ Hộ kinh doanh hoặc Doanh nghiệp.");
            if (party.PartyType != req.PartyType && await db.Operators.AnyAsync(o => o.PartyId == partyId &&
                    (o.Status == "Submitted" || o.Status == "Approved" || o.Status == "Suspended"), ct))
                throw new BusinessRuleException("party.operator_type_locked", "Không thể đổi loại hình khi hồ sơ người nuôi đã gửi duyệt hoặc đang hoạt động.");

            var regNo = VnTaxRules.NormalizeBlankToNull(req.RegistrationNo);
            if ((party.LegalName != legalName || party.RegistrationNo != regNo || party.PartyType != req.PartyType) &&
                await db.Operators.AsNoTracking().Where(o => o.PartyId == partyId && o.Status == "Rejected").Select(o => (long?)o.OperatorId).FirstOrDefaultAsync(ct) is { } rejectedFarm)
                await OperatorReviewService.EnsureSectionEditableAsync(db, rejectedFarm, "Rejected", OperatorSections.Legal, ct);
            if (regNo is not null)
            {
                if (req.PartyType == "Company" && !VnTaxRules.Is10DigitTaxId(regNo))
                    throw new BusinessRuleException("party.invalid_tax_code", "Mã số thuế doanh nghiệp phải gồm đúng 10 chữ số.");
                if (req.PartyType is "Household" or "Individual" && !VnTaxRules.Is12DigitPersonalTaxId(regNo))
                    throw new BusinessRuleException("party.invalid_tax_code", "Mã số thuế hộ kinh doanh / cá nhân theo quy định 2026 là số định danh cá nhân gồm 12 chữ số.");
                if (await db.Parties.AnyAsync(p => p.PartyId != party.PartyId && p.RegistrationNo == regNo, ct))
                    throw new ConflictException("party.registration_taken", "Mã số thuế này đã được đăng ký cho một tài khoản khác.");
            }

            var preserveVerifiedCrossRole = req.CompleteCustomerProfile && party.VerificationStatus == "Verified" && (isInvestor || isOperator);
            if (!preserveVerifiedCrossRole && req.PartyType != "Individual" && string.IsNullOrWhiteSpace(req.Representative))
                throw new BusinessRuleException("party.representative_required", "Đối tác tổ chức phải có người đại diện (BR-003).");

            var customerType = VnTaxRules.NormalizeBlankToNull(req.CustomerType);
            if (customerType is not null && customerType is not ("Restaurant" or "Trader" or "Wholesaler" or "Agent" or "CentralKitchen" or "Other"))
                throw new BusinessRuleException("party.invalid_customer_type", "Loại hình khách mua sỉ không hợp lệ.");

            var now = clock.GetUtcNow();
            var requestedPhone = VnTaxRules.NormalizeBlankToNull(req.Phone);
            // Số đã lưu từ trước mà không đổi thì để yên; số mới phải đúng đầu số Việt Nam.
            if (!req.CompleteCustomerProfile && requestedPhone is not null && requestedPhone != user.Phone && requestedPhone != party.Phone)
            {
                if (!PhoneNumbers.TryNormalizeVietnam(requestedPhone, out var normalizedPhone))
                    throw new BusinessRuleException("party.phone_invalid", "Nhập số điện thoại Việt Nam hợp lệ (10 số di động đầu 03, 05, 07, 08, 09 hoặc máy bàn đầu 02).");
                requestedPhone = normalizedPhone;
            }
            var effectivePhone = requestedPhone ?? VnTaxRules.NormalizeBlankToNull(user.Phone);
            if (req.CompleteCustomerProfile && me.IsInRole(Roles.Customer))
            {
                var cleanedPhone = Regex.Replace(effectivePhone ?? "", @"[ ().-]", "");
                if (!Regex.IsMatch(cleanedPhone, @"^(?:0|\+84)[1-9][0-9]{8,9}$"))
                    throw new BusinessRuleException("party.phone_required", "Vui lòng nhập số điện thoại liên hệ hợp lệ.");
                effectivePhone = cleanedPhone;
            }
            if (effectivePhone is not null)
            {
                var variants = PhoneNumbers.Variants(effectivePhone);
                if (await db.AppUsers.AnyAsync(u => u.UserId != user.UserId && u.Phone != null && variants.Contains(u.Phone), ct))
                    throw new ConflictException("auth.phone_taken", "Số điện thoại này đã được dùng cho một tài khoản khác.");
                user.Phone = effectivePhone;
                user.UpdatedAt = now;
            }

            var before = Snapshot(party);
            if (preserveVerifiedCrossRole)
            {
                if (effectivePhone is not null) party.Phone = effectivePhone;
                party.UpdatedAt = now;
            }
            else
            {
                var legalChanged = party.LegalName != legalName || party.RegistrationNo != regNo || party.PartyType != req.PartyType;
                var personalIdentityChanged = (party.LegalName != legalName || party.PartyType != req.PartyType)
                    && (party.PartyType == "Individual" || req.PartyType == "Individual");
                party.LegalName = legalName;
                party.PartyType = req.PartyType;
                party.RegistrationNo = regNo;
                party.Representative = Clean(req.Representative) ?? (req.PartyType == "Individual" && req.CompleteCustomerProfile ? user.FullName : null);
                party.Phone = effectivePhone ?? Clean(req.Phone);
                party.UpdatedAt = now;
                // Tên pháp lý là căn cứ khớp tài khoản nhận tiền (BR-013): đổi thì phải xác minh lại.
                if (legalChanged && party.VerificationStatus == "Verified")
                {
                    party.VerificationStatus = "Pending";
                    party.VerifiedAt = null;
                    party.VerifiedBy = null;
                }
                if (personalIdentityChanged)
                {
                    var investor = await db.Investors.SingleOrDefaultAsync(i => i.UserId == me.UserId, ct);
                    if (investor is not null)
                    {
                        investor.VerificationStatus = "Unverified";
                        investor.VerifiedAt = null;
                    }
                }
            }

            if (user.Customer is not null)
            {
                user.Customer.DisplayName = legalName;
                if (req.CustomerType is not null) user.Customer.CustomerType = customerType;
            }
            else if (req.CompleteCustomerProfile && me.IsInRole(Roles.Customer))
            {
                db.Customers.Add(new Customer
                {
                    UserId = user.UserId,
                    DisplayName = legalName,
                    CustomerType = customerType,
                    CreatedAt = now,
                });
            }

            if (req.CompleteCustomerProfile && me.IsInRole(Roles.Customer))
            {
                // Khách mua sỉ là hộ kinh doanh hoặc doanh nghiệp: gửi hồ sơ như chủ trại. Nhà đầu tư và chủ trại đã có luồng xác minh riêng.
                var mustSendDossier = !isInvestor && !isOperator && !await parties.IsLegacyBuyerAsync(user.UserId, ct);
                if (mustSendDossier && req.PartyType == "Individual")
                    throw new BusinessRuleException("party.customer_business_required", "Khách mua sỉ phải là hộ kinh doanh hoặc doanh nghiệp.");
                if (mustSendDossier && regNo is null)
                    throw new BusinessRuleException("party.tax_code_required", "Vui lòng nhập mã số thuế của hộ kinh doanh hoặc doanh nghiệp.");
                if (!await db.PartySites.AnyAsync(s => s.PartyId == partyId && s.SiteType == "DeliveryAddress" && s.Status == "Active" && s.DeliveryPinConfirmed, ct))
                    throw new BusinessRuleException("party.delivery_site_required", "Vui lòng thêm và ghim vị trí ít nhất 1 địa chỉ giao hàng trước khi hoàn tất.");
                if (mustSendDossier)
                {
                    if (!await db.PartyDocuments.AnyAsync(d => d.PartyId == partyId && d.DocType == "BusinessRegistration" && d.RemovedAt == null, ct))
                        throw new BusinessRuleException("party.documents_required", "Vui lòng gửi giấy chứng nhận đăng ký kinh doanh trước khi hoàn tất.");
                    if (party.VerificationStatus is "Unverified" or "Rejected")
                    {
                        party.VerificationStatus = "Pending";
                        party.RejectReason = null;
                    }
                }
                // Nhà đầu tư, chủ trại chưa xác minh thì không ghi mốc, nếu không họ sẽ được tính là khách cũ và mua được khi chưa ai duyệt.
                if (mustSendDossier || party.VerificationStatus == "Verified") user.CustomerProfileCompletedAt ??= now;
            }

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("party", party.PartyId, "update", before, Snapshot(party), ct);
        }, ct);
        return await GetMineAsync(ct);
    }

    // ---------- địa điểm ----------
    public async Task<IReadOnlyList<PartySiteResponse>> ListMySitesAsync(string? siteType, CancellationToken ct)
    {
        var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
        return await db.PartySites.AsNoTracking()
            .Where(s => s.PartyId == partyId && s.Status == "Active" && (siteType == null || s.SiteType == siteType))
            .OrderByDescending(s => s.IsDefault).ThenBy(s => s.PartyRecordId).Select(s => ToSite(s)).ToListAsync(ct);
    }

    public Task<PartySiteResponse> AddMySiteAsync(SiteRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
            var site = await AddSiteAsync(partyId, req, ct);
            return ToSite(site);
        }, ct, IsolationLevel.Serializable);

    public Task<PartySiteResponse> UpdateMySiteAsync(long siteId, SiteRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
            var site = await db.PartySites.SingleOrDefaultAsync(s => s.PartyRecordId == siteId && s.PartyId == partyId && s.Status == "Active", ct)
                       ?? throw new NotFoundException("party.site_not_found", "Không tìm thấy địa điểm.");
            if (site.SiteType != req.SiteType)
                throw new BusinessRuleException("party.site_type_fixed", "Không đổi loại địa điểm; hãy tạo địa điểm mới.");
            if (req.IsDefault && !site.IsDefault) await ClearDefaultAsync(partyId, site.SiteType, ct);
            var sameLocation = site.AddressLine == req.AddressLine.Trim() && site.Province == Clean(req.Province) &&
                site.Latitude == req.Latitude && site.Longitude == req.Longitude;
            site.DeliveryPinConfirmed = site.SiteType == "DeliveryAddress" && req.Latitude.HasValue && req.Longitude.HasValue &&
                (req.DeliveryPinConfirmed ?? (site.DeliveryPinConfirmed && sameLocation));
            site.Name = req.Name.Trim();
            site.AddressLine = req.AddressLine.Trim();
            site.Province = Clean(req.Province);
            site.Latitude = req.Latitude;
            site.Longitude = req.Longitude;
            site.ContactName = Clean(req.ContactName);
            site.ContactPhone = Clean(req.ContactPhone);
            site.IsDefault = req.IsDefault || site.IsDefault;
            site.UpdatedAt = clock.GetUtcNow();
            RequireCoordinates(site);
            return ToSite(site);
        }, ct, IsolationLevel.Serializable);

    public Task RemoveMySiteAsync(long siteId, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            var partyId = await parties.PartyIdOfUserAsync(me.UserId, ct);
            var site = await db.PartySites.SingleOrDefaultAsync(s => s.PartyRecordId == siteId && s.PartyId == partyId && s.Status == "Active", ct)
                       ?? throw new NotFoundException("party.site_not_found", "Không tìm thấy địa điểm.");
            // Đơn và Lô đã dùng địa điểm vẫn giữ tham chiếu, nên chỉ ngừng dùng chứ không xoá.
            site.Status = "Inactive";
            site.IsDefault = false;
            site.UpdatedAt = clock.GetUtcNow();
        }, ct);

    internal async Task<PartySite> AddSiteAsync(long partyId, SiteRequest req, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var count = await db.PartySites.CountAsync(s => s.PartyId == partyId, ct);
        var code = Clean(req.SiteCode)?.ToUpperInvariant() ?? $"{Prefix(req.SiteType)}-{count + 1:D2}";
        if (await db.PartySites.AnyAsync(s => s.PartyId == partyId && s.SiteCode == code, ct))
            throw new ConflictException("party.site_code_taken", "Mã địa điểm đã dùng.");
        var hasDefault = await db.PartySites.AnyAsync(s => s.PartyId == partyId && s.SiteType == req.SiteType && s.IsDefault && s.Status == "Active", ct);
        if (req.IsDefault && hasDefault) await ClearDefaultAsync(partyId, req.SiteType, ct);
        var site = new PartySite
        {
            PartyId = partyId, SiteCode = code, SiteType = req.SiteType, Name = req.Name.Trim(), AddressLine = req.AddressLine.Trim(),
            Province = Clean(req.Province), Latitude = req.Latitude, Longitude = req.Longitude,
            DeliveryPinConfirmed = req.SiteType == "DeliveryAddress" && req.DeliveryPinConfirmed == true && req.Latitude.HasValue && req.Longitude.HasValue,
            ContactName = Clean(req.ContactName), ContactPhone = Clean(req.ContactPhone),
            IsDefault = req.IsDefault || !hasDefault, Status = "Active", CreatedAt = now, UpdatedAt = now,
        };
        RequireCoordinates(site);
        db.PartySites.Add(site);
        await db.SaveChangesAsync(ct);
        return site;
    }

    // ---------- bên liên quan (BR-008) ----------
    public async Task<IReadOnlyList<RelatedPartyResponse>> ListRelatedAsync(CancellationToken ct)
    {
        var partyId = await RequireFarmerPartyAsync(ct);
        return await db.RelatedParties.AsNoTracking().Where(r => r.PartyId == partyId).OrderBy(r => r.PartyRecordId)
            .Select(r => new RelatedPartyResponse(r.PartyRecordId, r.FullName, r.Relation, r.IdNumberLast4,
                db.Parties.Where(p => p.PartyId == r.LinkedPartyId).Select(p => p.PartyCode).FirstOrDefault()))
            .ToListAsync(ct);
    }

    public Task<RelatedPartyResponse> AddRelatedAsync(RelatedPartyRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            var partyId = await RequireFarmerPartyAsync(ct);
            var idNumber = req.IdNumber.Trim().ToUpperInvariant();
            var digest = PartyDirectory.RelatedIdDigest(db, idNumber);
            if (await db.RelatedParties.AnyAsync(r => r.PartyId == partyId && r.IdNumberDigest == digest, ct))
                throw new ConflictException("party.related_exists", "Bên liên quan này đã có trong danh sách.");
            long? linked = null;
            string? linkedCode = Clean(req.LinkedPartyCode)?.ToUpperInvariant();
            if (linkedCode is not null)
                linked = await db.Parties.Where(p => p.PartyCode == linkedCode).Select(p => (long?)p.PartyId).SingleOrDefaultAsync(ct)
                         ?? throw new NotFoundException("party.not_found", "Không tìm thấy mã đối tác của bên liên quan.");
            var row = new RelatedParty
            {
                PartyId = partyId, FullName = req.FullName.Trim(), Relation = req.Relation.Trim(), IdNumberDigest = digest,
                IdNumberLast4 = idNumber[^4..], LinkedPartyId = linked, CreatedAt = clock.GetUtcNow(),
            };
            db.RelatedParties.Add(row);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("related_party", row.PartyRecordId, "create", null,
                new { row.PartyId, row.FullName, row.Relation, row.IdNumberLast4, row.LinkedPartyId }, ct);
            return new RelatedPartyResponse(row.PartyRecordId, row.FullName, row.Relation, row.IdNumberLast4, linkedCode);
        }, ct);

    public Task RemoveRelatedAsync(long id, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            var partyId = await RequireFarmerPartyAsync(ct);
            var row = await db.RelatedParties.SingleOrDefaultAsync(r => r.PartyRecordId == id && r.PartyId == partyId, ct)
                      ?? throw new NotFoundException("party.related_not_found", "Không tìm thấy bên liên quan.");
            db.RelatedParties.Remove(row);
            await audit.WriteAsync("related_party", id, "delete", new { row.FullName, row.Relation, row.IdNumberLast4 }, null, ct);
        }, ct);

    // ---------- nhà cung cấp, bên cam kết thu mua (BR-016) ----------
    /// <summary>Người nuôi gửi đề nghị đối tác không có tài khoản → Pending chờ Admin xác minh (BR-016); Admin ghi nhận trực tiếp → Verified + Active ngay.</summary>
    public async Task<PartyResponse> RecordExternalAsync(ExternalPartyRequest req, CancellationToken ct)
    {
        var id = await db.InTransactionAsync(async () =>
        {
            var isAdmin = me.IsInRole(Roles.PlatformAdmin);
            if (!isAdmin) await RequireFarmerPartyAsync(ct);
            var registration = Clean(req.RegistrationNo);
            if (registration is not null && await db.Parties.AnyAsync(p => p.RegistrationNo == registration, ct))
                throw new ConflictException("party.registration_taken", "Số đăng ký này đã có đối tác. Dùng đối tác sẵn có.");
            var now = clock.GetUtcNow();
            var party = new Party
            {
                LegalName = req.LegalName.Trim(), PartyType = req.PartyType, RegistrationNo = registration,
                Representative = Clean(req.Representative), Phone = req.Phone.Trim(),
                VerificationStatus = isAdmin ? "Verified" : "Pending",
                VerifiedAt = isAdmin ? now : null,
                VerifiedBy = isAdmin ? me.UserId : null,
                CreatedBy = me.UserId, RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
            };
            party.Roles.Add(new PartnerRole
            {
                RoleType = req.RoleType, Status = isAdmin ? "Active" : "Pending", ValidFrom = now, CreatedAt = now, UpdatedAt = now,
            });
            db.Parties.Add(party);
            await db.SaveChangesAsync(ct);
            if (req.Site is not null) await AddSiteAsync(party.PartyId, req.Site, ct);
            await audit.WriteAsync("party", party.PartyId, "record_external", null, Snapshot(party), ct);
            return party.PartyId;
        }, ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Đối tác đã xác minh có vai trò đang hoạt động, để người nuôi chọn khi lập đơn mua nguồn hay chỉ định bên thu mua.</summary>
    public async Task<IReadOnlyList<PartySummaryResponse>> DirectoryAsync(string roleType, string? search, CancellationToken ct)
    {
        if (roleType is not (PartnerRoleTypes.Supplier or PartnerRoleTypes.OfftakeBuyer))
            throw new BusinessRuleException("party.directory_role", "Chỉ tra cứu được nhà cung cấp hoặc bên cam kết thu mua.");
        return await Search(db.Parties.AsNoTracking(), search)
            .Where(p => p.VerificationStatus == "Verified" &&
                        p.Roles.Any(r => r.RoleType == roleType && r.Status == "Active" && r.ValidTo == null))
            .OrderBy(p => p.LegalName).Take(50)
            .Select(p => new PartySummaryResponse(p.PartyId, p.PartyCode, p.LegalName, p.PartyType, p.VerificationStatus,
                p.Roles.Where(r => r.Status == "Active" && r.ValidTo == null).Select(r => r.RoleType).ToList(),
                null, p.Phone))
            .ToListAsync(ct);
    }

    /// <summary>Mỗi từ phải có trong tên pháp lý, số điện thoại hoặc mã đối tác. Số đăng ký có thể là số giấy tờ cá nhân nên chỉ Admin tìm được.</summary>
    private static IQueryable<Party> Search(IQueryable<Party> rows, string? text, bool byRegistrationNo = false)
    {
        foreach (var (word, code) in PagingExtensions.Words(text))
            rows = rows.Where(p => EF.Functions.Collate(p.LegalName, PagingExtensions.NoAccent).Contains(word) || p.PartyCode.Contains(code)
                || (p.Phone != null && p.Phone.Contains(code)) || (byRegistrationNo && p.RegistrationNo == word));
        return rows;
    }

    // ---------- Admin ----------
    public Task<PagedResult<PartySummaryResponse>> ListAsync(PartyListQuery filter, PageQuery paging, CancellationToken ct)
    {
        return Search(db.Parties.AsNoTracking(), filter.Search, byRegistrationNo: true)
            .Where(p => (filter.VerificationStatus == null || p.VerificationStatus == filter.VerificationStatus) &&
                        (filter.RoleType == null || p.Roles.Any(r => r.RoleType == filter.RoleType && r.ValidTo == null)))
            .OrderByDescending(p => p.PartyId)
            .Select(p => new PartySummaryResponse(p.PartyId, p.PartyCode, p.LegalName, p.PartyType, p.VerificationStatus,
                p.Roles.Where(r => r.Status == "Active" && r.ValidTo == null).Select(r => r.RoleType).ToList(),
                p.Roles.Where(r => r.Status == "Pending" && r.ValidTo == null).Select(r => r.RoleType).ToList(),
                p.Phone))
            .ToPagedAsync(paging, ct);
    }

    public async Task<PartyResponse> GetAsync(long partyId, CancellationToken ct)
    {
        var party = await db.Parties.AsNoTracking().Include(p => p.Roles).Include(p => p.Sites)
                        .SingleOrDefaultAsync(p => p.PartyId == partyId, ct)
                    ?? throw new NotFoundException("party.not_found", "Không tìm thấy đối tác.");
        return new PartyResponse(party.PartyId, party.PartyCode, party.LegalName, party.PartyType, party.RegistrationNo,
            party.Representative, party.Phone, party.VerificationStatus, party.RejectReason, party.IsPlatform,
            party.Roles.OrderBy(r => r.RoleType).ThenByDescending(r => r.ValidFrom)
                .Select(r => new PartnerRoleResponse(r.RoleType, r.Status, r.ValidFrom, r.ValidTo, r.Note)).ToList(),
            party.Sites.Where(s => s.Status == "Active").OrderBy(s => s.SiteType).ThenByDescending(s => s.IsDefault).Select(ToSite).ToList(),
            party.LegalDossierVerified);
    }

    public async Task<PartyResponse> DecideAsync(long partyId, bool verify, PartyDecisionRequest req, CancellationToken ct)
    {
        var id = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var party = await db.Parties.SingleOrDefaultAsync(p => p.PartyId == partyId, ct)
                        ?? throw new NotFoundException("party.not_found", "Không tìm thấy đối tác.");
            if (party.IsPlatform) throw new BusinessRuleException("party.platform_fixed", "Không đổi trạng thái đối tác CrabShare.");
            if (!verify && string.IsNullOrWhiteSpace(req.Reason))
                throw new BusinessRuleException("party.reason_required", "Từ chối phải có lý do.");
            if (verify && party.PartyType != "Individual" &&
                await db.AppUsers.AnyAsync(u => u.PartyId == partyId, ct) &&
                !await db.PartyDocuments.AnyAsync(d => d.PartyId == partyId && d.RemovedAt == null, ct))
                throw new BusinessRuleException("party.documents_required", "Đối tác cần gửi giấy tờ pháp lý để Admin đối chiếu trước khi xác minh.");

            var before = Snapshot(party);
            var now = AuditChain.Timestamp(clock.GetUtcNow());
            party.VerificationStatus = verify ? "Verified" : "Rejected";
            party.RejectReason = verify ? null : req.Reason!.Trim();
            party.VerifiedAt = verify ? now : null;
            party.VerifiedBy = verify ? me.UserId : null;
            party.UpdatedAt = now;
            // Vai trò nhà cung cấp/bên thu mua do người nuôi khai thì có hiệu lực khi đối tác được xác minh.
            var pending = await db.PartnerRoles.Where(r => r.PartyId == partyId && r.ValidTo == null && r.Status == "Pending" &&
                (r.RoleType == PartnerRoleTypes.Supplier || r.RoleType == PartnerRoleTypes.OfftakeBuyer)).ToListAsync(ct);
            foreach (var role in pending)
            {
                role.Status = verify ? "Active" : "Revoked";
                role.UpdatedAt = now;
            }
            var pendingParticipants = await db.BatchParticipants
                .Where(bp => bp.PartyId == partyId && bp.ApprovalStatus == "Pending")
                .ToListAsync(ct);
            foreach (var bp in pendingParticipants)
                bp.ApprovalStatus = verify ? "Approved" : "Rejected";
            // Đồng bộ hồ sơ hộ nuôi đang chờ duyệt (Submitted) khi Admin xác minh hoặc từ chối trên trang Đối tác.
            var submittedOp = await db.Operators.SingleOrDefaultAsync(o => o.PartyId == partyId && o.Status == "Submitted", ct);
            string? oldOpSnapshot = null;
            if (submittedOp is not null)
            {
                oldOpSnapshot = OperatorReviewService.Snapshot(submittedOp, null);
                if (verify)
                {
                    submittedOp.Status = "Approved";
                    if (submittedOp.ApprovedSlotCapacity <= 0) submittedOp.ApprovedSlotCapacity = UnboundedSlotCapacity;
                    submittedOp.ApprovedAt = now;
                    submittedOp.ApprovedBy = me.UserId;
                    submittedOp.UpdatedAt = now;
                    if (party.RegistrationNo is null && submittedOp.BusinessRegNo is not null &&
                        !await db.Parties.AnyAsync(p => p.RegistrationNo == submittedOp.BusinessRegNo && p.PartyId != partyId, ct))
                        party.RegistrationNo = submittedOp.BusinessRegNo;
                    await parties.SetRoleAsync(partyId, PartnerRoleTypes.Farmer, "Active", ct);
                    await parties.EnsureDefaultFarmSiteAsync(partyId, submittedOp, now, ct);
                    await parties.RematchFarmPayoutAsync(submittedOp, now, ct);
                }
                else
                {
                    submittedOp.Status = "Rejected";
                    submittedOp.UpdatedAt = now;
                    await parties.SetRoleAsync(partyId, PartnerRoleTypes.Farmer, "Pending", ct, req.Reason!.Trim());
                }
            }
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("party", party.PartyId, verify ? "verify" : "reject", before, Snapshot(party), now, ct);
            if (submittedOp is not null)
            {
                if (verify)
                {
                    await audit.WriteAsync("operator", submittedOp.OperatorId, "approve", oldOpSnapshot, OperatorReviewService.Snapshot(submittedOp, null), now, ct);
                    await audit.WriteAsync("operator", submittedOp.OperatorId, "verify_tax_identifier", null,
                        new { outcome = "matched", method = "manual_review" }, now, ct);
                }
                else
                {
                    await audit.WriteAsync("operator", submittedOp.OperatorId, "reject", oldOpSnapshot, OperatorReviewService.Snapshot(submittedOp, req.Reason!.Trim(), OperatorSections.Normalize(req.Sections)), now, ct);
                }
            }
            return party.PartyId;
        }, ct);
        return await GetAsync(id, ct);
    }

    public async Task<PartyResponse> ChangeRoleAsync(long partyId, RoleChangeRequest req, CancellationToken ct)
    {
        var id = await db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var party = await db.Parties.SingleOrDefaultAsync(p => p.PartyId == partyId, ct)
                        ?? throw new NotFoundException("party.not_found", "Không tìm thấy đối tác.");
            if (req.Status is "Active" or "Pending")
            {
                if (req.RoleType == PartnerRoleTypes.Investor)
                {
                    var hasOperator = await db.AppUsers.AnyAsync(u => u.PartyId == partyId &&
                        (u.AppUserRoles.Any(r => r.RoleCode == Roles.OperatorMember) || db.OperatorMembers.Any(m => m.UserId == u.UserId)), ct)
                        || await db.Operators.AnyAsync(o => o.PartyId == partyId, ct)
                        || await db.PartnerRoles.AnyAsync(r => r.PartyId == partyId && r.RoleType == PartnerRoleTypes.Farmer && r.ValidTo == null && r.Status != "Revoked", ct);
                    if (hasOperator)
                        throw new BusinessRuleException("party.cross_role_conflict",
                            "Chủ trại và Nhà đầu tư phải là hai tài khoản tách biệt (quy định pháp lý & tách bạch dòng tiền).");
                    if (party.PartyType != "Individual")
                        throw new BusinessRuleException("party.investor_must_be_individual",
                            "Tài khoản Nhà đầu tư chỉ sử dụng loại đối tác Cá nhân.");
                }
                else if (req.RoleType == PartnerRoleTypes.Farmer)
                {
                    var hasInvestor = await db.AppUsers.AnyAsync(u => u.PartyId == partyId &&
                        (u.AppUserRoles.Any(r => r.RoleCode == Roles.Investor) || db.Investors.Any(i => i.UserId == u.UserId)), ct)
                        || await db.PartnerRoles.AnyAsync(r => r.PartyId == partyId && r.RoleType == PartnerRoleTypes.Investor && r.ValidTo == null && r.Status != "Revoked", ct);
                    if (hasInvestor)
                        throw new BusinessRuleException("party.cross_role_conflict",
                            "Chủ trại và Nhà đầu tư phải là hai tài khoản tách biệt (quy định pháp lý & tách bạch dòng tiền).");
                }
            }
            if (req.Status == "Active" && party.VerificationStatus != "Verified")
                throw new BusinessRuleException("party.not_verified", "Đối tác phải được xác minh trước khi vai trò có hiệu lực.");
            var before = await db.PartnerRoles.Where(r => r.PartyId == partyId && r.RoleType == req.RoleType && r.ValidTo == null)
                .Select(r => new { r.RoleType, r.Status }).SingleOrDefaultAsync(ct);

            var now = AuditChain.Timestamp(clock.GetUtcNow());
            var note = Clean(req.Note);
            Operator? syncedOp = null;
            string? opAction = null;
            string? oldOpSnapshot = null;

            if (req.RoleType == PartnerRoleTypes.Farmer)
            {
                var op = await db.Operators.SingleOrDefaultAsync(o => o.PartyId == partyId, ct);
                if (req.Status == "Active" && op is null)
                    throw new BusinessRuleException("party.operator_not_submitted", "Hộ nuôi chưa gửi hồ sơ xét duyệt nên chưa thể cho hoạt động.");
                if (op is not null)
                {
                    if (req.Status == "Active")
                    {
                        if (op.Status is "Draft" or "Rejected")
                            throw new BusinessRuleException("party.operator_not_submitted", "Hộ nuôi chưa gửi hồ sơ xét duyệt nên chưa thể cho hoạt động.");
                        if (op.Status == "Submitted")
                        {
                            oldOpSnapshot = OperatorReviewService.Snapshot(op, null);
                            op.Status = "Approved";
                            if (op.ApprovedSlotCapacity <= 0) op.ApprovedSlotCapacity = UnboundedSlotCapacity;
                            op.ApprovedAt = now;
                            op.ApprovedBy = me.UserId;
                            op.UpdatedAt = now;
                            await parties.EnsureDefaultFarmSiteAsync(partyId, op, now, ct);
                            syncedOp = op;
                            opAction = "approve";
                        }
                        else if (op.Status == "Suspended")
                        {
                            oldOpSnapshot = OperatorReviewService.Snapshot(op, null);
                            op.Status = "Approved";
                            op.UpdatedAt = now;
                            syncedOp = op;
                            opAction = "reinstate";
                        }
                    }
                    else if (req.Status is "Suspended" or "Revoked")
                    {
                        if (op.Status == "Approved")
                        {
                            oldOpSnapshot = OperatorReviewService.Snapshot(op, null);
                            op.Status = "Suspended";
                            op.UpdatedAt = now;
                            syncedOp = op;
                            opAction = "suspend";
                        }
                        else if (op.Status == "Submitted" && req.Status == "Revoked")
                        {
                            oldOpSnapshot = OperatorReviewService.Snapshot(op, null);
                            op.Status = "Rejected";
                            op.UpdatedAt = now;
                            syncedOp = op;
                            opAction = "reject";
                        }
                    }
                }
            }

            await parties.SetRoleAsync(partyId, req.RoleType, req.Status, ct, req.Note);
            await audit.WriteAsync("partner_role", partyId, "change", before, new { req.RoleType, req.Status, req.Note }, now, ct);
            if (syncedOp is not null && opAction is not null)
            {
                await audit.WriteAsync("operator", syncedOp.OperatorId, opAction, oldOpSnapshot, OperatorReviewService.Snapshot(syncedOp, note), now, ct);
                if (opAction == "approve")
                    await audit.WriteAsync("operator", syncedOp.OperatorId, "verify_tax_identifier", null,
                        new { outcome = "matched", method = "manual_review" }, now, ct);
            }
            return partyId;
        }, ct);
        return await GetAsync(id, ct);
    }

    // ---------- pool kiểm phẩm (BR-017) ----------
    public async Task<IReadOnlyList<QcInspectorResponse>> ListQcAsync(CancellationToken ct)
    {
        var rows = await db.AppUserRoles.AsNoTracking().Where(r => r.RoleCode == Roles.QcInspector)
            .Select(r => new { r.UserId, r.User.FullName, r.User.Email, r.GrantedAt, r.User.PartyId }).ToListAsync(ct);
        var stats = await QcStats.LoadAsync(db, rows.Select(r => r.UserId).ToList(), ct);
        var codes = await db.Parties.Where(p => rows.Select(r => r.PartyId).Contains(p.PartyId))
            .ToDictionaryAsync(p => p.PartyId, p => p.PartyCode, ct);
        return rows.OrderBy(r => r.FullName).Select(r =>
        {
            var s = stats.GetValueOrDefault(r.UserId);
            return new QcInspectorResponse(r.UserId, r.FullName, r.Email,
                r.PartyId is { } pid ? codes.GetValueOrDefault(pid) : null, r.GrantedAt, s.Approved, s.AcceptedClaims);
        }).ToList();
    }

    public Task GrantQcAsync(long userId, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var user = await db.AppUsers.SingleOrDefaultAsync(u => u.UserId == userId, ct)
                       ?? throw new NotFoundException("party.user_not_found", "Không tìm thấy tài khoản.");
            if (user.Status != "Active")
                throw new BusinessRuleException("qc.user_inactive", "Chỉ bật quyền kiểm phẩm cho tài khoản đang hoạt động.");
            if (await db.AppUserRoles.AnyAsync(r => r.UserId == userId && r.RoleCode == Roles.QcInspector, ct))
                throw new ConflictException("qc.already_granted", "Tài khoản đã có quyền kiểm phẩm.");
            if (await db.OperatorMembers.AnyAsync(m => m.UserId == userId, ct))
                throw new BusinessRuleException("qc.operator_conflict", "Người nuôi không được làm Nhân viên kiểm phẩm.");
            await parties.EnsureForUserAsync(userId, ct);
            var now = clock.GetUtcNow();
            db.AppUserRoles.Add(new AppUserRole { UserId = userId, RoleCode = Roles.QcInspector, GrantedAt = now, CreatedAt = now });
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("app_user_role", userId, "grant_qc", null, new { role = Roles.QcInspector }, ct);
        }, ct);

    public Task RevokeQcAsync(long userId, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var role = await db.AppUserRoles.SingleOrDefaultAsync(r => r.UserId == userId && r.RoleCode == Roles.QcInspector, ct)
                       ?? throw new NotFoundException("qc.not_found", "Tài khoản không có quyền kiểm phẩm.");
            db.AppUserRoles.Remove(role);
            await audit.WriteAsync("app_user_role", userId, "revoke_qc", new { role = Roles.QcInspector }, null, ct);
        }, ct);

    // ---------- tiện ích ----------
    private async Task<long> RequireFarmerPartyAsync(CancellationToken ct)
    {
        var operatorId = await db.OperatorMembers.Where(m => m.UserId == me.UserId && m.MemberRole == "Owner")
            .Select(m => (long?)m.OperatorId).SingleOrDefaultAsync(ct)
            ?? throw new ForbiddenException("party.farmer_required", "Chỉ chủ hộ nuôi được thao tác này.");
        return await parties.PartyIdOfOperatorAsync(operatorId, ct);
    }

    private async Task ClearDefaultAsync(long partyId, string siteType, CancellationToken ct)
    {
        await db.PartySites.Where(s => s.PartyId == partyId && s.SiteType == siteType && s.IsDefault)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDefault, false), ct);
    }

    private static void RequireCoordinates(PartySite site)
    {
        if ((site.Latitude is null) != (site.Longitude is null))
            throw new BusinessRuleException("party.coordinates_pair", "Vĩ độ và kinh độ phải nhập cùng nhau.");
        if (site.SiteType == "Farm" && site.Latitude is null)
            throw new BusinessRuleException("party.farm_coordinates", "Trại phải có vĩ độ và kinh độ để tính khoảng cách giao (BR-021).");
    }

    private static string Prefix(string siteType) => siteType switch
    {
        "Farm" => "TRAI", "QcStation" => "TKP", "Warehouse" => "KHO", _ => "DC",
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static object Snapshot(Party p) => new
    {
        p.LegalName, p.PartyType, p.RegistrationNo, p.Representative, p.Phone, p.VerificationStatus, p.RejectReason,
    };

    private static PartySiteResponse ToSite(PartySite s) => new(s.PartyRecordId, s.SiteCode, s.SiteType, s.Name, s.AddressLine, s.Province,
        s.Latitude, s.Longitude, s.ContactName, s.ContactPhone, s.IsDefault, s.Status, s.FullAddress, s.DeliveryPinConfirmed);
}

/// <summary>Thống kê uy tín của Nhân viên kiểm phẩm (BR-017): số con đã duyệt hạng và số khiếu nại được chấp nhận.</summary>
/// <summary>BR-017: thống kê theo từng Nhân viên kiểm phẩm số con đã duyệt hạng và số khiếu nại được chấp nhận trên cua mình duyệt.</summary>
public static class QcStats
{
    public static async Task<Dictionary<long, (int Approved, int AcceptedClaims)>> LoadAsync(AppDbContext db, IReadOnlyList<long> userIds, CancellationToken ct)
    {
        var approved = await db.GradeDecisions.AsNoTracking()
            .Where(d => d.Status == "Approved" && d.DecidedBy != null && userIds.Contains(d.DecidedBy.Value))
            .GroupBy(d => d.DecidedBy!.Value).Select(g => new { g.Key, Count = g.Select(x => x.CrabUnitId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        // Khiếu nại được chấp nhận trên dòng giao có cua do người này duyệt hạng (đếm mỗi khiếu nại một lần cho mỗi người).
        var claims = await (from c in db.CustomerClaims
                            join s in db.Shipments on c.ShipmentId equals s.DeliveryRecordId
                            join a in db.InventoryAllocations on new { c.OrderId, LineId = (long?)c.LineId, TrancheId = (long?)s.TrancheId }
                                equals new { a.OrderId, a.LineId, a.TrancheId }
                            join d in db.GradeDecisions on a.GradeDecisionId equals d.GradeDecisionId
                            where c.Status == "Accepted" && d.DecidedBy != null && userIds.Contains(d.DecidedBy.Value)
                            select new { ClaimId = c.SalesRecordId, Qc = d.DecidedBy!.Value }).Distinct()
            .GroupBy(x => x.Qc).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return userIds.ToDictionary(id => id, id => (approved.GetValueOrDefault(id), claims.GetValueOrDefault(id)));
    }
}
