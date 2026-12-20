using System.Security.Cryptography;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Real SQL Server (no mocks for security behaviour). Needs LANDBASE_TEST_SQL_ADMIN = an administrator connection string to a disposable
/// server (docker, CI service container). Each run creates its own database and two logins with random passwords, applies every
/// migration through LandBase.Migrator's runner, then drops everything. Without the variable the tests are skipped (never faked).
/// </summary>
public sealed class SqlFixture : IAsyncLifetime
{
    public const string EnvVar = "LANDBASE_TEST_SQL_ADMIN";
    private readonly string _suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();

    public bool Available { get; private set; }
    public string DatabaseName => $"lb_test_{_suffix}";
    public string RuntimeLogin => $"lb_rt_{_suffix}";
    public string SystemLogin => $"lb_sys_{_suffix}";
    private string _runtimePassword = "";
    private string _systemPassword = "";
    private string _admin = "";

    public string AdminDbConnectionString => new SqlConnectionStringBuilder(_admin) { InitialCatalog = DatabaseName }.ConnectionString;
    public string RuntimeConnectionString => Login(RuntimeLogin, _runtimePassword);
    public string SystemConnectionString => Login(SystemLogin, _systemPassword);
    public int AppliedOnFirstRun { get; private set; }
    public Seed Data { get; private set; } = null!;

    public sealed record Seed(long TenantA, long TenantB, long MakerA, long ApproverA, long UserB, long Le1, long Le2, long Le3);

    public async Task InitializeAsync()
    {
        _admin = Environment.GetEnvironmentVariable(EnvVar) ?? "";
        if (string.IsNullOrWhiteSpace(_admin)) return;
        DapperSetup.Configure();
        _runtimePassword = NewPassword();
        _systemPassword = NewPassword();
        await using (var master = new SqlConnection(new SqlConnectionStringBuilder(_admin) { InitialCatalog = "master" }.ConnectionString))
        {
            await master.OpenAsync();
            // Names and passwords are generated here (hex only), never user input.
            await master.ExecuteAsync($"CREATE LOGIN [{RuntimeLogin}] WITH PASSWORD = N'{_runtimePassword}', CHECK_POLICY = OFF;");
            await master.ExecuteAsync($"CREATE LOGIN [{SystemLogin}] WITH PASSWORD = N'{_systemPassword}', CHECK_POLICY = OFF;");
        }
        if (Sql2014Guard.Legacy)
        {
            // ADR-106: legacy mode on a newer server = a database at compatibility level 120 (SQL Server 2014), migrated in legacy mode
            await using var master = new SqlConnection(new SqlConnectionStringBuilder(_admin) { InitialCatalog = "master" }.ConnectionString);
            await master.OpenAsync();
            await master.ExecuteAsync($"CREATE DATABASE [{DatabaseName}]; ALTER DATABASE [{DatabaseName}] SET COMPATIBILITY_LEVEL = 120;");
        }
        AppliedOnFirstRun = await Runner().RunAsync();
        LandBase.Platform.Jobs.JobStorageSetup.Install(AdminDbConnectionString); // as LandBase.Migrator does after the migrations
        Data = await SeedAsync();
        Available = true;
    }

    public MigrationRunner Runner(DatabaseOptions? options = null) => new(options ?? Options(), NullLogger<MigrationRunner>.Instance);

    public DatabaseOptions Options(string? connectionString = null) => new()
    {
        ConnectionString = connectionString ?? RuntimeConnectionString, MigrationConnectionString = AdminDbConnectionString,
        RuntimeUser = RuntimeLogin, SystemUser = SystemLogin, SqlCompatibility = Sql2014Guard.Legacy ? "legacy" : null,
    };

    /// <summary>A unit of work as the API would open it: runtime login + data context.</summary>
    public DbSession Session(DataContext context, string? connectionString = null)
    {
        var accessor = new ScopedDataContextAccessor();
        accessor.Set(context);
        return new DbSession(Options(connectionString), accessor);
    }

    private ApiFactory? _api;
    /// <summary>The API host on this database, created on first use and shared by the collection.</summary>
    public ApiFactory Api => _api ??= new ApiFactory(this);

    public async Task DisposeAsync()
    {
        if (_api is not null) await _api.DisposeAsync();
        if (!Available) return;
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(new SqlConnectionStringBuilder(_admin) { InitialCatalog = "master" }.ConnectionString);
        await master.OpenAsync();
        await master.ExecuteAsync($"""
            IF DB_ID(N'{DatabaseName}') IS NOT NULL BEGIN ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DatabaseName}]; END
            IF SUSER_ID(N'{RuntimeLogin}') IS NOT NULL DROP LOGIN [{RuntimeLogin}];
            IF SUSER_ID(N'{SystemLogin}') IS NOT NULL DROP LOGIN [{SystemLogin}];
            """);
    }

