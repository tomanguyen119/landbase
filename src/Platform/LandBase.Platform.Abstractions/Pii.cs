using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LandBase.Platform.Abstractions;

/// <summary>
/// Field-level protection of personal data (05 §5): authenticated encryption with a versioned key ring and a keyed hash for exact lookups
/// (duplicate checks) that never stores the value in clear. Keys come only from the secret store; the purpose is bound into both so a
/// ciphertext or hash of one kind of value can never be used as another.
/// </summary>
public interface IPiiProtector
{
    byte[] Encrypt(string plaintext, string purpose);
    /// <summary>Throws <see cref="System.Security.Cryptography.CryptographicException"/> when the value was not produced for this purpose or the key is unknown.</summary>
    string Decrypt(byte[] protectedValue, string purpose);
    /// <summary>HMAC-SHA256 of tenant + purpose + the already-normalised value (32 bytes). Equal inputs give equal hashes within a tenant only.</summary>
    byte[] Hash(long tenantId, string purpose, string normalizedValue);
}

/// <summary>Normalisation and masking of personal data (05 §5.2). Pure functions; null when the input is not a valid value.</summary>
public static partial class Pii
{
    /// <summary>Vietnamese numbers become E.164 (+84…); other numbers must already start with + and a country code.</summary>
    public static string? NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        var plus = s.StartsWith('+');
        var digits = new string(s.Where(char.IsAsciiDigit).ToArray());
        if (s.Any(c => !(char.IsAsciiDigit(c) || c is ' ' or '.' or '-' or '(' or ')' or '+')) || s.LastIndexOf('+') > 0) return null;
        if (plus)
        {
            if (digits.StartsWith("84")) return VnNational(digits[2..]);
            return digits.Length is >= 8 and <= 15 && digits[0] != '0' ? "+" + digits : null;
        }
        if (digits.StartsWith("84") && digits.Length is 11 or 12) return VnNational(digits[2..]);
        if (digits.StartsWith('0')) return VnNational(digits[1..]);
        return null;

        static string? VnNational(string n) => n.Length is 9 or 10 && n[0] != '0' ? "+84" + n : null;
    }

    public static string? NormalizeEmail(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim().ToLowerInvariant();
        return s.Length <= 254 && EmailRegex().IsMatch(s) ? s : null;
    }

    /// <summary>Identity numbers: upper case, spaces and dashes removed, 5–20 letters/digits.</summary>
    public static string? NormalizeIdNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = new string(raw.Trim().ToUpperInvariant().Where(c => c is not (' ' or '-' or '.')).ToArray());
        return IdRegex().IsMatch(s) ? s : null;
    }

    /// <summary>Name for search: no diacritics (đ → d), lower case, single spaces.</summary>
    public static string NormalizeName(string name)
    {
        var d = name.Trim().Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return SpacesRegex().Replace(sb.ToString().Normalize(NormalizationForm.FormC), " ");
    }

    /// <summary>+84912345678 → 09******78 (the local form for Vietnam); other countries keep the first 3 and last 2 digits.</summary>
    public static string MaskPhone(string e164)
    {
        var local = e164.StartsWith("+84") ? "0" + e164[3..] : e164;
        var keep = e164.StartsWith("+84") ? 2 : 3;
        return local.Length <= keep + 2 ? new string('*', local.Length) : local[..keep] + new string('*', local.Length - keep - 2) + local[^2..];
    }

    /// <summary>nguyen.van.a@gmail.com → n***@g***.com</summary>
    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        var domain = email[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        return $"{email[0]}***@{domain[0]}***{(dot > 0 ? domain[dot..] : "")}";
    }

    /// <summary>079123456734 → 0791******34</summary>
    public static string MaskIdNumber(string id) =>
        id.Length <= 6 ? new string('*', id.Length - 2) + id[^2..] : id[..4] + new string('*', id.Length - 6) + id[^2..];

    public static string MaskDateOfBirth(DateOnly d) => $"**/**/{d.Year:0000}";

    /// <summary>Addresses: only the last part (usually the province) stays readable.</summary>
    public static string MaskAddress(string address)
    {
        var parts = address.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? "***, " + parts[^1] : "***";
    }

    [GeneratedRegex(@"^[a-z0-9._%+\-]+@[a-z0-9\-]+(\.[a-z0-9\-]+)*\.[a-z]{2,}$")] private static partial Regex EmailRegex();
    [GeneratedRegex("^[A-Z0-9]{5,20}$")] private static partial Regex IdRegex();
    [GeneratedRegex(@"\s+")] private static partial Regex SpacesRegex();
}
