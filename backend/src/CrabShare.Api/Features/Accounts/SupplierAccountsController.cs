using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Accounts;

/// <summary>Tài khoản ngân hàng của nhà cung cấp cua: hộ nuôi khai theo Lô, Admin xác minh trước khi duyệt Lô.</summary>
[ApiController]
[Route("api")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SupplierAccountsController(SupplierAccountService accounts) : ControllerBase
{
    [HttpGet("batches/{code}/supplier-account")]
    [Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Tài khoản nhận tiền của nhà cung cấp trong Lô; số tài khoản chỉ hiện bốn số cuối")]
    public async Task<ActionResult<SupplierAccountResponse>> ForBatch(string code, CancellationToken ct) => Ok(await accounts.GetForBatchAsync(code, ct));

    [HttpPut("batches/{code}/supplier-account")]
    [Notifies(Notice.SupplierAccountDeclared, "code")]
    [Authorize(Policy = Policies.Operator)]
    [EndpointSummary("Chủ hộ nuôi khai hoặc đổi tài khoản nhà cung cấp; Admin xác minh rồi mới dùng để trả tiền cua")]
    public async Task<ActionResult<SupplierAccountResponse>> Declare(string code, PayoutAccountRequest req, CancellationToken ct)
        => Ok(await accounts.DeclareForBatchAsync(code, req, ct));

    [HttpGet("admin/parties/{id:long}/payout-account")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Tài khoản nhận tiền của nhà cung cấp, đủ số để Admin đối chiếu")]
    public async Task<ActionResult<SupplierAccountResponse>> ForParty(long id, CancellationToken ct) => Ok(await accounts.GetForPartyAsync(id, ct));

    [HttpPost("admin/parties/{id:long}/payout-account/verify")]
    [Notifies(Notice.SupplierAccountReviewed, "id")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Xác minh tài khoản nhà cung cấp; tên khác nhà cung cấp thì bắt buộc ghi căn cứ")]
    public async Task<ActionResult<SupplierAccountResponse>> Verify(long id, SupplierAccountReviewRequest req, CancellationToken ct)
        => Ok(await accounts.ReviewAsync(id, req, verify: true, ct));

    [HttpPost("admin/parties/{id:long}/payout-account/reject")]
    [Notifies(Notice.SupplierAccountReviewed, "id")]
    [Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Từ chối tài khoản nhà cung cấp kèm lý do")]
    public async Task<ActionResult<SupplierAccountResponse>> Reject(long id, SupplierAccountReviewRequest req, CancellationToken ct)
        => Ok(await accounts.ReviewAsync(id, req, verify: false, ct));
}
