using System.Security.Cryptography;
using Dapper;
using LandBase.Platform.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-106 upgrade path (docs/operations/SQL2014.md §7): a database migrated in SQL Server 2014 mode, moved to SQL Server 2016+ and raised to
/// compatibility level 130, is converted to native row-level security by the migrator with SqlCompatibility = modern. Runs in both test modes on
/// its own database (needs a 2016+ test server; skipped on a real 2014 server). Native statements go through sp_executesql parameters/literals,
/// which the SQL 2014 guard does not check.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class SqlServer2014UpgradeTests(SqlFixture db)
{
    [SkippableFact]
    public async Task A_SQL_2014_database_converts_to_native_row_level_security_with_the_same_isolation()
    {
        Skip.IfNot(db.Available, $"{SqlFixture.EnvVar} not set");
        var name = "lb_conv_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var admin = new SqlConnectionStringBuilder(db.AdminDbConnectionString) { InitialCatalog = name }.ConnectionString;
        var runtime = new SqlConnectionStringBuilder(db.RuntimeConnectionString) { InitialCatalog = name }.ConnectionString;
        var masterCs = new SqlConnectionStringBuilder(db.AdminDbConnectionString) { InitialCatalog = "master" }.ConnectionString;
        await using var master = new SqlConnection(masterCs);
        await master.OpenAsync();
        Skip.If(await master.ExecuteScalarAsync<int>("SELECT CAST(PARSENAME(CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), 4) AS int)") < 13,
            "the upgrade needs SQL Server 2016+");
        await master.ExecuteAsync($"CREATE DATABASE [{name}]; ALTER DATABASE [{name}] SET COMPATIBILITY_LEVEL = 120;");
        try
        {
            MigrationRunner Runner(string mode)
            {
                var o = db.Options(runtime);
                o.MigrationConnectionString = admin;
                o.SqlCompatibility = mode;
                return db.Runner(o);
            }
            var legacy = Runner("legacy");
            Assert.Equal(db.AppliedOnFirstRun, await legacy.RunAsync());
            Assert.True(legacy.LegacyMode);

            long ta, tb;
            int policies, jsonChecks;
            await using (var conn = new SqlConnection(admin))
            {
                await conn.OpenAsync();
                ta = await conn.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT inserted.Id VALUES ('TA', N'Tenant A')");
                tb = await conn.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT inserted.Id VALUES ('TB', N'Tenant B')");
                foreach (var t in new[] { ta, tb })
                    await conn.ExecuteAsync("""
                        EXEC sec.usp_set_session_context N'TenantId', @t;
                        INSERT core.LegalEntity(TenantId, LegalEntityCode, LegalName, EntityType) VALUES (@t, 'LE', N'LE', 'PROJECT_COMPANY');
                        INSERT core.LegalEntity(TenantId, LegalEntityCode, LegalName, EntityType) VALUES (@t, 'LE2', N'LE2', 'PROJECT_COMPANY');
                        """, new { t });
                policies = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sec.LegacyRlsPolicy p WHERE EXISTS (SELECT 1 FROM sec.LegacyRlsPredicate x WHERE x.PolicyName = p.PolicyName)");
                jsonChecks = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.check_constraints WHERE definition LIKE N'%LandBaseIsJson%'");
            }
            Assert.True(policies > 5);
            Assert.True(jsonChecks > 5);

            await master.ExecuteAsync($"ALTER DATABASE [{name}] SET COMPATIBILITY_LEVEL = 130;");
            var auto = Runner("auto");
            Assert.Equal(0, await auto.RunAsync());
            Assert.True(auto.LegacyMode);   // auto keeps a SQL 2014 database in SQL 2014 mode: the conversion is an explicit decision

            var modern = Runner("modern");
            Assert.Equal(0, await modern.RunAsync());
            Assert.False(modern.LegacyMode);
            Assert.False(await SqlCompatDetector.DetectAsync(runtime, "auto"));

            await using (var conn = new SqlConnection(admin))
            {
                await conn.OpenAsync();
                Assert.Equal(policies, await conn.ExecuteScalarAsync<int>("EXEC (N'SELECT COUNT(*) FROM sys.security_policies WHERE is_enabled = 1')"));
                Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""
                    SELECT (SELECT COUNT(*) FROM sys.check_constraints WHERE definition LIKE N'%LandBaseIsJson%')
                         + (SELECT COUNT(*) FROM sys.schemas WHERE name LIKE N'%[_]data')
                         + (SELECT COUNT(*) FROM sys.objects WHERE name LIKE N'LandBase%Json%' OR OBJECT_ID(N'sec.SessionContext') = object_id
                                                              OR OBJECT_ID(N'sec.LegacyRlsPredicate') = object_id OR OBJECT_ID(N'sec.usp_set_data_context') = object_id)
                    """));
                Assert.Equal(jsonChecks, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.check_constraints WHERE definition LIKE N'%isjson(%'"));
                Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.views WHERE OBJECT_DEFINITION(object_id) LIKE N'%[_]data].%'"));
            }

            // Native isolation, through the runtime login and the tables themselves (no views left).
            await using (var conn = new SqlConnection(runtime))
            {
                await conn.OpenAsync();
                Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity"));
                Assert.Equal(2, await conn.ExecuteScalarAsync<int>(
                    "EXEC sys.sp_executesql N'EXEC sys.sp_set_session_context N''TenantId'', @t, @read_only = 1; SELECT COUNT(*) FROM core.LegalEntity WHERE TenantId = @t', N'@t bigint', @t",
                    new { t = ta }));
                Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE TenantId = @tb", new { tb }));
                var ex = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync(
                    "INSERT core.LegalEntity(TenantId, LegalEntityCode, LegalName, EntityType) VALUES (@tb, 'X', N'X', 'PROJECT_COMPANY')", new { tb }));
                Assert.Equal(33504, ex.Number);   // native block predicate
            }

            Assert.Equal(0, await Runner("auto").RunAsync());   // a converted database is an ordinary 2016+ database
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await master.ExecuteAsync($"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END");
        }
    }
}
