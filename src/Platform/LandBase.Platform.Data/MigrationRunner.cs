using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Data;

/// <summary>
/// Applies embedded SQL migrations (database/migrations/V###__*.sql) in order, once each, recording a SHA-256 checksum in dbo.SchemaVersion.
/// A changed checksum for an applied script aborts (released scripts are immutable). Runs only from LandBase.Migrator, never on API start.
/// </summary>
public sealed partial class MigrationRunner(DatabaseOptions options, ILogger<MigrationRunner> logger)
{
    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)] private static partial Regex GoRegex();
    [GeneratedRegex(@"V(\d+)__[\w.-]+\.sql$")] private static partial Regex NameRegex();
    [GeneratedRegex(@"^[A-Za-z0-9_.@\\-]{1,128}$")] private static partial Regex PrincipalRegex();

    public sealed record Script(int Version, string FileName, string Sql, string Checksum);

    public static IReadOnlyList<Script> LoadScripts()
    {
        var asm = typeof(MigrationRunner).Assembly;
        var list = new List<Script>();
        foreach (var name in asm.GetManifestResourceNames())
        {
            var m = NameRegex().Match(name);
            if (!m.Success) continue;
            var sql = Read(asm, name);
            var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql.Replace("\r\n", "\n"))));
            list.Add(new Script(int.Parse(m.Groups[1].Value), m.Value, sql, checksum));
        }
        var dup = list.GroupBy(s => s.Version).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new InvalidOperationException($"Two migrations share version {dup.Key}.");
        return list.OrderBy(s => s.Version).ToList();
    }

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        await EnsureDatabaseAsync(ct);
        await using var conn = new SqlConnection(options.EffectiveMigrationConnectionString);
        await conn.OpenAsync(ct);
        await conn.ExecuteAsync("""
            IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL
            CREATE TABLE dbo.SchemaVersion (
                Version int NOT NULL PRIMARY KEY, ScriptName nvarchar(255) NOT NULL, Checksum char(64) NOT NULL,
                AppliedAt datetime2(3) NOT NULL DEFAULT sysutcdatetime());
            """);
        var applied = (await conn.QueryAsync<(int Version, string Checksum)>("SELECT Version, Checksum FROM dbo.SchemaVersion"))
            .ToDictionary(x => x.Version, x => x.Checksum);

        var count = 0;
        foreach (var s in LoadScripts())
        {
            if (applied.TryGetValue(s.Version, out var existing))
            {
                if (!string.Equals(existing, s.Checksum, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Migration {s.FileName} was modified after being applied (checksum mismatch).");
                continue;
            }
            logger.LogInformation("Applying migration {Script}", s.FileName);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
            foreach (var batch in GoRegex().Split(s.Sql).Where(b => !string.IsNullOrWhiteSpace(b)))
                await conn.ExecuteAsync(new CommandDefinition(batch, transaction: tx, commandTimeout: 600, cancellationToken: ct));
            await conn.ExecuteAsync("INSERT dbo.SchemaVersion(Version, ScriptName, Checksum) VALUES (@v, @n, @c)",
                new { v = s.Version, n = s.FileName, c = s.Checksum }, tx);
            await tx.CommitAsync(ct);
            count++;
        }
        await AddToRoleAsync(conn, options.RuntimeUser, ["landbase_runtime"], ct);
        await AddToRoleAsync(conn, options.SystemUser, ["landbase_runtime", "landbase_system"], ct);
        return count;
    }

    /// <summary>Scripts not applied yet (no change made). A database that does not exist yet has every script pending.</summary>
    public async Task<IReadOnlyList<string>> PendingAsync(CancellationToken ct = default)
    {
        var scripts = LoadScripts();
        await using var conn = new SqlConnection(options.EffectiveMigrationConnectionString);
        try { await conn.OpenAsync(ct); }
        catch (SqlException) { return scripts.Select(s => s.FileName).ToList(); }
        var hasTable = await conn.ExecuteScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL THEN 0 ELSE 1 END");
        var applied = hasTable == 0 ? [] : (await conn.QueryAsync<int>("SELECT Version FROM dbo.SchemaVersion")).ToHashSet();
        return scripts.Where(s => !applied.Contains(s.Version)).Select(s => s.FileName).ToList();
    }

    /// <summary>Maps a login (created by the DBA) into the database and adds it to the given roles – data access, no DDL.</summary>
    private async Task AddToRoleAsync(SqlConnection conn, string? principal, string[] roles, CancellationToken ct)
    {
        var user = principal?.Trim();
        if (string.IsNullOrEmpty(user)) return;
        if (!PrincipalRegex().IsMatch(user)) throw new InvalidOperationException($"'{user}' is not a valid principal name.");
        foreach (var role in roles)
        {
            await conn.ExecuteAsync(new CommandDefinition("""
                DECLARE @q nvarchar(300) = QUOTENAME(@user), @sql nvarchar(max);
                IF DATABASE_PRINCIPAL_ID(@user) IS NULL
                BEGIN
                    IF SUSER_ID(@user) IS NULL THROW 50001, 'Login does not exist - create it first (database/security/create-logins.sql).', 1;
                    SET @sql = N'CREATE USER ' + @q + N' FOR LOGIN ' + @q; EXEC sys.sp_executesql @sql;
                END
                IF IS_ROLEMEMBER(@role, @user) = 0 BEGIN SET @sql = N'ALTER ROLE ' + QUOTENAME(@role) + N' ADD MEMBER ' + @q; EXEC sys.sp_executesql @sql; END
                """, new { user, role }, cancellationToken: ct));
            logger.LogInformation("Database user {User} is a member of {Role}", user, role);
        }
    }

    /// <summary>Returns the roles that make the runtime account more powerful than it should be (empty = fine).</summary>
    public async Task<IReadOnlyList<string>> CheckRuntimePrivilegesAsync(CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(options.ConnectionString);
        await conn.OpenAsync(ct);
        var (sysadmin, owner, system) = await conn.QuerySingleAsync<(int, int, int)>(
            "SELECT ISNULL(IS_SRVROLEMEMBER('sysadmin'), 0), ISNULL(IS_ROLEMEMBER('db_owner'), 0), ISNULL(IS_ROLEMEMBER('landbase_system'), 0)");
        var issues = new List<string>();
        if (sysadmin == 1) issues.Add("sysadmin");
        if (owner == 1) issues.Add("db_owner");
        if (system == 1) issues.Add("landbase_system");
        return issues;
    }

    private async Task EnsureDatabaseAsync(CancellationToken ct)
    {
        var builder = new SqlConnectionStringBuilder(options.EffectiveMigrationConnectionString);
        var dbName = builder.InitialCatalog;
        if (string.IsNullOrEmpty(dbName)) return;
        builder.InitialCatalog = "master";
        await using var conn = new SqlConnection(builder.ConnectionString);
        await conn.OpenAsync(ct);
        var exists = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.databases WHERE name = @dbName", new { dbName });
        if (exists == 0)
        {
            logger.LogInformation("Creating database {Db}", dbName);
            await conn.ExecuteAsync($"CREATE DATABASE [{dbName.Replace("]", "]]")}]");
        }
    }

    private static string Read(Assembly asm, string name)
    {
        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
