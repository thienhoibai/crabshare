using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Funding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Batches;

[ApiController, Authorize, Route("api/batches")]
public sealed class BatchesController(BatchService batches, BatchExploreService explore, FundingCloseService fundingClose, ICurrentUser me) : ControllerBase
{
    [HttpPost("/api/operators/me/grading-test-batch"), Authorize(Policy = Policies.Operator)]
    public Task<BatchResponse> GradingTest(CancellationToken ct) => batches.CreateGradingTestAsync(ct);

    [HttpPost, Authorize(Policy = Policies.Operator)]
    [EndpointSummary("WF-02 — Người nuôi tạo lô P nháp (BR-018)")]
    public async Task<ActionResult<BatchResponse>> Create(BatchRequest req, CancellationToken ct)
    {
        var batch = await batches.CreateAsync(req, ct);
        return CreatedAtAction(nameof(MineByCode), new { code = batch.BatchCode }, batch);
    }

    [HttpGet("names")]
    [EndpointSummary("Tên các Lô người gọi được biết, để màn hình gọi Lô bằng tên thay cho mã")]
    public Task<IReadOnlyList<LotNameResponse>> Names([FromServices] BatchAccess access, CancellationToken ct) => access.NamesAsync(ct);

    /// <summary>Người nuôi và Admin xem bản soạn thảo; người khác xem trang gọi vốn hoặc đặt trước.</summary>
    [EndpointSummary("Xem thông tin lô theo mã")]
    [HttpGet("{code}"), AllowAnonymous]
    public async Task<IActionResult> Get(string code, CancellationToken ct)
        => me.IsAuthenticated && (me.IsInRole(Roles.OperatorMember) || me.IsInRole(Roles.PlatformAdmin))
            ? Ok(await batches.GetAsync(code, ct))
            : Ok(await explore.GetAsync(code, ct));

    [HttpGet("/api/public/farms"), AllowAnonymous]
    public Task<IReadOnlyList<PublicFarmProfile>> Farms([FromServices] PublicFarmProfileService farms, CancellationToken ct)
        => farms.ListAsync(ct);

    [HttpGet, AllowAnonymous]
    [EndpointSummary("WF-03/04 — Lô đang gọi vốn hoặc nhận đặt trước (BR-056, BR-084)")]
    public async Task<ActionResult<PagedResult<ExploreBatchResponse>>> List([FromQuery] ExploreBatchQuery query, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await explore.ListAsync(query, paging, ct));

    [EndpointSummary("Cập nhật thông tin lô")]
    [HttpPut("{code}")]
    public async Task<ActionResult<BatchResponse>> Update(string code, BatchRequest req, CancellationToken ct) => Ok(await batches.UpdateAsync(code, req, ct));

    [HttpPut("{code}/cost-plan")]
    [EndpointSummary("Kế hoạch chi phí và mốc giải ngân (BR-030…036, BR-145)")]
    public async Task<ActionResult<BatchResponse>> SaveCost(string code, CostPlanRequest req, CancellationToken ct) => Ok(await batches.SaveCostPlanAsync(code, req, ct));

    [EndpointSummary("Gửi lô để thẩm định")]
    [HttpPost("{code}/submit")]
    [Notifies(Notice.BatchSubmitted, "code")]
    public async Task<ActionResult<BatchResponse>> Submit(string code, [FromBody] SubmitBatchRequest? req, CancellationToken ct)
        => Ok(await batches.SubmitAsync(code, req, ct));

    [HttpPost("{code}/supplier-agreement-proof"), Authorize(Policy = Policies.Operator), RequestSizeLimit(6_000_000)]
    [EndpointSummary("WF-04 V2 — Tải chứng từ thoả thuận giá/cỡ/giao bù với nhà cung cấp")]
    public async Task<ActionResult<BatchResponse>> UploadSupplierAgreement(string code, [FromForm] UploadSupplierAgreementRequest req, CancellationToken ct)
        => Ok(await batches.UploadSupplierAgreementAsync(code, req, ct));

    [HttpGet("{code}/supplier-agreement-proof/{docId:long:min(1)}/file")]
    [EndpointSummary("Tải tệp chứng từ thoả thuận nhà cung cấp (chỉ hộ nuôi và Admin)")]
    public async Task<IActionResult> DownloadSupplierAgreement(string code, long docId, CancellationToken ct)
    {
        var content = await batches.OpenSupplierAgreementFileAsync(code, docId, ct);
        return File(content.Content, content.ContentType);
    }

    [HttpPost("{code}/reconfirm-supplier-terms"), Authorize(Policy = Policies.Operator), RequestSizeLimit(6_000_000)]
    [EndpointSummary("WF-04 V2 — Gia hạn hiệu lực báo giá với cùng nhà cung cấp sau mở lô")]
    public async Task<ActionResult<BatchResponse>> ReconfirmSupplierTerms(string code, [FromForm] ReconfirmSupplierTermsRequest req, CancellationToken ct)
        => Ok(await batches.ReconfirmSupplierTermsAsync(code, req, ct));

    [HttpPost("{code}/open-early")]
    [EndpointSummary("WF-03 — Mở Lô sớm khi vốn đã xác nhận đạt đủ 100% vốn mục tiêu")]
    public async Task<ActionResult<BatchCloseOutcome>> OpenEarly(string code, CancellationToken ct)
        => Ok(await fundingClose.CloseEarlyWhenFullAsync(code, ct));

