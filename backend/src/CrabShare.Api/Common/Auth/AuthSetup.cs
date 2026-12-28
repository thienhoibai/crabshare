using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Common.Auth;

public static class AuthSetup
{
    /// <summary>Tên claim chứa vai trò trong JWT (ngắn gọn để web/mobile đọc được).</summary>
    public const string RoleClaim = "role";

    public static IServiceCollection AddAppAuth(this IServiceCollection services, IConfiguration config)
    {
        var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
        if (string.IsNullOrWhiteSpace(jwt.SigningKey) || jwt.SigningKey.Length < 32)
            throw new InvalidOperationException("Thiếu Jwt:SigningKey (tối thiểu 32 ký tự). Xem backend/README.md.");

        services.Configure<JwtOptions>(config.GetSection("Jwt"));
        services.AddSingleton<TokenService>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                // Khoá tài khoản hoặc đổi mật khẩu có hiệu lực cả với JWT đã cấp, không chờ token hết hạn.
                o.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        if (!long.TryParse(context.Principal?.FindFirstValue("sub"), out var userId)) { context.Fail("Invalid subject."); return; }
                        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                        var account = await db.AppUsers.AsNoTracking().Where(u => u.UserId == userId)
                            .Select(u => new { u.Status, u.PasswordHash })
                            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
                        if (account is null || account.Status != "Active") { context.Fail("Account unavailable."); return; }
                        var pwdClaim = context.Principal?.FindFirstValue(TokenService.PasswordStampClaim);
                        if (pwdClaim is not null && !CryptographicOperations.FixedTimeEquals(
                                Encoding.ASCII.GetBytes(pwdClaim),
                                Encoding.ASCII.GetBytes(TokenService.PasswordStamp(account.PasswordHash))))
                        {
                            context.Fail("Password changed.");
                            return;
                        }
                        // Authorize against current database roles, including revoked grants on unexpired JWTs.
                        var identity = (ClaimsIdentity)context.Principal!.Identity!;
                        foreach (var claim in identity.FindAll(RoleClaim).ToArray()) identity.RemoveClaim(claim);
                        foreach (var role in await db.AppUserRoles.AsNoTracking().Where(r => r.UserId == userId)
                            .Select(r => r.RoleCode).ToListAsync(context.HttpContext.RequestAborted)) identity.AddClaim(new(RoleClaim, role));
                        // Keep the signed operator_id. Existing ownership checks reject a token for a previous farm;
                        // rebinding that claim to a new membership would silently grant the old token access there.
                        // Người không còn thuộc trại nào thì bỏ claim, để token cũ không xem được dữ liệu của trại đã rời.
                        if (identity.FindFirst(CurrentUser.OperatorIdClaim) is { } farmClaim
                            && !await db.OperatorMembers.AsNoTracking().AnyAsync(m => m.UserId == userId, context.HttpContext.RequestAborted))
                            identity.RemoveClaim(farmClaim);
                    },
                };
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    NameClaimType = "name",
                    RoleClaimType = RoleClaim,
                    ClockSkew = TimeSpan.FromMinutes(1),
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.PlatformAdmin))
            .AddPolicy(Policies.Operator, p => p.RequireRole(Roles.OperatorMember))
            .AddPolicy(Policies.Investor, p => p.RequireRole(Roles.Investor))
            .AddPolicy(Policies.Customer, p => p.RequireRole(Roles.Customer, Roles.Investor))
            .AddPolicy(Policies.Qc, p => p.RequireRole(Roles.QcInspector));

        return services;
    }
}
