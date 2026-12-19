using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Accounting.Finance;

/// <summary>Request-field checks shared by the cash, payment and refund services (ADR-097).</summary>
internal static partial class FinanceInput
{
    public static long LegalEntity(ICurrentUser me, long? requested) => requested is { } le
        ? me.LegalEntityIds.Contains(le) ? le : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
        : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");

    public static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");

    /// <summary>Spaces removed; 4–50 letters / digits (same normalisation as supplier bank changes, ADR-096).</summary>
    public static string BankAccountNo(string? value, string field)
    {
        var v = Normalize(value);
        if (!AccountPattern().IsMatch(v)) throw ValidationException.For(field, "Số tài khoản 4–50 ký tự chữ / số.");
        return v;
    }

    public static string Normalize(string? value) => (value ?? "").Replace(" ", "").Trim().ToUpperInvariant();

    /// <summary>Whole đồng, greater than zero.</summary>
    public static decimal Amount(decimal? value, string field)
    {
        var v = Input.Required(value, field);
        if (v <= 0 || v != decimal.Truncate(v)) throw ValidationException.For(field, "Số tiền theo đồng, lớn hơn 0, không lẻ.");
        return v;
    }

    [GeneratedRegex("^[0-9A-Z]{4,50}$")]
    private static partial Regex AccountPattern();
}
