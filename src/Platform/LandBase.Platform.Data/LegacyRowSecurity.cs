using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Data;

/// <summary>
/// Row-level security on SQL Server 2014 (ADR-106, docs/operations/SQL2014.md §3). SQL Server 2014 has no security policies, so every table of a
/// policy is moved to a shadow schema (<c>core.Customer</c> → <c>core_data.Customer</c>, ALTER SCHEMA … TRANSFER keeps data, indexes, constraints,
/// triggers and the object id) and replaced by a view of the same name:
/// <code>CREATE VIEW core.Customer AS SELECT * FROM core_data.Customer AS t WHERE EXISTS (SELECT 1 FROM sec.fn_rls_tenant(t.TenantId) AS p) WITH CHECK OPTION</code>
/// – the policy's own predicate function and arguments (filter predicate = WHERE, block predicates AFTER INSERT / AFTER UPDATE = WITH CHECK OPTION).
/// The runtime roles have permissions on the original schemas only; the views reach the shadow tables through ownership chaining (same owner), so
/// the runtime login cannot read or write a shadow table directly. The list of tables comes from the migrations themselves (V004's CREATE SECURITY
/// POLICY rewritten into sec.LegacyRlsPredicate rows by <see cref="LegacyMigrationRewriter"/>): nothing is maintained by hand.
/// Before migrations are applied the views are dropped and the tables moved back (<see cref="UnshadowAsync"/>), so every migration sees the schema
/// exactly as on SQL Server 2016+; afterwards <see cref="ShadowAsync"/> rebuilds the views – all in the migrator's single transaction.
/// </summary>
public static partial class LegacyRowSecurity
{
    /// <summary>Suffix of the schema holding the protected tables of a schema.</summary>
    public const string ShadowSuffix = "_data";

    private static readonly HashSet<string> ObjectPermissions = new(StringComparer.Ordinal)
        { "SELECT", "INSERT", "UPDATE", "DELETE", "REFERENCES", "VIEW DEFINITION", "ALTER", "CONTROL", "TAKE OWNERSHIP" };

    [GeneratedRegex(@"^\w+$")] private static partial Regex Identifier();

    public sealed record Predicate(string PolicyName, string TableSchema, string TableName, string PredicateType, string FunctionName, string Arguments, bool IsEnabled);

    /// <summary>The view definition for one protected table (the policy's predicates, validated).</summary>
    public static string ViewSql(string schema, string table, IReadOnlyList<Predicate> predicates)
    {
        var filter = predicates.Where(p => p.PredicateType == "FILTER").ToList();
        var blocks = predicates.Where(p => p.PredicateType.StartsWith("BLOCK", StringComparison.Ordinal)).ToList();
        var source = $"{Q(schema + ShadowSuffix)}.{Q(table)}";
        if (filter.Count != 1)
            throw new NotSupportedException($"SQL Server 2014: {schema}.{table} needs exactly one filter predicate (found {filter.Count}).");
        var f = filter[0];
        if (blocks.Any(b => b.FunctionName != f.FunctionName || b.Arguments != f.Arguments))
            throw new NotSupportedException($"SQL Server 2014: the block predicates of {schema}.{table} differ from its filter predicate.");
        var after = blocks.Select(b => b.PredicateType).Where(t => t.StartsWith("BLOCK AFTER", StringComparison.Ordinal)).Distinct().Count();
        if (after == 1)
            throw new NotSupportedException($"SQL Server 2014: {schema}.{table} has only one of BLOCK AFTER INSERT / AFTER UPDATE (WITH CHECK OPTION covers both).");
        if (!f.IsEnabled) return $"CREATE VIEW {Q(schema)}.{Q(table)} AS SELECT * FROM {source} AS t";
        var fn = string.Join('.', f.FunctionName.Split('.').Select(Q));
        var args = string.Join(", ", f.Arguments.Split(',').Select(a => a.Trim().Trim('[', ']')).Select(a => Identifier().IsMatch(a)
            ? "t." + Q(a) : throw new NotSupportedException($"SQL Server 2014: predicate argument '{a}' of {schema}.{table} is not a column.")));
        return $"CREATE VIEW {Q(schema)}.{Q(table)} AS SELECT * FROM {source} AS t WHERE EXISTS (SELECT 1 FROM {fn}({args}) AS p)"
               + (after == 2 ? " WITH CHECK OPTION" : "");
    }

