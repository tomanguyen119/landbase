using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

/// <summary>Request-field checks of the collection services (same messages as the other modules).</summary>
internal static class Input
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
}
