using System.ComponentModel.DataAnnotations;
using CrabShare.Api.Common.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CrabShare.Api.Features.Auth;

/// <summary>
/// Controller chỉ nhận request, gọi service, trả kết quả. Không viết nghiệp vụ ở đây.
/// [ApiController] tự trả 400 khi DTO sai DataAnnotations, nên không cần kiểm tra ModelState.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(AuthService auth, ICurrentUser me) : ControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("UC01 — Đăng ký tài khoản khách hàng hoặc nhà đầu tư")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest req, CancellationToken ct)
        => Ok(await auth.RegisterAsync(req, ct));

    [HttpPost("login")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("Đăng nhập, nhận JWT")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest req, CancellationToken ct)
        => Ok(await auth.LoginAsync(req, ct));

    [HttpPost("google")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("UC01 — Đăng nhập Google; trả mã chờ chọn vai trò nếu chưa có tài khoản và chưa chọn vai trò")]
    public async Task<ActionResult<GoogleAuthResponse>> GoogleLogin(GoogleLoginRequest req, CancellationToken ct)
        => Ok(await auth.LoginWithGoogleAsync(req, ct));

    [HttpPost("google/complete")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("UC01 — Hoàn tất tạo tài khoản mới từ phiên Google sau khi chọn vai trò")]
    public async Task<ActionResult<AuthResponse>> CompleteGoogleSignup(CompleteGoogleSignupRequest req, CancellationToken ct)
        => Ok(await auth.CompleteGoogleSignupAsync(req, ct));

    [HttpPost("forgot-password")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("Gửi liên kết đặt lại mật khẩu qua email")]
    public async Task<ActionResult<ForgotPasswordResponse>> ForgotPassword(ForgotPasswordRequest req, CancellationToken ct)
        => Ok(await auth.ForgotPasswordAsync(req, Request.Headers.Origin.ToString(), ct));

    [HttpGet("reset-password/verify")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("Kiểm tra liên kết đặt lại mật khẩu trước khi nhập mật khẩu mới")]
    public async Task<ActionResult<VerifyResetTokenResponse>> VerifyResetToken([FromQuery, Required, MaxLength(512)] string token, CancellationToken ct)
        => Ok(await auth.VerifyResetTokenAsync(token, ct));

    [HttpPost("reset-password")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("Đặt lại mật khẩu mới bằng mã khôi phục một lần")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest req, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(req, Request.Headers.Origin.ToString(), ct);
        return NoContent();
    }

    [Authorize]
    [HttpPost("refresh")]
    [EndpointSummary("Cấp lại JWT mới theo quyền hiện tại trong CSDL")]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken ct)
        => Ok(await auth.RefreshAsync(me.UserId, ct));

    [Authorize]
    [HttpGet("me")]
    [EndpointSummary("Thông tin người đang đăng nhập")]
    public async Task<ActionResult<MeResponse>> Me(CancellationToken ct)
        => Ok(await auth.GetMeAsync(me.UserId, ct));

    [Authorize]
    [HttpGet("profile")]
    [EndpointSummary("Hồ sơ tài khoản, quyền hạn và thống kê nghiệp vụ của người đang đăng nhập")]
    public async Task<ActionResult<AccountProfileResponse>> GetProfile(CancellationToken ct)
        => Ok(await auth.GetProfileAsync(me.UserId, ct));

    [Authorize]
    [HttpPut("profile")]
    [EndpointSummary("Cập nhật họ tên và số điện thoại tài khoản, cấp lại JWT mới")]
    public async Task<ActionResult<AuthResponse>> UpdateProfile(UpdateAccountProfileRequest req, CancellationToken ct)
        => Ok(await auth.UpdateProfileAsync(me.UserId, req, ct));

    [Authorize]
    [HttpPost("change-password")]
    [EnableRateLimiting("auth-attempts")]
    [EndpointSummary("Đổi hoặc thiết lập mật khẩu đăng nhập, thu hồi các phiên cũ và cấp JWT mới")]
    public async Task<ActionResult<AuthResponse>> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
        => Ok(await auth.ChangePasswordAsync(me.UserId, req, ct));
}
