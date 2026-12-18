using System.Security.Cryptography;
using System.Text;

namespace LandBase.Platform.Identity;

/// <summary>
/// Time-based one-time passwords (RFC 6238: HMAC-SHA1, 6 digits, 30-second steps) as used by authenticator apps, plus RFC 4648 base32 for the
/// shared secret. A code is accepted one step either side of now (clock drift) and a step already used is refused (replay).
/// </summary>
public static class Totp
{
    public const int StepSeconds = 30;
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);

    public static long StepAt(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds() / StepSeconds;

    public static string Code(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(secret, counter);
        var offset = hash[^1] & 0x0F;
        var value = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The step the code belongs to (now ±1), or null. Steps at or before <paramref name="lastUsedStep"/> never match.</summary>
    public static long? Verify(byte[] secret, string? code, DateTime utcNow, long? lastUsedStep)
    {
        code = code?.Replace(" ", "", StringComparison.Ordinal);
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit)) return null;
        var now = StepAt(utcNow);
        for (var s = now - 1; s <= now + 1; s++)
        {
            if (lastUsedStep is { } last && s <= last) continue;
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.ASCII.GetBytes(code))) return s;
        }
        return null;
    }

    public static string Base32(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static string Uri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}?secret={Base32(secret)}" +
        $"&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits=6&period={StepSeconds}";

    /// <summary>One-time recovery codes (ADR-054): 10 characters from an unambiguous alphabet, shown as XXXXX-XXXXX.</summary>
    public static string NewRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var b = RandomNumberGenerator.GetBytes(10);
        var c = new char[10];
        for (var i = 0; i < 10; i++) c[i] = alphabet[b[i] % alphabet.Length];   // 256 % 32 == 0: no bias
        return $"{new string(c, 0, 5)}-{new string(c, 5, 5)}";
    }

    /// <summary>Normalised recovery code (upper case, no separators) or null when the input cannot be one.</summary>
    public static string? NormaliseRecoveryCode(string? input)
    {
        if (input is null) return null;
        var s = new string(input.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return s.Length == 10 && !s.All(char.IsAsciiDigit) ? s : null;
    }

    /// <summary>Stored form of a recovery code: SHA-256 bound to the user, base64.</summary>
    public static string HashRecoveryCode(long userId, string normalised) =>
        Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"landbase-mfa-recovery:{userId}:{normalised}")));
}
