using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.Api.Infrastructure.Signing;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Contracts;

/// <summary>
/// UC14 hợp đồng góp vốn (TH-08, TL-19): sinh từ mẫu đang Active cho một khoản góp, xuất PDF, băm <c>draft_hash</c>; ký số lần lượt
/// trên cùng một file qua <see cref="IDigitalSigningService"/>. Bên nào ký trước cũng được (chủ hộ nuôi hoặc nhà đầu tư); bên sau ký
/// nối vào đúng file bên trước đã ký. Mỗi phiên bản file lưu nguyên byte theo mã băm (<see cref="ContractFileStore"/>);
/// đủ hai chữ ký → FullySigned + final_hash. Ký xong thì email báo bên kia (sau khi commit, lỗi email không làm hỏng chữ ký).
/// Sinh và ký chạy trong transaction có khoá chuỗi audit (ghi audit cùng commit).
/// </summary>
public sealed class ContractService(
    AppDbContext db, ICurrentUser me, IAuditLog audit, TimeProvider clock,
    ContractTemplateDocuments templates, ContractPdfRenderer renderer, ContractFileStore files, IDigitalSigningService signing,
    PlatformParameters parameters, IWorkflowEmailNotifier? emailNotifier = null)
{
    public const string LegalNotice = "Bản demo: mẫu hợp đồng chưa được rà soát pháp lý, chỉ dùng để minh hoạ luồng ký số.";
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    // ---------- Sinh hợp đồng ----------

    /// <summary>
    /// Màn 3 luồng góp vốn: hợp đồng của khoản góp đang giữ chỗ (hoặc đã xác nhận) của chính tôi. Đã có thì trả lại đúng hợp đồng đó
    /// (Created = false): mỗi khoản góp chỉ có một hợp đồng (uq_investment_contract_contribution_id).
    /// </summary>
    public Task<(ContractResponse Contract, bool Created)> CreateForContributionAsync(long contributionId, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            if (!me.IsInRole(Roles.Investor))
                throw new ForbiddenException("auth.investor_only", "Chỉ nhà đầu tư mới lập hợp đồng góp vốn.");
            var contribution = await db.Contributions
                .Include(c => c.Batch).ThenInclude(b => b.Operator)
                .Include(c => c.Investor).ThenInclude(i => i.User)
                .Include(c => c.InvestmentContract)
                .SingleOrDefaultAsync(c => c.ContributionId == contributionId, ct)
                ?? throw new NotFoundException("contribution.not_found", "Không tìm thấy khoản góp.");
            if (contribution.InvestorId != me.UserId)
                throw new ForbiddenException("contribution.not_owner", "Khoản góp này không phải của bạn.");
            if (contribution.InvestmentContract is { } existing)
                return (await DescribeAsync(existing.ContractRecordId, ct), false);

            var now = Now();
            if (!IsActive(contribution, now))
                throw new BusinessRuleException("contract.contribution_inactive", "Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không lập hợp đồng được.");
            if (contribution.Batch.Status != "Funding")
                throw new BusinessRuleException("contract.batch_not_funding", "Lô không còn ở giai đoạn gọi vốn.");

            var template = await ActiveTemplateAsync(now, ct);
            var contractNo = $"HD{now.ToOffset(TimeSpan.FromHours(7)):yyyyMMdd}-{contribution.ContributionId:D6}";
            var body = ContractTemplateDocuments.Fill(templates.Read(template.VersionCode, template.ContentHash),
                await PlaceholdersAsync(contribution.Batch, contribution, contractNo, now, ct));
            body += ProcurementClause(contribution.Batch);
            var pdf = renderer.Render(new ContractDocument(contractNo, template.VersionCode, template.ContentHash, now,
                contribution.Batch.Operator.LegalName, InvestorName(contribution.Investor), body));
            var draft = await files.SaveAsync(contractNo, pdf, ct);

            var contract = new InvestmentContract
            {
                ContractNo = contractNo, ContributionId = contribution.ContributionId, TemplateId = template.ContractRecordId,
                Status = ContractStatuses.Draft, SigningMethod = ContractStatuses.DigitalSignature, DraftHash = draft.Sha256,
                CreatedAt = now, UpdatedAt = now,
            };
            db.InvestmentContracts.Add(contract);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("investment_contract", contract.ContractRecordId, "create", null, new
            {
                contractNo, contribution.ContributionId, contribution.Batch.BatchCode, amount = (long)contribution.Amount,
                templateVersion = template.VersionCode, templateHash = template.ContentHash, draftHash = draft.Sha256, status = contract.Status,
            }, now, ct);
            return (await DescribeAsync(contract.ContractRecordId, ct), true);
        }, ct);

    // ---------- Ký số ----------

    /// <summary>
    /// Ký phần của người đang đăng nhập: chủ hộ nuôi của lô (ô Bên A) hoặc nhà đầu tư của khoản góp (ô Bên B). Bên nào ký trước cũng
    /// được: Draft → OperatorSigned hoặc InvestorSigned, bên còn lại ký → FullySigned. Bên đã ký bấm lại → 409 contract.already_signed.
    /// Sau khi commit thì email báo bên kia: còn chờ chữ ký của họ, hoặc hợp đồng đã đủ chữ ký.
    /// </summary>
    public async Task<ContractResponse> SignAsync(long contractId, CancellationToken ct)
    {
        var (response, role) = await SignInTransactionAsync(contractId, ct);
        if (emailNotifier is not null)
            await emailNotifier.NotifyContractSignedAsync(response.ContractId, role, response.Status == ContractStatuses.FullySigned, ct);
        return response;
    }

    private Task<(ContractResponse Response, string Role)> SignInTransactionAsync(long contractId, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var contract = await db.InvestmentContracts
            .Include(c => c.ContractSignatures)
            .Include(c => c.Contribution).ThenInclude(c => c.Batch).ThenInclude(b => b.Operator)
            .Include(c => c.Contribution).ThenInclude(c => c.Investor).ThenInclude(i => i.User)
            .SingleOrDefaultAsync(c => c.ContractRecordId == contractId, ct)
            ?? throw ContractNotFound();
        var role = await SignerRoleAsync(contract, ct);
        if (role == StaffOnly)
            throw new ForbiddenException("contract.owner_only", "Chỉ chủ hộ nuôi mới ký hợp đồng thay hộ nuôi.");
        if (role is null)
            throw new ForbiddenException("contract.not_party", "Bạn không phải một bên ký của hợp đồng này.");
        var now = Now();

        if (contract.Status == ContractStatuses.Void)
            throw new BusinessRuleException("contract.void", "Hợp đồng đã huỷ (khoản góp hết hạn hoặc lô huỷ).");
        if (contract.Status == ContractStatuses.FullySigned)
            throw new ConflictException("contract.already_signed", "Hợp đồng đã đủ hai chữ ký.");
        if (contract.SigningMethod != ContractStatuses.DigitalSignature)
            throw new BusinessRuleException("contract.not_digital", "Hợp đồng này ký ngoài hệ thống (bản scan).");
        if (!IsActive(contract.Contribution, now))
            throw new BusinessRuleException("contract.contribution_inactive", "Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.");
        if (contract.ContractSignatures.Any(s => s.SignerRole == role))
            throw new ConflictException("contract.already_signed", role == ContractStatuses.Operator
                ? "Người nuôi đã ký hợp đồng này." : "Bạn đã ký hợp đồng này, đang chờ người nuôi ký.");
        var otherSigned = contract.ContractSignatures.Any(s => s.SignerRole != role);

        // Ký tiếp trên đúng file hiện hành (bản nháp, hoặc bản bên kia đã ký): chữ ký sau nối vào, không tạo file mới từ mẫu
        var previousHash = CurrentHash(contract);
        var current = await files.ReadAsync(contract.ContractNo, previousHash, ct);
        var signer = await db.AppUsers.AsNoTracking().Where(u => u.UserId == me.UserId).Select(u => u.FullName).SingleAsync(ct);
        var signerName = role == ContractStatuses.Operator ? $"{signer} — {contract.Contribution.Batch.Operator.LegalName}" : signer;
        var signed = await signing.SignAsync(current, signerName, role, ct);
        var stored = await files.SaveAsync(contract.ContractNo, signed.Pdf, ct);

        // signing_order là ô ký trên hợp đồng (CHECK trong CSDL: Operator = 1, Investor = 2), không phải ai ký trước
        contract.ContractSignatures.Add(new ContractSignature
        {
            SignerRole = role, SigningOrder = role == ContractStatuses.Operator ? (byte)1 : (byte)2, SignerUserId = me.UserId,
            ProviderRequestId = signed.ProviderReference, SignedHash = stored.Sha256, SignedAt = now, CreatedAt = now,
        });
        var before = contract.Status;
        if (!otherSigned)
            contract.Status = role == ContractStatuses.Operator ? ContractStatuses.OperatorSigned : ContractStatuses.InvestorSigned;
        else
        {
            contract.Status = ContractStatuses.FullySigned;
            contract.FinalHash = stored.Sha256;
            contract.FinalFileUri = stored.Uri;
            contract.FullySignedAt = now;
        }
        contract.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("investment_contract", contract.ContractRecordId, "sign", new { status = before, hash = previousHash }, new
        {
            status = contract.Status, role, signerUserId = me.UserId, signedHash = stored.Sha256, previousHash,
            providerReference = signed.ProviderReference, contract.FinalHash,
        }, now, ct);
        // BR-072: chữ ký cuối mà tiền đã về thì khoản góp được xác nhận ngay
        if (contract.Status == ContractStatuses.FullySigned)
            await Funding.ContributionConfirmation.TryConfirmAsync(db, audit, contract.Contribution, "contract",
                new { contract.ContractNo, contract.FinalHash }, now, ct);
        return (await DescribeAsync(contract.ContractRecordId, ct), role);
    }, ct);

    // ---------- Xem / tải ----------

    public async Task<ContractResponse> GetAsync(long contractId, CancellationToken ct)
    {
        await RequireAccessAsync(contractId, ct);
        return await DescribeAsync(contractId, ct);
    }

    /// <summary>File PDF hiện hành (bản cuối nếu đã đủ chữ ký), đã băm lại để đối chiếu.</summary>
    public async Task<(byte[] Pdf, string FileName)> GetFileAsync(long contractId, CancellationToken ct)
    {
        var contract = await RequireAccessAsync(contractId, ct);
        return (await files.ReadAsync(contract.ContractNo, CurrentHash(contract), ct), $"{contract.ContractNo}.pdf");
    }

    /// <summary>Hợp đồng của các lô thuộc hộ nuôi của tôi: chờ tôi ký trước, rồi chờ nhà đầu tư, rồi đã xong.</summary>
    public async Task<IReadOnlyList<ContractSummary>> ListForOperatorAsync(CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        var rows = await SummaryQuery(db.InvestmentContracts.Where(c => c.Contribution.Batch.OperatorId == operatorId)).ToListAsync(ct);
        return rows.OrderBy(r => r.Status switch { ContractStatuses.InvestorSigned => 0, ContractStatuses.Draft => 1, ContractStatuses.OperatorSigned => 2, ContractStatuses.FullySigned => 3, _ => 4 })
            .ThenByDescending(r => r.CreatedAt).ToList();
    }

    // ---------- Ký ngoài hệ thống + kho hợp đồng (TH-09, UC15) ----------

    public const long MaxOfflineFileBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Đường dự phòng (TL-19 §3.3): hai bên ký ngoài hệ thống (tay rồi scan, hoặc tự ký số), admin tải đúng file cuối lên.
    /// Lưu nguyên byte, băm SHA-256 ngay khi nhận → FullySigned, signing_method = OfflineUpload. Hệ thống không kiểm tra chữ ký tay
    /// trong bản scan, nên admin phải xác nhận đã đối chiếu đủ chữ ký hai bên (<paramref name="confirmedBothSigned"/>).
    /// </summary>
    public Task<ContractResponse> UploadOfflineAsync(long contractId, Stream file, long length, string? contentType, bool confirmedBothSigned,
        CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("contract.admin_only", "Chỉ quản trị viên tải được bản hợp đồng ký ngoài hệ thống.");
        if (!confirmedBothSigned)
            throw new BusinessRuleException("contract.confirm_signatures", "Hãy xác nhận đã đối chiếu bản scan có đủ chữ ký của hai bên.");
        if (length <= 0 || length > MaxOfflineFileBytes)
            throw new BusinessRuleException("contract.file_size", "File hợp đồng phải là PDF từ 1 byte tới 10 MB.");
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var pdf = buffer.ToArray();
        if (contentType is not "application/pdf" || pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
            throw new BusinessRuleException("contract.file_type", "Chỉ nhận file PDF (bản scan hoặc bản đã ký số).");

        await audit.LockAsync(ct);
        var contract = await db.InvestmentContracts
            .Include(c => c.ContractSignatures)
            .Include(c => c.Contribution)
            .SingleOrDefaultAsync(c => c.ContractRecordId == contractId, ct)
            ?? throw ContractNotFound();
        var now = Now();
        if (contract.Status == ContractStatuses.Void)
            throw new BusinessRuleException("contract.void", "Hợp đồng đã huỷ (khoản góp hết hạn hoặc lô huỷ).");
        if (contract.Status == ContractStatuses.FullySigned)
            throw new ConflictException("contract.already_signed", "Hợp đồng đã đủ chữ ký; muốn thay phải lập phụ lục hoặc phiên bản mới (TL-19).");
        if (!IsActive(contract.Contribution, now))
            throw new BusinessRuleException("contract.contribution_inactive", "Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền.");

        var stored = await files.SaveAsync(contract.ContractNo, pdf, ct);
        var before = new { contract.Status, contract.SigningMethod };
        contract.SigningMethod = ContractStatuses.OfflineUpload;
        contract.Status = ContractStatuses.FullySigned;
        contract.FinalHash = stored.Sha256;
        contract.FinalFileUri = stored.Uri;
        contract.FullySignedAt = now;
        contract.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("investment_contract", contract.ContractRecordId, "offline_upload", before, new
        {
            contract.Status, contract.SigningMethod, finalHash = stored.Sha256, sizeBytes = pdf.Length, receivedAt = now,
            uploadedBy = me.UserId, confirmedBothSigned, previousHash = CurrentHashBefore(contract),
        }, now, ct);
        await Funding.ContributionConfirmation.TryConfirmAsync(db, audit, contract.Contribution, "contract",
            new { contract.ContractNo, contract.FinalHash, contract.SigningMethod }, now, ct);
        return await DescribeAsync(contract.ContractRecordId, ct);
    }, ct);

    // ---------- Ký tay rồi tải bản quét (Điều 24.3 mẫu CT-2026-03) ----------

    /// <summary>
    /// Một bên (nhà đầu tư của khoản góp hoặc chủ hộ nuôi) chọn ký tay: in file, ký, quét thành PDF rồi tải lên. Bản quét được lưu
    /// nguyên byte theo mã băm và trở thành file hiện hành; hợp đồng chuyển sang <c>OfflineUpload</c> nhưng CHƯA đủ chữ ký cho tới khi
    /// Admin đối chiếu đủ chữ ký hai Bên và duyệt (<see cref="ApproveScanAsync"/>). Tải lại thì bản mới thay bản đang chờ.
    /// </summary>
    public Task<ContractResponse> SubmitScanAsync(long contractId, Stream file, long length, string? contentType, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            var pdf = await ReadPdfAsync(file, length, contentType, ct);
            await audit.LockAsync(ct);
            var contract = await LoadForScanAsync(contractId, ct);
            var role = await SignerRoleAsync(contract, ct);
            if (role == StaffOnly)
                throw new ForbiddenException("contract.owner_only", "Chỉ chủ hộ nuôi mới tải bản ký tay thay hộ nuôi.");
            if (role is null)
                throw new ForbiddenException("contract.not_party", "Bạn không phải một bên ký của hợp đồng này.");
            var now = Now();
            RequireOpenForScan(contract, now);

            var stored = await files.SaveAsync(contract.ContractNo, pdf, ct);
            var before = new { contract.Status, contract.SigningMethod, contract.FinalHash };
            contract.SigningMethod = ContractStatuses.OfflineUpload;
            contract.FinalFileUri = stored.Uri;
            contract.FinalHash = stored.Sha256;
            contract.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("investment_contract", contract.ContractRecordId, "scan_submit", before, new
            {
                contract.Status, contract.SigningMethod, scanHash = stored.Sha256, sizeBytes = pdf.Length, submittedBy = me.UserId, role, receivedAt = now,
            }, now, ct);
            return await DescribeAsync(contract.ContractRecordId, ct);
        }, ct);

    /// <summary>
    /// Bỏ bản quét đang chờ đối chiếu, quay lại ký số: bên đã tải (nhà đầu tư, chủ hộ nuôi) tự rút, hoặc Admin trả lại khi bản quét
    /// thiếu chữ ký. Các chữ ký số đã có giữ nguyên, file hiện hành trở về bản trước bản quét.
    /// </summary>
    public Task<ContractResponse> WithdrawScanAsync(long contractId, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        await audit.LockAsync(ct);
        var contract = await LoadForScanAsync(contractId, ct);
        var admin = me.IsInRole(Roles.PlatformAdmin);
        var role = admin ? null : await SignerRoleAsync(contract, ct);
        if (!admin && role is not (ContractStatuses.Investor or ContractStatuses.Operator))
            throw new ForbiddenException("contract.not_party", "Bạn không phải một bên ký của hợp đồng này.");
        if (!IsScanPending(contract))
            throw new BusinessRuleException("contract.no_scan", "Hợp đồng này không có bản ký tay nào đang chờ đối chiếu.");
        var now = Now();
        var before = new { contract.Status, contract.SigningMethod, contract.FinalHash };
        contract.SigningMethod = ContractStatuses.DigitalSignature;
        contract.FinalFileUri = null;
        contract.FinalHash = null;
        contract.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("investment_contract", contract.ContractRecordId, admin ? "scan_reject" : "scan_withdraw", before,
            new { contract.Status, contract.SigningMethod, by = me.UserId }, now, ct);
        return await DescribeAsync(contract.ContractRecordId, ct);
    }, ct);

    /// <summary>
    /// Admin đã đối chiếu bản quét có đủ chữ ký hai Bên: hợp đồng đủ chữ ký (bản cuối là bản quét), rồi xác nhận khoản góp nếu tiền
    /// cũng đã về (BR-072). Hệ thống không đọc được chữ ký tay nên bắt buộc <paramref name="confirmedBothSigned"/>.
    /// </summary>
    public Task<ContractResponse> ApproveScanAsync(long contractId, bool confirmedBothSigned, CancellationToken ct) => db.InTransactionAsync(async () =>
    {
        if (!me.IsInRole(Roles.PlatformAdmin))
            throw new ForbiddenException("contract.admin_only", "Chỉ quản trị viên duyệt được bản hợp đồng ký tay.");
        if (!confirmedBothSigned)
            throw new BusinessRuleException("contract.confirm_signatures", "Hãy xác nhận đã đối chiếu bản quét có đủ chữ ký của hai bên.");
        await audit.LockAsync(ct);
        var contract = await LoadForScanAsync(contractId, ct);
        if (!IsScanPending(contract))
            throw new BusinessRuleException("contract.no_scan", "Hợp đồng này không có bản ký tay nào đang chờ đối chiếu.");
        var now = Now();
        if (!IsActive(contract.Contribution, now))
            throw new BusinessRuleException("contract.contribution_inactive", "Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền.");
        var before = new { contract.Status, contract.SigningMethod };
        contract.Status = ContractStatuses.FullySigned;
        contract.FullySignedAt = now;
        contract.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("investment_contract", contract.ContractRecordId, "scan_approve", before, new
        {
            contract.Status, contract.SigningMethod, contract.FinalHash, approvedBy = me.UserId, confirmedBothSigned,
        }, now, ct);
        await Funding.ContributionConfirmation.TryConfirmAsync(db, audit, contract.Contribution, "contract",
            new { contract.ContractNo, contract.FinalHash, contract.SigningMethod }, now, ct);
        return await DescribeAsync(contract.ContractRecordId, ct);
    }, ct);

    /// <summary>Bản ký tay đã tải lên, đang chờ Admin đối chiếu.</summary>
    internal static bool IsScanPending(InvestmentContract c)
        => c.SigningMethod == ContractStatuses.OfflineUpload && c.FinalHash != null
           && c.Status is ContractStatuses.Draft or ContractStatuses.OperatorSigned or ContractStatuses.InvestorSigned;

    private async Task<InvestmentContract> LoadForScanAsync(long contractId, CancellationToken ct)
        => await db.InvestmentContracts
               .Include(c => c.ContractSignatures)
               .Include(c => c.Contribution).ThenInclude(c => c.Batch)
               .SingleOrDefaultAsync(c => c.ContractRecordId == contractId, ct)
           ?? throw ContractNotFound();

    private static void RequireOpenForScan(InvestmentContract contract, DateTimeOffset now)
    {
        if (contract.Status == ContractStatuses.Void)
            throw new BusinessRuleException("contract.void", "Hợp đồng đã huỷ (khoản góp hết hạn hoặc lô huỷ).");
        if (contract.Status == ContractStatuses.FullySigned)
            throw new ConflictException("contract.already_signed", "Hợp đồng đã đủ hai chữ ký.");
        if (!IsActive(contract.Contribution, now))
            throw new BusinessRuleException("contract.contribution_inactive", "Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.");
    }

    private static async Task<byte[]> ReadPdfAsync(Stream file, long length, string? contentType, CancellationToken ct)
    {
        if (length <= 0 || length > MaxOfflineFileBytes)
            throw new BusinessRuleException("contract.file_size", "File hợp đồng phải là PDF từ 1 byte tới 10 MB.");
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var pdf = buffer.ToArray();
        if (contentType is not "application/pdf" || pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
            throw new BusinessRuleException("contract.file_type", "Chỉ nhận file PDF (bản quét hoặc bản đã ký số).");
        return pdf;
    }

    /// <summary>Tab Hợp đồng của cổng nhà đầu tư: chỉ hợp đồng của các khoản góp của chính tôi.</summary>
    public async Task<IReadOnlyList<ContractSummary>> ListMineAsync(CancellationToken ct)
    {
        if (!me.IsInRole(Roles.Investor))
            throw new ForbiddenException("auth.investor_only", "Chỉ nhà đầu tư mới có hợp đồng góp vốn.");
        var userId = me.UserId;
        return await SummaryQuery(db.InvestmentContracts.Where(c => c.Contribution.InvestorId == userId)).ToListAsync(ct);
    }

    public Task<ContractPage> PageMineAsync(ContractListQuery filter, PageQuery paging, CancellationToken ct)
    {
        if (!me.IsInRole(Roles.Investor))
            throw new ForbiddenException("auth.investor_only", "Chỉ nhà đầu tư mới có hợp đồng góp vốn.");
        var userId = me.UserId;
        return PageAsync(db.InvestmentContracts.Where(c => c.Contribution.InvestorId == userId), ContractStatuses.OperatorSigned, ContractStatuses.InvestorSigned, filter, paging, ct);
    }

    public Task<ContractPage> PageForOperatorAsync(ContractListQuery filter, PageQuery paging, CancellationToken ct)
    {
        var operatorId = me.RequireOperatorId();
        return PageAsync(db.InvestmentContracts.Where(c => c.Contribution.Batch.OperatorId == operatorId), ContractStatuses.InvestorSigned, ContractStatuses.OperatorSigned, filter, paging, ct);
    }

    /// <param name="otherSigned">Trạng thái khi chỉ bên kia đã ký (tới lượt người xem).</param>
    /// <param name="iSigned">Trạng thái khi chỉ người xem đã ký.</param>
    private async Task<ContractPage> PageAsync(IQueryable<InvestmentContract> mine, string otherSigned, string iSigned, ContractListQuery filter, PageQuery paging,
        CancellationToken ct)
    {
        // Cùng quy tắc với AwaitsSignature: hợp đồng ký số còn mở mà người xem chưa ký, bên nào ký trước cũng được.
        var awaiting = mine.Where(c => c.SigningMethod == ContractStatuses.DigitalSignature && (c.Status == ContractStatuses.Draft || c.Status == otherSigned));
        var query = filter.Group switch
        {
            "AwaitingMe" => awaiting,
            "AwaitingOther" => mine.Where(c => c.Status == iSigned),
            "Done" => mine.Where(c => c.Status == ContractStatuses.FullySigned),
            _ => mine,
        };
        var page = await Summaries(Search(query, filter)
            .OrderBy(c => c.Status == otherSigned ? 0 : c.Status == ContractStatuses.Draft ? 1 : c.Status == iSigned ? 2 : c.Status == ContractStatuses.FullySigned ? 3 : 4)
            .ThenByDescending(c => c.ContractRecordId)).ToPagedAsync(paging, ct);
        return new ContractPage(page.Items, page.Page, page.PageSize, page.Total, await awaiting.CountAsync(ct),
            await mine.GroupBy(c => c.Status).Select(g => new StatusCount(g.Key, g.Count())).ToListAsync(ct));
    }

    /// <summary>Kho hợp đồng của một lô cho admin.</summary>
    public async Task<PagedResult<ContractSummary>> ListForBatchAsync(string batchCode, SearchQuery filter, PageQuery paging, CancellationToken ct)
    {
        if (!await db.Batches.AnyAsync(b => b.BatchCode == batchCode, ct))
            throw new NotFoundException("batch.not_found", "Không tìm thấy lô.");
        return await SummaryQuery(Search(db.InvestmentContracts.Where(c => c.Contribution.Batch.BatchCode == batchCode), filter)).ToPagedAsync(paging, ct);
    }

    /// <summary>Tìm theo số hợp đồng, tên nhà đầu tư, tên Lô, tên trại, mã Lô.</summary>
    private IQueryable<InvestmentContract> Search(IQueryable<InvestmentContract> contracts, SearchQuery filter)
    {
        foreach (var (word, code) in filter.Words())
        {
            var lots = db.Batches.Matching(word);
            contracts = contracts.Where(c => c.ContractNo.Contains(code) || lots.Any(b => b.BatchId == c.Contribution.BatchId)
                || EF.Functions.Collate(c.Contribution.Investor.User.FullName, PagingExtensions.NoAccent).Contains(word));
        }
        return contracts;
    }

    /// <summary>Mã băm bản trước khi thay bằng bản tải lên (bản nháp hoặc bản đã có chữ ký số gần nhất).</summary>
    private static string CurrentHashBefore(InvestmentContract c)
        => c.ContractSignatures.OrderByDescending(s => s.SignedAt).ThenByDescending(s => s.ContractRecordId).Select(s => s.SignedHash).FirstOrDefault() ?? c.DraftHash;

    // ---------- Dùng chung ----------

    internal static IQueryable<ContractSummary> SummaryQuery(IQueryable<InvestmentContract> contracts)
        => Summaries(contracts.OrderByDescending(c => c.ContractRecordId));

    private static IQueryable<ContractSummary> Summaries(IOrderedQueryable<InvestmentContract> contracts) => contracts
        .Select(c => new ContractSummary(
            c.ContractRecordId, c.ContractNo, c.Status, c.SigningMethod, c.Contribution.Batch.BatchCode, c.Contribution.Batch.Title,
            c.Contribution.Investor.User.FullName,
            (long)c.Contribution.Amount, c.Contribution.Status,
            c.SigningMethod != ContractStatuses.DigitalSignature ? null
                : c.Status == ContractStatuses.OperatorSigned ? ContractStatuses.Investor
                : c.Status == ContractStatuses.InvestorSigned ? ContractStatuses.Operator : null,
            c.CreatedAt, c.FullySignedAt));

    /// <summary>Bên còn lại phải ký khi đã có một chữ ký số; chưa ai ký thì null (bên nào ký trước cũng được).</summary>
    private static string? NextSigner(InvestmentContract c) => c.SigningMethod != ContractStatuses.DigitalSignature ? null : c.Status switch
    {
        ContractStatuses.OperatorSigned => ContractStatuses.Investor,
        ContractStatuses.InvestorSigned => ContractStatuses.Operator,
        _ => null,
    };

    /// <summary>Hợp đồng ký số còn mở (chưa đủ chữ ký, chưa huỷ) và bên này chưa ký.</summary>
    private static bool AwaitsSignature(InvestmentContract c, string? role)
        => role is ContractStatuses.Operator or ContractStatuses.Investor
           && c.SigningMethod == ContractStatuses.DigitalSignature
           && c.Status is ContractStatuses.Draft or ContractStatuses.OperatorSigned or ContractStatuses.InvestorSigned
           && !c.ContractSignatures.Any(s => s.SignerRole == role);

    internal async Task<ContractResponse> DescribeAsync(long contractId, CancellationToken ct)
    {
        var c = await db.InvestmentContracts.AsNoTracking()
            .Include(x => x.Template)
            .Include(x => x.ContractSignatures).ThenInclude(s => s.SignerUser)
            .Include(x => x.Contribution).ThenInclude(x => x.Batch).ThenInclude(b => b.Operator)
            .Include(x => x.Contribution).ThenInclude(x => x.Investor).ThenInclude(i => i.User)
            .SingleAsync(x => x.ContractRecordId == contractId, ct);
        var next = NextSigner(c);
        var canSign = IsActive(c.Contribution, clock.GetUtcNow()) && AwaitsSignature(c, await SignerRoleAsync(c, ct));
        return new ContractResponse(
            c.ContractRecordId, c.ContractNo, c.Status, c.SigningMethod, c.Contribution.Batch.BatchCode, c.Contribution.Batch.Title,
            c.Contribution.Batch.Operator.LegalName, InvestorName(c.Contribution.Investor), c.ContributionId, (long)c.Contribution.Amount,
            c.Contribution.Status, c.Template.VersionCode, c.DraftHash, CurrentHash(c), c.FinalHash, c.FullySignedAt, c.CreatedAt,
            c.ContractSignatures.OrderBy(s => s.SigningOrder)
                .Select(s => new ContractSignatureResponse(s.SignerRole, s.SigningOrder, s.SignerUser.FullName, s.SignedAt, s.SignedHash, s.ProviderRequestId))
                .ToList(),
            next, canSign, LegalNotice, await CapitalConfirmationAsync(c, ct));
    }

    /// <summary>
    /// Phụ lục 3 (Xác nhận chốt vốn): bản PDF đã ký để trống bảng này vì lúc ký chưa đóng gọi vốn. Lô mở rồi thì tính từ số đã chốt;
    /// không sửa file đã ký. Null khi hợp đồng chưa đủ chữ ký hoặc Lô chưa đóng gọi vốn.
    /// </summary>
    private async Task<CapitalConfirmationResponse?> CapitalConfirmationAsync(InvestmentContract c, CancellationToken ct)
    {
        var batch = c.Contribution.Batch;
        if (c.Status != ContractStatuses.FullySigned || batch.CapitalClosedAt is not { } closedAt || batch.TotalConfirmedCapital is not > 0) return null;
        var counted = await db.Contributions.AsNoTracking()
            .Where(x => x.BatchId == batch.BatchId && x.ConfirmedAt != null && x.ConfirmedAt <= closedAt)
            .Select(x => new { x.ContributionId, x.InvestorId, x.Amount }).ToListAsync(ct);
        var total = (long)counted.Sum(x => x.Amount);
        // Khoản góp không nằm trong đợt chốt, hoặc dữ liệu mẫu cũ thiếu khoản góp: không đủ căn cứ để lập phụ lục
        if (total < (long)batch.TotalConfirmedCapital || counted.All(x => x.ContributionId != c.ContributionId)) return null;
        var kept = await db.CapitalShares.AsNoTracking().Where(s => s.BatchId == batch.BatchId && s.InvestorId == c.Contribution.InvestorId)
            .Select(s => (decimal?)s.ConfirmedAmount).SingleOrDefaultAsync(ct);
        if (kept is null) return null;
        var mine = counted.Where(x => x.InvestorId == c.Contribution.InvestorId).Sum(x => x.Amount);
        return new CapitalConfirmationResponse(closedAt, total, (long)c.Contribution.Amount,
            Math.Round(c.Contribution.Amount * 100m / total, 4), batch.FundedQuantity, (long)(mine - kept.Value));
    }

    /// <summary>Ai được xem: nhà đầu tư của khoản góp, thành viên hộ nuôi của lô, admin. Người khác → 404 (không lộ là có hợp đồng).</summary>
    internal async Task<InvestmentContract> RequireAccessAsync(long contractId, CancellationToken ct)
    {
        var contract = await db.InvestmentContracts.AsNoTracking()
            .Include(c => c.ContractSignatures)
            .Include(c => c.Contribution).ThenInclude(c => c.Batch)
            .SingleOrDefaultAsync(c => c.ContractRecordId == contractId, ct)
            ?? throw ContractNotFound();
        var allowed = me.IsInRole(Roles.PlatformAdmin)
                      || contract.Contribution.InvestorId == me.UserId
                      || (me.OperatorId is { } operatorId && operatorId == contract.Contribution.Batch.OperatorId);
        return allowed ? contract : throw ContractNotFound();
    }

    /// <summary>Nhân viên (Staff) của hộ nuôi xem được hợp đồng nhưng không ký thay hộ nuôi.</summary>
    private const string StaffOnly = "Staff";

    /// <summary>
    /// Vai trò ký của người đang đăng nhập với hợp đồng này: Investor (nhà đầu tư của khoản góp), Operator (chủ hộ nuôi của lô),
    /// <see cref="StaffOnly"/> (nhân viên hộ nuôi), hoặc null (không phải một bên).
    /// </summary>
    private async Task<string?> SignerRoleAsync(InvestmentContract contract, CancellationToken ct)
    {
        if (!me.IsAuthenticated) return null;
        if (me.IsInRole(Roles.Investor) && contract.Contribution.InvestorId == me.UserId) return ContractStatuses.Investor;
        if (me.OperatorId is not { } operatorId || operatorId != contract.Contribution.Batch.OperatorId) return null;
        var isOwner = await db.OperatorMembers.AnyAsync(m => m.UserId == me.UserId && m.OperatorId == operatorId && m.MemberRole == "Owner", ct);
        return isOwner ? ContractStatuses.Operator : StaffOnly;
    }

    internal static string CurrentHash(InvestmentContract c)
        => c.FinalHash ?? c.ContractSignatures.OrderByDescending(s => s.SignedAt).ThenByDescending(s => s.ContractRecordId).Select(s => s.SignedHash).FirstOrDefault() ?? c.DraftHash;

    private static bool IsActive(Contribution c, DateTimeOffset now)
        => c.Status == "Confirmed" || (c.Status == "Reserved" && c.ExpiresAt > now);

    // ---------- Bản nháp hợp đồng của Lô ----------

    private const string DraftNo = "BẢN NHÁP";
    private const string Blank = "…………";

    /// <summary>Phụ lục 1 của Lô trả thẳng (V117): nói rõ tiền cua đi tới ai và phần không dùng hết thuộc về ai, thay cho câu chung ở khoản 3 Điều 8 và khoản 1 Điều 9.</summary>
    private const string DirectSeedPayRow =
        "\n| | Tiền cua được chuyển từ Tài khoản của Lô thẳng cho nhà cung cấp cua theo khối lượng cân thật, không vượt dòng trên, không chuyển qua Bên A (áp dụng thay khoản 1 Điều 9 cho phần tiền cua). " +
        "Phần tiền cua không dùng hết ở lại Tài khoản của Lô và tính vào Quỹ doanh thu, không thuộc riêng Bên A (áp dụng thay khoản 3 Điều 8 cho phần tiền cua). | | | | |";
    private static readonly string[] PreviewInvestorPendingKeys =
    [
        "investor.full_name",
        "investor.id_or_tax_code",
        "investor.address",
        "investor.phone",
        "investor.payout_account",
        "contribution.amount",
        "contribution.amount_words",
    ];

    private async Task<Batch> LoadBatchForPreviewAsync(string batchCode, CancellationToken ct)
    {
        var code = batchCode.Trim().ToUpperInvariant();
        var batch = await db.Batches.AsNoTracking().Include(b => b.Operator).SingleOrDefaultAsync(b => b.BatchCode == code, ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        // Nhà đầu tư xem được hợp đồng mẫu của Lô đang gọi vốn, trước khi giữ chỗ và chuyển tiền.
        var investorPreview = me.IsInRole(Roles.Investor) && batch.Status == "Funding";
        if (!me.IsInRole(Roles.PlatformAdmin) && !investorPreview
            && !await db.OperatorMembers.AnyAsync(m => m.OperatorId == batch.OperatorId && m.UserId == me.UserId, ct))
            throw new ForbiddenException("batch.not_owner", "Lô này không thuộc hộ nuôi của bạn.");
        if (batch.BatchMode != "P")
            throw new BusinessRuleException("contract.preview_p_only", "Chỉ Lô hợp tác góp vốn (lô P) mới có hợp đồng góp vốn.");
        return batch;
    }

    /// <summary>
    /// Bản nháp hợp đồng của Lô khi chưa có nhà đầu tư: người nuôi xem ở bước Gửi duyệt, Admin xem khi duyệt Lô
    /// (Business Rule v1.5: Admin duyệt Lô cùng hợp đồng mẫu trước khi mở gọi vốn), nhà đầu tư xem khi Lô đang gọi vốn,
    /// trước khi giữ chỗ. Điền từ form đăng ký Lô, hồ sơ trại,
    /// kế hoạch chi phí mới nhất và tham số hiện hành; phần nhà đầu tư và số tiền góp để chấm. Không lưu gì, không ghi audit.
    /// </summary>
    public async Task<(byte[] Pdf, string FileName)> PreviewForBatchAsync(string batchCode, CancellationToken ct)
    {
        var batch = await LoadBatchForPreviewAsync(batchCode, ct);
        var now = Now();
        var template = await ActiveTemplateAsync(now, ct);
        var body = ContractTemplateDocuments.Fill(templates.Read(template.VersionCode, template.ContentHash),
            await PlaceholdersAsync(batch, null, DraftNo, now, ct));
        body += ProcurementClause(batch);
        var pdf = renderer.Render(new ContractDocument(DraftNo, template.VersionCode, template.ContentHash, now,
            batch.Operator.LegalName, "Nhà đầu tư góp vốn", body));
        return (pdf, $"Ban-nhap-hop-dong-{batch.BatchCode}.pdf");
    }

    /// <summary>
    /// Nội dung bản xem trước hợp đồng Lô P dạng JSON (mẫu gốc + map giá trị đã điền) để giao diện web render tờ A4 và tô sáng dữ liệu vừa nhập.
    /// Dùng chung kiểm tra quyền và <see cref="PlaceholdersAsync"/> với bản PDF; không lưu gì, không ghi audit.
    /// </summary>
    public async Task<ContractPreviewContentResponse> PreviewContentForBatchAsync(string batchCode, CancellationToken ct)
    {
        var batch = await LoadBatchForPreviewAsync(batchCode, ct);
        var now = Now();
        var template = await ActiveTemplateAsync(now, ct);
        var rawTemplate = templates.Read(template.VersionCode, template.ContentHash);
        rawTemplate += ProcurementClause(batch);
        var values = await PlaceholdersAsync(batch, null, DraftNo, now, ct);
        return new ContractPreviewContentResponse(
            batch.BatchCode, DraftNo, template.VersionCode, now,
            batch.Operator.LegalName, "Nhà đầu tư góp vốn", LegalNotice,
            rawTemplate, values, PreviewInvestorPendingKeys);
    }

    private static string ProcurementClause(Batch batch) => batch.ProcScheduleHours is { } hours
        ? $"\n\nĐiều kiện nhận cua sau chốt vốn\nTrại xác nhận lịch trong tối đa {hours} giờ (hoặc sớm hơn theo thời gian bố trí QC). " +
          $"Hạn giao lần đầu {batch.ProcDeliveryDays} ngày (168 giờ khi mặc định 7 ngày). Admin có thể gia hạn một lần thêm {batch.ProcExtensionDays} ngày, tính từ cùng mốc mở mua nguồn. " +
          "Trước khi nhận hàng, Admin có thể duyệt thay nhà cung cấp một lần nếu giữ nguyên quy cách, số con và quyền lợi đã cam kết; trại chịu phần vượt ngân sách nếu có. " +
          $"Hồ sơ ngoại lệ được nhắc sau {batch.ProcAdminRemindHours ?? 12} giờ, chuyển cấp sau {batch.ProcAdminReviewHours ?? 24} giờ và xét dự phòng sau {batch.ProcAdminFallbackHours ?? 48} giờ kể từ hạn giao. " +
          "Lô không thể triển khai được đối soát vốn và cọc đã thu; chỉ xác nhận hoàn tiền sau xác nhận thành công của đối tác thanh toán."
        : string.Empty;

    private async Task<ContractTemplate> ActiveTemplateAsync(DateTimeOffset now, CancellationToken ct)
        => await db.ContractTemplates.AsNoTracking()
               .Where(t => t.Status == "Active" && t.EffectiveFrom <= now)
               .OrderByDescending(t => t.EffectiveFrom)
               .FirstOrDefaultAsync(ct)
           ?? throw new AppException(StatusCodes.Status500InternalServerError, "contract.no_active_template", "Chưa có mẫu hợp đồng đang hiệu lực. Báo quản trị viên.");

    private static string InvestorName(Investor investor) => investor.User.FullName;

    /// <summary>
    /// Dữ liệu điền vào {{placeholder}} của mẫu hợp đồng (CT-2026-01..CT-2026-09). Trường chưa có dữ liệu để trống: mẫu in "—", không in số 0.
    /// Các khoá annex.* là các dòng bảng Markdown của phụ lục (chi phí, mốc, bậc thù lao, chào giá), luôn có ít nhất một dòng.
    /// </summary>
    /// <remarks>
    /// Không có khoản góp (<paramref name="contribution"/> null) là bản nháp của Lô: lấy kế hoạch chi phí mới nhất kể cả chưa khoá,
    /// Chi phí chuẩn mỗi con và vốn mục tiêu tính từ kế hoạch đó, phí và mức góp tối thiểu theo tham số hiện hành, phần nhà đầu tư để chấm.
    /// </remarks>
    internal async Task<Dictionary<string, string>> PlaceholdersAsync(Batch batch, Contribution? contribution, string contractNo, DateTimeOffset now, CancellationToken ct)
    {
        var investor = contribution?.Investor;
        var preview = contribution is null;
        var local = now.ToOffset(TimeSpan.FromHours(7));
        var cost = await db.StandardCostVersions.AsNoTracking()
            .Where(v => v.BatchId == batch.BatchId && (preview || v.Status == "Locked"))
            .OrderByDescending(v => v.VersionNo)
            .Select(v => new { v.CostRecordId, v.VersionNo, v.LockedAt, v.SeedWeightTolerancePct, Items = v.StandardCostItems.OrderBy(i => i.CostRecordId)
                .Select(i => new { i.Category, i.Description, i.Quantity, i.Unit, i.UnitPrice, i.TrancheNo, i.CostBearer }).ToList() })
            .FirstOrDefaultAsync(ct);
        var batchItems = cost?.Items.Where(i => i.CostBearer is null or "Batch").ToList() ?? [];
        var costTotal = batchItems.Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var offtake = contribution is null ? null : await db.OfftakeCommitments.AsNoTracking()
            .Where(o => o.ContributionId == contribution.ContributionId && o.Status != "Cancelled")
            .OrderByDescending(o => o.ContractRecordId)
            .FirstOrDefaultAsync(ct);
        var tiers = await db.RemunerationTiers.AsNoTracking().Where(t => t.BatchId == batch.BatchId).OrderBy(t => t.TierNo).ToListAsync(ct);
        var costVersionId = cost?.CostRecordId ?? 0;
        var plans = await db.StandardCostTranchePlans.AsNoTracking()
            .Where(p => p.CostVersionId == costVersionId).OrderBy(p => p.TrancheNo).ToListAsync(ct);
        var sizeRules = await SpecWeightLabels.LoadSizeRulesAsync(db, batch.GradeRuleSetId, batch.CrabType, ct);
        var offers = (await db.Offers.AsNoTracking().Where(o => o.BatchId == batch.BatchId)
            .OrderByDescending(o => o.PricePerKg).Select(o => new { o.Spec.SizeCode, o.Spec.Name, o.ConversionWeightG, o.PricePerKg }).ToListAsync(ct))
            .Select(o => new { Name = SpecWeightLabels.FormatRange(o.SizeCode, sizeRules.GetValueOrDefault(o.SizeCode), o.Name), o.ConversionWeightG, o.PricePerKg })
            .ToList();
        var representative = await db.OperatorMembers.AsNoTracking()
            .Where(m => m.OperatorId == batch.OperatorId && m.MemberRole == "Owner").OrderBy(m => m.JoinedAt)
            .Select(m => m.User.FullName).FirstOrDefaultAsync(ct);
        var operatorAccountText = await ReadPayoutTextAsync(
            q => q.Where(a => a.OwnerOperatorId == batch.OperatorId && a.Status == "Active" && a.NameMatchStatus == "Matched"),
            preview
                ? "Chưa khai tài khoản nhận tiền trên CrabShare (cần bổ sung trước khi giải ngân)"
                : "tài khoản nhận tiền của hộ nuôi đã xác minh trên CrabShare", ct);
        var investorAccountText = investor is null ? Blank : await ReadPayoutTextAsync(
            q => q.Where(a => a.OwnerUserId == investor.UserId && a.Status == "Active"),
            "tài khoản nhận tiền của Bên B đã xác minh trên CrabShare", ct);
        var operatorPhone = batch.Operator.PartyId is { } operatorPartyId
            ? await db.Parties.AsNoTracking().Where(p => p.PartyId == operatorPartyId).Select(p => p.Phone).SingleOrDefaultAsync(ct) : null;
        var (investorId, investorAddress, investorPhone) = investor is null ? (Blank, Blank, Blank) : await InvestorIdentityAsync(investor, ct);
        // Tham số nền tảng đọc theo lúc Lô mở gọi vốn (BR-218); thiếu tham số thì để trống, không chặn việc lập hợp đồng
        var paramsAt = await parameters.SnapshotAsync(batch.FundingOpenAt ?? now, ct);
        string Param(string key) => paramsAt.TryGetValue(key, out var v) ? v.ToString("0.##", Vi) : "";
        string Vnd(decimal? v) => v is { } x ? x.ToString("N0", Vi) : "";
        string Pct(decimal? v) => v is { } x ? x.ToString("0.##", Vi) : "";
        decimal? ParamValue(string key) => paramsAt.TryGetValue(key, out var v) ? v : null;

        // Trước khi Admin duyệt, Lô chưa có Chi phí chuẩn mỗi con và vốn mục tiêu (BR-033, BR-034): bản nháp tính từ kế hoạch chi phí
        var perCrab = (long)(batch.StandardCostPerCrab
            ?? (preview && costTotal > 0 && batch.SeedQuantity > 0 ? BatchService.CostPerCrab((long)costTotal, batch.SeedQuantity) : 0));
        var approved = batch.StandardCostPerCrab is not null;
        var planned = batch.SeedQuantity;
        var fullAmount = perCrab * planned;
        var milestoneRows = new List<string>();
        long[]? v2Amounts = null;
        if (BatchMilestonePolicy.IsTwoMilestoneV2(batch) && plans.Count == 2 && perCrab > 0 && planned > 0)
        {
            var costItems = await db.StandardCostItems.AsNoTracking().Where(i => i.CostVersionId == costVersionId).ToListAsync(ct);
            var (s, o, r) = BatchMilestonePolicy.SplitCostItems(costItems);
            if (s > 0 && o > 0 && r <= 0)
            {
                var exact = BatchMilestonePolicy.ComputeExactAmounts(fullAmount, s, o);
                v2Amounts = [exact.M1, exact.M2];
            }
        }
        var seedAmount = batchItems.Where(i => i.Category == "Seed").Sum(i => BatchService.Amount(i.Quantity, i.UnitPrice));
        var allocated = 0L;
        for (var i = 0; i < plans.Count; i++)
        {
            var p = plans[i];
            long? amount = v2Amounts is not null ? v2Amounts[i]
                : perCrab <= 0 || p.Pct is null ? null
                : i == plans.Count - 1 ? fullAmount - allocated : BatchService.MilestoneAmount(p.Pct.Value, perCrab, planned);
            allocated += amount ?? 0;
            var when = p.MilestoneKind == "Settlement" ? "Khi quyết toán" : p.PlannedDate is { } d ? $"Dự kiến {d:dd/MM/yyyy}" : "Theo tiến độ Lô";
            var pctText = p.Pct is { } pct
                ? (v2Amounts is not null && amount is > 0 && amount.Value * 10000m / fullAmount < 1m ? "< 0,01%" : pct.ToString("0.00", Vi) + "%")
                : "—";
            // Trả thẳng (V117): tách phần tiền cua thành dòng riêng để Bên B thấy tiền đi tới ai, khi nào.
            if (batch.PaysSupplierDirectly() && p.MilestoneKind == "Receipt" && seedAmount > 0 && seedAmount < amount && p.Pct is { } fullPct)
            {
                var seedPct = decimal.Round(seedAmount * 100m / fullAmount, 2, MidpointRounding.AwayFromZero);
                milestoneRows.Add($"| {p.TrancheNo} | Đợt 1 · Tiền cua, chuyển thẳng cho nhà cung cấp cua (không qua Bên A) | Nhân viên kiểm phẩm cân kiểm và nhận xong cua của cả Lô; tài khoản nhà cung cấp đã được CrabShare xác minh | {seedPct.ToString("0.00", Vi)}% | {seedAmount.ToString("N0", Vi)} | Trong 24 giờ sau khi nhận xong cua |");
                milestoneRows.Add($"| {p.TrancheNo} | Đợt 1 · Thức ăn, điện nước đầu vụ, chuyển cho Bên A | {Cell(p.UnlockCondition)} | {(fullPct - seedPct).ToString("0.00", Vi)}% | {(amount.Value - seedAmount).ToString("N0", Vi)} | {when} |");
                continue;
            }
            milestoneRows.Add($"| {p.TrancheNo} | {Cell(p.MilestoneName ?? MilestoneLabel(p.MilestoneKind))} | {Cell(p.UnlockCondition)} | {pctText} | {(amount is { } a ? a.ToString("N0", Vi) : "—")} | {when} |");
        }

        return new Dictionary<string, string>
        {
            ["contract.no"] = contractNo,
            ["contract.day"] = local.ToString("dd", Vi),
            ["contract.month"] = local.ToString("MM", Vi),
            ["contract.year"] = local.ToString("yyyy", Vi),
            ["operator.legal_name"] = batch.Operator.LegalName,
            ["operator.tax_code"] = batch.Operator.TaxCode,
            ["operator.farm_address"] = batch.Operator.FarmAddress,
            ["operator.representative"] = representative is null ? "" : $"{representative}, chủ hộ nuôi trên CrabShare",
            ["operator.phone"] = operatorPhone ?? "",
            ["operator.payout_account"] = operatorAccountText,
            ["investor.full_name"] = investor is null ? "(điền khi nhà đầu tư giữ chỗ)" : InvestorName(investor),
            ["investor.id_or_tax_code"] = investorId,
            ["investor.address"] = investorAddress,
            ["investor.phone"] = investorPhone,
            ["investor.payout_account"] = investorAccountText,
            ["batch.batch_code"] = batch.BatchCode,
            ["batch.title"] = batch.Title,
            ["batch.seed_quantity"] = batch.SeedQuantity.ToString("N0", Vi),
            ["batch.cycle_days"] = batch.CycleDays.ToString(Vi),
            ["batch.operator_share_pct"] = batch.OperatorSharePct.ToString("0.##", Vi),
            ["batch.frozen_stock_cap_months"] = batch.FrozenStockCapMonths.ToString(Vi),
            ["batch.offtake_deposit_pct"] = batch.OfftakeDepositPct.ToString("0.##", Vi),
            ["contribution.amount"] = contribution is null ? Blank : contribution.Amount.ToString("N0", Vi),
            ["contribution.amount_words"] = contribution is null ? Blank : VndWords.Read((long)contribution.Amount),
            ["standard_cost.version_no"] = cost?.VersionNo.ToString(Vi) ?? "",
            // Mẫu cũ CT-2026-01/02 còn chỗ in mã băm bảng chi phí; mẫu CT-2026-03 không in mã băm nào
            ["standard_cost.hash"] = cost is null ? "" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(AuditChain.Snapshot(cost.Items)))),
            ["standard_cost.total"] = cost is null ? "" : costTotal.ToString("N0", Vi),
            ["standard_cost.locked_on"] = cost?.LockedAt is { } lockedAt ? lockedAt.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy", Vi) : preview ? Blank : "",
            // Mẫu viết "Khối lượng {{offtake.volume_kg}} kg, giá chốt {{offtake.price}}"
            ["offtake.volume_kg"] = offtake is null ? "0" : offtake.CommittedQtyKg.ToString("0.##", Vi),
            ["offtake.price"] = offtake is null ? "không áp dụng (Bên B không đăng ký bao tiêu)" : $"{offtake.FixedUnitPrice.ToString("N0", Vi)} đồng/kg",
            // CT-2026-02, CT-2026-03 (Business Rule v1.5)
            ["batch.crab_type"] = batch.CrabType switch
            {
                "FatteningMudCrab" => "cua thịt", "RoeCrab" => "cua gạch", "YoungFemaleCrab" => "cua cốm (cái non)", "OilRoeCrab" => "cua gạch dầu",
                "SoftShellCrab" => "cua lột", _ => batch.CrabType,
            },
            ["batch.planned_quantity"] = batch.SeedQuantity.ToString("N0", Vi),
            ["batch.has_holding"] = batch.HasHolding ? "có" : "không",
            ["batch.holding_mode"] = batch.HasHolding
                ? "Nuôi hoặc lưu giữ tại trại của Bên A, từng con trong hộp riêng, hệ thống lọc tuần hoàn (RAS)"
                : "Mua về, kiểm phẩm rồi giao, không lưu nuôi tại trại",
            ["batch.funding_deadline"] = batch.FundingDeadline is { } deadline ? deadline.ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm 'ngày' dd/MM/yyyy", Vi)
                : preview ? "Admin đặt khi duyệt Lô" : "",
            ["batch.sourcing_lead_days"] = batch.SourcingLeadDays.ToString(Vi),
            ["batch.expected_receipt_date"] = (batch.ExpectedReceiptDate ?? plans.FirstOrDefault()?.PlannedDate) is { } receipt
                ? receipt.ToString("dd/MM/yyyy", Vi)
                : $"Trong vòng {batch.SourcingLeadDays} ngày sau hạn gọi vốn",
            ["batch.min_viable_capital"] = Vnd(batch.MinViableCapital),
            ["batch.target_capital"] = Vnd(approved ? batch.TargetCapital : perCrab > 0 ? perCrab * planned : null),
            ["batch.min_contribution"] = Vnd(batch.FundingOpenAt is null ? ParamValue(ParamKeys.MinContributionVnd) : batch.MinContribution),
            ["batch.delivery_radius_km"] = Pct(batch.DeliveryRadiusKm),
            ["batch.standard_cost_per_crab"] = Vnd(perCrab > 0 ? perCrab : null),
            ["batch.settlement_basis"] = batch.SettlementBasis == "ActualCost" ? "chi phí thực tế hợp lệ có chứng từ" : "Chi phí chuẩn đã khoá",
            ["batch.platform_fee_rate_pct"] = Pct(batch.PlatformFeeRatePct ?? (preview ? ParamValue(ParamKeys.PlatformFeeRatePct) : null)),
            ["batch.remuneration_tiers"] = string.Join("; ", tiers
                .Select(t => t.SurvivalToPct >= 100
                    ? $"sống từ {t.SurvivalFromPct.ToString("0.##", Vi)}% đến 100%: {t.RatePct.ToString("0.##", Vi)}% Pool"
                    : $"sống từ {t.SurvivalFromPct.ToString("0.##", Vi)}% đến dưới {t.SurvivalToPct.ToString("0.##", Vi)}%: {t.RatePct.ToString("0.##", Vi)}% Pool")),
            ["batch.milestones"] = string.Join("; ", plans.Select(p => $"mốc {p.TrancheNo} {p.MilestoneName ?? p.MilestoneKind} {p.Pct?.ToString("0.##", Vi)}%")),
            ["batch.sale_period"] = batch.SaleDays is { } saleDays ? $"Trong thời gian {saleDays} ngày bán sau thu hoạch" : "Sau thu hoạch",
            ["batch.sale_days"] = batch.SaleDays?.ToString(Vi) ?? "",
            ["batch.committed_buyer"] = batch.OfftakeBuyerPartyId is { } buyer
                ? await db.Parties.Where(p => p.PartyId == buyer).Select(p => p.LegalName).SingleOrDefaultAsync(ct) ?? "Bán sỉ qua nền tảng (không dưới giá sàn)"
                : "Bán sỉ qua nền tảng (không dưới giá sàn)",
            ["batch.floor_price_per_kg"] = Vnd(batch.FloorPricePerKg),
            ["settlement.feedback_days"] = Param(ParamKeys.SettlementFeedbackDays) is { Length: > 0 } days ? days : "7",
            // WF3 (Điều 12): Lô đã duyệt in đúng bộ mốc đã chốt; bản nháp trước khi duyệt in tham số hiện hành.
            ["batch.survival_vote_thresholds"] = batch.SurvivalPolicyVersion is not null
                ? SurvivalMarks(batch.SurvivalVotePct1.ToString(), batch.SurvivalVotePct2.ToString(), batch.SurvivalVotePct3.ToString())
                : batch is { FundingOpenAt: null, BatchMode: "P", HasHolding: true } && batch.IsCreditA1()
                    ? SurvivalMarks(Param(ParamKeys.SurvivalVotePct1), Param(ParamKeys.SurvivalVotePct2), Param(ParamKeys.SurvivalVotePct3))
                    : "không áp dụng",
            ["batch.vote_hours"] = (batch.SurvivalVoteHours ?? SurvivalPolicy.VotingHours).ToString(Vi),
            ["batch.vote_min_turnout_pct"] = batch.SurvivalVoteMinTurnoutPct is { } turnout ? Pct(turnout) : Param(ParamKeys.LiquidationMinTurnoutPct),
            ["batch.vote_extension_hours"] = batch.SurvivalVoteExtensionHours?.ToString(Vi) ?? Param(ParamKeys.LiquidationExtensionHours),
            ["param.hold_minutes"] = Param(ParamKeys.ContributionHoldMinutes),
            // BR-077: tỷ lệ đặt trước tối thiểu người nuôi khai cho Lô; Lô cũ chưa có thì lấy tham số nền tảng.
            ["param.min_preorder_pct"] = batch.MinPreorderRatioPct is { } minPreorder ? Pct(minPreorder) : Param(ParamKeys.MinPreorderRatioPct),
            ["param.deposit_pct"] = Param(ParamKeys.DepositRatePct),
            ["param.return_window_hours"] = Param(ParamKeys.ReturnWindowHours),
            // Phụ lục: dòng bảng Markdown
            ["annex.cost_rows"] = batchItems.Count == 0 ? "| | Chưa có kế hoạch chi phí đã khoá | | | | |"
                : string.Join("\n", batchItems.Select((it, k) =>
                    $"| {k + 1} | {Cell(it.Description)} | {it.Quantity.ToString("#,0.##", Vi)} | {Cell(it.Unit)} | {it.UnitPrice.ToString("N0", Vi)} | {BatchService.Amount(it.Quantity, it.UnitPrice).ToString("N0", Vi)} |"
                    + (it.Category == "Seed" ? SeedToleranceRow(it.Quantity, it.Unit, cost?.SeedWeightTolerancePct) + (batch.PaysSupplierDirectly() ? DirectSeedPayRow : "") : ""))),
            ["annex.milestone_rows"] = milestoneRows.Count == 0 ? "| | Chưa có mốc giải ngân | | | | |" : string.Join("\n", milestoneRows),
            ["annex.tier_rows"] = tiers.Count == 0 ? "| Chưa có bậc thù lao | — |"
                : string.Join("\n", tiers.Select(t => $"| {TierRange(t.SurvivalFromPct, t.SurvivalToPct)} | {t.RatePct.ToString("0.##", Vi)}% |")),
            ["annex.offer_rows"] = offers.Count == 0 ? "| Chưa có chào giá | — | — |"
                : string.Join("\n", offers.Select(o => $"| {Cell(o.Name)} | {o.ConversionWeightG.ToString("N0", Vi)} g | {o.PricePerKg.ToString("N0", Vi)} |")),
        };

        static string SurvivalMarks(string? first, string? second, string? third)
            => $"{first}%, {second}% và {third}% tỷ lệ sống lũy kế";

        // V116: sai số do Bên A tự khai, nằm ngay dưới dòng cua đầu vào để Bên B đọc trước khi ký. Lô cũ chưa khai thì không in.
        static string SeedToleranceRow(decimal kg, string unit, decimal? tolerancePct)
            => tolerancePct is { } pct && CostNormEvaluator.IsKg(unit)
                ? $"\n| | Sai số khối lượng cua do Bên A khai: cân thật khi nhận có thể từ {(kg * (100 - pct) / 100).ToString("#,0.##", Vi)} đến {(kg * (100 + pct) / 100).ToString("#,0.##", Vi)} kg. Vốn góp của Bên B không đổi; cua nặng hơn kế hoạch thì Bên A tự trả phần tiền thêm. | ±{pct.ToString("0.#", Vi)}% | | | |"
                : "";

        static string TierRange(decimal from, decimal to)
            => to >= 100 ? $"Từ {from.ToString("0.##", Vi)}% đến 100%" : $"Từ {from.ToString("0.##", Vi)}% đến dưới {to.ToString("0.##", Vi)}%";

        static string MilestoneLabel(string? kind) => kind switch
        {
            "Receipt" => "Nhận cua xong", "MidCycle" => "Giữa vụ", "Settlement" => "Quyết toán", _ => kind ?? "",
        };
    }

    /// <summary>
    /// Thông tin Bên B in trên hợp đồng: giấy tờ (số che bớt, giống tài khoản nhận tiền), địa chỉ liên hệ và điện thoại lấy từ hồ sơ đối tác.
    /// Địa chỉ là địa điểm mặc định trong sổ địa chỉ của nhà đầu tư; chưa khai thì ghi rõ là chưa khai.
    /// </summary>
    private async Task<(string Id, string Address, string Phone)> InvestorIdentityAsync(Investor investor, CancellationToken ct)
    {
        var party = investor.User.PartyId is { } partyId
            ? await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.PartyId == partyId, ct) : null;
        var site = party is null ? null : await db.PartySites.AsNoTracking()
            .Where(s => s.PartyId == party.PartyId && s.Status == "Active" && s.SiteType == "DeliveryAddress")
            .OrderByDescending(s => s.IsDefault).ThenBy(s => s.PartyRecordId).FirstOrDefaultAsync(ct);
        var verified = investor.VerifiedAt is { } at
            ? $"đã xác minh danh tính (eKYC) ngày {at.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy}" : "chưa xác minh danh tính";
        var idNo = party?.RegistrationNo?.Trim();
        return (
            idNo is { Length: >= 9 } ? $"CCCD/MST ••••{idNo[^4..]}, {verified}" : verified,
            site is null ? "Bên B chưa khai địa chỉ trên CrabShare" : Cell(site.FullAddress),
            party?.Phone ?? investor.User.Phone ?? "");
    }

    /// <summary>Ô bảng Markdown không được chứa dấu | hay xuống dòng.</summary>
    private static string Cell(string? value) => (value ?? "").Replace('|', '/').Replace('\n', ' ').Replace('\r', ' ').Trim();

    /// <summary>Đọc mô tả tài khoản nhận tiền cho hợp đồng; nếu bản ghi cũ không giải mã được số tài khoản thì vẫn giữ ngân hàng và tên chủ tài khoản để không làm gián đoạn lập hợp đồng.</summary>
    private async Task<string> ReadPayoutTextAsync(Func<IQueryable<PayoutAccount>, IQueryable<PayoutAccount>> filter, string fallback, CancellationToken ct)
    {
        var ordered = filter(db.PayoutAccounts.AsNoTracking()).OrderByDescending(a => a.UpdatedAt);
        try
        {
            var account = await ordered.FirstOrDefaultAsync(ct);
            if (account is null) return fallback;
            var digits = new string(account.AccountNo.Where(char.IsLetterOrDigit).ToArray());
            var tail = digits.Length >= 4 ? digits[^4..] : digits;
            return $"{account.BankCode}, số tài khoản ••••{tail}, chủ tài khoản {account.AccountHolderName}";
        }
        catch (CryptographicException)
        {
            var masked = await ordered.Select(a => new { a.BankCode, a.AccountHolderName }).FirstOrDefaultAsync(ct);
            return masked is null ? fallback : $"{masked.BankCode}, chủ tài khoản {masked.AccountHolderName}";
        }
    }

    private DateTimeOffset Now() => AuditChain.Timestamp(clock.GetUtcNow());

    private static NotFoundException ContractNotFound() => new("contract.not_found", "Không tìm thấy hợp đồng.");
}
