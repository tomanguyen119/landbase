using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace LandBase.Platform.Data;

/// <summary>
/// Runs the released migrations on SQL Server 2014 (ADR-106, see <see cref="LandBase.Platform.Abstractions.SqlCompat"/>). The scripts never change – the
/// checksum in dbo.SchemaVersion stays the one of the original file – only the batches sent to a legacy database are rewritten:
/// <list type="bullet">
/// <item><c>CREATE OR ALTER VIEW|FUNCTION|TRIGGER|PROCEDURE</c> (SQL 2016 SP1) → a stub when the object is missing, then <c>ALTER</c>;</item>
/// <item><c>ISJSON(x)</c> → <c>dbo.LandBaseIsJson(x)</c>; <c>SESSION_CONTEXT(k)</c> → <c>sec.fn_session_context(k)</c>;
/// <c>sys.sp_set_session_context</c> → <c>sec.usp_set_session_context</c> (database/compat/sql2014-prelude.sql);</item>
/// <item>the row-level security predicate functions of V004 → the same predicates over sec.SessionContext (the native text is checked word for word,
/// so a change of the generated predicate stops the migration until the legacy one is updated here);</item>
/// <item><c>CREATE / ALTER / DROP SECURITY POLICY</c> → rows of sec.LegacyRlsPolicy / sec.LegacyRlsPredicate, from which <see cref="LegacyRowSecurity"/>
/// builds the filtering views after the migrations.</item>
/// </list>
/// Anything else that SQL Server 2014 rejects fails the migration (inside its transaction) and must be handled here explicitly
/// (<see cref="FindUnsupported"/> is checked for every batch by a unit test).
/// </summary>
public static partial class LegacyMigrationRewriter
{
    /// <summary>Batches of database/compat/sql2014-prelude.sql, run before the migrations on every legacy migrator run (idempotent).</summary>
    public static IReadOnlyList<string> Prelude { get; } = LoadPrelude();

