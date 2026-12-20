using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-106. With LANDBASE_TEST_SQLCOMPAT=legacy the whole suite runs the SQL Server 2014 statements and view-based row-level security on the
/// test server, with every test database at compatibility level 120. A newer server still knows JSON_VALUE, SESSION_CONTEXT, STRING_SPLIT… at
/// level 120 – a 2016+ function left in a statement would pass here and fail on a real 2014 server (which compiles the whole statement, also a
/// branch switched off by a parameter). This guard makes such a statement fail here too: every command SqlClient sends (tests, API host, jobs)
/// is checked before it leaves. String literals (dynamic SQL run only on newer servers) and comments are not checked.
/// </summary>
internal static partial class Sql2014Guard
{
    public const string EnvVar = "LANDBASE_TEST_SQLCOMPAT";

    public static bool Legacy { get; } = string.Equals(Environment.GetEnvironmentVariable(EnvVar), "legacy", StringComparison.OrdinalIgnoreCase);

    [ModuleInitializer]
    internal static void Install()
    {
        SqlCompat.Configure(Legacy);
        if (Legacy) DiagnosticListener.AllListeners.Subscribe(new Listeners());
    }

    /// <summary>The 2016+ construct in <paramref name="sql"/>, or null.</summary>
    internal static string? Find(string sql)
    {
        var m = Unsupported().Match(CommentsAndStrings().Replace(sql, " "));
        return m.Success ? m.Value : null;
    }

    [GeneratedRegex(@"--[^\n]*|/\*.*?\*/|N?'(?:[^']|'')*'", RegexOptions.Singleline)] private static partial Regex CommentsAndStrings();

    [GeneratedRegex(@"\b(OPENJSON|JSON_VALUE|JSON_QUERY|JSON_MODIFY|ISJSON|STRING_SPLIT|STRING_AGG|STRING_ESCAPE|FOR\s+JSON|TRIM\s*\(|TRANSLATE\s*\(|CONCAT_WS|DATEDIFF_BIG|SESSION_CONTEXT|sp_set_session_context|SECURITY\s+POLICY|security_policies|security_predicates|GREATEST\s*\(|LEAST\s*\(|DROP\s+\w+\s+IF\s+EXISTS|AT\s+TIME\s+ZONE|CREATE\s+OR\s+ALTER|COMPRESS\s*\(|GENERATE_SERIES|DATETRUNC|IS\s+(?:NOT\s+)?DISTINCT\s+FROM)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Unsupported();

    private sealed class Listeners : IObserver<DiagnosticListener>
    {
        public void OnNext(DiagnosticListener l) { if (l.Name == "SqlClientDiagnosticListener") l.Subscribe(new Commands()); }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
    }

    private sealed class Commands : IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(KeyValuePair<string, object?> e)
        {
            if (!e.Key.EndsWith("WriteCommandBefore", StringComparison.Ordinal) || e.Value is null) return;
            var cmd = e.Value.GetType().GetProperty("Command")?.GetValue(e.Value) as System.Data.Common.DbCommand;
            if (cmd?.CommandText is { } sql && Find(sql) is { } bad)
                throw new NotSupportedException($"SQL Server 2014 does not have {bad}: {sql[..Math.Min(sql.Length, 400)]}");
        }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
    }
}