    [HttpPost("{code}/cancel")]
    [EndpointSummary("Huỷ Lô trước khi mở, khi chưa có khoản góp được xác nhận (BR-054)")]
    public async Task<ActionResult<BatchResponse>> Cancel(string code, CancelBatchRequest req, CancellationToken ct) => Ok(await batches.CancelAsync(code, req, ct));

    [HttpPost("{code}/actual-costs")]
    [EndpointSummary("Ghi chi phí thực tế kèm chứng từ (BR-037)")]
    public async Task<IActionResult> RecordActualCost(string code, CostActualRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, new { costActualId = await batches.RecordActualCostAsync(code, req, ct) });

    [HttpGet("cost-norms"), AllowAnonymous]
    [EndpointSummary("Định mức chi phí sản xuất (thức ăn, điện nước RAS) và ngưỡng cảnh báo hiện hành (BR-217)")]
    public Task<CostNormConfigResponse> CostNorms(CancellationToken ct) => batches.GetCostNormsAsync(ct);

    [HttpGet("capital-policies"), AllowAnonymous]
    [EndpointSummary("Chính sách giải ngân và định mức theo từng loại cua (BR-218, V091)")]
    public async Task<IActionResult> CapitalPolicies([FromServices] CapitalPolicyService policies, [FromQuery] string? crabType, CancellationToken ct)
        => string.IsNullOrWhiteSpace(crabType)
            ? Ok(await policies.GetEffectiveAllAsync(ct))
            : Ok(await policies.GetEffectiveAsync(crabType, null, ct));

    [HttpGet("/api/specs"), AllowAnonymous]
    [EndpointSummary("Bảng quy cách hàng (SKU) dùng cho chào giá và đặt trước (BR-043)")]
    public async Task<ActionResult<IReadOnlyList<SpecResponse>>> Specs([FromQuery] string? crabType, CancellationToken ct)
        => Ok(await batches.SpecsAsync(crabType, ct));

    [EndpointSummary("Liệt kê các lô của hộ nuôi")]
    [HttpGet("/api/operators/me/batches")]
    public async Task<ActionResult<PagedResult<BatchResponse>>> Mine([FromQuery] BatchListQuery query, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await batches.ListMineAsync(query, paging, ct));

    [EndpointSummary("Xem chi tiết một lô của hộ nuôi")]
    [HttpGet("/api/operators/me/batches/{code}")]
    public async Task<ActionResult<BatchResponse>> MineByCode(string code, CancellationToken ct)
        => Ok(await batches.GetAsync(code, ct));
}

[ApiController, Route("api/admin/batches"), Authorize(Policy = Policies.Admin)]
public sealed class AdminBatchesController(BatchReviewService reviews, BatchService batches) : ControllerBase
{
    [EndpointSummary("Liệt kê các lô dành cho quản trị viên")]
    [HttpGet]
    public async Task<ActionResult<PagedResult<AdminBatchResponse>>> List([FromQuery] BatchListQuery query, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await reviews.ListAsync(query, paging, ct));

    [HttpPost]
    [EndpointSummary("Admin tạo lô T hoặc lô A (BR-018…020)")]
    public async Task<ActionResult<BatchResponse>> Create(AdminBatchRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await batches.CreateForAdminAsync(req, ct));

    [EndpointSummary("Xem hồ sơ lô để quản trị")]
    [HttpGet("{code}")]
    public async Task<ActionResult<AdminBatchResponse>> Get(string code, CancellationToken ct) => Ok(await reviews.GetAsync(code, ct));

    [EndpointSummary("Phê duyệt lô")]
    [HttpPost("{code}/approve")]
    public async Task<ActionResult<AdminBatchResponse>> Approve(string code, ApproveBatchRequest req, CancellationToken ct) => Ok(await reviews.ApproveAsync(code, req, ct));

    [EndpointSummary("Từ chối lô")]
    [HttpPost("{code}/reject")]
    public async Task<ActionResult<AdminBatchResponse>> Reject(string code, RejectBatchRequest req, CancellationToken ct) => Ok(await reviews.RejectAsync(code, req, ct));

    [EndpointSummary("Yêu cầu chỉnh sửa hồ sơ lô")]
    [HttpPost("{code}/request-revision")]
    public async Task<ActionResult<AdminBatchResponse>> RequestRevision(string code, RejectBatchRequest req, CancellationToken ct) => Ok(await reviews.RequestRevisionAsync(code, req, ct));

    [EndpointSummary("WF-04 V2 — Admin xác minh gia hạn hiệu lực báo giá với nhà cung cấp")]
    [HttpPost("{code}/verify-supplier-terms")]
    public async Task<ActionResult<AdminBatchResponse>> VerifySupplierTerms(string code, [FromBody] VerifySupplierTermsRequest? req, CancellationToken ct)
        => Ok(await reviews.VerifySupplierTermsAsync(code, req, ct));
}

[ApiController, Route("api/admin/capital-policies"), Authorize(Policy = Policies.Admin)]
public sealed class AdminCapitalPoliciesController(CapitalPolicyService policies) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Xem chính sách giải ngân hiện hành và lịch sử theo loại cua (V091)")]
    public async Task<IActionResult> List([FromQuery] string? crabType, CancellationToken ct)
        => Ok(new
        {
            effective = await policies.GetEffectiveAllAsync(ct),
            history = await policies.ListHistoryAsync(crabType, ct),
        });

    [HttpPost]
    [EndpointSummary("Ban hành phiên bản chính sách giải ngân mới theo loại cua (append-only, BR-218)")]
    public async Task<ActionResult<CapitalPolicyResponse>> Publish(PublishCapitalPolicyRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await policies.PublishAsync(req, ct));
}