    private static IReadOnlyList<string> LoadPrelude()
    {
        var asm = typeof(LegacyMigrationRewriter).Assembly;
        using var stream = asm.GetManifestResourceStream("compat/sql2014-prelude.sql")
            ?? throw new InvalidOperationException("Embedded resource compat/sql2014-prelude.sql is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return GoRegex().Split(reader.ReadToEnd()).Where(b => !string.IsNullOrWhiteSpace(b)).ToList();
    }

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)] public static partial Regex GoRegex();

    // ------------------------------------------------------------------ row-level security predicate functions (V004, generated)

    /// <summary>The generated native predicate (whitespace collapsed) and its SQL Server 2014 equivalent.</summary>
    private static readonly Dictionary<string, (string Native, string Legacy)> RlsFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sec.fn_rls_tenant"] = (
            "CREATE OR ALTER FUNCTION sec.fn_rls_tenant (@TenantId bigint) RETURNS TABLE WITH SCHEMABINDING AS RETURN SELECT 1 AS ok " +
            "WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint) OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1 " +
            "AND IS_ROLEMEMBER(N'landbase_system') = 1 AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );",
            """
            ALTER FUNCTION sec.fn_rls_tenant (@TenantId bigint)
            RETURNS TABLE WITH SCHEMABINDING
            AS RETURN
                -- SQL Server 2014 (ADR-106): the native predicate over the session's row of sec.SessionContext (valid only while CONTEXT_INFO() = Nonce)
                SELECT 1 AS ok
                FROM sec.SessionContext c
                WHERE c.Spid = @@SPID AND c.Nonce = CONTEXT_INFO()
                  AND ( @TenantId = c.ContextTenantId
                     OR ( c.IsSystem = 1
                          AND IS_ROLEMEMBER(N'landbase_system') = 1
                          AND (c.ContextTenantId IS NULL OR @TenantId = c.ContextTenantId) ) );
            """),
        ["sec.fn_rls_tenant_le"] = (
            "CREATE OR ALTER FUNCTION sec.fn_rls_tenant_le (@TenantId bigint, @LegalEntityId bigint) RETURNS TABLE WITH SCHEMABINDING AS RETURN " +
            "SELECT 1 AS ok WHERE ( @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint) AND @LegalEntityId IN (SELECT TRY_CAST(s.value AS bigint) " +
            "FROM STRING_SPLIT(CAST(SESSION_CONTEXT(N'LegalEntityIds') AS nvarchar(4000)), N',') s) ) OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1 " +
            "AND IS_ROLEMEMBER(N'landbase_system') = 1 AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );",
            """
            ALTER FUNCTION sec.fn_rls_tenant_le (@TenantId bigint, @LegalEntityId bigint)
            RETURNS TABLE WITH SCHEMABINDING
            AS RETURN
                -- SQL Server 2014 (ADR-106): LegalEntityList is the canonical ",id,id," form of the LegalEntityIds key
                SELECT 1 AS ok
                FROM sec.SessionContext c
                WHERE c.Spid = @@SPID AND c.Nonce = CONTEXT_INFO()
                  AND ( ( @TenantId = c.ContextTenantId
                          AND CHARINDEX(N',' + CAST(@LegalEntityId AS nvarchar(20)) + N',', c.LegalEntityList) > 0 )
                     OR ( c.IsSystem = 1
                          AND IS_ROLEMEMBER(N'landbase_system') = 1
                          AND (c.ContextTenantId IS NULL OR @TenantId = c.ContextTenantId) ) );
            """),
    };

    /// <summary>The native V004 predicate functions as ALTER statements (conversion of a SQL Server 2014 database to native RLS).</summary>
    public static IReadOnlyList<string> NativeRlsFunctions { get; } =
        RlsFunctions.Values.Select(f => "ALTER FUNCTION" + f.Native["CREATE OR ALTER FUNCTION".Length..]).ToList();

    // ------------------------------------------------------------------ patterns

    [GeneratedRegex(@"^(?<lead>(?:\s+|--[^\n]*\n|/\*.*?\*/)*)CREATE\s+OR\s+ALTER\s+(?<kind>VIEW|FUNCTION|TRIGGER|PROCEDURE|PROC)\s+(?<name>[\w\[\]]+(?:\.[\w\[\]]+)?)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CreateOrAlter();

    [GeneratedRegex(@"\G\s*(?:\([^)]*\))?\s*ON\s+(?<table>[\w\[\]]+(?:\.[\w\[\]]+)?)", RegexOptions.IgnoreCase)] private static partial Regex TriggerTable();
    [GeneratedRegex(@"\bRETURNS\s+TABLE\b", RegexOptions.IgnoreCase)] private static partial Regex ReturnsTable();
    [GeneratedRegex(@"\bRETURNS\s+@\w+\s+TABLE\b", RegexOptions.IgnoreCase)] private static partial Regex ReturnsTableVariable();
    [GeneratedRegex(@"\bISJSON\s*\(", RegexOptions.IgnoreCase)] private static partial Regex IsJson();
    [GeneratedRegex(@"\bSESSION_CONTEXT\s*\(", RegexOptions.IgnoreCase)] private static partial Regex SessionContext();
    [GeneratedRegex(@"\b(?:sys\.)?sp_set_session_context\b", RegexOptions.IgnoreCase)] private static partial Regex SetSessionContext();

    private const string Name = @"(?:\[[^\]]+\]|\w+)";

    [GeneratedRegex(@"IF\s+EXISTS\s*\(\s*SELECT\s+1\s+FROM\s+sys\.security_policies\s+WHERE\s+name\s*=\s*N'(?<name>\w+)'[^)]*\([^)]*\)\s*\)\s*DROP\s+SECURITY\s+POLICY\s+(?<full>[\w\[\].]+)\s*;?",
        RegexOptions.IgnoreCase)]
    private static partial Regex DropPolicyIfExists();

    [GeneratedRegex(@"DROP\s+SECURITY\s+POLICY\s+(?:IF\s+EXISTS\s+)?(?<full>[\w\[\].]+)\s*;?", RegexOptions.IgnoreCase)]
    private static partial Regex DropPolicy();

    [GeneratedRegex(@"(?<verb>CREATE|ALTER)\s+SECURITY\s+POLICY\s+(?<full>[\w\[\].]+)(?<body>.*?)(?:WITH\s*\((?<with>[^)]*)\))?\s*(?:;|$)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CreateOrAlterPolicy();

    [GeneratedRegex(@"^\s*(?<op>ADD|DROP|ALTER)\s+(?<kind>FILTER|BLOCK)\s+PREDICATE\s+(?:(?<fn>[\w\[\].]+)\s*\((?<args>[^)]*)\)\s+)?ON\s+(?<table>" + Name + @"\." + Name + @")(?:\s+(?<when>AFTER\s+INSERT|AFTER\s+UPDATE|BEFORE\s+UPDATE|BEFORE\s+DELETE))?\s*$",
        RegexOptions.IgnoreCase)]
    private static partial Regex PredicateClause();

    [GeneratedRegex(@"\bSTATE\s*=\s*(?<state>ON|OFF)\b", RegexOptions.IgnoreCase)] private static partial Regex StateOption();

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    // ------------------------------------------------------------------ rewrite

    /// <summary>The batches to run on SQL Server 2014 in place of <paramref name="batch"/>.</summary>
    public static IReadOnlyList<string> Rewrite(string batch)
    {
        if (RlsFunction(batch) is { } rls) return rls;
        if (SecurityPolicy(batch) is { } policy) return [policy];

        var result = new List<string>();
        var m = CreateOrAlter().Match(batch);
        if (m.Success)
        {
            var kind = m.Groups["kind"].Value.ToUpperInvariant();
            var name = m.Groups["name"].Value;
            var stub = kind switch
            {
                "VIEW" => $"CREATE VIEW {name} AS SELECT 1 AS StubColumn",
                "PROCEDURE" or "PROC" => $"CREATE PROCEDURE {name} AS RETURN 0",
                "TRIGGER" => $"CREATE TRIGGER {name} ON {TriggerTableName(batch, m)} AFTER INSERT AS RETURN",
                _ when ReturnsTable().IsMatch(batch) => $"CREATE FUNCTION {name}() RETURNS TABLE AS RETURN SELECT 1 AS StubColumn",
                _ when ReturnsTableVariable().IsMatch(batch) => $"CREATE FUNCTION {name}() RETURNS @t TABLE (StubColumn int) AS BEGIN RETURN END",
                _ => $"CREATE FUNCTION {name}() RETURNS int AS BEGIN RETURN 0 END",
            };
            result.Add($"IF OBJECT_ID(N'{name.Replace("'", "''")}') IS NULL EXEC (N'{stub.Replace("'", "''")}')");
            batch = m.Groups["lead"].Value + "ALTER " + kind + " " + name + batch[(m.Index + m.Length)..];
        }
        batch = IsJson().Replace(batch, "dbo.LandBaseIsJson(");
        batch = SessionContext().Replace(batch, "sec.fn_session_context(");
        batch = SetSessionContext().Replace(batch, "sec.usp_set_session_context");
        result.Add(batch);
        return result;
    }

    private static IReadOnlyList<string>? RlsFunction(string batch)
    {
        var m = CreateOrAlter().Match(batch);
        if (!m.Success || !m.Groups["kind"].Value.Equals("FUNCTION", StringComparison.OrdinalIgnoreCase)) return null;
        var name = m.Groups["name"].Value.Replace("[", "").Replace("]", "");
        if (!name.StartsWith("sec.fn_rls_", StringComparison.OrdinalIgnoreCase)) return null;
        if (!RlsFunctions.TryGetValue(name, out var f))
            throw new NotSupportedException($"SQL Server 2014: no legacy definition for the row-level security predicate {name} (LegacyMigrationRewriter.RlsFunctions).");
        if (!string.Equals(Normalize(StripComments(batch)), Normalize(f.Native), StringComparison.Ordinal))
            throw new NotSupportedException($"SQL Server 2014: the generated predicate {name} changed – update its legacy definition in LegacyMigrationRewriter.RlsFunctions.");
        var stub = $"CREATE FUNCTION {name} (@TenantId bigint) RETURNS TABLE AS RETURN SELECT 1 AS ok";
        return [$"IF OBJECT_ID(N'{name}') IS NULL EXEC (N'{stub}')", f.Legacy];
    }

    /// <summary>Security policy DDL → statements on sec.LegacyRlsPolicy / sec.LegacyRlsPredicate (null when the batch has none).</summary>
    private static string? SecurityPolicy(string batch)
    {
        var code = StripComments(batch);
        if (!Regex.IsMatch(code, @"\bSECURITY\s+POLICY\b", RegexOptions.IgnoreCase)) return null;
        var sb = new StringBuilder();
        var rest = DropPolicyIfExists().Replace(code, d => { Drop(sb, PolicyName(d.Groups["full"].Value)); return ""; });
        rest = DropPolicy().Replace(rest, d => { Drop(sb, PolicyName(d.Groups["full"].Value)); return ""; });
        rest = CreateOrAlterPolicy().Replace(rest, p =>
        {
            var policy = PolicyName(p.Groups["full"].Value);
            var create = p.Groups["verb"].Value.Equals("CREATE", StringComparison.OrdinalIgnoreCase);
            var state = StateOption().Match(p.Groups["with"].Value);
            if (create)
            {
                Drop(sb, policy);
                sb.Append(CultureInfo.InvariantCulture, $"INSERT sec.LegacyRlsPolicy (PolicyName, IsEnabled) VALUES ({Lit(policy)}, {(state.Success && state.Groups["state"].Value.Equals("OFF", StringComparison.OrdinalIgnoreCase) ? 0 : 1)});\n");
            }
            else
            {
                sb.Append(CultureInfo.InvariantCulture, $"IF NOT EXISTS (SELECT 1 FROM sec.LegacyRlsPolicy WHERE PolicyName = {Lit(policy)}) THROW 50670, 'Legacy row-level security: policy {policy.Replace("'", "")} does not exist.', 1;\n");
                if (state.Success)
                    sb.Append(CultureInfo.InvariantCulture, $"UPDATE sec.LegacyRlsPolicy SET IsEnabled = {(state.Groups["state"].Value.Equals("ON", StringComparison.OrdinalIgnoreCase) ? 1 : 0)} WHERE PolicyName = {Lit(policy)};\n");
            }
            var rows = new List<string>();
            foreach (var clause in SplitTopLevel(p.Groups["body"].Value))
            {
                var c = PredicateClause().Match(clause);
                if (!c.Success) throw new NotSupportedException($"SQL Server 2014: cannot read the security policy clause '{clause.Trim()}'.");
                var (schema, table) = TwoPart(c.Groups["table"].Value);
                var type = c.Groups["kind"].Value.ToUpperInvariant() + (c.Groups["when"].Success ? " " + Spaces().Replace(c.Groups["when"].Value.ToUpperInvariant(), " ") : "");
                var op = c.Groups["op"].Value.ToUpperInvariant();
                if (op is "DROP" or "ALTER")
                    sb.Append(CultureInfo.InvariantCulture, $"DELETE sec.LegacyRlsPredicate WHERE PolicyName = {Lit(policy)} AND TableSchema = {Lit(schema)} AND TableName = {Lit(table)} AND PredicateType = {Lit(type)};\n");
                if (op is "ADD" or "ALTER")
                {
                    if (!c.Groups["fn"].Success) throw new NotSupportedException($"SQL Server 2014: predicate without a function in '{clause.Trim()}'.");
                    var args = string.Join(", ", c.Groups["args"].Value.Split(',').Select(a => a.Trim()));
                    rows.Add($"({Lit(policy)}, {Lit(schema)}, {Lit(table)}, {Lit(type)}, {Lit(c.Groups["fn"].Value.Replace("[", "").Replace("]", ""))}, {Lit(args)})");
                }
            }
            foreach (var chunk in rows.Chunk(500))
                sb.Append("INSERT sec.LegacyRlsPredicate (PolicyName, TableSchema, TableName, PredicateType, FunctionName, Arguments) VALUES\n    ")
                  .Append(string.Join(",\n    ", chunk)).Append(";\n");
            return "";
        });
        if (!string.IsNullOrWhiteSpace(rest.Replace(";", "")))
            throw new NotSupportedException($"SQL Server 2014: a batch mixes security policy DDL with other statements: {rest.Trim()[..Math.Min(200, rest.Trim().Length)]}");
        return sb.Length == 0 ? null : sb.ToString();
    }

    private static void Drop(StringBuilder sb, string policy) =>
        sb.Append(CultureInfo.InvariantCulture, $"DELETE sec.LegacyRlsPredicate WHERE PolicyName = {Lit(policy)};\nDELETE sec.LegacyRlsPolicy WHERE PolicyName = {Lit(policy)};\n");

    /// <summary>Policies are kept by name (they all live in schema sec).</summary>
    private static string PolicyName(string full)
    {
        var parts = full.Split('.');
        var schema = parts.Length == 2 ? parts[0].Trim('[', ']') : "dbo";
        if (!schema.Equals("sec", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException($"SQL Server 2014: security policies must be in schema sec ({full}).");
        return parts[^1].Trim('[', ']');
    }

    private static (string Schema, string Table) TwoPart(string name)
    {
        var parts = Regex.Matches(name, Name).Select(m => m.Value.Trim('[', ']')).ToArray();
        return (parts[0], parts[1]);
    }

    private static string Lit(string s) => "N'" + s.Replace("'", "''") + "'";

    /// <summary>Splits the predicate list on top-level commas (a function call keeps its argument commas).</summary>
    private static IEnumerable<string> SplitTopLevel(string body)
    {
        var depth = 0; var start = 0;
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '(') depth++;
            else if (body[i] == ')') depth--;
            else if (body[i] == ',' && depth == 0) { yield return body[start..i]; start = i + 1; }
        }
        if (!string.IsNullOrWhiteSpace(body[start..])) yield return body[start..];
    }

    private static string TriggerTableName(string batch, Match m)
    {
        var t = TriggerTable().Match(batch, m.Index + m.Length);
        if (!t.Success) throw new NotSupportedException("SQL Server 2014: cannot find the table of a CREATE OR ALTER TRIGGER.");
        return t.Groups["table"].Value;
    }

    private static string Normalize(string sql) => Spaces().Replace(sql, " ").Trim();

    // ------------------------------------------------------------------ check

    [GeneratedRegex(@"\b(OPENJSON|JSON_VALUE|JSON_QUERY|JSON_MODIFY|ISJSON\s*\(|STRING_SPLIT|STRING_AGG|STRING_ESCAPE|FOR\s+JSON|TRIM\s*\(|TRANSLATE\s*\(|CONCAT_WS|DATEDIFF_BIG|SESSION_CONTEXT|sp_set_session_context|SECURITY\s+POLICY|security_policies|security_predicates|GREATEST\s*\(|LEAST\s*\(|DROP\s+\w+\s+IF\s+EXISTS|AT\s+TIME\s+ZONE|CREATE\s+OR\s+ALTER|COMPRESS\s*\(|DECOMPRESS\s*\(|SYSTEM_VERSIONING|MASKED\s+WITH|GENERATE_SERIES|DATETRUNC|JSON_OBJECT|JSON_ARRAY|APPROX_COUNT_DISTINCT|IS\s+(?:NOT\s+)?DISTINCT\s+FROM|DATA_COMPRESSION|ONLINE\s*=\s*ON|COLUMNSTORE|MEMORY_OPTIMIZED)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Unsupported();

    /// <summary>First SQL Server 2016+ construct (or Enterprise-only option of 2014) left after rewriting (null when none).</summary>
    public static string? FindUnsupported(string batch)
    {
        var u = Unsupported().Match(StripComments(batch));
        return u.Success ? u.Value : null;
    }

    [GeneratedRegex(@"--[^\n]*|/\*.*?\*/|N?'(?:[^']|'')*'", RegexOptions.Singleline)] private static partial Regex CommentsAndStrings();

    // strings are kept (dynamic SQL in EXEC (N'…') is checked too); only comments are removed – a string is matched first so "--" inside one is not a comment
    internal static string StripComments(string sql) =>
        CommentsAndStrings().Replace(sql, m => m.Value.StartsWith('-') || m.Value.StartsWith('/') ? " " : m.Value);

    internal static Assembly Assembly => typeof(LegacyMigrationRewriter).Assembly;
}
