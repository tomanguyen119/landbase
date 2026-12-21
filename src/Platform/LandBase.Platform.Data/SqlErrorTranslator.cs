using System.Text.RegularExpressions;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Platform.Data;

/// <summary>
/// Last-resort mapping of database errors that no module translated (ADR-120). The database is the final guard of the business invariants
/// (filtered unique indexes "one active X", conditional UPDATEs and THROW 5xxxx in the stored procedures, deadlock victims under contention).
/// When two users race, the loser meets that guard after the application pre-checks passed; without this mapping the loser got a
/// 500 INTERNAL_ERROR although nothing was wrong with the system. Mapped here:
/// <list type="bullet">
/// <item>THROW 50000–59999 whose message starts with "CODE: …" (all hand-written procedures/triggers follow this) ⇒ 422 with that code;</item>
/// <item>1205 deadlock victim ⇒ 409 CONCURRENCY_CONFLICT (the transaction was rolled back; the user retries);</item>
/// <item>2601 / 2627 unique-index violation ⇒ 409 CONFLICT (another request created the same record first).</item>
/// </list>
/// Everything else (FK / check violations, timeouts, connection errors) stays a 500: it signals a defect or an outage, not a business answer.
/// The database message itself is never returned (it may name tables / indexes), only the business code.
/// </summary>
public static partial class SqlErrorTranslator
{
    public const int DeadlockVictim = 1205;

    /// <summary>The translated application error, or null when <paramref name="exception"/> is not a database error mapped here.</summary>
    public static AppException? Translate(Exception exception)
    {
        if (Find(exception) is not { } sql) return null;
        if (sql.Number is >= 50000 and <= 59999 && BusinessCode().Match(sql.Message) is { Success: true } m)
            return new BusinessRuleException(m.Groups[1].Value,
                $"Thao tác bị cơ sở dữ liệu từ chối theo quy tắc nghiệp vụ ({m.Groups[1].Value}). Dữ liệu có thể vừa được người khác thay đổi – hãy tải lại rồi kiểm tra.");
        if (sql.Number == DeadlockVictim)
            return new ConcurrencyConflictException();
        if (sql.Number is 2601 or 2627)
            return new ConflictException("Bản ghi tương ứng vừa được tạo hoặc thay đổi bởi một thao tác khác. Hãy tải lại rồi kiểm tra.");
        return null;
    }

    private static SqlException? Find(Exception? e)
    {
        for (var depth = 0; e is not null && depth < 8; depth++, e = e.InnerException)
            if (e is SqlException s) return s;
        return null;
    }

    [GeneratedRegex(@"^\s*([A-Z][A-Z0-9_]{2,63})\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex BusinessCode();
}
