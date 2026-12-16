using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LandBase.Platform.Identity;

public static class LandBaseClaims
{
    public const string UserId = "sub";
    public const string TenantId = "tid";
    public const string SessionId = "sid";
    public const string SecurityStamp = "sst";
}

/// <summary>
/// Short-lived access token (HS256). It only identifies the session: user type, permissions and legal entities are always read from the
/// database for each request (05 §1 L1/L4 – "không suy quyền từ token"), so revocation takes effect immediately.
/// </summary>
public sealed class TokenService(AuthOptions options)
{
    private readonly SymmetricSecurityKey _key = new(options.SigningKeyBytes());
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = true };

    public (string Token, DateTime ExpiresAt) CreateAccessToken(long tenantId, long userId, long sessionId, Guid securityStamp, DateTime utcNow)
    {
        var expires = utcNow.AddMinutes(options.AccessTokenMinutes);
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = utcNow,
            NotBefore = utcNow,
            Expires = expires,
            Claims = new Dictionary<string, object>
            {
                [LandBaseClaims.UserId] = userId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [LandBaseClaims.TenantId] = tenantId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [LandBaseClaims.SessionId] = sessionId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [LandBaseClaims.SecurityStamp] = securityStamp.ToString("N"),
            },
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }

    public TokenValidationParameters ValidationParameters() => new()
    {
        ValidIssuer = options.Issuer,
        ValidAudience = options.Audience,
        IssuerSigningKey = _key,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        RequireExpirationTime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = LandBaseClaims.UserId,
    };

    public Task<TokenValidationResult> ValidateAsync(string token) => _handler.ValidateTokenAsync(token, ValidationParameters());

    /// <summary>Opaque refresh token (256 random bits, base64url). Only its SHA-256 is stored.</summary>
    public static string NewRefreshToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static byte[] HashRefreshToken(string token) => SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token));
}
