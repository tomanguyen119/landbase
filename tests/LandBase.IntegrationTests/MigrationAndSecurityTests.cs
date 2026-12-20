using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

[Collection(SqlCollection.Name)]
public sealed class MigrationTests(SqlFixture db)
{
    [SkippableFact]
    public async Task All_migrations_apply_and_a_second_run_applies_nothing()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        Assert.Equal(MigrationRunner.LoadScripts().Count, db.AppliedOnFirstRun);
        Assert.Equal(0, await db.Runner().RunAsync());
        Assert.Empty(await db.Runner().PendingAsync());
    }

    [SkippableFact]
    public async Task Runtime_account_is_least_privileged()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        Assert.Empty(await db.Runner().CheckRuntimePrivilegesAsync());
        var sys = await db.Runner(db.Options(db.SystemConnectionString)).CheckRuntimePrivilegesAsync();
        Assert.Equal(["landbase_system"], sys); // the Worker login is expected to have exactly this extra role
    }

    [SkippableTheory]
    [InlineData("CREATE TABLE core.Hack (Id int)")]
    [InlineData("ALTER TABLE core.Tenant ADD Hack int NULL")]
    [InlineData("DROP SECURITY POLICY sec.rls_core")]
    [InlineData("UPDATE dbo.SchemaVersion SET Checksum = Checksum")]
    [InlineData("DELETE FROM sec.RlsExemption")]
    [InlineData("UPDATE core.AuditLog SET Action = Action")]
    [InlineData("DELETE FROM core.BusinessRuleVersion")]
    public async Task Runtime_account_cannot_change_schema_security_or_logs(string sql)
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        // SQL Server 2014 has no security policies (ADR-106): the legacy counterparts are in SqlServer2014CompatTests
        Skip.If(SqlCompat.Legacy && sql.Contains("SECURITY POLICY"), "no security policies in SQL Server 2014 mode");
        await using var conn = new SqlConnection(db.RuntimeConnectionString);
        await conn.OpenAsync();
        var ex = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync(sql));
        Assert.Contains(ex.Number, new[] { 229, 230, 262, 297, 300, 3701, 15151, 1088, 4902 });
    }

    [SkippableFact]
    public async Task Every_table_with_TenantId_has_a_policy_or_a_documented_exemption()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        Skip.If(SqlCompat.Legacy, "SQL Server 2014 mode: SqlServer2014CompatTests.Every_table_with_TenantId_is_behind_a_filtering_view_or_exempt");
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        var unprotected = (await conn.QueryAsync<string>("""
            SELECT s.name + '.' + t.name
            FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = 'TenantId')
              AND NOT EXISTS (SELECT 1 FROM sys.security_predicates p WHERE p.target_object_id = t.object_id AND p.predicate_type = 0)
              AND NOT EXISTS (SELECT 1 FROM sec.RlsExemption e WHERE e.TableName = s.name + '.' + t.name);
            """)).ToList();
        Assert.Empty(unprotected);
    }
}

/// <summary>Row-level security, 05-AUTHORIZATION §4.6 T-RLS-01..07, through the runtime login exactly as the API uses it.</summary>
[Collection(SqlCollection.Name)]
public sealed class RowLevelSecurityTests(SqlFixture db)
{
    private SqlFixture.Seed S => db.Data;

    private async Task<List<string>> Codes(DataContext ctx, string? cs = null)
    {
        await using var s = db.Session(ctx, cs);
        return (await s.Connection.QueryAsync<string>(
            "SELECT LegalEntityCode FROM core.LegalEntity WHERE TenantId IN @t ORDER BY LegalEntityCode", new { t = new[] { S.TenantA, S.TenantB } })).ToList();
    }

