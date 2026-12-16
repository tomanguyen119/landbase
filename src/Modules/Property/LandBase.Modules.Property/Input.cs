using System.Text.RegularExpressions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>Request-field checks shared by the sales catalogue services (same messages as the price-list service).</summary>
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

    public static string Code(string? value, string field)
    {
        var code = (value ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(code)) throw ValidationException.For(field, "Mã chỉ gồm chữ, số, '_', '.', '-' (tối đa 50 ký tự).");
        return code;
    }

    public static string? OptionalCode(string? value, string field) => string.IsNullOrWhiteSpace(value) ? null : Code(value, field);

    public static string OneOf(string? value, string field, IReadOnlyCollection<string> allowed)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        if (!allowed.Contains(v)) throw ValidationException.For(field, $"Một trong: {string.Join(", ", allowed)}.");
        return v;
    }

    public static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    public static void Period(DateOnly from, DateOnly? to)
    {
        if (to is { } t && t < from) throw ValidationException.For("effectiveTo", "Ngày kết thúc không trước ngày bắt đầu.");
    }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.-]{0,49}$")]
    private static partial Regex CodePattern();
}
