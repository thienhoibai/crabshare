using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Features.Payments.VnPay;

/// <summary>
/// Thu tiền qua Cổng thanh toán VNPAY. Người trả bấm nút trên web, được chuyển sang VNPAY để trả bằng thẻ, tài khoản ngân hàng hoặc
/// VNPAY-QR, rồi VNPAY báo kết quả về hai đường: IPN (máy chủ gọi máy chủ) và trang trả về của khách. Cả hai đều kiểm chữ ký HMAC-SHA512.
/// </summary>
[ApiController]
[Route("api")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class VnPayController(VnPayService vnPay, IOptions<VnPayOptions> options) : ControllerBase
{
    [HttpGet("payments/methods")]
    [AllowAnonymous]
    [EndpointSummary("Các cách trả tiền máy chủ đang bật (VNPay có khi đã cấu hình TmnCode và HashSecret)")]
    public ActionResult<PaymentMethodsResponse> Methods() => Ok(new PaymentMethodsResponse(options.Value.Enabled));

    [HttpPost("payments/vnpay/url")]
    [Authorize]
    [EndpointSummary("Tạo URL thanh toán VNPay cho một yêu cầu thanh toán đang chờ của tôi (theo mã đối chiếu)")]
    public async Task<ActionResult<VnPayUrlResponse>> CreateUrl(VnPayUrlRequest req, CancellationToken ct)
        => Ok(await vnPay.CreateUrlAsync(req.ReferenceCode, HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString(),
            Request.Headers.Origin.ToString(), ct));

    [HttpGet("payments/vnpay/return")]
    [AllowAnonymous]
    [EndpointSummary("Trang web gọi sau khi khách được VNPay chuyển về: kiểm chữ ký các tham số vnp_* và báo kết quả để hiển thị")]
    public async Task<ActionResult<VnPayReturnResponse>> Return(CancellationToken ct) => Ok(await vnPay.HandleReturnAsync(Query(), ct));

    [HttpGet("webhooks/vnpay-ipn")]
    [AllowAnonymous]
    [EndpointSummary("IPN của VNPay (máy chủ gọi máy chủ): ghi nhận kết quả thanh toán; trả RspCode và Message theo chuẩn VNPay")]
    public async Task<ActionResult<VnPayIpnResponse>> Ipn(CancellationToken ct) => Ok(await vnPay.HandleIpnAsync(Query(), ct));

    private List<KeyValuePair<string, string>> Query()
        => Request.Query.Select(p => new KeyValuePair<string, string>(p.Key, p.Value.ToString())).ToList();
}