    /// <summary>Drops the views and moves the tables back to their schema, with their saved permissions. Returns the number of tables.</summary>
    public static async Task<int> UnshadowAsync(SqlConnection conn, SqlTransaction tx, ILogger logger, CancellationToken ct = default)
    {
        if (!await CatalogueExistsAsync(conn, tx, ct)) return 0;
        var rows = (await conn.QueryAsync<(string TableSchema, string TableName, string ShadowSchema)>(new CommandDefinition(
            "SELECT TableSchema, TableName, ShadowSchema FROM sec.LegacyRlsShadow ORDER BY TableSchema, TableName", transaction: tx, cancellationToken: ct))).ToList();
        foreach (var (schema, table, shadow) in rows)
        {
            var name = $"{Q(schema)}.{Q(table)}";
            await ExecAsync(conn, tx, $"IF OBJECT_ID(N'{name}', N'V') IS NOT NULL DROP VIEW {name};", ct);
            await ExecAsync(conn, tx, $"IF OBJECT_ID(N'{Q(shadow)}.{Q(table)}', N'U') IS NOT NULL ALTER SCHEMA {Q(schema)} TRANSFER {Q(shadow)}.{Q(table)};", ct);
            await ApplyPermissionsAsync(conn, tx, schema, table, ct);
            await conn.ExecuteAsync(new CommandDefinition("""
                DELETE sec.LegacyRlsPermission WHERE TableSchema = @schema AND TableName = @table;
                DELETE sec.LegacyRlsShadow WHERE TableSchema = @schema AND TableName = @table;
                """, new { schema, table }, tx, cancellationToken: ct));
        }
        if (rows.Count > 0) logger.LogInformation("SQL Server 2014: {Count} row-level security views dropped before migrating", rows.Count);
        return rows.Count;
    }

