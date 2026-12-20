using System.Text.RegularExpressions;
using System.Xml.Linq;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.UnitTests;

/// <summary>
/// ADR-106 – SQL Server 2014: every migration batch is runnable after <see cref="LegacyMigrationRewriter"/>, the security policies become the
/// catalogue the filtering views are built from, and the SQL helpers return the original text in modern mode. (The statements themselves run in the
/// whole integration suite with LANDBASE_TEST_SQLCOMPAT=legacy, and on a real SQL Server 2014 in .github/workflows/sql-server-compat.yml.)
/// </summary>
public class SqlCompatMigrationTests
{
    private static IEnumerable<(string File, string Batch)> Batches() =>
        MigrationRunner.LoadScripts().SelectMany(s =>
            LegacyMigrationRewriter.GoRegex().Split(s.Sql).Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => (s.FileName, b)));

    [Fact]
    public void Every_migration_batch_has_no_SQL_2016_construct_after_rewriting()
    {
        var problems = new List<string>();
        foreach (var (file, batch) in Batches())
            foreach (var part in LegacyMigrationRewriter.Rewrite(batch))
                if (LegacyMigrationRewriter.FindUnsupported(part) is { } hit) problems.Add($"{file}: {hit}");
        Assert.True(MigrationRunner.LoadScripts().Count >= 60);
        Assert.Empty(problems);
    }

    [Fact]
    public void The_compatibility_prelude_is_SQL_2014_clean()
    {
        Assert.True(LegacyMigrationRewriter.Prelude.Count > 10);
        Assert.All(LegacyMigrationRewriter.Prelude, b => Assert.Null(LegacyMigrationRewriter.FindUnsupported(b)));
    }

    [Fact]
    public void V004_security_policies_become_catalogue_rows_for_every_protected_table()
    {
        var v004 = MigrationRunner.LoadScripts().Single(s => s.Version == 4).Sql;
        var expected = Regex.Matches(v004, @"ADD FILTER PREDICATE (sec\.fn_rls_\w+)\(([^)]*)\) ON \[(\w+)\]\.\[(\w+)\]")
            .Select(m => $", N'{m.Groups[3].Value}', N'{m.Groups[4].Value}', N'FILTER', N'{m.Groups[1].Value}', N'{m.Groups[2].Value}')").ToList();
        Assert.True(expected.Count > 100);
        var rewritten = string.Join("\n", Batches().Where(b => b.File.StartsWith("V004")).SelectMany(b => LegacyMigrationRewriter.Rewrite(b.Batch)));
        foreach (var row in expected) Assert.Contains(row, rewritten);
        Assert.Equal(expected.Count * 3, Regex.Matches(rewritten, @"\(N'rls_\w+', N'\w+', N'\w+', N'(FILTER|BLOCK AFTER INSERT|BLOCK AFTER UPDATE)'").Count);
        Assert.Null(LegacyMigrationRewriter.FindUnsupported(rewritten));            // no CREATE / DROP SECURITY POLICY, SESSION_CONTEXT, STRING_SPLIT left
        Assert.Contains("FROM sec.SessionContext c", rewritten);                    // the predicate functions, legacy bodies
        Assert.Contains("DELETE sec.LegacyRlsPolicy WHERE PolicyName = N'rls_core';", rewritten);
    }

    [Fact]
    public void Policy_state_changes_and_predicate_changes_are_rewritten()
    {
        var state = Assert.Single(LegacyMigrationRewriter.Rewrite("ALTER SECURITY POLICY sec.[rls_crm] WITH (STATE = OFF);\nALTER SECURITY POLICY sec.[rls_core] WITH (STATE = ON);"));
        Assert.Contains("UPDATE sec.LegacyRlsPolicy SET IsEnabled = 0 WHERE PolicyName = N'rls_crm';", state);
        Assert.Contains("UPDATE sec.LegacyRlsPolicy SET IsEnabled = 1 WHERE PolicyName = N'rls_core';", state);
        var add = Assert.Single(LegacyMigrationRewriter.Rewrite(
            "ALTER SECURITY POLICY sec.rls_crm ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON [crm].[NewTable], DROP BLOCK PREDICATE ON crm.Old AFTER UPDATE"));
        Assert.Contains("(N'rls_crm', N'crm', N'NewTable', N'FILTER', N'sec.fn_rls_tenant', N'TenantId')", add);
        Assert.Contains("DELETE sec.LegacyRlsPredicate WHERE PolicyName = N'rls_crm' AND TableSchema = N'crm' AND TableName = N'Old' AND PredicateType = N'BLOCK AFTER UPDATE';", add);
        Assert.Throws<NotSupportedException>(() => LegacyMigrationRewriter.Rewrite("ALTER SECURITY POLICY sec.rls_crm WITH (STATE = OFF); UPDATE crm.Lead SET Priority = 1;"));
    }

    [Fact]
    public void A_changed_generated_predicate_stops_the_legacy_migration()
    {
        var v004 = MigrationRunner.LoadScripts().Single(s => s.Version == 4).Sql;
        var batch = LegacyMigrationRewriter.GoRegex().Split(v004).Single(b => b.Contains("CREATE OR ALTER FUNCTION sec.fn_rls_tenant (@TenantId bigint)"));
        Assert.Equal(2, LegacyMigrationRewriter.Rewrite(batch).Count);
        Assert.Throws<NotSupportedException>(() => LegacyMigrationRewriter.Rewrite(batch.Replace("IS_ROLEMEMBER(N'landbase_system') = 1", "1 = 1")));
    }

    [Fact]
    public void Create_or_alter_session_context_and_isjson_are_rewritten()
    {
        var parts = LegacyMigrationRewriter.Rewrite("-- note\nCREATE OR ALTER VIEW rpt.vw_X AS SELECT 1 AS A");
        Assert.Equal(2, parts.Count);
        Assert.StartsWith("IF OBJECT_ID(N'rpt.vw_X') IS NULL EXEC (N'CREATE VIEW rpt.vw_X AS SELECT 1 AS StubColumn')", parts[0]);
        Assert.Contains("ALTER VIEW rpt.vw_X AS SELECT 1 AS A", parts[1]);
        var trg = LegacyMigrationRewriter.Rewrite("""
            CREATE OR ALTER TRIGGER ctr.TR_X ON ctr.Contract AFTER UPDATE AS
            BEGIN
                IF TRY_CAST(SESSION_CONTEXT(N'LB_KEY') AS bigint) = 1 EXEC sys.sp_set_session_context N'LB_KEY', NULL;
            END
            """);
        Assert.Contains("CREATE TRIGGER ctr.TR_X ON ctr.Contract AFTER INSERT AS RETURN", trg[0]);
        Assert.Contains("TRY_CAST(sec.fn_session_context(N'LB_KEY') AS bigint)", trg[1]);
        Assert.Contains("EXEC sec.usp_set_session_context N'LB_KEY', NULL", trg[1]);
        Assert.Null(LegacyMigrationRewriter.FindUnsupported(trg[1]));
        var ck = Assert.Single(LegacyMigrationRewriter.Rewrite("ALTER TABLE x ADD CONSTRAINT CK CHECK (ISJSON(J) = 1)"));
        Assert.Contains("dbo.LandBaseIsJson(J) = 1", ck);
    }

    [Fact]
    public void Unsupported_constructs_are_found_in_code_and_dynamic_sql_but_not_in_comments()
    {
        Assert.Equal("STRING_AGG", LegacyMigrationRewriter.FindUnsupported("SELECT STRING_AGG(x, ',') FROM t"));
        Assert.NotNull(LegacyMigrationRewriter.FindUnsupported("EXEC (N'SELECT * FROM OPENJSON(@j)')"));
        Assert.NotNull(LegacyMigrationRewriter.FindUnsupported("CREATE INDEX ix ON t(a) WITH (DATA_COMPRESSION = PAGE)"));   // Enterprise-only on 2014
        Assert.Null(LegacyMigrationRewriter.FindUnsupported("-- OPENJSON is not used here\nSELECT 1 /* FOR JSON */"));
    }

    [Fact]
    public void A_filtering_view_uses_the_policy_predicate_and_checks_writes()
    {
        LegacyRowSecurity.Predicate P(string type, string fn = "sec.fn_rls_tenant_le", string args = "TenantId, LegalEntityId", bool on = true) =>
            new("rls_crm", "crm", "Lead", type, fn, args, on);
        Assert.Equal(
            "CREATE VIEW [crm].[Lead] AS SELECT * FROM [crm_data].[Lead] AS t WHERE EXISTS (SELECT 1 FROM [sec].[fn_rls_tenant_le](t.[TenantId], t.[LegalEntityId]) AS p) WITH CHECK OPTION",
            LegacyRowSecurity.ViewSql("crm", "Lead", [P("FILTER"), P("BLOCK AFTER INSERT"), P("BLOCK AFTER UPDATE")]));
        Assert.EndsWith("AS p)", LegacyRowSecurity.ViewSql("crm", "Lead", [P("FILTER")]));
        Assert.Equal("CREATE VIEW [crm].[Lead] AS SELECT * FROM [crm_data].[Lead] AS t", LegacyRowSecurity.ViewSql("crm", "Lead", [P("FILTER", on: false)]));
        Assert.Throws<NotSupportedException>(() => LegacyRowSecurity.ViewSql("crm", "Lead", [P("FILTER"), P("BLOCK AFTER INSERT", "sec.fn_rls_tenant", "TenantId"), P("BLOCK AFTER UPDATE")]));
        Assert.Throws<NotSupportedException>(() => LegacyRowSecurity.ViewSql("crm", "Lead", [P("FILTER"), P("BLOCK AFTER INSERT")]));
        Assert.Throws<NotSupportedException>(() => LegacyRowSecurity.ViewSql("crm", "Lead", [P("FILTER", args: "TenantId + 1")]));
    }

    [Fact]
    public void Json_array_converts_to_the_xml_the_legacy_statements_read()
    {
        var x = XElement.Parse(SqlCompatXml.JsonToXml("[{\"l\":7,\"n\":\"Phường Bến Nghé\",\"p\":null,\"t\":[1,2],\"d\":1E-05}, 5, \"a\\u0001<b\"]"));
        var o = x.Element("o")!;
        Assert.Equal("7", (string)o.Attribute("l")!);
        Assert.Equal("Phường Bến Nghé", (string)o.Attribute("n")!);
        Assert.Null(o.Attribute("p"));
        Assert.Equal("[1,2]", (string)o.Attribute("t")!);
        Assert.Equal("0.00001", (string)o.Attribute("d")!);
        Assert.Equal(["5", "a<b"], x.Elements("i").Select(i => i.Value));
        Assert.Throws<NotSupportedException>(() => SqlCompatXml.JsonToXml("{\"a\":1}"));
    }

    [Fact]
    public void The_upgrade_restores_the_native_V004_predicate_functions()
    {
        // The rewriter only accepts V004's functions when they equal the stored native text, so restoring that text restores V004.
        Assert.Equal(2, LegacyMigrationRewriter.NativeRlsFunctions.Count);
        Assert.All(LegacyMigrationRewriter.NativeRlsFunctions, f =>
        {
            Assert.StartsWith("ALTER FUNCTION sec.fn_rls_tenant", f);
            Assert.Contains("SESSION_CONTEXT(N'TenantId')", f);
            Assert.Contains("IS_ROLEMEMBER(N'landbase_system') = 1", f);
            Assert.DoesNotContain("sec.SessionContext", f);
        });
        Assert.Contains(LegacyMigrationRewriter.NativeRlsFunctions, f => f.Contains("STRING_SPLIT(CAST(SESSION_CONTEXT(N'LegalEntityIds')"));
    }
}

