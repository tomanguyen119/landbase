using System.Text.RegularExpressions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Contract;

/// <summary>Request-field checks of the contract services (same messages as the other modules).</summary>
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

    public static T Required<T>(T? value, string field) where T : struct =>
        value ?? throw ValidationException.For(field, "Bắt buộc.");

    public static string Code(string? value, string field)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(v)) throw ValidationException.For(field, "Mã 2–50 ký tự: chữ in hoa, số, '_', '-', '.'.");
        return v;
    }

    public static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.-]{1,49}$")]
    private static partial Regex CodePattern();
}

internal static class ContractStatus
{
    public static readonly string[] TemplateKinds =
        ["SALE_APARTMENT", "SALE_HOUSE", "LAND_USE_TRANSFER", "DEPOSIT_AGREEMENT", "APPENDIX", "LIQUIDATION"];
    /// <summary>Kinds a sale contract of slice 1 is drafted from (deposit agreements, appendices and liquidations are later slices).</summary>
    public static readonly string[] SaleKinds = ["SALE_APARTMENT", "SALE_HOUSE", "LAND_USE_TRANSFER"];
    public static readonly string[] TemplateStatuses = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "REJECTED", "RETIRED", "CANCELLED"];
    public static readonly string[] Statuses =
        ["DRAFT", "CHECKING", "LEGAL_REVIEW", "PENDING_APPROVAL", "APPROVED", "SENT_FOR_SIGNING", "SIGNED", "LIQUIDATED", "TERMINATED", "CANCELLED"];
    /// <summary>Before signing: may still be cancelled (the deal goes back to DEPOSITED).</summary>
    public static readonly string[] Cancellable = ["DRAFT", "LEGAL_REVIEW", "PENDING_APPROVAL", "APPROVED"];
}
