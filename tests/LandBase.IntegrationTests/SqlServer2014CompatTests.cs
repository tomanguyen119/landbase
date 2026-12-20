using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-106 – SQL Server 2014 mode (LANDBASE_TEST_SQLCOMPAT=legacy): row-level security through filtering views over shadow schemas and the
/// table-based session context. The same isolation tests as on SQL Server 2016+ (RowLevelSecurityTests T-RLS-01..07) run in both modes; these
/// add what only exists in legacy mode. Skipped in modern mode.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class SqlServer2014CompatTests(SqlFixture db)
{
    private SqlFixture.Seed S => db.Data;

    private void SkipUnlessLegacy()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        Skip.IfNot(SqlCompat.Legacy, $"{Sql2014Guard.EnvVar}=legacy not set");
    }

    private static readonly int[] Denied = [229, 230, 262, 297, 300, 3701, 15151, 1088, 4902, 15247];

    [SkippableFact]
    public async Task Every_table_with_TenantId_is_behind_a_filtering_view_or_exempt()
    {
        SkipUnlessLegacy();
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        await conn.OpenAsync();
        Assert.Empty(await LegacyRowSecurity.UnprotectedAsync(conn));
        // no table with TenantId left in an application schema, except the documented exemptions
        var unprotected = (await conn.QueryAsync<string>("""
            SELECT s.name + '.' + t.name
            FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = 'TenantId')
              AND s.name NOT LIKE '%[_]data'
              AND NOT EXISTS (SELECT 1 FROM sec.RlsExemption e WHERE e.TableName = s.name + '.' + t.name);
            """)).ToList();
        Assert.Empty(unprotected);
        // each view filters with the policy's predicate and checks writes
        var views = (await conn.QueryAsync<(string Name, string Definition)>("""
            SELECT x.TableSchema + '.' + x.TableName, m.definition
            FROM sec.LegacyRlsShadow x JOIN sys.sql_modules m ON m.object_id = OBJECT_ID(QUOTENAME(x.TableSchema) + '.' + QUOTENAME(x.TableName), 'V');
            """)).ToList();
        Assert.True(views.Count > 100, $"only {views.Count} protected views");
        Assert.All(views, v => Assert.Matches(@"sec\]?\.\[?fn_rls_tenant(_le)?\]?\(t\.\[TenantId\](, t\.\[LegalEntityId\])?\).*WITH CHECK OPTION$", v.Definition));
        Assert.Contains(views, v => v.Name == "core.SigningAuthority" && v.Definition.Contains("fn_rls_tenant_le"));
    }

    [SkippableTheory]
    [InlineData("SELECT TOP (1) * FROM core_data.LegalEntity")]
    [InlineData("UPDATE core_data.LegalEntity SET LegalName = LegalName")]
    [InlineData("DELETE FROM core_data.SigningAuthority")]
    [InlineData("INSERT core_data.Role (TenantId, RoleCode, RoleName) VALUES (1, 'X', 'X')")]
    [InlineData("SELECT * FROM sec.SessionContext")]
    [InlineData("SELECT * FROM sec.SessionValue")]
    [InlineData("UPDATE sec.SessionContext SET IsSystem = 1")]
    [InlineData("INSERT sec.SessionValue (Spid, Name, Value, IsReadOnly) VALUES (@@SPID, N'TenantId', 1, 1)")]
    [InlineData("DELETE FROM sec.LegacyRlsPredicate")]
    [InlineData("DROP VIEW core.LegalEntity")]
    [InlineData("ALTER VIEW core.LegalEntity AS SELECT * FROM core_data.LegalEntity")]
    [InlineData("ALTER SCHEMA core TRANSFER core_data.LegalEntity")]
    [InlineData("ALTER FUNCTION sec.fn_rls_tenant (@TenantId bigint) RETURNS TABLE AS RETURN SELECT 1 AS ok")]
    public async Task Runtime_login_cannot_reach_the_shadow_tables_the_session_tables_or_the_views(string sql)
    {
        SkipUnlessLegacy();
        await using var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1, S.Le2]));
        var ex = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(sql));
        Assert.Contains(ex.Number, Denied);
    }

    [SkippableFact]
    public async Task The_system_login_cannot_reach_the_shadow_tables_either()
    {
        SkipUnlessLegacy();
        await using var s = db.Session(DataContext.System(), db.SystemConnectionString);
        var ex = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core_data.LegalEntity"));
        Assert.Contains(ex.Number, Denied);
        Assert.Equal(3, await s.Connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.LegalEntity WHERE TenantId IN @t", new { t = new[] { S.TenantA, S.TenantB } }));   // bypass through the view
    }

    [SkippableTheory]
    [InlineData("SET CONTEXT_INFO 0x;")]
    [InlineData("SET CONTEXT_INFO 0x0102030405060708;")]
    public async Task A_read_only_context_cannot_be_restarted_by_resetting_CONTEXT_INFO(string forge)
    {
        SkipUnlessLegacy();
        await using var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1]));
        Assert.Equal(["LE1", "LE2"], (await s.Connection.QueryAsync<string>("SELECT LegalEntityCode FROM core.LegalEntity ORDER BY 1")).ToList());
        var ex = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            forge + " EXEC sec.usp_set_data_context @t, @le, @u, 1, NULL;", new { t = S.TenantB, le = S.Le3.ToString(), u = S.UserB }));
        Assert.Equal(SessionContextWriter.LegacyContextAlreadySet, ex.Number);
        // the forged CONTEXT_INFO only hides the session's own rows (fail closed); no row of tenant B appears
        Assert.Empty(await s.Connection.QueryAsync<string>("SELECT LegalEntityCode FROM core.LegalEntity"));
        Assert.Null(await s.Connection.ExecuteScalarAsync<object>("SELECT sec.fn_session_context(N'TenantId')"));
    }

    [SkippableFact]
    public async Task A_reused_server_session_starts_with_no_context_and_a_new_login_time()
    {
        SkipUnlessLegacy();
        // proves on this server what the design relies on: sp_reset_connection clears CONTEXT_INFO and renews sys.dm_exec_sessions.login_time
        var seen = new Dictionary<short, DateTime>();
        var reused = 0;
        for (var i = 0; i < 6; i++)
        {
            await using (var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1])))
                Assert.Equal(1, await s.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.SigningAuthority"));
            await Task.Delay(10);
            await using var raw = new SqlConnection(db.RuntimeConnectionString);
            await raw.OpenAsync();
            var (spid, ci, login, rows) = await raw.QuerySingleAsync<(short, byte[]?, DateTime, int)>("""
                SELECT @@SPID, CONTEXT_INFO(), (SELECT login_time FROM sys.dm_exec_sessions WHERE session_id = @@SPID),
                       (SELECT COUNT(*) FROM core.SigningAuthority);
                """);
            Assert.Null(ci);
            Assert.Equal(0, rows);
            if (seen.TryGetValue(spid, out var before)) { reused++; Assert.NotEqual(before, login); }
            seen[spid] = login;
        }
        Assert.True(reused > 0, "the pool never reused a server session: the test proved nothing");
    }

    [SkippableFact]
    public async Task Session_context_keys_behave_like_sp_set_session_context()
    {
        SkipUnlessLegacy();
        await using var conn = new SqlConnection(db.RuntimeConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("EXEC sec.usp_set_session_context N'Note', N'a'; EXEC sec.usp_set_session_context N'Note', N'b';");
        Assert.Equal("b", await conn.ExecuteScalarAsync<string>("SELECT CAST(sec.fn_session_context(N'Note') AS nvarchar(10))"));
        await conn.ExecuteAsync("EXEC sec.usp_set_session_context N'LegalEntityIds', N' 9,3,x,3 ,', 1;");
        // as STRING_SPLIT + TRY_CAST in the native predicate: " 9" → 9, "x" → none, the empty last item → 0
        Assert.Equal(",0,3,9,", await new SqlConnection(db.AdminDbConnectionString).ExecuteScalarAsync<string>(
            "SELECT LegalEntityList FROM sec.SessionContext WHERE Spid = @spid", new { spid = await conn.ExecuteScalarAsync<short>("SELECT @@SPID") }));
        var ex = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync("EXEC sec.usp_set_session_context N'LegalEntityIds', N'1';"));
        Assert.Equal(SqlCompat.ReadOnlySessionContextError, ex.Number);
        Assert.Equal("b", await conn.ExecuteScalarAsync<string>("SELECT CAST(sec.fn_session_context(N'Note') AS nvarchar(10))"));
    }

    [SkippableFact]
    public async Task Rebuilding_the_views_keeps_isolation_and_the_object_permissions()
    {
        SkipUnlessLegacy();
        await using (var conn = new SqlConnection(db.AdminDbConnectionString))
        {
            await conn.OpenAsync();
            await using var tx = conn.BeginTransaction();
            var moved = await LegacyRowSecurity.UnshadowAsync(conn, tx, NullLogger.Instance);
            Assert.True(moved > 100);
            Assert.Equal(moved, await LegacyRowSecurity.ShadowAsync(conn, tx, NullLogger.Instance));
            Assert.Empty(await LegacyRowSecurity.UnprotectedAsync(conn, tx));
            await tx.CommitAsync();
        }
        // DENY on the tables (V100, V145) is now on the views
        await using var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1, S.Le2]));
        foreach (var sql in new[] { "DELETE FROM core.BusinessRuleVersion WHERE 1 = 0", "UPDATE core.AuditLog SET Action = Action WHERE 1 = 0",
                                    "DELETE FROM col.PenaltyPolicy WHERE 1 = 0", "UPDATE col.PenaltyPolicy SET TenantId = TenantId WHERE 1 = 0" })
            Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(sql))).Number, Denied);
        Assert.Equal(["LE1", "LE2"], (await s.Connection.QueryAsync<string>("SELECT LegalEntityCode FROM core.LegalEntity ORDER BY 1")).ToList());
    }

    [SkippableFact]
    public async Task Writes_through_the_views_keep_identity_output_rowversion_and_merge()
    {
        SkipUnlessLegacy();
        await using var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1]));
        var code = "R" + Guid.NewGuid().ToString("N")[..8];
        var id = await s.Connection.ExecuteScalarAsync<long>(
            "INSERT core.Role (TenantId, RoleCode, RoleName) VALUES (@t, @code, @code); SELECT CAST(SCOPE_IDENTITY() AS bigint);", new { t = S.TenantA, code });
        Assert.True(id > 0);
        var (outId, rv) = await s.Connection.QuerySingleAsync<(long, byte[])>(
            "INSERT core.Role (TenantId, RoleCode, RoleName) OUTPUT inserted.Id, inserted.RowVersion VALUES (@t, @code, @code);",
            new { t = S.TenantA, code = code + "b" });
        Assert.True(outId > id);
        Assert.Equal(8, rv.Length);
        var merged = await s.Connection.ExecuteAsync("""
            MERGE core.Role AS t USING (SELECT @id AS Id) AS x ON t.Id = x.Id
            WHEN MATCHED THEN UPDATE SET RoleName = N'Đổi tên';
            """, new { id });
        Assert.Equal(1, merged);
        Assert.Equal("Đổi tên", await s.Connection.ExecuteScalarAsync<string>("SELECT RoleName FROM core.Role WITH (UPDLOCK, HOLDLOCK) WHERE Id = @id", new { id }));
    }

    [Fact]
    public void Guard_finds_2016_functions_outside_strings_and_comments()
    {
        Assert.Equal("JSON_VALUE", Sql2014Guard.Find("SELECT 1 WHERE (@off = 0 OR JSON_VALUE(p, '$.a') = 'true')"));
        Assert.Equal("SESSION_CONTEXT", Sql2014Guard.Find("SELECT CAST(SESSION_CONTEXT(N'TenantId') AS bigint)"));
        Assert.NotNull(Sql2014Guard.Find("EXEC sys.sp_set_session_context N'TenantId', 1"));
        Assert.Null(Sql2014Guard.Find("EXEC sec.usp_set_session_context N'TenantId', 1; SELECT sec.fn_session_context(N'TenantId')"));
        Assert.Null(Sql2014Guard.Find("SELECT LTRIM(RTRIM(x)), N'OPENJSON(' AS s -- STRING_AGG\n FROM t /* FOR JSON */"));
    }
}
