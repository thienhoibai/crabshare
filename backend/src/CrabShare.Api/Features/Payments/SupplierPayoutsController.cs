using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Payments;

/// <summary>Trả tiền cua thẳng cho nhà cung cấp sau khi QC nhận xong cua (V117).</summary>
[ApiController]
[Route("api")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierPayoutsController(SupplierPayoutService payouts) : ControllerBase
{
    [HttpGet("admin/supplier-payouts")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Các khoản tiền cua phải trả thẳng nhà cung cấp, gần hết hạn trước; status=Paid để xem khoản đã trả")]
    public async Task<ActionResult<SupplierPayoutPage>> List([FromQuery] SupplierPayoutQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await payouts.ListAsync(filter, paging, ct));

    [HttpPost("admin/supplier-payouts/{poNo}/pay")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Duyệt và chuyển tiền cua cho nhà cung cấp; lệnh bị ngân hàng từ chối thì gọi lại để gửi tiếp")]
    public async Task<ActionResult<SupplierPayoutResponse>> Pay(string poNo, CancellationToken ct) => Ok(await payouts.PayAsync(poNo, ct));

    [HttpGet("batches/{code}/supplier-payout")]
    [Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Hộ nuôi xem tiền cua của Lô đã trả nhà cung cấp chưa")]
    public async Task<ActionResult<SupplierPayoutResponse>> ForBatch(string code, CancellationToken ct) => Ok(await payouts.GetForOperatorAsync(code, ct));
}