    /// <summary>Test data is inserted by the administrator with the tenant written in the session context (RLS applies to dbo too).</summary>
    public async Task<T> AsTenantAdminAsync<T>(long tenantId, IEnumerable<long> legalEntityIds, Func<SqlConnection, Task<T>> work)
    {
        await using var conn = new SqlConnection(AdminDbConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync($"""
            EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t;
            EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;
            """, new { t = tenantId, le = string.Join(',', legalEntityIds) });
        return await work(conn);
    }

    private async Task<Seed> SeedAsync()
    {
        await using var conn = new SqlConnection(AdminDbConnectionString);
        await conn.OpenAsync();
        var ta = await conn.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT inserted.Id VALUES ('TA', N'Tenant A')");
        var tb = await conn.ExecuteScalarAsync<long>("INSERT core.Tenant(TenantCode, TenantName) OUTPUT inserted.Id VALUES ('TB', N'Tenant B')");
        const string user = """
            INSERT core.AppUser(TenantId, UserName, Email, NormalizedEmail, FullName) OUTPUT inserted.Id
            VALUES (@t, @n, @n + '@example.test', UPPER(@n + '@example.test'), @n);
            """;
        var maker = await conn.ExecuteScalarAsync<long>(user, new { t = ta, n = "maker" });
        var approver = await conn.ExecuteScalarAsync<long>(user, new { t = ta, n = "approver" });
        var userB = await conn.ExecuteScalarAsync<long>(user, new { t = tb, n = "userb" });

        const string le = """
            INSERT core.LegalEntity(TenantId, LegalEntityCode, LegalName, EntityType) OUTPUT inserted.Id VALUES (@t, @c, @c, 'PROJECT_COMPANY');
            """;
        var (le1, le2) = await AsTenantAdminAsync(ta, [], async c =>
            (await c.ExecuteScalarAsync<long>(le, new { t = ta, c = "LE1" }), await c.ExecuteScalarAsync<long>(le, new { t = ta, c = "LE2" })));
        var le3 = await AsTenantAdminAsync(tb, [], c => c.ExecuteScalarAsync<long>(le, new { t = tb, c = "LE3" }));

        const string sa = """
            INSERT core.SigningAuthority(TenantId, LegalEntityId, UserId, DocumentScope, ValidFrom) VALUES (@t, @le, @u, 'ALL', '2026-01-01');
            """;
        await AsTenantAdminAsync(ta, [le1, le2], async c =>
        {
            await c.ExecuteAsync(sa, new { t = ta, le = le1, u = maker });
            return await c.ExecuteAsync(sa, new { t = ta, le = le2, u = approver });
        });
        await AsTenantAdminAsync(tb, [le3], c => c.ExecuteAsync(sa, new { t = tb, le = le3, u = userB }));
        return new Seed(ta, tb, maker, approver, userB, le1, le2, le3);
    }

    private string Login(string user, string password) =>
        new SqlConnectionStringBuilder(_admin) { InitialCatalog = DatabaseName, UserID = user, Password = password, IntegratedSecurity = false }
            .ConnectionString;

    private static string NewPassword() => "Lb" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + "a!";
}

[CollectionDefinition(Name)]
public sealed class SqlCollection : ICollectionFixture<SqlFixture>
{
    public const string Name = "sql";
}

public sealed class AllowAllPermissions : IPermissionChecker
{
    public bool Has(string permissionCode) => true;
    public void Ensure(string permissionCode) { }
}

/// <summary>
/// Single-step stand-in for the workflow engine in repository-level rule tests (the real engine is tested end-to-end through the API):
/// whoever is neither the submitter nor excluded may decide, and the BUSINESS_RULE handler applies the decision in the same transaction.
/// </summary>
public sealed class InlineWorkflow(IDbSession db, IDataContextAccessor ctx) : IWorkflowEngine
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, long), (long Submitter, long[] Excluded)> Pending = new();

    public Task<long> SubmitAsync(WorkflowSubmission s, CancellationToken ct = default)
    {
        Pending[(s.DocumentType, s.DocumentId)] = (ctx.Current.UserId!.Value, (s.ExcludedApproverIds ?? []).ToArray());
        return Task.FromResult(s.DocumentId);
    }

    public Task<long?> FindMyPendingTaskAsync(string documentType, long documentId, CancellationToken ct = default)
    {
        var me = ctx.Current.UserId!.Value;
        return Task.FromResult<long?>(Pending.TryGetValue((documentType, documentId), out var p) && p.Submitter != me && !p.Excluded.Contains(me)
            ? documentId : null);
    }

    public async Task<long> ActAsync(long taskId, WorkflowActRequest request, CancellationToken ct = default)
    {
        var handler = new LandBase.Platform.Rules.BusinessRuleWorkflow(db, ctx, new AuditWriter(db, ctx));
        var outcome = new WorkflowOutcome(taskId, "BUSINESS_RULE", taskId, request.Action, Pending[("BUSINESS_RULE", taskId)].Submitter,
            ctx.Current.UserId!.Value, request.Comment);
        await db.InTransactionAsync(() => request.Action == WorkflowActions.Approve ? handler.OnApprovedAsync(outcome, ct) : handler.OnRejectedAsync(outcome, ct),
            ct: ct);
        Pending.TryRemove(("BUSINESS_RULE", taskId), out _);
        return taskId;
    }

    public Task WithdrawAsync(string documentType, long documentId, string reason, CancellationToken ct = default) =>
        Task.FromResult(Pending.TryRemove((documentType, documentId), out _));
}
