using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.Platform.Data;

/// <summary>
/// Decides the SQL dialect once at start-up (ADR-106). <c>Database:SqlCompatibility</c>: <c>auto</c> (default) | <c>legacy</c> | <c>modern</c>.
/// Auto = legacy when the server is older than SQL Server 2016 (major version &lt; 13), when the database runs below compatibility level 130, or when
/// the database was migrated in legacy mode (sec.SessionContext exists – e.g. a SQL 2014 database restored on a newer server and not
/// converted yet), so the application always uses the same dialect as the database.
/// </summary>
public static class SqlCompatDetector
{
    public enum Mode { Auto, Legacy, Modern }

    public static Mode Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "auto" => Mode.Auto,
        "legacy" => Mode.Legacy,
        "modern" => Mode.Modern,
        _ => throw new InvalidOperationException("Database:SqlCompatibility must be auto, legacy or modern."),
    };

    public sealed record ServerFacts(int MajorVersion, int CompatibilityLevel, bool LegacyObjects, bool NativePolicies)
    {
        public bool NeedsLegacy => MajorVersion < 13 || CompatibilityLevel < 130;
    }

    public static async Task<ServerFacts> ReadAsync(SqlConnection conn, SqlTransaction? tx = null, CancellationToken ct = default)
    {
        var (major, level, legacy) = await conn.QuerySingleAsync<(int, int, int)>(new CommandDefinition("""
            SELECT CAST(PARSENAME(CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), 4) AS int),
                   CAST((SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME()) AS int),
                   CASE WHEN OBJECT_ID(N'sec.SessionContext', N'U') IS NULL THEN 0 ELSE 1 END;
            """, transaction: tx, cancellationToken: ct));
        // sys.security_policies exists from SQL Server 2016 on; read only there (a 2014 server rejects the name at compile time)
        var native = major >= 13 && await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "EXEC (N'SELECT COUNT(*) FROM sys.security_policies')", transaction: tx, cancellationToken: ct)) > 0;
        return new ServerFacts(major, level, legacy == 1, native);
    }

    /// <summary>The dialect for this database (no change made).</summary>
    public static async Task<bool> DetectAsync(string connectionString, string? configured, CancellationToken ct = default)
    {
        var mode = Parse(configured);
        if (mode != Mode.Auto) return mode == Mode.Legacy;
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var f = await ReadAsync(conn, ct: ct);
        return f.NeedsLegacy || f.LegacyObjects;
    }

    /// <summary>Detects the dialect and configures <see cref="SqlCompat"/> for the process (API / Worker start-up).</summary>
    public static bool Configure(DatabaseOptions options)
    {
        var legacy = DetectAsync(options.ConnectionString, options.SqlCompatibility).GetAwaiter().GetResult();
        SqlCompat.Configure(legacy);
        return legacy;
    }
}
