using System.Text.Json;
using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary>Request-field checks of the CRM services (same messages as the other modules).</summary>
internal static partial class Input
{
    public static string Text(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || text.Length > max) throw ValidationException.For(field, $"Bắt buộc, tối đa {max} ký tự.");
        return text;
    }

    public static string? Optional(string? value, string field, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return text;
    }

    public static string? OptionalCode(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var code = value.Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(code)) throw ValidationException.For(field, "Mã chỉ gồm chữ, số, '_', '.', '-' (tối đa 50 ký tự).");
        return code;
    }

    public static string OneOf(string? value, string field, IReadOnlyCollection<string> allowed)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        if (!allowed.Contains(v)) throw ValidationException.For(field, $"Một trong: {string.Join(", ", allowed)}.");
        return v;
    }

    public static string? OptionalOneOf(string? value, string field, IReadOnlyCollection<string> allowed) =>
        string.IsNullOrWhiteSpace(value) ? null : OneOf(value, field, allowed);

    public static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    public static string? Json(JsonElement? value, string field, int max = 4000)
    {
        if (value is not { } v || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (v.ValueKind != JsonValueKind.Object) throw ValidationException.For(field, "Phải là đối tượng JSON.");
        var raw = v.GetRawText();
        if (raw.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return raw;
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.-]{0,49}$")]
    private static partial Regex CodePattern();
}

/// <summary>Purposes bound into ciphertexts and hashes (one per kind of value; phone and Zalo share the phone hash so they match).</summary>
internal static class PiiPurpose
{
    public const string Phone = "crm.phone";
    public const string Email = "crm.email";
    public const string Zalo = "crm.zalo";
    public const string Address = "crm.address";
    public const string IdNumber = "crm.id";
    public const string DateOfBirth = "crm.dob";

    public static string ForChannel(string channel) => channel switch
    {
        "PHONE" => Phone, "EMAIL" => Email, "ZALO" => Zalo, "ADDRESS" => Address,
        _ => throw new ArgumentOutOfRangeException(nameof(channel)),
    };

    /// <summary>Hash purpose: a Zalo number is a phone number, so both hash as a phone.</summary>
    public static string HashFor(string channel) => channel == "ZALO" ? Phone : ForChannel(channel);
}

/// <summary>A protected value ready to store: ciphertext, lookup hash, masked form.</summary>
internal sealed record ProtectedValue(byte[] Enc, byte[] Hash, string Masked, string Normalized);

internal static class PiiValues
{
    public static readonly string[] Channels = ["PHONE", "EMAIL", "ZALO", "ADDRESS"];

    /// <summary>Normalises, validates, encrypts and hashes a contact value; throws VALIDATION_ERROR on an invalid value.</summary>
    public static ProtectedValue Contact(IPiiProtector pii, long tenantId, string channel, string? raw, string field)
    {
        string? normalized = channel switch
        {
            "PHONE" or "ZALO" => Pii.NormalizePhone(raw),
            "EMAIL" => Pii.NormalizeEmail(raw),
            _ => string.IsNullOrWhiteSpace(raw) || raw.Trim().Length > 500 ? null : raw.Trim(),
        };
        if (normalized is null)
            throw ValidationException.For(field, channel switch
            {
                "PHONE" or "ZALO" => "Số điện thoại không hợp lệ (VN: 0xxxxxxxxx; nước ngoài: +mã nước…).",
                "EMAIL" => "Email không hợp lệ.",
                _ => "Bắt buộc, tối đa 500 ký tự.",
            });
        var masked = channel switch
        {
            "PHONE" or "ZALO" => Pii.MaskPhone(normalized),
            "EMAIL" => Pii.MaskEmail(normalized),
            _ => Pii.MaskAddress(normalized),
        };
        var hashInput = channel == "ADDRESS" ? Pii.NormalizeName(normalized) : normalized;
        return new ProtectedValue(pii.Encrypt(normalized, PiiPurpose.ForChannel(channel)), pii.Hash(tenantId, PiiPurpose.HashFor(channel), hashInput),
            masked, normalized);
    }

    public static ProtectedValue IdNumber(IPiiProtector pii, long tenantId, string? raw, string field)
    {
        var n = Pii.NormalizeIdNumber(raw) ?? throw ValidationException.For(field, "Số giấy tờ gồm 5–20 chữ/số.");
        return new ProtectedValue(pii.Encrypt(n, PiiPurpose.IdNumber), pii.Hash(tenantId, PiiPurpose.IdNumber, n), Pii.MaskIdNumber(n), n);
    }

    public static byte[] DateOfBirth(IPiiProtector pii, DateOnly d) => pii.Encrypt(d.ToString("yyyy-MM-dd"), PiiPurpose.DateOfBirth);

    public static DateOnly DecryptDateOfBirth(IPiiProtector pii, byte[] enc) => DateOnly.ParseExact(pii.Decrypt(enc, PiiPurpose.DateOfBirth), "yyyy-MM-dd");
}

/// <summary>
/// 409 CRM_DUPLICATE_SUSPECTED (06 §2): <c>details.candidates</c> holds only ids the caller can see; a match the caller cannot see is never
/// named (BQ-37).
/// </summary>
public sealed class DuplicateSuspectedException(string message, IEnumerable<long> visibleCandidates)
    : AppException("CRM_DUPLICATE_SUSPECTED", message, 409,
        new Dictionary<string, string[]> { ["candidates"] = visibleCandidates.Distinct().Order().Select(i => i.ToString()).ToArray() });

/// <summary>429 CRM_PII_REVEAL_LIMIT (06 §1.9).</summary>
public sealed class PiiRevealLimitException(int limit)
    : AppException("CRM_PII_REVEAL_LIMIT", $"Đã vượt hạn mức xem dữ liệu cá nhân ({limit} lần/giờ).", 429);