    [SkippableFact]
    public async Task T_RLS_01_a_tenant_sees_only_its_own_rows()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        Assert.Equal(["LE1", "LE2"], await Codes(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1, S.Le2])));
        Assert.Equal(["LE3"], await Codes(DataContext.ForUser(S.TenantB, S.UserB, [S.Le3])));
    }

    [SkippableFact]
    public async Task T_RLS_02_business_rows_are_limited_to_the_legal_entities_in_context()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await using var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1]));
        var les = (await s.Connection.QueryAsync<long>("SELECT LegalEntityId FROM core.SigningAuthority")).ToList();
        Assert.Equal([S.Le1], les);
        // Even naming another tenant's legal entity in the context does not reveal it.
        await using var s2 = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1, S.Le3]));
        Assert.DoesNotContain(S.Le3, await s2.Connection.QueryAsync<long>("SELECT LegalEntityId FROM core.SigningAuthority"));
    }

    [SkippableFact]
    public async Task T_RLS_03_writes_into_another_tenant_or_legal_entity_are_blocked()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await using var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1]));
        var insertOther = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            "INSERT core.LegalEntity(TenantId, LegalEntityCode, LegalName, EntityType) VALUES (@t, 'X', 'X', 'OTHER')", new { t = S.TenantB }));
        Assert.Equal(SqlCompat.RowSecurityViolationError, insertOther.Number); // block predicate violated (2014: WITH CHECK OPTION)
        var insertOtherLe = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            "INSERT core.SigningAuthority(TenantId, LegalEntityId, UserId, DocumentScope, ValidFrom) VALUES (@t, @le, @u, 'ALL', '2026-01-01')",
            new { t = S.TenantA, le = S.Le2, u = S.MakerA }));
        Assert.Equal(SqlCompat.RowSecurityViolationError, insertOtherLe.Number);
        var moveOut = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            "UPDATE core.LegalEntity SET TenantId = @t WHERE Id = @id", new { t = S.TenantB, id = S.Le1 }));
        Assert.Equal(SqlCompat.RowSecurityViolationError, moveOut.Number);
    }

    [SkippableFact]
    public async Task T_RLS_04_no_session_context_means_no_rows()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await using var conn = new SqlConnection(db.RuntimeConnectionString);
        await conn.OpenAsync();
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity"));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.SigningAuthority"));
    }

    [SkippableFact]
    public async Task T_RLS_05_a_pooled_connection_does_not_leak_the_previous_context()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(["LE1", "LE2"], await Codes(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1])));
            Assert.Equal(["LE3"], await Codes(DataContext.ForUser(S.TenantB, S.UserB, [S.Le3])));
            await using var conn = new SqlConnection(db.RuntimeConnectionString);
            await conn.OpenAsync();
            Assert.Null(await conn.ExecuteScalarAsync<object>($"SELECT {SqlCompat.SessionContext("TenantId")}"));
        }
    }

    [SkippableFact]
    public async Task T_RLS_06_IsSystem_bypasses_only_for_the_system_login()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        Assert.Empty(await Codes(DataContext.System()));                                 // runtime (API) login: flag alone is not enough
        Assert.Equal(["LE1", "LE2", "LE3"], await Codes(DataContext.System(), db.SystemConnectionString));
        Assert.Equal(["LE3"], await Codes(DataContext.System(S.TenantB), db.SystemConnectionString)); // system work scoped to one tenant
    }

    [SkippableFact]
    public async Task T_RLS_07_the_session_context_cannot_be_changed_after_it_is_set()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        await using var s = db.Session(DataContext.ForUser(S.TenantA, S.MakerA, [S.Le1]));
        var ex = await Assert.ThrowsAsync<SqlException>(() => s.Connection.ExecuteAsync(
            $"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t", new { t = S.TenantB }));
        Assert.Equal(SqlCompat.ReadOnlySessionContextError, ex.Number); // read-only key
        Assert.Equal(["LE1", "LE2"], (await s.Connection.QueryAsync<string>("SELECT LegalEntityCode FROM core.LegalEntity ORDER BY 1")).ToList());
    }
}
