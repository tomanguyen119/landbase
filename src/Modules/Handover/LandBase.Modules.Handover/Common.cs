using System.Text.RegularExpressions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

/// <summary>Request-field checks of the handover services (same messages as the other modules).</summary>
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

internal static class HandoverStatus
{
    public static readonly string[] PlanStatuses = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "IN_PROGRESS", "COMPLETED", "CANCELLED"];
    public static readonly string[] ItemStatuses =
    [
        "PENDING_ELIGIBILITY", "NOT_ELIGIBLE", "ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED", "NOTIFIED", "INSPECTING", "MINUTES_DRAFTING",
        "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER", "REFUSED", "POSTPONED", "APPOINTMENT_CANCELLED", "WITHDRAWN",
    ];
    public static readonly string[] NoticeChannels = ["PAPER", "EMAIL", "SMS", "ZALO", "PORTAL"];
    public static readonly string[] ManualResults = ["PASS", "FAIL", "NOT_CHECKED", "NOT_APPLICABLE"];
}
