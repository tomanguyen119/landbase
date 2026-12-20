namespace LandBase.Platform.Abstractions;

/// <summary>
/// SQL Server 2014 compatibility mode (ADR-106, docs/operations/SQL2014.md). On SQL Server 2016+ (database compatibility level 130+) every helper
/// below returns exactly the text it replaces, so the statements sent to the server do not change. On SQL Server 2014 (major version 12) – or a
/// database below compatibility level 130 – SESSION_CONTEXT, OPENJSON, JSON_VALUE, JSON_QUERY and STRING_SPLIT do not exist; the helpers return the
/// stand-ins that LandBase.Migrator creates in legacy mode (sec.usp_set_session_context / sec.fn_session_context and the dbo.LandBaseJson*
/// functions). The mode is decided once at start-up (SqlCompatDetector in LandBase.Platform.Data) and is the same for the whole process.
/// </summary>
public static class SqlCompat
{
    /// <summary>True when the SQL Server 2014 statements are in use.</summary>
    public static bool Legacy { get; private set; }

    public static void Configure(bool legacy) => Legacy = legacy;

    /// <summary>Error number when a write leaves the rows the session may see: block predicate (33504) / view WITH CHECK OPTION (550).</summary>
    public static int RowSecurityViolationError => Legacy ? 550 : 33504;

    /// <summary>Error number when a read-only session-context key is set again: 15664 natively, 50664 from sec.usp_set_session_context.</summary>
    public static int ReadOnlySessionContextError => Legacy ? 50664 : 15664;

    /// <summary><c>SESSION_CONTEXT(N'key')</c> (sql_variant): on SQL 2014 <c>sec.fn_session_context(N'key')</c>.</summary>
    public static string SessionContext(string key) =>
        (Legacy ? "sec.fn_session_context(N'" : "SESSION_CONTEXT(N'") + Key(key) + "')";

    /// <summary>The procedure that writes a session-context key (same parameters: @key, @value, @read_only).</summary>
    public static string SetSessionContextProcedure => Legacy ? "sec.usp_set_session_context" : "sys.sp_set_session_context";

    /// <summary><c>JSON_VALUE(json, 'path')</c>: on SQL 2014 <c>dbo.LandBaseJsonValue</c> (lax paths of property names and [n] indexes).</summary>
    public static string JsonValue(string json, string path) =>
        $"{(Legacy ? "dbo.LandBaseJsonValue" : "JSON_VALUE")}({json}, '{Path(path)}')";

    /// <summary><c>JSON_QUERY(json, 'path')</c>: on SQL 2014 <c>dbo.LandBaseJsonQuery</c>.</summary>
    public static string JsonQuery(string json, string path) =>
        $"{(Legacy ? "dbo.LandBaseJsonQuery" : "JSON_QUERY")}({json}, '{Path(path)}')";

    /// <summary>
    /// <c>OPENJSON(json)</c> with the default schema (columns [key], [value], [type]) over an array or object; on SQL 2014 the table-valued function
    /// <c>dbo.LandBaseOpenJson</c>. A table source: the caller adds the alias. For large parameter lists sent from C# prefer
    /// SqlCompatXml (LandBase.Platform.Data), which SQL Server 2014 parses natively.
    /// </summary>
    public static string OpenJson(string json) => Legacy ? $"dbo.LandBaseOpenJson({json})" : $"OPENJSON({json})";

    /// <summary><c>OPENJSON(json, 'path')</c>.</summary>
    public static string OpenJson(string json, string path) =>
        Legacy ? $"dbo.LandBaseOpenJson(dbo.LandBaseJsonQuery({json}, '{Path(path)}'))" : $"OPENJSON({json}, '{Path(path)}')";

    private static string Key(string key) =>
        key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? key : throw new ArgumentException("Session context keys are letters, digits and _.", nameof(key));

    private static string Path(string path) =>
        path.StartsWith('$') && !path.Contains('\'') ? path : throw new ArgumentException("A JSON path starts with $ and has no quote.", nameof(path));
}
