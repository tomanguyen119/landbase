using System.Security.Cryptography;
using System.Text.Json;

namespace LandBase.Platform.Documents;

/// <summary>What a download link allows: one version of one document, for the user who asked, until <see cref="ExpiresAt"/>.</summary>
public sealed record DownloadGrant(long TenantId, long UserId, long LegalEntityId, long DocumentId, int VersionNo, DateTime ExpiresAt);

/// <summary>
/// Signed, short-lived download links (SEC-11). The token is base64url(JSON) "." base64url(HMAC-SHA256) with a key from the secret store;
/// it carries ids only (no file name, no storage key). Comparison is constant-time; expired or altered tokens are refused.
/// </summary>
public sealed class DownloadTokens(DocumentOptions options)
{
    private readonly byte[] _key = options.SigningKeyBytes();

    private sealed record Payload(long T, long U, long L, long D, int V, long E);

    public string Issue(DownloadGrant g)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Payload(g.TenantId, g.UserId, g.LegalEntityId, g.DocumentId, g.VersionNo,
            new DateTimeOffset(DateTime.SpecifyKind(g.ExpiresAt, DateTimeKind.Utc)).ToUnixTimeSeconds()));
        return Encode(json) + "." + Encode(HMACSHA256.HashData(_key, json));
    }

    /// <summary>Returns the grant, or null for a malformed, altered or expired token.</summary>
    public DownloadGrant? Validate(string token, DateTime utcNow)
    {
        var dot = token.IndexOf('.');
        if (dot <= 0 || token.Length > 1024) return null;
        var body = Decode(token[..dot]);
        var sig = Decode(token[(dot + 1)..]);
        if (body is null || sig is null || !CryptographicOperations.FixedTimeEquals(sig, HMACSHA256.HashData(_key, body))) return null;
        Payload? p;
        try { p = JsonSerializer.Deserialize<Payload>(body); } catch (JsonException) { return null; }
        if (p is null) return null;
        var expires = DateTimeOffset.FromUnixTimeSeconds(p.E).UtcDateTime;
        return expires <= utcNow ? null : new DownloadGrant(p.T, p.U, p.L, p.D, p.V, expires);
    }

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[]? Decode(string s)
    {
        var b64 = s.Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        try { return Convert.FromBase64String(b64); } catch (FormatException) { return null; }
    }
}
