using System.Buffers.Binary;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CrabShare.Api.Common.Auth;

/// <summary>Tạo JWT sau khi đăng nhập và mã đặt lại mật khẩu ngắn hạn (không cần bảng phụ).</summary>
public sealed class TokenService(IOptions<JwtOptions> options, TimeProvider clock)
{
    public const string PasswordStampClaim = "pwd";
    private static readonly TimeSpan ResetTokenLifetime = TimeSpan.FromMinutes(30);

    private readonly JwtOptions _jwt = options.Value;
    private readonly byte[] _resetSigningKey = HMACSHA256.HashData(
        Encoding.UTF8.GetBytes(options.Value.SigningKey), "crabshare.password-reset.v1"u8);

    public static string PasswordStamp(string? passwordHash)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash ?? "")))[..16];

    public (string Token, DateTimeOffset ExpiresAt) Create(
        long userId, string email, string fullName, IEnumerable<string> roles, long? operatorId, string? passwordHash = null)
    {
        var expires = clock.GetUtcNow().AddMinutes(_jwt.ExpiryMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            new("name", fullName),
        };
        claims.AddRange(roles.Select(r => new Claim(AuthSetup.RoleClaim, r)));
        if (operatorId is not null) claims.Add(new Claim(CurrentUser.OperatorIdClaim, operatorId.Value.ToString()));
        if (passwordHash is not null) claims.Add(new Claim(PasswordStampClaim, PasswordStamp(passwordHash)));

        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.SigningKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(_jwt.Issuer, _jwt.Audience, claims, expires: expires.UtcDateTime, signingCredentials: creds);
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    public string CreatePasswordResetToken(long userId, string email, string passwordHash)
    {
        Span<byte> buffer = stackalloc byte[64];
        var payload = buffer[..32];
        BinaryPrimitives.WriteInt64BigEndian(payload[..8], userId);
        BinaryPrimitives.WriteInt64BigEndian(payload[8..16], clock.GetUtcNow().Add(ResetTokenLifetime).ToUnixTimeSeconds());
        RandomNumberGenerator.Fill(payload[16..32]);
        ComputeResetMac(payload, email, passwordHash, buffer[32..64]);
        return WebEncoders.Base64UrlEncode(buffer);
    }

    public bool TryReadPasswordResetUserId(string? token, out long userId)
    {
        userId = 0;
        if (!TryDecodeResetToken(token, out var bytes)) return false;
        var expires = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(8, 8));
        if (expires <= clock.GetUtcNow().ToUnixTimeSeconds()) return false;
        userId = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(0, 8));
        return userId > 0;
    }

    public bool VerifyPasswordResetToken(string? token, long expectedUserId, string email, string passwordHash)
    {
        if (!TryDecodeResetToken(token, out var bytes)) return false;
        var userId = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(0, 8));
        var expires = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(8, 8));
        Span<byte> expectedMac = stackalloc byte[32];
        ComputeResetMac(bytes.AsSpan(0, 32), email, passwordHash, expectedMac);
        var macMatches = CryptographicOperations.FixedTimeEquals(bytes.AsSpan(32, 32), expectedMac);
        return macMatches && userId == expectedUserId && expires > clock.GetUtcNow().ToUnixTimeSeconds();
    }

    private void ComputeResetMac(ReadOnlySpan<byte> payload, string email, string passwordHash, Span<byte> destination)
    {
        var state = SHA256.HashData(Encoding.UTF8.GetBytes($"{email.Trim().ToLowerInvariant()}\n{passwordHash}"));
        Span<byte> input = stackalloc byte[64];
        payload.CopyTo(input[..32]);
        state.CopyTo(input[32..64]);
        HMACSHA256.HashData(_resetSigningKey, input, destination);
    }

    private static bool TryDecodeResetToken(string? token, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128) return false;
        try
        {
            bytes = WebEncoders.Base64UrlDecode(token.Trim());
            return bytes.Length == 64;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
