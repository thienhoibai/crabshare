using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Contracts;

/// <summary>UC14 hợp đồng góp vốn: sinh từ mẫu, xem, tải PDF, ký số theo thứ tự chủ hộ nuôi → nhà đầu tư (TH-08).</summary>
[ApiController]
[Route("api")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ContractsController(ContractService contracts) : ControllerBase
{
    [HttpPost("contributions/{id:long}/contract")]
    [Authorize(Policy = Policies.Investor)]
    [EndpointSummary("UC14 — Lập hợp đồng từ mẫu đang hiệu lực cho khoản góp của tôi (201); đã có thì trả lại đúng hợp đồng đó (200)")]
    public async Task<ActionResult<ContractResponse>> Create(long id, CancellationToken ct)
    {
        var (contract, created) = await contracts.CreateForContributionAsync(id, ct);
        return created ? Created($"/api/contracts/{contract.ContractId}", contract) : Ok(contract);
    }

    [HttpGet("contracts/{id:long}")]
    [EndpointSummary("Thông tin hợp đồng + chữ ký; nhà đầu tư của khoản góp, hộ nuôi của lô hoặc admin")]
    public async Task<ActionResult<ContractResponse>> Get(long id, CancellationToken ct) => Ok(await contracts.GetAsync(id, ct));

    [HttpGet("contracts/{id:long}/file")]
    [EndpointSummary("Tải file PDF hiện hành của hợp đồng (bản cuối khi đã đủ chữ ký); mã băm được kiểm tra lại trước khi trả")]
    public async Task<FileContentResult> Download(long id, CancellationToken ct)
    {
        var (pdf, fileName) = await contracts.GetFileAsync(id, ct);
        return File(pdf, "application/pdf", fileName);
    }

    [HttpGet("batches/{code}/contract-preview")]
    [EndpointSummary("Bản nháp hợp đồng góp vốn của Lô P (chưa có nhà đầu tư): người nuôi xem trước khi gửi duyệt, Admin xem khi duyệt, nhà đầu tư xem khi Lô đang gọi vốn; không lưu gì")]
    public async Task<FileContentResult> Preview(string code, CancellationToken ct)
    {
        var (pdf, fileName) = await contracts.PreviewForBatchAsync(code, ct);
        return File(pdf, "application/pdf", fileName);
    }

    [HttpGet("batches/{code}/contract-preview/content")]
    [EndpointSummary("Nội dung bản xem trước hợp đồng góp vốn của Lô P (mẫu và giá trị đã điền) để hiển thị giao diện xem trước trên web; không lưu gì")]
    public async Task<ActionResult<ContractPreviewContentResponse>> PreviewContent(string code, CancellationToken ct)
        => Ok(await contracts.PreviewContentForBatchAsync(code, ct));

    [HttpPost("contracts/{id:long}/sign")]
    [EndpointSummary("UC14 — Ký phần của tôi: chủ hộ nuôi hoặc nhà đầu tư; đủ hai chữ ký → FullySigned. Lô ký trước trả sau: chủ hộ nuôi ký khi tiền đã về")]
    public async Task<ActionResult<ContractResponse>> Sign(long id, CancellationToken ct) => Ok(await contracts.SignAsync(id, ct));

    [HttpPost("contracts/{id:long}/offline-upload")]
    [Authorize(Policy = Policies.Admin)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ContractService.MaxOfflineFileBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = ContractService.MaxOfflineFileBytes)]
    [EndpointSummary("UC15 — Tải bản hợp đồng đã ký ngoài hệ thống (PDF ≤ 10 MB, confirmedBothSigned = true) → FullySigned, OfflineUpload")]
    public async Task<ActionResult<ContractResponse>> OfflineUpload(long id, IFormFile file, [FromForm] bool confirmedBothSigned, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        return Ok(await contracts.UploadOfflineAsync(id, stream, file.Length, file.ContentType, confirmedBothSigned, ct));
    }

    [HttpPost("contracts/{id:long}/scan")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ContractService.MaxOfflineFileBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = ContractService.MaxOfflineFileBytes)]
    [EndpointSummary("Ký tay: nhà đầu tư hoặc chủ hộ nuôi tải bản quét PDF (≤ 10 MB); chờ Admin đối chiếu đủ chữ ký hai Bên rồi mới đủ chữ ký")]
    public async Task<ActionResult<ContractResponse>> SubmitScan(long id, IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        return Ok(await contracts.SubmitScanAsync(id, stream, file.Length, file.ContentType, ct));
    }

    [HttpDelete("contracts/{id:long}/scan")]
    [EndpointSummary("Bỏ bản ký tay đang chờ đối chiếu, quay lại ký số: bên đã tải tự rút, hoặc Admin trả lại")]
    public async Task<ActionResult<ContractResponse>> WithdrawScan(long id, CancellationToken ct) => Ok(await contracts.WithdrawScanAsync(id, ct));

    [HttpPost("contracts/{id:long}/scan/approve")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin duyệt bản ký tay sau khi đối chiếu đủ chữ ký hai Bên (confirmedBothSigned = true) → FullySigned")]
    public async Task<ActionResult<ContractResponse>> ApproveScan(long id, ApproveScanRequest req, CancellationToken ct)
        => Ok(await contracts.ApproveScanAsync(id, req.ConfirmedBothSigned, ct));

    [HttpGet("me/contracts")]
    [Authorize(Policy = Policies.Investor)]
    [EndpointSummary("Hợp đồng của các khoản góp của tôi (tab Hợp đồng trong cổng nhà đầu tư)")]
    public async Task<ActionResult<IReadOnlyList<ContractSummary>>> Mine(CancellationToken ct) => Ok(await contracts.ListMineAsync(ct));

    [HttpGet("me/contracts/paged")]
    [Authorize(Policy = Policies.Investor)]
    [EndpointSummary("Hợp đồng của tôi theo trang, chờ tôi ký trước, tìm bằng q; dùng cho web (ứng dụng mobile đọc danh sách không phân trang)")]
    public async Task<ActionResult<ContractPage>> MinePaged([FromQuery] ContractListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await contracts.PageMineAsync(filter, paging, ct));

    [HttpGet("admin/batches/{code}/contracts")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Kho hợp đồng của một lô (admin xem / tải) theo trang; q tìm theo số hợp đồng, tên nhà đầu tư")]
    public async Task<ActionResult<PagedResult<ContractSummary>>> BatchContracts(string code, [FromQuery] SearchQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await contracts.ListForBatchAsync(code, filter, paging, ct));

    [HttpGet("operator/contracts")]
    [Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Hợp đồng các lô của hộ nuôi tôi: chờ ký trước")]
    public async Task<ActionResult<IReadOnlyList<ContractSummary>>> OperatorContracts(CancellationToken ct)
        => Ok(await contracts.ListForOperatorAsync(ct));

    [HttpGet("operator/contracts/paged")]
    [Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Hợp đồng các lô của hộ nuôi tôi theo trang, chờ tôi ký trước, tìm bằng q; dùng cho web")]
    public async Task<ActionResult<ContractPage>> OperatorContractsPaged([FromQuery] ContractListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await contracts.PageForOperatorAsync(filter, paging, ct));
}