    /// <summary>
    /// Moves every table of the policy catalogue that is still in its own schema to the shadow schema and creates its view; then refreshes the other
    /// views and grants the runtime roles the session-context procedures. Idempotent. Returns the number of tables moved.
    /// </summary>
    public static async Task<int> ShadowAsync(SqlConnection conn, SqlTransaction tx, ILogger logger, CancellationToken ct = default)
    {
        var predicates = (await conn.QueryAsync<Predicate>(new CommandDefinition("""
            SELECT p.PolicyName, p.TableSchema, p.TableName, p.PredicateType, p.FunctionName, p.Arguments, pol.IsEnabled
            FROM sec.LegacyRlsPredicate p JOIN sec.LegacyRlsPolicy pol ON pol.PolicyName = p.PolicyName
            ORDER BY p.TableSchema, p.TableName, p.PredicateType;
            """, transaction: tx, cancellationToken: ct))).ToList();
        var secOwner = await SchemaOwnerAsync(conn, tx, "sec", ct);
        var moved = 0;
        foreach (var group in predicates.GroupBy(p => (p.TableSchema, p.TableName)))
        {
            var (schema, table) = group.Key;
            if (!Identifier().IsMatch(schema) || !Identifier().IsMatch(table))
                throw new NotSupportedException($"SQL Server 2014: unsupported table name {schema}.{table}.");
            var name = $"{Q(schema)}.{Q(table)}";
            var isTable = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(@name, N'U') IS NULL THEN 0 ELSE 1 END", new { name }, tx, cancellationToken: ct)) == 1;
            if (!isTable) continue;   // already a view (shadowed) – or a policy on a table that a later migration dropped
            var viewSql = ViewSql(schema, table, group.ToList());
            var shadow = schema + ShadowSuffix;
            var owner = await SchemaOwnerAsync(conn, tx, schema, ct) ?? throw new InvalidOperationException($"Schema {schema} does not exist.");
            if (owner != secOwner)
                throw new InvalidOperationException($"SQL Server 2014: schema {schema} is owned by {owner} but sec by {secOwner}: the views need one owner (ownership chaining).");
            await ExecAsync(conn, tx, $"IF SCHEMA_ID(N'{shadow}') IS NULL EXEC (N'CREATE SCHEMA {Q(shadow)} AUTHORIZATION {Q(owner).Replace("'", "''")}');", ct);
            var shadowOwner = await SchemaOwnerAsync(conn, tx, shadow, ct);
            if (shadowOwner != owner)
                throw new InvalidOperationException($"SQL Server 2014: schema {shadow} is owned by {shadowOwner}, not {owner} (ownership chaining).");
            await conn.ExecuteAsync(new CommandDefinition("""
                DELETE sec.LegacyRlsPermission WHERE TableSchema = @schema AND TableName = @table;
                INSERT sec.LegacyRlsPermission (TableSchema, TableName, StateDesc, PermissionName, ColumnName, Grantee)
                SELECT @schema, @table, p.state_desc, p.permission_name, c.name, USER_NAME(p.grantee_principal_id)
                FROM sys.database_permissions p
                LEFT JOIN sys.columns c ON c.object_id = p.major_id AND c.column_id = p.minor_id
                WHERE p.class = 1 AND p.major_id = OBJECT_ID(@name);
                """, new { schema, table, name }, tx, cancellationToken: ct));
            await ExecAsync(conn, tx, $"ALTER SCHEMA {Q(shadow)} TRANSFER {name};", ct);
            await ExecAsync(conn, tx, viewSql, ct);
            await ApplyPermissionsAsync(conn, tx, schema, table, ct);
            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT sec.LegacyRlsShadow (TableSchema, TableName, ShadowSchema) VALUES (@schema, @table, @shadow);",
                new { schema, table, shadow }, tx, cancellationToken: ct));
            moved++;
        }
        if (moved > 0) logger.LogInformation("SQL Server 2014: {Count} tables protected by row-level security views", moved);
        await RefreshOtherViewsAsync(conn, tx, ct);
        await ExecAsync(conn, tx, """
            IF DATABASE_PRINCIPAL_ID(N'landbase_runtime') IS NOT NULL
            BEGIN
                GRANT EXECUTE ON OBJECT::sec.usp_set_session_context TO landbase_runtime;
                GRANT EXECUTE ON OBJECT::sec.usp_set_data_context TO landbase_runtime;
                GRANT EXECUTE ON OBJECT::sec.fn_session_context TO landbase_runtime;
                GRANT EXECUTE ON OBJECT::dbo.LandBaseJsonValue TO landbase_runtime;
                GRANT EXECUTE ON OBJECT::dbo.LandBaseJsonQuery TO landbase_runtime;
                GRANT SELECT ON OBJECT::dbo.LandBaseOpenJson TO landbase_runtime;
                DENY SELECT, INSERT, UPDATE, DELETE ON OBJECT::sec.SessionContext TO landbase_runtime;
                DENY SELECT, INSERT, UPDATE, DELETE ON OBJECT::sec.SessionValue TO landbase_runtime;
                DENY SELECT, INSERT, UPDATE, DELETE ON OBJECT::sec.LegacyRlsPolicy TO landbase_runtime;
                DENY SELECT, INSERT, UPDATE, DELETE ON OBJECT::sec.LegacyRlsPredicate TO landbase_runtime;
                DENY SELECT, INSERT, UPDATE, DELETE ON OBJECT::sec.LegacyRlsShadow TO landbase_runtime;
                DENY SELECT, INSERT, UPDATE, DELETE ON OBJECT::sec.LegacyRlsPermission TO landbase_runtime;
            END
            """, ct);
        return moved;
    }

    /// <summary>
    /// Upgrade path (ADR-106, docs/operations/SQL2014.md §7): turns a database migrated in SQL Server 2014 mode into the native form on SQL Server
    /// 2016+ (compatibility level 130+), inside the caller's transaction: views dropped and tables moved back with their permissions, the V004
    /// predicate functions restored, one native security policy per catalogue policy (same predicates, same state), CHECK constraints back on
    /// ISJSON (existing rows are checked again by the real parser), the session-context helpers turned into thin wrappers of the native ones
    /// (sec.fn_session_context / sec.usp_set_session_context stay because migrated triggers and procedures call them), the emulation tables and
    /// JSON stand-ins dropped. Every statement with a 2016+ construct is sent as a parameter of sp_executesql.
    /// </summary>
    public static async Task ConvertToNativeAsync(SqlConnection conn, SqlTransaction tx, ILogger logger, CancellationToken ct = default)
    {
        await UnshadowAsync(conn, tx, logger, ct);
        foreach (var f in LegacyMigrationRewriter.NativeRlsFunctions) await DynamicAsync(conn, tx, f, ct);
        await DynamicAsync(conn, tx, "ALTER FUNCTION sec.fn_session_context (@key sysname) RETURNS sql_variant AS BEGIN RETURN SESSION_CONTEXT(@key); END", ct);
        await DynamicAsync(conn, tx, """
            ALTER PROCEDURE sec.usp_set_session_context @key sysname, @value sql_variant, @read_only bit = 0
            AS EXEC sys.sp_set_session_context @key = @key, @value = @value, @read_only = @read_only;
            """, ct);

        // CHECK constraints: dbo.LandBaseIsJson(x) -> ISJSON(x); nothing else may still use a JSON stand-in.
        var blockers = (await conn.QueryAsync<string>(new CommandDefinition("""
            SELECT DISTINCT OBJECT_SCHEMA_NAME(d.referencing_id) + N'.' + OBJECT_NAME(d.referencing_id) + N' -> ' + d.referenced_entity_name
            FROM sys.sql_expression_dependencies d
            WHERE d.referenced_id IN (OBJECT_ID(N'dbo.LandBaseIsJson'), OBJECT_ID(N'dbo.LandBaseOpenJson'), OBJECT_ID(N'dbo.LandBaseJsonValue'),
                                      OBJECT_ID(N'dbo.LandBaseJsonQuery'), OBJECT_ID(N'dbo.LandBaseJsonPathItem'), OBJECT_ID(N'dbo.LandBaseJsonUnescape'),
                                      OBJECT_ID(N'dbo.LandBaseJsonStringEnd'), OBJECT_ID(N'dbo.LandBaseJsonContainerEnd'),
                                      OBJECT_ID(N'sec.usp_set_data_context'), OBJECT_ID(N'sec.SessionContext'), OBJECT_ID(N'sec.SessionValue'))
              AND OBJECT_NAME(d.referencing_id) NOT LIKE N'LandBase%'
              AND d.referencing_id NOT IN (OBJECT_ID(N'sec.usp_set_data_context'), OBJECT_ID(N'sec.usp_set_session_context'))
              AND NOT EXISTS (SELECT 1 FROM sys.check_constraints k WHERE k.object_id = d.referencing_id);
            """, transaction: tx, cancellationToken: ct))).ToList();
        if (blockers.Count > 0)
            throw new InvalidOperationException("SQL Server 2014 conversion: objects still use the compatibility objects: " + string.Join(", ", blockers));
        var checks = (await conn.QueryAsync<(string Schema, string Table, string Name, string Definition, bool Untrusted, bool Disabled)>(new CommandDefinition("""
            SELECT OBJECT_SCHEMA_NAME(k.parent_object_id), OBJECT_NAME(k.parent_object_id), k.name, k.definition, k.is_not_trusted, k.is_disabled
            FROM sys.check_constraints k WHERE k.definition LIKE N'%LandBaseIsJson%' ORDER BY 1, 2, 3;
            """, transaction: tx, cancellationToken: ct))).ToList();
        foreach (var k in checks)
        {
            var table = $"{Q(k.Schema)}.{Q(k.Table)}";
            var definition = k.Definition.Replace("[dbo].[LandBaseIsJson](", "ISJSON(", StringComparison.OrdinalIgnoreCase);
            if (definition.Contains("LandBaseIsJson", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"SQL Server 2014 conversion: unexpected CHECK constraint {k.Name}: {k.Definition}");
            await ExecAsync(conn, tx, $"ALTER TABLE {table} DROP CONSTRAINT {Q(k.Name)};", ct);
            await DynamicAsync(conn, tx, $"ALTER TABLE {table} WITH {(k.Untrusted ? "NOCHECK" : "CHECK")} ADD CONSTRAINT {Q(k.Name)} CHECK {definition};", ct);
            if (k.Disabled) await ExecAsync(conn, tx, $"ALTER TABLE {table} NOCHECK CONSTRAINT {Q(k.Name)};", ct);
        }

        // Native security policies from the catalogue.
        var policies = (await conn.QueryAsync<(string PolicyName, bool IsEnabled)>(new CommandDefinition(
            "SELECT PolicyName, IsEnabled FROM sec.LegacyRlsPolicy ORDER BY PolicyName", transaction: tx, cancellationToken: ct))).ToList();
        var predicates = (await conn.QueryAsync<Predicate>(new CommandDefinition("""
            SELECT p.PolicyName, p.TableSchema, p.TableName, p.PredicateType, p.FunctionName, p.Arguments, pol.IsEnabled
            FROM sec.LegacyRlsPredicate p JOIN sec.LegacyRlsPolicy pol ON pol.PolicyName = p.PolicyName
            WHERE OBJECT_ID(QUOTENAME(p.TableSchema) + N'.' + QUOTENAME(p.TableName), N'U') IS NOT NULL
            ORDER BY p.TableSchema, p.TableName, p.PredicateType;
            """, transaction: tx, cancellationToken: ct))).ToList();
        foreach (var (policy, enabled) in policies)
        {
            var clauses = predicates.Where(p => p.PolicyName == policy).Select(p =>
            {
                var fnParts = p.FunctionName.Split('.').Select(x => x.Trim('[', ']')).ToList();
                var args = p.Arguments.Split(',').Select(a => a.Trim().Trim('[', ']')).ToList();
                if (!Identifier().IsMatch(p.TableSchema) || !Identifier().IsMatch(p.TableName) || fnParts.Count != 2
                    || fnParts.Concat(args).Any(x => !Identifier().IsMatch(x)))
                    throw new NotSupportedException($"SQL Server 2014 conversion: unsupported predicate {p.FunctionName}({p.Arguments}) on {p.TableSchema}.{p.TableName}.");
                var call = $"{string.Join('.', fnParts.Select(Q))}({string.Join(", ", args.Select(Q))}) ON {Q(p.TableSchema)}.{Q(p.TableName)}";
                return p.PredicateType switch
                {
                    "FILTER" => $"ADD FILTER PREDICATE {call}",
                    "BLOCK AFTER INSERT" or "BLOCK AFTER UPDATE" or "BLOCK BEFORE UPDATE" or "BLOCK BEFORE DELETE" => $"ADD BLOCK PREDICATE {call} {p.PredicateType[6..]}",
                    _ => throw new NotSupportedException($"SQL Server 2014 conversion: unknown predicate type {p.PredicateType}."),
                };
            }).ToList();
            if (clauses.Count == 0) continue;
            await DynamicAsync(conn, tx, $"CREATE SECURITY POLICY sec.{Q(policy)}\n    {string.Join(",\n    ", clauses)}\nWITH (STATE = {(enabled ? "ON" : "OFF")}, SCHEMABINDING = ON);", ct);
        }

        // Emulation objects and shadow schemas.
        await ExecAsync(conn, tx, """
            DROP PROCEDURE sec.usp_set_data_context;
            DROP TABLE sec.SessionValue; DROP TABLE sec.SessionContext;
            DROP TABLE sec.LegacyRlsPermission; DROP TABLE sec.LegacyRlsShadow; DROP TABLE sec.LegacyRlsPredicate; DROP TABLE sec.LegacyRlsPolicy;
            DROP FUNCTION dbo.LandBaseJsonQuery; DROP FUNCTION dbo.LandBaseJsonValue; DROP FUNCTION dbo.LandBaseJsonPathItem; DROP FUNCTION dbo.LandBaseOpenJson;
            DROP FUNCTION dbo.LandBaseJsonContainerEnd; DROP FUNCTION dbo.LandBaseJsonStringEnd; DROP FUNCTION dbo.LandBaseJsonUnescape; DROP FUNCTION dbo.LandBaseIsJson;
            """, ct);
        var shadows = await conn.QueryAsync<string>(new CommandDefinition("""
            SELECT s.name FROM sys.schemas s
            WHERE s.name LIKE N'%[_]data' AND NOT EXISTS (SELECT 1 FROM sys.objects o WHERE o.schema_id = s.schema_id)
              AND SCHEMA_ID(LEFT(s.name, LEN(s.name) - 5)) IS NOT NULL;
            """, transaction: tx, cancellationToken: ct));
        foreach (var shadow in shadows) await ExecAsync(conn, tx, $"DROP SCHEMA {Q(shadow)};", ct);
        await RefreshAllViewsAsync(conn, tx, ct);
        logger.LogInformation("SQL Server 2014 database converted to native row-level security ({Count} security policies)", policies.Count);
    }

    private static async Task RefreshAllViewsAsync(SqlConnection conn, SqlTransaction tx, CancellationToken ct)
    {
        var views = await conn.QueryAsync<string>(new CommandDefinition("""
            SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(v.name)
            FROM sys.views v JOIN sys.schemas s ON s.schema_id = v.schema_id
            WHERE v.is_ms_shipped = 0 AND OBJECTPROPERTY(v.object_id, 'IsSchemaBound') = 0
            ORDER BY v.object_id;
            """, transaction: tx, cancellationToken: ct));
        foreach (var v in views)
            await conn.ExecuteAsync(new CommandDefinition("EXEC sys.sp_refreshview @v;", new { v }, tx, cancellationToken: ct));
    }

    private static Task<int> DynamicAsync(SqlConnection conn, SqlTransaction tx, string sql, CancellationToken ct) =>
        conn.ExecuteAsync(new CommandDefinition("EXEC sys.sp_executesql @s;", new { s = new DbString { Value = sql, IsAnsi = false, Length = -1 } },
            tx, commandTimeout: 600, cancellationToken: ct));

    /// <summary>Protected tables still in their own schema, or views missing (empty = every table of the catalogue is behind its view).</summary>
    public static async Task<IReadOnlyList<string>> UnprotectedAsync(SqlConnection conn, SqlTransaction? tx = null) =>
        (await conn.QueryAsync<string>("""
            SELECT DISTINCT p.TableSchema + N'.' + p.TableName
            FROM sec.LegacyRlsPredicate p
            WHERE OBJECT_ID(QUOTENAME(p.TableSchema) + N'.' + QUOTENAME(p.TableName), N'V') IS NULL
               OR OBJECT_ID(QUOTENAME(p.TableSchema + N'_data') + N'.' + QUOTENAME(p.TableName), N'U') IS NULL
            ORDER BY 1;
            """, transaction: tx)).ToList();

    private static async Task RefreshOtherViewsAsync(SqlConnection conn, SqlTransaction tx, CancellationToken ct)
    {
        var views = await conn.QueryAsync<string>(new CommandDefinition("""
            SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(v.name)
            FROM sys.views v JOIN sys.schemas s ON s.schema_id = v.schema_id
            WHERE v.is_ms_shipped = 0 AND OBJECTPROPERTY(v.object_id, 'IsSchemaBound') = 0
              AND NOT EXISTS (SELECT 1 FROM sec.LegacyRlsShadow x WHERE x.TableSchema = s.name AND x.TableName = v.name)
            ORDER BY v.object_id;
            """, transaction: tx, cancellationToken: ct));
        foreach (var v in views)
            await conn.ExecuteAsync(new CommandDefinition("EXEC sys.sp_refreshview @v;", new { v }, tx, cancellationToken: ct));
    }

    private static async Task ApplyPermissionsAsync(SqlConnection conn, SqlTransaction tx, string schema, string table, CancellationToken ct)
    {
        var perms = await conn.QueryAsync<(string StateDesc, string PermissionName, string? ColumnName, string Grantee)>(new CommandDefinition(
            "SELECT StateDesc, PermissionName, ColumnName, Grantee FROM sec.LegacyRlsPermission WHERE TableSchema = @schema AND TableName = @table",
            new { schema, table }, tx, cancellationToken: ct));
        foreach (var (state, permission, column, grantee) in perms)
        {
            if (!ObjectPermissions.Contains(permission)) continue;   // nothing else applies to a view / table here (e.g. VIEW CHANGE TRACKING)
            var verb = state switch { "GRANT" or "GRANT_WITH_GRANT_OPTION" => "GRANT", "DENY" => "DENY", _ => null };
            if (verb is null) continue;
            var target = $"OBJECT::{Q(schema)}.{Q(table)}" + (column is null ? "" : $" ({Q(column)})");
            await ExecAsync(conn, tx, $"{verb} {permission} ON {target} TO {Q(grantee)}{(state == "GRANT_WITH_GRANT_OPTION" ? " WITH GRANT OPTION" : "")};", ct);
        }
    }

    private static async Task<bool> CatalogueExistsAsync(SqlConnection conn, SqlTransaction tx, CancellationToken ct) =>
        await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID(N'sec.LegacyRlsShadow', N'U') IS NULL THEN 0 ELSE 1 END", transaction: tx, cancellationToken: ct)) == 1;

    private static async Task<string?> SchemaOwnerAsync(SqlConnection conn, SqlTransaction tx, string schema, CancellationToken ct) =>
        await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT USER_NAME(principal_id) FROM sys.schemas WHERE name = @schema", new { schema }, tx, cancellationToken: ct));

    private static Task<int> ExecAsync(SqlConnection conn, SqlTransaction tx, string sql, CancellationToken ct) =>
        conn.ExecuteAsync(new CommandDefinition(sql, transaction: tx, commandTimeout: 600, cancellationToken: ct));

    private static string Q(string name) => "[" + name.Replace("]", "]]") + "]";
}
