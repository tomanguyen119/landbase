using System.Text.RegularExpressions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>Request-field checks of the sales services (same messages as the other modules).</summary>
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

    public static string OneOf(string? value, string field, IReadOnlyCollection<string> allowed)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        if (!allowed.Contains(v)) throw ValidationException.For(field, $"Một trong: {string.Join(", ", allowed)}.");
        return v;
    }

    public static string? OptionalOneOf(string? value, string field, IReadOnlyCollection<string> allowed) =>
        string.IsNullOrWhiteSpace(value) ? null : OneOf(value, field, allowed);

    public static string Reason(string? value, string field = "reason") =>
        Text(value, field, 1000) is { Length: >= 5 } r ? r : throw ValidationException.For(field, "Nêu lý do (tối thiểu 5 ký tự).");

    public static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    public static IReadOnlyDictionary<string, decimal>? ManualValues(IReadOnlyDictionary<string, decimal>? values)
    {
        if (values is null || values.Count == 0) return null;
        if (values.Count > 20) throw ValidationException.For("manualValues", "Tối đa 20 chính sách nhập tay.");
        var result = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var (k, v) in values)
        {
            var code = (k ?? "").Trim().ToUpperInvariant();
            if (!CodePattern().IsMatch(code)) throw ValidationException.For("manualValues", "Mã chính sách không hợp lệ.");
            if (v < 0) throw ValidationException.For($"manualValues.{code}", "Không được âm.");
            result[code] = v;
        }
        return result;
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.-]{0,49}$")]
    private static partial Regex CodePattern();
}

/// <summary>409 with details (e.g. the recalculated amounts of a stale quotation).</summary>
internal sealed class SalesConflictException(string code, string message, IReadOnlyDictionary<string, string[]>? details = null)
    : AppException(code, message, 409, details);

internal static class SalesStatus
{
    /// <summary>Transaction statuses in which a hold/booking is still open (before the sale contract).</summary>
    public static readonly string[] PreContract = ["HOLD", "BOOKED", "DEPOSITED"];
    public static readonly string[] Channels = ["DIRECT", "AGENCY"];
    public static readonly string[] AcceptChannels = ["IN_PERSON", "PORTAL", "EMAIL", "ZALO"];
    public static readonly string[] PartyRoles = ["BUYER", "CO_BUYER", "REPRESENTATIVE", "AUTHORIZED_PERSON", "GUARANTOR"];
}