/// <summary><see cref="SqlCompat.Legacy"/> is process-wide: these tests switch it, so they never run in parallel with others.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlCompatModeCollection
{
    public const string Name = "SqlCompat mode";
}

[Collection(SqlCompatModeCollection.Name)]
public class SqlCompatHelperTests
{
    [Fact]
    public void Modern_mode_returns_the_original_statements_and_legacy_the_stand_ins()
    {
        var before = SqlCompat.Legacy;
        try
        {
            SqlCompat.Configure(false);
            Assert.Equal("SESSION_CONTEXT(N'TenantId')", SqlCompat.SessionContext("TenantId"));
            Assert.Equal("sys.sp_set_session_context", SqlCompat.SetSessionContextProcedure);
            Assert.Equal("JSON_VALUE(l.EvidenceJson, '$.periodKey')", SqlCompat.JsonValue("l.EvidenceJson", "$.periodKey"));
            Assert.Equal("OPENJSON(@roleIds)", SqlCompat.OpenJson("@roleIds"));
            Assert.Equal("OPENJSON(@p) WITH (a int, b nvarchar(10))", SqlCompatXml.OpenJson("@p", "a int, b nvarchar(10)"));
            Assert.Equal("((JSON_QUERY(@cf, '$.in') IS NULL OR c.Id IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@cf, '$.in') j)) " +
                         "AND c.Id NOT IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@cf, '$.out') j))", CustomFieldFilterSql.Where("c.Id", "@cf"));
            Assert.Equal((33504, 15664), (SqlCompat.RowSecurityViolationError, SqlCompat.ReadOnlySessionContextError));

            SqlCompat.Configure(true);
            Assert.Equal("sec.fn_session_context(N'TenantId')", SqlCompat.SessionContext("TenantId"));
            Assert.Equal("sec.usp_set_session_context", SqlCompat.SetSessionContextProcedure);
            Assert.Equal("dbo.LandBaseJsonValue(l.EvidenceJson, '$.periodKey')", SqlCompat.JsonValue("l.EvidenceJson", "$.periodKey"));
            Assert.Equal("dbo.LandBaseOpenJson(dbo.LandBaseJsonQuery(@cf, '$.in'))", SqlCompat.OpenJson("@cf", "$.in"));
            Assert.Equal("(SELECT x.n.value('@a', 'int') AS a, x.n.value('@b', 'nvarchar(10)') AS b FROM @p.nodes('/a/*') x(n))",
                SqlCompatXml.OpenJson("@p", "a int, b nvarchar(10)"));
            Assert.Null(LegacyMigrationRewriter.FindUnsupported(CustomFieldFilterSql.Where("c.Id", "@cf")));
            Assert.Equal((550, 50664), (SqlCompat.RowSecurityViolationError, SqlCompat.ReadOnlySessionContextError));
            Assert.Throws<ArgumentException>(() => SqlCompat.SessionContext("x'; DROP TABLE t; --"));
        }
        finally { SqlCompat.Configure(before); }
    }
}
