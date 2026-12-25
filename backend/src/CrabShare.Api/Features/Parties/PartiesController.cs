using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Parties;

/// <summary>Đối tác của người đang đăng nhập: hồ sơ, địa điểm, bên liên quan (BR-001, 003, 008, 015).</summary>
[ApiController]
[Authorize]
[Route("api/me")]
public sealed class MyPartyController(PartyService parties, PartyDocumentService documents) : ControllerBase
{
    private const long DocumentLimit = 12 * 1024 * 1024;

    [HttpGet("party")]
    [EndpointSummary("Hồ sơ đối tác của tôi, các vai trò và địa điểm")]
    public async Task<ActionResult<PartyResponse>> Get(CancellationToken ct) => Ok(await parties.GetMineAsync(ct));

    [HttpGet("party/documents")]
    [EndpointSummary("Giấy tờ pháp lý tôi đã gửi để Admin xác minh (đối tác tổ chức)")]
    public async Task<ActionResult<IReadOnlyList<PartyDocumentResponse>>> Documents(CancellationToken ct) => Ok(await documents.ListMineAsync(ct));

    [HttpPost("party/documents"), Consumes("multipart/form-data"), RequestSizeLimit(DocumentLimit)]
    [EndpointSummary("Gửi tệp giấy tờ pháp lý; đối tác chưa xác minh chuyển sang chờ Admin xem (BR-009)")]
    public async Task<ActionResult<PartyDocumentResponse>> UploadDocument([FromForm] UploadPartyDocumentRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await documents.UploadMineAsync(req, ct));

