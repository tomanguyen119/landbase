using System.Security.Cryptography;
using System.Text;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Data;

/// <summary>
/// Keys for <see cref="PiiProtector"/>, from the secret store only (environment Pii__Keys__{id}, Pii__ActiveKeyId, Pii__HashKey).
/// Old keys stay in the ring until every value has been re-encrypted; the hash key cannot rotate without re-hashing (05 §5.3).
/// </summary>
public sealed class PiiOptions
{
    public const string Section = "Pii";
    public Dictionary<string, string> Keys { get; set; } = [];
    public string ActiveKeyId { get; set; } = "";
    public string HashKey { get; set; } = "";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ActiveKeyId) || !Keys.ContainsKey(ActiveKeyId))
            throw new InvalidOperationException("Pii:ActiveKeyId must name a key of Pii:Keys (secret store).");
        foreach (var (id, _) in Keys)
            if (id.Length is < 1 or > 16 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                throw new InvalidOperationException("Pii:Keys ids are 1–16 letters, digits, '-' or '_'.");
        _ = KeyBytes();
        _ = Decode(HashKey, "Pii:HashKey");
    }

    internal Dictionary<string, byte[]> KeyBytes()
    {
        var keys = Keys.ToDictionary(k => k.Key, k => Decode(k.Value, $"Pii:Keys:{k.Key}"));
        if (keys.Values.Any(k => k.Length != 32)) throw new InvalidOperationException("Pii:Keys values must be exactly 32 bytes (AES-256), base64.");
        return keys;
    }

    internal static byte[] Decode(string value, string name)
    {
        byte[] b;
        try { b = Convert.FromBase64String(value); }
        catch (FormatException) { throw new InvalidOperationException($"{name} must be base64 and come from a secret store."); }
        if (b.Length < 32) throw new InvalidOperationException($"{name} must be at least 32 bytes (base64) and come from a secret store.");
        return b;
    }
}

/// <summary>
/// AES-256-GCM, layout: version(1) | keyIdLength(1) | keyId | nonce(12) | tag(16) | ciphertext. The purpose is the associated data, so a
/// phone ciphertext copied into an identity column does not decrypt. Hash: HMAC-SHA256 over "tenant|purpose|value".
/// </summary>
public sealed class PiiProtector : IPiiProtector
{
    private const byte Version = 1;
    private readonly Dictionary<string, byte[]> _keys;
    private readonly string _activeId;
    private readonly byte[] _hashKey;

    public PiiProtector(PiiOptions options)
    {
        options.Validate();
        _keys = options.KeyBytes();
        _activeId = options.ActiveKeyId;
        _hashKey = PiiOptions.Decode(options.HashKey, "Pii:HashKey");
    }

    public byte[] Encrypt(string plaintext, string purpose)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var data = Encoding.UTF8.GetBytes(plaintext);
        var id = Encoding.ASCII.GetBytes(_activeId);
        var header = 2 + id.Length;
        var output = new byte[header + 12 + 16 + data.Length];
        output[0] = Version;
        output[1] = (byte)id.Length;
        id.CopyTo(output, 2);
        var nonce = output.AsSpan(header, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_keys[_activeId], 16);
        aes.Encrypt(nonce, data, output.AsSpan(header + 28), output.AsSpan(header + 12, 16), Encoding.UTF8.GetBytes(purpose));
        return output;
    }

    public string Decrypt(byte[] protectedValue, string purpose)
    {
        if (protectedValue.Length < 2 + 1 + 28 || protectedValue[0] != Version) throw new CryptographicException("Unknown protected value format.");
        int idLength = protectedValue[1], header = 2 + idLength;
        if (protectedValue.Length < header + 28) throw new CryptographicException("Truncated protected value.");
        var id = Encoding.ASCII.GetString(protectedValue, 2, idLength);
        if (!_keys.TryGetValue(id, out var key)) throw new CryptographicException($"PII key '{id}' is not in the key ring.");
        var cipher = protectedValue.AsSpan(header + 28);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(protectedValue.AsSpan(header, 12), cipher, protectedValue.AsSpan(header + 12, 16), plain, Encoding.UTF8.GetBytes(purpose));
        return Encoding.UTF8.GetString(plain);
    }

    public byte[] Hash(long tenantId, string purpose, string normalizedValue) =>
        HMACSHA256.HashData(_hashKey, Encoding.UTF8.GetBytes($"{tenantId.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{purpose}|{normalizedValue}"));
}