    [EndpointSummary("Tải tài liệu trong hồ sơ đối tác")]
    [HttpGet("party/documents/{documentId:long}/file")]
    public async Task<IActionResult> DocumentFile(long documentId, CancellationToken ct)
    {
        var (content, type) = await documents.MyFileAsync(documentId, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return type == "application/pdf" ? File(content, type, $"giay-to-{documentId}.pdf") : File(content, type);
    }

    [EndpointSummary("Gỡ tài liệu khỏi hồ sơ")]
    [HttpDelete("party/documents/{documentId:long}")]
    public async Task<IActionResult> RemoveDocument(long documentId, CancellationToken ct)
    {
        await documents.RemoveMineAsync(documentId, ct);
        return NoContent();
    }

    [HttpPut("party")]
    [EndpointSummary("Sửa hồ sơ đối tác; đổi tên pháp lý thì phải xác minh lại")]
    public async Task<ActionResult<PartyResponse>> Update(UpdatePartyRequest req, CancellationToken ct) => Ok(await parties.UpdateMineAsync(req, ct));

    [HttpGet("sites")]
    [EndpointSummary("Địa điểm của tôi: trại, trạm kiểm phẩm, kho, địa chỉ giao")]
    public async Task<ActionResult<IReadOnlyList<PartySiteResponse>>> Sites([FromQuery] string? siteType, CancellationToken ct)
        => Ok(await parties.ListMySitesAsync(siteType, ct));

    [EndpointSummary("Thêm địa điểm hoạt động")]
    [HttpPost("sites")]
    public async Task<ActionResult<PartySiteResponse>> AddSite(SiteRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await parties.AddMySiteAsync(req, ct));

    [EndpointSummary("Cập nhật địa điểm hoạt động")]
    [HttpPut("sites/{siteId:long}")]
    public async Task<ActionResult<PartySiteResponse>> UpdateSite(long siteId, SiteRequest req, CancellationToken ct)
        => Ok(await parties.UpdateMySiteAsync(siteId, req, ct));

    [EndpointSummary("Xóa địa điểm hoạt động")]
    [HttpDelete("sites/{siteId:long}")]
    public async Task<IActionResult> RemoveSite(long siteId, CancellationToken ct)
    {
        await parties.RemoveMySiteAsync(siteId, ct);
        return NoContent();
    }

    [Authorize(Policy = Policies.Operator)]
    [HttpGet("related-parties")]
    [EndpointSummary("Bên liên quan của người nuôi (BR-008)")]
    public async Task<ActionResult<IReadOnlyList<RelatedPartyResponse>>> Related(CancellationToken ct) => Ok(await parties.ListRelatedAsync(ct));

    [Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Khai báo bên liên quan")]
    [HttpPost("related-parties")]
    public async Task<ActionResult<RelatedPartyResponse>> AddRelated(RelatedPartyRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await parties.AddRelatedAsync(req, ct));

    [Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Gỡ bên liên quan")]
    [HttpDelete("related-parties/{id:long}")]
    public async Task<IActionResult> RemoveRelated(long id, CancellationToken ct)
    {
        await parties.RemoveRelatedAsync(id, ct);
        return NoContent();
    }
}

/// <summary>Nhà cung cấp và bên cam kết thu mua (BR-016): người nuôi ghi nhận và tra cứu đối tác đã xác minh.</summary>
[ApiController]
[Route("api/parties")]
public sealed class PartiesController(PartyService parties) : ControllerBase
{
    [Authorize(Policy = Policies.Operator)]
    [HttpPost("external")]
    [EndpointSummary("Người nuôi đề nghị thêm nhà cung cấp hoặc bên cam kết thu mua, chờ Admin xác minh (BR-016)")]
    public async Task<ActionResult<PartyResponse>> RecordExternal(ExternalPartyRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await parties.RecordExternalAsync(req, ct));

    [Authorize(Policy = Policies.Operator)]
    [HttpGet("directory")]
    [EndpointSummary("Tra cứu nhà cung cấp hoặc bên cam kết thu mua đã xác minh")]
    public async Task<ActionResult<IReadOnlyList<PartySummaryResponse>>> Directory([FromQuery] string roleType, [FromQuery, StringLength(100)] string? search, CancellationToken ct)
        => Ok(await parties.DirectoryAsync(roleType, search, ct));
}

[ApiController]
[Authorize(Policy = Policies.Admin)]
[Route("api/admin/parties")]
public sealed class AdminPartiesController(PartyService parties, PartyDocumentService documents) : ControllerBase
{
    [EndpointSummary("Liệt kê hồ sơ đối tác")]
    [HttpGet]
    public async Task<ActionResult<PagedResult<PartySummaryResponse>>> List([FromQuery] PartyListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await parties.ListAsync(filter, paging, ct));

    [EndpointSummary("Xem chi tiết hồ sơ đối tác")]
    [HttpGet("{partyId:long}")]
    public async Task<ActionResult<PartyResponse>> Get(long partyId, CancellationToken ct) => Ok(await parties.GetAsync(partyId, ct));

    [HttpGet("{partyId:long}/dossier")]
    [EndpointSummary("Căn cứ để xác minh: tài khoản đứng tên, kết quả eKYC và giấy tờ pháp lý đã gửi (BR-009)")]
    public async Task<ActionResult<PartyDossierResponse>> Dossier(long partyId, CancellationToken ct) => Ok(await documents.DossierAsync(partyId, ct));

    [EndpointSummary("Tải tài liệu đối tác để thẩm định")]
    [HttpGet("{partyId:long}/documents/{documentId:long}/file")]
    public async Task<IActionResult> DocumentFile(long partyId, long documentId, CancellationToken ct)
    {
        var (content, type) = await documents.AdminFileAsync(partyId, documentId, ct);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return type == "application/pdf" ? File(content, type, $"giay-to-{documentId}.pdf") : File(content, type);
    }

    [HttpPost]
    [EndpointSummary("Admin ghi nhận nhà cung cấp hoặc bên cam kết thu mua (đã xác minh)")]
    public async Task<ActionResult<PartyResponse>> RecordExternal(ExternalPartyRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await parties.RecordExternalAsync(req, ct));

    [EndpointSummary("Xác minh hồ sơ đối tác")]
    [HttpPost("{partyId:long}/verify")]
    public async Task<ActionResult<PartyResponse>> Verify(long partyId, CancellationToken ct)
        => Ok(await parties.DecideAsync(partyId, true, new PartyDecisionRequest(), ct));

    [EndpointSummary("Từ chối hồ sơ đối tác")]
    [HttpPost("{partyId:long}/reject")]
    public async Task<ActionResult<PartyResponse>> Reject(long partyId, PartyDecisionRequest req, CancellationToken ct)
        => Ok(await parties.DecideAsync(partyId, false, req, ct));

    [HttpPost("{partyId:long}/roles")]
    [EndpointSummary("Thêm vai trò hoặc đổi trạng thái vai trò của đối tác (tạm dừng, thu hồi)")]
    public async Task<ActionResult<PartyResponse>> ChangeRole(long partyId, RoleChangeRequest req, CancellationToken ct)
        => Ok(await parties.ChangeRoleAsync(partyId, req, ct));
}

[ApiController]
[Authorize(Policy = Policies.Admin)]
[Route("api/admin/qc-inspectors")]
public sealed class AdminQcController(PartyService parties) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Pool Nhân viên kiểm phẩm kèm thống kê uy tín (BR-017)")]
    public async Task<ActionResult<IReadOnlyList<QcInspectorResponse>>> List(CancellationToken ct) => Ok(await parties.ListQcAsync(ct));

    [EndpointSummary("Cấp quyền kiểm phẩm cho người dùng")]
    [HttpPost]
    public async Task<IActionResult> Grant(GrantQcRequest req, CancellationToken ct)
    {
        await parties.GrantQcAsync(req.UserId, ct);
        return NoContent();
    }

    [EndpointSummary("Thu hồi quyền kiểm phẩm của người dùng")]
    [HttpDelete("{userId:long}")]
    public async Task<IActionResult> Revoke(long userId, CancellationToken ct)
    {
        await parties.RevokeQcAsync(userId, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api")]
public sealed class ParametersController(ParameterAdminService parameters) : ControllerBase
{
    [HttpGet("parameters")]
    [EndpointSummary("Tham số nền tảng web và mobile cần hiển thị")]
    public async Task<ActionResult<IReadOnlyDictionary<string, decimal>>> Public(CancellationToken ct) => Ok(await parameters.PublicAsync(ct));

    [Authorize(Policy = Policies.Admin)]
    [HttpGet("admin/parameters")]
    [EndpointSummary("Tham số nền tảng đang hiệu lực (BR-217); history=true để xem cả giá trị cũ")]
    public async Task<ActionResult<IReadOnlyList<ParameterValueResponse>>> List([FromQuery] bool history, CancellationToken ct)
        => Ok(await parameters.ListAsync(history, ct));

    [Authorize(Policy = Policies.Admin)]
    [HttpPost("admin/parameters")]
    [EndpointSummary("Đặt giá trị mới cho một tham số, có ngày hiệu lực (BR-218)")]
    public async Task<ActionResult<ParameterValueResponse>> Set(ParameterChangeRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await parameters.SetAsync(req, ct));
}

[ApiController]
[Route("api")]
public sealed class QcRegionsController(QcRegionService regions) : ControllerBase
{
    [Authorize(Policy = Policies.Qc)]
    [HttpGet("qc/regions")]
    [EndpointSummary("Danh sách tỉnh/thành phụ trách kiểm thực địa của QC hiện tại")]
    public async Task<ActionResult<QcRegionsSelfResponse>> MyRegions(CancellationToken ct)
        => Ok(await regions.GetMineAsync(ct));

    [Authorize(Policy = Policies.Qc)]
    [HttpPut("qc/regions")]
    [EndpointSummary("QC khai báo tỉnh/thành phụ trách kiểm thực địa để Admin duyệt")]
    public async Task<ActionResult<QcRegionsSelfResponse>> SetMyRegions(SetQcRegionsRequest req, CancellationToken ct)
        => Ok(await regions.PutMineAsync(req, ct));

    [Authorize(Policy = Policies.Admin)]
    [HttpGet("admin/qc/regions")]
    [EndpointSummary("Danh sách QC cùng tỉnh/thành phụ trách kiểm thực địa")]
    public async Task<ActionResult<AdminQcRegionsListResponse>> AdminList(CancellationToken ct)
        => Ok(await regions.AdminListAsync(ct));

    [Authorize(Policy = Policies.Admin)]
    [HttpPost("admin/qc/{qcUserId:long}/regions/review")]
    [EndpointSummary("Admin duyệt hoặc từ chối tỉnh/thành phụ trách của QC")]
    public async Task<ActionResult<AdminQcInspectorRegionsResponse>> AdminReview(
        long qcUserId, ReviewQcRegionsRequest req, CancellationToken ct)
        => Ok(await regions.AdminReviewAsync(qcUserId, req, ct));

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("admin/qc/{qcUserId:long}/regions")]
    [EndpointSummary("Admin thiết lập trực tiếp tỉnh/thành phụ trách đã duyệt cho QC")]
    public async Task<ActionResult<AdminQcInspectorRegionsResponse>> AdminSet(
        long qcUserId, SetQcRegionsRequest req, CancellationToken ct)
        => Ok(await regions.AdminSetAsync(qcUserId, req, ct));
}
